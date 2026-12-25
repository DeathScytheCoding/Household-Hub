using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Npgsql;

public static class RequestGuardChecks
{
    public static void Run()
    {
        Require(RequestGuards.ClientKey(IPAddress.Parse("::ffff:192.0.2.7")) == "192.0.2.7", "IPv4 and IPv4-mapped addresses share a limit");
        Require(RequestGuards.ClientKey(IPAddress.Parse("2001:db8:1:2:aaaa::1")) == RequestGuards.ClientKey(IPAddress.Parse("2001:db8:1:2:bbbb::9")), "addresses in one IPv6 /64 share a limit");
        Require(RequestGuards.ClientKey(IPAddress.Parse("2001:db8:1:2::1")) != RequestGuards.ClientKey(IPAddress.Parse("2001:db8:1:3::1")), "different IPv6 networks have separate limits");

        Require(RequestGuards.ValidForm(Form(("title", "Clean gutters"), ("description", "Line one\r\n\tLine two"))), "ordinary text is accepted");
        Require(!RequestGuards.ValidForm(Form(("title", "a\0b"))), "a NUL character is rejected");
        Require(RequestGuards.ValidForm(Form(("newPassword", "a\0b"))), "passwords may hold any character");
        Require(!RequestGuards.ValidForm(Form(("id", new StringValues(["1", "2"])))), "a repeated field is rejected");
        Require(RequestGuards.IsSingleLine("Café 🏡") && !RequestGuards.IsSingleLine("a\nb") && !RequestGuards.IsSingleLine("a\u001bb"), "names must be one line without control characters");

        Require(RequestGuards.StatusFor(new BadHttpRequestException("large", 413)) == 413, "request errors keep their status");
        Require(RequestGuards.StatusFor(new InvalidDataException()) == 400, "an unreadable form is a client error");
        Require(RequestGuards.StatusFor(new NpgsqlException("down")) == 503, "a lost database is reported as unavailable");
        Require(RequestGuards.StatusFor(new PostgresException("x", "ERROR", "ERROR", "42P01")) == 500, "a failed query is a server error");
        Console.WriteLine("PASS: request limits, form checks, and error statuses.");
    }

    private static FormCollection Form(params (string Name, StringValues Value)[] fields) => new(fields.ToDictionary(field => field.Name, field => field.Value));

    private static void Require(bool condition, string check)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Request guard check failed: {check}.");
        }
    }
}
