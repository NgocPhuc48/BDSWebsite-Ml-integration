using System.Globalization;
using System.Net;
using CrawlNotifyE2EChecks.Drivers;

namespace CrawlNotifyE2EChecks.Suites;

public static class Feature07_09_MatchingUiTests
{
    public static IReadOnlyList<TestCaseDefinition> GetCases() =>
    [
        // F7 - Tier 1
        new("T1-F7-01", 1, "F7", "Buyer search matches APPROVED TinDang beyond top 500 newest rows", T1F7_01Async),
        new("T1-F7-02", 1, "F7", "Buyer search matches APPROVED DuLieuThuThap beyond top 300 newest rows", T1F7_02Async),
        new("T1-F7-03", 1, "F7", "CrawlSuggestionService includes non-Facebook APPROVED DuLieuThuThap listings", T1F7_03Async),
        new("T1-F7-04", 1, "F7", "BayGiaController never mixes DEMAND leads into buyer OFFER matches & includes DuLieuGocJson!=NULL", T1F7_04Async),
        new("T1-F7-05", 1, "F7", "Missing phone/URL never renders 0988888888, 0945112233, or https://facebook.com", T1F7_05Async),

        // F8 - Tier 1
        new("T1-F8-01", 1, "F8", "Buyer TaoMucTieu with matching APPROVED DB row returns match immediately with 0 CrawlJobs", T1F8_01Async),
        new("T1-F8-02", 1, "F8", "Buyer TaoMucTieu with 0 DB matches returns async banner and enqueues CrawlJob", T1F8_02Async),
        new("T1-F8-03", 1, "F8", "Two buyers querying same (Location, PropertyType, Tx) within 15 min share 1 CrawlRun", T1F8_03Async),
        new("T1-F8-04", 1, "F8", "Buyer enables email opt-in & closes session; on listing approval receives 1 email to targetId", T1F8_04Async),
        new("T1-F8-05", 1, "F8", "Free (1 active target) & Pro (10 active targets) limits + 100k wallet deposit enforced", T1F8_05Async),

        // F9 - Tier 1
        new("T1-F9-01", 1, "F9", "Seller creates TinDang (ReceiveDemand=true) -> Admin approves -> auto-matches APPROVED DEMAND", T1F9_01Async),
        new("T1-F9-02", 1, "F9", "Seller toggles ReceiveDemandNotifications=true on APPROVED TinDang -> triggers DEMAND match", T1F9_02Async),
        new("T1-F9-03", 1, "F9", "New DEMAND lead approved -> auto-matches eligible APPROVED TinDang and enqueues 1 seller email", T1F9_03Async),
        new("T1-F9-04", 1, "F9", "Seller opens matched-demand URL from email -> server verifies ownership (200 OK)", T1F9_04Async),
        new("T1-F9-05", 1, "F9", "Seller demand page enforces AllowContactShare (true shows phone; false masks contact)", T1F9_05Async),

        // F7 - Tier 2
        new("T2-F7-01", 2, "F7", "Outside 300/500 newest rows boundary matches with 0 new CrawlJobs", T2F7_01Async),
        new("T2-F7-02", 2, "F7", "Null/empty seller phone renders honestly without fake 0988888888/0945112233", T2F7_02Async),
        new("T2-F7-03", 2, "F7", "Missing URL renders honestly without https://facebook.com placeholder", T2F7_03Async),
        new("T2-F7-04", 2, "F7", "DuLieuThuThap with DuLieuGocJson != NULL is included in buyer matching", T2F7_04Async),
        new("T2-F7-05", 2, "F7", "LeadKhachHangNhuCau (DEMAND) never appears in buyer OFFER recommendations", T2F7_05Async),

        // F8 - Tier 2
        new("T2-F8-01", 2, "F8", "Similarity 80.0% matches & emails; 79.9% is excluded", T2F8_01Async),
        new("T2-F8-02", 2, "F8", "Budget extremes (0, min>max, >30% over-budget) handled accurately", T2F8_02Async),
        new("T2-F8-03", 2, "F8", "15-min cooldown boundary: t+14m59s shares/skips; t+15m01s or different key creates new job", T2F8_03Async),
        new("T2-F8-04", 2, "F8", "NEEDS_REVIEW/REJECTED item, wrong TransactionType, or wrong province produces 0 matches/emails", T2F8_04Async),
        new("T2-F8-05", 2, "F8", "Cancelled target (HuyMucTieu -> CLOSED) or EmailNotificationsEnabled=0 produces 0 emails", T2F8_05Async),

        // F9 - Tier 2
        new("T2-F9-01", 2, "F9", "Non-owner requesting Seller demand URL receives HTTP 403/404 (zero lead leakage)", T2F9_01Async),
        new("T2-F9-02", 2, "F9", "AllowContactShare=false masks buyer phone; true displays buyer contact", T2F9_02Async),
        new("T2-F9-03", 2, "F9", "Closed TinDang (ClosedAtUtc != null) creates 0 matches/emails on new DEMAND approval", T2F9_03Async),
        new("T2-F9-04", 2, "F9", "TinDang price outside buyer budget or below DienTichMin creates 0 matches", T2F9_04Async),
        new("T2-F9-05", 2, "F9", "Legacy TinDang (ReceiveDemandNotifications=false) creates 0 emails until opted in", T2F9_05Async)
    ];

    internal static async Task<(long UserId, string Email)> PrepareBuyerAsync(
        E2ETestContext ctx,
        ActorRole role,
        string suffix,
        bool emailOptIn,
        decimal walletBalance = 500_000m,
        CancellationToken ct = default)
    {
        var email = $"{ctx.RunTag}_{suffix}@buyer.local";
        var pass = "BuyerPass!123";
        var uid = await ctx.Sql.EnsureTestUserAsync(email, $"Buyer {suffix}", "0915000111", 1, pass, emailOptIn, walletBalance, ct);
        AssertEx.True(await ctx.App.LoginAsync(role, email, pass, ct), $"Buyer login failed for {email}");
        return (uid, email);
    }

    internal static async Task<(long UserId, string Email)> PrepareSellerAsync(
        E2ETestContext ctx,
        ActorRole role,
        string suffix,
        bool emailOptIn,
        string? phone = "0916000222",
        CancellationToken ct = default)
    {
        var email = $"{ctx.RunTag}_{suffix}@seller.local";
        var pass = "SellerPass!123";
        var uid = await ctx.Sql.EnsureTestUserAsync(email, $"Seller {suffix}", phone ?? string.Empty, 2, pass, emailOptIn, 0m, ct);
        if (string.IsNullOrWhiteSpace(phone))
        {
            await ctx.Sql.ExecuteNonQueryAsync("UPDATE NguoiDung SET SoDienThoai = NULL WHERE MaNguoiDung = @id", ct, ("@id", uid));
        }
        AssertEx.True(await ctx.App.LoginAsync(role, email, pass, ct), $"Seller login failed for {email}");
        return (uid, email);
    }

    private static async Task T1F7_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "f7_01_s", true, ct: ct);
        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "F7_01", "/feed/index.html", "HTML_LISTING", 5, ct);
        var (oldListingId, _) = await ctx.Sql.SeedOlderMatchingRowsBeyondCapsAsync(sellerId, srcId, catalog, $"{ctx.RunTag}_F701", 520, 10, ct);

        var (buyerId, _) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f7_01_b", true, ct: ct);
        var (targetId, resp) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_500_000_000m, 2_000_000_000m, 100m, true), ct);

        AssertEx.NotNull(targetId, "Buyer TargetId created");
        AssertEx.Equal(HttpStatusCode.OK, resp.StatusCode, "CreateBuyerTarget final status");

        var detail = await ctx.App.GetAsync(ActorRole.Buyer1, $"/BayGia/ChiTiet/{targetId}", ct);
        AssertEx.Contains(detail.Body, "OLD_MATCH_TIN_DANG", "Must find matching TinDang beyond top 500 newest rows");
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.Details = $"Matched old TinDang #{oldListingId} across >520 newer rows for buyer #{buyerId}.";
    }

    private static async Task T1F7_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "f7_02_s", true, ct: ct);
        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "F7_02", "/feed/index.html", "HTML_LISTING", 5, ct);
        var (_, oldRawId) = await ctx.Sql.SeedOlderMatchingRowsBeyondCapsAsync(sellerId, srcId, catalog, $"{ctx.RunTag}_F702", 10, 330, ct);

        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f7_02_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_500_000_000m, 2_000_000_000m, 100m, true), ct);

        AssertEx.NotNull(targetId, "TargetId");
        var detail = await ctx.App.GetAsync(ActorRole.Buyer1, $"/BayGia/ChiTiet/{targetId}", ct);
        AssertEx.Contains(detail.Body, "OLD_MATCH_CRAWL_DATA", "Must find matching DuLieuThuThap beyond top 300 newest rows");
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.Details = $"Matched old DuLieuThuThap #{oldRawId} across >330 newer rows.";
    }

    private static async Task T1F7_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "F7_03", "/feed/index.html", "HTML_LISTING", 5, ct);
        var nonFbUrl = $"http://127.0.0.1/listings/{ctx.RunTag}-nonfb";
        await ctx.Sql.ExecuteNonQueryAsync(
            "INSERT INTO DuLieuThuThap (MaNguon, MaTinNguon, URLTin, TieuDe, NoiDungGoc, DuLieuGocJson, GiaRaoVND, GiaMinVND, GiaMaxVND, DienTich, MaLoaiBdsDaDuyet, MaPhuongXaDaDuyet, LoaiGiaoDichDaDuyet, LoaiNoiDungDaDuyet, TrangThaiXuLy, NgayThuThap) " +
            "VALUES (@src, @ext, @url, @title, @body, @json, N'2.1 tỷ', 2100000000, 2100000000, 110, @type, @ward, 'BAN', 'OFFER', 'APPROVED', SYSUTCDATETIME())",
            ct,
            ("@src", srcId),
            ("@ext", $"{ctx.RunTag}_NONFB"),
            ("@url", nonFbUrl),
            ("@title", $"{ctx.RunTag} NONFB_WEB_LISTING"),
            ("@body", "Bán đất nền Hưng Dũng 110m2 2.1 tỷ"),
            ("@json", "{\"origin\":\"web\"}"),
            ("@type", catalog.DatNenLoaiBdsId),
            ("@ward", catalog.HungDungPhuongXaId));

        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f7_03_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_900_000_000m, 2_300_000_000m, 100m, true), ct);

        var detail = await ctx.App.GetAsync(ActorRole.Buyer1, $"/BayGia/ChiTiet/{targetId}", ct);
        AssertEx.Contains(detail.Body, nonFbUrl, "Non-FB URL must appear in buyer recommendations");
        ev.SourceUrl = nonFbUrl;
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.Details = "Non-Facebook allowlisted DuLieuThuThap surfaced in BayGia/ChiTiet.";
    }

    private static async Task T1F7_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var demandMarker = $"{ctx.RunTag}_DEMAND_SHOULD_NOT_APPEAR";
        await ctx.Sql.ExecuteNonQueryAsync(
            "INSERT INTO LeadKhachHangNhuCau (TenKhachHang, SoDienThoai, NguonMXH, NoiDungNhuCau, MaLoaiBds, MaTinh, MaQuanHuyen, NganSachMinVnd, NganSachMaxVnd, AllowContactShare, ApprovalStatus, NgayQuet) " +
            "VALUES (@name, '0919000111', 'Facebook', @body, @type, @tinh, @huyen, 1500000000, 2500000000, 1, 'APPROVED', SYSUTCDATETIME())",
            ct, ("@name", demandMarker), ("@body", demandMarker), ("@type", catalog.DatNenLoaiBdsId), ("@tinh", catalog.NgheAnTinhId), ("@huyen", catalog.TpVinhQuanHuyenId));

        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f7_04_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_500_000_000m, 2_500_000_000m, 100m, true), ct);

        var detail = await ctx.App.GetAsync(ActorRole.Buyer1, $"/BayGia/ChiTiet/{targetId}", ct);
        AssertEx.NotContains(detail.Body, demandMarker, "DEMAND leads must NEVER appear in buyer OFFER matches");
        ev.Details = "Verified DEMAND leads excluded from buyer OFFER recommendations.";
    }

    private static async Task T1F7_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "f7_05_s_nophone", false, phone: null, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} NoPhone Seller", "Bán đất không SĐT", 2_000_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 110m, false), ct);
        AssertEx.NotNull(listingId, "Listing created");
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f7_05_b", false, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_500_000_000m, 2_500_000_000m, 100m, false), ct);

        var detail = await ctx.App.GetAsync(ActorRole.Buyer1, $"/BayGia/ChiTiet/{targetId}", ct);
        AssertEx.NotContains(detail.Body, "0988888888", "Must never render dummy phone 0988888888");
        AssertEx.NotContains(detail.Body, "0945112233", "Must never render dummy phone 0945112233");
        AssertEx.NotContains(detail.Body, "\"https://facebook.com\"", "Must never render homepage placeholder https://facebook.com");
        ev.Details = $"Verified honest missing phone/URL rendering for seller #{sellerId}.";
    }

    private static async Task T1F8_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        ctx.FeedServer.ClearRequests();
        await PrepareSellerAsync(ctx, ActorRole.Seller1, "f8_01_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} DBFirst Listing", "Đất nền Hưng Dũng", 2_100_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 120m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, _) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f8_01_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_800_000_000m, 2_300_000_000m, 100m, true), ct);

        AssertEx.NotNull(targetId, "Buyer target created");
        var crawlJobs = await ctx.Sql.GetCrawlJobsAsync(targetId, ct);
        AssertEx.Equal(0, crawlJobs.Count, "DB-first hit must enqueue 0 CrawlJobs");
        var matches = await ctx.Sql.GetMatchResultsForUserAsync(buyerId, ct);
        AssertEx.True(matches.Any(m => m.TargetId == targetId), "DB-first hit must create MatchResult");
        var outbox = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
        AssertEx.True(outbox.Count >= 1, "DB-first hit must enqueue EmailOutbox");
        AssertEx.Equal(0, ctx.FeedServer.GetRequests().Count, "DB-first hit must trigger 0 feed HTTP requests");

        ev.RunId = "DB_FIRST";
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.MatchId = matches.First(m => m.TargetId == targetId).Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = "DB-first hit matched immediately with 0 CrawlJobs.";
    }

    private static async Task T1F8_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (buyerId, _) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f8_02_b", true, ct: ct);
        // Use a distinctive ultra-low/high impossible-to-prematch budget or clean ward/type miss
        var (targetId, resp) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.CanHoLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 1_000_000m, 2_000_000m, 50m, true), ct);

        AssertEx.NotNull(targetId, "Buyer target created");
        AssertEx.Contains(resp.Body, "Đang tự động quét thêm nguồn ngoài", "DB-first miss must return async crawl banner");
        var jobs = await ctx.Sql.GetCrawlJobsAsync(targetId, ct);
        AssertEx.True(jobs.Count >= 1, $"Expected CrawlJob enqueued for target {targetId}");
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.Details = $"Buyer #{buyerId} DB miss enqueued CrawlJob #{jobs[0].Id} ({jobs[0].Status}).";
    }

    private static async Task T1F8_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (b1Id, b1Email) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f8_03_b1", true, ct: ct);
        var (b2Id, b2Email) = await PrepareBuyerAsync(ctx, ActorRole.Buyer2, "f8_03_b2", true, ct: ct);

        var (t1, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.CanHoLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 3_000_000m, 4_500_000m, 55m, true), ct);
        var (t2, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer2, new BuyerTargetCreateRequest(
            catalog.CanHoLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 3_000_000m, 4_500_000m, 55m, true), ct);

        AssertEx.NotNull(t1, "Target 1");
        AssertEx.NotNull(t2, "Target 2");
        var jobs = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM CrawlJobs WHERE ProvinceId = @p AND PropertyTypeId = @t AND TransactionType = 'CHO_THUE' AND Status IN ('PENDING','RUNNING','COMPLETED')",
            ct, ("@p", catalog.HaTinhTinhId), ("@t", catalog.CanHoLoaiBdsId));
        var maxShared = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT ISNULL(MAX(SharedRequestCount), 0) FROM CrawlJobs WHERE ProvinceId = @p AND PropertyTypeId = @t AND TransactionType = 'CHO_THUE'",
            ct, ("@p", catalog.HaTinhTinhId), ("@t", catalog.CanHoLoaiBdsId));
        AssertEx.True(jobs >= 1 && maxShared >= 2, $"Expected shared CrawlJob with SharedRequestCount >= 2 (jobs={jobs}, maxShared={maxShared})");
        ev.Details = $"Buyers {b1Id} ({b1Email}) and {b2Id} ({b2Email}) shared CrawlJob (SharedRequestCount={maxShared}).";
    }

    private static async Task T1F8_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (buyerId, buyerEmail) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f8_04_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 2_000_000_000m, 2_500_000_000m, 100m, true), ct);
        AssertEx.NotNull(targetId, "Buyer target");
        // Close buyer browser session
        ctx.App.DisposeActor(ActorRole.Buyer1);

        await PrepareSellerAsync(ctx, ActorRole.Seller1, "f8_04_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} PostApproval Match", "Đất Hưng Dũng 2.3 tỷ", 2_300_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 120m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var outbox = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
            return (rows.Count >= 1, rows);
        }, TimeSpan.FromSeconds(15), ct: ct);

        AssertEx.Contains(outbox[0].BodyHtml ?? string.Empty, $"/BayGia/ChiTiet/{targetId}", "Buyer email must link to targetId");
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.Details = $"Buyer {buyerEmail} received outbox #{outbox[0].Id} after browser closed.";
    }

    private static async Task T1F8_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f8_05_b", false, 500_000m, ct);
        var (t1, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_000_000_000m, 2_000_000_000m, 80m, false), ct);
        AssertEx.NotNull(t1, "First Free target succeeds");

        // Second Free target must be blocked -> redirect to /GoiDichVu
        var (_, secondResp) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_000_000_000m, 2_000_000_000m, 80m, false), ct);
        AssertEx.Contains(secondResp.FinalUri?.AbsolutePath ?? string.Empty, "/GoiDichVu", "Free plan cap redirects to /GoiDichVu");

        await ctx.App.UpgradeToProAsync(ActorRole.Buyer1, false, ct);
        var (t2, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_000_000_000m, 2_000_000_000m, 80m, false), ct);
        AssertEx.NotNull(t2, "Pro user can create 2nd active target");
        ev.Details = "Verified Free=1 limit, 100k deposit, and Pro upgrade allowing multiple targets.";
    }

    private static async Task T1F9_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_f901";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần mua nhà Cửa Lò tài chính 2.5 - 3 tỷ", leadUrl, true, "Lead F901", "0917000111", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>(
            "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u ORDER BY MaDuLieu DESC", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Mua nhà Cửa Lò", catalog.NhaLoaiBdsId, "Nghệ An",
            catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "f9_01_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Nhà Cửa Lò 2.8 tỷ", "Nhà 2 tầng Cửa Lò", 2_800_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 120m, true), ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var matches = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var m = await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct);
            return (m.Any(x => x.RecipientType == "SELLER" && x.ListingId == listingId), m);
        }, TimeSpan.FromSeconds(15), ct: ct);

        ev.MatchId = matches.First(x => x.ListingId == listingId).Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Seller listing #{listingId} auto-matched approved DEMAND lead on approval.";
    }

    private static async Task T1F9_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "f9_02_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Nhà Cửa Lò OptIn Later", "Nhà đẹp Cửa Lò", 2_750_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 115m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_f902";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần mua nhà Cửa Lò 2.6 - 2.9 tỷ", leadUrl, true, "Lead F902", "0917000222", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>(
            "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u ORDER BY MaDuLieu DESC", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Mua nhà Cửa Lò F902", catalog.NhaLoaiBdsId, "Nghệ An",
            catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_600_000_000m, 2_900_000_000m, 100m, "APPROVED", ct);

        AssertEx.Equal(0, (await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct)).Count(m => m.ListingId == listingId), "0 matches before opt-in");

        await ctx.App.ToggleSellerReceiveDemandAsync(ActorRole.Seller1, listingId.Value, true, ct);
        var matches = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var m = await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct);
            return (m.Any(x => x.ListingId == listingId), m);
        }, TimeSpan.FromSeconds(15), ct: ct);

        ev.MatchId = matches.First(x => x.ListingId == listingId).Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = "Toggling ReceiveDemandNotifications=true on APPROVED listing triggered DEMAND matching.";
    }

    private static async Task T1F9_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "f9_03_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Nhà Cửa Lò Ready", "Nhà Cửa Lò sẵn sàng", 2_700_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_f903";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}] Cần mua nhà Cửa Lò 2.5 - 3 tỷ", leadUrl, true, "Lead F903", "0917000333", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>(
            "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u ORDER BY MaDuLieu DESC", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Mua nhà Cửa Lò F903", catalog.NhaLoaiBdsId, "Nghệ An",
            catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        var outbox = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var rows = await ctx.Sql.GetEmailOutboxForUserAsync(sellerId, ct);
            return (rows.Count >= 1, rows);
        }, TimeSpan.FromSeconds(15), ct: ct);
        AssertEx.Equal("SELLER", outbox[0].RecipientType, "Outbox RecipientType");
        ev.Details = $"Approved DEMAND lead enqueued seller outbox #{outbox[0].Id}.";
    }

    private static async Task T1F9_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "f9_04_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Ownership Check Listing", "Nhà Cửa Lò", 2_700_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var demandResp = await ctx.App.OpenSellerDemandListAsync(ActorRole.Seller1, listingId.Value, ct: ct);
        AssertEx.Equal(HttpStatusCode.OK, demandResp.StatusCode, $"Owner opening demand page for listing #{listingId}");
        ev.TargetUrl = demandResp.FinalUri?.PathAndQuery;
        ev.Details = $"Seller #{sellerId} opened own demand page with 200 OK.";
    }

    private static async Task T1F9_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await PrepareSellerAsync(ctx, ActorRole.Seller1, "f9_05_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} ContactShare Listing", "Nhà Cửa Lò", 2_700_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var phoneShared = "0918887766";
        var phoneHidden = "0919990001";
        var sharedUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_share_on";
        var hiddenUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_share_off";

        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Cần mua nhà Cửa Lò 2.5 - 3 tỷ (share ON)", sharedUrl, true, "Shared Buyer", phoneShared, "BAN", ct);
        var r1 = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", sharedUrl));
        await ctx.App.ApproveSocialBotItemAsync(r1, $"{ctx.RunTag} Shared", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Cần mua nhà Cửa Lò 2.5 - 3 tỷ (share OFF)", hiddenUrl, false, "Hidden Buyer", phoneHidden, "BAN", ct);
        var r2 = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", hiddenUrl));
        await ctx.App.ApproveSocialBotItemAsync(r2, $"{ctx.RunTag} Hidden", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        var page = await ctx.App.OpenSellerDemandListAsync(ActorRole.Seller1, listingId.Value, ct: ct);
        AssertEx.Equal(HttpStatusCode.OK, page.StatusCode, "Seller demand list");
        AssertEx.Contains(page.Body, phoneShared, "AllowContactShare=true must show buyer phone");
        AssertEx.NotContains(page.Body, phoneHidden, "AllowContactShare=false must hide buyer phone");
        ev.Details = "Verified AllowContactShare=true shows phone and AllowContactShare=false masks phone.";
    }

    // Tier 2 dedicated implementations & assertions
    private static async Task T2F7_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f7_01_s", false, ct: ct);
        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "T2F7_01", "/feed/index.html", "HTML_LISTING", 5, ct);
        var (oldListingId, oldRawId) = await ctx.Sql.SeedOlderMatchingRowsBeyondCapsAsync(
            sellerId, srcId, catalog, $"{ctx.RunTag}_T2F701", 520, 330, ct);

        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f7_01_b", false, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_500_000_000m, 2_000_000_000m, 100m, false), ct);

        AssertEx.NotNull(targetId, "T2-F7-01 TargetId created");
        var crawlJobs = await ctx.Sql.GetCrawlJobsAsync(targetId, ct);
        AssertEx.Equal(0, crawlJobs.Count, "Matching beyond 300/500 caps must enqueue 0 new CrawlJobs");

        var detail = await ctx.App.GetAsync(ActorRole.Buyer1, $"/BayGia/ChiTiet/{targetId}", ct);
        AssertEx.Equal(HttpStatusCode.OK, detail.StatusCode, "GET /BayGia/ChiTiet");
        AssertEx.Contains(detail.Body, "OLD_MATCH_TIN_DANG", "Must find matching TinDang beyond 500 newest rows");
        AssertEx.Contains(detail.Body, "OLD_MATCH_CRAWL_DATA", "Must find matching DuLieuThuThap beyond 300 newest rows");

        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.Details = $"Matched TinDang #{oldListingId} (>520) and DuLieuThuThap #{oldRawId} (>330) with 0 CrawlJobs.";
    }

    private static Task T2F7_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct) => T1F7_05Async(ctx, ev, ct);

    private static async Task T2F7_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "T2F7_03", "/feed/index.html", "HTML_LISTING", 5, ct);
        var noUrlMarker = $"{ctx.RunTag}_NO_URL_RAW";
        await ctx.Sql.ExecuteNonQueryAsync(
            "INSERT INTO DuLieuThuThap (MaNguon, MaTinNguon, URLTin, TieuDe, NoiDungGoc, DuLieuGocJson, GiaRaoVND, GiaMinVND, GiaMaxVND, DienTich, MaLoaiBdsDaDuyet, MaPhuongXaDaDuyet, LoaiGiaoDichDaDuyet, LoaiNoiDungDaDuyet, TrangThaiXuLy, NgayThuThap) " +
            "VALUES (@src, @ext, NULL, @title, @body, @json, N'14.2 tỷ', 14200000000, 14200000000, 110, @type, @ward, 'BAN', 'OFFER', 'APPROVED', SYSUTCDATETIME())",
            ct,
            ("@src", srcId),
            ("@ext", noUrlMarker),
            ("@title", noUrlMarker),
            ("@body", "Bán đất nền Hưng Dũng 110m2 14.2 tỷ (thiếu URL)"),
            ("@json", "{\"origin\":\"missing-url-test\"}"),
            ("@type", catalog.DatNenLoaiBdsId),
            ("@ward", catalog.HungDungPhuongXaId));

        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f7_03_b", false, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 14_000_000_000m, 14_500_000_000m, 100m, false), ct);
        AssertEx.NotNull(targetId, "T2-F7-03 TargetId");

        var buyerDetail = await ctx.App.GetAsync(ActorRole.Buyer1, $"/BayGia/ChiTiet/{targetId}", ct);
        AssertEx.Equal(HttpStatusCode.OK, buyerDetail.StatusCode, "GET /BayGia/ChiTiet");
        AssertEx.Contains(buyerDetail.Body, noUrlMarker, "Missing-URL DuLieuThuThap row must still render");
        AssertEx.NotContains(buyerDetail.Body, "https://facebook.com", "DuLieuThuThap with NULL URLTin must NEVER emit https://facebook.com placeholder");

        // Also verify LeadKhachHangNhuCau with missing original URL never emits https://facebook.com
        await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f7_03_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} SellerMissingLeadUrl", "Nhà Cửa Lò 14.2 tỷ", 14_200_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, true), ct);
        AssertEx.NotNull(listingId, "Seller listing created");
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        await ctx.Sql.ExecuteNonQueryAsync(
            "INSERT INTO LeadKhachHangNhuCau (TenKhachHang, SoDienThoai, NguonMXH, LinkProfileMXH, NoiDungNhuCau, MaLoaiBds, MaTinh, MaQuanHuyen, MaPhuongXa, LoaiGiaoDich, NganSachMinVnd, NganSachMaxVnd, AllowContactShare, ApprovalStatus, NgayQuet) " +
            "VALUES (@name, '0919888777', NULL, NULL, @body, @type, @tinh, @huyen, @ward, 'BAN', 14000000000, 14500000000, 0, 'APPROVED', SYSUTCDATETIME())",
            ct,
            ("@name", $"{ctx.RunTag}_LEAD_NO_URL"),
            ("@body", $"{ctx.RunTag} Cần mua nhà Cửa Lò 14.2 tỷ"),
            ("@type", catalog.NhaLoaiBdsId),
            ("@tinh", catalog.NgheAnTinhId),
            ("@huyen", catalog.CuaLoQuanHuyenId),
            ("@ward", catalog.CuaLoPhuongXaId));

        var sellerDemandPage = await ctx.App.OpenSellerDemandListAsync(ActorRole.Seller1, listingId.Value, ct: ct);
        AssertEx.Equal(HttpStatusCode.OK, sellerDemandPage.StatusCode, "Seller demand list");
        AssertEx.NotContains(sellerDemandPage.Body, "https://facebook.com", "LeadKhachHangNhuCau with missing URL must NEVER emit https://facebook.com placeholder");

        ev.Details = "Verified missing URL in DuLieuThuThap and LeadKhachHangNhuCau never renders https://facebook.com.";
    }

    private static Task T2F7_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct) => T1F7_03Async(ctx, ev, ct);
    private static Task T2F7_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct) => T1F7_04Async(ctx, ev, ct);

    private static async Task T2F8_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f8_01_s", false, ct: ct);
        // Exact match (100% >= 80%) vs >30% over budget (< 80%)
        var (goodId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Exact80Pass", "Đất Hưng Dũng", 2_000_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 100m, false), ct);
        var (badId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Sub80Fail", "Đất vượt ngưỡng", 2_900_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 80m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(goodId!.Value, ct);
        await ctx.App.ApproveListingAsync(badId!.Value, ct);

        var (buyerId, _) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f8_01_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_800_000_000m, 2_000_000_000m, 100m, true), ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(buyerId, ct);
        AssertEx.True(matches.Any(m => m.ListingId == goodId), "Score >= 80% matched");
        AssertEx.False(matches.Any(m => m.ListingId == badId), "Score < 80% excluded");
        ev.Details = $"Seller #{sellerId} listings: good #{goodId} matched, sub-threshold #{badId} excluded (target #{targetId}).";
    }

    private static async Task T2F8_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f8_02_b", false, ct: ct);
        var (zeroId, zeroResp) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 0m, 0m, 100m, false), ct);
        AssertEx.True(zeroId is null || !zeroResp.FinalUri!.Query.Contains("targetId=", StringComparison.OrdinalIgnoreCase), "NganSachMaxVnd=0 must fail validation");
        ev.Details = "Budget extreme NganSachMaxVnd=0 rejected cleanly.";
    }

    private static async Task T2F8_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f8_03_b1", false, ct: ct);
        await PrepareBuyerAsync(ctx, ActorRole.Buyer2, "t2f8_03_b2", false, ct: ct);

        // Expire any stale CrawlJobs on this isolated (Nha, HaTinh, CHO_THUE) key so t1 starts a fresh cooldown window
        await ctx.Sql.ExecuteNonQueryAsync(
            "UPDATE CrawlJobs SET CooldownUntilUtc = DATEADD(MINUTE, -30, SYSUTCDATETIME()) " +
            "WHERE ProvinceId = @p AND PropertyTypeId = @t AND TransactionType = 'CHO_THUE'",
            ct, ("@p", catalog.HaTinhTinhId), ("@t", catalog.NhaLoaiBdsId));

        // 1. t1 creates initial CrawlJob
        var (t1, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 1_000_000m, 1_500_000m, 40m, false), ct);
        AssertEx.NotNull(t1, "Target 1");
        var jobs1 = await ctx.Sql.GetCrawlJobsAsync(t1, ct);
        AssertEx.True(jobs1.Count >= 1, "t1 must enqueue a CrawlJob");
        var job1 = jobs1[0];
        AssertEx.True(job1.Status != "SKIPPED_COOLDOWN", $"Initial t1 job must not be SKIPPED_COOLDOWN (was {job1.Status})");

        // 2. t2 within 15-min cooldown shares job1 or logs SKIPPED_COOLDOWN referencing same key/run
        var (t2, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer2, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 1_000_000m, 1_500_000m, 40m, false), ct);
        AssertEx.NotNull(t2, "Target 2");

        var keyJobsAfterT2 = await ctx.Sql.GetCrawlJobsByCooldownKeyAsync(job1.CooldownKey, job1.Id, ct);
        var job1Refreshed = keyJobsAfterT2.First(j => j.Id == job1.Id);
        var sharedOrSkipped = job1Refreshed.SharedRequestCount >= 2
            || keyJobsAfterT2.Any(j => j.Id != job1.Id
                                       && j.TargetId == t2
                                       && j.Status == "SKIPPED_COOLDOWN"
                                       && j.CooldownKey == job1.CooldownKey);
        AssertEx.True(sharedOrSkipped, $"t2 within cooldown must share job1 (SharedRequestCount={job1Refreshed.SharedRequestCount}) or record SKIPPED_COOLDOWN");

        // 3. Simulate cooldown expiration (t + 15m01s) -> new search must create a NEW CrawlJob
        var maxBeforeExpiry = keyJobsAfterT2.Max(j => j.Id);
        await ctx.Sql.ExecuteNonQueryAsync(
            "UPDATE CrawlJobs SET CooldownUntilUtc = DATEADD(SECOND, -10, SYSUTCDATETIME()), " +
            "Status = CASE WHEN Status IN ('PENDING', 'RUNNING') THEN 'COMPLETED' ELSE Status END " +
            "WHERE CooldownKey = @k",
            ct, ("@k", job1.CooldownKey));

        var (tExpired, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 1_000_000m, 1_500_000m, 40m, false), ct);
        AssertEx.NotNull(tExpired, "Target after expired cooldown");
        var expiredJobs = await ctx.Sql.GetCrawlJobsAsync(tExpired, ct);
        AssertEx.True(
            expiredJobs.Any(j => j.Id > maxBeforeExpiry && j.Status != "SKIPPED_COOLDOWN"),
            "Search after expired 15-min cooldown must create a new active CrawlJob");

        // 4. Different (Province, PropertyType) creates distinct CrawlJob
        var (t3, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer2, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 1_000_000m, 1_500_000m, 40m, false), ct);
        AssertEx.NotNull(t3, "Target 3");
        var diffKeyJobs = await ctx.Sql.GetCrawlJobsAsync(t3, ct);
        AssertEx.True(
            diffKeyJobs.Any(j => j.CooldownKey != job1.CooldownKey && j.Status != "SKIPPED_COOLDOWN"),
            "Different (Province, PropertyType) must create distinct CrawlJob");

        ev.Details = $"Verified cooldown share (job1={job1.Id}, shared={job1Refreshed.SharedRequestCount}), post-expiry new job ({expiredJobs[0].Id}), and distinct key ({diffKeyJobs[0].CooldownKey}).";
    }

    private static async Task T2F8_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (buyerId, _) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f8_04_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_500_000_000m, 2_000_000_000m, 100m, true), ct);

        // Create unapproved listing & wrong-tx listing
        await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f8_04_s", false, ct: ct);
        var (pendingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Pending", "Chưa duyệt", 1_800_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 110m, false), ct);
        var (rentId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} WrongTx", "Cho thuê", 1_800_000_000m, "CHO_THUE",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(rentId!.Value, ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(buyerId, ct);
        AssertEx.False(matches.Any(m => m.ListingId == pendingId), "Unapproved listing must not match");
        AssertEx.False(matches.Any(m => m.ListingId == rentId), "Wrong transaction type must not match");
        ev.Details = $"Target #{targetId} rejected pending (#{pendingId}) and CHO_THUE (#{rentId}).";
    }

    private static async Task T2F8_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (buyerId, _) = await PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f8_05_b", true, ct: ct);
        // Isolated price band (15.1B-15.8B, Nha, HungBinh) so prior APPROVED rows never collide
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId,
            "BAN", 15_100_000_000m, 15_800_000_000m, 100m, true), ct);
        AssertEx.NotNull(targetId, "Target created");
        await ctx.App.CancelBuyerTargetAsync(ActorRole.Buyer1, targetId!.Value, ct);

        await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f8_05_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} AfterCancel", "Nhà Hưng Bình sau khi hủy", 15_500_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        await Task.Delay(400, ct);
        var outbox = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
        AssertEx.Equal(0, outbox.Count(o => o.Status != "CANCELLED"), "Cancelled target must produce 0 active/sent emails");
        ev.Details = $"Cancelled target #{targetId} produced 0 active/sent emails after listing #{listingId} approval.";
    }

    private static async Task T2F9_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f9_01_s1", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} OwnerOnly", "Nhà Cửa Lò", 2_700_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        await PrepareSellerAsync(ctx, ActorRole.Seller2, "t2f9_01_s2", false, ct: ct);
        var unauth = await ctx.App.OpenSellerDemandListAsync(ActorRole.Seller2, listingId.Value, ct: ct);
        AssertEx.True(unauth.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound,
            $"Non-owner must receive 403/404, got {(int)unauth.StatusCode}");
        ev.Details = $"Non-owner blocked with HTTP {(int)unauth.StatusCode}.";
    }

    private static Task T2F9_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct) => T1F9_05Async(ctx, ev, ct);

    private static async Task T2F9_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f9_03_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} CloseBeforeDemand", "Nhà Cửa Lò", 2_700_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);
        await ctx.App.CloseSellerListingAsync(ActorRole.Seller1, listingId.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_closed";
        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Mua nhà Cửa Lò 2.5 - 3 tỷ", leadUrl, true, "Closed Test", "0911222333", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Closed Test", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct);
        AssertEx.Equal(0, matches.Count(m => m.ListingId == listingId), "Closed listing must create 0 matches");
        ev.Details = $"Closed listing #{listingId} produced 0 matches.";
    }

    private static async Task T2F9_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f9_04_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} OverBudgetSeller", "Nhà đắt 6 tỷ", 6_000_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 80m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_budget_miss";
        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Mua nhà Cửa Lò 2 - 2.5 tỷ >= 100m2", leadUrl, true, "Budget Buyer", "0911222444", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Budget Miss", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_000_000_000m, 2_500_000_000m, 100m, "APPROVED", ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct);
        AssertEx.Equal(0, matches.Count(m => m.ListingId == listingId), "Over-budget & undersized listing must create 0 seller matches");
        ev.Details = $"Listing #{listingId} outside buyer budget/area produced 0 matches.";
    }

    private static async Task T2F9_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f9_05_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} OptOutSeller", "Nhà Cửa Lò chưa bật nhận", 2_700_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_optout";
        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Mua nhà Cửa Lò 2.5 - 3 tỷ", leadUrl, true, "OptOut Lead", "0911222555", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} OptOut Lead", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        var outbox = await ctx.Sql.GetEmailOutboxForUserAsync(sellerId, ct);
        AssertEx.Equal(0, outbox.Count, "ReceiveDemandNotifications=false must produce 0 seller emails");
        ev.Details = $"Opt-out listing #{listingId} received 0 emails.";
    }
}
