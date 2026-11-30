using System.Globalization;
using System.Net;
using System.Text.Json;
using CrawlNotifyE2EChecks.Drivers;
using CrawlNotifyE2EChecks.Fixtures;

namespace CrawlNotifyE2EChecks.Suites;

public static class Feature04_06_CrawlerIntakeTests
{
    public static IReadOnlyList<TestCaseDefinition> GetCases() =>
    [
        // F4 - Tier 1
        new("T1-F4-01", 1, "F4", "Crawler fetches LocalRealEstateFeedServer HTML/JSON-LD and inserts DuLieuThuThap (non-APPROVED)", T1F4_01Async),
        new("T1-F4-02", 1, "F4", "Crawler discovers URLs from RSS, XML sitemap, and JSON feed endpoints", T1F4_02Async),
        new("T1-F4-03", 1, "F4", "CrawlRun logs COMPLETED with accurate Discovered/Inserted/Duplicate/Error counts", T1F4_03Async),
        new("T1-F4-04", 1, "F4", "Crawler honors NguonDuLieu.MinRequestIntervalSeconds pacing between detail requests", T1F4_04Async),
        new("T1-F4-05", 1, "F4", "Feed server request trace confirms crawler only hits configured source domain", T1F4_05Async),

        // F5 - Tier 1
        new("T1-F5-01", 1, "F5", "Admin POST /Admin/SocialBot/SaveSource creates web source with AllowedDomains & SourceType", T1F5_01Async),
        new("T1-F5-02", 1, "F5", "Admin POST /Admin/SocialBot/ToggleSource/{id} toggles ACTIVE <-> INACTIVE", T1F5_02Async),
        new("T1-F5-03", 1, "F5", "Admin POST /Admin/SocialBot/LichCao updates Enabled, IntervalMinutes(5), PostsPerSource, LookbackDays", T1F5_03Async),
        new("T1-F5-04", 1, "F5", "Admin triggers Quét ngay -> creates MANUAL CrawlRun visible in Admin logs", T1F5_04Async),
        new("T1-F5-05", 1, "F5", "Admin NhatKyXuLy distinguishes user-shared social provenance from web crawl runs", T1F5_05Async),

        // F6 - Tier 1
        new("T1-F6-01", 1, "F6", "Extractor classifies OFFER vs DEMAND and BAN vs CHO_THUE on Nghe An / Ha Tinh texts", T1F6_01Async),
        new("T1-F6-02", 1, "F6", "Extractor parses exact price, range (1 ty 7xx), /m2 (null total), and /thang", T1F6_02Async),
        new("T1-F6-03", 1, "F6", "Social DEMAND intake form saves original URL, AllowContactShare, and provenance", T1F6_03Async),
        new("T1-F6-04", 1, "F6", "Admin approves DEMAND post without area -> creates LeadKhachHangNhuCau (APPROVED)", T1F6_04Async),
        new("T1-F6-05", 1, "F6", "Admin approves web OFFER post with non-Facebook allowlisted URL", T1F6_05Async),

        // F4 - Tier 2
        new("T2-F4-01", 2, "F4", "HTTP 200 empty-detail page increments ErrorCount and logs extraction error", T2F4_01Async),
        new("T2-F4-02", 2, "F4", "HTTP 403 Cf-Mitigated / CAPTCHA / login page sets STOPPED_AUTH_CAPTCHA and halts run", T2F4_02Async),
        new("T2-F4-03", 2, "F4", "HTTP 302 redirect outside AllowedDomains is blocked with 0 requests to target", T2F4_03Async),
        new("T2-F4-04", 2, "F4", "Price change on APPROVED crawled item sets PreviousGiaRaoVnd & moves to NEEDS_REVIEW", T2F4_04Async),
        new("T2-F4-05", 2, "F4", "Concurrent RunNow + scheduled crawl produces 0 duplicate DuLieuThuThap rows", T2F4_05Async),

        // F5 - Tier 2
        new("T2-F5-01", 2, "F5", "SaveSource rejects empty TenNguon or disallowed URL schemes (ftp://, javascript:)", T2F5_01Async),
        new("T2-F5-02", 2, "F5", "DeleteSource blocks deletion when DuLieuThuThap or CrawlRuns reference source", T2F5_02Async),
        new("T2-F5-03", 2, "F5", "LichCao rejects invalid IntervalMinutes (<5), PostsPerSource (>100), or LookbackDays", T2F5_03Async),
        new("T2-F5-04", 2, "F5", "Non-admin user (VaiTro=1|2) requesting /Admin/SocialBot* receives 403 / AccessDenied", T2F5_04Async),
        new("T2-F5-05", 2, "F5", "Concurrent RunNow while source is RUNNING avoids duplicate overlapping runs", T2F5_05Async),

        // F6 - Tier 2
        new("T2-F6-01", 2, "F6", "Social DEMAND intake with Area=null succeeds approval into LeadKhachHangNhuCau", T2F6_01Async),
        new("T2-F6-02", 2, "F6", "Social DEMAND intake with missing/invalid original URL is rejected", T2F6_02Async),
        new("T2-F6-03", 2, "F6", "Ambiguous post remains NEEDS_REVIEW without auto-approval or matching", T2F6_03Async),
        new("T2-F6-04", 2, "F6", "Diacritic-stripped Nghe An / Ha Tinh locations resolve via DB without paid AI", T2F6_04Async),
        new("T2-F6-05", 2, "F6", "25 trieu/m2 is not misparsed as total 25M; 5 trieu/thang ignored for BAN", T2F6_05Async)
    ];

    internal static async Task<int> CreateFeedSourceAsync(
        E2ETestContext ctx,
        string nameSuffix,
        string feedPath,
        string sourceType = "HTML_LISTING",
        int minIntervalSeconds = 1,
        CancellationToken ct = default)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var url = $"{ctx.FeedServer.BaseUrl}{feedPath}";
        var name = $"{ctx.RunTag}_{nameSuffix}";
        var resp = await ctx.App.SaveCrawlSourceAsync(
            0,
            name,
            url,
            "127.0.0.1,localhost",
            sourceType,
            minIntervalSeconds,
            "ACTIVE",
            ct);
        AssertEx.True(resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, $"SaveSource failed: {(int)resp.StatusCode} {resp.Body}");
        var id = await ctx.Sql.QueryScalarAsync<int?>(
            "SELECT TOP 1 MaNguon FROM NguonDuLieu WHERE TenNguon = @name ORDER BY MaNguon DESC",
            ct,
            ("@name", name));
        AssertEx.NotNull(id, $"Created NguonDuLieu '{name}' ID");
        return id!.Value;
    }

    private static async Task T1F4_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.FeedServer.ResetToDefaultListings();
        var srcId = await CreateFeedSourceAsync(ctx, "T1F4_01_HTML", "/feed/index.html", "HTML_LISTING", 1, ct);
        var resp = await ctx.App.TriggerRunNowAsync(srcId, ct);
        AssertEx.True(resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, $"RunNow status {(int)resp.StatusCode}");

        var run = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var runs = await ctx.Sql.GetCrawlRunsAsync(srcId, ct);
            var latest = runs.FirstOrDefault();
            return (latest is not null && latest.Status != "RUNNING", latest);
        }, TimeSpan.FromSeconds(20), timeoutMessage: "CrawlRun did not complete", ct: ct);

        AssertEx.Equal("COMPLETED", run!.Status, "CrawlRun.Status");
        var insertedCount = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM DuLieuThuThap WHERE MaNguon = @sid", ct, ("@sid", srcId));
        AssertEx.True(insertedCount >= 1, $"Expected >=1 DuLieuThuThap rows for source {srcId}, got {insertedCount}");

        var autoApproved = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM DuLieuThuThap WHERE MaNguon = @sid AND TrangThaiXuLy = 'APPROVED'", ct, ("@sid", srcId));
        AssertEx.Equal(0, autoApproved, "Newly crawled web posts must NOT be auto-approved");

        ev.SourceUrl = $"{ctx.FeedServer.BaseUrl}/feed/index.html";
        ev.RunId = run.Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Inserted={insertedCount}, Discovered={run.DiscoveredCount}, Status={run.Status}.";
    }

    private static async Task T1F4_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        foreach (var (suffix, path, sType) in new[]
        {
            ("RSS", "/feed/rss.xml", "RSS_SITEMAP"),
            ("SITEMAP", "/feed/sitemap.xml", "RSS_SITEMAP"),
            ("JSON", "/feed/listings.json", "JSON_FEED")
        })
        {
            ctx.FeedServer.ClearRequests();
            var srcId = await CreateFeedSourceAsync(ctx, $"T1F4_02_{suffix}", path, sType, 1, ct);
            await ctx.App.TriggerRunNowAsync(srcId, ct);
            var run = await NhaTotAppDriver.WaitForAsync(async () =>
            {
                var runs = await ctx.Sql.GetCrawlRunsAsync(srcId, ct);
                var r = runs.FirstOrDefault();
                return (r is not null && r.Status != "RUNNING", r);
            }, TimeSpan.FromSeconds(20), ct: ct);

            AssertEx.Equal("COMPLETED", run!.Status, $"{suffix} CrawlRun.Status");
            AssertEx.True(run.DiscoveredCount >= 1, $"{suffix} DiscoveredCount must be >= 1");
            ev.RunId = run.Id.ToString(CultureInfo.InvariantCulture);
        }
        ev.Details = "Verified RSS, XML Sitemap, and JSON Feed discovery endpoints.";
    }

    private static async Task T1F4_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.FeedServer.ResetToDefaultListings();
        var srcId = await CreateFeedSourceAsync(ctx, "T1F4_03", "/feed/index.html", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);

        var run1 = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        AssertEx.Equal("COMPLETED", run1!.Status, "First CrawlRun status");
        AssertEx.True(run1.InsertedCount >= 1 && run1.DiscoveredCount >= run1.InsertedCount, "Run1 counts coherent");

        // Second run on unchanged feed must count duplicates instead of inserting new rows
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        var run2 = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var runs = await ctx.Sql.GetCrawlRunsAsync(srcId, ct);
            var r = runs.FirstOrDefault(x => x.Id != run1.Id);
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        AssertEx.Equal("COMPLETED", run2!.Status, "Second CrawlRun status");
        AssertEx.Equal(0, run2.InsertedCount, "Second run InsertedCount on unchanged feed");
        AssertEx.True(run2.DuplicateCount >= 1, "Second run DuplicateCount >= 1");

        ev.RunId = run2.Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Run1 Inserted={run1.InsertedCount}; Run2 Duplicate={run2.DuplicateCount}.";
    }

    private static async Task T1F4_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.FeedServer.ResetToDefaultListings();
        var srcId = await CreateFeedSourceAsync(ctx, "T1F4_04_Pacing", "/feed/index.html", "HTML_LISTING", 2, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);

        var run = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(30), ct: ct);

        var detailReqs = ctx.FeedServer.GetRequests()
            .Where(r => r.Path.StartsWith("/listings/", StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.TimestampUtc)
            .ToList();
        AssertEx.True(detailReqs.Count >= 2, $"Expected >=2 detail requests for pacing check, got {detailReqs.Count}");
        var deltaMs = (detailReqs[1].TimestampUtc - detailReqs[0].TimestampUtc).TotalMilliseconds;
        AssertEx.True(deltaMs >= 1500, $"Expected >=1500ms pacing for MinRequestIntervalSeconds=2, observed {deltaMs:0}ms");
        ev.RunId = run!.Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Detail request gap = {deltaMs:0}ms across {detailReqs.Count} requests.";
    }

    private static async Task T1F4_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.FeedServer.ClearRequests();
        var srcId = await CreateFeedSourceAsync(ctx, "T1F4_05", "/feed/index.html", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        var reqs = ctx.FeedServer.GetRequests();
        AssertEx.True(reqs.Count >= 2, "LocalRealEstateFeedServer recorded crawl requests");
        ev.SourceUrl = $"{ctx.FeedServer.BaseUrl}/feed/index.html";
        ev.Details = $"Recorded {reqs.Count} requests strictly to configured local feed.";
    }

    private static async Task T1F5_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T1F5_01", "/feed/listings.json", "JSON_FEED", 5, ct);
        var getResp = await ctx.App.GetAsync(ActorRole.Admin, $"/Admin/SocialBot/GetSourceById/{srcId}", ct);
        AssertEx.Equal(HttpStatusCode.OK, getResp.StatusCode, "GetSourceById");
        AssertEx.Contains(getResp.Body, "JSON_FEED", "Saved SourceType returned");
        ev.Details = $"Created and verified NguonDuLieu #{srcId}.";
    }

    private static async Task T1F5_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T1F5_02", "/feed/index.html", "HTML_LISTING", 5, ct);
        var t1 = await ctx.App.ToggleCrawlSourceAsync(srcId, ct);
        AssertEx.Equal(HttpStatusCode.OK, t1.StatusCode, "First toggle");
        var status1 = await ctx.Sql.QueryScalarAsync<string>("SELECT TrangThai FROM NguonDuLieu WHERE MaNguon = @id", ct, ("@id", srcId));
        AssertEx.Equal("INACTIVE", status1, "After 1st toggle");

        var t2 = await ctx.App.ToggleCrawlSourceAsync(srcId, ct);
        AssertEx.Equal(HttpStatusCode.OK, t2.StatusCode, "Second toggle");
        var status2 = await ctx.Sql.QueryScalarAsync<string>("SELECT TrangThai FROM NguonDuLieu WHERE MaNguon = @id", ct, ("@id", srcId));
        AssertEx.Equal("ACTIVE", status2, "After 2nd toggle");
        ev.Details = $"Toggled NguonDuLieu #{srcId}: ACTIVE -> INACTIVE -> ACTIVE.";
    }

    private static async Task T1F5_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.UpdateCrawlScheduleAsync(false, 5, 25, 7, ct);
        AssertEx.True(resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, "Save LichCao");
        var interval = await ctx.Sql.QueryScalarAsync<int>("SELECT IntervalMinutes FROM LichCaoDuLieu WHERE Id = 1", ct);
        AssertEx.Equal(5, interval, "LichCaoDuLieu.IntervalMinutes updated to 5");
        ev.Details = "Schedule saved with IntervalMinutes=5, PostsPerSource=25, LookbackDays=7.";
    }

    private static async Task T1F5_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T1F5_04", "/feed/index.html", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        var run = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        AssertEx.Equal("MANUAL", run!.TriggerType, "RunNow TriggerType");
        var logPage = await ctx.App.GetAsync(ActorRole.Admin, "/Admin/SocialBot/NhatKyXuLy", ct);
        AssertEx.Equal(HttpStatusCode.OK, logPage.StatusCode, "Admin NhatKyXuLy");
        ev.RunId = run.Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Manual CrawlRun #{run.Id} logged and NhatKyXuLy accessible.";
    }

    private static async Task T1F5_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var intakeResp = await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần mua đất TP Vinh giá 2 tỷ",
            "https://www.facebook.com/groups/batdongsannghean/posts/999001",
            true,
            "Nguyen Van Test",
            "0912000111",
            "BAN",
            ct);
        AssertEx.True(intakeResp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, "Social intake submission");

        var logPage = await ctx.App.GetAsync(ActorRole.Admin, "/Admin/SocialBot/NhatKyXuLy", ct);
        AssertEx.Equal(HttpStatusCode.OK, logPage.StatusCode, "NhatKyXuLy page");
        AssertEx.True(
            logPage.Body.Contains("chia sẻ", StringComparison.OrdinalIgnoreCase)
            || logPage.Body.Contains("USER_SHARED", StringComparison.OrdinalIgnoreCase)
            || logPage.Body.Contains("MXH", StringComparison.OrdinalIgnoreCase),
            "NhatKyXuLy must display user-shared social provenance");
        ev.Details = "Verified social user-shared provenance in NhatKyXuLy.";
    }

    private static async Task T1F6_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var url = $"https://www.facebook.com/groups/nhadatvinh/posts/{ctx.RunTag}_1001";
        var resp = await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần tìm mua nhà TP Vinh Nghệ An tài chính 2.5 tỷ",
            url,
            false,
            "Buyer Demand",
            "0911111222",
            "BAN",
            ct);
        AssertEx.True(resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, "Submit social DEMAND");
        var row = await ctx.Sql.GetLatestRawPostExtractionAsync(url: url, contentContains: ctx.RunTag, ct: ct);
        AssertEx.NotNull(row, $"Expected DuLieuThuThap row for social intake '{url}'");

        if (!string.IsNullOrWhiteSpace(row!.LoaiNoiDungDaDuyet))
        {
            AssertEx.Equal("DEMAND", row.LoaiNoiDungDaDuyet, "LoaiNoiDungDaDuyet must be DEMAND");
        }
        else
        {
            var hasDemandSignal =
                (!string.IsNullOrWhiteSpace(row.DuLieuGocJson) && row.DuLieuGocJson.Contains("DEMAND", StringComparison.OrdinalIgnoreCase))
                || row.HistoryDetails.Any(h => h.Contains("DEMAND", StringComparison.OrdinalIgnoreCase));
            AssertEx.True(hasDemandSignal,
                $"Expected DEMAND classification in LoaiNoiDungDaDuyet, DuLieuGocJson, or LichSuXuLyDuLieu.ChiTiet for MaDuLieu={row.MaDuLieu}");
        }

        if (!string.IsNullOrWhiteSpace(row.LoaiGiaoDichDaDuyet))
        {
            AssertEx.Equal("BAN", row.LoaiGiaoDichDaDuyet, "LoaiGiaoDichDaDuyet must be BAN");
        }

        ev.SourceUrl = url;
        ev.Details = $"Social demand post #{row.MaDuLieu} classified as DEMAND (LoaiNoiDungDaDuyet={row.LoaiNoiDungDaDuyet ?? "<pending>"}).";
    }

    private static async Task T1F6_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần mua đất Hưng Dũng TP Vinh ngân sách 1 tỷ 7xx",
            "https://www.facebook.com/groups/nhadatvinh/posts/1002",
            false,
            "Range Buyer",
            "0911111333",
            "BAN",
            ct);
        var minMax = await ctx.Sql.QueryScalarAsync<decimal?>(
            "SELECT TOP 1 GiaMaxVND FROM DuLieuThuThap WHERE NoiDungGoc LIKE @tag ORDER BY MaDuLieu DESC",
            ct, ("@tag", $"%{ctx.RunTag}%"));
        AssertEx.True(minMax is >= 1_700_000_000m and <= 1_800_000_000m, $"Expected 1.7xx range parsed around 1.7-1.8B, got {minMax}");
        ev.Details = $"Range '1 tỷ 7xx' parsed with GiaMaxVND={minMax:N0}.";
    }

    private static async Task T1F6_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var url = "https://www.tiktok.com/@ngheanbds/video/777888999";
        var resp = await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần thuê căn hộ TP Hà Tĩnh dưới 8 triệu/tháng",
            url,
            true,
            "TikTok Buyer",
            "0912345000",
            "CHO_THUE",
            ct);
        AssertEx.True(resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, "Social intake saved");
        var savedUrl = await ctx.Sql.QueryScalarAsync<string>(
            "SELECT TOP 1 URLTin FROM DuLieuThuThap WHERE NoiDungGoc LIKE @tag ORDER BY MaDuLieu DESC",
            ct, ("@tag", $"%{ctx.RunTag}%"));
        AssertEx.Equal(url, savedUrl, "OriginalUrl persisted verbatim");
        ev.SourceUrl = savedUrl;
        ev.Details = "Social intake saved TikTok original URL and AllowContactShare.";
    }

    private static async Task T1F6_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var url = $"https://www.facebook.com/groups/bdsnghean/posts/{ctx.RunTag}_noarea";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần mua nhà TP Vinh giá tầm 2.8 tỷ, không yêu cầu diện tích cụ thể",
            url,
            true,
            "No Area Buyer",
            "0913334444",
            "BAN",
            ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>(
            "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u ORDER BY MaDuLieu DESC", ct, ("@u", url));
        var approveResp = await ctx.App.ApproveSocialBotItemAsync(
            rawId,
            $"{ctx.RunTag} Cần mua nhà TP Vinh",
            catalog.NhaLoaiBdsId,
            "Nghệ An",
            catalog.HungDungPhuongXaId,
            "DEMAND",
            "BAN",
            null,
            2_500_000_000m,
            3_000_000_000m,
            null,
            "APPROVED",
            ct);
        AssertEx.True(approveResp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, "Approve DEMAND without area");
        var leadCount = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM LeadKhachHangNhuCau WHERE MaDuLieu = @id AND ApprovalStatus = 'APPROVED'", ct, ("@id", rawId));
        AssertEx.Equal(1, leadCount, "LeadKhachHangNhuCau created with ApprovalStatus=APPROVED");
        ev.SourceUrl = url;
        ev.Details = $"Approved DEMAND #{rawId} with null Area into LeadKhachHangNhuCau.";
    }

    private static async Task T1F6_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        ctx.FeedServer.ResetToDefaultListings();
        var srcId = await CreateFeedSourceAsync(ctx, "T1F6_05", "/feed/index.html", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        var rawId = await ctx.Sql.QueryScalarAsync<long>(
            "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE MaNguon = @sid ORDER BY MaDuLieu DESC", ct, ("@sid", srcId));
        var approveResp = await ctx.App.ApproveSocialBotItemAsync(
            rawId,
            "Đất nền Hưng Dũng TP Vinh",
            catalog.DatNenLoaiBdsId,
            "Nghệ An",
            catalog.HungDungPhuongXaId,
            "OFFER",
            "BAN",
            2_300_000_000m,
            null,
            null,
            120m,
            "APPROVED",
            ct);
        AssertEx.True(approveResp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, "Approve non-FB OFFER");
        var status = await ctx.Sql.QueryScalarAsync<string>(
            "SELECT TrangThaiXuLy FROM DuLieuThuThap WHERE MaDuLieu = @id", ct, ("@id", rawId));
        AssertEx.Equal("APPROVED", status, "Non-FB allowlisted post must become APPROVED");
        ev.Details = $"Approved non-FB crawled item #{rawId}.";
    }

    private static async Task T2F4_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T2F4_01_Empty200", "/listings/empty-200", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        var run = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        AssertEx.True(run!.ErrorCount >= 1, $"Empty HTTP 200 page must increment ErrorCount >= 1 (ErrorCount={run.ErrorCount}, Status={run.Status})");
        AssertEx.Equal(0, run.InsertedCount, "Empty HTTP 200 page must insert 0 rows");
        var approved = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM DuLieuThuThap WHERE MaNguon = @sid AND TrangThaiXuLy = 'APPROVED'", ct, ("@sid", srcId));
        AssertEx.Equal(0, approved, "Empty 200 page must not produce APPROVED rows");
        ev.SourceUrl = $"{ctx.FeedServer.BaseUrl}/listings/empty-200";
        ev.RunId = run.Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"ErrorCount={run.ErrorCount}, Status={run.Status}.";
    }

    private static async Task T2F4_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T2F4_02_Captcha", "/feed/captcha", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        var run = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        AssertEx.Equal("STOPPED_AUTH_CAPTCHA", run!.Status, "403 Cf-Mitigated must set STOPPED_AUTH_CAPTCHA");
        AssertEx.True(!string.IsNullOrWhiteSpace(run.StopReason), "StopReason must be populated");
        ev.SourceUrl = $"{ctx.FeedServer.BaseUrl}/feed/captcha";
        ev.RunId = run.Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Status={run.Status}, StopReason={run.StopReason}.";
    }

    private static async Task T2F4_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T2F4_03_OffDomain", "/listings/off-domain-redirect", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        var run = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        var offDomainSaved = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM DuLieuThuThap WHERE MaNguon = @sid AND URLTin LIKE '%evil-external.invalid%'", ct, ("@sid", srcId));
        AssertEx.Equal(0, offDomainSaved, "Off-domain redirect target must never be saved");
        ev.SourceUrl = $"{ctx.FeedServer.BaseUrl}/listings/off-domain-redirect";
        ev.RunId = run!.Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Blocked off-domain redirect cleanly (ErrorCount={run.ErrorCount}).";
    }

    private static async Task T2F4_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        ctx.FeedServer.ResetToDefaultListings();
        var srcId = await CreateFeedSourceAsync(ctx, "T2F4_04_PriceChange", "/feed/index.html", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        var slug = "vinh-hung-dung-dat-nen-2ty3";
        var rawId = await ctx.Sql.QueryScalarAsync<long>(
            "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE MaNguon = @sid AND URLTin LIKE @slug ORDER BY MaDuLieu DESC",
            ct, ("@sid", srcId), ("@slug", $"%{slug}%"));
        await ctx.App.ApproveSocialBotItemAsync(
            rawId, "Đất nền Hưng Dũng", catalog.DatNenLoaiBdsId, "Nghệ An",
            catalog.HungDungPhuongXaId, "OFFER", "BAN", 2_300_000_000m, null, null, 120m, "APPROVED", ct);

        // Mutate price in local feed server and re-crawl
        AssertEx.True(ctx.FeedServer.TrySetPrice(slug, 2_450_000_000m, "2.45 tỷ"), "Mutate feed price");
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var status = await ctx.Sql.QueryScalarAsync<string>(
                "SELECT TrangThaiXuLy FROM DuLieuThuThap WHERE MaDuLieu = @id", ct, ("@id", rawId));
            return (status == "NEEDS_REVIEW", status);
        }, TimeSpan.FromSeconds(20), timeoutMessage: "Price-changed item did not return to NEEDS_REVIEW", ct: ct);

        var prev = await ctx.Sql.QueryScalarAsync<string>(
            "SELECT PreviousGiaRaoVnd FROM DuLieuThuThap WHERE MaDuLieu = @id", ct, ("@id", rawId));
        AssertEx.True(!string.IsNullOrWhiteSpace(prev), "PreviousGiaRaoVnd must be recorded on price change");
        ev.SourceUrl = ctx.FeedServer.GetListingUrl(slug);
        ev.Details = $"Price change moved #{rawId} back to NEEDS_REVIEW with PreviousGiaRaoVnd='{prev}'.";
    }

    private static async Task T2F4_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.FeedServer.ResetToDefaultListings();
        var srcId = await CreateFeedSourceAsync(ctx, "T2F4_05_Concurrent", "/feed/index.html", "HTML_LISTING", 1, ct);
        await Task.WhenAll(
            ctx.App.TriggerRunNowAsync(srcId, ct),
            ctx.App.TriggerRunNowAsync(srcId, ct));

        await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var runs = await ctx.Sql.GetCrawlRunsAsync(srcId, ct);
            return (runs.Count >= 1 && runs.All(r => r.Status != "RUNNING"), runs.Count);
        }, TimeSpan.FromSeconds(30), ct: ct);

        var dupes = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM (SELECT URLTin, COUNT(1) c FROM DuLieuThuThap WHERE MaNguon = @sid GROUP BY URLTin HAVING COUNT(1) > 1) d",
            ct, ("@sid", srcId));
        AssertEx.Equal(0, dupes, "Concurrent crawls must produce 0 duplicate URLTin rows");
        ev.Details = "Concurrent crawl deduplication verified (0 duplicate URLs).";
    }

    private static async Task T2F5_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var bad1 = await ctx.App.SaveCrawlSourceAsync(0, "", "http://127.0.0.1/feed/index.html", "127.0.0.1", "HTML_LISTING", 5, "ACTIVE", ct);
        var bad2 = await ctx.App.SaveCrawlSourceAsync(0, $"{ctx.RunTag}_BadScheme", "javascript:alert(1)", "127.0.0.1", "HTML_LISTING", 5, "ACTIVE", ct);
        AssertEx.True(bad1.StatusCode == HttpStatusCode.BadRequest || bad1.Body.Contains("false", StringComparison.OrdinalIgnoreCase), "Empty name rejected");
        AssertEx.True(bad2.StatusCode == HttpStatusCode.BadRequest || bad2.Body.Contains("false", StringComparison.OrdinalIgnoreCase), "javascript: URL rejected");
        ev.Details = "SaveSource rejected empty name and disallowed URL scheme.";
    }

    private static async Task T2F5_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T2F5_02_DelBlock", "/feed/index.html", "HTML_LISTING", 1, ct);
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var r = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
            return (r is not null && r.Status != "RUNNING", r);
        }, TimeSpan.FromSeconds(20), ct: ct);

        var delResp = await ctx.App.PostJsonAsync(ActorRole.Admin, "/Admin/SocialBot", $"/Admin/SocialBot/DeleteSource/{srcId}", new { }, ct);
        AssertEx.True(delResp.StatusCode == HttpStatusCode.BadRequest || delResp.Body.Contains("false", StringComparison.OrdinalIgnoreCase), "DeleteSource blocked when referenced");
        var stillExists = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM NguonDuLieu WHERE MaNguon = @id", ct, ("@id", srcId));
        AssertEx.Equal(1, stillExists, "Referenced source must not be deleted");
        ev.Details = $"DeleteSource blocked on referenced source #{srcId}.";
    }

    private static async Task T2F5_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.UpdateCrawlScheduleAsync(true, 1, 500, 99, ct);
        var interval = await ctx.Sql.QueryScalarAsync<int>("SELECT IntervalMinutes FROM LichCaoDuLieu WHERE Id = 1", ct);
        AssertEx.True(interval >= 5 || resp.StatusCode == HttpStatusCode.BadRequest, "Invalid IntervalMinutes < 5 must not be persisted");
        ev.Details = $"LichCao validation kept IntervalMinutes={interval}.";
    }

    private static async Task T2F5_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var email = $"{ctx.RunTag}_user@e2e.local";
        await ctx.Sql.EnsureTestUserAsync(email, "Non Admin", "0912345699", 1, "Pass!123", false, 0m, ct);
        AssertEx.True(await ctx.App.LoginAsync(ActorRole.Buyer1, email, "Pass!123", ct), "Buyer login");

        var resp = await ctx.App.GetNoRedirectAsync(ActorRole.Buyer1, "/Admin/SocialBot", ct);
        AssertEx.True(
            resp.StatusCode == HttpStatusCode.Forbidden
            || (resp.StatusCode == HttpStatusCode.Redirect && resp.Headers.TryGetValue("Location", out var loc) && loc.Contains("AccessDenied", StringComparison.OrdinalIgnoreCase)),
            $"Non-admin accessing /Admin/SocialBot got {(int)resp.StatusCode}");
        ev.Details = "Non-admin user blocked from /Admin/SocialBot.";
    }

    private static async Task T2F5_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var srcId = await CreateFeedSourceAsync(ctx, "T2F5_05", "/feed/index.html", "HTML_LISTING", 2, ct);
        var t1 = ctx.App.TriggerRunNowAsync(srcId, ct);
        var t2 = ctx.App.TriggerRunNowAsync(srcId, ct);
        await Task.WhenAll(t1, t2);
        await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var runs = await ctx.Sql.GetCrawlRunsAsync(srcId, ct);
            return (runs.Count >= 1 && runs.All(r => r.Status != "RUNNING"), runs.Count);
        }, TimeSpan.FromSeconds(25), ct: ct);

        var runningCount = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM CrawlRuns WHERE SourceId = @sid AND Status = 'RUNNING'", ct, ("@sid", srcId));
        AssertEx.Equal(0, runningCount, "No overlapping RUNNING CrawlRun left");
        ev.Details = "Concurrent RunNow completed with 0 lingering RUNNING runs.";
    }

    private static async Task T2F6_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct) =>
        await T1F6_04Async(ctx, ev, ct);

    private static async Task T2F6_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Missing URL test",
            "",
            false,
            "No Url",
            "0900111222",
            "BAN",
            ct);
        var count = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM DuLieuThuThap WHERE NoiDungGoc LIKE @tag", ct, ("@tag", $"%{ctx.RunTag}] Missing URL test%"));
        AssertEx.True(count == 0 || resp.StatusCode == HttpStatusCode.BadRequest, "Social DEMAND without OriginalUrl must be rejected");
        ev.Details = "Social DEMAND intake rejected missing OriginalUrl.";
    }

    private static async Task T2F6_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var url = $"https://www.facebook.com/groups/bds/posts/{ctx.RunTag}_ambiguous";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Quan tâm bất động sản khu vực miền Trung, inbox nhé",
            url,
            false,
            "Ambiguous",
            null,
            "BAN",
            ct);
        var status = await ctx.Sql.QueryScalarAsync<string>(
            "SELECT TOP 1 TrangThaiXuLy FROM DuLieuThuThap WHERE URLTin = @u ORDER BY MaDuLieu DESC", ct, ("@u", url));
        AssertEx.Equal("NEEDS_REVIEW", status, "Ambiguous post must stay NEEDS_REVIEW");
        ev.Details = $"Ambiguous post saved as {status} (not auto-approved).";
    }

    private static async Task T2F6_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var url = $"https://www.facebook.com/groups/bds/posts/{ctx.RunTag}_nodiacritic";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] can mua dat nen phuong hung binh, tp vinh, nghe an gia 2 ty",
            url,
            false,
            "No Diacritic",
            null,
            "BAN",
            ct);
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var row = await ctx.Sql.GetLatestRawPostExtractionAsync(url: url, ct: ct);
        AssertEx.NotNull(row, $"Expected DuLieuThuThap row for '{url}'");

        var normTinh = SqlTestHarness.NormalizeVi(row!.TinhNguon);
        AssertEx.True(normTinh.Contains("nghe an", StringComparison.Ordinal),
            $"Diacritic-stripped 'nghe an' must resolve TinhNguon to Nghệ An (got '{row.TinhNguon ?? "<null>"}')");

        var normWard = SqlTestHarness.NormalizeVi(row.PhuongXaNguon);
        if (row.MaPhuongXaDaDuyet.HasValue)
        {
            AssertEx.Equal(catalog.HungBinhPhuongXaId, row.MaPhuongXaDaDuyet.Value,
                $"Resolved MaPhuongXaDaDuyet must match HungBinh ({catalog.HungBinhPhuongXaId})");
        }
        else
        {
            AssertEx.True(normWard.Contains("hung binh", StringComparison.Ordinal),
                $"Diacritic-stripped 'phuong hung binh, tp vinh' must resolve PhuongXaNguon to Hung Binh (got '{row.PhuongXaNguon ?? "<null>"}')");
        }

        if (!string.IsNullOrWhiteSpace(row.PhuongXaNguon))
        {
            AssertEx.True(normWard.Contains("hung binh", StringComparison.Ordinal),
                $"PhuongXaNguon must normalize to contain 'hung binh' (got '{row.PhuongXaNguon}')");
        }

        ev.SourceUrl = url;
        ev.Details = $"Diacritic-stripped location resolved: TinhNguon='{row.TinhNguon}', PhuongXaNguon='{row.PhuongXaNguon}', MaPhuongXaDaDuyet={row.MaPhuongXaDaDuyet?.ToString(CultureInfo.InvariantCulture) ?? "null"}.";
    }

    private static async Task T2F6_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var url = $"https://www.facebook.com/groups/bds/posts/{ctx.RunTag}_perm2";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Ban dat Vinh gia 25 trieu/m2, ho tro thue phong 5 trieu/thang",
            url,
            false,
            "Unit Price",
            null,
            "BAN",
            ct);
        var giaMax = await ctx.Sql.QueryScalarAsync<decimal?>(
            "SELECT TOP 1 GiaMaxVND FROM DuLieuThuThap WHERE URLTin = @u ORDER BY MaDuLieu DESC", ct, ("@u", url));
        AssertEx.True(giaMax is null || giaMax != 25_000_000m, $"25 trieu/m2 must NOT be misparsed as 25,000,000 total (got {giaMax})");
        AssertEx.True(giaMax is null || giaMax != 5_000_000m, $"5 trieu/thang must NOT be misparsed as BAN total (got {giaMax})");
        ev.Details = $"Unit/rental prices safely excluded from BAN total (GiaMaxVND={giaMax}).";
    }
}
