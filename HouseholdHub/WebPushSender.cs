using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

public sealed class WebPushSender
{
    private readonly IConfiguration configuration;
    private readonly HttpClient http;
    public bool IsConfigured {get;}

    public WebPushSender(IConfiguration configuration,HttpClient http)
    {
        this.configuration=configuration;this.http=http;
        try
        {
            var privateKey=configuration["VapidPrivateKey"];var publicKey=configuration["VapidPublicKey"];var subject=configuration["VapidSubject"];
            if(!string.IsNullOrWhiteSpace(privateKey)&&!string.IsNullOrWhiteSpace(publicKey)&&!string.IsNullOrWhiteSpace(subject))
            { _=CreateVapidAuthorization("https://fcm.googleapis.com",privateKey,publicKey,subject);IsConfigured=true; }
        }
        catch(Exception ex) when(ex is CryptographicException or FormatException or ArgumentException){IsConfigured=false;}
    }

    public async Task<WebPushResult> SendGenericAsync(Guid deliveryId,string endpoint, string publicKey, string authSecret, int reminderCount, string taskUrl, CancellationToken ct)
    {
        var privatePem=configuration["VapidPrivateKey"];
        var subject=configuration["VapidSubject"];
        var configuredPublic=configuration["VapidPublicKey"];
        if(!IsConfigured||string.IsNullOrWhiteSpace(privatePem)||string.IsNullOrWhiteSpace(subject)||string.IsNullOrWhiteSpace(configuredPublic))
            return new(false,"not_configured","VAPID sender configuration is missing.");
        try
        {
            var payload=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { count=reminderCount, tag="task-reminder-"+deliveryId.ToString("N"), url=reminderCount==1?taskUrl:"/account" }));
            var encrypted=Encrypt(payload,Decode(publicKey),Decode(authSecret),null,null,null);
            using var request=new HttpRequestMessage(HttpMethod.Post,endpoint);
            request.Headers.TryAddWithoutValidation("TTL","3600");
            request.Headers.TryAddWithoutValidation("Urgency","normal");
            request.Headers.TryAddWithoutValidation("Authorization",CreateVapidAuthorization(endpoint,privatePem,configuredPublic,subject));
            request.Content=new ByteArrayContent(encrypted);
            request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
            request.Content.Headers.TryAddWithoutValidation("Content-Encoding","aes128gcm");
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            if(response.IsSuccessStatusCode)return new(true,"accepted",null);
            var status=(int)response.StatusCode;
            return new(false,status is 404 or 410?"expired":status==429||status>=500?"retryable":"rejected",$"Push service returned HTTP {status}.");
        }
        catch(Exception ex) when(ex is CryptographicException or FormatException or HttpRequestException or ArgumentException)
        { return new(false,ex is HttpRequestException?"delivery_unknown":"failed",ex.Message); }
    }

    private static byte[] Encrypt(byte[] plaintext,byte[] uaPublic,byte[] auth,byte[]? asPrivate,byte[]? asPublic,byte[]? forcedSalt)
    {
        if(uaPublic.Length!=65||uaPublic[0]!=4||auth.Length!=16)throw new CryptographicException("Invalid Web Push subscription keys.");
        var ua=ECDiffieHellman.Create(new ECParameters{Curve=ECCurve.NamedCurves.nistP256,Q=new ECPoint{X=uaPublic[1..33],Y=uaPublic[33..65]}});
        using var app=asPrivate is null?ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256):ECDiffieHellman.Create(new ECParameters{Curve=ECCurve.NamedCurves.nistP256,D=asPrivate,Q=new ECPoint{X=asPublic![1..33],Y=asPublic[33..65]}});
        var appPublic=app.ExportParameters(false).Q;
        var appBytes=new byte[65];appBytes[0]=4;Buffer.BlockCopy(appPublic.X!,0,appBytes,1,32);Buffer.BlockCopy(appPublic.Y!,0,appBytes,33,32);
        var shared=app.DeriveRawSecretAgreement(ua.PublicKey);
        var ikm=Hkdf(auth,shared,Combine(Encoding.ASCII.GetBytes("WebPush: info\0"),uaPublic,appBytes),32);
        var salt=forcedSalt??RandomNumberGenerator.GetBytes(16);
        var cek=Hkdf(salt,ikm,Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"),16);
        var nonce=Hkdf(salt,ikm,Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"),12);
        var record=new byte[plaintext.Length+1];Buffer.BlockCopy(plaintext,0,record,0,plaintext.Length);record[^1]=2;
        var cipher=new byte[record.Length];var tag=new byte[16];
        using(var aes=new AesGcm(cek,16))aes.Encrypt(nonce,record,cipher,tag);
        var result=new byte[16+4+1+appBytes.Length+cipher.Length+tag.Length];var at=0;
        Buffer.BlockCopy(salt,0,result,at,16);at+=16;BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(at,4),4096);at+=4;
        result[at++]=65;Buffer.BlockCopy(appBytes,0,result,at,65);at+=65;Buffer.BlockCopy(cipher,0,result,at,cipher.Length);at+=cipher.Length;Buffer.BlockCopy(tag,0,result,at,tag.Length);
        CryptographicOperations.ZeroMemory(shared);CryptographicOperations.ZeroMemory(ikm);CryptographicOperations.ZeroMemory(cek);CryptographicOperations.ZeroMemory(nonce);
        return result;
    }

    private static string CreateVapidAuthorization(string endpoint,string pem,string configuredPublic,string subject)
    {
        using var key=ECDsa.Create();
        if(pem.StartsWith("-----BEGIN",StringComparison.Ordinal))key.ImportFromPem(pem);
        else key.ImportPkcs8PrivateKey(Convert.FromBase64String(pem),out _);
        var header=Base64Url(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
        var origin=new Uri(endpoint).GetLeftPart(UriPartial.Authority);
        var claims=Base64Url(JsonSerializer.SerializeToUtf8Bytes(new{aud=origin,exp=DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds(),sub=subject}));
        var unsigned=header+"."+claims;var signature=key.SignData(Encoding.ASCII.GetBytes(unsigned),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        if(signature.Length!=64)throw new CryptographicException("VAPID key must use P-256.");
        var publicKey=key.ExportParameters(false);var raw=new byte[65];raw[0]=4;Buffer.BlockCopy(publicKey.Q.X!,0,raw,1,32);Buffer.BlockCopy(publicKey.Q.Y!,0,raw,33,32);
        if(!CryptographicOperations.FixedTimeEquals(Decode(configuredPublic),raw))throw new CryptographicException("VAPID public and private keys do not match.");
        return "vapid t="+unsigned+"."+Base64Url(signature)+", k="+Base64Url(raw);
    }

    private static byte[] Hkdf(byte[] salt,byte[] ikm,byte[] info,int length)
    {
        using var extract=new HMACSHA256(salt);var prk=extract.ComputeHash(ikm);var output=new byte[length];var previous=Array.Empty<byte>();var offset=0;byte counter=1;
        while(offset<length){using var expand=new HMACSHA256(prk);var block=expand.ComputeHash(Combine(previous,info,[counter++]));var take=Math.Min(block.Length,length-offset);Buffer.BlockCopy(block,0,output,offset,take);offset+=take;previous=block;}
        CryptographicOperations.ZeroMemory(prk);return output;
    }
    private static byte[] Combine(params byte[][] parts){var result=new byte[parts.Sum(p=>p.Length)];var offset=0;foreach(var part in parts){Buffer.BlockCopy(part,0,result,offset,part.Length);offset+=part.Length;}return result;}
    private static byte[] Decode(string value)=>Convert.FromBase64String(value.Replace('-','+').Replace('_','/')+new string('=',(4-value.Length%4)%4));
    private static string Base64Url(byte[] value)=>Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
}

public sealed record WebPushResult(bool Accepted,string Status,string? Error);
