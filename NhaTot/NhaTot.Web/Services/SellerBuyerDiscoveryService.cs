using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.Crawler;

namespace NhaTot.Web.Services;

public sealed record SellerUnlockResult(
    bool Success,
    bool AlreadyUnlocked,
    decimal FeeCharged,
    decimal CurrentBalance,
    string? ErrorCode,
    string Message);

public sealed record SellerManualCrawlResult(
    bool Success,
    string? ErrorCode,
    string Message,
    SellerManualScanSummaryDto? Summary);

public sealed record SellerInviteResult(
    bool Success,
    bool AlreadySent,
    string Message);

/// <summary>
/// Dịch vụ Mở khóa trả phí (Pay-per-Listing, miễn phí cho Gói Pro &amp; Admin),
/// Người dùng chủ động tự bấm quét khách mua thật trên MXH (Facebook / TikTok),
/// và Ghép khớp đa nguồn (Bài đăng cần mua + Bình luận hỏi mua + Khách đặt cọc Bẫy Giá) cho từng Tin đăng.
/// </summary>
public sealed class SellerBuyerDiscoveryService(
    NhaTotDbContext db,
    SubscriptionService subscription,
    FacebookPlaywrightService fbService,
    CrawlImportService crawlImporter,
    IMultiSourcePlaywrightCrawler multiCrawler,
    ISaleRadarService saleRadar,
    IMatchingNotificationService matching,
    ILogger<SellerBuyerDiscoveryService> logger)
{
    public const decimal DefaultUnlockFeePoints = 30_000m;
    public const string ConfigKeyUnlockFee = "SELLER_DEMAND_UNLOCK_FEE_POINTS";
    public const int DailyManualScanLimit = 5;
    public const int ManualScanCooldownSeconds = 120;

    private static readonly string[] DefaultNgheAnBuyerGroupUrls =
    [
        "https://www.facebook.com/groups/batdongsannghean247/",
        "https://www.facebook.com/groups/muabannhadatnghean/",
        "https://www.facebook.com/groups/muabannhadattpvinhnghean/"
    ];

    private static readonly string[] DefaultHaTinhBuyerGroupUrls =
    [
        "https://www.facebook.com/groups/muabannhadathatinh/",
        "https://www.facebook.com/groups/batdongsanhatinh/"
    ];

    public async Task<decimal> GetUnlockFeePointsAsync(CancellationToken ct = default)
    {
        var cfg = await db.CauHinhHeThongs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Khoa == ConfigKeyUnlockFee, ct);

        if (cfg != null
            && decimal.TryParse(cfg.GiaTri?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            && parsed >= 0m)
        {
            return parsed;
        }

        return DefaultUnlockFeePoints;
    }

    public static bool CanListingUseBuyerDiscovery(TinDang tin, out string? blockReason)
    {
        if (tin.ClosedAtUtc.HasValue)
        {
            blockReason = "Tin đăng đã đóng nên không thể kích hoạt hoặc quét tìm người mua. Vui lòng mở lại tin đăng trước.";
            return false;
        }

        if (!string.Equals(tin.TrangThai, "APPROVED", StringComparison.OrdinalIgnoreCase))
        {
            blockReason = string.Equals(tin.TrangThai, "REJECTED", StringComparison.OrdinalIgnoreCase)
                ? "Tin đăng đang bị từ chối. Vui lòng chỉnh sửa & gửi duyệt lại trước khi mở khóa tìm người mua (hệ thống không trừ tiền trên tin chưa lên sàn)."
                : "Tin đăng đang chờ duyệt. Tính năng Mở khóa tìm người mua chỉ mở thanh toán sau khi tin được duyệt lên sàn.";
            return false;
        }

        blockReason = null;
        return true;
    }

    public static int GetEffectiveScansToday(TinDang tin, DateTime? utcNow = null)
    {
        if (!tin.BuyerSearchLastScannedAtUtc.HasValue || tin.BuyerSearchScansToday <= 0)
            return 0;

        var nowVnDate = (utcNow ?? DateTime.UtcNow).AddHours(7).Date;
        var lastVnDate = tin.BuyerSearchLastScannedAtUtc.Value.AddHours(7).Date;
        return lastVnDate == nowVnDate ? tin.BuyerSearchScansToday : 0;
    }

    public static string BuildSuggestedBuyerKeyword(TinDang tin)
    {
        var prop = tin.MaBdsNavigation;
        var ward = prop?.MaPhuongXaNavigation;
        var district = ward?.MaQuanHuyenNavigation;
        var province = district?.MaTinhNavigation;

        var isRent = string.Equals(tin.LoaiGiaoDich, "CHO_THUE", StringComparison.OrdinalIgnoreCase);
        var verb = isRent ? "cần thuê" : "cần mua";

        var typeGroup = BayGiaRecommendationEngine.NormalizeTypeGroup(prop?.MaLoaiBdsNavigation?.TenLoaiBds);
        var shortType = typeGroup switch
        {
            "DAT" => "đất",
            "CAN_HO" => "chung cư",
            "BIET_THU" => "biệt thự",
            "MAT_BANG" => "mặt bằng",
            "NHA" => "nhà",
            _ => "nhà đất"
        };

        var cleanWard = StripAdminPrefix(ward?.TenPhuongXa);
        var cleanDist = StripAdminPrefix(district?.TenQuanHuyen);
        var cleanProv = StripAdminPrefix(province?.TenTinh) ?? "Nghệ An";

        var locParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(cleanWard)) locParts.Add(cleanWard);
        if (!string.IsNullOrWhiteSpace(cleanDist) && !string.Equals(cleanDist, cleanWard, StringComparison.OrdinalIgnoreCase))
            locParts.Add(cleanDist);
        else if (locParts.Count == 0 && !string.IsNullOrWhiteSpace(cleanProv))
            locParts.Add(cleanProv);

        var locText = locParts.Count > 0 ? string.Join(" ", locParts) : cleanProv;
        return $"{verb} {shortType} {locText}".Trim();
    }

    public async Task<SellerUnlockResult> UnlockForListingAsync(
        long userId,
        bool isAdmin,
        long listingId,
        CancellationToken ct = default)
    {
        var tin = await db.TinDangs.FirstOrDefaultAsync(t => t.MaTin == listingId, ct);
        if (tin == null)
            return new(false, false, 0m, 0m, "NOT_FOUND", "Không tìm thấy tin đăng.");

        if (tin.MaNguoiDang != userId && !isAdmin)
            return new(false, false, 0m, 0m, "FORBIDDEN", "Bạn không có quyền thao tác trên tin đăng này.");

        if (!CanListingUseBuyerDiscovery(tin, out var blockReason))
            return new(false, false, 0m, 0m, "LISTING_NOT_APPROVED", blockReason!);

        var plan = await subscription.GetUserPlanStatusAsync(userId);
        var isFreePrivilege = isAdmin || plan.IsPro;
        var baseFee = await GetUnlockFeePointsAsync(ct);
        var fee = isFreePrivilege ? 0m : baseFee;

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var lockedTin = await db.TinDangs.FirstAsync(t => t.MaTin == listingId, ct);
        var vi = await db.ViTaiKhoans.FirstOrDefaultAsync(v => v.MaNguoiDung == userId, ct);
        var currentBalance = vi?.SoDuDiem ?? 0m;

        if (lockedTin.BuyerSearchUnlockedAtUtc.HasValue)
        {
            await tx.CommitAsync(ct);
            return new(true, true, 0m, currentBalance, null,
                $"Tin #{listingId} đã được mở khóa Tìm người mua trước đó — không trừ phí lần 2.");
        }

        if (fee > 0m)
        {
            if (vi == null)
            {
                vi = new ViTaiKhoan
                {
                    MaNguoiDung = userId,
                    SoDuDiem = 0m,
                    TrangThai = "ACTIVE",
                    NgayTao = DateTime.Now,
                    NgayCapNhat = DateTime.Now
                };
                db.ViTaiKhoans.Add(vi);
                await db.SaveChangesAsync(ct);
            }

            currentBalance = vi.SoDuDiem ?? 0m;
            if (currentBalance < fee)
            {
                await tx.RollbackAsync(ct);
                return new(
                    false,
                    false,
                    0m,
                    currentBalance,
                    "INSUFFICIENT_BALANCE",
                    $"Số dư ví hiện tại ({currentBalance:N0} đ) chưa đủ để mở khóa Tìm người mua ({fee:N0} đ/tin). Vui lòng nạp thêm vào Ví tài khoản.");
            }

            vi.SoDuDiem = currentBalance - fee;
            vi.NgayCapNhat = DateTime.Now;
            currentBalance = vi.SoDuDiem.Value;

            db.LichSuGiaoDiches.Add(new LichSuGiaoDich
            {
                MaVi = vi.MaVi,
                LoaiGiaoDich = WalletTransactionHelper.TypeUnlockBuyerSearch,
                SoDiem = fee,
                SoDuSauGiaoDich = currentBalance,
                MoTa = $"Mở khóa Tìm người mua cho tin #{listingId} (-{fee:N0} đ)",
                NgayTao = DateTime.Now
            });
        }

        lockedTin.BuyerSearchUnlockedAtUtc = DateTime.UtcNow;
        lockedTin.ReceiveDemandNotifications = true;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        try
        {
            await matching.OnListingApprovedOrOptedInAsync(listingId, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Đồng bộ MatchResults sau mở khóa tin #{ListingId} gặp cảnh báo nhẹ.", listingId);
        }

        var msg = isFreePrivilege
            ? $"Đã kích hoạt miễn phí Tìm người mua cho tin #{listingId} (đặc quyền {(isAdmin ? "Quản trị viên" : "Gói Pro")}). Bạn có thể bấm quét khách mua ngay!"
            : $"Đã mở khóa thành công Tìm người mua cho tin #{listingId} (-{fee:N0} đ, số dư còn {currentBalance:N0} đ). Tính năng có hiệu lực suốt thời hạn tin đăng!";

        return new(true, false, fee, currentBalance, null, msg);
    }

    public async Task<SellerManualCrawlResult> RunManualBuyerCrawlAsync(
        long userId,
        bool isAdmin,
        long listingId,
        string? keywordOverride,
        string[]? requestedSources,
        string? customFacebookUrls,
        CancellationToken ct = default)
    {
        var tin = await LoadListingWithGeoAsync(listingId, asNoTracking: false, ct);
        if (tin == null)
            return new(false, "NOT_FOUND", "Không tìm thấy tin đăng.", null);

        if (tin.MaNguoiDang != userId && !isAdmin)
            return new(false, "FORBIDDEN", "Bạn không có quyền quét trên tin đăng này.", null);

        if (!CanListingUseBuyerDiscovery(tin, out var blockReason))
            return new(false, "LISTING_NOT_APPROVED", blockReason!, null);

        if (!tin.BuyerSearchUnlockedAtUtc.HasValue)
        {
            return new(
                false,
                "LOCKED",
                "Vui lòng mở khóa tính năng Tìm người mua cho tin đăng này trước khi bấm quét trực tiếp.",
                null);
        }

        var utcNow = DateTime.UtcNow;
        var scansToday = GetEffectiveScansToday(tin, utcNow);
        if (!isAdmin && scansToday >= DailyManualScanLimit)
        {
            return new(
                false,
                "DAILY_LIMIT_REACHED",
                $"Tin #{listingId} đã dùng hết {DailyManualScanLimit}/{DailyManualScanLimit} lượt bấm quét trực tiếp trong hôm nay. Danh sách bên dưới vẫn tự động cập nhật khi có khách mới.",
                null);
        }

        if (!isAdmin
            && tin.BuyerSearchLastScannedAtUtc.HasValue
            && (utcNow - tin.BuyerSearchLastScannedAtUtc.Value).TotalSeconds < ManualScanCooldownSeconds)
        {
            var waitSec = Math.Max(1, (int)Math.Ceiling(ManualScanCooldownSeconds - (utcNow - tin.BuyerSearchLastScannedAtUtc.Value).TotalSeconds));
            return new(
                false,
                "COOLDOWN",
                $"Tin #{listingId} vừa được quét trực tiếp. Vui lòng đợi thêm khoảng {waitSec} giây trước lượt quét tiếp theo.",
                null);
        }

        var selectedSources = (requestedSources ?? [])
            .Select(s => (s ?? string.Empty).Trim().ToUpperInvariant())
            .Where(s => s is "FACEBOOK" or "TIKTOK")
            .Distinct()
            .ToArray();

        if (selectedSources.Length == 0)
            selectedSources = ["FACEBOOK"];

        var fbUrls = (customFacebookUrls ?? string.Empty)
            .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(u => u.Trim())
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();

        if (fbUrls.Length > 0 && !selectedSources.Contains("FACEBOOK"))
            selectedSources = ["FACEBOOK", .. selectedSources];

        var suggestedKw = BuildSuggestedBuyerKeyword(tin);
        var cleanKeyword = string.IsNullOrWhiteSpace(keywordOverride) ? suggestedKw : keywordOverride.Trim();
        var kwNorm = RealEstateTextExtractor.Normalize(cleanKeyword);
        var isRent = string.Equals(tin.LoaiGiaoDich, "CHO_THUE", StringComparison.OrdinalIgnoreCase);
        var hasBuyerVerb = kwNorm.Contains("can mua", StringComparison.Ordinal)
            || kwNorm.Contains("tim mua", StringComparison.Ordinal)
            || kwNorm.Contains("muon mua", StringComparison.Ordinal)
            || kwNorm.Contains("can thue", StringComparison.Ordinal)
            || kwNorm.Contains("tim thue", StringComparison.Ordinal)
            || kwNorm.Contains("muon thue", StringComparison.Ordinal);

        if (!hasBuyerVerb)
            cleanKeyword = $"{(isRent ? "cần thuê" : "cần mua")} {cleanKeyword}";

        var provinceName = tin.MaBdsNavigation?.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh ?? "Tỉnh Nghệ An";
        var targetRegion = provinceName.Contains("Hà Tĩnh", StringComparison.OrdinalIgnoreCase) ? "Hà Tĩnh" : "Nghệ An";

        int rawPostsRead = 0;
        int buyerCandidatesFound = 0;
        int newLeadsInserted = 0;
        int duplicateSkipped = 0;
        int noiseFiltered = 0;
        var notes = new List<string>();

        // 1. Quét thật các Group Facebook BĐS công khai theo chế độ bài mới nhất (DemandOnly = true)
        if (selectedSources.Contains("FACEBOOK"))
        {
            var extraGroups = fbUrls.Length > 0
                ? fbUrls
                : (targetRegion == "Hà Tĩnh" ? DefaultHaTinhBuyerGroupUrls : DefaultNgheAnBuyerGroupUrls);

            var ownerTag = $"listing-buyer:{userId}:{listingId}";
            var fbState = fbService.StartCrawl(
                owner: ownerTag,
                keyword: cleanKeyword,
                limit: 20,
                targetRegion: targetRegion,
                rawIntentKeyword: cleanKeyword,
                requirePrice: false,
                extraGroupUrls: extraGroups,
                maxGroups: fbUrls.Length > 0 ? fbUrls.Length : 3,
                demandOnly: true);

            var deadline = DateTime.UtcNow.AddSeconds(42);
            while (fbState.Status == "RUNNING" && DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(1200, ct);
            }

            if (fbState.Status == "RUNNING")
            {
                fbService.AbortRun(fbState.RunId, ownerTag);
                await Task.Delay(800, ct);
            }

            var rawReadFb = fbState.Candidates.Count;
            var fbDemandPosts = fbState.Posts.Values.Take(20).ToList();
            var fbNoisePosts = fbState.NoisePosts.Values.Take(15).ToList();
            rawPostsRead += rawReadFb;
            buyerCandidatesFound += fbDemandPosts.Count;

            var fbToPersist = fbDemandPosts.Concat(fbNoisePosts).ToList();
            if (fbToPersist.Count > 0)
            {
                var jsonEl = JsonSerializer.SerializeToElement(
                    fbToPersist,
                    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                var imported = await crawlImporter.ImportKeywordPostsAsync(
                    jsonEl,
                    $"Facebook Nhu Cầu: {cleanKeyword} ({targetRegion})",
                    fbState.RunId,
                    ct,
                    requirePrice: false);

                newLeadsInserted += imported.Saved;
                duplicateSkipped += imported.Duplicate;
                noiseFiltered += imported.Skipped + fbNoisePosts.Count;
                notes.Add($"Bài đăng Group FB: đọc {rawReadFb} bài mới, tách {fbDemandPosts.Count} bài cần mua (+{fbNoisePosts.Count} dự phòng nhiễu/bán)");
            }
            else
            {
                noiseFiltered += Math.Max(0, rawReadFb);
                notes.Add($"Bài đăng Group FB: đã đọc {rawReadFb} bài mới nhất (chủ yếu bài rao bán)");
            }

            // 1b. Quét thêm bình luận hỏi mua & bài cần mua mới nhất trên kênh/nhóm Facebook qua phiên FbPlaywrightProfile
            if (fbUrls.Length > 0 || fbDemandPosts.Count == 0)
            {
                var targetGroupUrl = fbUrls.FirstOrDefault()
                    ?? (targetRegion == "Hà Tĩnh" ? DefaultHaTinhBuyerGroupUrls[0] : DefaultNgheAnBuyerGroupUrls[0]);

                var ownerIdForChannel = tin.MaNguoiDang ?? userId;
                var channel = await EnsureManualScanChannelAsync(ownerIdForChannel, targetGroupUrl, targetRegion, ct);
                var channelRes = await saleRadar.ScanChannelAsync(channel.Id, "PAID_LISTING_SCAN", ct);

                rawPostsRead += channelRes.PostsScanned;
                buyerCandidatesFound += channelRes.LeadsInserted + channelRes.DuplicateCount;
                newLeadsInserted += channelRes.LeadsInserted;
                duplicateSkipped += channelRes.DuplicateCount;
                noiseFiltered += channelRes.FilteredOutCount;

                if (channelRes.Success)
                {
                    notes.Add($"Bình luận & Nhóm FB: quét {channelRes.PostsScanned} bài + {channelRes.CommentsDiscovered} bình luận ({channelRes.LeadsInserted} khách mới, {channelRes.DuplicateCount} đã có)");
                }
                else if (!string.IsNullOrWhiteSpace(channelRes.Message))
                {
                    notes.Add($"Nhóm FB: {channelRes.Message}");
                }
            }
        }

        // 2. Quét thật TikTok nếu người dùng tích chọn
        if (selectedSources.Contains("TIKTOK"))
        {
            var ttReport = await multiCrawler.RunAsync(new MultiSourceCrawlRequest(
                Keyword: cleanKeyword,
                Province: targetRegion,
                TransactionType: isRent ? "CHO_THUE" : "BAN",
                Sources: ["TIKTOK"],
                MaxItemsPerSource: 15,
                AutoApproveClean: true,
                DemandOnly: true), ct);

            rawPostsRead += ttReport.TotalDiscovered;
            buyerCandidatesFound += ttReport.TotalInserted + ttReport.Sources.Sum(s => s.Duplicate);
            newLeadsInserted += ttReport.TotalInserted;
            duplicateSkipped += ttReport.Sources.Sum(s => s.Duplicate);
            noiseFiltered += ttReport.TotalFilteredOut;

            foreach (var s in ttReport.Sources)
            {
                notes.Add(string.IsNullOrWhiteSpace(s.Message)
                    ? $"TikTok: phát hiện {s.Discovered} ({s.Inserted} mới, {s.Duplicate} đã có)"
                    : $"TikTok: {s.Message}");
            }
        }

        // 3. Đồng bộ bài DEMAND sạch vừa thu thập sang LeadKhachHangNhuCau APPROVED & cập nhật MatchResults
        await SyncRecentCleanDemandPostsToLeadsAsync(ct);
        try
        {
            await matching.OnListingApprovedOrOptedInAsync(listingId, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cập nhật MatchResults sau quét thủ công tin #{ListingId} gặp cảnh báo nhẹ.", listingId);
        }

        // 4. Cập nhật bộ đếm lượt quét trong ngày trên TinDang
        tin.BuyerSearchScansToday = scansToday + 1;
        tin.BuyerSearchLastScannedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var summary = new SellerManualScanSummaryDto
        {
            Keyword = cleanKeyword,
            SourcesLabel = string.Join(" + ", selectedSources),
            RawPostsRead = rawPostsRead,
            BuyerCandidatesFound = buyerCandidatesFound,
            NewLeadsInserted = newLeadsInserted,
            DuplicateSkipped = duplicateSkipped,
            NoiseFiltered = noiseFiltered,
            Note = string.Join(" · ", notes),
            ScannedAtUtc = DateTime.UtcNow
        };

        var msg = $"Đã quét trực tiếp ({summary.SourcesLabel}) với từ khóa \"{cleanKeyword}\": Đọc {rawPostsRead} bài/bình luận mới nhất, phát hiện {buyerCandidatesFound} tín hiệu mua ({newLeadsInserted} mới, {duplicateSkipped} đã có).";
        return new(true, null, msg, summary);
    }

    public async Task<SellerInviteResult> SendListingInviteToBayGiaBuyerAsync(
        long sellerUserId,
        bool isAdmin,
        long listingId,
        long targetId,
        CancellationToken ct = default)
    {
        var tin = await LoadListingWithGeoAsync(listingId, asNoTracking: true, ct);
        if (tin == null)
            return new(false, false, "Không tìm thấy tin đăng.");

        if (tin.MaNguoiDang != sellerUserId && !isAdmin)
            return new(false, false, "Bạn không có quyền gửi lời mời từ tin đăng này.");

        if (!tin.BuyerSearchUnlockedAtUtc.HasValue && !isAdmin)
            return new(false, false, "Vui lòng mở khóa tính năng Tìm người mua trước khi gửi lời mời xem tin.");

        if (!CanListingUseBuyerDiscovery(tin, out var blockReason))
            return new(false, false, blockReason!);

        var target = await db.MucTieuTheoDoiGias
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.MaMucTieu == targetId
                && (t.TrangThai == "DANG_THEO_DOI" || t.TrangThai == "ACTIVE"), ct);

        if (target?.MaNguoiDung is not long buyerUserId)
            return new(false, false, "Mục tiêu Bẫy Giá này không còn hoạt động.");

        if (buyerUserId == tin.MaNguoiDang)
            return new(false, false, "Không thể tự gửi lời mời xem tin cho chính tài khoản của bạn.");

        var marker = $"[MOI_XEM_TIN:{listingId}:TARGET:{targetId}]";
        var alreadySent = await db.ThongBaos
            .AsNoTracking()
            .AnyAsync(tb => tb.MaNguoiDung == buyerUserId && tb.NoiDung != null && tb.NoiDung.Contains(marker), ct);

        if (alreadySent)
            return new(true, true, $"Bạn đã gửi lời mời xem tin #{listingId} tới nhà đầu tư Bẫy Giá #{targetId} trước đó.");

        var priceText = tin.GiaRaoVnd is > 0
            ? RealEstateTextExtractor.FormatVndReadable(tin.GiaRaoVnd.Value)
            : "Thỏa thuận";
        var wardName = tin.MaBdsNavigation?.MaPhuongXaNavigation?.TenPhuongXa;
        var distName = tin.MaBdsNavigation?.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.TenQuanHuyen;
        var areaText = string.Join(", ", new[] { wardName, distName }.Where(x => !string.IsNullOrWhiteSpace(x)));

        db.ThongBaos.Add(new ThongBao
        {
            MaNguoiDung = buyerUserId,
            LoaiThongBao = "GOI_Y_TIN_DANG",
            TieuDe = $"Chủ nhà mời bạn xem tin #{listingId} ({priceText})",
            NoiDung = $"Chủ tin \"{(tin.TieuDe ?? $"Tin #{listingId}")}\" ({priceText}{(string.IsNullOrWhiteSpace(areaText) ? "" : $", {areaText}")}) vừa gửi lời mời bạn xem chi tiết tại /TinDang/ChiTiet/{listingId} vì phù hợp với mục tiêu Bẫy Giá #{targetId}. {marker}",
            DaDoc = false,
            NgayTao = DateTime.Now
        });

        await db.SaveChangesAsync(ct);
        return new(true, false, $"Đã gửi thông báo mời xem tin #{listingId} tới người mua Bẫy Giá #{targetId} (bảo mật SĐT đôi bên).");
    }

    public async Task<Dictionary<long, int>> CountMatchesForListingsAsync(
        IReadOnlyList<TinDang> listings,
        string baseUrl,
        CancellationToken ct = default)
    {
        var result = new Dictionary<long, int>();
        var approvedOpen = listings
            .Where(t => !t.ClosedAtUtc.HasValue && string.Equals(t.TrangThai, "APPROVED", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (approvedOpen.Count == 0)
            return result;

        foreach (var tin in approvedOpen)
        {
            var fullTin = tin.MaBdsNavigation?.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinhNavigation != null
                ? tin
                : await LoadListingWithGeoAsync(tin.MaTin, asNoTracking: true, ct);

            if (fullTin == null) continue;
            var matches = await FindMatchingBuyersForListingAsync(fullTin, isUnlocked: true, baseUrl: baseUrl, ct: ct);
            result[tin.MaTin] = matches.Count;
        }

        return result;
    }

    public async Task<List<SellerDemandLeadItemDto>> FindMatchingBuyersForListingAsync(
        TinDang listing,
        bool isUnlocked,
        string baseUrl,
        CancellationToken ct = default,
        bool includeNoiseCandidates = false)
    {
        var property = listing.MaBdsNavigation;
        if (property == null)
            return new List<SellerDemandLeadItemDto>();

        var ward = property.MaPhuongXaNavigation;
        var district = ward?.MaQuanHuyenNavigation;
        var province = district?.MaTinhNavigation;

        var listingTypeId = property.MaLoaiBds;
        var listingTypeName = property.MaLoaiBdsNavigation?.TenLoaiBds;
        var listingTx = SalerDealMatcher.NormalizeTransactionType(listing.LoaiGiaoDich);
        var listingPrice = listing.GiaRaoVnd;
        var listingArea = property.DienTichDat ?? property.DienTichSuDung;

        var listingWardId = property.MaPhuongXa;
        var listingDistrictId = ward?.MaQuanHuyen;
        var listingProvinceId = district?.MaTinh;
        var listingWardKey = StripAdminKey(ward?.TenPhuongXa);
        var listingDistrictKey = StripAdminKey(district?.TenQuanHuyen);
        var listingProvinceKey = StripAdminKey(province?.TenTinh);

        var typeCatalog = await db.LoaiBds
            .AsNoTracking()
            .Where(x => x.TenLoaiBds != null)
            .ToDictionaryAsync(x => x.MaLoaiBds, x => x.TenLoaiBds!, ct);

        if (string.IsNullOrWhiteSpace(listingTypeName) && listingTypeId is > 0 && typeCatalog.TryGetValue(listingTypeId.Value, out var tName))
            listingTypeName = tName;

        var provincesList = await db.TinhThanhs
            .AsNoTracking()
            .Where(t => t.TenTinh != null)
            .Select(t => t.TenTinh!)
            .ToListAsync(ct);

        var wardRows = await db.PhuongXas
            .AsNoTracking()
            .Where(w => w.TenPhuongXa != null && w.MaQuanHuyenNavigation != null && w.MaQuanHuyenNavigation.MaTinhNavigation != null)
            .Select(w => new WardGeoRow(
                w.MaPhuongXa,
                w.TenPhuongXa!,
                w.MaQuanHuyen,
                w.MaQuanHuyenNavigation!.TenQuanHuyen ?? "",
                w.MaQuanHuyenNavigation.MaTinh,
                w.MaQuanHuyenNavigation.MaTinhNavigation!.TenTinh ?? ""))
            .ToListAsync(ct);

        var wardCandidates = wardRows
            .Select(w => new WardCandidate(w.WardName, w.DistrictName, w.ProvinceName))
            .ToList();

        var listingDetailUrl = $"{baseUrl.TrimEnd('/')}/TinDang/ChiTiet/{listing.MaTin}";
        var listingAreaLabel = string.Join(", ", new[] { ward?.TenPhuongXa, district?.TenQuanHuyen, province?.TenTinh }.Where(x => !string.IsNullOrWhiteSpace(x)));

        var invitedMarkers = await db.ThongBaos
            .AsNoTracking()
            .Where(tb => tb.LoaiThongBao == "GOI_Y_TIN_DANG"
                && tb.NoiDung != null
                && tb.NoiDung.Contains($"[MOI_XEM_TIN:{listing.MaTin}:TARGET:"))
            .Select(tb => tb.NoiDung!)
            .ToListAsync(ct);

        var candidates = new List<SellerDemandLeadItemDto>();
        var seenSourceDataIds = new HashSet<long>();
        var seenCanonicalUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPhonesAndSummary = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var freshnessCutoffUtc = DateTime.UtcNow.AddDays(-180);

        // =========================================================================
        // NGUỒN 1A: LeadKhachHangNhuCau APPROVED (0% HuggingFace)
        // =========================================================================
        var approvedLeads = await db.LeadKhachHangNhuCaus
            .AsNoTracking()
            .Include(l => l.MaDuLieuNavigation)
                .ThenInclude(d => d!.MaNguonNavigation)
            .Include(l => l.MaPhuongXaNavigation)
                .ThenInclude(w => w!.MaQuanHuyenNavigation)
                    .ThenInclude(q => q!.MaTinhNavigation)
            .Include(l => l.MaQuanHuyenNavigation)
                .ThenInclude(q => q!.MaTinhNavigation)
            .Include(l => l.MaTinhNavigation)
            .Include(l => l.MaLoaiBdsNavigation)
            .Where(l => l.ApprovalStatus == "APPROVED"
                && (!l.NgayQuet.HasValue || l.NgayQuet >= freshnessCutoffUtc)
                && (l.MaDuLieuNavigation == null
                    || ((l.MaDuLieuNavigation.NgayDangNguon ?? l.MaDuLieuNavigation.NgayThuThap) >= freshnessCutoffUtc
                        && (l.MaDuLieuNavigation.MaNguonNavigation == null
                            || l.MaDuLieuNavigation.MaNguonNavigation.TenNguon == null
                            || !l.MaDuLieuNavigation.MaNguonNavigation.TenNguon.Contains("HuggingFace")))))
            .OrderByDescending(l => l.NgayQuet)
            .Take(200)
            .ToListAsync(ct);

        foreach (var lead in approvedLeads)
        {
            if (lead.MaDuLieu.HasValue && lead.MaDuLieuNavigation != null && lead.MaDuLieuNavigation.TrangThaiXuLy == "REJECTED")
                continue;

            var leadTx = SalerDealMatcher.NormalizeTransactionType(lead.LoaiGiaoDich ?? listingTx);
            if (leadTx != listingTx)
                continue;

            var leadTypeName = lead.MaLoaiBdsNavigation?.TenLoaiBds
                ?? (lead.MaLoaiBds.HasValue && typeCatalog.TryGetValue(lead.MaLoaiBds.Value, out var lt) ? lt : null);

            if ((lead.MaLoaiBds.HasValue || !string.IsNullOrWhiteSpace(leadTypeName))
                && !BayGiaRecommendationEngine.AreEquivalentTypes(listingTypeId, listingTypeName, lead.MaLoaiBds, leadTypeName))
            {
                continue;
            }

            var bWardName = lead.MaPhuongXaNavigation?.TenPhuongXa;
            var bDistrictId = lead.MaQuanHuyen ?? lead.MaPhuongXaNavigation?.MaQuanHuyen;
            var bDistrictName = lead.MaQuanHuyenNavigation?.TenQuanHuyen ?? lead.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.TenQuanHuyen;
            var bProvinceId = lead.MaTinh ?? lead.MaQuanHuyenNavigation?.MaTinh ?? lead.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;
            var bProvinceName = lead.MaTinhNavigation?.TenTinh
                ?? lead.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh
                ?? lead.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh;

            var (tier, tierLabel, locScore, locReason) = EvaluateLocationTier(
                listingWardId, listingWardKey, listingDistrictId, listingDistrictKey, listingProvinceId, listingProvinceKey,
                lead.MaPhuongXa, StripAdminKey(bWardName), bDistrictId, StripAdminKey(bDistrictName), bProvinceId, StripAdminKey(bProvinceName));
            if (tier == 0)
                continue;

            var (budgetOk, budgetScore, budgetReason) = EvaluateBudgetCompatibility(listingPrice, lead.NganSachMinVnd, lead.NganSachMaxVnd);
            if (!budgetOk)
                continue;

            if (lead.DienTichMin.HasValue && listingArea.HasValue && listingArea.Value < lead.DienTichMin.Value * 0.75m)
                continue;

            if (lead.MaDuLieu.HasValue)
                seenSourceDataIds.Add(lead.MaDuLieu.Value);

            var rawUrl = lead.MaDuLieuNavigation?.Urltin ?? lead.LinkProfileMxh;
            CrawlSuggestionService.TryNormalizeHttpUrl(rawUrl, out var validUrl, out _);
            var isPublicSocialLead = lead.CreatedByUserId == null && (lead.MaDuLieu.HasValue || !string.IsNullOrWhiteSpace(validUrl));

            var rawPhone = SalerDealMatcher.ExtractPhone(lead.SoDienThoai)
                ?? SalerDealMatcher.ExtractPhone(lead.NoiDungNhuCau)
                ?? SalerDealMatcher.ExtractPhone(lead.MaDuLieuNavigation?.NoiDungGoc);

            var areaParts = new[] { bWardName, bDistrictName, bProvinceName }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
            var buyerLocDisplay = areaParts.Length > 0 ? string.Join(", ", areaParts) : null;

            double totalScore = Math.Clamp(30.0 + locScore + budgetScore + (lead.DienTichMin.HasValue ? 8.0 : 6.0), 50.0, 99.0);
            var reasons = new List<string> { "Cùng nhóm BĐS", locReason, budgetReason };

            var timestamp = lead.MaDuLieuNavigation?.NgayDangNguon
                ?? lead.MaDuLieuNavigation?.NgayThuThap
                ?? lead.NgayQuet;

            var cleanCustomerName = CleanBuyerDisplayName(
                lead.TenKhachHang,
                isPublicSocialLead,
                lead.AllowContactShare,
                leadTypeName ?? listingTypeName,
                bWardName ?? bDistrictName ?? bProvinceName,
                listingTx,
                lead.MaLead);

            var dto = BuildLeadItemWithPrivacy(
                demandKey: $"LEAD_{lead.MaLead}",
                sourceKind: isPublicSocialLead ? "SOCIAL_POST" : "INTERNAL_LEAD",
                maLead: lead.MaLead,
                displayName: cleanCustomerName,
                rawPhone: rawPhone,
                isPublicSocialSource: isPublicSocialLead,
                internalAllowContactShare: lead.AllowContactShare,
                isListingUnlocked: isUnlocked,
                sourceLabel: DetermineSocialSourceLabel(lead.NguonMxh, validUrl, lead.MaDuLieuNavigation?.MaNguonNavigation?.TenNguon),
                validUrl: validUrl,
                fbProfileUrl: null,
                content: CleanContentSnippet(lead.NoiDungNhuCau ?? lead.MaDuLieuNavigation?.NoiDungGoc),
                budgetLabel: FormatBudgetRange(lead.NganSachMinVnd, lead.NganSachMaxVnd),
                areaLabel: FormatAreaRange(lead.DienTichMin, lead.DienTichMax),
                locationDisplay: buyerLocDisplay,
                tier: tier,
                tierLabel: tierLabel,
                reasons: string.Join(" · ", reasons),
                scorePercent: Math.Round(totalScore, 1),
                createdAt: NormalizeToVnDisplayTime(timestamp),
                listing: listing,
                listingAreaLabel: listingAreaLabel,
                listingDetailUrl: listingDetailUrl);

            if (RegisterUniqueCandidate(dto, validUrl, rawPhone, seenCanonicalUrls, seenPhonesAndSummary))
                candidates.Add(dto);
        }

        // =========================================================================
        // NGUỒN 1B: DuLieuThuThap DEMAND thật (0% HuggingFace, chưa nằm trong 1A)
        // =========================================================================
        var demandPosts = await db.DuLieuThuThaps
            .AsNoTracking()
            .Include(d => d.MaNguonNavigation)
            .Where(d => d.TrangThaiXuLy != "REJECTED"
                && d.LoaiNoiDungDaDuyet == "DEMAND"
                && (d.NgayDangNguon ?? d.NgayThuThap) >= freshnessCutoffUtc
                && (d.MaNguonNavigation == null
                    || d.MaNguonNavigation.TenNguon == null
                    || !d.MaNguonNavigation.TenNguon.Contains("HuggingFace")))
            .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
            .ThenByDescending(d => d.MaDuLieu)
            .Take(200)
            .ToListAsync(ct);

        foreach (var post in demandPosts)
        {
            if (seenSourceDataIds.Contains(post.MaDuLieu))
                continue;

            var rawText = !string.IsNullOrWhiteSpace(post.NoiDungGoc) ? post.NoiDungGoc : (post.TieuDe ?? string.Empty);
            if (!SalerDealMatcher.IsGenuineBuyerDemand(post.TieuDe, rawText))
                continue;

            var parsed = SalerDealMatcher.BuildBuyerFromDemandPost(post, provincesList, wardCandidates);
            if (parsed.TransactionType != listingTx)
                continue;

            var postTypeName = post.MaLoaiBdsDaDuyet.HasValue && typeCatalog.TryGetValue(post.MaLoaiBdsDaDuyet.Value, out var pt)
                ? pt
                : parsed.PropertyType;

            if ((post.MaLoaiBdsDaDuyet.HasValue || !string.IsNullOrWhiteSpace(postTypeName))
                && !BayGiaRecommendationEngine.AreEquivalentTypes(listingTypeId, listingTypeName, post.MaLoaiBdsDaDuyet, postTypeName))
            {
                continue;
            }

            var matchedWardRow = ResolveWardRow(post.MaPhuongXaDaDuyet, parsed.Ward, parsed.Province, wardRows);
            var bDistrictKey = StripAdminKey(matchedWardRow?.DistrictName ?? parsed.District);
            var bProvinceKey = StripAdminKey(matchedWardRow?.ProvinceName ?? parsed.Province);

            var (tier, tierLabel, locScore, locReason) = EvaluateLocationTier(
                listingWardId, listingWardKey, listingDistrictId, listingDistrictKey, listingProvinceId, listingProvinceKey,
                matchedWardRow?.MaPhuongXa, StripAdminKey(matchedWardRow?.WardName ?? parsed.Ward),
                matchedWardRow?.DistrictId, bDistrictKey,
                matchedWardRow?.ProvinceId, bProvinceKey);
            if (tier == 0)
                continue;

            var (budgetOk, budgetScore, budgetReason) = EvaluateBudgetCompatibility(listingPrice, parsed.BudgetMinVnd, parsed.BudgetMaxVnd);
            if (!budgetOk)
                continue;

            CrawlSuggestionService.TryNormalizeHttpUrl(post.Urltin, out var validUrl, out _);
            var areaParts = new[] { matchedWardRow?.WardName ?? parsed.Ward, matchedWardRow?.DistrictName ?? parsed.District, matchedWardRow?.ProvinceName ?? parsed.Province }
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .ToArray();

            double totalScore = Math.Clamp(29.0 + locScore + budgetScore + (parsed.AreaMin.HasValue ? 7.0 : 5.0), 50.0, 98.0);
            var reasons = new List<string> { "Bài đăng tìm mua thật", locReason, budgetReason };

            var dto = BuildLeadItemWithPrivacy(
                demandKey: $"DEMAND_{post.MaDuLieu}",
                sourceKind: "SOCIAL_POST",
                maLead: post.MaDuLieu,
                displayName: CleanBuyerDisplayName(parsed.BuyerName, true, true, postTypeName ?? listingTypeName, parsed.Ward ?? parsed.District ?? parsed.Province, listingTx, post.MaDuLieu),
                rawPhone: parsed.BuyerPhone,
                isPublicSocialSource: true,
                internalAllowContactShare: false,
                isListingUnlocked: isUnlocked,
                sourceLabel: DetermineSocialSourceLabel(null, validUrl, post.MaNguonNavigation?.TenNguon),
                validUrl: validUrl,
                fbProfileUrl: null,
                content: CleanContentSnippet(parsed.SummaryText),
                budgetLabel: FormatBudgetRange(parsed.BudgetMinVnd, parsed.BudgetMaxVnd),
                areaLabel: parsed.AreaMin.HasValue ? $"~ {parsed.AreaMin:0.##} m²" : null,
                locationDisplay: areaParts.Length > 0 ? string.Join(", ", areaParts) : null,
                tier: tier,
                tierLabel: tierLabel,
                reasons: string.Join(" · ", reasons),
                scorePercent: Math.Round(totalScore, 1),
                createdAt: NormalizeToVnDisplayTime(post.NgayDangNguon ?? post.NgayThuThap),
                listing: listing,
                listingAreaLabel: listingAreaLabel,
                listingDetailUrl: listingDetailUrl);

            if (RegisterUniqueCandidate(dto, validUrl, parsed.BuyerPhone, seenCanonicalUrls, seenPhonesAndSummary))
                candidates.Add(dto);
        }

        // =========================================================================
        // NGUỒN 2: Bình luận hỏi mua thật từ Group / Fanpage Facebook (SocialCommentLead)
        // =========================================================================
        var commentLeads = await db.SocialCommentLeads
            .AsNoTracking()
            .Include(c => c.ChannelNavigation)
            .Where(c => c.Status != "IGNORED" && c.CreatedAtUtc >= freshnessCutoffUtc)
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenByDescending(c => c.IntentScore)
            .Take(220)
            .ToListAsync(ct);

        foreach (var cmt in commentLeads)
        {
            var parsed = SalerDealMatcher.BuildBuyerFromComment(cmt, provincesList, wardCandidates);
            if (parsed.IsNoise && !includeNoiseCandidates)
                continue;

            if (parsed.TransactionType != listingTx)
                continue;

            if (!string.IsNullOrWhiteSpace(parsed.PropertyType)
                && !BayGiaRecommendationEngine.AreEquivalentTypes(listingTypeId, listingTypeName, null, parsed.PropertyType))
            {
                continue;
            }

            var matchedWardRow = ResolveWardRow(null, parsed.Ward, parsed.Province, wardRows);
            var inferredProvince = matchedWardRow?.ProvinceName ?? parsed.Province;
            if (string.IsNullOrWhiteSpace(inferredProvince) && !string.IsNullOrWhiteSpace(cmt.ChannelNavigation?.ChannelName))
            {
                var chNorm = SalerDealMatcher.NormalizeKey(cmt.ChannelNavigation.ChannelName);
                if (chNorm.Contains("nghe an") || chNorm.Contains("tp vinh") || chNorm.Contains("vinh"))
                    inferredProvince = "Tỉnh Nghệ An";
                else if (chNorm.Contains("ha tinh"))
                    inferredProvince = "Tỉnh Hà Tĩnh";
            }

            var (tier, tierLabel, locScore, locReason) = EvaluateLocationTier(
                listingWardId, listingWardKey, listingDistrictId, listingDistrictKey, listingProvinceId, listingProvinceKey,
                matchedWardRow?.MaPhuongXa, StripAdminKey(matchedWardRow?.WardName ?? parsed.Ward),
                matchedWardRow?.DistrictId, StripAdminKey(matchedWardRow?.DistrictName ?? parsed.District),
                matchedWardRow?.ProvinceId, StripAdminKey(inferredProvince));
            if (tier == 0)
                continue;

            var (budgetOk, budgetScore, budgetReason) = EvaluateBudgetCompatibility(listingPrice, parsed.BudgetMinVnd, parsed.BudgetMaxVnd);
            if (!budgetOk)
                continue;

            CrawlSuggestionService.TryNormalizeHttpUrl(cmt.PostUrl, out var validPostUrl, out _);
            CrawlSuggestionService.TryNormalizeHttpUrl(parsed.FacebookProfileUrl, out var validProfileUrl, out _);

            var typeScore = !string.IsNullOrWhiteSpace(parsed.PropertyType) ? 28.0 : 20.0;
            double totalScore = Math.Clamp(typeScore + locScore + budgetScore + 4.0, 50.0, 96.0);
            var reasons = new List<string> { "Bình luận hỏi mua thật", locReason, budgetReason };
            var areaParts = new[] { matchedWardRow?.WardName ?? parsed.Ward, matchedWardRow?.DistrictName ?? parsed.District, inferredProvince }
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .ToArray();

            var contentText = !string.IsNullOrWhiteSpace(cmt.PostTitle)
                ? $"Bình luận: \"{CleanContentSnippet(cmt.CommentText)}\" (trên bài: {CleanContentSnippet(cmt.PostTitle, 110)})"
                : $"Bình luận: \"{CleanContentSnippet(cmt.CommentText)}\"";

            var dto = BuildLeadItemWithPrivacy(
                demandKey: $"COMMENT_{cmt.Id}",
                sourceKind: "SOCIAL_COMMENT",
                maLead: cmt.Id,
                displayName: CleanBuyerDisplayName(cmt.CommenterName, true, true, parsed.PropertyType ?? listingTypeName, parsed.Ward ?? inferredProvince, listingTx, cmt.Id),
                rawPhone: parsed.BuyerPhone,
                isPublicSocialSource: true,
                internalAllowContactShare: false,
                isListingUnlocked: isUnlocked,
                sourceLabel: !string.IsNullOrWhiteSpace(cmt.ChannelNavigation?.ChannelName)
                    ? $"Bình luận FB · {TruncateShort(cmt.ChannelNavigation.ChannelName, 26)}"
                    : "Bình luận Facebook",
                validUrl: validPostUrl ?? validProfileUrl,
                fbProfileUrl: validProfileUrl,
                content: contentText,
                budgetLabel: FormatBudgetRange(parsed.BudgetMinVnd, parsed.BudgetMaxVnd),
                areaLabel: parsed.AreaMin.HasValue ? $"~ {parsed.AreaMin:0.##} m²" : null,
                locationDisplay: areaParts.Length > 0 ? string.Join(", ", areaParts) : null,
                tier: tier,
                tierLabel: tierLabel,
                reasons: string.Join(" · ", reasons),
                scorePercent: Math.Round(totalScore, 1),
                createdAt: cmt.CreatedAtUtc.AddHours(7),
                listing: listing,
                listingAreaLabel: listingAreaLabel,
                listingDetailUrl: listingDetailUrl);

            if (parsed.IsNoise)
            {
                dto.IsNoise = true;
                dto.ContentLabel = "NOISE";
                dto.NoiseReason = parsed.NoiseReason ?? "Bình luận ngắn / nghi nhiễu — bật Hiện nhiễu để rà lại";
            }

            if (RegisterUniqueCandidate(dto, validPostUrl ?? validProfileUrl, parsed.BuyerPhone, seenCanonicalUrls, seenPhonesAndSummary))
                candidates.Add(dto);
        }

        // =========================================================================
        // NGUỒN 3: Khách đang đặt cọc Bẫy Giá trên sàn (MucTieuTheoDoiGia)
        // Bảo mật tuyệt đối SĐT cá nhân — kết nối qua nút "Mời xem tin"
        // =========================================================================
        var nowLocal = DateTime.Now;
        var bayGiaTargets = await db.MucTieuTheoDoiGias
            .AsNoTracking()
            .Include(m => m.MaLoaiBdsNavigation)
            .Include(m => m.MaPhuongXaNavigation)
                .ThenInclude(w => w!.MaQuanHuyenNavigation)
                    .ThenInclude(q => q!.MaTinhNavigation)
            .Include(m => m.MaQuanHuyenNavigation)
                .ThenInclude(q => q!.MaTinhNavigation)
            .Where(m => (m.TrangThai == "DANG_THEO_DOI" || m.TrangThai == "ACTIVE")
                && (!m.NgayHetHan.HasValue || m.NgayHetHan > nowLocal)
                && m.MaNguoiDung != null
                && m.MaNguoiDung != listing.MaNguoiDang)
            .OrderByDescending(m => m.NgayTao)
            .Take(80)
            .ToListAsync(ct);

        var provinceById = await db.TinhThanhs
            .AsNoTracking()
            .Where(t => t.TenTinh != null)
            .ToDictionaryAsync(t => t.MaTinh, t => t.TenTinh!, ct);

        foreach (var t in bayGiaTargets)
        {
            var tTx = SalerDealMatcher.NormalizeTransactionType(t.LoaiGiaoDich ?? "BAN");
            if (tTx != listingTx)
                continue;

            var tTypeName = t.MaLoaiBdsNavigation?.TenLoaiBds
                ?? (t.MaLoaiBds.HasValue && typeCatalog.TryGetValue(t.MaLoaiBds.Value, out var tt) ? tt : null);

            if (!BayGiaRecommendationEngine.AreEquivalentTypes(listingTypeId, listingTypeName, t.MaLoaiBds, tTypeName))
                continue;

            var bWardName = t.MaPhuongXaNavigation?.TenPhuongXa;
            var bDistrictId = t.MaQuanHuyen ?? t.MaPhuongXaNavigation?.MaQuanHuyen;
            var bDistrictName = t.MaQuanHuyenNavigation?.TenQuanHuyen ?? t.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.TenQuanHuyen;
            var bProvinceId = t.MaTinh ?? t.MaQuanHuyenNavigation?.MaTinh ?? t.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;
            var bProvinceName = bProvinceId.HasValue && provinceById.TryGetValue(bProvinceId.Value, out var pn) ? pn : null;

            var (tier, tierLabel, locScore, locReason) = EvaluateLocationTier(
                listingWardId, listingWardKey, listingDistrictId, listingDistrictKey, listingProvinceId, listingProvinceKey,
                t.MaPhuongXa, StripAdminKey(bWardName),
                bDistrictId, StripAdminKey(bDistrictName),
                bProvinceId, StripAdminKey(bProvinceName));
            if (tier == 0)
                continue;

            var (budgetOk, budgetScore, budgetReason) = EvaluateBudgetCompatibility(listingPrice, null, t.GiaMongMuonVnd);
            if (!budgetOk)
                continue;

            var areaParts = new[] { bWardName, bDistrictName, bProvinceName }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
            var areaDesc = areaParts.Length > 0 ? string.Join(", ", areaParts) : "Nghệ An / Hà Tĩnh";
            var marker = $"[MOI_XEM_TIN:{listing.MaTin}:TARGET:{t.MaMucTieu}]";
            var alreadyInvited = invitedMarkers.Any(m => m.Contains(marker, StringComparison.Ordinal));

            double totalScore = Math.Clamp(32.0 + locScore + budgetScore + 6.0, 55.0, 99.0);
            var reasons = new List<string> { "Đã đặt cọc Bẫy Giá trên sàn", locReason, budgetReason };

            candidates.Add(new SellerDemandLeadItemDto
            {
                DemandKey = $"BAYGIA_{t.MaMucTieu}",
                SourceKind = "BAY_GIA",
                MaLead = t.MaMucTieu,
                TenKhachHangHienThi = $"Nhà đầu tư đặt Bẫy Giá #{t.MaMucTieu}",
                SoDienThoaiHienThi = null,
                AllowContactShare = false,
                IsLockedPreview = !isUnlocked,
                NguonHienThi = "Khách Bẫy Giá trên sàn",
                UrlNguon = null,
                NoiDungNhuCau = $"Đang đặt cọc theo dõi {tTypeName ?? "BĐS"} tại {areaDesc} với mức giá kỳ vọng {FormatBudgetRange(null, t.GiaMongMuonVnd)}.",
                NganSachHienThi = FormatBudgetRange(null, t.GiaMongMuonVnd),
                KhuVucHienThi = areaDesc,
                LocationTier = tier,
                LocationTierLabel = tierLabel,
                LyDoKhop = string.Join(" · ", reasons),
                DoPhuHopPhanTram = Math.Round(totalScore, 1),
                NgayTao = t.NgayTao ?? DateTime.Now,
                BayGiaTargetId = t.MaMucTieu,
                CanSendPlatformInvite = isUnlocked,
                AlreadyInvited = alreadyInvited
            });
        }

        if (includeNoiseCandidates)
        {
            var targetProvLabel = province?.TenTinh?.Contains("Hà Tĩnh", StringComparison.OrdinalIgnoreCase) == true ? "Hà Tĩnh" : "Nghệ An";
            var extraNoisePosts = await db.DuLieuThuThaps
                .AsNoTracking()
                .Include(d => d.MaNguonNavigation)
                .Where(d => d.TrangThaiXuLy != "REJECTED"
                    && (d.LoaiNoiDungDaDuyet == "NOISE" || d.LoaiNoiDungDaDuyet == "DEMAND" || d.LoaiNoiDungDaDuyet == "OFFER")
                    && (d.NgayDangNguon ?? d.NgayThuThap) >= freshnessCutoffUtc
                    && (d.TinhNguon == null || d.TinhNguon.Contains(targetProvLabel))
                    && (d.MaNguonNavigation == null || d.MaNguonNavigation.TenNguon == null || !d.MaNguonNavigation.TenNguon.Contains("HuggingFace")))
                .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
                .ThenByDescending(d => d.MaDuLieu)
                .Take(40)
                .ToListAsync(ct);

            foreach (var post in extraNoisePosts)
            {
                if (seenSourceDataIds.Contains(post.MaDuLieu)
                    || candidates.Any(c => c.DemandKey == $"DEMAND_{post.MaDuLieu}" || c.DemandKey == $"NOISE_{post.MaDuLieu}"))
                {
                    continue;
                }

                var parsed = SalerDealMatcher.BuildBuyerFromDemandPost(post, provincesList, wardCandidates);
                var matchedWardRow = ResolveWardRow(post.MaPhuongXaDaDuyet, parsed.Ward, parsed.Province ?? targetProvLabel, wardRows);
                var bDistrictKey = StripAdminKey(matchedWardRow?.DistrictName ?? parsed.District);
                var bProvinceKey = StripAdminKey(matchedWardRow?.ProvinceName ?? parsed.Province ?? targetProvLabel);

                var (tier, tierLabel, _, _) = EvaluateLocationTier(
                    listingWardId, listingWardKey, listingDistrictId, listingDistrictKey, listingProvinceId, listingProvinceKey,
                    matchedWardRow?.MaPhuongXa, StripAdminKey(matchedWardRow?.WardName ?? parsed.Ward),
                    matchedWardRow?.DistrictId, bDistrictKey,
                    matchedWardRow?.ProvinceId, bProvinceKey);
                if (tier == 0)
                    continue;

                CrawlSuggestionService.TryNormalizeHttpUrl(post.Urltin, out var validUrl, out _);
                var label = string.IsNullOrWhiteSpace(post.LoaiNoiDungDaDuyet) ? "NOISE" : post.LoaiNoiDungDaDuyet.ToUpperInvariant();
                var reasonText = label switch
                {
                    "OFFER" => "Đang gán nhãn Bán (OFFER) — bật Hiện nhiễu để kiểm tra nếu gán nhầm khách mua",
                    "DEMAND" => "Đang gán nhãn Cần mua (DEMAND) — lệch phân khúc hoặc ngân sách",
                    _ => "Phân loại tự động: Nhiễu (NOISE) — bật Hiện nhiễu để rà lại"
                };

                var areaParts = new[] { matchedWardRow?.WardName ?? parsed.Ward, matchedWardRow?.DistrictName ?? parsed.District, matchedWardRow?.ProvinceName ?? parsed.Province ?? targetProvLabel }
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct()
                    .ToArray();

                var dto = BuildLeadItemWithPrivacy(
                    demandKey: $"NOISE_{post.MaDuLieu}",
                    sourceKind: "SOCIAL_POST",
                    maLead: post.MaDuLieu,
                    displayName: CleanBuyerDisplayName(parsed.BuyerName, true, true, parsed.PropertyType ?? listingTypeName, parsed.Ward ?? targetProvLabel, listingTx, post.MaDuLieu),
                    rawPhone: parsed.BuyerPhone,
                    isPublicSocialSource: true,
                    internalAllowContactShare: false,
                    isListingUnlocked: isUnlocked,
                    sourceLabel: DetermineSocialSourceLabel(null, validUrl, post.MaNguonNavigation?.TenNguon),
                    validUrl: validUrl,
                    fbProfileUrl: null,
                    content: CleanContentSnippet(parsed.SummaryText),
                    budgetLabel: FormatBudgetRange(parsed.BudgetMinVnd, parsed.BudgetMaxVnd),
                    areaLabel: parsed.AreaMin.HasValue ? $"~ {parsed.AreaMin:0.##} m²" : null,
                    locationDisplay: areaParts.Length > 0 ? string.Join(", ", areaParts) : targetProvLabel,
                    tier: tier,
                    tierLabel: tierLabel,
                    reasons: reasonText,
                    scorePercent: 52.0,
                    createdAt: NormalizeToVnDisplayTime(post.NgayDangNguon ?? post.NgayThuThap),
                    listing: listing,
                    listingAreaLabel: listingAreaLabel,
                    listingDetailUrl: listingDetailUrl);

                dto.IsNoise = true;
                dto.ContentLabel = label;
                dto.NoiseReason = reasonText;

                if (RegisterUniqueCandidate(dto, validUrl, parsed.BuyerPhone, seenCanonicalUrls, seenPhonesAndSummary))
                    candidates.Add(dto);

                if (candidates.Count(c => c.IsNoise) >= 24)
                    break;
            }
        }

        // Sắp xếp MỚI NHẤT LÊN ĐẦU, sau đó ưu tiên tầng khu vực gần và điểm phù hợp
        return candidates
            .OrderByDescending(c => c.NgayTao ?? DateTime.MinValue)
            .ThenBy(c => c.LocationTier)
            .ThenByDescending(c => c.DoPhuHopPhanTram)
            .ToList();
    }

    public static (int Tier, string Label, double ScoreBonus, string Reason) EvaluateLocationTier(
        int? listingWardId,
        string listingWardKey,
        int? listingDistrictId,
        string listingDistrictKey,
        int? listingProvinceId,
        string listingProvinceKey,
        int? buyerWardId,
        string buyerWardKey,
        int? buyerDistrictId,
        string buyerDistrictKey,
        int? buyerProvinceId,
        string buyerProvinceKey)
    {
        var hasBuyerWard = (buyerWardId is > 0) || !string.IsNullOrEmpty(buyerWardKey);
        var hasBuyerDist = (buyerDistrictId is > 0) || !string.IsNullOrEmpty(buyerDistrictKey);
        var hasBuyerProv = (buyerProvinceId is > 0) || !string.IsNullOrEmpty(buyerProvinceKey);

        if (!hasBuyerWard && !hasBuyerDist && !hasBuyerProv)
            return (0, "", 0, "");

        bool provMatches;
        if (listingProvinceId is > 0 && buyerProvinceId is > 0)
            provMatches = listingProvinceId.Value == buyerProvinceId.Value;
        else if (!string.IsNullOrEmpty(listingProvinceKey) && !string.IsNullOrEmpty(buyerProvinceKey))
            provMatches = listingProvinceKey == buyerProvinceKey
                || listingProvinceKey.Contains(buyerProvinceKey, StringComparison.Ordinal)
                || buyerProvinceKey.Contains(listingProvinceKey, StringComparison.Ordinal);
        else
            provMatches = !hasBuyerProv;

        if (!provMatches)
            return (0, "", 0, "");

        bool wardMatches = (listingWardId is > 0 && buyerWardId is > 0 && listingWardId.Value == buyerWardId.Value)
            || (!string.IsNullOrEmpty(listingWardKey) && !string.IsNullOrEmpty(buyerWardKey) && listingWardKey == buyerWardKey);

        if (wardMatches)
            return (1, "Tầng 1: Đúng phường/xã", 38.0, "Đúng phường/xã");

        bool distMatches = (listingDistrictId is > 0 && buyerDistrictId is > 0 && listingDistrictId.Value == buyerDistrictId.Value)
            || (!string.IsNullOrEmpty(listingDistrictKey) && !string.IsNullOrEmpty(buyerDistrictKey) && listingDistrictKey == buyerDistrictKey);

        if (distMatches)
        {
            return hasBuyerWard
                ? (2, "Tầng 2: Lân cận cùng quận/huyện", 28.0, "Phường/xã lân cận cùng quận/huyện")
                : (2, "Tầng 2: Cùng quận/huyện", 31.0, "Cùng quận/huyện/TP");
        }

        return hasBuyerDist
            ? (3, "Tầng 3: Cùng tỉnh (khác huyện)", 16.0, "Cùng tỉnh (khu vực mở rộng)")
            : (3, "Tầng 3: Cùng tỉnh", 20.0, "Cùng tỉnh/thành");
    }

    public static (bool IsCompatible, double ScoreBonus, string Reason) EvaluateBudgetCompatibility(
        decimal? listingPriceVnd,
        decimal? budgetMinVnd,
        decimal? budgetMaxVnd)
    {
        if (listingPriceVnd is null or <= 0 || ((budgetMinVnd is null or <= 0) && (budgetMaxVnd is null or <= 0)))
            return (true, 18.0, "Ngân sách mở / thỏa thuận");

        var price = listingPriceVnd.Value;

        if (budgetMinVnd is > 0 && budgetMaxVnd is > 0)
        {
            var lo = Math.Min(budgetMinVnd.Value, budgetMaxVnd.Value);
            var hi = Math.Max(budgetMinVnd.Value, budgetMaxVnd.Value);

            var hardMin = lo * 0.75m; // -25%
            var hardMax = hi * 1.15m; // +15%
            if (price < hardMin || price > hardMax)
                return (false, 0, "");

            if (price >= lo * 0.85m && price <= hi * 1.10m)
                return (true, 28.0, "Khớp sát tầm tài chính khách mua");

            return (true, 20.0, "Trong biên độ thương lượng ngân sách (-25%..+15%)");
        }

        if (budgetMaxVnd is > 0)
        {
            var hi = budgetMaxVnd.Value;
            if (price < hi * 0.55m || price > hi * 1.15m)
                return (false, 0, "");

            return price <= hi
                ? (true, 28.0, "Giá rao nằm trong trần tài chính khách mua")
                : (true, 20.0, "Chênh nhẹ trong tầm thương lượng (≤ +15%)");
        }

        var minOnly = budgetMinVnd!.Value;
        if (price < minOnly * 0.75m || price > minOnly * 1.35m)
            return (false, 0, "");

        return (true, 24.0, "Phù hợp phân khúc tài chính khách tìm");
    }

    public static string? MaskPhoneForPreview(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
            return null;

        var digits = Regex.Replace(rawPhone, @"\D", "");
        if (digits.Length < 8)
            return null;

        return $"{digits[..4]}***{digits[^3..]}";
    }

    private static SellerDemandLeadItemDto BuildLeadItemWithPrivacy(
        string demandKey,
        string sourceKind,
        long maLead,
        string displayName,
        string? rawPhone,
        bool isPublicSocialSource,
        bool internalAllowContactShare,
        bool isListingUnlocked,
        string sourceLabel,
        string? validUrl,
        string? fbProfileUrl,
        string? content,
        string budgetLabel,
        string? areaLabel,
        string? locationDisplay,
        int tier,
        string tierLabel,
        string reasons,
        double scorePercent,
        DateTime? createdAt,
        TinDang listing,
        string listingAreaLabel,
        string listingDetailUrl)
    {
        if (!isPublicSocialSource)
        {
            var canShareInternal = isListingUnlocked && internalAllowContactShare;
            return new SellerDemandLeadItemDto
            {
                DemandKey = demandKey,
                SourceKind = sourceKind,
                MaLead = maLead,
                TenKhachHangHienThi = displayName,
                SoDienThoaiHienThi = canShareInternal ? rawPhone : (internalAllowContactShare ? MaskPhoneForPreview(rawPhone) : null),
                AllowContactShare = canShareInternal,
                IsLockedPreview = !isListingUnlocked,
                NguonHienThi = sourceLabel,
                UrlNguon = null,
                NoiDungNhuCau = content,
                NganSachHienThi = budgetLabel,
                DienTichHienThi = areaLabel,
                KhuVucHienThi = locationDisplay,
                LocationTier = tier,
                LocationTierLabel = tierLabel,
                LyDoKhop = reasons,
                DoPhuHopPhanTram = scorePercent,
                NgayTao = createdAt,
                OutreachMessage = canShareInternal ? BuildOutreachScript(listing, listingAreaLabel, listingDetailUrl) : null
            };
        }

        if (!isListingUnlocked)
        {
            return new SellerDemandLeadItemDto
            {
                DemandKey = demandKey,
                SourceKind = sourceKind,
                MaLead = maLead,
                TenKhachHangHienThi = displayName,
                SoDienThoaiHienThi = MaskPhoneForPreview(rawPhone),
                AllowContactShare = false,
                IsLockedPreview = true,
                NguonHienThi = sourceLabel,
                UrlNguon = null,
                ZaloUrl = null,
                FacebookProfileUrl = null,
                NoiDungNhuCau = TruncateShort(content, 145),
                NganSachHienThi = budgetLabel,
                DienTichHienThi = areaLabel,
                KhuVucHienThi = locationDisplay,
                LocationTier = tier,
                LocationTierLabel = tierLabel,
                LyDoKhop = reasons,
                DoPhuHopPhanTram = scorePercent,
                NgayTao = createdAt,
                OutreachMessage = null
            };
        }

        return new SellerDemandLeadItemDto
        {
            DemandKey = demandKey,
            SourceKind = sourceKind,
            MaLead = maLead,
            TenKhachHangHienThi = displayName,
            SoDienThoaiHienThi = rawPhone,
            AllowContactShare = true,
            IsLockedPreview = false,
            NguonHienThi = sourceLabel,
            UrlNguon = validUrl,
            ZaloUrl = SalerDealMatcher.BuildZaloUrl(rawPhone),
            FacebookProfileUrl = fbProfileUrl,
            NoiDungNhuCau = content,
            NganSachHienThi = budgetLabel,
            DienTichHienThi = areaLabel,
            KhuVucHienThi = locationDisplay,
            LocationTier = tier,
            LocationTierLabel = tierLabel,
            LyDoKhop = reasons,
            DoPhuHopPhanTram = scorePercent,
            NgayTao = createdAt,
            OutreachMessage = BuildOutreachScript(listing, listingAreaLabel, listingDetailUrl)
        };
    }

    private static string BuildOutreachScript(TinDang listing, string areaLabel, string detailUrl)
    {
        var priceText = listing.GiaRaoVnd is > 0
            ? RealEstateTextExtractor.FormatVndReadable(listing.GiaRaoVnd.Value)
            : "thỏa thuận";
        var areaVal = listing.MaBdsNavigation?.DienTichDat ?? listing.MaBdsNavigation?.DienTichSuDung;
        var areaPart = areaVal is > 0 ? $", diện tích {areaVal:0.##}m²" : "";
        var locPart = !string.IsNullOrWhiteSpace(areaLabel) ? $" tại {areaLabel}" : "";
        var actionWord = string.Equals(listing.LoaiGiaoDich, "CHO_THUE", StringComparison.OrdinalIgnoreCase) ? "cho thuê" : "chính chủ đang bán";
        var typeWord = listing.MaBdsNavigation?.MaLoaiBdsNavigation?.TenLoaiBds ?? "bất động sản";

        return $"Chào anh/chị, mình thấy anh/chị đang tìm {typeWord.ToLowerInvariant()}{locPart}. Mình có tin {actionWord}{locPart}{areaPart}, giá {priceText}. Mời anh/chị xem hình ảnh & sổ chi tiết tại: {detailUrl}";
    }

    private async Task<TinDang?> LoadListingWithGeoAsync(long listingId, bool asNoTracking, CancellationToken ct)
    {
        IQueryable<TinDang> query = db.TinDangs;
        if (asNoTracking)
            query = query.AsNoTracking();

        return await query
            .Include(t => t.MaBdsNavigation!)
                .ThenInclude(b => b.MaLoaiBdsNavigation)
            .Include(t => t.MaBdsNavigation!)
                .ThenInclude(b => b.MaPhuongXaNavigation!)
                    .ThenInclude(w => w.MaQuanHuyenNavigation!)
                        .ThenInclude(q => q.MaTinhNavigation)
            .FirstOrDefaultAsync(t => t.MaTin == listingId, ct);
    }

    private async Task<SaleWatchChannel> EnsureManualScanChannelAsync(
        long ownerUserId,
        string groupUrl,
        string region,
        CancellationToken ct)
    {
        var normalized = groupUrl.Trim().TrimEnd('/');
        var existing = await db.SaleWatchChannels
            .FirstOrDefaultAsync(c => c.OwnerUserId == ownerUserId
                && c.ChannelUrl != null
                && c.ChannelUrl.StartsWith(normalized), ct);

        if (existing != null)
            return existing;

        var slug = Uri.TryCreate(groupUrl, UriKind.Absolute, out var parsed)
            ? parsed.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? $"Nhom-{region}"
            : $"Nhom-{region}";

        var channel = new SaleWatchChannel
        {
            OwnerUserId = ownerUserId,
            ChannelName = $"Nhóm BĐS {region} ({slug})",
            Platform = "FACEBOOK",
            ChannelUrl = groupUrl.Length > 1000 ? groupUrl[..1000] : groupUrl,
            WatchMode = "BOTH",
            IntervalMinutes = 0, // 0 = Chỉ chạy khi người dùng chủ động bấm quét, KHÔNG chạy ngầm tự động
            MaxPostsPerScan = 4,
            IsActive = false,
            NotifyByEmail = false,
            LastStatus = "READY",
            CreatedAtUtc = DateTime.UtcNow
        };
        db.SaleWatchChannels.Add(channel);
        await db.SaveChangesAsync(ct);
        return channel;
    }

    private async Task SyncRecentCleanDemandPostsToLeadsAsync(CancellationToken ct)
    {
        var recentDemands = await db.DuLieuThuThaps
            .Include(d => d.MaNguonNavigation)
            .Where(d => d.LoaiNoiDungDaDuyet == "DEMAND"
                && d.TrangThaiXuLy != "REJECTED"
                && (d.MaNguonNavigation == null || d.MaNguonNavigation.TenNguon == null || !d.MaNguonNavigation.TenNguon.Contains("HuggingFace")))
            .OrderByDescending(d => d.MaDuLieu)
            .Take(40)
            .ToListAsync(ct);

        if (recentDemands.Count == 0)
            return;

        var existingSourceIds = await db.LeadKhachHangNhuCaus
            .AsNoTracking()
            .Where(l => l.MaDuLieu != null && recentDemands.Select(d => (long?)d.MaDuLieu).Contains(l.MaDuLieu))
            .Select(l => l.MaDuLieu!.Value)
            .ToListAsync(ct);
        var existingSet = existingSourceIds.ToHashSet();

        var provinces = await db.TinhThanhs.AsNoTracking().Where(t => t.TenTinh != null).ToListAsync(ct);
        var districts = await db.QuanHuyens.AsNoTracking().Where(q => q.TenQuanHuyen != null).ToListAsync(ct);
        var types = await db.LoaiBds.AsNoTracking().Where(x => x.TenLoaiBds != null).ToListAsync(ct);

        var addedAny = false;
        foreach (var item in recentDemands)
        {
            if (existingSet.Contains(item.MaDuLieu))
                continue;

            var rawText = !string.IsNullOrWhiteSpace(item.NoiDungGoc) ? item.NoiDungGoc : (item.TieuDe ?? string.Empty);
            if (!SalerDealMatcher.IsGenuineBuyerDemand(item.TieuDe, rawText))
                continue;

            int? provinceId = null;
            int? districtId = null;

            if (item.MaPhuongXaDaDuyet is > 0)
            {
                var w = await db.PhuongXas.AsNoTracking()
                    .Include(x => x.MaQuanHuyenNavigation)
                    .FirstOrDefaultAsync(x => x.MaPhuongXa == item.MaPhuongXaDaDuyet.Value, ct);
                districtId = w?.MaQuanHuyen;
                provinceId = w?.MaQuanHuyenNavigation?.MaTinh;
            }

            if (!provinceId.HasValue && !string.IsNullOrWhiteSpace(item.TinhNguon))
            {
                var pNorm = StripAdminKey(item.TinhNguon);
                provinceId = provinces.FirstOrDefault(p => StripAdminKey(p.TenTinh) == pNorm)?.MaTinh;
            }

            if (!districtId.HasValue && provinceId.HasValue)
            {
                var contentNorm = SalerDealMatcher.NormalizeKey(rawText);
                foreach (var d in districts.Where(q => q.MaTinh == provinceId.Value))
                {
                    var dBare = StripAdminKey(d.TenQuanHuyen);
                    if (dBare.Length >= 3 && contentNorm.Contains(dBare, StringComparison.Ordinal))
                    {
                        districtId = d.MaQuanHuyen;
                        break;
                    }
                }
            }

            if (!provinceId.HasValue && !districtId.HasValue && !item.MaPhuongXaDaDuyet.HasValue)
                continue;

            var typeId = item.MaLoaiBdsDaDuyet;
            if (!typeId.HasValue && !string.IsNullOrWhiteSpace(item.LoaiBdsnguon))
            {
                var g = BayGiaRecommendationEngine.NormalizeTypeGroup(item.LoaiBdsnguon);
                typeId = types.FirstOrDefault(t => BayGiaRecommendationEngine.NormalizeTypeGroup(t.TenLoaiBds) == g)?.MaLoaiBds;
            }

            var exactPrice = RealEstateTextExtractor.TryParseGiaRaoVnd(item.GiaRaoVnd);
            var bMin = item.GiaMinVnd ?? exactPrice;
            var bMax = item.GiaMaxVnd ?? exactPrice;
            var phone = SalerDealMatcher.ExtractPhone(rawText);

            item.TrangThaiXuLy = "APPROVED";
            item.MaLoaiBdsDaDuyet ??= typeId;

            db.LeadKhachHangNhuCaus.Add(new LeadKhachHangNhuCau
            {
                MaDuLieu = item.MaDuLieu,
                NguonMxh = DetermineSocialSourceLabel(null, item.Urltin, item.MaNguonNavigation?.TenNguon),
                LinkProfileMxh = item.Urltin,
                SoDienThoai = phone,
                NoiDungNhuCau = CleanContentSnippet(rawText, 450),
                LoaiGiaoDich = string.IsNullOrWhiteSpace(item.LoaiGiaoDichDaDuyet) ? "BAN" : item.LoaiGiaoDichDaDuyet,
                MaLoaiBds = typeId,
                MaTinh = provinceId,
                MaQuanHuyen = districtId,
                MaPhuongXa = item.MaPhuongXaDaDuyet,
                NganSachMinVnd = bMin,
                NganSachMaxVnd = bMax,
                DienTichMin = item.DienTich,
                AllowContactShare = true,
                ApprovalStatus = "APPROVED",
                NgayQuet = item.NgayDangNguon ?? item.NgayThuThap ?? DateTime.Now
            });
            addedAny = true;
        }

        if (addedAny)
            await db.SaveChangesAsync(ct);
    }

    private static bool RegisterUniqueCandidate(
        SellerDemandLeadItemDto dto,
        string? url,
        string? phone,
        HashSet<string> seenUrls,
        HashSet<string> seenPhonesAndSummary)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            var canonical = CrawlImportService.CanonicalUrl(url);
            if (!string.IsNullOrWhiteSpace(canonical) && !seenUrls.Add(canonical))
                return false;
        }

        var summaryKey = SalerDealMatcher.NormalizeKey(dto.NoiDungNhuCau);
        if (summaryKey.Length > 70) summaryKey = summaryKey[..70];

        if (!string.IsNullOrWhiteSpace(phone) && !string.IsNullOrWhiteSpace(summaryKey))
        {
            if (!seenPhonesAndSummary.Add($"{phone}|{summaryKey}"))
                return false;
        }
        else if (!string.IsNullOrWhiteSpace(summaryKey) && summaryKey.Length >= 24)
        {
            if (!seenPhonesAndSummary.Add($"TXT|{summaryKey}"))
                return false;
        }

        return true;
    }

    private sealed record WardGeoRow(
        int MaPhuongXa,
        string WardName,
        int? DistrictId,
        string DistrictName,
        int? ProvinceId,
        string ProvinceName);

    private static WardGeoRow? ResolveWardRow(
        int? wardId,
        string? wardName,
        string? provinceName,
        IReadOnlyList<WardGeoRow> wardRows)
    {
        if (wardId is > 0)
        {
            var byId = wardRows.FirstOrDefault(r => r.MaPhuongXa == wardId.Value);
            if (byId != null)
                return byId;
        }

        var wKey = StripAdminKey(wardName);
        if (string.IsNullOrEmpty(wKey))
            return null;

        var pKey = StripAdminKey(provinceName);
        WardGeoRow? fallback = null;
        foreach (var r in wardRows)
        {
            if (StripAdminKey(r.WardName) != wKey)
                continue;

            fallback ??= r;
            if (string.IsNullOrEmpty(pKey) || StripAdminKey(r.ProvinceName) == pKey)
                return r;
        }

        return fallback;
    }

    private static string CleanBuyerDisplayName(
        string? rawName,
        bool isPublicSocial,
        bool allowContactShare,
        string? typeName,
        string? areaHint,
        string tx,
        long id)
    {
        if (!isPublicSocial && !allowContactShare)
            return $"Người mua trên sàn #{id}";

        var cleaned = Regex.Replace(RealEstateTextExtractor.CleanIcons(rawName ?? string.Empty), @"\s+", " ").Trim();
        var norm = SalerDealMatcher.NormalizeKey(cleaned);
        var isBadName = string.IsNullOrWhiteSpace(cleaned)
            || cleaned.Length < 3
            || norm.Contains("an thong tin")
            || Regex.IsMatch(norm, @"^\d+\s*(s|m|h|d|w|giay|phut|gio|ngay|tuan|thang|nam)$");

        if (!isBadName)
            return TruncateShort(cleaned, 54)!;

        var actionLabel = tx == "THUE" ? "Khách tìm thuê" : "Khách tìm mua";
        var shortType = string.IsNullOrWhiteSpace(typeName) ? "BĐS" : typeName.Trim();
        return !string.IsNullOrWhiteSpace(areaHint)
            ? $"{actionLabel} {shortType} · {areaHint.Trim()}"
            : $"{actionLabel} {shortType} #{id}";
    }

    private static string DetermineSocialSourceLabel(string? rawSource, string? url, string? navSourceName)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            if (url.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase)) return "Bài cần mua TikTok";
            if (url.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)) return "Bài cần mua Facebook";
        }

        var combined = $"{rawSource} {navSourceName}".Trim();
        if (combined.Contains("TikTok", StringComparison.OrdinalIgnoreCase)) return "Bài cần mua TikTok";
        if (combined.Contains("Facebook", StringComparison.OrdinalIgnoreCase)) return "Bài cần mua Facebook";
        return string.IsNullOrWhiteSpace(rawSource) ? "Nhu cầu tìm mua" : TruncateShort(rawSource, 28)!;
    }

    private static string FormatBudgetRange(decimal? min, decimal? max)
    {
        if (min is > 0 && max is > 0)
        {
            return min.Value == max.Value
                ? $"~ {RealEstateTextExtractor.FormatVndReadable(min.Value)}"
                : $"{RealEstateTextExtractor.FormatVndReadable(min.Value)} – {RealEstateTextExtractor.FormatVndReadable(max.Value)}";
        }
        if (max is > 0) return $"Tối đa {RealEstateTextExtractor.FormatVndReadable(max.Value)}";
        if (min is > 0) return $"Từ {RealEstateTextExtractor.FormatVndReadable(min.Value)}";
        return "Thỏa thuận";
    }

    private static string? FormatAreaRange(decimal? min, decimal? max) => (min, max) switch
    {
        ( > 0, > 0) when min == max => $"~ {min:0.##} m²",
        ( > 0, > 0) => $"{min:0.##} – {max:0.##} m²",
        ( > 0, _) => $"≥ {min:0.##} m²",
        (_, > 0) => $"≤ {max:0.##} m²",
        _ => null
    };

    private static DateTime? NormalizeToVnDisplayTime(DateTime? dt)
    {
        if (!dt.HasValue) return null;
        return dt.Value.Kind == DateTimeKind.Utc ? dt.Value.AddHours(7) : dt.Value;
    }

    private static string? CleanContentSnippet(string? text, int maxLen = 240)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var clean = Regex.Replace(RealEstateTextExtractor.CleanIcons(text), @"\s+", " ").Trim();
        return TruncateShort(clean, maxLen);
    }

    private static string? TruncateShort(string? text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var t = text.Trim();
        if (t.Length <= maxLen) return t;
        var cut = t.LastIndexOf(' ', maxLen);
        return (cut > maxLen / 2 ? t[..cut] : t[..maxLen]).TrimEnd() + "…";
    }

    private static string? StripAdminPrefix(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return Regex.Replace(
            raw.Trim(),
            @"^(?:Tỉnh|Thành phố|TP\.?|Quận|Huyện|Thị xã|TX\.?|Phường|Xã|Thị trấn|P\.?|X\.?)\s+",
            "",
            RegexOptions.IgnoreCase).Trim();
    }

    private static string StripAdminKey(string? raw)
    {
        var key = SalerDealMatcher.NormalizeKey(raw);
        if (string.IsNullOrEmpty(key)) return string.Empty;
        return Regex.Replace(
            key,
            @"^(?:tinh|thanh pho|tp|quan|huyen|thi xa|tx|phuong|xa|thi tran)\s+",
            "",
            RegexOptions.IgnoreCase).Trim();
    }
}
