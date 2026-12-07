using System.Net;
using System.Net.Mail;

namespace NhaTot.Web.Services.Contracts;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseTls { get; set; } = true;
    public bool UseStartTls { get; set; } = true;
    public string From { get; set; } = "";
    public string FromEmail { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Nhà Tốt";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxAttempts { get; set; } = 5;
    public int BaseRetryDelaySeconds { get; set; } = 3;
    public int WorkerPollSeconds { get; set; } = 2;
    public int LockTimeoutSeconds { get; set; } = 120;
    public int DailyMaxEmailsPerRecipient { get; set; } = 10;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) &&
        Port > 0 &&
        !string.IsNullOrWhiteSpace(ResolveFromAddress());

    public string ResolveFromAddress()
    {
        var candidates = new[] { FromAddress, FromEmail, From };
        foreach (var candidate in candidates)
        {
            var extracted = ExtractEmailAddress(candidate);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                return extracted;
            }
        }

        return IsLoopbackHost(Host) ? "noreply@nhatot.local" : string.Empty;
    }

    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            trimmed = trimmed[1..^1];
        }

        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(trimmed, "::1", StringComparison.Ordinal))
        {
            return true;
        }

        return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
    }

    private static string ExtractEmailAddress(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains('\r') || trimmed.Contains('\n'))
        {
            return string.Empty;
        }

        var lt = trimmed.IndexOf('<');
        var gt = trimmed.LastIndexOf('>');
        if (lt >= 0 && gt > lt)
        {
            trimmed = trimmed[(lt + 1)..gt].Trim();
        }

        return MailAddress.TryCreate(trimmed, out var addr) ? addr.Address : string.Empty;
    }
}
