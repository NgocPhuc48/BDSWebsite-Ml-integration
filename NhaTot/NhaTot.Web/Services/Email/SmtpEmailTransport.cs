using System.Globalization;
using System.Net.Mail;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Email;

public sealed class SmtpEmailTransport : ISmtpEmailTransport
{
    private static readonly Regex AuthHeaderSecretRegex = new(
        @"(AUTH\s+(?:PLAIN|LOGIN)\s+)(\S+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public async Task<SmtpSendResult> SendAsync(
        EmailMessagePayload payload,
        SmtpOptions options,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(options.Host) || options.Port <= 0)
        {
            return new SmtpSendResult(SmtpSendOutcome.PermanentFailure, null, "SMTP host or port is not configured.", null);
        }

        var rawFrom = options.ResolveFromAddress();
        if (!TryValidateAddress(rawFrom, out var fromAddress)
            || !TryValidateAddress(payload.ToEmail, out var toAddress))
        {
            return new SmtpSendResult(SmtpSendOutcome.PermanentFailure, null, "Invalid sender or recipient email address.", null);
        }

        if (ContainsControlChars(options.FromName)
            || ContainsControlChars(payload.ToName)
            || ContainsControlChars(payload.Subject)
            || ContainsControlChars(payload.MessageId))
        {
            return new SmtpSendResult(SmtpSendOutcome.PermanentFailure, null, "Email header contains invalid control or CR/LF characters.", null);
        }

        if (!TryNormalizeMessageId(payload.MessageId, out var normalizedMessageId))
        {
            return new SmtpSendResult(SmtpSendOutcome.PermanentFailure, null, "Invalid RFC 5322 Message-ID.", null);
        }

        var timeoutSeconds = Math.Max(1, options.TimeoutSeconds);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var opCt = timeoutCts.Token;

        var dataTerminatorSent = false;
        Stream? activeStream = null;
        StreamReader? reader = null;
        StreamWriter? writer = null;

        try
        {
            using var tcp = new TcpClient { NoDelay = true };
            await tcp.ConnectAsync(options.Host.Trim(), options.Port, opCt);

            activeStream = tcp.GetStream();
            var implicitTls = options.Port == 465 || (options.UseTls && !options.UseStartTls);
            if (implicitTls)
            {
                var ssl = new SslStream(activeStream, leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = options.Host.Trim()
                }, opCt);
                activeStream = ssl;
            }

            reader = CreateReader(activeStream);
            writer = CreateWriter(activeStream);

            var greeting = await ReadSmtpResponseAsync(reader, opCt);
            if (greeting is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during greeting.", null);
            }
            if (greeting.Code != 220)
            {
                return ClassifyPreDataFailure(greeting, options);
            }

            var ehloHost = ResolveEhloHost(fromAddress);
            var ehloResp = await SendCommandAsync(writer, reader, $"EHLO {ehloHost}", opCt);
            if (ehloResp is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during EHLO.", null);
            }
            if (ehloResp.Code is 500 or 502)
            {
                ehloResp = await SendCommandAsync(writer, reader, $"HELO {ehloHost}", opCt);
                if (ehloResp is null)
                {
                    return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during HELO.", null);
                }
            }
            if (ehloResp.Code is < 200 or >= 300)
            {
                return ClassifyPreDataFailure(ehloResp, options);
            }

            if (!implicitTls && options.UseStartTls)
            {
                if (!HasCapability(ehloResp.Lines, "STARTTLS"))
                {
                    return new SmtpSendResult(
                        SmtpSendOutcome.PermanentFailure,
                        ehloResp.Text,
                        "Remote SMTP server does not advertise required STARTTLS capability.",
                        null);
                }

                var startTlsResp = await SendCommandAsync(writer, reader, "STARTTLS", opCt);
                if (startTlsResp is null)
                {
                    return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during STARTTLS.", null);
                }
                if (startTlsResp.Code != 220)
                {
                    return ClassifyPreDataFailure(startTlsResp, options);
                }

                var ssl = new SslStream(activeStream, leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = options.Host.Trim()
                }, opCt);
                activeStream = ssl;
                reader = CreateReader(activeStream);
                writer = CreateWriter(activeStream);

                ehloResp = await SendCommandAsync(writer, reader, $"EHLO {ehloHost}", opCt);
                if (ehloResp is null)
                {
                    return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection after STARTTLS EHLO.", null);
                }
                if (ehloResp.Code is < 200 or >= 300)
                {
                    return ClassifyPreDataFailure(ehloResp, options);
                }
            }

            if (!string.IsNullOrWhiteSpace(options.Username))
            {
                var authFailure = await AuthenticateAsync(writer, reader, ehloResp.Lines, options, opCt);
                if (authFailure is not null)
                {
                    return authFailure;
                }
            }

            var mailFromResp = await SendCommandAsync(writer, reader, $"MAIL FROM:<{fromAddress}>", opCt);
            if (mailFromResp is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during MAIL FROM.", null);
            }
            if (mailFromResp.Code is < 200 or >= 300)
            {
                return ClassifyPreDataFailure(mailFromResp, options);
            }

            var rcptToResp = await SendCommandAsync(writer, reader, $"RCPT TO:<{toAddress}>", opCt);
            if (rcptToResp is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during RCPT TO.", null);
            }
            if (rcptToResp.Code is < 200 or >= 300)
            {
                return ClassifyPreDataFailure(rcptToResp, options);
            }

            var dataResp = await SendCommandAsync(writer, reader, "DATA", opCt);
            if (dataResp is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during DATA.", null);
            }
            if (dataResp.Code != 354)
            {
                return ClassifyPreDataFailure(dataResp, options);
            }

            await WriteMimeMessageAsync(writer, options, fromAddress, toAddress, payload, normalizedMessageId, opCt);
            await writer.WriteAsync("\r\n.\r\n");
            await writer.FlushAsync(opCt);
            await activeStream.FlushAsync(opCt);
            dataTerminatorSent = true;

            var ackResp = await ReadSmtpResponseAsync(reader, opCt);
            if (ackResp is null)
            {
                return new SmtpSendResult(
                    SmtpSendOutcome.AmbiguousDisconnect,
                    null,
                    "Connection closed after DATA terminator before SMTP 250 OK.",
                    null);
            }

            if (ackResp.Code is >= 200 and < 300)
            {
                await TryQuitAsync(writer);
                return new SmtpSendResult(SmtpSendOutcome.Sent, ackResp.Text, null, DateTime.UtcNow);
            }

            await TryQuitAsync(writer);
            if (ackResp.Code is >= 400 and < 500)
            {
                return new SmtpSendResult(
                    SmtpSendOutcome.TransientFailure,
                    ackResp.Text,
                    RedactSecrets($"SMTP {ackResp.Code}: {ackResp.Text}", options),
                    null);
            }

            return new SmtpSendResult(
                SmtpSendOutcome.PermanentFailure,
                ackResp.Text,
                RedactSecrets($"SMTP {ackResp.Code}: {ackResp.Text}", options),
                null);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or AuthenticationException or OperationCanceledException)
        {
            if (dataTerminatorSent)
            {
                return new SmtpSendResult(
                    SmtpSendOutcome.AmbiguousDisconnect,
                    null,
                    "Connection lost or timed out after DATA terminator before SMTP 250 OK.",
                    null);
            }

            return new SmtpSendResult(
                SmtpSendOutcome.TransientFailure,
                null,
                RedactSecrets($"SMTP transport error before DATA completion: {ex.GetType().Name}: {ex.Message}", options),
                null);
        }
    }

    internal static string RedactSecrets(string? text, SmtpOptions options, int maxLength = 1000)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sanitized = AuthHeaderSecretRegex.Replace(text, "$1[REDACTED]");

        var secretCandidates = new List<string>();
        if (!string.IsNullOrEmpty(options.Password))
        {
            secretCandidates.Add(options.Password);
            secretCandidates.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(options.Password)));
        }
        if (!string.IsNullOrEmpty(options.Username))
        {
            secretCandidates.Add(options.Username);
            secretCandidates.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(options.Username)));
        }
        if (!string.IsNullOrEmpty(options.Username) || !string.IsNullOrEmpty(options.Password))
        {
            secretCandidates.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes($"\0{options.Username}\0{options.Password}")));
        }

        foreach (var secret in secretCandidates.Where(s => s.Length >= 2))
        {
            sanitized = sanitized.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        }

        sanitized = sanitized.Trim();
        return sanitized.Length > maxLength ? sanitized[..maxLength] : sanitized;
    }

    private static async Task<SmtpSendResult?> AuthenticateAsync(
        StreamWriter writer,
        StreamReader reader,
        IReadOnlyList<string> ehloLines,
        SmtpOptions options,
        CancellationToken ct)
    {
        var authMechanisms = ParseAuthMechanisms(ehloLines);
        var usePlain = authMechanisms.Contains("PLAIN") || authMechanisms.Count == 0;

        if (usePlain)
        {
            var plainBytes = Encoding.UTF8.GetBytes($"\0{options.Username}\0{options.Password}");
            var plainB64 = Convert.ToBase64String(plainBytes);
            var resp = await SendCommandAsync(writer, reader, $"AUTH PLAIN {plainB64}", ct);
            if (resp is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during AUTH PLAIN.", null);
            }
            if (resp.Code == 334)
            {
                resp = await SendCommandAsync(writer, reader, plainB64, ct);
                if (resp is null)
                {
                    return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during AUTH PLAIN response.", null);
                }
            }
            if (resp.Code == 235)
            {
                return null;
            }
            return ClassifyAuthFailure(resp, options);
        }

        if (authMechanisms.Contains("LOGIN"))
        {
            var start = await SendCommandAsync(writer, reader, "AUTH LOGIN", ct);
            if (start is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during AUTH LOGIN.", null);
            }
            if (start.Code != 334)
            {
                return ClassifyAuthFailure(start, options);
            }

            var userResp = await SendCommandAsync(
                writer,
                reader,
                Convert.ToBase64String(Encoding.UTF8.GetBytes(options.Username)),
                ct);
            if (userResp is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during AUTH LOGIN username.", null);
            }
            if (userResp.Code != 334)
            {
                return ClassifyAuthFailure(userResp, options);
            }

            var passResp = await SendCommandAsync(
                writer,
                reader,
                Convert.ToBase64String(Encoding.UTF8.GetBytes(options.Password)),
                ct);
            if (passResp is null)
            {
                return new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP server closed connection during AUTH LOGIN password.", null);
            }
            if (passResp.Code == 235)
            {
                return null;
            }
            return ClassifyAuthFailure(passResp, options);
        }

        return new SmtpSendResult(
            SmtpSendOutcome.PermanentFailure,
            null,
            "SMTP server does not advertise supported AUTH mechanism (PLAIN or LOGIN).",
            null);
    }

    private static SmtpSendResult ClassifyAuthFailure(SmtpResponse resp, SmtpOptions options)
    {
        var outcome = resp.Code is >= 400 and < 500
            ? SmtpSendOutcome.TransientFailure
            : SmtpSendOutcome.PermanentFailure;
        return new SmtpSendResult(
            outcome,
            resp.Text,
            RedactSecrets($"SMTP authentication failed ({resp.Code}): {resp.Text}", options),
            null);
    }

    private static SmtpSendResult ClassifyPreDataFailure(SmtpResponse resp, SmtpOptions options)
    {
        var outcome = resp.Code is >= 400 and < 500
            ? SmtpSendOutcome.TransientFailure
            : SmtpSendOutcome.PermanentFailure;
        return new SmtpSendResult(
            outcome,
            resp.Text,
            RedactSecrets($"SMTP {resp.Code}: {resp.Text}", options),
            null);
    }

    private static async Task WriteMimeMessageAsync(
        StreamWriter writer,
        SmtpOptions options,
        string fromAddress,
        string toAddress,
        EmailMessagePayload payload,
        string messageId,
        CancellationToken ct)
    {
        var headerLines = new[]
        {
            $"Date: {DateTimeOffset.UtcNow.ToString("r", CultureInfo.InvariantCulture)}",
            $"From: {FormatMailboxHeader(options.FromName, fromAddress)}",
            $"To: {FormatMailboxHeader(payload.ToName, toAddress)}",
            $"Subject: {EncodeRfc2047Subject(payload.Subject ?? string.Empty)}",
            $"Message-ID: {messageId}",
            "MIME-Version: 1.0",
            "Content-Type: text/html; charset=utf-8",
            "Content-Transfer-Encoding: base64"
        };

        foreach (var headerLine in headerLines)
        {
            // Folded headers already use \r\n ; write each physical line with RFC 5321 dot-stuffing.
            var physicalLines = headerLine.Split("\r\n", StringSplitOptions.None);
            foreach (var line in physicalLines)
            {
                ct.ThrowIfCancellationRequested();
                await writer.WriteAsync(DotStuffLine(line));
                await writer.WriteAsync("\r\n");
            }
        }

        await writer.WriteAsync("\r\n");

        var bodyBytes = Encoding.UTF8.GetBytes(payload.BodyHtml ?? string.Empty);
        var base64 = Convert.ToBase64String(bodyBytes);
        for (int offset = 0; offset < base64.Length; offset += 76)
        {
            ct.ThrowIfCancellationRequested();
            var len = Math.Min(76, base64.Length - offset);
            var chunk = base64.Substring(offset, len);
            await writer.WriteAsync(DotStuffLine(chunk));
            if (offset + len < base64.Length)
            {
                await writer.WriteAsync("\r\n");
            }
        }
    }

    private static string DotStuffLine(string line) =>
        line.StartsWith('.') ? "." + line : line;

    private static string FormatMailboxHeader(string? displayName, string address)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return $"<{address}>";
        }

        var trimmed = displayName.Trim();
        if (IsPrintableAscii(trimmed) && !trimmed.Contains('"') && !trimmed.Contains('\\'))
        {
            return $"\"{trimmed}\" <{address}>";
        }

        var encodedName = EncodeRfc2047Utf8Base64(trimmed);
        return $"{encodedName} <{address}>";
    }

    internal static string EncodeRfc2047Subject(string subject)
    {
        if (string.IsNullOrEmpty(subject))
        {
            return string.Empty;
        }

        if (IsPrintableAscii(subject) && subject.Length <= 70)
        {
            return subject;
        }

        return EncodeRfc2047Utf8Base64(subject);
    }

    private static string EncodeRfc2047Utf8Base64(string text)
    {
        const int maxChunkBytes = 45; // 45 bytes -> 60 base64 chars -> 72 total encoded-word chars
        var chunks = new List<string>();
        var byteBuffer = new List<byte>(maxChunkBytes);
        Span<byte> runeBytes = stackalloc byte[4];

        foreach (var rune in text.EnumerateRunes())
        {
            var written = rune.EncodeToUtf8(runeBytes);
            if (byteBuffer.Count > 0 && byteBuffer.Count + written > maxChunkBytes)
            {
                chunks.Add($"=?utf-8?B?{Convert.ToBase64String(byteBuffer.ToArray())} ?=".Replace(" ?=", "?="));
                byteBuffer.Clear();
            }

            for (int i = 0; i < written; i++)
            {
                byteBuffer.Add(runeBytes[i]);
            }
        }

        if (byteBuffer.Count > 0)
        {
            chunks.Add($"=?utf-8?B?{Convert.ToBase64String(byteBuffer.ToArray())} ?=".Replace(" ?=", "?="));
        }

        return string.Join("\r\n ", chunks);
    }

    private static bool IsPrintableAscii(string value)
    {
        foreach (var ch in value)
        {
            if (ch < 0x20 || ch > 0x7E)
            {
                return false;
            }
        }
        return true;
    }

    private static bool ContainsControlChars(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }
        return value.IndexOfAny(['\r', '\n', '\0']) >= 0;
    }

    private static bool TryValidateAddress(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || ContainsControlChars(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains('<') || trimmed.Contains('>'))
        {
            return false;
        }

        if (!MailAddress.TryCreate(trimmed, out var parsed))
        {
            return false;
        }

        normalized = parsed.Address;
        return string.Equals(normalized, trimmed, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNormalizeMessageId(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || ContainsControlChars(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (!trimmed.StartsWith('<'))
        {
            trimmed = "<" + trimmed;
        }
        if (!trimmed.EndsWith('>'))
        {
            trimmed += ">";
        }

        if (trimmed.Length < 5 || trimmed.Length > 255 || !IsPrintableAscii(trimmed) || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (trimmed.IndexOf('<', 1) >= 0 || trimmed.IndexOf('>') != trimmed.Length - 1)
        {
            return false;
        }

        normalized = trimmed;
        return true;
    }

    private static string ResolveEhloHost(string fromAddress)
    {
        var at = fromAddress.IndexOf('@');
        if (at >= 0 && at + 1 < fromAddress.Length)
        {
            var domain = fromAddress[(at + 1)..].Trim();
            if (!string.IsNullOrWhiteSpace(domain) && IsPrintableAscii(domain) && !domain.Any(char.IsWhiteSpace))
            {
                return domain;
            }
        }
        return "localhost";
    }

    private static bool HasCapability(IReadOnlyList<string> ehloLines, string capability)
    {
        foreach (var line in ehloLines)
        {
            if (line.Equals(capability, StringComparison.OrdinalIgnoreCase)
                || line.StartsWith(capability + " ", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static HashSet<string> ParseAuthMechanisms(IReadOnlyList<string> ehloLines)
    {
        var mechanisms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in ehloLines)
        {
            if (line.StartsWith("AUTH ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("AUTH=", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[5..];
                foreach (var token in rest.Split([' ', '\t', '='], StringSplitOptions.RemoveEmptyEntries))
                {
                    mechanisms.Add(token.Trim());
                }
            }
        }
        return mechanisms;
    }

    private static StreamReader CreateReader(Stream stream) =>
        new(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

    private static StreamWriter CreateWriter(Stream stream) =>
        new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 4096, leaveOpen: true)
        {
            NewLine = "\r\n",
            AutoFlush = false
        };

    private static async Task<SmtpResponse?> SendCommandAsync(
        StreamWriter writer,
        StreamReader reader,
        string command,
        CancellationToken ct)
    {
        await writer.WriteAsync(command);
        await writer.WriteAsync("\r\n");
        await writer.FlushAsync(ct);
        return await ReadSmtpResponseAsync(reader, ct);
    }

    private static async Task TryQuitAsync(StreamWriter writer)
    {
        try
        {
            await writer.WriteAsync("QUIT\r\n");
            await writer.FlushAsync();
        }
        catch
        {
            // Best-effort QUIT
        }
    }

    private static async Task<SmtpResponse?> ReadSmtpResponseAsync(StreamReader reader, CancellationToken ct)
    {
        int? code = null;
        var lines = new List<string>();

        while (true)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null)
            {
                return null;
            }

            if (line.Length < 3
                || !char.IsDigit(line[0])
                || !char.IsDigit(line[1])
                || !char.IsDigit(line[2]))
            {
                return new SmtpResponse(0, [line], line);
            }

            var lineCode = (line[0] - '0') * 100 + (line[1] - '0') * 10 + (line[2] - '0');
            code ??= lineCode;

            var payload = line.Length > 4 ? line[4..] : string.Empty;
            lines.Add(payload);

            if (line.Length == 3 || line[3] == ' ')
            {
                return new SmtpResponse(code.Value, lines, line);
            }
        }
    }

    private sealed record SmtpResponse(int Code, IReadOnlyList<string> Lines, string Text);
}
