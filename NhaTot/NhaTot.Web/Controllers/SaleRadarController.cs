using System.Security.Claims;
using System.Text;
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
    IMultiSourcePlaywrightCrawler crawler) : Controller
{
    private const int PageSize = 15;
    private static readonly object _geoCacheLock = new();
    private static (IReadOnlyList<string> Provinces, IReadOnlyList<WardCandidate> Wards, DateTime LoadedAtUtc)? _geoCache;

    private async Task<(IReadOnlyList<string> Provinces, IReadOnlyList<WardCandidate> Wards)> GetGeoCatalogAsync(CancellationToken ct)
    {
        lock (_geoCacheLock)
        {
            if (_geoCache is { } cached && DateTime.UtcNow - cached.LoadedAtUtc < TimeSpan.FromMinutes(15))
                return (cached.Provinces, cached.Wards);
        }

        var provinces = await db.TinhThanhs
            .AsNoTracking()
            .Where(t => t.TenTinh != null)
            .Select(t => t.TenTinh!)
            .ToListAsync(ct);

        var wards = await db.PhuongXas
            .AsNoTracking()
            .Include(w => w.MaQuanHuyenNavigation)
                .ThenInclude(q => q!.MaTinhNavigation)
            .Where(w => w.TenPhuongXa != null)
            .Select(w => new WardCandidate(
                w.TenPhuongXa!,
                w.MaQuanHuyenNavigation != null && w.MaQuanHuyenNavigation.MaTinhNavigation != null
                    ? w.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh
                    : null,
                w.MaQuanHuyenNavigation != null ? w.MaQuanHuyenNavigation.TenQuanHuyen : null))
            .ToListAsync(ct);

        lock (_geoCacheLock)
        {
            _geoCache = (provinces, wards, DateTime.UtcNow);
        }
        return (provinces, wards);
    }

    private long GetCurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(raw, out var id) ? id : 0;
    }

    private async Task<(IReadOnlyList<string> Provinces, IReadOnlyList<WardCandidate> Wards, List<SalerBuyerDemandDto> Buyers, List<SalerSellerOfferDto> Offers, List<SalerDealPairDto> Deals)> LoadSalerWorkspaceDataAsync(
        long userId,
        CancellationToken ct)
    {
        var (provinces, wards) = await GetGeoCatalogAsync(ct);

        var commentLeads = await db.SocialCommentLeads
            .AsNoTracking()
            .Include(l => l.ChannelNavigation)
            .Where(l => l.OwnerUserId == userId)
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.IntentScore)
            .Take(120)
            .ToListAsync(ct);

        var demandIds = await db.DuLieuThuThaps
            .AsNoTracking()
            .Where(d => d.TrangThaiXuLy != "REJECTED" && d.LoaiNoiDungDaDuyet == "DEMAND")
            .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
            .ThenByDescending(d => d.NgayThuThap)
            .ThenByDescending(d => d.MaDuLieu)
            .Select(d => d.MaDuLieu)
            .Take(60)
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
                    LoaiGiaoDichDaDuyet = d.LoaiGiaoDichDaDuyet,
                    NgayDangNguon = d.NgayDangNguon,
                    NgayThuThap = d.NgayThuThap,
                    MaNguonNavigation = d.MaNguonNavigation != null
                        ? new NguonDuLieu { TenNguon = d.MaNguonNavigation.TenNguon }
                        : null
                })
                .ToListAsync(ct))
                .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
                .ThenByDescending(d => d.NgayThuThap)
                .ThenByDescending(d => d.MaDuLieu)
                .ToList();

        var now = DateTime.UtcNow;
        var approvedListings = await db.TinDangs
            .AsNoTracking()
            .Where(t => t.TrangThai == "APPROVED"
                && t.ClosedAtUtc == null
                && (!t.NgayHetHan.HasValue || t.NgayHetHan > now))
            .OrderByDescending(t => t.NgayDang)
            .Take(80)
            .Select(t => new TinDang
            {
                MaTin = t.MaTin,
                TieuDe = t.TieuDe,
                GiaRaoVnd = t.GiaRaoVnd,
                LoaiGiaoDich = t.LoaiGiaoDich,
                NgayDang = t.NgayDang,
                MaBdsNavigation = t.MaBdsNavigation == null ? null : new BatDongSan
                {
                    DienTichDat = t.MaBdsNavigation.DienTichDat,
                    DienTichSuDung = t.MaBdsNavigation.DienTichSuDung,
                    MaLoaiBdsNavigation = t.MaBdsNavigation.MaLoaiBdsNavigation == null ? null : new LoaiBd
                    {
                        TenLoaiBds = t.MaBdsNavigation.MaLoaiBdsNavigation.TenLoaiBds
                    },
                    MaPhuongXaNavigation = t.MaBdsNavigation.MaPhuongXaNavigation == null ? null : new PhuongXa
                    {
                        TenPhuongXa = t.MaBdsNavigation.MaPhuongXaNavigation.TenPhuongXa,
                        MaQuanHuyenNavigation = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation == null ? null : new QuanHuyen
                        {
                            TenQuanHuyen = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.TenQuanHuyen,
                            MaTinhNavigation = t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinhNavigation == null ? null : new TinhThanh
                            {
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
                && (d.LoaiNoiDungDaDuyet == "OFFER" || string.IsNullOrEmpty(d.LoaiNoiDungDaDuyet)))
            .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
            .ThenByDescending(d => d.NgayThuThap)
            .ThenByDescending(d => d.MaDuLieu)
            .Select(d => d.MaDuLieu)
            .Take(120)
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
                    LoaiGiaoDichDaDuyet = d.LoaiGiaoDichDaDuyet,
                    NgayDangNguon = d.NgayDangNguon,
                    NgayThuThap = d.NgayThuThap,
                    MaNguonNavigation = d.MaNguonNavigation != null
                        ? new NguonDuLieu { TenNguon = d.MaNguonNavigation.TenNguon }
                        : null
                })
                .ToListAsync(ct))
                .OrderByDescending(d => d.NgayDangNguon ?? d.NgayThuThap)
                .ThenByDescending(d => d.NgayThuThap)
                .ThenByDescending(d => d.MaDuLieu)
                .ToList();

        var buyers = new List<SalerBuyerDemandDto>(commentLeads.Count + demandPosts.Count);
        foreach (var lead in commentLeads)
            buyers.Add(SalerDealMatcher.BuildBuyerFromComment(lead, provinces, wards));
        foreach (var row in demandPosts)
        {
            if (!SalerDealMatcher.IsGenuineBuyerDemand(row.TieuDe, row.NoiDungGoc))
                continue;
            buyers.Add(SalerDealMatcher.BuildBuyerFromDemandPost(row, provinces, wards));
        }

        var offers = new List<SalerSellerOfferDto>(approvedListings.Count + crawledOffers.Count);
        foreach (var listing in approvedListings)
            offers.Add(SalerDealMatcher.BuildOfferFromListing(listing));
        foreach (var row in crawledOffers)
        {
            if (SalerDealMatcher.IsSocialDirectoryNoise(row.TieuDe, row.NoiDungGoc))
                continue;
            if (SalerDealMatcher.IsGenuineBuyerDemand(row.TieuDe, row.NoiDungGoc))
                continue;
            offers.Add(SalerDealMatcher.BuildOfferFromCrawledPost(row, provinces, wards));
        }

        var activeBuyers = buyers.Where(b => !string.Equals(b.Status, "IGNORED", StringComparison.OrdinalIgnoreCase)).ToList();
        var deals = SalerDealMatcher.MatchDeals(activeBuyers, offers, minScore: 55, maxOffersPerBuyer: 3);
        return (provinces, wards, buyers, offers, deals);
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? tab = "deals",
        long? channelId = null,
        string? status = "ALL",
        bool onlyWithPhone = false,
        string? q = null,
        string? offerSource = "ALL",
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

        var normalizedOfferSource = (offerSource ?? "ALL").Trim().ToUpperInvariant();
        if (normalizedOfferSource is not ("ALL" or "WEB" or "EXTERNAL"))
            normalizedOfferSource = "ALL";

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

        var apiKey = await saleRadar.TryGetVisibleApiKeyAsync(userId, ct);

        var (_, _, allBuyers, allOffers, allDeals) = await LoadSalerWorkspaceDataAsync(userId, ct);

        var matchCounts = allDeals.ToDictionary(d => d.Buyer.DemandKey, d => d.MatchedOffers.Count, StringComparer.Ordinal);

        bool MatchesBuyerFilter(SalerBuyerDemandDto b)
        {
            if (channelId.HasValue && channelId.Value > 0 && b.ChannelId != channelId.Value)
                return false;
            if (normalizedStatus != "ALL" && !string.Equals(b.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase))
                return false;
            if (onlyWithPhone && string.IsNullOrWhiteSpace(b.BuyerPhone))
                return false;
            if (!string.IsNullOrEmpty(normQuery))
            {
                var hay = SalerDealMatcher.NormalizeKey($"{b.BuyerName} {b.BuyerPhone} {b.SummaryText} {b.PostTitle} {b.Province} {b.Ward} {b.PropertyType}");
                if (!hay.Contains(normQuery, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        bool MatchesOfferFilter(SalerSellerOfferDto o)
        {
            if (normalizedOfferSource == "WEB" && !o.ListingId.HasValue)
                return false;
            if (normalizedOfferSource == "EXTERNAL" && !o.SourceDataId.HasValue)
                return false;
            if (onlyWithPhone && string.IsNullOrWhiteSpace(o.SellerPhone))
                return false;
            if (!string.IsNullOrEmpty(normQuery))
            {
                var hay = SalerDealMatcher.NormalizeKey($"{o.Title} {o.SellerName} {o.SellerPhone} {o.Province} {o.Ward} {o.PropertyType} {o.SourceLabel}");
                if (!hay.Contains(normQuery, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        var filteredDeals = allDeals.Where(d => MatchesBuyerFilter(d.Buyer)).ToList();
        var filteredBuyers = allBuyers
            .Where(MatchesBuyerFilter)
            .OrderByDescending(b => b.CreatedAtUtc)
            .ThenByDescending(b => matchCounts.GetValueOrDefault(b.DemandKey, 0) > 0)
            .ThenByDescending(b => !string.IsNullOrWhiteSpace(b.BuyerPhone))
            .ToList();
        var filteredOffers = allOffers
            .Where(MatchesOfferFilter)
            .OrderByDescending(o => o.CreatedAtUtc)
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

        var legacyLeads = await db.SocialCommentLeads
            .AsNoTracking()
            .Include(l => l.ChannelNavigation)
            .Where(l => l.OwnerUserId == userId)
            .OrderByDescending(l => l.CreatedAtUtc)
            .Take(15)
            .ToListAsync(ct);

        var vm = new SaleRadarIndexViewModel
        {
            PlanStatus = planStatus,
            Channels = channels,
            Leads = legacyLeads,
            RecentLogs = logs,
            ExtensionApiKey = User.IsInRole("Admin") ? apiKey : null,
            ActiveTab = activeTab,
            FilterChannelId = channelId,
            FilterStatus = normalizedStatus,
            OnlyWithPhone = onlyWithPhone,
            SearchQuery = cleanQuery,
            OfferSourceFilter = normalizedOfferSource,
            TotalBuyerDemandsCount = allBuyers.Count,
            TotalSellerOffersCount = allOffers.Count,
            TotalMatchedDealsCount = allDeals.Count,
            DealPairs = pagedDeals,
            BuyerDemands = pagedBuyers,
            SellerOffers = pagedOffers,
            LeadMatchCountByKey = matchCounts,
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
                    ["offerSource"] = normalizedOfferSource != "ALL" ? normalizedOfferSource : ""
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
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var normalizedStatus = (status ?? "ALL").Trim().ToUpperInvariant();
        var normQuery = SalerDealMatcher.NormalizeKey(q);
        var (_, _, allBuyers, _, allDeals) = await LoadSalerWorkspaceDataAsync(userId, ct);
        var dealMap = allDeals.ToDictionary(d => d.Buyer.DemandKey, d => d, StringComparer.Ordinal);

        var rows = allBuyers.Where(b =>
        {
            if (normalizedStatus != "ALL" && !string.Equals(b.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase))
                return false;
            if (onlyWithPhone && string.IsNullOrWhiteSpace(b.BuyerPhone))
                return false;
            if (!string.IsNullOrEmpty(normQuery))
            {
                var hay = SalerDealMatcher.NormalizeKey($"{b.BuyerName} {b.BuyerPhone} {b.SummaryText} {b.PostTitle} {b.Province} {b.Ward}");
                if (!hay.Contains(normQuery, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }).ToList();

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

        var cleanKeyword = string.IsNullOrWhiteSpace(keyword) ? "nhà đất" : keyword.Trim();
        var cleanProvince = string.IsNullOrWhiteSpace(province) ? "Nghệ An" : province.Trim();
        var limit = count is 20 or 50 or 100 ? count : 20;

        var report = await crawler.RunAsync(new MultiSourceCrawlRequest(
            Keyword: cleanKeyword,
            Province: cleanProvince,
            TransactionType: "BAN",
            Sources: selectedSources,
            MaxItemsPerSource: limit,
            AutoApproveClean: true,
            DemandOnly: demandOnly,
            CustomFacebookUrls: fbUrls.Length > 0 ? fbUrls : null), ct);

        var dupCount = report.Sources.Sum(s => s.Duplicate);
        db.SaleRadarScanLogs.Add(new SaleRadarScanLog
        {
            OwnerUserId = userId,
            TriggerType = "SALER_CRAWL",
            Status = "COMPLETED",
            PostsScanned = report.TotalDiscovered,
            CommentsDiscovered = report.TotalDiscovered,
            LeadsInserted = report.TotalInserted,
            DuplicateCount = dupCount,
            FilteredOutCount = report.TotalFilteredOut,
            Summary = $"Phát hiện {report.TotalDiscovered} = Mới {report.TotalInserted} + Trùng {dupCount} + Lọc nhiễu {report.TotalFilteredOut}",
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = $"Đã quét xong {string.Join(", ", selectedSources)}: Phát hiện {report.TotalDiscovered} tin = Mới {report.TotalInserted} + Trùng {dupCount} + Lọc nhiễu {report.TotalFilteredOut}.";
        return RedirectToAction(nameof(Index), new { tab = demandOnly ? "buyers" : "offers" });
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
            MaxPostsPerScan = Math.Clamp(maxPostsPerScan, 3, 20),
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
        return RedirectToAction(nameof(Index), new { tab = "deals", channelId = id });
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateLeadStatus(
        long id,
        string status,
        string? notes = null,
        string? returnTab = null,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var lead = await db.SocialCommentLeads.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lead == null) return NotFound();
        if (lead.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        var normalized = (status ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized is "NEW" or "CONTACTED" or "VIEWING" or "CLOSED" or "IGNORED")
        {
            lead.Status = normalized;
            if (notes != null)
            {
                var trimmed = notes.Trim();
                lead.Notes = trimmed.Length > 500 ? trimmed[..500] : trimmed;
            }
            await db.SaveChangesAsync(ct);
        }

        if (string.Equals(Request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
        {
            return Json(new { success = true, id = lead.Id, status = lead.Status, notes = lead.Notes ?? "" });
        }

        TempData["SuccessMessage"] = $"Đã lưu trạng thái \"{lead.CommenterName}\" → {lead.Status}.";
        var targetTab = returnTab is "deals" or "buyers" or "offers" or "channels" ? returnTab : "buyers";
        return RedirectToAction(nameof(Index), new { tab = targetTab });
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
        return RedirectToAction(nameof(Index), new { tab = "channels" });
    }
}
