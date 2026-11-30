using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrawlNotifyE2EChecks.Drivers;
using CrawlNotifyE2EChecks.Fixtures;

namespace CrawlNotifyE2EChecks.Suites;

public static class SelfTestRunner
{
    public static async Task<int> RunAsync(CancellationToken ct = default)
    {
        var results = new List<TestCaseResult>();
        var swTotal = Stopwatch.StartNew();

        results.Add(await RunStepAsync("SELF-01", "Fixture:HttpFeed", "LocalRealEstateFeedServer endpoints, price mutation, 200-empty, 403-captcha, 429->200, 302 off-domain & trace", TestFeedServerAsync, ct));
        results.Add(await RunStepAsync("SELF-02", "Fixture:SmtpSink", "LocalSmtpTestSink buyer/seller MIME capture, 421x2->250 retry, 550 reject, and DropAfterDataBeforeAck", TestSmtpSinkAsync, ct));
        results.Add(await RunStepAsync("SELF-03", "Driver:CsrfAndCatalog", "NhaTotAppDriver CSRF extraction (both attribute orders) and TestCatalog 117-case invariants", TestDriverAndCatalogAsync, ct));

        swTotal.Stop();
        Console.WriteLine();
        foreach (var r in results)
        {
            Console.WriteLine($"[{(r.Passed ? "PASS" : "FAIL")}] {r.TestId} ({r.Feature}) - {r.Title} [{r.ElapsedMs}ms] :: {r.Details}");
        }

        var passed = results.Count(r => r.Passed);
        Console.WriteLine($"Self-test summary: {passed}/{results.Count} passed in {swTotal.ElapsedMilliseconds}ms.");
        return passed == results.Count ? 0 : 1;
    }

    private static async Task<TestCaseResult> RunStepAsync(
        string id,
        string feature,
        string title,
        Func<TestEvidence, CancellationToken, Task> action,
        CancellationToken ct)
    {
        var ev = new TestEvidence();
        var sw = Stopwatch.StartNew();
        try
        {
            await action(ev, ct);
            sw.Stop();
            return new TestCaseResult(id, 0, feature, title, true, sw.ElapsedMilliseconds, ev.SourceUrl, ev.TargetUrl, ev.RunId, ev.MatchId, ev.MessageId, ev.Details);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new TestCaseResult(id, 0, feature, title, false, sw.ElapsedMilliseconds, ev.SourceUrl, ev.TargetUrl, ev.RunId, ev.MatchId, ev.MessageId, ex.Message);
        }
    }

    private static async Task TestFeedServerAsync(TestEvidence ev, CancellationToken ct)
    {
        await using var feed = await LocalRealEstateFeedServer.StartAsync(ct);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { BaseAddress = new Uri(feed.BaseUrl) };

        // 1. HTML index, RSS, Sitemap, JSON feed
        var indexHtml = await client.GetStringAsync("/feed/index.html", ct);
        AssertEx.Contains(indexHtml, "/listings/vinh-hung-dung-dat-nen-2ty3", "HTML index links Nghe An listing");

        var rss = await client.GetStringAsync("/feed/rss.xml", ct);
        AssertEx.Contains(rss, "<rss version=\"2.0\">", "RSS 2.0 XML");
        AssertEx.Contains(rss, "/listings/ha-tinh-thanh-sen-nha-3ty", "RSS contains Ha Tinh listing");

        var sitemap = await client.GetStringAsync("/feed/sitemap.xml", ct);
        AssertEx.Contains(sitemap, "<urlset", "XML sitemap");
        AssertEx.Contains(sitemap, "/listings/ha-tinh-can-ho-cho-thue-7tr", "Sitemap contains rental listing");

        var jsonStr = await client.GetStringAsync("/feed/listings.json", ct);
        using var jsonDoc = JsonDocument.Parse(jsonStr);
        AssertEx.True(jsonDoc.RootElement.GetArrayLength() >= 5, "JSON feed returns >= 5 listings");

        // 2. Detail JSON-LD + price mutation
        const string slug = "vinh-hung-dung-dat-nen-2ty3";
        var detail1 = await client.GetStringAsync($"/listings/{slug}", ct);
        AssertEx.Contains(detail1, "application/ld+json", "Listing detail embeds JSON-LD");
        AssertEx.Contains(detail1, "2300000000", "Initial JSON-LD price 2.3B");

        using var mutateResp = await client.PostAsync($"/_control/set-price/{slug}?price=2450000000", null, ct);
        mutateResp.EnsureSuccessStatusCode();
        var detail2 = await client.GetStringAsync($"/listings/{slug}", ct);
        AssertEx.Contains(detail2, "2450000000", "Mutated JSON-LD price 2.45B");

        // 3. Empty 200
        using var emptyResp = await client.GetAsync("/listings/empty-200", ct);
        AssertEx.Equal(HttpStatusCode.OK, emptyResp.StatusCode, "empty-200 status");
        var emptyBody = await emptyResp.Content.ReadAsStringAsync(ct);
        AssertEx.Contains(emptyBody, "Loading...", "empty-200 skeleton body");

        // 4. 403 CAPTCHA + Cf-Mitigated & login-wall
        using var captchaResp = await client.GetAsync("/feed/captcha", ct);
        AssertEx.Equal(HttpStatusCode.Forbidden, captchaResp.StatusCode, "/feed/captcha status");
        AssertEx.True(captchaResp.Headers.TryGetValues("Cf-Mitigated", out var cfVals) && cfVals.Contains("challenge"), "Cf-Mitigated: challenge header");

        using var loginResp = await client.GetAsync("/listings/login-wall", ct);
        AssertEx.Equal(HttpStatusCode.Forbidden, loginResp.StatusCode, "/listings/login-wall status");
        var loginBody = await loginResp.Content.ReadAsStringAsync(ct);
        AssertEx.Contains(loginBody, "CAPTCHA", "login-wall HTML");

        // 5. Rate-limit 429 -> 200
        using var rl1 = await client.GetAsync("/feed/rate-limit", ct);
        AssertEx.Equal(HttpStatusCode.TooManyRequests, rl1.StatusCode, "1st hit rate-limit 429");
        AssertEx.True(rl1.Headers.TryGetValues("Retry-After", out var ra) && ra.Contains("1"), "Retry-After: 1");
        using var rl2 = await client.GetAsync("/feed/rate-limit", ct);
        AssertEx.Equal(HttpStatusCode.OK, rl2.StatusCode, "2nd hit rate-limit 200 OK");

        // 6. Off-domain 302
        using var redir = await client.GetAsync("/listings/off-domain-redirect", ct);
        AssertEx.Equal(HttpStatusCode.Found, redir.StatusCode, "302 Found off-domain redirect");
        AssertEx.Equal("http://evil-external.invalid/trap", redir.Headers.Location?.ToString(), "Redirect Location");

        // 7. Request trace endpoint
        var traceJson = await client.GetStringAsync("/_control/requests", ct);
        var traces = JsonSerializer.Deserialize<RecordedFeedRequest[]>(traceJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        AssertEx.True(traces.Length >= 10, $"Expected >= 10 recorded requests, got {traces.Length}");
        AssertEx.True(traces.Any(t => t.Path == "/feed/index.html"), "Trace contains /feed/index.html");
        AssertEx.True(traces.Any(t => t.Path == "/feed/captcha"), "Trace contains /feed/captcha");
        AssertEx.False(traces.Any(t => t.Path.StartsWith("/_control", StringComparison.OrdinalIgnoreCase)), "Trace excludes /_control endpoints");

        // 8. Concurrent price read + mutation consistency probe (TornStateObserved == 0)
        var priceMap = new (decimal PriceVnd, string PriceText)[]
        {
            (2_100_000_000m, "2.1 tỷ"),
            (2_200_000_000m, "2.2 tỷ"),
            (2_300_000_000m, "2.3 tỷ"),
            (2_400_000_000m, "2.4 tỷ"),
            (2_500_000_000m, "2.5 tỷ")
        };
        var expectedByPrice = priceMap.ToDictionary(x => x.PriceVnd, x => x.PriceText);
        expectedByPrice[2_450_000_000m] = "2.45 tỷ";
        int tornStateObserved = 0;
        int probeErrors = 0;
        int totalConcurrentReads = 0;

        using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var writers = Enumerable.Range(0, 4).Select(w => Task.Run(async () =>
        {
            for (int iter = 0; iter < 40 && !stopCts.IsCancellationRequested; iter++)
            {
                var (p, txt) = priceMap[(w + iter) % priceMap.Length];
                using var resp = await client.PostAsync(
                    $"/_control/set-price/{slug}?price={p.ToString(CultureInfo.InvariantCulture)}&priceText={Uri.EscapeDataString(txt)}",
                    null,
                    stopCts.Token);
                if (!resp.IsSuccessStatusCode)
                {
                    Interlocked.Increment(ref probeErrors);
                }
            }
        }, stopCts.Token)).ToArray();

        var readers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (int r = 0; r < 30 && !stopCts.IsCancellationRequested; r++)
            {
                var html = await client.GetStringAsync($"/listings/{slug}", stopCts.Token);
                Interlocked.Increment(ref totalConcurrentReads);

                var jsonLdMatch = Regex.Match(html, @"<script type=""application/ld\+json"">(.*?)</script>", RegexOptions.Singleline);
                var htmlPriceMatch = Regex.Match(html, @"<span class=""price"">([^<]+)</span>");
                if (!jsonLdMatch.Success || !htmlPriceMatch.Success)
                {
                    Interlocked.Increment(ref probeErrors);
                    continue;
                }

                using var ldDoc = JsonDocument.Parse(WebUtility.HtmlDecode(jsonLdMatch.Groups[1].Value));
                var ldPrice = ldDoc.RootElement.GetProperty("offers").GetProperty("price").GetDecimal();
                var htmlPrice = WebUtility.HtmlDecode(htmlPriceMatch.Groups[1].Value).Trim();
                if (!expectedByPrice.TryGetValue(ldPrice, out var expectedHtmlPrice)
                    || !string.Equals(expectedHtmlPrice, htmlPrice, StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref tornStateObserved);
                }
            }
        }, stopCts.Token)).ToArray();

        await Task.WhenAll(writers.Concat(readers));
        AssertEx.Equal(0, probeErrors, "Concurrent price read/write probe errors");
        AssertEx.Equal(0, tornStateObserved, $"Concurrent price read/write TornStateObserved across {totalConcurrentReads} reads");

        ev.SourceUrl = feed.BaseUrl;
        ev.Details = $"Verified all 10 feed endpoints, {traces.Length} traced requests, and {totalConcurrentReads} concurrent reads (TornStateObserved={tornStateObserved}) on port {feed.Port}.";
    }

    private static async Task TestSmtpSinkAsync(TestEvidence ev, CancellationToken ct)
    {
        await using var sink = LocalSmtpTestSink.Start();

        // (i) Normal SmtpClient send to buyer & seller mailboxes
        using (var smtp = new SmtpClient(sink.Host, sink.Port) { EnableSsl = false, DeliveryMethod = SmtpDeliveryMethod.Network })
        {
            using var buyerMsg = new MailMessage("noreply@nhatot.local", "buyer1@test.local")
            {
                Subject = "Bẫy giá: Tìm thấy tin phù hợp tại TP Vinh",
                Body = "<html><body><p>Giá 2.3 tỷ</p><a href='/BayGia/ChiTiet/101'>Xem mục tiêu</a></body></html>",
                IsBodyHtml = true
            };
            buyerMsg.Headers.Add("Message-ID", "<buyer-101@nhatot.local>");
            await smtp.SendMailAsync(buyerMsg, ct);

            using var sellerMsg = new MailMessage("noreply@nhatot.local", "seller1@test.local")
            {
                Subject = "Có khách tìm mua phù hợp tin đăng Cửa Lò",
                Body = "<html><body><p>Khớp nhu cầu</p><a href='/TinDang/NhuCau/202'>Danh sách nhu cầu</a></body></html>",
                IsBodyHtml = true
            };
            sellerMsg.Headers.Add("Message-ID", "<seller-202@nhatot.local>");
            await smtp.SendMailAsync(sellerMsg, ct);
        }

        var buyerCaptured = sink.GetEmailsForRecipient("buyer1@test.local");
        var sellerCaptured = sink.GetEmailsForRecipient("seller1@test.local");
        AssertEx.Equal(1, buyerCaptured.Count, "Buyer mailbox captured 1 email");
        AssertEx.Equal(1, sellerCaptured.Count, "Seller mailbox captured 1 email");
        AssertEx.Equal("<buyer-101@nhatot.local>", buyerCaptured[0].MessageId, "Buyer Message-ID");
        AssertEx.Contains(buyerCaptured[0].Subject ?? string.Empty, "TP Vinh", "Decoded Vietnamese subject");
        AssertEx.Contains(buyerCaptured[0].HtmlBody, "/BayGia/ChiTiet/101", "Buyer HTML body");
        AssertEx.Contains(sellerCaptured[0].HtmlBody, "/TinDang/NhuCau/202", "Seller HTML body");

        // (i-b) Long 107-char Vietnamese subject folded across multiple RFC 2047 B encoded-words via SmtpClient
        sink.Clear();
        const string longVnSubject = "Bẫy giá: Tìm thấy tin đăng phù hợp tại Phường Hưng Dũng, Thành phố Vinh, Tỉnh Nghệ An - Giá 2.3 tỷ đồng";
        using (var smtp = new SmtpClient(sink.Host, sink.Port) { EnableSsl = false, DeliveryMethod = SmtpDeliveryMethod.Network })
        {
            using var longMsg = new MailMessage("noreply@nhatot.local", "longvn@test.local")
            {
                Subject = longVnSubject,
                SubjectEncoding = Encoding.UTF8,
                Body = "<html><body><p>Kiểm tra tiêu đề tiếng Việt dài</p></body></html>",
                BodyEncoding = Encoding.UTF8,
                IsBodyHtml = true
            };
            await smtp.SendMailAsync(longMsg, ct);
        }
        var longCaptured = sink.GetEmailsForRecipient("longvn@test.local");
        AssertEx.Equal(1, longCaptured.Count, "Long Vietnamese subject email captured");
        AssertEx.Equal(longVnSubject, longCaptured[0].Subject, "RFC 2047 long Vietnamese subject exact round-trip");

        // (i-c) Split multi-byte UTF-8 character across adjacent folded RFC 2047 B encoded-words
        sink.Clear();
        var splitBytes = Encoding.UTF8.GetBytes("Nghệ An");
        // Split right inside the 3-byte UTF-8 sequence for 'ệ' (bytes 0..4 and 5..8)
        var part1B64 = Convert.ToBase64String(splitBytes, 0, 5);
        var part2B64 = Convert.ToBase64String(splitBytes, 5, splitBytes.Length - 5);
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(sink.Host, sink.Port, ct);
            using var stream = tcp.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
            _ = await reader.ReadLineAsync(ct);
            await writer.WriteLineAsync("EHLO test.local");
            while (true)
            {
                var l = await reader.ReadLineAsync(ct) ?? throw new IOException("Unexpected EOF during EHLO");
                if (l.StartsWith("250 ", StringComparison.Ordinal)) break;
            }
            await writer.WriteLineAsync("MAIL FROM:<noreply@nhatot.local>");
            _ = await reader.ReadLineAsync(ct);
            await writer.WriteLineAsync("RCPT TO:<splitutf8@test.local>");
            _ = await reader.ReadLineAsync(ct);
            await writer.WriteLineAsync("DATA");
            _ = await reader.ReadLineAsync(ct);
            await writer.WriteLineAsync($"Subject: =?utf-8?B?{part1B64}?=");
            await writer.WriteLineAsync($" =?utf-8?B?{part2B64}?=");
            await writer.WriteLineAsync("");
            await writer.WriteLineAsync("Body");
            await writer.WriteLineAsync(".");
            AssertEx.Contains((await reader.ReadLineAsync(ct)) ?? string.Empty, "250", "Split UTF-8 MIME accepted");
            await writer.WriteLineAsync("QUIT");
        }
        var splitCaptured = sink.GetEmailsForRecipient("splitutf8@test.local");
        AssertEx.Equal(1, splitCaptured.Count, "Split UTF-8 subject email captured");
        AssertEx.Equal("Nghệ An", splitCaptured[0].Subject, "Split UTF-8 char across adjacent B encoded-words decodes cleanly");

        // Verify explicit port validation on LocalSmtpTestSink.Start
        bool invalidPortThrown = false;
        try { LocalSmtpTestSink.Start(70000); } catch (ArgumentOutOfRangeException) { invalidPortThrown = true; }
        AssertEx.True(invalidPortThrown, "LocalSmtpTestSink.Start(70000) must throw ArgumentOutOfRangeException");

        // (ii) 421 x2 -> 250 OK retry sequence
        sink.Clear();
        sink.EnqueueFault(SmtpFaultKind.Transient421, 2);
        int attempts = 0;
        for (int i = 0; i < 3; i++)
        {
            attempts++;
            using var smtp = new SmtpClient(sink.Host, sink.Port) { EnableSsl = false };
            try
            {
                using var msg = new MailMessage("noreply@nhatot.local", "retry@test.local", "Retry Test", "<p>Body</p>") { IsBodyHtml = true };
                await smtp.SendMailAsync(msg, ct);
                break;
            }
            catch (SmtpException) when (i < 2)
            {
                // Expected 421 on attempts 1 and 2
            }
        }
        AssertEx.Equal(3, attempts, "421 x2 succeeded on 3rd attempt");
        AssertEx.Equal(1, sink.GetEmailsForRecipient("retry@test.local").Count, "Retry captured 1 email");

        // (iii) 550 permanent rejection
        sink.Clear();
        sink.EnqueueFault(SmtpFaultKind.Permanent550, 1);
        SmtpStatusCode? permCode = null;
        using (var smtp = new SmtpClient(sink.Host, sink.Port) { EnableSsl = false })
        {
            try
            {
                using var msg = new MailMessage("noreply@nhatot.local", "bad@test.local", "550 Test", "Body");
                await smtp.SendMailAsync(msg, ct);
            }
            catch (SmtpException ex)
            {
                permCode = ex.StatusCode;
            }
        }
        AssertEx.Equal(SmtpStatusCode.MailboxUnavailable, permCode, "550 permanent rejection SmtpStatusCode");
        AssertEx.Equal(0, sink.CapturedEmails.Count, "550 captured 0 emails");

        // (iv) DropAfterDataBeforeAck raw TCP client
        sink.Clear();
        sink.EnqueueFault(SmtpFaultKind.DropAfterDataBeforeAck, 1);
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(sink.Host, sink.Port, ct);
            using var stream = tcp.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };

            AssertEx.Contains((await reader.ReadLineAsync(ct)) ?? string.Empty, "220", "SMTP greeting");
            await writer.WriteLineAsync("EHLO test.local");
            while (true)
            {
                var l = await reader.ReadLineAsync(ct) ?? throw new IOException("Unexpected EOF during EHLO");
                if (l.StartsWith("250 ", StringComparison.Ordinal)) break;
            }
            await writer.WriteLineAsync("MAIL FROM:<noreply@nhatot.local>");
            AssertEx.Contains((await reader.ReadLineAsync(ct)) ?? string.Empty, "250", "MAIL FROM ack");
            await writer.WriteLineAsync("RCPT TO:<reconcile@test.local>");
            AssertEx.Contains((await reader.ReadLineAsync(ct)) ?? string.Empty, "250", "RCPT TO ack");
            await writer.WriteLineAsync("DATA");
            AssertEx.Contains((await reader.ReadLineAsync(ct)) ?? string.Empty, "354", "DATA 354");
            await writer.WriteLineAsync("Message-ID: <ambiguous-1@nhatot.local>");
            await writer.WriteLineAsync("Subject: Reconciliation Check");
            await writer.WriteLineAsync("");
            await writer.WriteLineAsync("<p>Ambiguous payload</p>");
            await writer.WriteLineAsync(".");

            string? ackAfterDot = null;
            bool eofOrReset = false;
            try
            {
                ackAfterDot = await reader.ReadLineAsync(ct);
                if (ackAfterDot is null) eofOrReset = true;
            }
            catch (IOException)
            {
                eofOrReset = true;
            }

            AssertEx.True(eofOrReset && ackAfterDot is null, "Socket must EOF/reset without sending 250 OK");
        }

        // Brief yield for sink to finish recording diagnostic
        await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((sink.RawDataReceivedWithoutAck, sink.RawDataReceivedWithoutAck)),
            TimeSpan.FromSeconds(2),
            TimeSpan.FromMilliseconds(25),
            "Sink did not set RawDataReceivedWithoutAck",
            ct);
        AssertEx.Equal(0, sink.CapturedEmails.Count, "Dropped mail must not appear in accepted CapturedEmails");

        ev.MessageId = "<buyer-101@nhatot.local>";
        ev.Details = $"Verified SMTP capture, 421x2->250 retry, 550 permanent reject, and DropAfterDataBeforeAck on port {sink.Port}.";
    }

    private static Task TestDriverAndCatalogAsync(TestEvidence ev, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Attribute order 1: name before value
        const string htmlOrder1 = """
            <form method="post">
              <input type="hidden" name="__RequestVerificationToken" value="Tok_Order_One_123==" />
            </form>
            """;
        AssertEx.Equal("Tok_Order_One_123==", NhaTotAppDriver.ExtractAntiForgeryToken(htmlOrder1), "CSRF name-then-value");

        // Attribute order 2: value before name, single quotes
        const string htmlOrder2 = """
            <form method="post">
              <input value='Tok_Order_Two_456==' type='hidden' name='__RequestVerificationToken' />
            </form>
            """;
        AssertEx.Equal("Tok_Order_Two_456==", NhaTotAppDriver.ExtractAntiForgeryToken(htmlOrder2), "CSRF value-then-name");

        var allCases = TestCatalog.GetAllCases();
        TestCatalog.ValidateInvariants(allCases);

        // Verify DB isolation guard blocks live, empty, system DBs, and AttachDBFilename
        foreach (var unsafeConn in new[]
        {
            "Server=localhost;Database=NhaTot;Trusted_Connection=True;",
            "Server=localhost;Initial Catalog=nhatot;Trusted_Connection=True;",
            "Server=localhost;Trusted_Connection=True;",
            "Server=localhost;Database=master;Trusted_Connection=True;",
            "Server=localhost;Database=tempdb;Trusted_Connection=True;",
            "Server=localhost;Database=model;Trusted_Connection=True;",
            "Server=localhost;Database=msdb;Trusted_Connection=True;",
            "Server=localhost;Database=NhaTot_E2E_Test;AttachDBFilename=C:\\db\\NhaTot.mdf;Trusted_Connection=True;"
        })
        {
            bool blocked = false;
            try { new SqlTestHarness(unsafeConn).EnsureIsolatedTestDatabase(); }
            catch (InvalidOperationException) { blocked = true; }
            AssertEx.True(blocked, $"SqlTestHarness must block unsafe connection string: {unsafeConn}");
        }
        new SqlTestHarness("Server=localhost;Database=NhaTot_E2E_Test;Trusted_Connection=True;").EnsureIsolatedTestDatabase();

        // Verify --smtp-port CLI option parsing & range validation
        var parsedCli = CliOptions.Parse(["--tier", "1", "--smtp-port", "2525"]);
        AssertEx.Equal(2525, parsedCli.SmtpPort, "CliOptions --smtp-port 2525");
        bool badCliThrown = false;
        try { _ = CliOptions.Parse(["--smtp-port", "65536"]); } catch (ArgumentException) { badCliThrown = true; }
        AssertEx.True(badCliThrown, "CliOptions must reject --smtp-port 65536");

        ev.Details = $"Verified CSRF orders, DB isolation guards, --smtp-port CLI wiring, and all {allCases.Count} TestCatalog cases (50 T1 + 50 T2 + 12 T3 + 5 T4).";
        return Task.CompletedTask;
    }
}
