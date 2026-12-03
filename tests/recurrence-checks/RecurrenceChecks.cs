using Xunit;
using System.Reflection;
using System.Text;

public sealed class RecurrenceChecks
{
    [Fact]
    public void WebPushEncryptionMatchesRfc8291TestVector()
    {
        static byte[] B64(string value)=>Convert.FromBase64String(value.Replace('-','+').Replace('_','/')+new string('=',(4-value.Length%4)%4));
        var uaPublic=B64("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4");
        var asPublic=B64("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        var method=typeof(WebPushSender).GetMethod("Encrypt",BindingFlags.NonPublic|BindingFlags.Static)!;
        var encrypted=(byte[])method.Invoke(null,[Encoding.ASCII.GetBytes("When I grow up, I want to be a watermelon"),uaPublic,B64("BTBZMqHH6r4Tts7J_aSIgg"),B64("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"),asPublic,B64("DGv6ra1nlYgDCS1FRnbzlw")])!;
        var expected=B64("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN");
        Assert.Equal(expected,encrypted);
    }

    [Fact]
    public void VapidAuthorizationSignsAudienceAndMatchesConfiguredPublicKey()
    {
        using var key=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var parameters=key.ExportParameters(false);var raw=new byte[65];raw[0]=4;
        Buffer.BlockCopy(parameters.Q.X!,0,raw,1,32);Buffer.BlockCopy(parameters.Q.Y!,0,raw,33,32);
        static string B64Url(byte[] value)=>Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
        static byte[] Decode(string value)=>Convert.FromBase64String(value.Replace('-','+').Replace('_','/')+new string('=',(4-value.Length%4)%4));
        var sign=typeof(WebPushSender).GetMethod("CreateVapidAuthorization",BindingFlags.NonPublic|BindingFlags.Static)!;
        var authorization=(string)sign.Invoke(null,["https://push.services.mozilla.com/send/token",Convert.ToBase64String(key.ExportPkcs8PrivateKey()),B64Url(raw),"mailto:owner@example.test"])!;
        var jwt=authorization["vapid t=".Length..].Split(", k=")[0].Split('.');
        Assert.Equal(3,jwt.Length);
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes(jwt[0]+"."+jwt[1]),Decode(jwt[2]),System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        using var claims=System.Text.Json.JsonDocument.Parse(Decode(jwt[1]));
        Assert.Equal("https://push.services.mozilla.com",claims.RootElement.GetProperty("aud").GetString());
        Assert.True(claims.RootElement.GetProperty("exp").GetInt64()>DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Assert.Contains(B64Url(raw),authorization,StringComparison.Ordinal);
    }

    [Fact]
    public void QuietHoursSameDayDefersToEnd()
    {
        var zone=TimeZoneInfo.Utc;
        var due=new DateTimeOffset(2025,1,1,22,0,0,TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2025,1,2,7,0,0,TimeSpan.Zero),
            ReminderTiming.DeferForQuietHours(due,new TimeOnly(21,0),new TimeOnly(7,0),zone));
    }

    [Fact]
    public void DateOnlyReminderInDstGapMovesToFirstValidTime()
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        Assert.Equal(new DateTimeOffset(2025,3,9,7,0,0,TimeSpan.Zero),ReminderTiming.ResolveLocalReminder(new DateTime(2025,3,9,2,30,0),zone));
    }

    [Fact]
    public void DateOnlyReminderInDstOverlapUsesEarlierInstant()
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        Assert.Equal(new DateTimeOffset(2025,11,2,5,30,0,TimeSpan.Zero),ReminderTiming.ResolveLocalReminder(new DateTime(2025,11,2,1,30,0),zone));
    }

    [Fact]
    public void DateOnlyReminderUsesConfiguredTimeAndOffsetInScheduleZone()
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        Assert.Equal(new DateTimeOffset(2025,6,1,11,30,0,TimeSpan.Zero),ReminderTiming.Schedule(new DateOnly(2025,6,2),null,new TimeOnly(7,30),1440,zone));
        Assert.Equal(new DateTimeOffset(2025,6,2,13,0,0,TimeSpan.Zero),ReminderTiming.Schedule(new DateOnly(2025,6,2),new TimeOnly(10,0),null,60,zone));
        Assert.Equal(new DateTimeOffset(2025,6,2,13,0,0,TimeSpan.Zero),ReminderTiming.Schedule(new DateOnly(2025,6,2),null,null,0,zone));
    }

    [Fact]
    public void QuietHoursOvernightDefersMorningReminderToTodaysEnd()
    {
        var due=new DateTimeOffset(2025,1,2,6,0,0,TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2025,1,2,7,0,0,TimeSpan.Zero),
            ReminderTiming.DeferForQuietHours(due,new TimeOnly(21,0),new TimeOnly(7,0),TimeZoneInfo.Utc));
    }

    [Fact]
    public void QuietHoursEndInDstGapMovesToFirstValidTime()
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var due=new DateTimeOffset(2025,3,9,6,0,0,TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2025,3,9,7,0,0,TimeSpan.Zero),
            ReminderTiming.DeferForQuietHours(due,new TimeOnly(1,0),new TimeOnly(2,30),zone));
    }

    [Fact]
    public void MonthlyThirtyFirstClampsWithoutDrifting()
    {
        var rule=new RecurrenceRule("monthly",1,new DateOnly(2025,1,31),null,"UTC",null);
        Assert.Equal(new DateOnly(2025,2,28),Recurrence.DateAt(rule,1));
        Assert.Equal(new DateOnly(2025,3,31),Recurrence.DateAt(rule,2));
    }

    [Fact]
    public void LeapDayYearlyClampsWithoutDrifting()
    {
        var rule=new RecurrenceRule("yearly",1,new DateOnly(2024,2,29),null,"UTC",null);
        Assert.Equal(new DateOnly(2025,2,28),Recurrence.DateAt(rule,1));
        Assert.Equal(new DateOnly(2028,2,29),Recurrence.DateAt(rule,4));
    }

    [Fact]
    public void WeeklyCadenceDoesNotDependOnCompletionDate()
    {
        var rule=new RecurrenceRule("weekly",1,new DateOnly(2026,11,30),new TimeOnly(9,0),"America/Indianapolis",null);
        Assert.Equal(new DateOnly(2026,12,7),Recurrence.DateAt(rule,1));
    }

    [Fact]
    public void DaylightSavingGapMovesToFirstValidTime()
    {
        var rule=new RecurrenceRule("yearly",1,new DateOnly(2026,3,8),new TimeOnly(2,30),"America/Indianapolis",null);
        var occurrence=Recurrence.At(rule,0,TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));
        Assert.Equal(new DateOnly(2026,3,8),occurrence.Date);
        Assert.Equal(new DateTimeOffset(2026,3,8,7,0,0,TimeSpan.Zero),occurrence.DueAt);
    }

    [Fact]
    public void DaylightSavingOverlapSelectsEarlierInstant()
    {
        var rule=new RecurrenceRule("yearly",1,new DateOnly(2026,11,1),new TimeOnly(1,30),"America/Indianapolis",null);
        var occurrence=Recurrence.At(rule,0,TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));
        Assert.Equal(new DateTimeOffset(2026,11,1,5,30,0,TimeSpan.Zero),occurrence.DueAt);
    }

    [Fact]
    public void ValidationRequiresAnAnchorAndBoundedInterval()
    {
        Assert.NotEmpty(Recurrence.Validate("weekly",1,null,null,null));
        Assert.NotEmpty(Recurrence.Validate("custom-days",1000,new DateOnly(2026,1,1),null,null));
        Assert.Empty(Recurrence.Validate("custom-days",3,new DateOnly(2026,1,1),null,new DateOnly(2026,1,10)));
    }

    [Fact]
    public void CustomMonthlyIntervalUsesOriginalAnchorDay()
    {
        var rule=new RecurrenceRule("custom-months",2,new DateOnly(2025,1,31),null,"UTC",null);
        Assert.Equal(new DateOnly(2025,3,31),Recurrence.DateAt(rule,1));
        Assert.Equal(new DateOnly(2025,5,31),Recurrence.DateAt(rule,2));
    }

    [Fact]
    public void CustomDayWeekAndYearIntervalsUseCalendarAnchors()
    {
        var anchor = new DateOnly(2024, 2, 29);
        Assert.Equal(new DateOnly(2024, 3, 2), Recurrence.DateAt(new("custom-days", 2, anchor, null, "UTC", null), 1));
        Assert.Equal(new DateOnly(2024, 3, 14), Recurrence.DateAt(new("custom-weeks", 2, anchor, null, "UTC", null), 1));
        var years = new RecurrenceRule("custom-years", 2, anchor, null, "UTC", null);
        Assert.Equal(new DateOnly(2026, 2, 28), Recurrence.DateAt(years, 1));
        Assert.Equal(new DateOnly(2028, 2, 29), Recurrence.DateAt(years, 2));
    }

    [Fact]
    public void EndDateBeforeAnchorIsRejected()
    {
        Assert.NotEmpty(Recurrence.Validate("daily", 1, new DateOnly(2026, 5, 2), null, new DateOnly(2026, 5, 1)));
    }

    [Fact]
    public void DateOnlyOccurrenceResolvesToLocalMidnight()
    {
        var rule=new RecurrenceRule("daily",1,new DateOnly(2026,6,10),null,"America/Indianapolis",null);
        var item=Recurrence.At(rule,0,TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));
        Assert.Null(item.Time);
        Assert.Equal(new DateTimeOffset(2026,6,10,4,0,0,TimeSpan.Zero),item.DueAt);
    }
}
