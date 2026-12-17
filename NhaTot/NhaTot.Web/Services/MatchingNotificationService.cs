using System.Data;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services;

public sealed class MatchingNotificationService(NhaTotDbContext db, CrawlSuggestionService suggestions,
    ICrawlJobQueueService queue, IEmailOutboxService outbox, IConfiguration configuration) : IMatchingNotificationService
{
    public Task<BuyerMatchEvaluationResult> EvaluateNewBuyerTargetAsync(long targetId, CancellationToken ct = default) =>
        EvaluateAsync(targetId, true, ct);

    private async Task<BayGiaDemandProfile?> BuildDemandProfileAsync(MucTieuTheoDoiGia target, string? typeName, CancellationToken ct)
    {
        if (target.MaNguoiDung is not long user || target.MaLoaiBds is not int type)
            return null;

        var targetCreated = target.NgayTao ?? DateTime.Now;
        var detailCandidates = await db.NhuCauTimKiems.AsNoTracking()
            .Where(n => n.MaNguoiDung == user &&
                        n.MaLoaiBds == type &&
                        (n.LoaiGiaoDich == null || n.LoaiGiaoDich == target.LoaiGiaoDich) &&
                        (n.MaPhuongXa == target.MaPhuongXa || (!n.MaPhuongXa.HasValue && !target.MaPhuongXa.HasValue)))
            .ToListAsync(ct);

        var detail = detailCandidates
            .OrderBy(n => Math.Abs(((n.NgayTao ?? targetCreated) - targetCreated).TotalSeconds))
            .ThenByDescending(n => n.MaNhuCau)
            .FirstOrDefault();

        TieuChiBayGiaDetailDto? criteria = null;
        if (!string.IsNullOrWhiteSpace(detail?.TieuChiThem))
        {
            try
            {
                criteria = JsonSerializer.Deserialize<TieuChiBayGiaDetailDto>(
                    detail.TieuChiThem,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch { }
        }

        return new BayGiaDemandProfile(
            target.LoaiGiaoDich ?? "BAN",
            type,
            typeName,
            target.MaTinh,
            target.MaQuanHuyen,
            target.MaPhuongXa,
            detail?.NganSachMinVnd,
            target.GiaMongMuonVnd,
            detail?.DienTichMin ?? criteria?.DienTichMin,
            criteria?.Huong,
            criteria?.PhapLy,
            criteria?.SoPhongNgu,
            criteria?.MatTienMinM);
    }

    private async Task<BuyerMatchEvaluationResult> EvaluateAsync(long id, bool queueIfEmpty, CancellationToken ct)
    {
        var target = await db.MucTieuTheoDoiGias.AsNoTracking().FirstOrDefaultAsync(t => t.MaMucTieu == id, ct);
        if (target?.MaNguoiDung is not long user || target.MaLoaiBds is not int type ||
            target.TrangThai != "DANG_THEO_DOI" || (target.NgayHetHan.HasValue && target.NgayHetHan <= DateTime.Now))
            return new(id, 0, 0, false, null, "Mục tiêu không hoạt động.");

        var typeName = await db.LoaiBds.AsNoTracking()
            .Where(l => l.MaLoaiBds == type)
            .Select(l => l.TenLoaiBds)
            .FirstOrDefaultAsync(ct);

        var demand = await BuildDemandProfileAsync(target, typeName, ct);
        if (demand == null)
            return new(id, 0, 0, false, null, "Mục tiêu không hoạt động.");

        var hits = await suggestions.FindRecommendedBySourceAsync(demand, maxPerSource: int.MaxValue);
        var count = 0;
        var newItems = new List<(MatchResult Match, KetQuaKhopItemDto Hit)>();
        foreach (var hit in hits.SystemListings.Concat(hits.FacebookPosts))
        {
            count++;
            var internalListing = hit.NguonTin == "TinDang";
            var match = new MatchResult {
                DedupeKey = $"buyer:{user}:{id}:{hit.NguonTin}:{hit.Id}", TargetId = id,
                RecipientUserId = user, RecipientType = "BUYER", ListingId = internalListing ? hit.Id : null,
                SourceDataId = internalListing ? null : hit.Id, SimilarityScore = (decimal)(hit.DoTuongDongPhanTram ?? 0),
                MatchedPriceVnd = hit.GiaRaoVnd, MatchReasons = string.Join(", ", hit.LyDoTuongDong ?? []),
                SourceUrl = hit.UrlTinGoc, TargetUrl = $"/BayGia/ChiTiet/{id}",
                SourceReceivedAtUtc = hit.SourceReceivedAtUtc ?? DateTime.UtcNow,
                ApprovedAtUtc = hit.ApprovedAtUtc ?? DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow
            };
            if (await PersistMatchOnlyAsync(match, ct))
            {
                newItems.Add((match, hit));
            }
        }

        var sent = newItems.Count > 0
            ? (await EnqueueBuyerDigestEmailAsync(newItems, target.EmailNotificationsEnabled, ct) ? 1 : 0)
            : 0;
        if (count == 0 && queueIfEmpty)
        {
            var job = await queue.EnqueueOnDemandAsync(target.MaTinh, target.MaPhuongXa, type, demand.TransactionType, user, id, ct);
            return new(id, 0, 0, true, job.JobId, job.Message);
        }
        return new(id, count, sent, false, null, $"Tìm thấy {count} tin phù hợp.");
    }

    public async Task OnCrawlDataApprovedAsync(long rawDataId, CancellationToken ct = default)
    {
        var post = await db.DuLieuThuThaps.AsNoTracking()
            .Include(x => x.MaNguonNavigation)
            .FirstOrDefaultAsync(x => x.MaDuLieu == rawDataId, ct);
        if (post?.TrangThaiXuLy != "APPROVED"
            || post.LoaiNoiDungDaDuyet != "OFFER"
            || post.MaLoaiBdsDaDuyet is not int typeId
            || (post.MaNguonNavigation?.TenNguon != null && post.MaNguonNavigation.TenNguon.Contains("HuggingFace", StringComparison.OrdinalIgnoreCase)))
            return;

        var tx = string.IsNullOrWhiteSpace(post.LoaiGiaoDichDaDuyet) ? "BAN" : post.LoaiGiaoDichDaDuyet.Trim();
        var typeName = await db.LoaiBds.AsNoTracking()
            .Where(l => l.MaLoaiBds == typeId)
            .Select(l => l.TenLoaiBds)
            .FirstOrDefaultAsync(ct);

        int? wardId = post.MaPhuongXaDaDuyet;
        int? districtId = null;
        int? provinceId = null;
        string? wardName = null;
        string? districtName = null;

        if (wardId is > 0)
        {
            var wardInfo = await db.PhuongXas.AsNoTracking()
                .Where(w => w.MaPhuongXa == wardId.Value)
                .Select(w => new
                {
                    w.TenPhuongXa,
                    w.MaQuanHuyen,
                    DistrictName = w.MaQuanHuyenNavigation != null ? w.MaQuanHuyenNavigation.TenQuanHuyen : null,
                    ProvinceId = w.MaQuanHuyenNavigation != null ? w.MaQuanHuyenNavigation.MaTinh : null
                })
                .FirstOrDefaultAsync(ct);
            if (wardInfo != null)
            {
                wardName = wardInfo.TenPhuongXa;
                districtId = wardInfo.MaQuanHuyen;
                districtName = wardInfo.DistrictName;
                provinceId = wardInfo.ProvinceId;
            }
        }

        var provinceMap = await db.TinhThanhs.AsNoTracking()
            .Where(t => t.TenTinh != null)
            .ToDictionaryAsync(t => t.MaTinh, t => t.TenTinh!, ct);

        if (!provinceId.HasValue && !string.IsNullOrWhiteSpace(post.TinhNguon))
        {
            provinceId = provinceMap.FirstOrDefault(kv => CrawlSuggestionService.ProvinceMatches(kv.Value, post.TinhNguon)).Key;
            if (provinceId == 0) provinceId = null;
        }

        var now = DateTime.Now;
        var equivTypeIds = await suggestions.ResolveEquivalentTypeIdsAsync(typeId, typeName, ct);
        var targetsQuery = db.MucTieuTheoDoiGias.AsNoTracking()
            .Include(t => t.MaLoaiBdsNavigation)
            .Where(t => t.TrangThai == "DANG_THEO_DOI"
                && (!t.NgayHetHan.HasValue || t.NgayHetHan > now)
                && t.MaNguoiDung != null
                && (t.LoaiGiaoDich ?? "BAN") == tx);
        targetsQuery = BayGiaRecommendationEngine.WhereTypeIdIn(targetsQuery, t => t.MaLoaiBds, equivTypeIds);
        var targets = await targetsQuery.ToListAsync(ct);

        foreach (var target in targets)
        {
            if (target.MaNguoiDung is not long user) continue;
            var targetTypeName = target.MaLoaiBdsNavigation?.TenLoaiBds ?? typeName;
            var demand = await BuildDemandProfileAsync(target, targetTypeName, ct);
            if (demand == null) continue;

            string? demandProvinceName = demand.ProvinceId.HasValue && provinceMap.TryGetValue(demand.ProvinceId.Value, out var pName) ? pName : null;
            var hit = suggestions.EvaluateCrawlDataForDemand(
                demand, post, typeName, provinceId, districtId, districtName, wardName, demandProvinceName);
            if (hit == null) continue;

            var match = new MatchResult
            {
                DedupeKey = $"buyer:{user}:{target.MaMucTieu}:CrawlApproved:{post.MaDuLieu}",
                TargetId = target.MaMucTieu,
                RecipientUserId = user,
                RecipientType = "BUYER",
                SourceDataId = post.MaDuLieu,
                SimilarityScore = (decimal)(hit.DoTuongDongPhanTram ?? 0),
                MatchedPriceVnd = hit.GiaRaoVnd,
                MatchReasons = string.Join(", ", hit.LyDoTuongDong ?? []),
                SourceUrl = hit.UrlTinGoc,
                TargetUrl = $"/BayGia/ChiTiet/{target.MaMucTieu}",
                SourceReceivedAtUtc = hit.SourceReceivedAtUtc ?? DateTime.UtcNow,
                ApprovedAtUtc = DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow
            };
            await SaveAsync(match, target.EmailNotificationsEnabled, hit.TieuDe ?? "Tin phù hợp", ct);
        }
    }

    public async Task OnListingApprovedOrOptedInAsync(long listingId, CancellationToken ct = default)
    {
        var now = DateTime.Now;
        var listing = await db.TinDangs.AsNoTracking()
            .Include(t => t.MaNguoiDangNavigation)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.MaLoaiBdsNavigation)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.MaPhuongXaNavigation!).ThenInclude(w => w.MaQuanHuyenNavigation)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.ChiTietNhas)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.ChiTietDats)
            .FirstOrDefaultAsync(t => t.MaTin == listingId && t.TrangThai == "APPROVED" &&
                t.ClosedAtUtc == null && (t.NgayHetHan == null || t.NgayHetHan > now), ct);
        if (listing?.MaBdsNavigation is not {} property) return;

        var tx = string.IsNullOrWhiteSpace(listing.LoaiGiaoDich) ? "BAN" : listing.LoaiGiaoDich.Trim();
        var typeName = property.MaLoaiBdsNavigation?.TenLoaiBds;
        var equivTypeIds = await suggestions.ResolveEquivalentTypeIdsAsync(property.MaLoaiBds, typeName, ct);
        var targetsQuery = db.MucTieuTheoDoiGias.AsNoTracking()
            .Include(t => t.MaLoaiBdsNavigation)
            .Where(t => t.TrangThai == "DANG_THEO_DOI"
                && (!t.NgayHetHan.HasValue || t.NgayHetHan > now)
                && t.MaNguoiDung != null
                && (t.LoaiGiaoDich ?? "BAN") == tx);
        targetsQuery = BayGiaRecommendationEngine.WhereTypeIdIn(targetsQuery, t => t.MaLoaiBds, equivTypeIds);
        var targets = await targetsQuery.ToListAsync(ct);

        foreach (var target in targets)
        {
            if (target.MaNguoiDung is not long user) continue;
            var targetTypeName = target.MaLoaiBdsNavigation?.TenLoaiBds ?? typeName;
            var demand = await BuildDemandProfileAsync(target, targetTypeName, ct);
            if (demand == null) continue;

            var hit = suggestions.EvaluateListingForDemand(demand, listing);
            if (hit == null) continue;

            var match = new MatchResult
            {
                DedupeKey = $"buyer:{user}:{target.MaMucTieu}:TinDang:{listing.MaTin}",
                TargetId = target.MaMucTieu,
                RecipientUserId = user,
                RecipientType = "BUYER",
                ListingId = listing.MaTin,
                SimilarityScore = (decimal)(hit.DoTuongDongPhanTram ?? 0),
                MatchedPriceVnd = hit.GiaRaoVnd,
                MatchReasons = string.Join(", ", hit.LyDoTuongDong ?? []),
                SourceUrl = hit.UrlTinGoc,
                TargetUrl = $"/BayGia/ChiTiet/{target.MaMucTieu}",
                SourceReceivedAtUtc = hit.SourceReceivedAtUtc ?? DateTime.UtcNow,
                ApprovedAtUtc = DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow
            };
            await SaveAsync(match, target.EmailNotificationsEnabled, hit.TieuDe ?? "Tin phù hợp", ct);
        }

        if (!listing.ReceiveDemandNotifications || listing.MaNguoiDang is not long seller || listing.GiaRaoVnd is not > 0) return;
        var ward = property.MaPhuongXaNavigation;
        var area = property.DienTichDat ?? property.DienTichSuDung;
        var leadsQuery = db.LeadKhachHangNhuCaus.AsNoTracking().Include(l => l.MaDuLieuNavigation)
            .Where(l => l.ApprovalStatus == "APPROVED"
                && (l.MaDuLieu == null || (l.MaDuLieuNavigation != null && l.MaDuLieuNavigation.TrangThaiXuLy == "APPROVED" && l.MaDuLieuNavigation.LoaiNoiDungDaDuyet == "DEMAND"))
                && (l.LoaiGiaoDich == null || l.LoaiGiaoDich == tx)
                && (l.NganSachMinVnd == null || l.NganSachMinVnd * 0.75m <= listing.GiaRaoVnd)
                && (l.NganSachMaxVnd == null || l.NganSachMaxVnd * 1.15m >= listing.GiaRaoVnd));
        leadsQuery = BayGiaRecommendationEngine.WhereTypeIdIn(leadsQuery, l => l.MaLoaiBds, equivTypeIds);
        var leads = await leadsQuery.ToListAsync(ct);

        var newSellerItems = new List<(MatchResult Match, LeadKhachHangNhuCau Lead)>();
        foreach (var lead in leads)
        {
            if (!LeadMatchesListing(lead, property, ward, area)) continue;
            var match = BuildSellerMatch(seller, listing, lead);
            if (await PersistMatchOnlyAsync(match, ct))
            {
                newSellerItems.Add((match, lead));
            }
        }

        if (newSellerItems.Count > 0)
        {
            await EnqueueSellerDigestEmailAsync(listing, newSellerItems, ct);
        }
    }

    public async Task OnDemandLeadApprovedAsync(long leadId, CancellationToken ct = default)
    {
        var lead = await db.LeadKhachHangNhuCaus.AsNoTracking()
            .Include(l => l.MaDuLieuNavigation)
            .FirstOrDefaultAsync(l => l.MaLead == leadId, ct);
        if (lead?.ApprovalStatus != "APPROVED") return;
        if (lead.MaDuLieu != null && (lead.MaDuLieuNavigation == null || lead.MaDuLieuNavigation.TrangThaiXuLy != "APPROVED" || lead.MaDuLieuNavigation.LoaiNoiDungDaDuyet != "DEMAND"))
            return;
        if (lead.MaPhuongXa == null && lead.MaQuanHuyen == null && lead.MaTinh == null) return;

        var now = DateTime.Now;
        var leadTypeName = lead.MaLoaiBds.HasValue
            ? await db.LoaiBds.AsNoTracking().Where(x => x.MaLoaiBds == lead.MaLoaiBds.Value).Select(x => x.TenLoaiBds).FirstOrDefaultAsync(ct)
            : null;
        var equivTypeIds = lead.MaLoaiBds.HasValue
            ? await suggestions.ResolveEquivalentTypeIdsAsync(lead.MaLoaiBds.Value, leadTypeName, ct)
            : Array.Empty<int>();

        var listingsQuery = db.TinDangs.AsNoTracking()
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.MaPhuongXaNavigation!).ThenInclude(w => w.MaQuanHuyenNavigation)
            .Where(t => t.ReceiveDemandNotifications
                && t.TrangThai == "APPROVED"
                && t.ClosedAtUtc == null
                && (t.NgayHetHan == null || t.NgayHetHan > now)
                && t.MaNguoiDang != null
                && t.GiaRaoVnd != null && t.GiaRaoVnd > 0
                && t.MaBdsNavigation != null
                && (lead.LoaiGiaoDich == null || t.LoaiGiaoDich == lead.LoaiGiaoDich)
                && (lead.NganSachMinVnd == null || t.GiaRaoVnd >= lead.NganSachMinVnd * 0.75m)
                && (lead.NganSachMaxVnd == null || t.GiaRaoVnd <= lead.NganSachMaxVnd * 1.15m));

        if (equivTypeIds.Length > 0)
            listingsQuery = BayGiaRecommendationEngine.WhereTypeIdIn(listingsQuery, t => t.MaBdsNavigation!.MaLoaiBds, equivTypeIds);

        var listings = await listingsQuery.ToListAsync(ct);

        foreach (var listing in listings)
        {
            if (listing.MaBdsNavigation is not {} property || listing.MaNguoiDang is not long seller) continue;
            var ward = property.MaPhuongXaNavigation;
            var area = property.DienTichDat ?? property.DienTichSuDung;
            if (!LeadMatchesListing(lead, property, ward, area)) continue;
            await SaveSellerMatchAsync(seller, listing, lead, ct);
        }
    }

    internal static bool LeadMatchesListing(LeadKhachHangNhuCau lead, BatDongSan property, PhuongXa? ward, decimal? area)
    {
        if (lead.MaPhuongXa == null && lead.MaQuanHuyen == null && lead.MaTinh == null) return false;
        if ((lead.MaPhuongXa.HasValue && lead.MaPhuongXa != property.MaPhuongXa) ||
            (lead.MaQuanHuyen.HasValue && lead.MaQuanHuyen != ward?.MaQuanHuyen) ||
            (lead.MaTinh.HasValue && lead.MaTinh != ward?.MaQuanHuyenNavigation?.MaTinh))
            return false;
        if (lead.DienTichMin.HasValue && !(area >= lead.DienTichMin)) return false;
        if (lead.DienTichMax.HasValue && !(area <= lead.DienTichMax)) return false;
        return true;
    }

    internal static (double ScorePercent, List<string> Reasons) CalculateSellerLeadScore(
        LeadKhachHangNhuCau lead,
        BatDongSan? property,
        PhuongXa? ward,
        decimal? listingPrice,
        decimal? area)
    {
        double score = 30.0;
        var reasons = new List<string> { "Cùng loại bất động sản" };

        if (lead.MaPhuongXa.HasValue && property?.MaPhuongXa == lead.MaPhuongXa)
        {
            score += 35.0;
            reasons.Add("Đúng phường/xã");
        }
        else if (lead.MaQuanHuyen.HasValue && ward?.MaQuanHuyen == lead.MaQuanHuyen)
        {
            score += 28.0;
            reasons.Add("Đúng quận/huyện/thị xã");
        }
        else if (lead.MaTinh.HasValue && ward?.MaQuanHuyenNavigation?.MaTinh == lead.MaTinh)
        {
            score += 20.0;
            reasons.Add("Cùng tỉnh");
        }

        if (lead.NganSachMinVnd.HasValue || lead.NganSachMaxVnd.HasValue)
        {
            score += 25.0;
            reasons.Add("Giá bán nằm trong ngân sách khách hàng");
        }
        else
        {
            score += 18.0;
            reasons.Add("Ngân sách thỏa thuận");
        }

        if (lead.DienTichMin.HasValue || lead.DienTichMax.HasValue)
        {
            score += 10.0;
            reasons.Add("Đạt yêu cầu diện tích");
        }
        else
        {
            score += 8.0;
        }

        return (Math.Round(Math.Clamp(score, 0, 100), 1), reasons);
    }

    private MatchResult BuildSellerMatch(long sellerUserId, TinDang listing, LeadKhachHangNhuCau lead)
    {
        var rawUrl = lead.MaDuLieuNavigation?.Urltin ?? lead.LinkProfileMxh;
        CrawlSuggestionService.TryNormalizeHttpUrl(rawUrl, out var validUrl, out _);
        var receivedAt = lead.MaDuLieuNavigation?.NgayThuThap ?? lead.NgayQuet;
        var sourceReceivedUtc = receivedAt.HasValue
            ? CrawlSuggestionService.ToUtcAssumingUtcIfUnspecified(receivedAt.Value)
            : DateTime.UtcNow;

        var property = listing.MaBdsNavigation;
        var ward = property?.MaPhuongXaNavigation;
        var area = property?.DienTichDat ?? property?.DienTichSuDung;
        var (score, reasons) = CalculateSellerLeadScore(lead, property, ward, listing.GiaRaoVnd, area);

        return new MatchResult
        {
            DedupeKey = $"seller:{sellerUserId}:{listing.MaTin}:{lead.MaLead}",
            RecipientUserId = sellerUserId,
            RecipientType = "SELLER",
            ListingId = listing.MaTin,
            LeadId = lead.MaLead,
            SourceDataId = lead.MaDuLieu,
            SourceReceivedAtUtc = sourceReceivedUtc,
            ApprovedAtUtc = DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow,
            TargetUrl = $"/TinDang/NhuCau/{listing.MaTin}",
            SourceUrl = validUrl,
            SimilarityScore = (decimal)score,
            MatchReasons = string.Join(", ", reasons),
            MatchedPriceVnd = listing.GiaRaoVnd
        };
    }

    private Task<bool> SaveSellerMatchAsync(long sellerUserId, TinDang listing, LeadKhachHangNhuCau lead, CancellationToken ct) =>
        SaveAsync(BuildSellerMatch(sellerUserId, listing, lead), true, "Có nhu cầu mua phù hợp với tin của bạn", ct);

    private async Task<bool> PersistMatchOnlyAsync(MatchResult match, CancellationToken ct)
    {
        await using var transaction = db.Database.CurrentTransaction == null ?
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;

        var exists = await db.MatchResults.AsNoTracking().AnyAsync(m => m.DedupeKey == match.DedupeKey, ct);
        if (exists)
        {
            if (transaction != null) await transaction.RollbackAsync(ct);
            return false;
        }

        try
        {
            db.MatchResults.Add(match);
            await db.SaveChangesAsync(ct);
            if (transaction != null) await transaction.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateException) when (transaction != null)
        {
            await transaction.RollbackAsync(ct);
            db.Entry(match).State = EntityState.Detached;
            return false;
        }
    }

    private async Task<bool> EnqueueBuyerDigestEmailAsync(
        List<(MatchResult Match, KetQuaKhopItemDto Hit)> items,
        bool optedIn,
        CancellationToken ct)
    {
        if (items.Count == 0) return false;

        var ordered = items.OrderByDescending(x => x.Match.SimilarityScore).ToList();
        var anchor = ordered[0].Match;

        try
        {
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = anchor.RecipientUserId,
                TieuDe = $"Bẫy Giá tìm thấy {ordered.Count} tin BĐS phù hợp",
                NoiDung = $"Mục tiêu #{anchor.TargetId} vừa khớp {ordered.Count} tin mới (cao nhất {anchor.SimilarityScore:0.#}%).",
                LoaiThongBao = "BAY_GIA",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
            await db.SaveChangesAsync(ct);
        }
        catch { }

        if (!optedIn) return false;
        var user = await db.NguoiDungs.AsNoTracking().SingleAsync(x => x.MaNguoiDung == anchor.RecipientUserId, ct);
        if (!user.EmailNotificationsEnabled || string.IsNullOrWhiteSpace(user.Email))
        {
            return false;
        }

        if (ordered.Count == 1)
        {
            var singleTitle = ordered[0].Hit.TieuDe ?? "Tin phù hợp";
            var singleBody = BuildSingleMatchHtml(anchor, singleTitle);
            return (await outbox.EnqueueMatchEmailAsync(anchor, user.Email, singleTitle, singleBody, ct)).CreatedNew;
        }

        var encode = HtmlEncoder.Default;
        var baseUrl = configuration["PublicBaseUrl"]?.TrimEnd('/') ?? "";
        var targetHref = encode.Encode(baseUrl + anchor.TargetUrl);
        var subject = $"[Nhà Tốt] Tìm thấy {ordered.Count} tin BĐS phù hợp nhu cầu của bạn";
        var sb = new System.Text.StringBuilder();
        sb.Append($"<p>Xin chào <strong>{encode.Encode(user.HoTen ?? "Quý khách")}</strong>,</p>");
        sb.Append($"<p>Hệ thống <strong>Nhà Tốt</strong> vừa tìm thấy <strong>{ordered.Count}</strong> tin bất động sản phù hợp (&ge; 80%) với mục tiêu Bẫy Giá của bạn:</p>");
        sb.Append("<table style=\"border-collapse:collapse;width:100%;font-size:14px;\">");
        foreach (var (m, hit) in ordered.Take(10))
        {
            var priceText = m.MatchedPriceVnd is > 0
                ? RealEstateTextExtractor.FormatVndReadable(m.MatchedPriceVnd.Value)
                : "Liên hệ";
            var area = string.IsNullOrWhiteSpace(hit.TenKhuVuc) ? "" : $" &middot; {encode.Encode(hit.TenKhuVuc)}";
            var titleText = encode.Encode(hit.TieuDe ?? "Tin phù hợp");
            var reasonsText = encode.Encode(m.MatchReasons ?? "");
            var linkHtml = CrawlSuggestionService.TryNormalizeHttpUrl(m.SourceUrl, out var extUrl, out _)
                ? $" &middot; <a href=\"{encode.Encode(extUrl)}\">Nguồn tin</a>"
                : "";
            sb.Append("<tr><td style=\"padding:8px 0;border-bottom:1px solid #eee;\">");
            sb.Append($"<div><strong>{titleText}</strong> <span style=\"color:#0d6efd;\">({m.SimilarityScore:0.#}%)</span></div>");
            sb.Append($"<div style=\"color:#444;\">Giá: <strong>{encode.Encode(priceText)}</strong>{area}{linkHtml}</div>");
            if (!string.IsNullOrWhiteSpace(reasonsText))
            {
                sb.Append($"<div style=\"color:#666;font-size:12px;\">{reasonsText}</div>");
            }
            sb.Append("</td></tr>");
        }
        sb.Append("</table>");
        if (ordered.Count > 10)
        {
            sb.Append($"<p style=\"color:#666;\">...và còn <strong>{ordered.Count - 10}</strong> tin phù hợp khác đang chờ bạn xem.</p>");
        }
        sb.Append($"<p style=\"margin-top:16px;\"><a href=\"{targetHref}\" style=\"display:inline-block;padding:10px 18px;background:#0d6efd;color:#fff;text-decoration:none;border-radius:6px;\">Xem tất cả {ordered.Count} tin phù hợp</a></p>");

        return (await outbox.EnqueueMatchEmailAsync(anchor, user.Email, subject, sb.ToString(), ct)).CreatedNew;
    }

    private async Task<bool> EnqueueSellerDigestEmailAsync(
        TinDang listing,
        List<(MatchResult Match, LeadKhachHangNhuCau Lead)> items,
        CancellationToken ct)
    {
        if (items.Count == 0) return false;

        var ordered = items.OrderByDescending(x => x.Match.SimilarityScore).ToList();
        var anchor = ordered[0].Match;

        try
        {
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = anchor.RecipientUserId,
                TieuDe = $"Có {ordered.Count} khách mua khớp tin #{listing.MaTin}",
                NoiDung = $"Tin \"{listing.TieuDe}\" vừa có {ordered.Count} nhu cầu tìm mua phù hợp (cao nhất {anchor.SimilarityScore:0.#}%).",
                LoaiThongBao = "NHU_CAU",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
            await db.SaveChangesAsync(ct);
        }
        catch { }

        if (!listing.ReceiveDemandNotifications) return false;
        var user = await db.NguoiDungs.AsNoTracking().SingleAsync(x => x.MaNguoiDung == anchor.RecipientUserId, ct);
        if (!user.EmailNotificationsEnabled || string.IsNullOrWhiteSpace(user.Email))
        {
            return false;
        }

        if (ordered.Count == 1)
        {
            var singleTitle = "Có nhu cầu mua phù hợp với tin của bạn";
            var singleBody = BuildSingleMatchHtml(anchor, singleTitle);
            return (await outbox.EnqueueMatchEmailAsync(anchor, user.Email, singleTitle, singleBody, ct)).CreatedNew;
        }

        var encode = HtmlEncoder.Default;
        var baseUrl = configuration["PublicBaseUrl"]?.TrimEnd('/') ?? "";
        var targetHref = encode.Encode(baseUrl + anchor.TargetUrl);
        var subject = $"[Nhà Tốt] Có {ordered.Count} khách hàng đang cần mua phù hợp với tin \"{listing.TieuDe}\"";
        var sb = new System.Text.StringBuilder();
        sb.Append($"<p>Xin chào <strong>{encode.Encode(user.HoTen ?? "Quý khách")}</strong>,</p>");
        sb.Append($"<p>Hệ thống vừa tìm thấy <strong>{ordered.Count}</strong> nhu cầu mua phù hợp với tin đăng <strong>{encode.Encode(listing.TieuDe ?? "")}</strong>:</p>");
        sb.Append("<table style=\"border-collapse:collapse;width:100%;font-size:14px;\">");
        foreach (var (m, lead) in ordered.Take(10))
        {
            var budget = FormatLeadBudget(lead);
            var snippet = lead.NoiDungNhuCau ?? "";
            if (snippet.Length > 140) snippet = snippet[..140] + "...";
            var contact = lead.AllowContactShare && !string.IsNullOrWhiteSpace(lead.SoDienThoai)
                ? $" &middot; SĐT/Zalo: <strong>{encode.Encode(lead.SoDienThoai)}</strong>"
                : "";
            var linkHtml = CrawlSuggestionService.TryNormalizeHttpUrl(m.SourceUrl, out var extUrl, out _)
                ? $" &middot; <a href=\"{encode.Encode(extUrl)}\">Xem bài gốc</a>"
                : "";
            sb.Append("<tr><td style=\"padding:8px 0;border-bottom:1px solid #eee;\">");
            sb.Append($"<div><strong>{encode.Encode(lead.TenKhachHang ?? "Khách hàng")}</strong> <span style=\"color:#198754;\">(Phù hợp {m.SimilarityScore:0.#}%)</span></div>");
            sb.Append($"<div style=\"color:#444;\">Ngân sách: <strong>{encode.Encode(budget)}</strong>{contact}{linkHtml}</div>");
            if (!string.IsNullOrWhiteSpace(snippet))
            {
                sb.Append($"<div style=\"color:#666;font-size:12px;\">{encode.Encode(snippet)}</div>");
            }
            sb.Append("</td></tr>");
        }
        sb.Append("</table>");
        if (ordered.Count > 10)
        {
            sb.Append($"<p style=\"color:#666;\">...và còn <strong>{ordered.Count - 10}</strong> khách hàng phù hợp khác.</p>");
        }
        sb.Append($"<p style=\"margin-top:16px;\"><a href=\"{targetHref}\" style=\"display:inline-block;padding:10px 18px;background:#198754;color:#fff;text-decoration:none;border-radius:6px;\">Xem danh sách nhu cầu của tin đăng</a></p>");

        return (await outbox.EnqueueMatchEmailAsync(anchor, user.Email, subject, sb.ToString(), ct)).CreatedNew;
    }

    private static string FormatLeadBudget(LeadKhachHangNhuCau lead)
    {
        if (lead.NganSachMinVnd is > 0 && lead.NganSachMaxVnd is > 0)
        {
            return $"{RealEstateTextExtractor.FormatVndReadable(lead.NganSachMinVnd.Value)} - {RealEstateTextExtractor.FormatVndReadable(lead.NganSachMaxVnd.Value)}";
        }
        if (lead.NganSachMaxVnd is > 0)
        {
            return $"Đến {RealEstateTextExtractor.FormatVndReadable(lead.NganSachMaxVnd.Value)}";
        }
        if (lead.NganSachMinVnd is > 0)
        {
            return $"Từ {RealEstateTextExtractor.FormatVndReadable(lead.NganSachMinVnd.Value)}";
        }
        return "Thỏa thuận";
    }

    private string BuildSingleMatchHtml(MatchResult match, string title)
    {
        var baseUrl = configuration["PublicBaseUrl"]?.TrimEnd('/') ?? "";
        var encode = HtmlEncoder.Default;
        var targetHref = encode.Encode(baseUrl + match.TargetUrl);
        var reasonsText = encode.Encode(match.MatchReasons ?? "");
        if (match.RecipientType == "BUYER")
        {
            var priceText = match.MatchedPriceVnd is > 0
                ? RealEstateTextExtractor.FormatVndReadable(match.MatchedPriceVnd.Value)
                : "Liên hệ";
            return $"<p><strong>{encode.Encode(title)}</strong></p>" +
                   $"<p>Giá: <strong>{encode.Encode(priceText)}</strong> &middot; Độ tương đồng: {match.SimilarityScore:0.#}%</p>" +
                   $"<p>Lý do khớp: {reasonsText}</p>" +
                   $"<p><a href=\"{targetHref}\">Xem kết quả phù hợp</a></p>";
        }

        return $"<p><strong>{encode.Encode(title)}</strong></p>" +
               $"<p>Độ phù hợp: <strong>{match.SimilarityScore:0.#}%</strong></p>" +
               $"<p>Lý do khớp: {reasonsText}</p>" +
               $"<p><a href=\"{targetHref}\">Xem danh sách nhu cầu của tin đăng</a></p>";
    }

    private async Task<bool> SaveAsync(MatchResult match, bool optedIn, string title, CancellationToken ct)
    {
        if (!await PersistMatchOnlyAsync(match, ct))
        {
            return false;
        }

        try
        {
            bool isBuyer = string.Equals(match.RecipientType, "BUYER", StringComparison.OrdinalIgnoreCase);
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = match.RecipientUserId,
                TieuDe = isBuyer
                    ? "Bẫy Giá phát hiện tin BĐS phù hợp mới"
                    : $"Có khách cần mua khớp tin #{match.ListingId}",
                NoiDung = isBuyer
                    ? $"Mục tiêu #{match.TargetId}: {title} (tương đồng {match.SimilarityScore:0.#}%)."
                    : $"Tin #{match.ListingId}: {title} (độ phù hợp {match.SimilarityScore:0.#}%).",
                LoaiThongBao = isBuyer ? "BAY_GIA" : "NHU_CAU",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
            await db.SaveChangesAsync(ct);
        }
        catch { }

        var user = await db.NguoiDungs.AsNoTracking().SingleAsync(x => x.MaNguoiDung == match.RecipientUserId, ct);
        if (!optedIn || !user.EmailNotificationsEnabled || string.IsNullOrWhiteSpace(user.Email))
        {
            return false;
        }

        var body = BuildSingleMatchHtml(match, title);
        return (await outbox.EnqueueMatchEmailAsync(match, user.Email, title, body, ct)).CreatedNew;
    }
}
