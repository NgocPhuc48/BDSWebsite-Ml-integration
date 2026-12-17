using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Controllers;

[Authorize(Roles = "Broker,Consultant,Admin")]
public sealed class SaleRadarController(
    NhaTotDbContext db,
    SubscriptionService subscription,
    ISaleRadarService saleRadar,
    IMultiSourcePlaywrightCrawler crawler,
    ValuationTrainingService valuation,
    SaleDealUnlockService dealUnlock) : Controller
{
    private const int PageSize = 15;
    private static readonly object _geoCacheLock = new();
    private static (
        IReadOnlyList<string> Provinces,
        IReadOnlyList<WardCandidate> Wards,
        Dictionary<string, (int WardId, int DistrictId, int ProvinceId)> WardGeoByKey,
        Dictionary<string, (int DistrictId, int ProvinceId)> DistrictGeoByKey,
        Dictionary<string, int> ProvinceIdByKey,
        DateTime LoadedAtUtc)? _geoCache;

    private static readonly object _benchCacheLock = new();
    private static (SalerValuationBenchmark Benchmark, DateTime LoadedAtUtc)? _benchCache;

    private async Task<(
        IReadOnlyList<string> Provinces,
        IReadOnlyList<WardCandidate> Wards,
        Dictionary<string, (int WardId, int DistrictId, int ProvinceId)> WardGeoByKey,
        Dictionary<string, (int DistrictId, int ProvinceId)> DistrictGeoByKey,
        Dictionary<string, int> ProvinceIdByKey)> GetGeoCatalogFullAsync(CancellationToken ct)
    {
        lock (_geoCacheLock)
        {
            if (_geoCache is { } cached && DateTime.UtcNow - cached.LoadedAtUtc < TimeSpan.FromMinutes(15))
                return (cached.Provinces, cached.Wards, cached.WardGeoByKey, cached.DistrictGeoByKey, cached.ProvinceIdByKey);
        }

        var provinceRows = await db.TinhThanhs
            .AsNoTracking()
            .Where(t => t.TenTinh != null)
            .Select(t => new { t.MaTinh, Name = t.TenTinh! })
            .ToListAsync(ct);

        var districtRows = await db.QuanHuyens
            .AsNoTracking()
            .Where(q => q.TenQuanHuyen != null && q.MaTinh.HasValue)
            .Select(q => new { q.MaQuanHuyen, Name = q.TenQuanHuyen!, ProvinceId = q.MaTinh!.Value })
            .ToListAsync(ct);

        var wardRows = await db.PhuongXas
            .AsNoTracking()
            .Include(w => w.MaQuanHuyenNavigation)
                .ThenInclude(q => q!.MaTinhNavigation)
            .Where(w => w.TenPhuongXa != null)
            .Select(w => new
            {
                w.MaPhuongXa,
                Name = w.TenPhuongXa!,
                DistrictId = w.MaQuanHuyen ?? 0,
                DistrictName = w.MaQuanHuyenNavigation != null ? w.MaQuanHuyenNavigation.TenQuanHuyen : null,
                ProvinceId = w.MaQuanHuyenNavigation != null ? (w.MaQuanHuyenNavigation.MaTinh ?? 0) : 0,
                ProvinceName = w.MaQuanHuyenNavigation != null && w.MaQuanHuyenNavigation.MaTinhNavigation != null
                    ? w.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh
                    : null
            })
            .ToListAsync(ct);

        var provinces = provinceRows.Select(p => p.Name).ToList();
        var wards = wardRows.Select(w => new WardCandidate(w.Name, w.ProvinceName, w.DistrictName)).ToList();

        var provByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in provinceRows)
        {
            var pk = StripProv(SalerDealMatcher.NormalizeKey(p.Name));
            if (!string.IsNullOrEmpty(pk))
                provByKey.TryAdd(pk, p.MaTinh);
        }

        var distByKey = new Dictionary<string, (int DistrictId, int ProvinceId)>(StringComparer.Ordinal);
        foreach (var d in districtRows)
        {
            var dk = StripDist(SalerDealMatcher.NormalizeKey(d.Name));
            if (!string.IsNullOrEmpty(dk))
                distByKey.TryAdd(dk, (d.MaQuanHuyen, d.ProvinceId));
        }

        var wardByKey = new Dictionary<string, (int WardId, int DistrictId, int ProvinceId)>(StringComparer.Ordinal);
        foreach (var w in wardRows)
        {
            var wk = StripWard(SalerDealMatcher.NormalizeKey(w.Name));
            var pk = StripProv(SalerDealMatcher.NormalizeKey(w.ProvinceName));
            if (string.IsNullOrEmpty(wk)) continue;
            if (!string.IsNullOrEmpty(pk))
                wardByKey.TryAdd($"{wk}|{pk}", (w.MaPhuongXa, w.DistrictId, w.ProvinceId));
            wardByKey.TryAdd(wk, (w.MaPhuongXa, w.DistrictId, w.ProvinceId));
        }

        lock (_geoCacheLock)
        {
            _geoCache = (provinces, wards, wardByKey, distByKey, provByKey, DateTime.UtcNow);
        }
        return (provinces, wards, wardByKey, distByKey, provByKey);
    }

    private async Task<SalerValuationBenchmark> GetValuationBenchmarkAsync(CancellationToken ct)
    {
        lock (_benchCacheLock)
        {
            if (_benchCache is { } cached && DateTime.UtcNow - cached.LoadedAtUtc < TimeSpan.FromMinutes(15))
                return cached.Benchmark;
        }

        var activeRow = await db.PhienBanMoHinhs
            .AsNoTracking()
            .Where(x => x.TenMoHinh == ValuationTrainingService.ModelName && x.TrangThai == "ACTIVE")
            .OrderByDescending(x => x.NgayHuanLuyen)
            .FirstOrDefaultAsync(ct);

        var activeModel = activeRow != null ? await valuation.LoadAsync(activeRow) : null;
        var typeRows = await db.LoaiBds.AsNoTracking()
            .Where(l => l.TrangThai == true && l.TenLoaiBds != null)
            .Select(l => new { l.MaLoaiBds, Name = l.TenLoaiBds! })
            .ToListAsync(ct);

        var typeGroupById = new Dictionary<int, string>();
        var stdIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in typeRows)
        {
            var g = SalerDealMatcher.NormalizePropertyTypeGroup(t.Name);
            if (!string.IsNullOrEmpty(g))
            {
                typeGroupById[t.MaLoaiBds] = g;
                stdIds.TryAdd(g, t.MaLoaiBds);
            }
        }

        var distToProv = await db.QuanHuyens.AsNoTracking()
            .Where(q => q.MaTinh.HasValue)
            .ToDictionaryAsync(q => q.MaQuanHuyen, q => q.MaTinh!.Value, ct);

        var samples = await valuation.DataAsync();
        var wardBuckets = new Dictionary<(int WardId, string TypeGroup), List<double>>();
        var distBuckets = new Dictionary<(int DistrictId, string TypeGroup), List<double>>();
        var provBuckets = new Dictionary<(int ProvinceId, string TypeGroup), List<double>>();

        foreach (var s in samples)
        {
            if (s.Area <= 5 || s.Price <= 0) continue;
            var perM2 = s.Price / s.Area;
            if (perM2 < 100_000 || perM2 > 500_000_000) continue;
            if (!typeGroupById.TryGetValue(s.Type, out var tg)) tg = "DAT";

            if (s.Ward > 0)
            {
                if (!wardBuckets.TryGetValue((s.Ward, tg), out var wl)) wardBuckets[(s.Ward, tg)] = wl = new List<double>();
                wl.Add(perM2);
            }
            if (s.District > 0)
            {
                if (!distBuckets.TryGetValue((s.District, tg), out var dl)) distBuckets[(s.District, tg)] = dl = new List<double>();
                dl.Add(perM2);
                if (distToProv.TryGetValue(s.District, out var pid))
                {
                    if (!provBuckets.TryGetValue((pid, tg), out var pl)) provBuckets[(pid, tg)] = pl = new List<double>();
                    pl.Add(perM2);
                }
            }
        }

        var wardMed = new Dictionary<(int, string), decimal>();
        foreach (var kv in wardBuckets.Where(k => k.Value.Count >= 3))
            wardMed[kv.Key] = (decimal)Math.Round(ValuationRegression.Median(kv.Value.Order().ToArray()));

        var distMed = new Dictionary<(int, string), decimal>();
        foreach (var kv in distBuckets.Where(k => k.Value.Count >= 3))
            distMed[kv.Key] = (decimal)Math.Round(ValuationRegression.Median(kv.Value.Order().ToArray()));

        var provMed = new Dictionary<(int, string), decimal>();
        foreach (var kv in provBuckets.Where(k => k.Value.Count >= 5))
            provMed[kv.Key] = (decimal)Math.Round(ValuationRegression.Median(kv.Value.Order().ToArray()));

        var bench = new SalerValuationBenchmark
        {
            ActiveModel = activeModel,
            WardMedianPerM2 = wardMed,
            DistrictMedianPerM2 = distMed,
            ProvinceMedianPerM2 = provMed,
            StandardTypeIds = stdIds
        };

        lock (_benchCacheLock)
        {
            _benchCache = (bench, DateTime.UtcNow);
        }
        return bench;
    }

    private static string StripProv(string text)
    {
        if (text.StartsWith("tinh ", StringComparison.Ordinal)) return text[5..].Trim();
        if (text.StartsWith("thanh pho ", StringComparison.Ordinal)) return text[10..].Trim();
        return text;
    }

    private static string StripDist(string text)
    {
        if (text.StartsWith("quan ", StringComparison.Ordinal)) return text[5..].Trim();
        if (text.StartsWith("huyen ", StringComparison.Ordinal)) return text[6..].Trim();
        if (text.StartsWith("thi xa ", StringComparison.Ordinal)) return text[7..].Trim();
        if (text.StartsWith("thanh pho ", StringComparison.Ordinal)) return text[10..].Trim();
        return text;
    }

    private static string StripWard(string text)
    {
        if (text.StartsWith("phuong ", StringComparison.Ordinal)) return text[7..].Trim();
        if (text.StartsWith("xa ", StringComparison.Ordinal)) return text[3..].Trim();
        if (text.StartsWith("thi tran ", StringComparison.Ordinal)) return text[9..].Trim();
        return text;
    }

    private static void ResolveGeoIds(
        SalerSellerOfferDto offer,
        Dictionary<string, (int WardId, int DistrictId, int ProvinceId)> wardByKey,
        Dictionary<string, (int DistrictId, int ProvinceId)> distByKey,
        Dictionary<string, int> provByKey)
    {
        if (!offer.WardId.HasValue && !string.IsNullOrWhiteSpace(offer.Ward))
        {
            var wk = StripWard(SalerDealMatcher.NormalizeKey(offer.Ward));
            var pk = StripProv(SalerDealMatcher.NormalizeKey(offer.Province));
            if ((!string.IsNullOrEmpty(pk) && wardByKey.TryGetValue($"{wk}|{pk}", out var hit))
                || wardByKey.TryGetValue(wk, out hit))
            {
                offer.WardId = hit.WardId;
                offer.DistrictId ??= hit.DistrictId;
                offer.ProvinceId ??= hit.ProvinceId;
            }
        }
        if (!offer.DistrictId.HasValue && !string.IsNullOrWhiteSpace(offer.District))
        {
            var dk = StripDist(SalerDealMatcher.NormalizeKey(offer.District));
            if (distByKey.TryGetValue(dk, out var dHit))
            {
                offer.DistrictId = dHit.DistrictId;
                offer.ProvinceId ??= dHit.ProvinceId;
            }
        }
        if (!offer.ProvinceId.HasValue && !string.IsNullOrWhiteSpace(offer.Province))
        {
            var pk = StripProv(SalerDealMatcher.NormalizeKey(offer.Province));
            if (provByKey.TryGetValue(pk, out var pHit))
                offer.ProvinceId = pHit;
        }
    }

    private long GetCurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(raw, out var id) ? id : 0;
    }

    private async Task<List<SalerBuyerDemandDto>> LoadBuyerDemandsPoolAsync(
        long userId,
        IReadOnlyList<string> provinces,
        IReadOnlyList<WardCandidate> wards,
        CancellationToken ct,
        bool expandedForSearch = false)
    {
        var commentTake = expandedForSearch ? 300 : 120;
        var demandTake = expandedForSearch ? 220 : 80;
        var crawlFreshnessCutoffUtc = DateTime.UtcNow.AddDays(-180);

        var commentLeads = await db.SocialCommentLeads
            .AsNoTracking()
            .Include(l => l.ChannelNavigation)
            .Where(l => l.OwnerUserId == userId && l.CreatedAtUtc >= crawlFreshnessCutoffUtc)
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.IntentScore)
            .Take(commentTake)
            .ToListAsync(ct);

        var demandIds = await db.DuLieuThuThaps
            .AsNoTracking()
            .Where(d => d.TrangThaiXuLy != "REJECTED"
                && (d.LoaiNoiDungDaDuyet == "DEMAND" || d.LoaiNoiDungDaDuyet == "NOISE")
                && (d.NgayDangNguon ?? d.NgayThuThap) >= crawlFreshnessCutoffUtc
                && (d.MaNguonNavigation == null || d.MaNguonNavigation.TenNguon == null || !d.MaNguonNavigation.TenNguon.Contains("HuggingFace")))
            .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
            .ThenByDescending(d => d.NgayThuThap)
            .ThenByDescending(d => d.MaDuLieu)
            .Select(d => d.MaDuLieu)
            .Take(demandTake)
            .ToListAsync(ct);

        var demandPosts = demandIds.Count == 0
            ? new List<DuLieuThuThap>()
            : (await db.DuLieuThuThaps
                .AsNoTracking()
                .Where(d => demandIds.Contains(d.MaDuLieu))
                .Select(d => new DuLieuThuThap
                {
                    MaDuLieu = d.MaDuLieu,
                    TieuDe = d.TieuDe,
                    NoiDungGoc = d.NoiDungGoc,
                    Urltin = d.Urltin,
                    GiaRaoVnd = d.GiaRaoVnd,
                    GiaMinVnd = d.GiaMinVnd,
                    GiaMaxVnd = d.GiaMaxVnd,
                    DienTich = d.DienTich,
                    TinhNguon = d.TinhNguon,
                    PhuongXaNguon = d.PhuongXaNguon,
                    LoaiBdsnguon = d.LoaiBdsnguon,
                    MaLoaiBdsDaDuyet = d.MaLoaiBdsDaDuyet,
                    MaPhuongXaDaDuyet = d.MaPhuongXaDaDuyet,
                    LoaiGiaoDichDaDuyet = d.LoaiGiaoDichDaDuyet,
                    LoaiNoiDungDaDuyet = d.LoaiNoiDungDaDuyet,
                    NgayDangNguon = d.NgayDangNguon,
                    NgayThuThap = d.NgayThuThap,
                    TrangThaiXuLy = d.TrangThaiXuLy,
                    MaNguonNavigation = d.MaNguonNavigation != null
                        ? new NguonDuLieu { TenNguon = d.MaNguonNavigation.TenNguon }
                        : null
                })
                .ToListAsync(ct))
                .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
                .ThenByDescending(d => d.NgayThuThap)
                .ThenByDescending(d => d.MaDuLieu)
                .ToList();

        var demandIdSet = demandPosts.Select(d => d.MaDuLieu).ToHashSet();
        var claimedDemandsById = new Dictionary<long, SocialCommentLead>();
        foreach (var lead in commentLeads)
        {
            if (string.Equals(lead.CaptureMethod, "DEMAND_POST", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(lead.DedupeHash)
                && lead.DedupeHash.StartsWith("DEMAND_POST:", StringComparison.Ordinal)
                && long.TryParse(lead.DedupeHash.AsSpan("DEMAND_POST:".Length), out var demandDataId)
                && demandIdSet.Contains(demandDataId))
            {
                claimedDemandsById.TryAdd(demandDataId, lead);
            }
        }

        var utcNow = DateTime.UtcNow;
        var buyers = new List<SalerBuyerDemandDto>(commentLeads.Count + demandPosts.Count);
        foreach (var lead in commentLeads)
        {
            if (string.Equals(lead.CaptureMethod, "DEMAND_POST", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(lead.DedupeHash)
                && lead.DedupeHash.StartsWith("DEMAND_POST:", StringComparison.Ordinal)
                && long.TryParse(lead.DedupeHash.AsSpan("DEMAND_POST:".Length), out var claimedId)
                && claimedDemandsById.ContainsKey(claimedId))
            {
                continue;
            }
            var buyer = SalerDealMatcher.BuildBuyerFromComment(lead, provinces, wards);
            var (isNoise, reason) = SalerDealMatcher.EvaluateBuyerNoise(buyer);
            buyer.IsNoise = isNoise;
            buyer.NoiseReason = reason;
            SalerDealMatcher.ApplyCrmPipelineMetrics(buyer, utcNow);
            buyers.Add(buyer);
        }
        foreach (var row in demandPosts)
        {
            var isStoredNoise = string.Equals(row.LoaiNoiDungDaDuyet, "NOISE", StringComparison.OrdinalIgnoreCase);
            var buyer = SalerDealMatcher.BuildBuyerFromDemandPost(row, provinces, wards);
            if (claimedDemandsById.TryGetValue(row.MaDuLieu, out var crmLead))
            {
                buyer.LeadId = crmLead.Id;
                buyer.Status = string.IsNullOrWhiteSpace(crmLead.Status) ? "NEW" : crmLead.Status.Trim().ToUpperInvariant();
                buyer.Notes = crmLead.Notes;
                buyer.ViewingAtUtc = crmLead.ViewingAtUtc;
                buyer.CommissionPercent = crmLead.CommissionPercent;
                buyer.EstimatedDealValueVnd = crmLead.EstimatedDealValueVnd;
                buyer.LastContactedAtUtc = crmLead.LastContactedAtUtc;
            }
            var (isNoise, reason) = SalerDealMatcher.EvaluateBuyerNoise(buyer);
            if (isStoredNoise)
            {
                buyer.IsNoise = true;
                buyer.NoiseReason = reason ?? "Phân loại tự động: Nhiễu / gán nhãn khác — bật Hiện nhiễu để kiểm tra";
            }
            else
            {
                buyer.IsNoise = isNoise;
                buyer.NoiseReason = reason;
            }
            SalerDealMatcher.ApplyCrmPipelineMetrics(buyer, utcNow);
            buyers.Add(buyer);
        }
        return SalerDealMatcher.DeduplicateBuyers(buyers);
    }

    private async Task<(IReadOnlyList<string> Provinces, IReadOnlyList<WardCandidate> Wards, List<SalerBuyerDemandDto> Buyers, List<SalerSellerOfferDto> Offers, List<SalerDealPairDto> Deals, Dictionary<string, string?> RawOfferContents)> LoadSalerWorkspaceDataAsync(
        long userId,
        CancellationToken ct,
        bool expandedForSearch = false,
        bool includeNoiseInDeals = false)
    {
        var (provinces, wards, wardByKey, distByKey, provByKey) = await GetGeoCatalogFullAsync(ct);
        var benchmark = await GetValuationBenchmarkAsync(ct);
        var buyers = await LoadBuyerDemandsPoolAsync(userId, provinces, wards, ct, expandedForSearch);

        var listingTake = expandedForSearch ? 400 : 120;
        var offerTake = expandedForSearch ? 600 : 400;

        var now = DateTime.UtcNow;
        var freshnessCutoffUtc = now.AddDays(-180);
        var listingFreshnessCutoffLocal = DateTime.Now.AddDays(-180);
        var approvedListings = await db.TinDangs
            .AsNoTracking()
            .Where(t => t.TrangThai == "APPROVED"
                && t.ClosedAtUtc == null
                && (!t.NgayDang.HasValue || t.NgayDang >= listingFreshnessCutoffLocal)
                && (!t.NgayHetHan.HasValue || t.NgayHetHan > now))
            .OrderByDescending(t => t.NgayDang)
            .ThenByDescending(t => t.MaTin)
            .Take(listingTake)
            .Select(t => new TinDang
            {
                MaTin = t.MaTin,
                TieuDe = t.TieuDe,
                GiaRaoVnd = t.GiaRaoVnd,
                LoaiGiaoDich = t.LoaiGiaoDich,
                NgayDang = t.NgayDang,
                MaBdsNavigation = t.MaBdsNavigation == null ? null : new BatDongSan
                {
                    MaLoaiBds = t.MaBdsNavigation.MaLoaiBds,
                    MaPhuongXa = t.MaBdsNavigation.MaPhuongXa,
                    DienTichDat = t.MaBdsNavigation.DienTichDat,
                    DienTichSuDung = t.MaBdsNavigation.DienTichSuDung,
                    MaLoaiBdsNavigation = t.MaBdsNavigation.MaLoaiBdsNavigation == null ? null : new LoaiBd
                    {
                        MaLoaiBds = t.MaBdsNavigation.MaLoaiBdsNavigation.MaLoaiBds,
                        TenLoaiBds = t.MaBdsNavigation.MaLoaiBdsNavigation.TenLoaiBds
                    },
                    MaPhuongXaNavigation = t.MaBdsNavigation.MaPhuongXaNavigation == null ? null : new PhuongXa
                    {
                        MaPhuongXa = t.MaBdsNavigation.MaPhuongXaNavigation.MaPhuongXa,
                        MaQuanHuyen = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyen,
                        TenPhuongXa = t.MaBdsNavigation.MaPhuongXaNavigation.TenPhuongXa,
                        MaQuanHuyenNavigation = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation == null ? null : new QuanHuyen
                        {
                            MaQuanHuyen = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaQuanHuyen,
                            MaTinh = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinh,
                            TenQuanHuyen = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.TenQuanHuyen,
                            MaTinhNavigation = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinhNavigation == null ? null : new TinhThanh
                            {
                                MaTinh = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinhNavigation.MaTinh,
                                TenTinh = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh
                            }
                        }
                    }
                },
                MaNguoiDangNavigation = t.MaNguoiDangNavigation == null ? null : new NguoiDung
                {
                    HoTen = t.MaNguoiDangNavigation.HoTen,
                    SoDienThoai = t.MaNguoiDangNavigation.SoDienThoai
                }
            })
            .ToListAsync(ct);

        var offerIds = await db.DuLieuThuThaps
            .AsNoTracking()
            .Where(d => d.TrangThaiXuLy != "REJECTED"
                && (d.LoaiNoiDungDaDuyet == "OFFER" || d.LoaiNoiDungDaDuyet == "NOISE" || string.IsNullOrEmpty(d.LoaiNoiDungDaDuyet))
                && (d.NgayDangNguon ?? d.NgayThuThap) >= freshnessCutoffUtc
                && (d.MaNguonNavigation == null || d.MaNguonNavigation.TenNguon == null || !d.MaNguonNavigation.TenNguon.Contains("HuggingFace")))
            .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
            .ThenByDescending(d => d.NgayThuThap)
            .ThenByDescending(d => d.MaDuLieu)
            .Select(d => d.MaDuLieu)
            .Take(offerTake)
            .ToListAsync(ct);

        var crawledOffers = offerIds.Count == 0
            ? new List<DuLieuThuThap>()
            : (await db.DuLieuThuThaps
                .AsNoTracking()
                .Where(d => offerIds.Contains(d.MaDuLieu))
                .Select(d => new DuLieuThuThap
                {
                    MaDuLieu = d.MaDuLieu,
                    TieuDe = d.TieuDe,
                    NoiDungGoc = d.NoiDungGoc,
                    Urltin = d.Urltin,
                    GiaRaoVnd = d.GiaRaoVnd,
                    GiaMinVnd = d.GiaMinVnd,
                    GiaMaxVnd = d.GiaMaxVnd,
                    DienTich = d.DienTich,
                    TinhNguon = d.TinhNguon,
                    PhuongXaNguon = d.PhuongXaNguon,
                    LoaiBdsnguon = d.LoaiBdsnguon,
                    MaLoaiBdsDaDuyet = d.MaLoaiBdsDaDuyet,
                    MaPhuongXaDaDuyet = d.MaPhuongXaDaDuyet,
                    LoaiGiaoDichDaDuyet = d.LoaiGiaoDichDaDuyet,
                    LoaiNoiDungDaDuyet = d.LoaiNoiDungDaDuyet,
                    NgayDangNguon = d.NgayDangNguon,
                    NgayThuThap = d.NgayThuThap,
                    TrangThaiXuLy = d.TrangThaiXuLy,
                    MaNguonNavigation = d.MaNguonNavigation != null
                        ? new NguonDuLieu { TenNguon = d.MaNguonNavigation.TenNguon }
                        : null
                })
                .ToListAsync(ct))
                .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
                .ThenByDescending(d => d.NgayThuThap)
                .ThenByDescending(d => d.MaDuLieu)
                .ToList();

        var offers = new List<SalerSellerOfferDto>(approvedListings.Count + crawledOffers.Count);
        var rawContentsByKey = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var listing in approvedListings)
        {
            var offer = SalerDealMatcher.BuildOfferFromListing(listing);
            SalerDealMatcher.ApplyAiValuationBenchmark(offer, benchmark);
            offers.Add(offer);
        }
        foreach (var row in crawledOffers)
        {
            var isStoredNoise = string.Equals(row.LoaiNoiDungDaDuyet, "NOISE", StringComparison.OrdinalIgnoreCase);
            var offer = SalerDealMatcher.BuildOfferFromCrawledPost(row, provinces, wards);
            offer.WardId ??= row.MaPhuongXaDaDuyet;
            offer.PropertyTypeId ??= row.MaLoaiBdsDaDuyet;
            var (isNoise, reason) = SalerDealMatcher.EvaluateOfferNoise(offer, row.NoiDungGoc, row.TrangThaiXuLy);
            if (isStoredNoise)
            {
                offer.IsNoise = true;
                offer.NoiseReason = reason ?? "Phân loại tự động: Nhiễu / gán nhãn khác — bật Hiện nhiễu để kiểm tra";
            }
            else
            {
                offer.IsNoise = isNoise;
                offer.NoiseReason = reason;
            }
            rawContentsByKey[offer.OfferKey] = row.NoiDungGoc;
            ResolveGeoIds(offer, wardByKey, distByKey, provByKey);
            if (!offer.IsNoise)
            {
                SalerDealMatcher.ApplyAiValuationBenchmark(offer, benchmark);
            }
            offers.Add(offer);
        }
        SalerDealMatcher.AnalyzeOfferOwnershipAndDuplicates(offers, rawContentsByKey);

        var activeBuyers = buyers
            .Where(b => (includeNoiseInDeals || !b.IsNoise) && !string.Equals(b.Status, "IGNORED", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var cleanUniqueOffers = offers
            .Where(o => (includeNoiseInDeals || !o.IsNoise) && !o.IsDuplicateOffer)
            .ToList();
        var deals = SalerDealMatcher.MatchDeals(activeBuyers, cleanUniqueOffers, minScore: 55, maxOffersPerBuyer: 3);
        return (provinces, wards, buyers, offers, deals, rawContentsByKey);
    }

    public static string NormalizeProvinceFilter(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().ToUpperInvariant();
        if (trimmed is "NGHE_AN" or "HA_TINH")
            return trimmed;
        var norm = SalerDealMatcher.NormalizeKey(raw);
        if (norm.Contains("ha tinh", StringComparison.Ordinal))
            return "HA_TINH";
        if (norm.Contains("nghe an", StringComparison.Ordinal))
            return "NGHE_AN";
        return "ALL";
    }

    public static string NormalizeOfferSourceFilter(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "ALL")
            return "ALL";

        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "WEB", "EXTERNAL", "NHATOT", "BATDONGSAN", "FACEBOOK", "TIKTOK"
        };
        var parts = trimmed
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(allowed.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return parts.Length == 0 ? "ALL" : string.Join(",", parts);
    }

    public static string ResolveOfferPlatformCode(SalerSellerOfferDto o)
    {
        if (o.ListingId.HasValue)
            return "WEB";
        var src = $"{o.SourceLabel} {o.ListingUrl}";
        if (src.Contains("nhatot", StringComparison.OrdinalIgnoreCase))
            return "NHATOT";
        if (src.Contains("batdongsan.com", StringComparison.OrdinalIgnoreCase)
            || o.SourceLabel.Contains("Batdongsan", StringComparison.OrdinalIgnoreCase))
            return "BATDONGSAN";
        if (src.Contains("tiktok", StringComparison.OrdinalIgnoreCase))
            return "TIKTOK";
        if (src.Contains("facebook", StringComparison.OrdinalIgnoreCase))
            return "FACEBOOK";
        return "EXTERNAL";
    }

    public static string ResolveBuyerPlatformCode(SalerBuyerDemandDto b)
    {
        if (b.ChannelId.HasValue)
            return "FACEBOOK";
        var src = $"{b.SourceBadge} {b.OriginalPostUrl} {b.FacebookProfileUrl}";
        if (src.Contains("nhatot", StringComparison.OrdinalIgnoreCase))
            return "NHATOT";
        if (src.Contains("batdongsan.com", StringComparison.OrdinalIgnoreCase)
            || b.SourceBadge.Contains("Batdongsan", StringComparison.OrdinalIgnoreCase))
            return "BATDONGSAN";
        if (src.Contains("tiktok", StringComparison.OrdinalIgnoreCase))
            return "TIKTOK";
        if (src.Contains("facebook", StringComparison.OrdinalIgnoreCase) || b.LeadId.HasValue)
            return "FACEBOOK";
        return "WEB";
    }

    public static bool MatchesSourceFilterSet(string normalizedSourceFilter, string platformCode, bool isExternalRecord)
    {
        if (string.IsNullOrEmpty(normalizedSourceFilter) || normalizedSourceFilter == "ALL")
            return true;
        var set = normalizedSourceFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var item in set)
        {
            if (item == "EXTERNAL" && isExternalRecord)
                return true;
            if (string.Equals(item, platformCode, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool MatchesProvinceCode(
        string normalizedProvinceFilter,
        string? province,
        string? district,
        string? ward,
        string? extraText = null)
    {
        if (string.IsNullOrEmpty(normalizedProvinceFilter) || normalizedProvinceFilter == "ALL")
            return true;

        var provNorm = SalerDealMatcher.NormalizeKey(province);
        if (!string.IsNullOrEmpty(provNorm))
        {
            return normalizedProvinceFilter == "HA_TINH"
                ? provNorm.Contains("ha tinh", StringComparison.Ordinal)
                : provNorm.Contains("nghe an", StringComparison.Ordinal);
        }

        var locNorm = SalerDealMatcher.NormalizeKey($"{district} {ward} {extraText}");
        if (string.IsNullOrEmpty(locNorm))
            return false;

        string[] haTinhMarkers =
        [
            "ha tinh", "ky anh", "hong linh", "nghi xuan", "cam xuyen",
            "thach ha", "can loc", "huong son", "huong khe", "duc tho", "loc ha", "vu quang"
        ];
        if (normalizedProvinceFilter == "HA_TINH")
            return haTinhMarkers.Any(m => locNorm.Contains(m, StringComparison.Ordinal));

        if (haTinhMarkers.Any(m => locNorm.Contains(m, StringComparison.Ordinal)))
            return false;

        string[] ngheAnMarkers =
        [
            "nghe an", "tp vinh", "thanh pho vinh", "cua lo", "hung binh", "ha huy tap", "quan bau",
            "nghi phu", "nghi kim", "nghi lien", "nghi loc", "hung nguyen", "dien chau", "do luong",
            "thai hoa", "quynh luu", "nam dan", "thanh chuong", "yen thanh", "truong thi", "ben thuy",
            "hung dung", "le loi", "le mao", "dong vinh", "vinh tan", "cua nam", "trung do", "doi cung"
        ];
        return ngheAnMarkers.Any(m => locNorm.Contains(m, StringComparison.Ordinal));
    }

    public static bool MatchesTokenizedQuery(string normQuery, string haystackRaw)
    {
        if (string.IsNullOrWhiteSpace(normQuery))
            return true;
        var hay = SalerDealMatcher.NormalizeKey(haystackRaw);
        if (hay.Contains(normQuery, StringComparison.Ordinal))
            return true;
        var tokens = normQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return tokens.Length > 0 && tokens.All(tok => hay.Contains(tok, StringComparison.Ordinal));
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? tab = "deals",
        long? channelId = null,
        string? status = "ALL",
        bool onlyWithPhone = false,
        string? q = null,
        string? province = "ALL",
        string? offerSource = "ALL",
        bool showNoise = false,
        bool onlyBargain = false,
        string? sellerRole = "ALL",
        bool hideDuplicates = true,
        string? crawlMode = "offer",
        long? scanLogId = null,
        int page = 1,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var activeTab = (tab ?? "deals").Trim().ToLowerInvariant();
        if (activeTab is not ("deals" or "buyers" or "offers" or "channels"))
            activeTab = "deals";

        var normalizedStatus = (status ?? "ALL").Trim().ToUpperInvariant();
        if (normalizedStatus is not ("ALL" or "NEW" or "CONTACTED" or "VIEWING" or "CLOSED" or "IGNORED"))
            normalizedStatus = "ALL";

        var normalizedProvince = NormalizeProvinceFilter(province);
        var normalizedOfferSource = NormalizeOfferSourceFilter(offerSource);

        var normalizedSellerRole = (sellerRole ?? "ALL").Trim().ToUpperInvariant();
        if (normalizedSellerRole is not ("ALL" or "OWNER" or "BROKER"))
            normalizedSellerRole = "ALL";

        var normalizedCrawlMode = string.Equals(crawlMode, "demand", StringComparison.OrdinalIgnoreCase) ? "demand" : "offer";

        var cleanQuery = (q ?? string.Empty).Trim();
        var normQuery = SalerDealMatcher.NormalizeKey(cleanQuery);

        var planStatus = await subscription.GetUserPlanStatusAsync(userId);
        var channels = await db.SaleWatchChannels
            .AsNoTracking()
            .Where(c => c.OwnerUserId == userId)
            .OrderByDescending(c => c.IsActive)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);

        var logs = await db.SaleRadarScanLogs
            .AsNoTracking()
            .Include(x => x.ChannelNavigation)
            .Where(x => x.OwnerUserId == userId)
            .OrderByDescending(x => x.Id)
            .Take(10)
            .ToListAsync(ct);

        SaleRadarScanLog? activeScanLog = null;
        if (scanLogId.HasValue && scanLogId.Value > 0)
        {
            activeScanLog = logs.FirstOrDefault(l => l.Id == scanLogId.Value)
                ?? await db.SaleRadarScanLogs
                    .AsNoTracking()
                    .Include(x => x.ChannelNavigation)
                    .FirstOrDefaultAsync(x => x.Id == scanLogId.Value && x.OwnerUserId == userId, ct);
        }

        var expandPool = !string.IsNullOrWhiteSpace(cleanQuery)
            || normalizedProvince != "ALL"
            || normalizedOfferSource != "ALL"
            || channelId.HasValue
            || showNoise;
        var (_, _, allBuyers, allOffers, allDeals, rawOfferContents) = await LoadSalerWorkspaceDataAsync(userId, ct, expandPool, showNoise);

        var matchUnlockFee = await dealUnlock.GetMatchUnlockFeePointsAsync(ct);
        var walletBalance = await dealUnlock.GetUserWalletBalanceAsync(userId, ct);
        var unlockedDeals = await db.SaleDealReferrals
            .AsNoTracking()
            .Where(r => r.BrokerUserId == userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(100)
            .ToListAsync(ct);

        var unlockedByPairKey = unlockedDeals
            .GroupBy(r => r.PairDedupeKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        foreach (var dealPair in allDeals)
        {
            foreach (var mo in dealPair.MatchedOffers)
            {
                var pairKey = SalerDealMatcher.BuildPairDedupeKey(dealPair.Buyer.DemandKey, mo.Offer.OfferKey);
                if (unlockedByPairKey.TryGetValue(pairKey, out var unlocked))
                {
                    mo.IsUnlocked = true;
                    mo.UnlockedReferralId = unlocked.Id;
                    mo.DealCode = unlocked.DealCode;
                    mo.ReferralStatus = unlocked.Status;
                    mo.SellerConfirmed = unlocked.SellerConfirmedAtUtc.HasValue;
                    mo.BuyerConfirmed = unlocked.BuyerConfirmedAtUtc.HasValue;
                }
            }
        }

        var matchCounts = allDeals.ToDictionary(d => d.Buyer.DemandKey, d => d.MatchedOffers.Count, StringComparer.Ordinal);
        var channelLeadCounts = allBuyers
            .Where(b => b.ChannelId.HasValue && (showNoise || !b.IsNoise))
            .GroupBy(b => b.ChannelId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        bool MatchesBuyerFilter(SalerBuyerDemandDto b)
        {
            if (!showNoise && b.IsNoise && normalizedStatus != "IGNORED")
                return false;
            if (channelId.HasValue && channelId.Value > 0 && b.ChannelId != channelId.Value)
                return false;
            if (normalizedStatus != "ALL" && !string.Equals(b.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!MatchesProvinceCode(normalizedProvince, b.Province, b.District, b.Ward, $"{b.SummaryText} {b.PostTitle} {b.ChannelName}"))
                return false;
            if (activeTab == "buyers" && normalizedOfferSource != "ALL")
            {
                var buyerPlatform = ResolveBuyerPlatformCode(b);
                if (!MatchesSourceFilterSet(normalizedOfferSource, buyerPlatform, b.SourceDataId.HasValue || b.LeadId.HasValue))
                    return false;
            }
            if (onlyWithPhone && string.IsNullOrWhiteSpace(b.BuyerPhone))
                return false;
            if (!string.IsNullOrEmpty(normQuery))
            {
                var hayRaw = $"{b.BuyerName} {b.BuyerPhone} {b.SummaryText} {b.PostTitle} {b.Province} {b.District} {b.Ward} {b.PropertyType} {b.ChannelName} {b.SourceBadge}";
                if (!MatchesTokenizedQuery(normQuery, hayRaw))
                    return false;
            }
            return true;
        }

        bool MatchesOfferFilter(SalerSellerOfferDto o)
        {
            if (!showNoise && o.IsNoise)
                return false;
            if (hideDuplicates && o.IsDuplicateOffer && !showNoise)
                return false;
            if (onlyBargain && !o.IsBargain)
                return false;
            if (normalizedSellerRole != "ALL" && !string.Equals(o.SellerRole, normalizedSellerRole, StringComparison.OrdinalIgnoreCase))
                return false;
            var rawBody = rawOfferContents.GetValueOrDefault(o.OfferKey);
            if (!MatchesProvinceCode(normalizedProvince, o.Province, o.District, o.Ward, $"{o.Title} {rawBody}"))
                return false;
            var offerPlatform = ResolveOfferPlatformCode(o);
            if (!MatchesSourceFilterSet(normalizedOfferSource, offerPlatform, o.SourceDataId.HasValue))
                return false;
            if (onlyWithPhone && string.IsNullOrWhiteSpace(o.SellerPhone))
                return false;
            if (!string.IsNullOrEmpty(normQuery))
            {
                var hayRaw = $"{o.Title} {rawBody} {o.SellerName} {o.SellerPhone} {o.Province} {o.District} {o.Ward} {o.PropertyType} {o.SourceLabel}";
                if (!MatchesTokenizedQuery(normQuery, hayRaw))
                    return false;
            }
            return true;
        }

        var filteredDeals = allDeals
            .Where(d => MatchesBuyerFilter(d.Buyer))
            .OrderByDescending(d => d.Buyer.CreatedAtUtc)
            .ThenBy(d => d.MatchedOffers[0].LocationTier)
            .ThenByDescending(d => d.BestScore)
            .ToList();
        var filteredBuyers = allBuyers
            .Where(MatchesBuyerFilter)
            .OrderByDescending(b => b.CreatedAtUtc)
            .ThenByDescending(b => matchCounts.GetValueOrDefault(b.DemandKey, 0) > 0)
            .ThenByDescending(b => !string.IsNullOrWhiteSpace(b.BuyerPhone))
            .ToList();
        var filteredOffers = allOffers
            .Where(MatchesOfferFilter)
            .OrderByDescending(o => o.CreatedAtUtc)
            .ThenByDescending(o => o.ListingId ?? o.SourceDataId ?? 0)
            .ToList();

        var totalItemsForPage = activeTab switch
        {
            "deals" => filteredDeals.Count,
            "offers" => filteredOffers.Count,
            _ => filteredBuyers.Count
        };

        var totalPages = Math.Max(1, (int)Math.Ceiling(totalItemsForPage / (double)PageSize));
        var currentPage = Math.Clamp(page, 1, totalPages);

        var pagedDeals = activeTab == "deals"
            ? filteredDeals.Skip((currentPage - 1) * PageSize).Take(PageSize).ToList()
            : filteredDeals.Take(PageSize).ToList();

        var pagedBuyers = activeTab == "buyers"
            ? filteredBuyers.Skip((currentPage - 1) * PageSize).Take(PageSize).ToList()
            : filteredBuyers.Take(PageSize).ToList();

        var pagedOffers = activeTab == "offers"
            ? filteredOffers.Skip((currentPage - 1) * PageSize).Take(PageSize).ToList()
            : filteredOffers.Take(PageSize).ToList();

        var hiddenBuyerNoiseCount = allBuyers.Count(b => b.IsNoise);
        var hiddenOfferNoiseCount = allOffers.Count(o => o.IsNoise);
        var hotLeadsList = allBuyers.Where(b => b.IsHotLead).OrderByDescending(b => b.CreatedAtUtc).Take(12).ToList();
        var followUpList = allBuyers
            .Where(b => !string.IsNullOrEmpty(b.FollowUpAlertCode))
            .OrderBy(b => b.FollowUpAlertCode == "OVERDUE_VIEWING" ? 0 : b.FollowUpAlertCode == "UPCOMING_VIEWING" ? 1 : 2)
            .ThenBy(b => b.ViewingAtUtc ?? b.CreatedAtUtc)
            .Take(12)
            .ToList();

        string? activeCriteriaLabel = null;
        if (activeScanLog != null)
        {
            var criteriaParts = new List<string>();
            if (channelId.HasValue && channels.FirstOrDefault(c => c.Id == channelId.Value) is { } filteredChannel)
                criteriaParts.Add($"Kênh: {filteredChannel.ChannelName}");
            if (!string.IsNullOrWhiteSpace(cleanQuery))
                criteriaParts.Add($"Từ khóa: \"{cleanQuery}\"");
            if (normalizedProvince != "ALL")
                criteriaParts.Add($"Tỉnh: {(normalizedProvince == "HA_TINH" ? "Hà Tĩnh" : "Nghệ An")}");
            if (normalizedOfferSource != "ALL")
                criteriaParts.Add($"Nguồn: {normalizedOfferSource.Replace(",", " + ")}");
            activeCriteriaLabel = criteriaParts.Count > 0 ? string.Join(" · ", criteriaParts) : "Toàn bộ nguồn vừa quét";
        }

        var vm = new SaleRadarIndexViewModel
        {
            PlanStatus = planStatus,
            Channels = channels,
            Leads = new List<SocialCommentLead>(),
            RecentLogs = logs,
            ExtensionApiKey = null,
            ActiveTab = activeTab,
            FilterChannelId = channelId,
            FilterStatus = normalizedStatus,
            OnlyWithPhone = onlyWithPhone,
            SearchQuery = cleanQuery,
            ProvinceFilter = normalizedProvince,
            OfferSourceFilter = normalizedOfferSource,
            ShowNoise = showNoise,
            OnlyBargain = onlyBargain,
            SellerRoleFilter = normalizedSellerRole,
            HideDuplicates = hideDuplicates,
            CrawlMode = normalizedCrawlMode,
            ActiveScanLogId = scanLogId,
            ActiveScanLog = activeScanLog,
            ActiveScanCriteriaLabel = activeCriteriaLabel,
            ChannelLeadCounts = channelLeadCounts,
            HiddenBuyerNoiseCount = hiddenBuyerNoiseCount,
            HiddenOfferNoiseCount = hiddenOfferNoiseCount,
            BargainOffersCount = allOffers.Count(o => !o.IsNoise && o.IsBargain),
            OwnerOffersCount = allOffers.Count(o => !o.IsNoise && o.SellerRole == "OWNER"),
            DuplicateOffersCount = allOffers.Count(o => !o.IsNoise && o.IsDuplicateOffer),
            HotLeadsCount = allBuyers.Count(b => b.IsHotLead),
            UpcomingViewingsCount = allBuyers.Count(b => b.FollowUpAlertCode is "UPCOMING_VIEWING" or "OVERDUE_VIEWING"),
            OverdueFollowUpsCount = allBuyers.Count(b => b.FollowUpAlertCode == "NEED_FOLLOWUP"),
            TotalEstimatedCommissionVnd = allBuyers
                .Where(b => !b.IsNoise && b.Status != "IGNORED" && b.EstimatedCommissionVnd.HasValue)
                .Sum(b => b.EstimatedCommissionVnd!.Value),
            HotLeads = hotLeadsList,
            FollowUpReminders = followUpList,
            TotalBuyerDemandsCount = showNoise ? allBuyers.Count : allBuyers.Count(b => !b.IsNoise),
            TotalSellerOffersCount = showNoise
                ? allOffers.Count
                : allOffers.Count(o => !o.IsNoise && (!hideDuplicates || !o.IsDuplicateOffer)),
            TotalMatchedDealsCount = allDeals.Count,
            DealPairs = pagedDeals,
            BuyerDemands = pagedBuyers,
            SellerOffers = pagedOffers,
            LeadMatchCountByKey = matchCounts,
            MatchUnlockFeePoints = matchUnlockFee,
            WalletBalancePoints = walletBalance,
            UnlockedDealsCount = unlockedDeals.Count,
            UnlockedDeals = unlockedDeals.Take(30).ToList(),
            Pagination = new PaginationViewModel(currentPage, PageSize, totalItemsForPage)
            {
                PageParamName = "page",
                ExtraQuery = new Dictionary<string, string>
                {
                    ["tab"] = activeTab,
                    ["channelId"] = channelId?.ToString() ?? "",
                    ["status"] = normalizedStatus != "ALL" ? normalizedStatus : "",
                    ["onlyWithPhone"] = onlyWithPhone ? "true" : "",
                    ["q"] = cleanQuery,
                    ["province"] = normalizedProvince != "ALL" ? normalizedProvince : "",
                    ["offerSource"] = normalizedOfferSource != "ALL" ? normalizedOfferSource : "",
                    ["showNoise"] = showNoise ? "true" : "",
                    ["onlyBargain"] = onlyBargain ? "true" : "",
                    ["sellerRole"] = normalizedSellerRole != "ALL" ? normalizedSellerRole : "",
                    ["hideDuplicates"] = hideDuplicates ? "" : "false",
                    ["scanLogId"] = scanLogId?.ToString() ?? ""
                }.Where(kv => !string.IsNullOrEmpty(kv.Value))
                 .ToDictionary(kv => kv.Key, kv => kv.Value)
            }
        };

        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> ExportLeadsCsv(
        string? status = "ALL",
        bool onlyWithPhone = false,
        string? q = null,
        bool showNoise = false,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var normalizedStatus = (status ?? "ALL").Trim().ToUpperInvariant();
        var normQuery = SalerDealMatcher.NormalizeKey(q);
        var (_, _, allBuyers, _, allDeals, _) = await LoadSalerWorkspaceDataAsync(userId, ct, !string.IsNullOrWhiteSpace(q));
        var dealMap = allDeals.ToDictionary(d => d.Buyer.DemandKey, d => d, StringComparer.Ordinal);

        var rows = allBuyers.Where(b =>
        {
            if (!showNoise && b.IsNoise && normalizedStatus != "IGNORED")
                return false;
            if (normalizedStatus != "ALL" && !string.Equals(b.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase))
                return false;
            if (onlyWithPhone && string.IsNullOrWhiteSpace(b.BuyerPhone))
                return false;
            if (!string.IsNullOrEmpty(normQuery))
            {
                var hay = SalerDealMatcher.NormalizeKey($"{b.BuyerName} {b.BuyerPhone} {b.SummaryText} {b.PostTitle} {b.Province} {b.District} {b.Ward} {b.PropertyType} {b.ChannelName} {b.SourceBadge}");
                if (!hay.Contains(normQuery, StringComparison.Ordinal))
                    return false;
            }
            return true;
        })
        .OrderByDescending(b => b.CreatedAtUtc)
        .ToList();

        static string CsvEscape(string? raw)
        {
            var val = (raw ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (val.Length > 0 && val[0] is '=' or '+' or '-' or '@' or '\t')
                val = "'" + val;
            return $"\"{val.Replace("\"", "\"\"")}\"";
        }

        var sb = new StringBuilder();
        sb.AppendLine("Nguon,TenKhach,SDT,KhuVuc,NganSach,NoiDungNhuCau,LinkFacebook,TrangThai,GhiChu,SoNguonBanKhop,NguonBanTotNhat,SDTChuTin");
        foreach (var b in rows)
        {
            dealMap.TryGetValue(b.DemandKey, out var deal);
            var bestOffer = deal?.MatchedOffers.FirstOrDefault()?.Offer;
            var loc = string.Join(", ", new[] { b.Ward, b.Province }.Where(x => !string.IsNullOrWhiteSpace(x)));
            sb.AppendLine(string.Join(",",
                CsvEscape(b.SourceBadge),
                CsvEscape(b.BuyerName),
                CsvEscape(b.BuyerPhone),
                CsvEscape(loc),
                CsvEscape(b.BudgetDisplay),
                CsvEscape(b.SummaryText),
                CsvEscape(b.FacebookProfileUrl ?? b.OriginalPostUrl),
                CsvEscape(b.Status),
                CsvEscape(b.Notes),
                CsvEscape((deal?.MatchedOffers.Count ?? 0).ToString()),
                CsvEscape(bestOffer?.Title),
                CsvEscape(bestOffer?.SellerPhone)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"saler-khach-hang-{DateTime.UtcNow.AddHours(7):yyyyMMdd-HHmm}.csv");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> QuickCrawlForSaler(
        [FromServices] FacebookPlaywrightService fbService,
        [FromServices] TikTokPlaywrightService ttService,
        [FromServices] CrawlImportService importer,
        string? keyword,
        string? province = "Nghệ An",
        string? customFacebookUrls = null,
        string[]? sources = null,
        int count = 20,
        bool demandOnly = false,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        if (!User.IsInRole("Admin"))
        {
            var quota = await subscription.CheckRadarQuotaAsync(userId);
            if (!quota.Allowed)
            {
                TempData["ErrorMessage"] = quota.BlockReason;
                return RedirectToAction(nameof(Index), new { tab = demandOnly ? "buyers" : "offers" });
            }
        }

        var selectedSources = (sources ?? [])
            .Select(s => s.Trim().ToUpperInvariant())
            .Where(s => s is "NHATOT" or "BATDONGSAN" or "FACEBOOK" or "TIKTOK")
            .Distinct()
            .ToArray();

        if (selectedSources.Length == 0)
            selectedSources = ["FACEBOOK", "NHATOT", "BATDONGSAN"];

        var fbUrls = (customFacebookUrls ?? string.Empty)
            .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(u => u.Trim())
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();

        if (fbUrls.Length > 0 && !selectedSources.Contains("FACEBOOK"))
            selectedSources = [.. selectedSources, "FACEBOOK"];

        var rawUserKeyword = (keyword ?? string.Empty).Trim();
        var cleanKeyword = string.IsNullOrWhiteSpace(rawUserKeyword) ? "nhà đất" : rawUserKeyword;
        if (demandOnly)
        {
            var kwNorm = RealEstateTextExtractor.Normalize(cleanKeyword);
            var hasBuyerVerb = kwNorm.Contains("can mua", StringComparison.Ordinal)
                || kwNorm.Contains("tim mua", StringComparison.Ordinal)
                || kwNorm.Contains("muon mua", StringComparison.Ordinal)
                || kwNorm.Contains("can thue", StringComparison.Ordinal)
                || kwNorm.Contains("tim thue", StringComparison.Ordinal)
                || kwNorm.Contains("muon thue", StringComparison.Ordinal);
            if (!hasBuyerVerb)
                cleanKeyword = $"cần mua {cleanKeyword}";
        }
        var cleanProvince = string.IsNullOrWhiteSpace(province) ? "Nghệ An" : province.Trim();
        var location = cleanProvince.Contains("Hà Tĩnh", StringComparison.OrdinalIgnoreCase) ? "Hà Tĩnh" : "Nghệ An";
        var limit = count is 20 or 50 or 100 ? count : 20;

        var totalDiscovered = 0;
        var totalInserted = 0;
        var dupCount = 0;
        var totalFilteredOut = 0;
        var noteParts = new List<string>();

        // Với chế độ săn rổ hàng (OFFER): dùng trực tiếp engine FacebookPlaywrightService & TikTokPlaywrightService (không cần cookie đăng nhập & vượt CAPTCHA tốt hơn)
        var multiSources = demandOnly
            ? selectedSources
            : selectedSources.Where(s => s is "NHATOT" or "BATDONGSAN").ToArray();

        if (multiSources.Length > 0)
        {
            var report = await crawler.RunAsync(new MultiSourceCrawlRequest(
                Keyword: cleanKeyword,
                Province: cleanProvince,
                TransactionType: "BAN",
                Sources: multiSources,
                MaxItemsPerSource: limit,
                AutoApproveClean: true,
                DemandOnly: demandOnly,
                CustomFacebookUrls: fbUrls.Length > 0 ? fbUrls : null), ct);

            totalDiscovered += report.TotalDiscovered;
            totalInserted += report.TotalInserted;
            dupCount += report.Sources.Sum(s => s.Duplicate);
            totalFilteredOut += report.TotalFilteredOut;
            foreach (var s in report.Sources)
            {
                noteParts.Add(string.IsNullOrWhiteSpace(s.Message)
                    ? $"{s.SourceKey}: {s.Discovered} ({s.Inserted} mới, {s.Duplicate} trùng, {s.FilteredOut} lọc)"
                    : $"{s.SourceKey}: {s.Discovered} ({s.Inserted} mới, {s.Duplicate} trùng, {s.FilteredOut} lọc — {s.Message})");
            }
        }

        if (!demandOnly && selectedSources.Contains("FACEBOOK"))
        {
            var fbKeyword = cleanKeyword.Contains(location, StringComparison.OrdinalIgnoreCase)
                ? cleanKeyword
                : $"{cleanKeyword} ở {location}";
            var fbState = fbService.StartCrawl(
                $"saleradar:{userId}",
                fbKeyword,
                limit,
                location,
                cleanKeyword,
                requirePrice: false,
                extraGroupUrls: fbUrls,
                maxGroups: fbUrls.Length > 0 ? fbUrls.Length : 5);

            var deadline = DateTime.UtcNow.AddSeconds(70);
            while (fbState.Status == "RUNNING" && DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(1500, ct);
            }
            if (fbState.Status == "RUNNING")
            {
                fbService.AbortRun(fbState.RunId, $"saleradar:{userId}");
                await Task.Delay(1000, ct);
            }

            var fbItems = fbState.Posts.Values.Take(limit).ToList();
            var fbNoiseItems = fbState.NoisePosts.Values.Take(Math.Min(limit, 20)).ToList();
            var fbCombined = fbItems.Concat(fbNoiseItems).ToList();
            if (fbCombined.Count > 0)
            {
                var jsonEl = JsonSerializer.SerializeToElement(fbCombined, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                var imported = await importer.ImportKeywordPostsAsync(jsonEl, $"Facebook: {cleanKeyword} (ở {location})", fbState.RunId, ct, requirePrice: false);
                totalDiscovered += fbItems.Count;
                totalInserted += imported.Saved;
                dupCount += imported.Duplicate;
                totalFilteredOut += imported.Skipped + fbNoiseItems.Count;
                noteParts.Add($"facebook: {fbItems.Count} chuẩn (+{fbNoiseItems.Count} dự phòng nhiễu, {imported.Saved} lưu mới, {imported.Duplicate} trùng)");
            }
            else
            {
                noteParts.Add($"facebook: 0 (0 mới, 0 trùng, 0 lọc — {fbState.Message})");
            }
        }

        if (!demandOnly && selectedSources.Contains("TIKTOK"))
        {
            var ttKeyword = cleanKeyword.Contains(location, StringComparison.OrdinalIgnoreCase)
                ? cleanKeyword
                : $"{cleanKeyword} ở {location}";
            var ttState = ttService.StartCrawl(
                $"saleradar:{userId}",
                ttKeyword,
                limit,
                location,
                cleanKeyword,
                requirePrice: false);

            var deadline = DateTime.UtcNow.AddSeconds(75);
            while (ttState.Status == "RUNNING" && DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(1500, ct);
            }
            if (ttState.Status == "RUNNING")
            {
                ttService.AbortRun(ttState.RunId, $"saleradar:{userId}");
                await Task.Delay(1000, ct);
            }

            var ttItems = ttState.Videos.Values.Take(limit).ToList();
            var ttNoiseItems = ttState.NoiseVideos.Values.Take(Math.Min(limit, 20)).ToList();
            var ttCombined = ttItems.Concat(ttNoiseItems).ToList();
            if (ttCombined.Count > 0)
            {
                var jsonEl = JsonSerializer.SerializeToElement(ttCombined, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                var imported = await importer.ImportKeywordPostsAsync(jsonEl, $"TikTok: {cleanKeyword} (ở {location})", ttState.RunId, ct, requirePrice: false);
                totalDiscovered += ttItems.Count;
                totalInserted += imported.Saved;
                dupCount += imported.Duplicate;
                totalFilteredOut += imported.Skipped + ttNoiseItems.Count;
                noteParts.Add($"tiktok: {ttItems.Count} chuẩn (+{ttNoiseItems.Count} dự phòng nhiễu, {imported.Saved} lưu mới, {imported.Duplicate} trùng)");
            }
            else
            {
                noteParts.Add($"tiktok: 0 (0 mới, 0 trùng, 0 lọc — {ttState.Message})");
            }
        }

        var perSourceNotes = string.Join(" | ", noteParts);
        var fullSummary = $"Từ khóa '{cleanKeyword}': Phát hiện {totalDiscovered} = Mới {totalInserted} + Trùng {dupCount} + Lọc nhiễu {totalFilteredOut}. [{perSourceNotes}]";

        var scanLogEntity = new SaleRadarScanLog
        {
            OwnerUserId = userId,
            TriggerType = "SALER_CRAWL",
            Status = "COMPLETED",
            PostsScanned = totalDiscovered,
            CommentsDiscovered = totalDiscovered,
            LeadsInserted = totalInserted,
            DuplicateCount = dupCount,
            FilteredOutCount = totalFilteredOut,
            Summary = fullSummary.Length > 490 ? fullSummary[..490] : fullSummary,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.SaleRadarScanLogs.Add(scanLogEntity);
        await db.SaveChangesAsync(ct);

        var filterKeyword = rawUserKeyword;
        if (demandOnly && !string.IsNullOrWhiteSpace(filterKeyword))
        {
            string[] buyerPrefixes = ["cần mua ", "tìm mua ", "muốn mua ", "cần thuê ", "tìm thuê ", "muốn thuê "];
            foreach (var pref in buyerPrefixes)
            {
                if (filterKeyword.StartsWith(pref, StringComparison.OrdinalIgnoreCase))
                {
                    filterKeyword = filterKeyword[pref.Length..].Trim();
                    break;
                }
            }
        }
        var filterKwNorm = RealEstateTextExtractor.Normalize(filterKeyword);
        var isGenericFilterKw = string.IsNullOrWhiteSpace(filterKwNorm)
            || filterKwNorm is "nha dat" or "bat dong san" or "mua ban nha dat" or "can mua nha dat" or "cho thue nha dat";

        var redirectProvince = location == "Hà Tĩnh" ? "HA_TINH" : "NGHE_AN";
        var redirectSource = string.Join(",", selectedSources);

        TempData["SuccessMessage"] = $"Đã quét ({string.Join(", ", selectedSources)}) tại {location} với từ khóa \"{cleanKeyword}\": Phát hiện {totalDiscovered} tin = Mới {totalInserted} + Trùng {dupCount} + Lọc nhiễu {totalFilteredOut}. Chi tiết: {perSourceNotes}";
        return RedirectToAction(nameof(Index), new
        {
            tab = demandOnly ? "buyers" : "offers",
            q = isGenericFilterKw ? null : filterKeyword,
            province = redirectProvince,
            offerSource = redirectSource,
            scanLogId = scanLogEntity.Id
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddChannel(
        string? channelName,
        string? channelUrl,
        string? watchMode,
        int intervalMinutes = 60,
        int maxPostsPerScan = 10,
        bool notifyByEmail = true,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var cleanUrl = (channelUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(cleanUrl, UriKind.Absolute, out var parsed)
            || !parsed.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
        {
            TempData["ErrorMessage"] = "Vui lòng nhập đường dẫn Fanpage hoặc Nhóm Facebook hợp lệ (https://www.facebook.com/...).";
            return RedirectToAction(nameof(Index), new { tab = "channels" });
        }

        var plan = await subscription.GetUserPlanStatusAsync(userId);
        if (!User.IsInRole("Admin") && plan.ActiveWatchChannelsCount >= plan.MaxWatchChannels)
        {
            TempData["ErrorMessage"] = $"Gói {plan.PlanName} cho phép tối đa {plan.MaxWatchChannels} kênh theo dõi đang bật. Vui lòng tắt bớt kênh cũ hoặc nâng cấp Gói Pro (tối đa {SubscriptionService.ProMaxWatchChannels} kênh).";
            return RedirectToAction(nameof(Index), new { tab = "channels" });
        }

        var cleanName = string.IsNullOrWhiteSpace(channelName)
            ? parsed.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? "Kênh Facebook đối thủ"
            : channelName.Trim();
        var cleanMode = (watchMode ?? "BOTH").Trim().ToUpperInvariant();
        if (cleanMode is not ("COMMENTS" or "POSTS" or "BOTH")) cleanMode = "BOTH";
        var interval = intervalMinutes is 0 or 30 or 60 or 180 ? intervalMinutes : 60;
        if (!User.IsInRole("Admin") && !plan.IsPro && interval is > 0 and < 180)
        {
            interval = 180;
        }

        var ch = new SaleWatchChannel
        {
            OwnerUserId = userId,
            ChannelName = cleanName.Length > 200 ? cleanName[..200] : cleanName,
            Platform = "FACEBOOK",
            ChannelUrl = cleanUrl.Length > 1000 ? cleanUrl[..1000] : cleanUrl,
            WatchMode = cleanMode,
            IntervalMinutes = interval,
            MaxPostsPerScan = Math.Clamp(maxPostsPerScan, 3, 30),
            IsActive = true,
            NotifyByEmail = notifyByEmail,
            NextScanAtUtc = interval > 0 ? DateTime.UtcNow.AddMinutes(interval) : null,
            LastStatus = "READY",
            CreatedAtUtc = DateTime.UtcNow
        };

        db.SaleWatchChannels.Add(ch);
        if (notifyByEmail)
        {
            var account = await db.NguoiDungs.FindAsync([userId], ct);
            if (account != null) account.EmailNotificationsEnabled = true;
        }
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = $"Đã thêm kênh theo dõi \"{ch.ChannelName}\". Bạn có thể bấm Quét ngay hoặc dùng Chrome Extension trên kênh này.";
        return RedirectToAction(nameof(Index), new { tab = "channels" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ScanChannel(long id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var ch = await db.SaleWatchChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (ch == null) return NotFound();
        if (ch.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        var res = await saleRadar.ScanChannelAsync(id, "MANUAL", ct);
        TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
        var latestLogId = await db.SaleRadarScanLogs
            .AsNoTracking()
            .Where(l => l.ChannelId == id)
            .OrderByDescending(l => l.Id)
            .Select(l => (long?)l.Id)
            .FirstOrDefaultAsync(ct);

        if (res.Success)
        {
            var (_, _, chBuyers, _, chDeals, _) = await LoadSalerWorkspaceDataAsync(userId, ct, expandedForSearch: true);
            if (res.LeadsInserted > 0 && chDeals.Any(d => d.Buyer.ChannelId == id && !d.Buyer.IsNoise))
                return RedirectToAction(nameof(Index), new { tab = "deals", channelId = id, scanLogId = latestLogId });
            if (chBuyers.Any(b => b.ChannelId == id && !b.IsNoise))
                return RedirectToAction(nameof(Index), new { tab = "buyers", channelId = id, scanLogId = latestLogId });
        }
        return RedirectToAction(nameof(Index), new { tab = "channels", scanLogId = latestLogId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleChannel(long id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var ch = await db.SaleWatchChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (ch == null) return NotFound();
        if (ch.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        ch.IsActive = !ch.IsActive;
        if (ch.IsActive && ch.IntervalMinutes > 0)
            ch.NextScanAtUtc = DateTime.UtcNow.AddMinutes(Math.Max(30, ch.IntervalMinutes));
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = ch.IsActive ? $"Đã bật theo dõi \"{ch.ChannelName}\"." : $"Đã tạm dừng \"{ch.ChannelName}\".";
        return RedirectToAction(nameof(Index), new { tab = "channels" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleChannelEmail(long id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var ch = await db.SaleWatchChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (ch == null) return NotFound();
        if (ch.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        ch.NotifyByEmail = !ch.NotifyByEmail;
        if (ch.NotifyByEmail)
        {
            var account = await db.NguoiDungs.FindAsync([ch.OwnerUserId], ct);
            if (account != null) account.EmailNotificationsEnabled = true;
        }
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = ch.NotifyByEmail
            ? $"Đã bật gửi Gmail Digest khi kênh \"{ch.ChannelName}\" có khách mới."
            : $"Đã tắt gửi Gmail Digest cho kênh \"{ch.ChannelName}\".";
        return RedirectToAction(nameof(Index), new { tab = "channels" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteChannel(long id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var ch = await db.SaleWatchChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (ch == null) return NotFound();
        if (ch.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        db.SaleWatchChannels.Remove(ch);
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = $"Đã xóa kênh \"{ch.ChannelName}\".";
        return RedirectToAction(nameof(Index), new { tab = "channels" });
    }

    private static void ApplyLeadCrmUpdate(
        SocialCommentLead lead,
        string status,
        string? notes,
        string? viewingAt,
        string? commissionPercent,
        string? estimatedDealValueVnd)
    {
        static decimal? ParseFlexibleDecimal(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var cleaned = raw.Trim().Replace(" ", "").Replace(',', '.');
            return decimal.TryParse(cleaned, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v)
                ? v
                : null;
        }

        var normalized = (status ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized is "NEW" or "CONTACTED" or "VIEWING" or "CLOSED" or "IGNORED")
        {
            lead.Status = normalized;
            if (notes != null)
            {
                var trimmed = notes.Trim();
                lead.Notes = trimmed.Length > 500 ? trimmed[..500] : trimmed;
            }
            if (viewingAt != null)
            {
                if (string.IsNullOrWhiteSpace(viewingAt))
                {
                    lead.ViewingAtUtc = null;
                }
                else if (DateTime.TryParse(viewingAt.Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var localDt))
                {
                    // Đầu vào datetime-local từ trình duyệt theo giờ Việt Nam (UTC+7)
                    lead.ViewingAtUtc = localDt.AddHours(-7);
                }
            }
            if (commissionPercent != null)
            {
                var pct = ParseFlexibleDecimal(commissionPercent);
                lead.CommissionPercent = pct.HasValue ? Math.Clamp(pct.Value, 0m, 20m) : null;
            }
            if (estimatedDealValueVnd != null)
            {
                var val = ParseFlexibleDecimal(estimatedDealValueVnd);
                if (val.HasValue && val.Value > 0)
                {
                    // Cho phép nhập nhanh theo tỷ đồng (VD: 2.5 => 2.5 tỷ) hoặc VNĐ đầy đủ
                    lead.EstimatedDealValueVnd = val.Value < 1000m ? val.Value * 1_000_000_000m : val.Value;
                }
                else
                {
                    lead.EstimatedDealValueVnd = null;
                }
            }
            if (normalized is "CONTACTED" or "VIEWING" or "CLOSED" || !string.IsNullOrWhiteSpace(notes))
            {
                lead.LastContactedAtUtc = DateTime.UtcNow;
            }
        }
    }

    private IActionResult BuildLeadCrmActionResult(SocialCommentLead lead, string? returnTab)
    {
        decimal? estCommission = lead.CommissionPercent is > 0 && lead.EstimatedDealValueVnd is > 0
            ? Math.Round(lead.EstimatedDealValueVnd.Value * lead.CommissionPercent.Value / 100m)
            : null;

        if (string.Equals(Request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
        {
            return Json(new
            {
                success = true,
                id = lead.Id,
                status = lead.Status,
                notes = lead.Notes ?? "",
                viewingAt = lead.ViewingAtUtc?.AddHours(7).ToString("yyyy-MM-ddTHH:mm") ?? "",
                viewingDisplay = lead.ViewingAtUtc?.AddHours(7).ToString("dd/MM HH:mm") ?? "",
                commissionPercent = lead.CommissionPercent,
                estimatedDealValueVnd = lead.EstimatedDealValueVnd,
                estimatedCommissionVnd = estCommission,
                estimatedCommissionDisplay = estCommission.HasValue ? RealEstateTextExtractor.FormatVndReadable(estCommission.Value) : ""
            });
        }

        TempData["SuccessMessage"] = $"Đã lưu tiến độ \"{lead.CommenterName}\" → {lead.Status}.";
        var targetTab = returnTab is "deals" or "buyers" or "offers" or "channels" ? returnTab : "buyers";
        return RedirectToAction(nameof(Index), new { tab = targetTab });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateLeadStatus(
        long id,
        string status,
        string? notes = null,
        string? viewingAt = null,
        string? commissionPercent = null,
        string? estimatedDealValueVnd = null,
        string? returnTab = null,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var lead = await db.SocialCommentLeads.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lead == null) return NotFound();
        if (lead.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        ApplyLeadCrmUpdate(lead, status, notes, viewingAt, commissionPercent, estimatedDealValueVnd);
        await db.SaveChangesAsync(ct);

        return BuildLeadCrmActionResult(lead, returnTab);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClaimDemandPost(
        long id,
        string status,
        string? notes = null,
        string? viewingAt = null,
        string? commissionPercent = null,
        string? estimatedDealValueVnd = null,
        string? returnTab = null,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var dedupeKey = $"DEMAND_POST:{id}";
        var lead = await db.SocialCommentLeads.FirstOrDefaultAsync(
            l => l.OwnerUserId == userId && l.DedupeHash == dedupeKey,
            ct);

        if (lead == null)
        {
            var row = await db.DuLieuThuThaps
                .AsNoTracking()
                .Include(d => d.MaNguonNavigation)
                .FirstOrDefaultAsync(d => d.MaDuLieu == id, ct);
            if (row == null) return NotFound();

            var (provinces, wards, _, _, _) = await GetGeoCatalogFullAsync(ct);
            var buyerDto = SalerDealMatcher.BuildBuyerFromDemandPost(row, provinces, wards);

            static string Truncate(string? v, int max)
                => string.IsNullOrEmpty(v) ? string.Empty : (v.Length <= max ? v : v[..max]);

            var srcUpper = (row.MaNguonNavigation?.TenNguon ?? "WEB").ToUpperInvariant();
            var platform = srcUpper.Contains("FACEBOOK") ? "FACEBOOK"
                : srcUpper.Contains("NHATOT") ? "NHATOT"
                : srcUpper.Contains("BATDONGSAN") ? "BATDONGSAN"
                : srcUpper.Contains("TIKTOK") ? "TIKTOK"
                : "WEB";

            lead = new SocialCommentLead
            {
                OwnerUserId = userId,
                SourcePlatform = platform,
                CaptureMethod = "DEMAND_POST",
                DedupeHash = dedupeKey,
                PostUrl = Truncate(string.IsNullOrWhiteSpace(row.Urltin) ? $"demand://{id}" : row.Urltin.Trim(), 1000),
                PostTitle = Truncate(string.IsNullOrWhiteSpace(buyerDto.PostTitle) ? buyerDto.BuyerName : buyerDto.PostTitle, 500),
                CommenterName = Truncate(string.IsNullOrWhiteSpace(buyerDto.BuyerName) ? $"Khách tìm mua #{id}" : buyerDto.BuyerName, 200),
                CommentText = Truncate(string.IsNullOrWhiteSpace(buyerDto.SummaryText) ? "Bài đăng nhu cầu tìm mua" : buyerDto.SummaryText, 2000),
                PhoneNumber = string.IsNullOrWhiteSpace(buyerDto.BuyerPhone) ? null : Truncate(buyerDto.BuyerPhone, 30),
                IntentScore = buyerDto.IntentScore > 0 ? buyerDto.IntentScore : 88m,
                IntentReasons = "Bài đăng tìm mua (CRM)",
                Status = "NEW",
                CreatedAtUtc = row.NgayDangNguon ?? row.NgayThuThap ?? DateTime.UtcNow
            };
            db.SocialCommentLeads.Add(lead);
        }

        ApplyLeadCrmUpdate(lead, status, notes, viewingAt, commissionPercent, estimatedDealValueVnd);
        await db.SaveChangesAsync(ct);

        return BuildLeadCrmActionResult(lead, returnTab);
    }

    [HttpGet]
    public async Task<IActionResult> HotLeadAlerts(CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var (provinces, wards, _, _, _) = await GetGeoCatalogFullAsync(ct);
        var allBuyers = await LoadBuyerDemandsPoolAsync(userId, provinces, wards, ct);

        var hotBuyers = allBuyers
            .Where(b => b.IsHotLead)
            .OrderByDescending(b => b.CreatedAtUtc)
            .ToList();

        var hotList = hotBuyers
            .Take(12)
            .Select(b => new
            {
                leadId = b.LeadId,
                sourceDataId = b.SourceDataId,
                name = b.BuyerName,
                phone = b.BuyerPhone,
                zaloUrl = SalerDealMatcher.BuildZaloUrl(b.BuyerPhone),
                fbUrl = b.FacebookProfileUrl,
                postUrl = b.OriginalPostUrl,
                summary = b.SummaryText,
                intentScore = b.IntentScore,
                createdAtVn = b.CreatedAtUtc.AddHours(7).ToString("dd/MM HH:mm")
            })
            .ToList();

        return Json(new
        {
            hotCount = hotBuyers.Count,
            upcomingViewingsCount = allBuyers.Count(b => b.FollowUpAlertCode is "UPCOMING_VIEWING" or "OVERDUE_VIEWING"),
            overdueFollowUpsCount = allBuyers.Count(b => b.FollowUpAlertCode == "NEED_FOLLOWUP"),
            hotLeads = hotList
        });
    }

    public sealed record ComparisonCardRequest(string? BuyerName, List<ComparisonOfferInput> Offers);
    public sealed record ComparisonOfferInput(
        string? Title,
        string? TransactionType,
        string? PropertyType,
        string? Province,
        string? Ward,
        decimal? PriceVnd,
        string? PriceDisplay,
        decimal? Area,
        double? AiDiffPercent,
        bool IsBargain);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult BuildComparisonCard([FromBody] ComparisonCardRequest? input)
    {
        if (input?.Offers == null || input.Offers.Count == 0)
            return BadRequest(new { success = false, message = "Vui lòng chọn ít nhất 1 lô để tạo phiếu so sánh." });

        var dtos = input.Offers.Take(5).Select((o, idx) => new SalerSellerOfferDto
        {
            OfferKey = $"CMP_{idx}",
            Title = o.Title ?? "Sản phẩm BĐS",
            TransactionType = string.IsNullOrWhiteSpace(o.TransactionType) ? "BAN" : o.TransactionType,
            PropertyType = o.PropertyType,
            Province = o.Province,
            Ward = o.Ward,
            PriceVnd = o.PriceVnd,
            PriceDisplay = !string.IsNullOrWhiteSpace(o.PriceDisplay)
                ? o.PriceDisplay
                : (o.PriceVnd is > 0 ? RealEstateTextExtractor.FormatVndReadable(o.PriceVnd.Value) : "Thỏa thuận"),
            Area = o.Area,
            AiDiffPercent = o.AiDiffPercent,
            IsBargain = o.IsBargain
        }).ToList();

        var zaloText = SalerDealMatcher.BuildBlindComparisonText(input.BuyerName, dtos);
        return Json(new { success = true, zaloText, count = dtos.Count });
    }

    public sealed record ReverseMatchInput(
        string? Description,
        string? TransactionType = "BAN",
        decimal? PriceVnd = null,
        decimal? Area = null,
        string? Ward = null);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReverseMatchOffer([FromBody] ReverseMatchInput? input, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var desc = (input?.Description ?? string.Empty).Trim();
        if (desc.Length < 8)
            return BadRequest(new { success = false, message = "Vui lòng nhập mô tả lô đất (khu vực, giá, diện tích...)." });

        var (provinces, wards, wardByKey, distByKey, provByKey) = await GetGeoCatalogFullAsync(ct);
        var benchmark = await GetValuationBenchmarkAsync(ct);

        var extracted = RealEstateTextExtractor.ExtractDetailed(desc, provinces, wards);
        var resolvedPrice = input?.PriceVnd is > 0
            ? input.PriceVnd
            : (extracted.ExactPrice ?? (extracted.PriceMin.HasValue && extracted.PriceMax.HasValue ? (extracted.PriceMin + extracted.PriceMax) / 2m : extracted.PriceMin ?? extracted.PriceMax));
        var resolvedArea = input?.Area is > 0 ? input.Area : extracted.Area;
        var resolvedWard = !string.IsNullOrWhiteSpace(input?.Ward) ? input.Ward.Trim() : extracted.Ward;
        var resolvedProvince = extracted.Province ?? "Tỉnh Nghệ An";
        var resolvedTx = SalerDealMatcher.NormalizeTransactionType(!string.IsNullOrWhiteSpace(input?.TransactionType) ? input.TransactionType : extracted.TransactionType);

        var customOffer = new SalerSellerOfferDto
        {
            OfferKey = "REVERSE_CUSTOM",
            SourceLabel = "Hàng Saler vừa nhập",
            Title = desc.Length > 140 ? desc[..140].TrimEnd() + "…" : desc,
            TransactionType = resolvedTx,
            PropertyType = extracted.Type ?? "Đất nền",
            Province = resolvedProvince,
            Ward = resolvedWard,
            PriceVnd = resolvedPrice,
            PriceDisplay = resolvedPrice is > 0 ? RealEstateTextExtractor.FormatVndReadable(resolvedPrice.Value) : "Thỏa thuận",
            Area = resolvedArea,
            CreatedAtUtc = DateTime.UtcNow
        };
        ResolveGeoIds(customOffer, wardByKey, distByKey, provByKey);
        if (!string.IsNullOrEmpty(resolvedWard))
        {
            var matchedWard = wards.FirstOrDefault(w =>
                string.Equals(StripWard(SalerDealMatcher.NormalizeKey(w.Name)), StripWard(SalerDealMatcher.NormalizeKey(resolvedWard)), StringComparison.Ordinal));
            customOffer.District ??= matchedWard?.District;
        }
        SalerDealMatcher.ApplyAiValuationBenchmark(customOffer, benchmark);

        var utcNow = DateTime.UtcNow;
        var buyerPool = (await LoadBuyerDemandsPoolAsync(userId, provinces, wards, ct))
            .Where(b => !b.IsNoise && !string.Equals(b.Status, "IGNORED", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // 3. Mục tiêu Bẫy giá đang theo dõi (ẩn SĐT người khác nếu không phải Admin)
        var bayGiaTargets = await db.MucTieuTheoDoiGias
            .AsNoTracking()
            .Where(m => m.TrangThai == "DANG_THEO_DOI" || m.TrangThai == "ACTIVE")
            .OrderByDescending(m => m.NgayTao)
            .Take(50)
            .Select(m => new
            {
                m.MaMucTieu,
                m.MaNguoiDung,
                m.LoaiGiaoDich,
                m.GiaMongMuonVnd,
                m.NgayTao,
                BuyerName = m.MaNguoiDungNavigation != null ? m.MaNguoiDungNavigation.HoTen : null,
                BuyerPhone = m.MaNguoiDungNavigation != null ? m.MaNguoiDungNavigation.SoDienThoai : null,
                TypeName = m.MaLoaiBdsNavigation != null ? m.MaLoaiBdsNavigation.TenLoaiBds : null,
                WardName = m.MaPhuongXaNavigation != null ? m.MaPhuongXaNavigation.TenPhuongXa : null,
                DistrictName = m.MaQuanHuyenNavigation != null
                    ? m.MaQuanHuyenNavigation.TenQuanHuyen
                    : (m.MaPhuongXaNavigation != null && m.MaPhuongXaNavigation.MaQuanHuyenNavigation != null
                        ? m.MaPhuongXaNavigation.MaQuanHuyenNavigation.TenQuanHuyen
                        : null),
                ProvinceName = m.MaPhuongXaNavigation != null && m.MaPhuongXaNavigation.MaQuanHuyenNavigation != null && m.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinhNavigation != null
                    ? m.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh
                    : (m.MaQuanHuyenNavigation != null && m.MaQuanHuyenNavigation.MaTinhNavigation != null
                        ? m.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh
                        : "Tỉnh Nghệ An")
            })
            .ToListAsync(ct);

        var isAdmin = User.IsInRole("Admin");
        static string? MaskPhone(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return null;
            var d = System.Text.RegularExpressions.Regex.Replace(p, @"\D", "");
            return d.Length >= 8 ? $"{d[..4]}***{d[^3..]}" : p;
        }

        foreach (var t in bayGiaTargets)
        {
            var canSeeFull = isAdmin || t.MaNguoiDung == userId;
            var phone = SalerDealMatcher.ExtractPhone(t.BuyerPhone) ?? t.BuyerPhone;
            var areaTxt = string.Join(", ", new[] { t.WardName, t.DistrictName, t.ProvinceName }.Where(x => !string.IsNullOrWhiteSpace(x)));
            buyerPool.Add(new SalerBuyerDemandDto
            {
                DemandKey = $"BAYGIA_{t.MaMucTieu}",
                SourceBadge = $"Bẫy Giá #{t.MaMucTieu}",
                BuyerName = string.IsNullOrWhiteSpace(t.BuyerName) ? $"Khách Bẫy Giá #{t.MaMucTieu}" : t.BuyerName.Trim(),
                BuyerPhone = canSeeFull ? phone : MaskPhone(phone),
                Province = t.ProvinceName,
                District = t.DistrictName,
                Ward = t.WardName,
                PropertyType = t.TypeName,
                TransactionType = SalerDealMatcher.NormalizeTransactionType(t.LoaiGiaoDich),
                BudgetMaxVnd = t.GiaMongMuonVnd,
                SummaryText = $"Đặt cọc Bẫy Giá tìm {t.TypeName ?? "BĐS"} tại {(string.IsNullOrWhiteSpace(areaTxt) ? "Nghệ An" : areaTxt)}",
                IntentScore = 95m,
                Status = "NEW",
                CreatedAtUtc = t.NgayTao ?? utcNow
            });
        }

        // 4. LeadKhachHangNhuCau đã duyệt
        var approvedLeads = await db.LeadKhachHangNhuCaus
            .AsNoTracking()
            .Where(l => l.ApprovalStatus == "APPROVED")
            .OrderByDescending(l => l.NgayQuet)
            .Take(50)
            .Select(l => new
            {
                l.MaLead,
                l.TenKhachHang,
                l.SoDienThoai,
                l.AllowContactShare,
                l.CreatedByUserId,
                l.LinkProfileMxh,
                l.NoiDungNhuCau,
                l.LoaiGiaoDich,
                l.NganSachMinVnd,
                l.NganSachMaxVnd,
                l.DienTichMin,
                l.NgayQuet,
                WardName = l.MaPhuongXaNavigation != null ? l.MaPhuongXaNavigation.TenPhuongXa : null,
                DistrictName = l.MaQuanHuyenNavigation != null ? l.MaQuanHuyenNavigation.TenQuanHuyen : null,
                ProvinceName = l.MaTinhNavigation != null ? l.MaTinhNavigation.TenTinh : null,
                TypeName = l.MaLoaiBdsNavigation != null ? l.MaLoaiBdsNavigation.TenLoaiBds : null
            })
            .ToListAsync(ct);

        foreach (var l in approvedLeads)
        {
            var canSeeFull = isAdmin || l.AllowContactShare || l.CreatedByUserId == userId;
            var phone = SalerDealMatcher.ExtractPhone(l.SoDienThoai) ?? l.SoDienThoai;
            buyerPool.Add(new SalerBuyerDemandDto
            {
                DemandKey = $"LEAD_{l.MaLead}",
                SourceBadge = $"Hồ sơ #{l.MaLead}",
                BuyerName = string.IsNullOrWhiteSpace(l.TenKhachHang) ? $"Khách nhu cầu #{l.MaLead}" : l.TenKhachHang.Trim(),
                BuyerPhone = canSeeFull ? phone : MaskPhone(phone),
                OriginalPostUrl = l.LinkProfileMxh,
                Province = l.ProvinceName ?? "Tỉnh Nghệ An",
                District = l.DistrictName,
                Ward = l.WardName,
                PropertyType = l.TypeName,
                TransactionType = SalerDealMatcher.NormalizeTransactionType(l.LoaiGiaoDich),
                BudgetMinVnd = l.NganSachMinVnd,
                BudgetMaxVnd = l.NganSachMaxVnd,
                AreaMin = l.DienTichMin,
                SummaryText = l.NoiDungNhuCau ?? "Khách đăng nhu cầu mua BĐS",
                IntentScore = 90m,
                Status = "NEW",
                CreatedAtUtc = l.NgayQuet ?? utcNow
            });
        }

        var dedupedPool = SalerDealMatcher.DeduplicateBuyers(buyerPool);
        var matchedBuyers = SalerDealMatcher.MatchReverseOfferToBuyers(customOffer, dedupedPool, minScore: 48, maxResults: 25);

        return Json(new
        {
            success = true,
            parsedOffer = new
            {
                title = customOffer.Title,
                transactionType = customOffer.TransactionType == "THUE" ? "Cho thuê" : "Bán",
                propertyType = customOffer.PropertyType,
                location = string.Join(", ", new[] { customOffer.Ward, customOffer.District, customOffer.Province }.Where(x => !string.IsNullOrWhiteSpace(x))),
                priceDisplay = customOffer.PriceDisplay,
                area = customOffer.Area,
                aiEstimatedDisplay = customOffer.AiEstimatedPriceVnd.HasValue ? RealEstateTextExtractor.FormatVndReadable(customOffer.AiEstimatedPriceVnd.Value) : null,
                aiDiffPercent = customOffer.AiDiffPercent,
                isBargain = customOffer.IsBargain,
                aiBenchmarkSource = customOffer.AiBenchmarkSource
            },
            matches = matchedBuyers.Select(m => new
            {
                sourceBadge = m.Buyer.SourceBadge,
                buyerName = m.Buyer.BuyerName,
                buyerPhone = m.Buyer.BuyerPhone,
                zaloUrl = (m.Buyer.BuyerPhone != null && !m.Buyer.BuyerPhone.Contains('*')) ? SalerDealMatcher.BuildZaloUrl(m.Buyer.BuyerPhone) : null,
                fbUrl = m.Buyer.FacebookProfileUrl,
                postUrl = m.Buyer.OriginalPostUrl,
                location = string.Join(", ", new[] { m.Buyer.Ward, m.Buyer.District, m.Buyer.Province }.Where(x => !string.IsNullOrWhiteSpace(x))),
                budgetDisplay = m.Buyer.BudgetDisplay,
                summaryText = m.Buyer.SummaryText,
                locationTier = m.LocationTier,
                matchScore = m.MatchScore,
                reasons = m.Reasons,
                outreachScript = m.BuyerOutreachScript,
                mergedCount = m.Buyer.MergedInquiryCount,
                createdAtVn = m.Buyer.CreatedAtUtc.AddHours(7).ToString("dd/MM HH:mm")
            })
        });
    }

    public sealed record UnlockMatchedDealInput(
        string? DemandKey,
        string? OfferKey);

    private async Task<SalerBuyerDemandDto?> LoadSingleBuyerByKeyAsync(
        long userId,
        string demandKey,
        IReadOnlyList<string> provinces,
        IReadOnlyList<WardCandidate> wards,
        CancellationToken ct)
    {
        if ((demandKey.StartsWith("COMMENT_", StringComparison.Ordinal)
                && long.TryParse(demandKey.AsSpan("COMMENT_".Length), out var leadId))
            || (demandKey.StartsWith("LEAD_", StringComparison.Ordinal)
                && long.TryParse(demandKey.AsSpan("LEAD_".Length), out leadId)))
        {
            var lead = await db.SocialCommentLeads
                .AsNoTracking()
                .Include(l => l.ChannelNavigation)
                .FirstOrDefaultAsync(l => l.Id == leadId && (l.OwnerUserId == userId || User.IsInRole("Admin")), ct);
            if (lead == null) return null;
            return SalerDealMatcher.BuildBuyerFromComment(lead, provinces, wards);
        }

        if (demandKey.StartsWith("DEMAND_", StringComparison.Ordinal)
            && long.TryParse(demandKey.AsSpan("DEMAND_".Length), out var demandId))
        {
            var row = await db.DuLieuThuThaps
                .AsNoTracking()
                .Include(d => d.MaNguonNavigation)
                .FirstOrDefaultAsync(d => d.MaDuLieu == demandId && d.TrangThaiXuLy != "REJECTED", ct);
            if (row == null) return null;
            return SalerDealMatcher.BuildBuyerFromDemandPost(row, provinces, wards);
        }

        return null;
    }

    private async Task<SalerSellerOfferDto?> LoadSingleOfferByKeyAsync(
        string offerKey,
        IReadOnlyList<string> provinces,
        IReadOnlyList<WardCandidate> wards,
        CancellationToken ct)
    {
        if (offerKey.StartsWith("LISTING_", StringComparison.Ordinal)
            && long.TryParse(offerKey.AsSpan("LISTING_".Length), out var listingId))
        {
            var listing = await db.TinDangs
                .AsNoTracking()
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaLoaiBdsNavigation)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaPhuongXaNavigation)
                        .ThenInclude(p => p!.MaQuanHuyenNavigation)
                            .ThenInclude(q => q!.MaTinhNavigation)
                .Include(t => t.MaNguoiDangNavigation)
                .FirstOrDefaultAsync(t => t.MaTin == listingId, ct);
            if (listing == null) return null;
            return SalerDealMatcher.BuildOfferFromListing(listing);
        }

        if (offerKey.StartsWith("CRAWL_", StringComparison.Ordinal)
            && long.TryParse(offerKey.AsSpan("CRAWL_".Length), out var crawlId))
        {
            var row = await db.DuLieuThuThaps
                .AsNoTracking()
                .Include(d => d.MaNguonNavigation)
                .FirstOrDefaultAsync(d => d.MaDuLieu == crawlId && d.TrangThaiXuLy != "REJECTED", ct);
            if (row == null) return null;
            return SalerDealMatcher.BuildOfferFromCrawledPost(row, provinces, wards);
        }

        return null;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnlockMatchedDeal(
        [FromBody] UnlockMatchedDealInput? input,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var demandKey = (input?.DemandKey ?? string.Empty).Trim();
        var offerKey = (input?.OfferKey ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(demandKey) || string.IsNullOrEmpty(offerKey))
            return BadRequest(new { success = false, message = "Thiếu mã cặp kèo cần mở khóa." });

        var (provinces, wards, wardByKey, distByKey, provByKey) = await GetGeoCatalogFullAsync(ct);
        var benchmark = await GetValuationBenchmarkAsync(ct);

        var buyer = await LoadSingleBuyerByKeyAsync(userId, demandKey, provinces, wards, ct);
        var offer = await LoadSingleOfferByKeyAsync(offerKey, provinces, wards, ct);

        if (buyer == null || offer == null)
            return NotFound(new { success = false, message = "Không tìm thấy cặp kèo khớp trong dữ liệu hiện tại." });

        ResolveGeoIds(offer, wardByKey, distByKey, provByKey);
        SalerDealMatcher.ApplyAiValuationBenchmark(offer, benchmark);
        var scored = SalerDealMatcher.ScoreMatchDetailed(buyer, offer);
        var matchScore = scored.Score;
        IReadOnlyList<string>? reasons = scored.Reasons;

        var res = await dealUnlock.UnlockMatchedDealAsync(
            userId,
            User.IsInRole("Admin"),
            buyer,
            offer,
            matchScore,
            reasons,
            ct);

        if (!res.Success || res.Referral == null || res.DualPitch == null)
        {
            return Json(new
            {
                success = false,
                errorCode = res.ErrorCode,
                currentBalance = res.CurrentBalance,
                message = res.Message ?? "Không thể mở khóa kèo match."
            });
        }

        var r = res.Referral;
        return Json(new
        {
            success = true,
            alreadyUnlocked = res.AlreadyUnlocked,
            feeCharged = res.FeeCharged,
            currentBalance = res.CurrentBalance,
            message = res.Message,
            referralId = r.Id,
            dealCode = r.DealCode,
            status = r.Status,
            buyerName = r.BuyerName,
            buyerPhone = r.BuyerPhone,
            buyerZaloUrl = SalerDealMatcher.BuildZaloUrl(r.BuyerPhone),
            buyerFbUrl = buyer.FacebookProfileUrl,
            buyerPostUrl = buyer.OriginalPostUrl,
            sellerName = r.SellerName,
            sellerPhone = r.SellerPhone,
            sellerZaloUrl = SalerDealMatcher.BuildZaloUrl(r.SellerPhone),
            sellerListingUrl = r.OriginalOfferUrl,
            analysisSummary = res.DualPitch.AnalysisSummary,
            isCompetitorInterception = res.DualPitch.IsCompetitorInterception,
            competitorChannelName = res.DualPitch.CompetitorChannelName,
            sellerPitch = res.DualPitch.SellerPitch,
            buyerPitch = res.DualPitch.BuyerPitch
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateUnlockedDealStatus(long id, string status, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var referral = await db.SaleDealReferrals.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (referral == null) return NotFound();
        if (referral.BrokerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        var normalized = (status ?? "UNLOCKED").Trim().ToUpperInvariant();
        if (normalized is not ("UNLOCKED" or "CONFIRMED" or "VIEWED" or "CLOSED_WON" or "CANCELLED"))
            normalized = referral.Status;

        referral.Status = normalized;
        referral.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = $"Đã cập nhật trạng thái kèo {referral.DealCode} → {normalized}.";
        return RedirectToAction(nameof(Index), new { tab = "deals" });
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CauHinhExtension(CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var apiKey = await saleRadar.TryGetVisibleApiKeyAsync(userId, ct);
        var channels = await db.SaleWatchChannels
            .AsNoTracking()
            .Where(c => c.OwnerUserId == userId)
            .OrderByDescending(c => c.IsActive)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);

        var vm = new SaleRadarIndexViewModel
        {
            ExtensionApiKey = apiKey,
            Channels = channels
        };
        return View(vm);
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegenerateExtensionKey(CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        await saleRadar.CreateOrRotateApiKeyAsync(userId, ct);
        TempData["SuccessMessage"] = "Đã tạo API Key mới cho Chrome Extension. Hãy copy và dán vào tiện ích trên trình duyệt Chrome của bạn.";
        var referer = Request?.Headers.Referer.ToString() ?? string.Empty;
        if (referer.Contains("CauHinhExtension", StringComparison.OrdinalIgnoreCase)
            || (Request?.HasFormContentType == true && string.Equals(Request.Form["returnTo"], "extension", StringComparison.OrdinalIgnoreCase)))
        {
            return RedirectToAction(nameof(CauHinhExtension));
        }
        return RedirectToAction(nameof(Index), new { tab = "channels" });
    }
}
