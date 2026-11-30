using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace CrawlNotifyE2EChecks.Fixtures;

public enum SmtpFaultKind
{
    Transient421,
    Transient450,
    Permanent550,
    DropAfterDataBeforeAck
}

public sealed record SmtpFaultRule(SmtpFaultKind Kind, string? CustomMessage = null);

public sealed record CapturedEmail(
    string MailFrom,
    IReadOnlyList<string> RcptTo,
    string? MessageId,
    string? FromHeader,
    string? ToHeader,
    string? Subject,
    string? ContentType,
    string HtmlBody,
    string RawMime,
    DateTime ReceivedAtUtc);

public sealed record DroppedMailDiagnostic(
    string MailFrom,
    IReadOnlyList<string> RcptTo,
    string? MessageId,
    string? Subject,
    string RawMime,
    bool RawDataReceivedWithoutAck,
    DateTime OccurredAtUtc);

public sealed class LocalSmtpTestSink : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly ConcurrentQueue<CapturedEmail> _capturedEmails = new();
    private readonly ConcurrentQueue<DroppedMailDiagnostic> _dropDiagnostics = new();
    private readonly ConcurrentQueue<SmtpFaultRule> _faultQueue = new();
    private readonly List<Task> _clientTasks = new();
    private readonly object _clientLock = new();

    private LocalSmtpTestSink(TcpListener listener)
    {
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public string Host => "127.0.0.1";
    public int Port { get; }

    public IReadOnlyList<CapturedEmail> CapturedEmails => _capturedEmails.ToArray();
    public IReadOnlyList<DroppedMailDiagnostic> DropDiagnostics => _dropDiagnostics.ToArray();
    public bool RawDataReceivedWithoutAck => _dropDiagnostics.Any(d => d.RawDataReceivedWithoutAck);

    public static LocalSmtpTestSink Start(int port = 0)
    {
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "SMTP sink port must be between 0 and 65535.");
        }

        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        return new LocalSmtpTestSink(listener);
    }

    public void EnqueueFault(SmtpFaultKind kind, int count = 1, string? customMessage = null)
    {
        for (int i = 0; i < count; i++)
        {
            _faultQueue.Enqueue(new SmtpFaultRule(kind, customMessage));
        }
    }

    public IReadOnlyList<CapturedEmail> GetEmailsForRecipient(string email)
    {
        var target = email.Trim();
        return _capturedEmails
            .Where(m => m.RcptTo.Any(r => string.Equals(r, target, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrWhiteSpace(m.ToHeader)
                            && m.ToHeader.Contains(target, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    public void Clear()
    {
        while (_capturedEmails.TryDequeue(out _)) { }
        while (_dropDiagnostics.TryDequeue(out _)) { }
        while (_faultQueue.TryDequeue(out _)) { }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            var task = Task.Run(() => HandleClientAsync(client, ct), ct);
            lock (_clientLock)
            {
                _clientTasks.RemoveAll(t => t.IsCompleted);
                _clientTasks.Add(task);
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.NoDelay = true;
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), bufferSize: 4096, leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true
            };

            await writer.WriteLineAsync("220 127.0.0.1 ESMTP LocalSmtpTestSink ready");

            string mailFrom = string.Empty;
            var rcptTo = new List<string>();
            SmtpFaultRule? activeTransactionFault = null;

            while (!ct.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(ct);
                }
                catch
                {
                    break;
                }

                if (line is null)
                {
                    break;
                }

                var upper = line.ToUpperInvariant();

                if (upper.StartsWith("EHLO", StringComparison.Ordinal))
                {
                    await writer.WriteLineAsync("250-127.0.0.1 Hello");
                    await writer.WriteLineAsync("250-AUTH PLAIN LOGIN");
                    await writer.WriteLineAsync("250-8BITMIME");
                    await writer.WriteLineAsync("250 OK");
                    continue;
                }

                if (upper.StartsWith("HELO", StringComparison.Ordinal))
                {
                    await writer.WriteLineAsync("250 127.0.0.1 Hello");
                    continue;
                }

                if (upper.StartsWith("AUTH PLAIN", StringComparison.Ordinal))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length <= 2)
                    {
                        await writer.WriteLineAsync("334 ");
                        _ = await reader.ReadLineAsync(ct);
                    }
                    await writer.WriteLineAsync("235 2.7.0 Authentication successful");
                    continue;
                }

                if (upper.StartsWith("AUTH LOGIN", StringComparison.Ordinal))
                {
                    await writer.WriteLineAsync("334 VXNlcm5hbWU6");
                    _ = await reader.ReadLineAsync(ct);
                    await writer.WriteLineAsync("334 UGFzc3dvcmQ6");
                    _ = await reader.ReadLineAsync(ct);
                    await writer.WriteLineAsync("235 2.7.0 Authentication successful");
                    continue;
                }

                if (upper.StartsWith("NOOP", StringComparison.Ordinal))
                {
                    await writer.WriteLineAsync("250 OK");
                    continue;
                }

                if (upper.StartsWith("RSET", StringComparison.Ordinal))
                {
                    mailFrom = string.Empty;
                    rcptTo.Clear();
                    activeTransactionFault = null;
                    await writer.WriteLineAsync("250 OK");
                    continue;
                }

                if (upper.StartsWith("MAIL FROM:", StringComparison.Ordinal))
                {
                    mailFrom = ExtractSmtpAddress(line["MAIL FROM:".Length..]);
                    rcptTo.Clear();
                    activeTransactionFault = _faultQueue.TryDequeue(out var fault) ? fault : null;

                    if (activeTransactionFault is { Kind: SmtpFaultKind.Transient421 })
                    {
                        var msg = activeTransactionFault.CustomMessage ?? "421 4.4.2 Service temporarily unavailable";
                        await writer.WriteLineAsync(msg);
                        activeTransactionFault = null;
                        continue;
                    }

                    if (activeTransactionFault is { Kind: SmtpFaultKind.Transient450 })
                    {
                        var msg = activeTransactionFault.CustomMessage ?? "450 4.2.1 Mailbox temporarily busy";
                        await writer.WriteLineAsync(msg);
                        activeTransactionFault = null;
                        continue;
                    }

                    await writer.WriteLineAsync("250 2.1.0 OK");
                    continue;
                }

                if (upper.StartsWith("RCPT TO:", StringComparison.Ordinal))
                {
                    if (activeTransactionFault is { Kind: SmtpFaultKind.Permanent550 })
                    {
                        var msg = activeTransactionFault.CustomMessage ?? "550 5.1.1 User unknown";
                        await writer.WriteLineAsync(msg);
                        activeTransactionFault = null;
                        continue;
                    }

                    var rcpt = ExtractSmtpAddress(line["RCPT TO:".Length..]);
                    if (!string.IsNullOrWhiteSpace(rcpt))
                    {
                        rcptTo.Add(rcpt);
                    }
                    await writer.WriteLineAsync("250 2.1.5 OK");
                    continue;
                }

                if (upper == "DATA")
                {
                    await writer.WriteLineAsync("354 Start mail input; end with <CRLF>.<CRLF>");
                    var rawSb = new StringBuilder();
                    while (!ct.IsCancellationRequested)
                    {
                        var dataLine = await reader.ReadLineAsync(ct);
                        if (dataLine is null)
                        {
                            return;
                        }
                        if (dataLine == ".")
                        {
                            break;
                        }
                        // RFC 5321 Section 4.5.2 dot-unstuffing
                        if (dataLine.StartsWith("..", StringComparison.Ordinal))
                        {
                            dataLine = dataLine[1..];
                        }
                        rawSb.Append(dataLine).Append("\r\n");
                    }

                    var rawMime = rawSb.ToString();
                    var parsed = ParseMime(mailFrom, rcptTo, rawMime);

                    if (activeTransactionFault is { Kind: SmtpFaultKind.DropAfterDataBeforeAck })
                    {
                        _dropDiagnostics.Enqueue(new DroppedMailDiagnostic(
                            mailFrom,
                            rcptTo.ToArray(),
                            parsed.MessageId,
                            parsed.Subject,
                            rawMime,
                            RawDataReceivedWithoutAck: true,
                            OccurredAtUtc: DateTime.UtcNow));

                        try
                        {
                            client.Client.LingerState = new LingerOption(true, 0);
                            client.Client.Close();
                        }
                        catch
                        {
                            // Best-effort abrupt close
                        }
                        return;
                    }

                    _capturedEmails.Enqueue(parsed);
                    activeTransactionFault = null;
                    mailFrom = string.Empty;
                    rcptTo.Clear();
                    await writer.WriteLineAsync("250 2.0.0 OK queued");
                    continue;
                }

                if (upper == "QUIT")
                {
                    await writer.WriteLineAsync("221 2.0.0 Bye");
                    break;
                }

                await writer.WriteLineAsync("500 5.5.2 Syntax error, command unrecognized");
            }
        }
    }

    private static string ExtractSmtpAddress(string raw)
    {
        var trimmed = raw.Trim();
        var lt = trimmed.IndexOf('<');
        var gt = trimmed.IndexOf('>');
        if (lt >= 0 && gt > lt)
        {
            return trimmed[(lt + 1)..gt].Trim();
        }
        var space = trimmed.IndexOf(' ');
        return (space > 0 ? trimmed[..space] : trimmed).Trim();
    }

    private static CapturedEmail ParseMime(string mailFrom, List<string> rcptTo, string rawMime)
    {
        var separatorIndex = rawMime.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        string headerBlock;
        string bodyBlock;
        if (separatorIndex >= 0)
        {
            headerBlock = rawMime[..separatorIndex];
            bodyBlock = rawMime[(separatorIndex + 4)..];
        }
        else
        {
            headerBlock = rawMime;
            bodyBlock = string.Empty;
        }

        var headers = ParseHeaders(headerBlock);
        headers.TryGetValue("message-id", out var messageId);
        headers.TryGetValue("from", out var fromHeader);
        headers.TryGetValue("to", out var toHeader);
        headers.TryGetValue("subject", out var subjectRaw);
        headers.TryGetValue("content-type", out var contentType);
        headers.TryGetValue("content-transfer-encoding", out var transferEncoding);

        var subject = subjectRaw is null ? null : DecodeRfc2047(subjectRaw);
        var htmlBody = ExtractHtmlBody(bodyBlock, contentType, transferEncoding);

        return new CapturedEmail(
            mailFrom,
            rcptTo.ToArray(),
            messageId?.Trim(),
            fromHeader?.Trim(),
            toHeader?.Trim(),
            subject?.Trim(),
            contentType?.Trim(),
            htmlBody,
            rawMime,
            DateTime.UtcNow);
    }

    private static Dictionary<string, string> ParseHeaders(string headerBlock)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = headerBlock.Split(["\r\n", "\n"], StringSplitOptions.None);
        string? currentKey = null;

        foreach (var line in lines)
        {
            if ((line.StartsWith(' ') || line.StartsWith('\t')) && currentKey is not null)
            {
                dict[currentKey] = dict[currentKey] + " " + line.Trim();
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                currentKey = line[..colon].Trim();
                dict[currentKey] = line[(colon + 1)..].Trim();
            }
        }
        return dict;
    }

    private static string ExtractHtmlBody(string bodyBlock, string? contentType, string? transferEncoding)
    {
        if (!string.IsNullOrWhiteSpace(contentType)
            && contentType.Contains("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            var match = Regex.Match(contentType, @"boundary=""?([^"";\s]+)""?", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var boundary = "--" + match.Groups[1].Value;
                var parts = bodyBlock.Split([boundary], StringSplitOptions.RemoveEmptyEntries);
                string? fallbackText = null;
                foreach (var part in parts)
                {
                    var trimmed = part.TrimStart('\r', '\n');
                    if (trimmed.StartsWith("--", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    var sep = trimmed.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (sep < 0)
                    {
                        continue;
                    }
                    var partHeaders = ParseHeaders(trimmed[..sep]);
                    var partBody = trimmed[(sep + 4)..].TrimEnd('\r', '\n');
                    partHeaders.TryGetValue("content-type", out var partCt);
                    partHeaders.TryGetValue("content-transfer-encoding", out var partCte);
                    var decoded = ExtractHtmlBody(partBody, partCt, partCte);
                    if (!string.IsNullOrWhiteSpace(partCt) && partCt.Contains("text/html", StringComparison.OrdinalIgnoreCase))
                    {
                        return decoded;
                    }
                    fallbackText ??= decoded;
                }
                if (fallbackText is not null)
                {
                    return fallbackText;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(transferEncoding))
        {
            if (transferEncoding.Contains("base64", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var clean = Regex.Replace(bodyBlock, @"\s+", string.Empty);
                    var bytes = Convert.FromBase64String(clean);
                    return Encoding.UTF8.GetString(bytes);
                }
                catch
                {
                    // Return raw if malformed base64
                }
            }
            else if (transferEncoding.Contains("quoted-printable", StringComparison.OrdinalIgnoreCase))
            {
                return DecodeQuotedPrintable(bodyBlock);
            }
        }

        return bodyBlock.Trim();
    }

    private static string DecodeRfc2047(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        // RFC 2047 §6.2: linear whitespace between adjacent encoded-words must be ignored.
        var collapsed = Regex.Replace(value, @"(?<=\?=)\s+(?==\?)", string.Empty);

        var matches = Regex.Matches(
            collapsed,
            @"=\?([^?]+)\?([BQ])\?([^?]+)\?=",
            RegexOptions.IgnoreCase);

        if (matches.Count == 0)
        {
            return value;
        }

        var sb = new StringBuilder(collapsed.Length);
        var pos = 0;
        string? pendingCharset = null;
        var pendingBase64Bytes = new List<byte>();

        void FlushPendingBase64()
        {
            if (pendingCharset is not null && pendingBase64Bytes.Count > 0)
            {
                try
                {
                    var enc = Encoding.GetEncoding(pendingCharset);
                    sb.Append(enc.GetString(pendingBase64Bytes.ToArray()));
                }
                catch
                {
                    sb.Append(Encoding.UTF8.GetString(pendingBase64Bytes.ToArray()));
                }
            }
            pendingCharset = null;
            pendingBase64Bytes.Clear();
        }

        foreach (Match m in matches)
        {
            if (m.Index > pos)
            {
                FlushPendingBase64();
                sb.Append(collapsed, pos, m.Index - pos);
            }

            var charsetName = m.Groups[1].Value;
            var wordEncoding = m.Groups[2].Value.ToUpperInvariant();
            var data = m.Groups[3].Value;

            if (wordEncoding == "B")
            {
                try
                {
                    var rawBytes = Convert.FromBase64String(data);
                    if (pendingCharset is not null
                        && !string.Equals(pendingCharset, charsetName, StringComparison.OrdinalIgnoreCase))
                    {
                        FlushPendingBase64();
                    }
                    pendingCharset = charsetName;
                    pendingBase64Bytes.AddRange(rawBytes);
                }
                catch
                {
                    FlushPendingBase64();
                    sb.Append(m.Value);
                }
            }
            else
            {
                FlushPendingBase64();
                try
                {
                    var charset = Encoding.GetEncoding(charsetName);
                    var qp = data.Replace("_", " ");
                    sb.Append(DecodeQuotedPrintable(qp, charset));
                }
                catch
                {
                    sb.Append(m.Value);
                }
            }

            pos = m.Index + m.Length;
        }

        FlushPendingBase64();
        if (pos < collapsed.Length)
        {
            sb.Append(collapsed, pos, collapsed.Length - pos);
        }

        return sb.ToString();
    }

    private static string DecodeQuotedPrintable(string input, Encoding? encoding = null)
    {
        encoding ??= Encoding.UTF8;
        var softBreakRemoved = Regex.Replace(input, @"=\r?\n", string.Empty);
        var bytes = new List<byte>(softBreakRemoved.Length);
        for (int i = 0; i < softBreakRemoved.Length; i++)
        {
            if (softBreakRemoved[i] == '='
                && i + 2 < softBreakRemoved.Length
                && Uri.IsHexDigit(softBreakRemoved[i + 1])
                && Uri.IsHexDigit(softBreakRemoved[i + 2]))
            {
                bytes.Add(Convert.ToByte(softBreakRemoved.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
            {
                bytes.Add((byte)softBreakRemoved[i]);
            }
        }
        return encoding.GetString(bytes.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try
        {
            _listener.Stop();
        }
        catch
        {
            // Ignore shutdown exceptions
        }

        try
        {
            await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Ignore timeout on shutdown
        }

        Task[] pending;
        lock (_clientLock)
        {
            pending = _clientTasks.ToArray();
        }
        try
        {
            await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Ignore
        }

        _cts.Dispose();
    }
}
