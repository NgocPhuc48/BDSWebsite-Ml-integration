using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Playwright;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Crawler;

public sealed class MultiSourcePlaywrightCrawler(
    NhaTotDbContext db,
    CrawlExtractionService extraction,
    IMatchingNotificationService matching,
    RealEstatePostClassifierService classifier,
    IConfiguration configuration,
    ILogger<MultiSourcePlaywrightCrawler> logger) : IMultiSourcePlaywrightCrawler
{
    private sealed record SourceDefinition(
        string Key,
        string Name,
        string BaseUrl,
        string AllowedDomains,
        string SourceType);

    private sealed record CrawledItemCandidate(
        string? ExternalId,
        string Url,
        string Title,
        string Content,
        string? AuthorName,
        string? PropertyTypeHint,
        string? ProvinceHint,
        string? WardHint,
        string? PriceTextHint,
        decimal? ExactPriceHint,
        decimal? AreaHint,
        string? PhoneHint,
        string RawJson,
        DateTime? PostedAtUtc);

    /// <summary>Tạo URL tìm kiếm Nhà Tốt luôn kèm sắp xếp tin mới nhất (sp=0).</summary>
    public static string BuildNhaTotSearchUrl(string txSlug, string provinceSlug, string? keyword, int pageNo = 1)
    {
        var queryParts = new List<string> { "sp=0" };
        var kwNorm = RealEstateTextExtractor.Normalize(keyword ?? "");
        var isGenericKeyword = string.IsNullOrWhiteSpace(kwNorm)
            || kwNorm is "nha dat" or "bat dong san" or "mua ban nha dat" or "mua ban bat dong san" or "cho thue nha dat" or "cho thue bat dong san";
        if (!isGenericKeyword)
            queryParts.Add($"q={Uri.EscapeDataString(keyword!.Trim())}");
        if (pageNo > 1)
            queryParts.Add($"page={pageNo}");
        return $"https://www.nhatot.com/{txSlug}-{provinceSlug}?{string.Join("&", queryParts)}";
    }

    /// <summary>Tạo URL tìm kiếm Batdongsan luôn kèm bộ lọc Tin mới nhất (sortValue=1).</summary>
    public static string BuildBatdongsanSearchUrl(string txSlug, string provinceSlug, string? keyword, int pageNo = 1)
    {
        var basePath = $"https://batdongsan.com.vn/{txSlug}-{provinceSlug}";
        var kwNorm = RealEstateTextExtractor.Normalize(keyword ?? "");
        var isGenericKeyword = string.IsNullOrWhiteSpace(kwNorm)
            || kwNorm is "mua ban nha dat" or "mua ban bat dong san" or "cho thue nha dat" or "cho thue bat dong san";
        var querySuffix = !isGenericKeyword
            ? $"?k={Uri.EscapeDataString(keyword!.Trim())}&sortValue=1"
            : "?sortValue=1";
        return pageNo <= 1
            ? $"{basePath}{querySuffix}"
            : $"{basePath}/p{pageNo}{querySuffix}";
    }

    /// <summary>Tạo URL tìm kiếm video TikTok theo từ khóa.</summary>
    public static string BuildTikTokSearchUrl(string query)
        => $"https://www.tiktok.com/search/video?q={Uri.EscapeDataString((query ?? "").Trim())}";

    private static readonly Dictionary<string, SourceDefinition> SourceCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nhatot"] = new("nhatot", "NhaTot.com (Playwright)", "https://www.nhatot.com", "nhatot.com,www.nhatot.com", "PLAYWRIGHT_WEB"),
        ["batdongsan"] = new("batdongsan", "Batdongsan.com.vn (Playwright)", "https://batdongsan.com.vn", "batdongsan.com.vn,www.batdongsan.com.vn", "PLAYWRIGHT_WEB"),
        ["tiktok"] = new("tiktok", "TikTok (Playwright)", "https://www.tiktok.com", "tiktok.com,www.tiktok.com", "PLAYWRIGHT_SOCIAL"),
        ["facebook"] = new("facebook", "Facebook (Playwright)", "https://www.facebook.com", "facebook.com,www.facebook.com,m.facebook.com", "PLAYWRIGHT_SOCIAL")
    };

    private static readonly string[] BlockedResourceTypes = ["image", "media", "font"];

    public async Task<MultiSourceCrawlReport> RunForJobAsync(CrawlJob job, CancellationToken ct = default)
    {
        var provinceName = job.ProvinceId.HasValue
            ? await db.TinhThanhs.AsNoTracking()
                .Where(t => t.MaTinh == job.ProvinceId.Value)
                .Select(t => t.TenTinh)
                .FirstOrDefaultAsync(ct)
            : null;
        var wardName = job.WardId.HasValue
            ? await db.PhuongXas.AsNoTracking()
                .Where(w => w.MaPhuongXa == job.WardId.Value)
                .Select(w => w.TenPhuongXa)
                .FirstOrDefaultAsync(ct)
            : null;
        var propertyTypeName = job.PropertyTypeId.HasValue
            ? await db.LoaiBds.AsNoTracking()
                .Where(l => l.MaLoaiBds == job.PropertyTypeId.Value)
                .Select(l => l.TenLoaiBds)
                .FirstOrDefaultAsync(ct)
            : null;

        var keyword = BuildCompactSearchKeyword(
            job.TransactionType,
            propertyTypeName,
            wardName,
            provinceName ?? "Nghệ An");

        var configuredSources = configuration.GetSection("MultiSourceCrawler:Sources").Get<string[]>();
        var maxPerSource = configuration.GetValue<int?>("MultiSourceCrawler:MaxItemsPerSource") ?? 15;
        var autoApprove = configuration.GetValue<bool?>("MultiSourceCrawler:AutoApproveCleanItems") ?? true;

        return await RunAsync(new MultiSourceCrawlRequest(
            Keyword: keyword,
            Province: string.IsNullOrWhiteSpace(provinceName) ? "Nghệ An" : provinceName,
            TransactionType: string.IsNullOrWhiteSpace(job.TransactionType) ? "BAN" : job.TransactionType,
            PropertyTypeId: job.PropertyTypeId,
            Sources: configuredSources is { Length: > 0 } ? configuredSources : ["nhatot", "batdongsan", "tiktok", "facebook"],
            MaxItemsPerSource: Math.Clamp(maxPerSource, 1, 50),
            AutoApproveClean: autoApprove,
            JobId: job.Id), ct);
    }

    public async Task<MultiSourceCrawlReport> RunAsync(MultiSourceCrawlRequest request, CancellationToken ct = default)
    {
        var selectedKeys = (request.Sources is { Count: > 0 }
                ? request.Sources
                : ["nhatot", "batdongsan", "tiktok", "facebook"])
            .Where(k => SourceCatalog.ContainsKey(k.Trim()))
            .Select(k => k.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var summaries = new List<SourceCrawlSummary>();
        var catalog = await extraction.LoadCatalogAsync(ct);
        var nlpModel = await classifier.GetModelAsync(ct);
        var headless = configuration.GetValue<bool?>("MultiSourceCrawler:Headless") ?? true;

        IPlaywright? playwright = null;
        try
        {
            playwright = await Playwright.CreateAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không khởi tạo được Playwright runtime. Hãy cài trình duyệt Playwright (playwright install chromium).");
            foreach (var key in selectedKeys)
            {
                var def = SourceCatalog[key];
                summaries.Add(new SourceCrawlSummary(key, def.Name, "FAILED", 0, 0, 0, 0, 0,
                    "Playwright chưa sẵn sàng trên máy: " + ex.Message));
            }
            return new MultiSourceCrawlReport(request.JobId, request.Keyword, summaries, 0, 0, 0, 0);
        }

        try
        {
            foreach (var key in selectedKeys)
            {
                if (ct.IsCancellationRequested) break;
                var summary = await RunSingleSourceAsync(playwright, SourceCatalog[key], request, catalog, nlpModel, headless, ct);
                summaries.Add(summary);
            }
        }
        finally
        {
            playwright.Dispose();
        }

        return new MultiSourceCrawlReport(
            JobId: request.JobId,
            Keyword: request.Keyword,
            Sources: summaries,
            TotalDiscovered: summaries.Sum(s => s.Discovered),
            TotalInserted: summaries.Sum(s => s.Inserted),
            TotalAutoApproved: summaries.Sum(s => s.AutoApproved),
            TotalMatched: summaries.Sum(s => s.Matched),
            TotalFilteredOut: summaries.Sum(s => s.FilteredOut));
    }

    public async Task<MultiSourceCrawlReport> CrawlForTrainingAsync(
        IReadOnlyList<string> provinces,
        IReadOnlyList<string> sources,
        int maxPagesPerProvince = 3,
        CancellationToken ct = default)
    {
        var allowedSources = (sources ?? [])
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => s is "nhatot" or "batdongsan")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (allowedSources.Count == 0)
            allowedSources = ["nhatot", "batdongsan"];

        var targetProvinces = (provinces ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (targetProvinces.Count == 0)
            targetProvinces = ["Nghệ An"];

        var clampedPages = Math.Clamp(maxPagesPerProvince, 1, 10);
        var maxItemsPerSource = Math.Clamp(clampedPages * 25, 20, 250);
        var allSummaries = new List<SourceCrawlSummary>();

        foreach (var province in targetProvinces)
        {
            if (ct.IsCancellationRequested) break;

            var report = await RunAsync(new MultiSourceCrawlRequest(
                Keyword: "",
                Province: province,
                TransactionType: "BAN",
                PropertyTypeId: null,
                Sources: allowedSources,
                MaxItemsPerSource: maxItemsPerSource,
                AutoApproveClean: true,
                JobId: null,
                MaxPages: clampedPages,
                TrainingOnly: true), ct);

            foreach (var s in report.Sources)
            {
                var labeledName = targetProvinces.Count > 1
                    ? $"{s.SourceName} ({province})"
                    : s.SourceName;
                allSummaries.Add(s with { SourceName = labeledName });
            }
        }

        return new MultiSourceCrawlReport(
            JobId: null,
            Keyword: $"ML Training ({string.Join(", ", targetProvinces)})",
            Sources: allSummaries,
            TotalDiscovered: allSummaries.Sum(s => s.Discovered),
            TotalInserted: allSummaries.Sum(s => s.Inserted),
            TotalAutoApproved: allSummaries.Sum(s => s.AutoApproved),
            TotalMatched: allSummaries.Sum(s => s.Matched));
    }

    public async Task<MultiSourceCrawlReport> CrawlDemandForListingAsync(
        long listingId,
        IReadOnlyList<string>? sources = null,
        int maxItemsPerSource = 15,
        CancellationToken ct = default)
    {
        var listing = await db.TinDangs.AsNoTracking()
            .Include(t => t.MaBdsNavigation)
                .ThenInclude(b => b!.MaLoaiBdsNavigation)
            .Include(t => t.MaBdsNavigation)
                .ThenInclude(b => b!.MaPhuongXaNavigation)
                    .ThenInclude(w => w!.MaQuanHuyenNavigation)
                        .ThenInclude(q => q!.MaTinhNavigation)
            .FirstOrDefaultAsync(t => t.MaTin == listingId, ct);

        if (listing == null)
        {
            return new MultiSourceCrawlReport(null, "", Array.Empty<SourceCrawlSummary>(), 0, 0, 0, 0);
        }

        var prop = listing.MaBdsNavigation;
        var ward = prop?.MaPhuongXaNavigation;
        var district = ward?.MaQuanHuyenNavigation;
        var provinceName = district?.MaTinhNavigation?.TenTinh;
        if (string.IsNullOrWhiteSpace(provinceName))
            provinceName = "Nghệ An";
        provinceName = StripProvincePrefix(provinceName) ?? "Nghệ An";

        var areaName = district?.TenQuanHuyen ?? ward?.TenPhuongXa;
        var typeName = prop?.MaLoaiBdsNavigation?.TenLoaiBds;
        var tx = string.IsNullOrWhiteSpace(listing.LoaiGiaoDich) ? "BAN" : listing.LoaiGiaoDich.Trim();
        var keyword = BuildDemandSearchKeyword(tx, typeName, areaName, provinceName);

        var socialSources = (sources ?? [])
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => s is "facebook" or "tiktok")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (socialSources.Count == 0)
            socialSources = ["facebook", "tiktok"];

        var report = await RunAsync(new MultiSourceCrawlRequest(
            Keyword: keyword,
            Province: provinceName,
            TransactionType: tx,
            PropertyTypeId: prop?.MaLoaiBds,
            Sources: socialSources,
            MaxItemsPerSource: Math.Clamp(maxItemsPerSource, 5, 30),
            AutoApproveClean: true,
            JobId: null,
            MaxPages: 1,
            TrainingOnly: false,
            DemandOnly: true), ct);

        await matching.OnListingApprovedOrOptedInAsync(listingId, ct);
        return report;
    }

    private async Task<SourceCrawlSummary> RunSingleSourceAsync(
        IPlaywright playwright,
        SourceDefinition def,
        MultiSourceCrawlRequest request,
        CrawlExtractionCatalog catalog,
        RealEstateTextClassifierModel nlpModel,
        bool headless,
        CancellationToken ct)
    {
        var source = await EnsureSourceAsync(def, ct);
        var run = new CrawlRun
        {
            SourceId = source.MaNguon,
            TriggerType = request.TrainingOnly ? "ML_TRAINING_PW" : request.DemandOnly ? "DEMAND_SOCIAL_PW" : (request.JobId.HasValue ? "ON_DEMAND_PW" : "MANUAL_PW"),
            Status = "RUNNING",
            StartedAtUtc = DateTime.UtcNow
        };
        db.CrawlRuns.Add(run);
        await db.SaveChangesAsync(ct);

        var discovered = 0;
        var inserted = 0;
        var duplicate = 0;
        var filteredOut = 0;
        var autoApproved = 0;
        var matched = 0;

        try
        {
            var effectiveMax = request.TrainingOnly
                ? Math.Clamp(request.MaxItemsPerSource, 1, 250)
                : Math.Clamp(request.MaxItemsPerSource <= 0 ? 15 : request.MaxItemsPerSource, 1, 100);
            var boundedRequest = request with { MaxItemsPerSource = effectiveMax };

            var (status, stopReason, candidates) = def.Key switch
            {
                "nhatot" => await CrawlNhaTotAsync(playwright, boundedRequest, headless, ct),
                "batdongsan" => await CrawlBatdongsanAsync(playwright, boundedRequest, headless, ct),
                "tiktok" => await CrawlTikTokAsync(playwright, boundedRequest, headless, ct),
                "facebook" => await CrawlFacebookAsync(playwright, boundedRequest, headless, ct),
                _ => ("FAILED", "Nguồn không được hỗ trợ.", new List<CrawledItemCandidate>())
            };

            discovered = candidates.Count;
            var newEntities = new List<(DuLieuThuThap Entity, PostClassificationResult Cls, bool IsNoiseItem)>();
            var batchContentHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var batchCanonicalHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var batchExtIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ingestBaseUtc = DateTime.UtcNow;
            var freshnessCutoffUtc = ingestBaseUtc.AddDays(-180);
            var noiseSaved = 0;
            var maxNoiseToSave = request.TrainingOnly ? 0 : Math.Clamp(effectiveMax, 5, 25);

            foreach (var item in candidates.OrderByDescending(c => c.PostedAtUtc ?? DateTime.MinValue).Take(Math.Max(effectiveMax * 4, 250)))
            {
                if (ct.IsCancellationRequested) break;
                if (inserted >= effectiveMax) break;
                var canonicalUrl = CrawlImportService.CanonicalUrl(item.Url);
                if (string.IsNullOrWhiteSpace(canonicalUrl) || string.IsNullOrWhiteSpace(item.Content))
                {
                    filteredOut++;
                    continue;
                }
                if (!request.TrainingOnly && item.PostedAtUtc.HasValue && item.PostedAtUtc.Value < freshnessCutoffUtc)
                {
                    filteredOut++;
                    continue;
                }
                if (!IsRelevantRealEstateCandidate(item, request.Province))
                {
                    filteredOut++;
                    continue;
                }

                var isBuyerDemandText = IsLikelyBuyerDemandCandidate(item);
                var cls = nlpModel.Predict(item.Title, item.Content);
                var isNoiseItem = false;
                string? forcedContentLabel = null;

                if (def.Key is "facebook" or "tiktok")
                {
                    var noiseThreshold = request.DemandOnly ? 0.55 : 0.65;
                    if (cls.Label == PostIntentLabel.Noise && cls.NoiseProb >= noiseThreshold)
                    {
                        isNoiseItem = true;
                        forcedContentLabel = "NOISE";
                    }
                    else if (request.DemandOnly && (!isBuyerDemandText || (cls.Label == PostIntentLabel.Offer && cls.OfferProb >= 0.78 && !isBuyerDemandText)))
                    {
                        isNoiseItem = true;
                        forcedContentLabel = cls.Label == PostIntentLabel.Noise ? "NOISE" : "OFFER";
                    }
                }
                else if (request.DemandOnly && !isBuyerDemandText)
                {
                    isNoiseItem = true;
                    forcedContentLabel = "OFFER";
                }

                if (isNoiseItem)
                {
                    if (request.TrainingOnly || noiseSaved >= maxNoiseToSave)
                    {
                        filteredOut++;
                        continue;
                    }
                }

                var canonicalHash = Sha256Hex(canonicalUrl);
                var contentHash = Sha256Hex(item.Content.Normalize().Trim());
                var extId = string.IsNullOrWhiteSpace(item.ExternalId) ? null : item.ExternalId.Trim();
                if (extId is { Length: > 200 }) extId = extId[..200];

                if (batchContentHashes.Contains(contentHash)
                    || batchCanonicalHashes.Contains(canonicalHash)
                    || (extId != null && batchExtIds.Contains(extId)))
                {
                    duplicate++;
                    continue;
                }

                var exists = await db.DuLieuThuThaps.AsNoTracking().AnyAsync(x =>
                    (extId != null && x.MaNguon == source.MaNguon && x.MaTinNguon == extId) ||
                    x.CanonicalUrlHash == canonicalHash ||
                    x.Urltin == canonicalUrl ||
                    x.HashNoiDung == contentHash, ct);

                if (exists)
                {
                    duplicate++;
                    continue;
                }

                batchContentHashes.Add(contentHash);
                batchCanonicalHashes.Add(canonicalHash);
                if (extId != null) batchExtIds.Add(extId);

                var entity = new DuLieuThuThap
                {
                    MaNguon = source.MaNguon,
                    MaTinNguon = extId,
                    Urltin = canonicalUrl.Length > 1500 ? canonicalUrl[..1500] : canonicalUrl,
                    CanonicalUrlHash = canonicalHash,
                    TieuDe = Truncate(string.IsNullOrWhiteSpace(item.Title) ? item.Content : item.Title, 500),
                    NoiDungGoc = item.Content,
                    DuLieuGocJson = item.RawJson,
                    LoaiBdsnguon = Truncate(item.PropertyTypeHint, 100),
                    TinhNguon = Truncate(item.ProvinceHint, 100),
                    PhuongXaNguon = Truncate(item.WardHint, 100),
                    GiaRaoVnd = item.ExactPriceHint.HasValue
                        ? item.ExactPriceHint.Value.ToString("0.##", CultureInfo.InvariantCulture)
                        : null,
                    DienTich = item.AreaHint,
                    HashNoiDung = contentHash,
                    NgayDangNguon = item.PostedAtUtc,
                    NgayThuThap = ingestBaseUtc.AddMilliseconds(-(inserted + noiseSaved)),
                    CrawlRunId = run.Id,
                    TrangThaiXuLy = isNoiseItem ? "NEEDS_REVIEW" : "NEW"
                };

                CrawlExtractionService.Apply(entity, catalog);
                if (!entity.MaLoaiBdsDaDuyet.HasValue)
                {
                    entity.MaLoaiBdsDaDuyet = ResolvePropertyTypeIdFromHint(item.PropertyTypeHint ?? entity.LoaiBdsnguon, catalog)
                        ?? (request.PropertyTypeId.HasValue && request.PropertyTypeId.Value > 0 ? request.PropertyTypeId.Value : null);
                }

                if (!string.IsNullOrWhiteSpace(forcedContentLabel))
                {
                    entity.LoaiNoiDungDaDuyet = forcedContentLabel;
                    if (isNoiseItem)
                        entity.TrangThaiXuLy = "NEEDS_REVIEW";
                }
                else if (isBuyerDemandText)
                {
                    entity.LoaiNoiDungDaDuyet = "DEMAND";
                }
                else if (string.IsNullOrWhiteSpace(entity.LoaiNoiDungDaDuyet) && cls.Label != PostIntentLabel.Noise && cls.Confidence >= 0.68)
                {
                    entity.LoaiNoiDungDaDuyet = cls.Label == PostIntentLabel.Demand ? "DEMAND" : "OFFER";
                }

                if (request.DemandOnly)
                {
                    if (string.IsNullOrWhiteSpace(entity.LoaiNoiDungDaDuyet))
                        entity.LoaiNoiDungDaDuyet = isNoiseItem ? "NOISE" : "DEMAND";
                    if (string.IsNullOrWhiteSpace(entity.LoaiGiaoDichDaDuyet))
                        entity.LoaiGiaoDichDaDuyet = string.IsNullOrWhiteSpace(request.TransactionType) ? "BAN" : request.TransactionType;
                    if (string.IsNullOrWhiteSpace(entity.TinhNguon))
                        entity.TinhNguon = request.Province;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(entity.LoaiNoiDungDaDuyet))
                        entity.LoaiNoiDungDaDuyet = isNoiseItem ? "NOISE" : "OFFER";
                    if (string.IsNullOrWhiteSpace(entity.TinhNguon))
                        entity.TinhNguon = request.Province;
                }

                var lastExtractLog = entity.LichSuXuLyDuLieus.LastOrDefault();
                if (lastExtractLog != null)
                {
                    var noiseTag = isNoiseItem ? $" [Lưu dự phòng {entity.LoaiNoiDungDaDuyet}]" : "";
                    lastExtractLog.ChiTiet = Truncate($"{lastExtractLog.ChiTiet} [NLP: {cls.Label} {cls.Confidence:P0}]{noiseTag}", 500);
                }

                db.DuLieuThuThaps.Add(entity);
                newEntities.Add((entity, cls, isNoiseItem));
                if (isNoiseItem)
                    noiseSaved++;
                else
                    inserted++;
            }

            if (newEntities.Count > 0)
            {
                await db.SaveChangesAsync(ct);
            }

            if (request.AutoApproveClean && newEntities.Count > 0)
            {
                if (request.TrainingOnly)
                {
                    foreach (var (entity, _, isNoiseItem) in newEntities)
                    {
                        if (isNoiseItem || !CanAutoApproveForTraining(entity))
                            continue;

                        entity.TrangThaiXuLy = "APPROVED";
                        entity.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
                        {
                            BuocXuLy = "AUTO_APPROVE_ML_TRAINING",
                            KetQua = "APPROVED",
                            ThoiDiem = DateTime.UtcNow,
                            ChiTiet = $"Tự động duyệt dữ liệu sạch từ {def.Name} cho tập huấn luyện AI (không gửi email ghép)."
                        });
                        autoApproved++;
                    }

                    if (autoApproved > 0)
                    {
                        await db.SaveChangesAsync(ct);
                    }
                }
                else
                {
                    foreach (var (entity, cls, isNoiseItem) in newEntities)
                    {
                        if (isNoiseItem || string.Equals(entity.LoaiNoiDungDaDuyet, "NOISE", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var highConfidenceOrPortal = cls.Label != PostIntentLabel.Noise
                            && (cls.Confidence >= 0.72 || def.Key is "nhatot" or "batdongsan");
                        var approvedCheck = highConfidenceOrPortal
                            && (request.DemandOnly ? CanAutoApproveForDemand(entity) : CanAutoApprove(entity));
                        if (!approvedCheck)
                            continue;

                        entity.TrangThaiXuLy = "APPROVED";
                        entity.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
                        {
                            BuocXuLy = request.DemandOnly ? "AUTO_APPROVE_DEMAND_SOCIAL" : "AUTO_APPROVE_CLEAN",
                            KetQua = "APPROVED",
                            ThoiDiem = DateTime.UtcNow,
                            ChiTiet = request.DemandOnly
                                ? $"Tự động duyệt nhu cầu tìm mua/thuê sạch từ nguồn {def.Name} [NLP: {cls.Label} {cls.Confidence:P0}]."
                                : $"Tự động duyệt bài sạch từ nguồn {def.Name} [NLP: {cls.Label} {cls.Confidence:P0}]."
                        });

                        long? matchedLeadId = null;
                        if (string.Equals(entity.LoaiNoiDungDaDuyet, "DEMAND", StringComparison.OrdinalIgnoreCase))
                        {
                            var lead = await UpsertApprovedDemandLeadAsync(entity, def.Name, ct);
                            await db.SaveChangesAsync(ct);
                            matchedLeadId = lead.MaLead;
                            await matching.OnDemandLeadApprovedAsync(lead.MaLead, ct);
                        }
                        else
                        {
                            await db.SaveChangesAsync(ct);
                            await matching.OnCrawlDataApprovedAsync(entity.MaDuLieu, ct);
                        }

                        autoApproved++;
                        var matchCount = matchedLeadId.HasValue
                            ? await db.MatchResults.AsNoTracking().CountAsync(m => m.LeadId == matchedLeadId.Value, ct)
                            : await db.MatchResults.AsNoTracking().CountAsync(m => m.SourceDataId == entity.MaDuLieu, ct);
                        matched += matchCount;
                    }
                }
            }

            run.Status = status;
            run.StopReason = Truncate(stopReason, 500);
            run.DiscoveredCount = discovered;
            run.InsertedCount = inserted;
            run.DuplicateCount = duplicate;
            run.CompletedAtUtc = DateTime.UtcNow;
            source.LastCrawledAtUtc = DateTime.UtcNow;
            source.LastError = status.StartsWith("STOPPED_", StringComparison.Ordinal) || status == "FAILED"
                ? Truncate(stopReason, 1000)
                : null;
            await db.SaveChangesAsync(ct);

            return new SourceCrawlSummary(def.Key, def.Name, status, discovered, inserted, duplicate, autoApproved, matched, stopReason, filteredOut);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Playwright crawler nguồn {Source} gặp lỗi.", def.Key);
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added && e.Entity != run && e.Entity != source).ToList())
            {
                entry.State = EntityState.Detached;
            }
            run.Status = "FAILED";
            run.ErrorCount = 1;
            run.StopReason = Truncate(ex.Message, 500);
            run.CompletedAtUtc = DateTime.UtcNow;
            source.LastError = Truncate(ex.Message, 1000);
            await db.SaveChangesAsync(CancellationToken.None);
            return new SourceCrawlSummary(def.Key, def.Name, "FAILED", discovered, inserted, duplicate, autoApproved, matched, ex.Message, filteredOut);
        }
    }

    private async Task<(string Status, string? StopReason, List<CrawledItemCandidate> Items)> CrawlNhaTotAsync(
        IPlaywright playwright, MultiSourceCrawlRequest request, bool headless, CancellationToken ct)
    {
        var items = new List<CrawledItemCandidate>();
        var seenListIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var provinceSlug = NormalizeProvinceSlug(request.Province);
        var txSlug = string.Equals(request.TransactionType, "CHO_THUE", StringComparison.OrdinalIgnoreCase)
            ? "thue-bat-dong-san"
            : "mua-ban-bat-dong-san";

        await using var browser = await LaunchBrowserAsync(playwright, headless);
        await using var context = await NewContextAsync(browser);
        var page = await context.NewPageAsync();
        await AttachResourceBlockerAsync(page);

        var autoPages = Math.Clamp((int)Math.Ceiling(request.MaxItemsPerSource / 18.0) + 1, 1, 10);
        var maxPages = Math.Max(Math.Clamp(request.MaxPages, 1, 10), autoPages);
        var keywordPasses = string.IsNullOrWhiteSpace(request.Keyword)
            ? new string?[] { null }
            : new string?[] { request.Keyword, null };
        var freshnessCutoffUtc = DateTime.UtcNow.AddDays(-180);

        foreach (var kwPass in keywordPasses)
        {
            if (ct.IsCancellationRequested || items.Count >= request.MaxItemsPerSource)
                break;

            for (var pageNo = 1; pageNo <= maxPages; pageNo++)
            {
                if (ct.IsCancellationRequested || items.Count >= request.MaxItemsPerSource)
                    break;

                var pageUrl = BuildNhaTotSearchUrl(txSlug, provinceSlug, kwPass, pageNo);

                await page.GotoAsync(pageUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 40_000 });
                await page.WaitForTimeoutAsync(pageNo == 1 ? 2000 : 1200);
                if (pageNo == 1)
                {
                    await TrySelectNewestNhaTotSortAsync(page, ct);
                }

                var html = await page.ContentAsync();
                var title = await page.TitleAsync();
                var blockReason = await DetectAuthOrCaptchaAsync(page, html, title, page.Url);
                if (blockReason != null)
                    return (blockReason.Value.Status, blockReason.Value.Message, items);

                var addedOnPage = 0;
                var nextDataJson = await page.EvaluateAsync<string?>(@"() => document.getElementById('__NEXT_DATA__')?.textContent || null");
                if (!string.IsNullOrWhiteSpace(nextDataJson))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(nextDataJson);
                        var ads = FindJsonArrayByProperty(doc.RootElement, "ads", "list_id");
                        if (ads.HasValue)
                        {
                            foreach (var ad in ads.Value.EnumerateArray())
                            {
                                var listId = ReadJsonString(ad, "list_id");
                                var subject = ReadJsonString(ad, "subject");
                                var body = ReadJsonString(ad, "body");
                                var priceText = ReadJsonString(ad, "price_string");
                                var priceNum = ReadJsonDecimal(ad, "price");
                                var area = ReadJsonDecimal(ad, "size");
                                var ward = ReadJsonString(ad, "ward_name");
                                var district = ReadJsonString(ad, "area_name");
                                var region = ReadJsonString(ad, "region_name");
                                var category = ReadJsonString(ad, "category_name");
                                var listTime = ReadJsonLong(ad, "list_time");

                                if (string.IsNullOrWhiteSpace(listId) && string.IsNullOrWhiteSpace(subject))
                                    continue;
                                if (!string.IsNullOrWhiteSpace(listId) && !seenListIds.Add(listId))
                                    continue;
                                if (!IsNhaTotRealEstateCategory(category) || !IsTargetProvince(region, request.Province))
                                    continue;

                                var parsedListUtc = ParseUnixTimestampUtc(listTime);
                                if (!request.TrainingOnly && parsedListUtc.HasValue && parsedListUtc.Value < freshnessCutoffUtc)
                                    continue;

                                var postUrl = !string.IsNullOrWhiteSpace(listId)
                                    ? $"https://www.nhatot.com/mua-ban-bat-dong-san/{listId}.htm"
                                    : pageUrl;
                                var fullText = string.Join(" — ", new[] { subject, priceText, area.HasValue ? $"{area} m2" : null, ward, district, region, body }
                                    .Where(x => !string.IsNullOrWhiteSpace(x)));

                                items.Add(new CrawledItemCandidate(
                                    ExternalId: listId,
                                    Url: postUrl,
                                    Title: subject ?? "Tin Nhà Tốt",
                                    Content: fullText,
                                    AuthorName: ReadJsonString(ad, "account_name"),
                                    PropertyTypeHint: category,
                                    ProvinceHint: region ?? request.Province,
                                    WardHint: ward,
                                    PriceTextHint: priceText,
                                    ExactPriceHint: priceNum,
                                    AreaHint: area,
                                    PhoneHint: null,
                                    RawJson: ad.GetRawText(),
                                    PostedAtUtc: parsedListUtc ?? DateTime.UtcNow));

                                addedOnPage++;
                                if (items.Count >= request.MaxItemsPerSource) break;
                            }
                        }
                    }
                    catch (JsonException) { }
                }

                if (pageNo == 1 && items.Count == 0)
                {
                    var domRows = await page.EvaluateAsync<JsonElement>(@"() => {
                        const links = Array.from(document.querySelectorAll('a[href*="".htm""]'));
                        const out = [];
                        const seen = new Set();
                        for (const a of links) {
                            const href = a.href || '';
                            if (!href.includes('nhatot.com') || seen.has(href)) continue;
                            const text = (a.innerText || '').trim();
                            if (text.length < 15) continue;
                            seen.add(href);
                            out.push({ href, text: text.slice(0, 1500) });
                            if (out.length >= 25) break;
                        }
                        return out;
                    }");

                    var fallbackBaseUtc = DateTime.UtcNow;
                    var domIdx = 0;
                    foreach (var row in domRows.EnumerateArray())
                    {
                        if (items.Count >= request.MaxItemsPerSource) break;
                        var href = ReadJsonString(row, "href");
                        var text = ReadJsonString(row, "text");
                        if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(text)) continue;
                        var idMatch = Regex.Match(href, @"(\d+)\.htm");
                        var lid = idMatch.Success ? idMatch.Groups[1].Value : null;
                        if (lid != null && !seenListIds.Add(lid)) continue;
                        items.Add(new CrawledItemCandidate(
                            ExternalId: lid,
                            Url: href,
                            Title: text.Split('\n')[0],
                            Content: text,
                            AuthorName: null,
                            PropertyTypeHint: null,
                            ProvinceHint: null,
                            WardHint: null,
                            PriceTextHint: null,
                            ExactPriceHint: null,
                            AreaHint: null,
                            PhoneHint: null,
                            RawJson: row.GetRawText(),
                            PostedAtUtc: fallbackBaseUtc.AddMilliseconds(-domIdx++)));
                        addedOnPage++;
                    }
                }

                if (addedOnPage == 0)
                    break;
            }
        }

        items = items
            .OrderByDescending(x => x.PostedAtUtc ?? DateTime.MinValue)
            .Take(request.MaxItemsPerSource)
            .ToList();
        return ("COMPLETED", items.Count == 0 ? "Đã truy cập NhaTot.com nhưng không bóc được tin phù hợp." : null, items);
    }

    private async Task<(string Status, string? StopReason, List<CrawledItemCandidate> Items)> CrawlBatdongsanAsync(
        IPlaywright playwright, MultiSourceCrawlRequest request, bool headless, CancellationToken ct)
    {
        var items = new List<CrawledItemCandidate>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var provinceSlug = NormalizeProvinceSlug(request.Province);
        var txSlug = string.Equals(request.TransactionType, "CHO_THUE", StringComparison.OrdinalIgnoreCase)
            ? "nha-dat-cho-thue"
            : "nha-dat-ban";

        await using var browser = await LaunchBrowserAsync(playwright, headless);
        await using var context = await NewContextAsync(browser);
        var page = await context.NewPageAsync();
        await AttachResourceBlockerAsync(page);

        var autoPages = Math.Clamp((int)Math.Ceiling(request.MaxItemsPerSource / 18.0) + 1, 1, 10);
        var maxPages = Math.Max(Math.Clamp(request.MaxPages, 1, 10), autoPages);
        var bdsFallbackBaseUtc = DateTime.UtcNow;
        var freshnessCutoffUtc = bdsFallbackBaseUtc.AddDays(-180);
        var bdsDomIdx = 0;
        var keywordPasses = string.IsNullOrWhiteSpace(request.Keyword)
            ? new string?[] { null }
            : new string?[] { request.Keyword, null };

        foreach (var kwPass in keywordPasses)
        {
            if (ct.IsCancellationRequested || items.Count >= request.MaxItemsPerSource)
                break;

            for (var pageNo = 1; pageNo <= maxPages; pageNo++)
            {
                if (ct.IsCancellationRequested || items.Count >= request.MaxItemsPerSource)
                    break;

                var pageUrl = BuildBatdongsanSearchUrl(txSlug, provinceSlug, kwPass, pageNo);

                await page.GotoAsync(pageUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 40_000 });
                await page.WaitForTimeoutAsync(pageNo == 1 ? 2500 : 1800);

                var html = await page.ContentAsync();
                var title = await page.TitleAsync();
                var blockReason = await DetectAuthOrCaptchaAsync(page, html, title, page.Url);
                if (blockReason != null)
                    return (blockReason.Value.Status, blockReason.Value.Message, items);

                var domCards = await page.EvaluateAsync<JsonElement>(@"() => {
                    const cards = Array.from(document.querySelectorAll('.js__card, .re__card-full, a.js__product-link-for-product-id'));
                    const out = [];
                    const seen = new Set();
                    for (const c of cards) {
                        const a = c.tagName === 'A' ? c : c.querySelector('a.js__product-link-for-product-id, a[href]');
                        if (!a || !a.href || seen.has(a.href)) continue;
                        seen.add(a.href);
                        const t = (c.querySelector('.re__card-title, h3')?.innerText || a.getAttribute('title') || a.innerText || '').trim();
                        const price = (c.querySelector('.re__card-config-price')?.innerText || '').trim();
                        const area = (c.querySelector('.re__card-config-area')?.innerText || '').trim();
                        const loc = (c.querySelector('.re__card-location')?.innerText || '').trim();
                        const desc = (c.querySelector('.re__card-description')?.innerText || '').trim();
                        const published = (c.querySelector('.re__card-published-info-published-at')?.getAttribute('aria-label')
                            || c.querySelector('.re__card-published-info-published-at')?.innerText || '').trim();
                        const prid = c.getAttribute('prid') || a.getAttribute('data-product-id') || '';
                        const text = [t, price, area, loc, desc].filter(Boolean).join(' — ');
                        if (text.length < 15) continue;
                        out.push({ href: a.href, prid, title: t, text: text.slice(0, 2000), loc, price, area, published });
                        if (out.length >= 30) break;
                    }
                    return out;
                }");

                var addedOnPage = 0;
                foreach (var row in domCards.EnumerateArray())
                {
                    var href = ReadJsonString(row, "href");
                    var text = ReadJsonString(row, "text");
                    if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(text)) continue;

                    var locText = ReadJsonString(row, "loc") ?? "";
                    var targetProvNorm = RealEstateTextExtractor.Normalize(request.Province);
                    var locNorm = RealEstateTextExtractor.Normalize(locText);
                    if (!string.IsNullOrWhiteSpace(locNorm) && !locNorm.Contains(targetProvNorm, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var publishedText = ReadJsonString(row, "published");
                    var parsedPublishedUtc = ParseVietnamesePublishedDateUtc(publishedText);
                    if (!request.TrainingOnly && parsedPublishedUtc.HasValue && parsedPublishedUtc.Value < freshnessCutoffUtc)
                        continue;

                    var prid = ReadJsonString(row, "prid");
                    if (string.IsNullOrWhiteSpace(prid))
                    {
                        var m = Regex.Match(href, @"-pr(\d+)");
                        if (m.Success) prid = m.Groups[1].Value;
                    }

                    var dedupKey = !string.IsNullOrWhiteSpace(prid) ? $"pr:{prid}" : CrawlImportService.CanonicalUrl(href);
                    if (!seenKeys.Add(dedupKey))
                        continue;

                    var priceText = ReadJsonString(row, "price");
                    var wardHint = ExtractWardHintFromLocation(locText);

                    items.Add(new CrawledItemCandidate(
                        ExternalId: prid,
                        Url: href,
                        Title: ReadJsonString(row, "title") ?? text,
                        Content: text,
                        AuthorName: null,
                        PropertyTypeHint: null,
                        ProvinceHint: string.IsNullOrWhiteSpace(locNorm) ? null : request.Province,
                        WardHint: wardHint,
                        PriceTextHint: string.IsNullOrWhiteSpace(priceText) ? null : priceText,
                        ExactPriceHint: null,
                        AreaHint: null,
                        PhoneHint: null,
                        RawJson: row.GetRawText(),
                        PostedAtUtc: parsedPublishedUtc ?? bdsFallbackBaseUtc.AddMilliseconds(-bdsDomIdx++)));

                    addedOnPage++;
                    if (items.Count >= request.MaxItemsPerSource) break;
                }

                if (addedOnPage == 0)
                    break;
            }
        }

        items = items
            .OrderByDescending(x => x.PostedAtUtc ?? DateTime.MinValue)
            .Take(request.MaxItemsPerSource)
            .ToList();
        return ("COMPLETED", items.Count == 0 ? "Đã truy cập Batdongsan.com.vn nhưng không bóc được tin phù hợp." : null, items);
    }

    private async Task<(string Status, string? StopReason, List<CrawledItemCandidate> Items)> CrawlTikTokAsync(
        IPlaywright playwright, MultiSourceCrawlRequest request, bool headless, CancellationToken ct)
    {
        var items = new List<CrawledItemCandidate>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var itemsLock = new object();
        var freshnessCutoffUtc = DateTime.UtcNow.AddDays(-180);

        int CountRelevantItems()
        {
            lock (itemsLock)
            {
                return items.Count(x => IsRelevantRealEstateCandidate(x, request.Province));
            }
        }

        await using var browser = await LaunchBrowserAsync(playwright, headless);
        await using var context = await NewContextAsync(browser);
        var page = await context.NewPageAsync();
        await AttachResourceBlockerAsync(page);

        page.Response += async (_, resp) =>
        {
            try
            {
                var rUrl = resp.Url;
                if ((!rUrl.Contains("/api/search/general/full", StringComparison.OrdinalIgnoreCase)
                        && !rUrl.Contains("/api/search/general/preview", StringComparison.OrdinalIgnoreCase)
                        && !rUrl.Contains("/api/search/item/full", StringComparison.OrdinalIgnoreCase))
                    || resp.Status != 200)
                    return;
                var jsonText = await resp.TextAsync();
                lock (itemsLock)
                {
                    ExtractTikTokItemsFromJson(jsonText, request.Province, items, seenIds);
                }
            }
            catch { }
        };

        // Khởi tạo cookie phiên TikTok tại /explore trước khi tìm kiếm (tránh 0 kết quả khi vào thẳng /search).
        try
        {
            await page.GotoAsync("https://www.tiktok.com/explore", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 25_000 });
            await page.WaitForTimeoutAsync(1500);
        }
        catch { }

        var queriesToTry = BuildExpandedTikTokQueries(request)
            .Select(BuildTikTokSearchUrl)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var maxSubQueries = Math.Clamp((request.MaxItemsPerSource / 4) + 3, 4, 14);
        var scrollsPerSubQuery = Math.Clamp((request.MaxItemsPerSource / 8) + 3, 3, 6);

        for (var qIdx = 0; qIdx < queriesToTry.Count && qIdx < maxSubQueries; qIdx++)
        {
            if (ct.IsCancellationRequested || CountRelevantItems() >= request.MaxItemsPerSource)
                break;

            var targetSearchUrl = queriesToTry[qIdx];
            var beforeQueryCount = CountRelevantItems();

            await page.GotoAsync(targetSearchUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 40_000 });
            await page.WaitForTimeoutAsync(2800);
            await TrySelectNewestTikTokFilterAsync(page, ct);

            var html = await page.ContentAsync();
            var title = await page.TitleAsync();
            var blockReason = await DetectAuthOrCaptchaAsync(page, html, title, page.Url);
            if (blockReason != null)
            {
                if (CountRelevantItems() == 0)
                    return (blockReason.Value.Status, blockReason.Value.Message, items);
                break;
            }

            if (CountRelevantItems() == beforeQueryCount)
            {
                var rehydration = await page.EvaluateAsync<string?>(@"() => document.getElementById('__UNIVERSAL_DATA_FOR_REHYDRATION__')?.textContent || null");
                if (!string.IsNullOrWhiteSpace(rehydration))
                {
                    lock (itemsLock)
                    {
                        ExtractTikTokItemsFromJson(rehydration, request.Province, items, seenIds);
                    }
                }
            }

            for (var i = 0; i < scrollsPerSubQuery && CountRelevantItems() < request.MaxItemsPerSource && !ct.IsCancellationRequested; i++)
            {
                await page.EvaluateAsync("window.scrollBy(0, 1200)");
                await page.WaitForTimeoutAsync(1600);

                var stepHtml = await page.ContentAsync();
                var stepTitle = await page.TitleAsync();
                if (await DetectAuthOrCaptchaAsync(page, stepHtml, stepTitle, page.Url) != null)
                    break;
            }
        }

        if (CountRelevantItems() == 0)
        {
            var domLinks = await page.EvaluateAsync<JsonElement>(@"(cap) => {
                const links = Array.from(document.querySelectorAll('a[href*=""/video/""]'));
                const out = [];
                const seen = new Set();
                for (const a of links) {
                    const href = a.href || '';
                    if (!href || seen.has(href)) continue;
                    seen.add(href);
                    const card = a.closest('div[data-e2e=""search_top-item""], div[class*=""DivItemContainer""]') || a.parentElement;
                    const text = (card?.innerText || a.innerText || '').trim();
                    if (text.length < 10) continue;
                    out.push({ href, text: text.slice(0, 1500) });
                    if (out.length >= cap) break;
                }
                return out;
            }", Math.Max(request.MaxItemsPerSource * 2, 25));

            var tiktokFallbackBaseUtc = DateTime.UtcNow;
            var tiktokDomIdx = 0;
            foreach (var row in domLinks.EnumerateArray())
            {
                var href = ReadJsonString(row, "href");
                var text = ReadJsonString(row, "text");
                if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(text)) continue;
                var m = Regex.Match(href, @"/video/(\d+)");
                var vid = m.Success ? m.Groups[1].Value : null;
                var trueUtc = FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(vid)
                    ?? FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(href);
                if (trueUtc.HasValue && trueUtc.Value < freshnessCutoffUtc)
                    continue;
                lock (itemsLock)
                {
                    if (vid != null && !seenIds.Add(vid)) continue;
                    items.Add(new CrawledItemCandidate(
                        ExternalId: vid,
                        Url: href,
                        Title: text.Split('\n')[0],
                        Content: text,
                        AuthorName: null,
                        PropertyTypeHint: null,
                        ProvinceHint: null,
                        WardHint: null,
                        PriceTextHint: null,
                        ExactPriceHint: null,
                        AreaHint: null,
                        PhoneHint: null,
                        RawJson: row.GetRawText(),
                        PostedAtUtc: trueUtc ?? tiktokFallbackBaseUtc.AddMilliseconds(-tiktokDomIdx++)));
                }
            }
        }

        List<CrawledItemCandidate> finalItems;
        lock (itemsLock)
        {
            finalItems = items
                .Where(x => (!x.PostedAtUtc.HasValue || x.PostedAtUtc.Value >= freshnessCutoffUtc)
                    && IsRelevantRealEstateCandidate(x, request.Province))
                .OrderByDescending(x => x.PostedAtUtc ?? DateTime.MinValue)
                .Take(request.DemandOnly ? request.MaxItemsPerSource * 2 : request.MaxItemsPerSource)
                .ToList();
        }
        return ("COMPLETED", finalItems.Count == 0 ? "Không đọc được video TikTok mới phù hợp (hoặc bị giới hạn tìm kiếm)." : null, finalItems);
    }

    private async Task<(string Status, string? StopReason, List<CrawledItemCandidate> Items)> CrawlFacebookAsync(
        IPlaywright playwright, MultiSourceCrawlRequest request, bool headless, CancellationToken ct)
    {
        var items = new List<CrawledItemCandidate>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var profileDir = ResolveAppDataPath("FbPlaywrightProfile");
        Directory.CreateDirectory(profileDir);

        var launchOptions = new BrowserTypeLaunchPersistentContextOptions
        {
            Headless = headless,
            ViewportSize = new ViewportSize { Width = 1366, Height = 768 },
            Locale = "vi-VN",
            TimezoneId = "Asia/Ho_Chi_Minh",
            Args = ["--disable-blink-features=AutomationControlled", "--disable-notifications", "--no-sandbox"]
        };

        IBrowserContext? context = null;
        Exception? lastLaunchError = null;
        foreach (var channel in new string?[] { "chrome", "msedge", null })
        {
            try
            {
                launchOptions.Channel = channel;
                context = await playwright.Chromium.LaunchPersistentContextAsync(profileDir, launchOptions);
                break;
            }
            catch (Exception ex)
            {
                lastLaunchError = ex;
            }
        }
        if (context == null) throw lastLaunchError ?? new InvalidOperationException("Không khởi tạo được trình duyệt Playwright.");

        await using (context)
        {
            await LoadOptionalFacebookCookiesAsync(context);
            var existingCookies = await context.CookiesAsync("https://www.facebook.com");
            if (!existingCookies.Any(c => string.Equals(c.Name, "c_user", StringComparison.OrdinalIgnoreCase)))
            {
                return ("STOPPED_LOGIN_REQUIRED",
                    "Facebook chưa đăng nhập (thiếu cookie c_user). Hãy đặt file cookie tại App_Data/fb_cookies.json hoặc FBCrawler/fb_cookies.json.",
                    items);
            }

            var page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync();
            await AttachResourceBlockerAsync(page);

            page.Response += async (_, resp) =>
            {
                try
                {
                    if (!resp.Url.Contains("/api/graphql", StringComparison.OrdinalIgnoreCase) || resp.Status != 200)
                        return;
                    var text = await resp.TextAsync();
                    ExtractFacebookItemsFromPayload(text, request.Province, items, seenUrls);
                }
                catch { }
            };

            var targetUrls = new List<string>();
            var customUrls = (request.CustomFacebookUrls ?? Array.Empty<string>())
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Select(u => u.Trim())
                .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToList();

            var groupUrls = customUrls.Count > 0 ? customUrls : await GetFacebookGroupUrlsAsync(ct);
            var broadKeyword = BuildBroadKeyword(request);
            static string EnsureBuyerQuery(string kw, string tx)
            {
                var norm = RealEstateTextExtractor.Normalize(kw);
                if (norm.Contains("can mua", StringComparison.Ordinal) || norm.Contains("tim mua", StringComparison.Ordinal)
                    || norm.Contains("muon mua", StringComparison.Ordinal) || norm.Contains("can thue", StringComparison.Ordinal)
                    || norm.Contains("tim thue", StringComparison.Ordinal) || norm.Contains("muon thue", StringComparison.Ordinal))
                    return kw.Trim();
                var prefix = string.Equals(tx, "CHO_THUE", StringComparison.OrdinalIgnoreCase) ? "cần thuê" : "cần mua";
                return $"{prefix} {kw.Trim()}".Trim();
            }

            if (groupUrls.Count > 0)
            {
                foreach (var gUrl in groupUrls.Take(8))
                {
                    var cleanBase = Uri.TryCreate(gUrl, UriKind.Absolute, out var parsedGroup)
                        ? parsedGroup.GetLeftPart(UriPartial.Path).TrimEnd('/')
                        : gUrl.TrimEnd('/');
                    if (cleanBase.Contains("/groups/", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(request.Keyword))
                    {
                        var groupKw = request.DemandOnly
                            ? EnsureBuyerQuery(request.Keyword, request.TransactionType)
                            : request.Keyword.Trim();
                        targetUrls.Add(FacebookCommentScannerService.EnsureNewestFacebookUrl(
                            $"{cleanBase}/search/?q={Uri.EscapeDataString(groupKw)}"));
                    }
                    else
                    {
                        targetUrls.Add(FacebookCommentScannerService.EnsureNewestFacebookUrl(gUrl));
                    }
                }
            }
            else
            {
                var primaryKw = request.DemandOnly
                    ? EnsureBuyerQuery(request.Keyword, request.TransactionType)
                    : request.Keyword.Trim();
                targetUrls.Add(FacebookCommentScannerService.EnsureNewestFacebookUrl(
                    $"https://www.facebook.com/search/posts?q={Uri.EscapeDataString(primaryKw)}"));
                if (!string.Equals(broadKeyword, primaryKw, StringComparison.OrdinalIgnoreCase))
                {
                    targetUrls.Add(FacebookCommentScannerService.EnsureNewestFacebookUrl(
                        $"https://www.facebook.com/search/posts?q={Uri.EscapeDataString(broadKeyword)}"));
                }
                if (request.DemandOnly)
                {
                    var altPrefix = string.Equals(request.TransactionType, "CHO_THUE", StringComparison.OrdinalIgnoreCase) ? "tìm thuê" : "tìm mua";
                    var altKw = $"{altPrefix} đất {StripProvincePrefix(request.Province) ?? "Nghệ An"}";
                    if (!string.Equals(altKw, primaryKw, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(altKw, broadKeyword, StringComparison.OrdinalIgnoreCase))
                    {
                        targetUrls.Add(FacebookCommentScannerService.EnsureNewestFacebookUrl(
                            $"https://www.facebook.com/search/posts?q={Uri.EscapeDataString(altKw)}"));
                    }
                }
            }

            var maxScrolls = Math.Clamp((request.MaxItemsPerSource / 4) + 4, 6, 26);
            var domLimit = Math.Max(30, request.MaxItemsPerSource * 2);

            for (var urlIdx = 0; urlIdx < targetUrls.Count; urlIdx++)
            {
                var targetUrl = targetUrls[urlIdx];
                var effectiveGathered = request.DemandOnly ? items.Count(IsLikelyBuyerDemandCandidate) : items.Count;
                if (ct.IsCancellationRequested || effectiveGathered >= request.MaxItemsPerSource)
                    break;
                if (groupUrls.Count == 0 && urlIdx > 0 && effectiveGathered >= Math.Min(request.MaxItemsPerSource, 10))
                    break;

                var startCount = items.Count;
                await page.GotoAsync(targetUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45_000 });
                await page.WaitForTimeoutAsync(Random.Shared.Next(2000, 3200));

                var html = await page.ContentAsync();
                var title = await page.TitleAsync();
                var blockReason = await DetectAuthOrCaptchaAsync(page, html, title, page.Url);
                if (blockReason != null)
                    return (blockReason.Value.Status, blockReason.Value.Message, items);

                var toggled = await TryEnableFacebookRecentPostsToggleAsync(page, ct);
                var sorted = await TrySelectNewestFacebookGroupSortAsync(page, ct);
                if (toggled || sorted)
                {
                    for (var k = items.Count - 1; k >= startCount; k--)
                    {
                        seenUrls.Remove(items[k].Url);
                        items.RemoveAt(k);
                    }
                }

                var staleScrolls = 0;
                for (var i = 0; i < maxScrolls && (request.DemandOnly ? items.Count(IsLikelyBuyerDemandCandidate) : items.Count) < request.MaxItemsPerSource && !ct.IsCancellationRequested; i++)
                {
                    var beforeCount = items.Count;
                    await page.EvaluateAsync("window.scrollBy(0, 1200)");
                    await page.WaitForTimeoutAsync(Random.Shared.Next(1400, 2900));
                    if (items.Count == beforeCount)
                    {
                        staleScrolls++;
                        if (staleScrolls >= 4 && i >= 5)
                            break;
                    }
                    else
                    {
                        staleScrolls = 0;
                    }
                }

                if (items.Count < request.MaxItemsPerSource)
                {
                    var domRows = await page.EvaluateAsync<JsonElement>(@"(limit) => {
                        const out = [];
                        const seen = new Set();
                        const articles = Array.from(document.querySelectorAll('div[role=""article""]'));
                        for (const art of articles) {
                            let a = art.querySelector('a[href*=""/posts/""], a[href*=""/permalink/""], a[href*=""story_fbid""], a[href*=""pfbid""], a[href*=""multi_permalinks""], a[href*=""/videos/""], a[href*=""/reel/""], a[href*=""/photo""]');
                            if (!a) {
                                const fallbackLinks = Array.from(art.querySelectorAll('a[href*=""facebook.com/""]'));
                                a = fallbackLinks.find(x => x.href && !x.href.includes('/hashtag/') && !x.href.includes('/search/') && (x.getAttribute('aria-label') || x.href.includes('/groups/')));
                            }
                            if (!a || !a.href) continue;
                            const cleanHref = a.href.split('?__cft__')[0].split('&__cft__')[0];
                            if (seen.has(cleanHref)) continue;
                            seen.add(cleanHref);
                            const tsAnchor = art.querySelector('a[href*=""/posts/""], a[href*=""/permalink/""], a[href*=""story_fbid""], a[href*=""pfbid""]') || a;
                            const abbrEl = art.querySelector('abbr');
                            const timeText = (tsAnchor?.innerText || tsAnchor?.getAttribute('aria-label') || abbrEl?.innerText || abbrEl?.getAttribute('aria-label') || '').trim().split('\n')[0].trim();
                            const msg = art.querySelector('div[data-ad-preview=""message""]');
                            let text = (msg?.innerText || '').trim();
                            if (text.length < 15) {
                                const parts = Array.from(art.querySelectorAll('div[dir=""auto""], span[dir=""auto""]'))
                                    .map(el => (el.innerText || '').trim())
                                    .filter(t => t.length >= 4 && !/^(Like|Comment|Share|Send|See more|See translation|Follow|Join|Thích|Bình luận|Chia sẻ|Xem thêm|Xem bản dịch|Theo dõi|Tham gia)$/i.test(t));
                                text = Array.from(new Set(parts)).join('\n').trim();
                            }
                            if (text.length < 15) text = (art.innerText || '').trim();
                            if (text.length < 20) continue;
                            out.push({ href: cleanHref, text: text.slice(0, 4000), timeText });
                            if (out.length >= limit) break;
                        }
                        return out;
                    }", domLimit);

                    var fbFallbackBaseUtc = DateTime.UtcNow;
                    var fbFreshnessCutoffUtc = fbFallbackBaseUtc.AddDays(-180);
                    var fbDomIdx = 0;
                    foreach (var row in domRows.EnumerateArray())
                    {
                        var href = ReadJsonString(row, "href");
                        var text = ReadJsonString(row, "text");
                        var timeText = ReadJsonString(row, "timeText");
                        if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(text)) continue;
                        var parsedFbUtc = FacebookCommentScannerService.ParseSocialTimestampUtc(timeText, fbFallbackBaseUtc);
                        if (parsedFbUtc.HasValue && parsedFbUtc.Value < fbFreshnessCutoffUtc)
                            continue;
                        var canonical = CrawlImportService.CanonicalUrl(href);
                        if (!seenUrls.Add(canonical)) continue;
                        items.Add(new CrawledItemCandidate(
                            ExternalId: ExtractFacebookPostId(canonical),
                            Url: canonical,
                            Title: text.Split('\n')[0],
                            Content: text,
                            AuthorName: null,
                            PropertyTypeHint: null,
                            ProvinceHint: null,
                            WardHint: null,
                            PriceTextHint: null,
                            ExactPriceHint: null,
                            AreaHint: null,
                            PhoneHint: ExtractFirstPhone(text),
                            RawJson: row.GetRawText(),
                            PostedAtUtc: parsedFbUtc ?? fbFallbackBaseUtc.AddMilliseconds(-fbDomIdx++)));
                    }
                }
            }
        }

        items = items.OrderByDescending(x => x.PostedAtUtc ?? DateTime.MinValue).ToList();
        return ("COMPLETED", items.Count == 0 ? "Không tìm thấy bài Facebook phù hợp cho từ khóa." : null, items);
    }

    private static async Task TrySelectNewestNhaTotSortAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            var opened = await page.EvaluateAsync<bool>(@"() => {
                const triggerPattern = /^(tin liên quan|giá thấp|giá cao|phổ biến|sắp xếp)/i;
                const nodes = Array.from(document.querySelectorAll('button, div[role=""button""], span[role=""button""], a[role=""button""]'));
                for (const el of nodes) {
                    const txt = (el.innerText || '').trim().split('\n')[0].trim();
                    if (txt.length <= 40 && triggerPattern.test(txt)) {
                        el.click();
                        return true;
                    }
                }
                return false;
            }");
            if (!opened) return;
            await page.WaitForTimeoutAsync(700);
            var picked = await page.EvaluateAsync<bool>(@"() => {
                const newestPattern = /(tin mới trước|mới nhất)/i;
                const options = Array.from(document.querySelectorAll('li, div[role=""option""], div[role=""menuitem""], button, a, span'));
                for (const opt of options) {
                    const txt = (opt.innerText || '').trim();
                    if (txt.length > 0 && txt.length <= 40 && newestPattern.test(txt)) {
                        opt.click();
                        return true;
                    }
                }
                return false;
            }");
            if (picked) await page.WaitForTimeoutAsync(1500);
        }
        catch { }
    }

    private static async Task TrySelectNewestTikTokFilterAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            var opened = await page.EvaluateAsync<bool>(@"() => {
                const triggerPattern = /(bộ lọc|sắp xếp|filter|sort by|ngày đăng|date posted)/i;
                const nodes = Array.from(document.querySelectorAll('button, div[role=""button""], span[role=""button""]'));
                for (const el of nodes) {
                    const txt = (el.innerText || '').trim().split('\n')[0].trim();
                    if (txt.length > 0 && txt.length <= 40 && triggerPattern.test(txt)) {
                        el.click();
                        return true;
                    }
                }
                return false;
            }");
            if (!opened) return;
            await page.WaitForTimeoutAsync(700);
            var picked = await page.EvaluateAsync<bool>(@"() => {
                const newestPattern = /(mới nhất|most recent|tuần này|this week|hôm nay|today)/i;
                const options = Array.from(document.querySelectorAll('div[role=""option""], div[role=""menuitem""], li, label, span, button'));
                for (const opt of options) {
                    const txt = (opt.innerText || '').trim();
                    if (txt.length > 0 && txt.length <= 40 && newestPattern.test(txt)) {
                        opt.click();
                        return true;
                    }
                }
                return false;
            }");
            if (picked) await page.WaitForTimeoutAsync(1500);
        }
        catch { }
    }

    private static async Task<bool> TryEnableFacebookRecentPostsToggleAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return false;
        }

        try
        {
            var clicked = await page.EvaluateAsync<bool>(@"() => {
                const pattern = /recent\s*posts|bài\s*viết\s*gần\s*đây|mới\s*nhất/i;
                const switches = Array.from(document.querySelectorAll('[role=""switch""], input[role=""switch""], input[type=""checkbox""]'));
                for (const sw of switches) {
                    const aria = (sw.getAttribute('aria-label') || '') + ' ' + (sw.closest('[role=""listitem""], label, div')?.innerText || '');
                    if (!pattern.test(aria)) continue;
                    const checked = sw.getAttribute('aria-checked') === 'true' || sw.checked === true;
                    if (!checked) {
                        sw.click();
                        return true;
                    }
                    return false;
                }
                return false;
            }");

            if (clicked)
            {
                await page.WaitForTimeoutAsync(2500);
                return true;
            }
        }
        catch
        {
            // Bỏ qua nếu trang hiện tại không có bộ lọc Recent posts
        }
        return false;
    }

    private static async Task<bool> TrySelectNewestFacebookGroupSortAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || !page.Url.Contains("/groups/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var opened = await page.EvaluateAsync<bool>(@"() => {
                const triggerPattern = /^(phù hợp nhất|hoạt động gần đây|bài viết nổi bật|most relevant|recent activity|top posts)$/i;
                const nodes = Array.from(document.querySelectorAll('div[role=""button""], span[role=""button""], a[role=""button""]'));
                for (const el of nodes) {
                    const txt = (el.innerText || '').trim().split('\n')[0].trim();
                    if (triggerPattern.test(txt)) {
                        el.click();
                        return true;
                    }
                }
                return false;
            }");

            if (!opened) return false;
            await page.WaitForTimeoutAsync(900);

            var picked = await page.EvaluateAsync<bool>(@"() => {
                const newestPattern = /(bài viết mới|mới nhất|new posts|most recent)/i;
                const options = Array.from(document.querySelectorAll('div[role=""menuitem""], div[role=""menuitemradio""], span'));
                for (const opt of options) {
                    const firstLine = (opt.innerText || '').trim().split('\n')[0].trim();
                    if (!firstLine || firstLine.length > 40) continue;
                    if (newestPattern.test(firstLine)) {
                        opt.click();
                        return true;
                    }
                }
                return false;
            }");

            if (picked)
            {
                await page.WaitForTimeoutAsync(1800);
                return true;
            }
        }
        catch
        {
            // Bỏ qua nếu trang nhóm không hiển thị menu sắp xếp
        }
        return false;
    }

    private async Task LoadOptionalFacebookCookiesAsync(IBrowserContext context)
    {
        var candidateFiles = new[]
        {
            ResolveAppDataPath("fb_cookies.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "FBCrawler", "fb_cookies.json"),
            Path.Combine(AppContext.BaseDirectory, "fb_cookies.json")
        };

        var cookiePath = candidateFiles.FirstOrDefault(File.Exists);
        if (cookiePath == null) return;

        try
        {
            var raw = await File.ReadAllTextAsync(cookiePath);
            using var doc = JsonDocument.Parse(raw);
            var arr = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("cookies", out var cProp)
                ? cProp
                : doc.RootElement;
            if (arr.ValueKind != JsonValueKind.Array) return;

            var list = new List<Cookie>();
            foreach (var item in arr.EnumerateArray())
            {
                var name = ReadJsonString(item, "name");
                var val = ReadJsonString(item, "value");
                if (string.IsNullOrWhiteSpace(name) || val == null) continue;
                var sameSiteStr = (ReadJsonString(item, "sameSite") ?? "lax").ToLowerInvariant();
                var sameSite = sameSiteStr switch
                {
                    "strict" => SameSiteAttribute.Strict,
                    "none" or "no_restriction" => SameSiteAttribute.None,
                    _ => SameSiteAttribute.Lax
                };
                var cookie = new Cookie
                {
                    Name = name,
                    Value = val,
                    Domain = ReadJsonString(item, "domain") ?? ".facebook.com",
                    Path = ReadJsonString(item, "path") ?? "/",
                    Secure = !item.TryGetProperty("secure", out var sec) || sec.ValueKind != JsonValueKind.False,
                    HttpOnly = item.TryGetProperty("httpOnly", out var ho) && ho.ValueKind == JsonValueKind.True,
                    SameSite = sameSite
                };
                if ((item.TryGetProperty("expires", out var exp) || item.TryGetProperty("expirationDate", out exp))
                    && exp.ValueKind == JsonValueKind.Number && exp.TryGetDouble(out var expSec) && expSec > 0)
                {
                    cookie.Expires = (float)expSec;
                }
                list.Add(cookie);
            }

            if (list.Count > 0)
                await context.AddCookiesAsync(list);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không nạp được cookie Facebook từ {CookiePath}.", cookiePath);
        }
    }

    private static async Task<IBrowser> LaunchBrowserAsync(IPlaywright playwright, bool headless)
    {
        var opts = new BrowserTypeLaunchOptions
        {
            Headless = headless,
            Args = ["--disable-blink-features=AutomationControlled", "--no-sandbox"]
        };
        Exception? lastError = null;
        foreach (var channel in new string?[] { "chrome", "msedge", null })
        {
            try
            {
                opts.Channel = channel;
                return await playwright.Chromium.LaunchAsync(opts);
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }
        throw lastError ?? new InvalidOperationException("Không khởi tạo được trình duyệt Playwright.");
    }

    private static Task<IBrowserContext> NewContextAsync(IBrowser browser) =>
        browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1366, Height = 768 },
            Locale = "vi-VN",
            TimezoneId = "Asia/Ho_Chi_Minh",
            UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"
        });

    private static async Task AttachResourceBlockerAsync(IPage page)
    {
        await page.RouteAsync("**/*", async route =>
        {
            if (BlockedResourceTypes.Contains(route.Request.ResourceType, StringComparer.OrdinalIgnoreCase))
                await route.AbortAsync();
            else
                await route.ContinueAsync();
        });
    }

    private async Task<NguonDuLieu> EnsureSourceAsync(SourceDefinition def, CancellationToken ct)
    {
        var existing = await db.NguonDuLieus.FirstOrDefaultAsync(x => x.DiaChiWebsite == def.BaseUrl, ct);
        if (existing != null)
        {
            if (string.IsNullOrWhiteSpace(existing.AllowedDomains)) existing.AllowedDomains = def.AllowedDomains;
            if (string.IsNullOrWhiteSpace(existing.SourceType)) existing.SourceType = def.SourceType;
            return existing;
        }

        var created = new NguonDuLieu
        {
            TenNguon = def.Name,
            DiaChiWebsite = def.BaseUrl,
            AllowedDomains = def.AllowedDomains,
            SourceType = def.SourceType,
            PhamViSuDung = "Tự động thu thập qua Playwright C#",
            TrangThai = "ACTIVE",
            MinRequestIntervalSeconds = 5
        };
        db.NguonDuLieus.Add(created);
        await db.SaveChangesAsync(ct);
        return created;
    }

    private async Task<LeadKhachHangNhuCau> UpsertApprovedDemandLeadAsync(DuLieuThuThap item, string sourceName, CancellationToken ct)
    {
        var lead = await db.LeadKhachHangNhuCaus.FirstOrDefaultAsync(l => l.MaDuLieu == item.MaDuLieu, ct);
        var exactNum = RealEstateTextExtractor.TryParseGiaRaoVnd(item.GiaRaoVnd);
        var budgetMin = item.GiaMinVnd ?? exactNum;
        var budgetMax = item.GiaMaxVnd ?? exactNum;
        int? provinceId = null;
        int? districtId = null;

        if (item.MaPhuongXaDaDuyet.HasValue)
        {
            var ward = await db.PhuongXas.AsNoTracking()
                .Include(w => w.MaQuanHuyenNavigation)
                .FirstOrDefaultAsync(w => w.MaPhuongXa == item.MaPhuongXaDaDuyet.Value, ct);
            districtId = ward?.MaQuanHuyen;
            provinceId = ward?.MaQuanHuyenNavigation?.MaTinh;
        }

        if (!provinceId.HasValue && !string.IsNullOrWhiteSpace(item.TinhNguon))
        {
            var provNorm = RealEstateTextExtractor.Normalize(item.TinhNguon);
            var provs = await db.TinhThanhs.AsNoTracking().Where(t => t.TenTinh != null).ToListAsync(ct);
            provinceId = provs.FirstOrDefault(t => RealEstateTextExtractor.Normalize(t.TenTinh!).Contains(provNorm, StringComparison.Ordinal))?.MaTinh;
        }

        if (!districtId.HasValue && provinceId.HasValue && !string.IsNullOrWhiteSpace(item.NoiDungGoc))
        {
            var contentNorm = RealEstateTextExtractor.Normalize(item.NoiDungGoc);
            var districts = await db.QuanHuyens.AsNoTracking()
                .Where(q => q.MaTinh == provinceId.Value && q.TenQuanHuyen != null)
                .ToListAsync(ct);
            foreach (var d in districts)
            {
                var dBare = Regex.Replace(RealEstateTextExtractor.Normalize(d.TenQuanHuyen!), @"^(?:quan|huyen|thi xa|thanh pho)\s+", "", RegexOptions.IgnoreCase).Trim();
                if (dBare.Length >= 3 && contentNorm.Contains(dBare, StringComparison.Ordinal))
                {
                    districtId = d.MaQuanHuyen;
                    break;
                }
            }
        }

        var detectedPhone = ExtractFirstPhone(item.NoiDungGoc);

        if (lead == null)
        {
            lead = new LeadKhachHangNhuCau
            {
                MaDuLieu = item.MaDuLieu,
                AllowContactShare = false,
                NguonMxh = sourceName,
                NgayQuet = DateTime.UtcNow
            };
            db.LeadKhachHangNhuCaus.Add(lead);
        }

        lead.MaLoaiBds = item.MaLoaiBdsDaDuyet;
        lead.MaTinh = provinceId;
        lead.MaQuanHuyen = districtId;
        lead.MaPhuongXa = item.MaPhuongXaDaDuyet;
        lead.LoaiGiaoDich = item.LoaiGiaoDichDaDuyet ?? "BAN";
        lead.NganSachMinVnd = budgetMin;
        lead.NganSachMaxVnd = budgetMax;
        lead.DienTichMin = item.DienTich;
        if (string.IsNullOrWhiteSpace(lead.SoDienThoai) && !string.IsNullOrWhiteSpace(detectedPhone))
        {
            lead.SoDienThoai = detectedPhone;
        }
        lead.LinkProfileMxh = item.Urltin;
        lead.NoiDungNhuCau = string.IsNullOrWhiteSpace(item.NoiDungGoc) ? item.TieuDe : item.NoiDungGoc;
        lead.ApprovalStatus = "APPROVED";
        return lead;
    }

    private static bool CanAutoApprove(DuLieuThuThap entity)
    {
        if (!string.Equals(entity.TrangThaiXuLy, "EXTRACTED", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!entity.MaLoaiBdsDaDuyet.HasValue || entity.MaLoaiBdsDaDuyet.Value <= 0)
            return false;
        var hasPrice = !string.IsNullOrWhiteSpace(entity.GiaRaoVnd) || (entity.GiaMinVnd.HasValue && entity.GiaMaxVnd.HasValue);
        if (!hasPrice) return false;

        var provNorm = RealEstateTextExtractor.Normalize(entity.TinhNguon ?? "");
        if (!provNorm.Contains("nghe an", StringComparison.Ordinal) && !provNorm.Contains("ha tinh", StringComparison.Ordinal))
            return false;

        if (!Uri.TryCreate(entity.Urltin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        if (entity.LoaiNoiDungDaDuyet is not ("OFFER" or "DEMAND"))
            return false;

        var contentNorm = RealEstateTextExtractor.Normalize(entity.NoiDungGoc ?? "");
        string[] spamKeywords = ["vay tin chap", "vay nong", "sim so dep", "tuyen dung gap", "cam do"];
        return !spamKeywords.Any(k => contentNorm.Contains(k, StringComparison.Ordinal));
    }

    private static bool CanAutoApproveForTraining(DuLieuThuThap entity)
    {
        if (!string.Equals(entity.LoaiNoiDungDaDuyet, "OFFER", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.Equals(entity.LoaiGiaoDichDaDuyet, "BAN", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!entity.MaLoaiBdsDaDuyet.HasValue || entity.MaLoaiBdsDaDuyet.Value <= 0)
            return false;
        if (!entity.MaPhuongXaDaDuyet.HasValue || entity.MaPhuongXaDaDuyet.Value <= 0)
            return false;
        if (!entity.DienTich.HasValue || entity.DienTich.Value < 10m || entity.DienTich.Value > 50_000m)
            return false;

        var exactPrice = RealEstateTextExtractor.TryParseGiaRaoVnd(entity.GiaRaoVnd);
        if (!exactPrice.HasValue || exactPrice.Value < 100_000_000m || exactPrice.Value > 500_000_000_000m)
            return false;

        if (!entity.NgayDangNguon.HasValue)
            return false;

        var provNorm = RealEstateTextExtractor.Normalize(entity.TinhNguon ?? "");
        if (!provNorm.Contains("nghe an", StringComparison.Ordinal) && !provNorm.Contains("ha tinh", StringComparison.Ordinal))
            return false;

        if (!Uri.TryCreate(entity.Urltin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        var contentNorm = RealEstateTextExtractor.Normalize(entity.NoiDungGoc ?? "");
        string[] spamKeywords = ["vay tin chap", "vay nong", "sim so dep", "tuyen dung gap", "cam do"];
        return !spamKeywords.Any(k => contentNorm.Contains(k, StringComparison.Ordinal));
    }

    private static bool CanAutoApproveForDemand(DuLieuThuThap entity)
    {
        if (!string.Equals(entity.LoaiNoiDungDaDuyet, "DEMAND", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!entity.MaLoaiBdsDaDuyet.HasValue || entity.MaLoaiBdsDaDuyet.Value <= 0)
            return false;

        var provNorm = RealEstateTextExtractor.Normalize(entity.TinhNguon ?? "");
        if (!provNorm.Contains("nghe an", StringComparison.Ordinal) && !provNorm.Contains("ha tinh", StringComparison.Ordinal))
            return false;

        if (!Uri.TryCreate(entity.Urltin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        var contentNorm = RealEstateTextExtractor.Normalize(entity.NoiDungGoc ?? "");
        string[] spamKeywords = ["vay tin chap", "vay nong", "sim so dep", "tuyen dung gap", "cam do"];
        return !spamKeywords.Any(k => contentNorm.Contains(k, StringComparison.Ordinal));
    }

    private static int? ResolvePropertyTypeIdFromHint(string? hint, CrawlExtractionCatalog catalog)
    {
        if (string.IsNullOrWhiteSpace(hint) || catalog.PropertyTypes.Count == 0)
            return null;

        var norm = RealEstateTextExtractor.Normalize(hint);
        var exact = catalog.PropertyTypes.FirstOrDefault(t =>
            string.Equals(RealEstateTextExtractor.Normalize(t.Name), norm, StringComparison.Ordinal));
        if (exact != null) return exact.Id;

        string? mappedTarget = norm switch
        {
            var n when n.Contains("can ho", StringComparison.Ordinal) || n.Contains("chung cu", StringComparison.Ordinal) => "chung cu",
            var n when n.Contains("biet thu", StringComparison.Ordinal) => "biet thu",
            var n when n.Contains("mat bang", StringComparison.Ordinal) || n.Contains("van phong", StringComparison.Ordinal) => "mat bang",
            var n when n.Contains("phong tro", StringComparison.Ordinal) => "phong tro",
            var n when n.Contains("dat", StringComparison.Ordinal) => "dat nen",
            var n when n.Contains("nha", StringComparison.Ordinal) => "nha pho",
            _ => null
        };
        if (mappedTarget == null) return null;

        return catalog.PropertyTypes.FirstOrDefault(t =>
            RealEstateTextExtractor.Normalize(t.Name).Contains(mappedTarget, StringComparison.Ordinal))?.Id;
    }

    private static long? ReadJsonLong(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop)) return null;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val)) return val;
        if (prop.ValueKind == JsonValueKind.String && long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return null;
    }

    private static DateTime? ParseUnixTimestampUtc(long? unixTimestamp)
    {
        if (!unixTimestamp.HasValue || unixTimestamp.Value <= 0)
            return null;
        try
        {
            if (unixTimestamp.Value > 10_000_000_000L)
                return DateTimeOffset.FromUnixTimeMilliseconds(unixTimestamp.Value).UtcDateTime;
            if (unixTimestamp.Value > 1_000_000_000L)
                return DateTimeOffset.FromUnixTimeSeconds(unixTimestamp.Value).UtcDateTime;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static DateTime? ParseVietnamesePublishedDateUtc(string? text)
        => FacebookCommentScannerService.ParseSocialTimestampUtc(text, DateTime.UtcNow);

    private static string? ExtractWardHintFromLocation(string? locationText)
    {
        if (string.IsNullOrWhiteSpace(locationText))
            return null;
        var firstSegment = locationText.Split(',')[0].Trim();
        var norm = RealEstateTextExtractor.Normalize(firstSegment);
        if (norm.StartsWith("phuong ", StringComparison.Ordinal)
            || norm.StartsWith("xa ", StringComparison.Ordinal)
            || norm.StartsWith("thi tran ", StringComparison.Ordinal))
        {
            return firstSegment;
        }
        return null;
    }

    public async Task<(bool LoggedIn, string Message)> GetFacebookSessionStatusAsync(CancellationToken ct = default)
    {
        var cookieFiles = new[]
        {
            ResolveAppDataPath("fb_cookies.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "FBCrawler", "fb_cookies.json"),
            Path.Combine(AppContext.BaseDirectory, "fb_cookies.json")
        };

        foreach (var path in cookieFiles.Where(File.Exists))
        {
            try
            {
                var raw = await File.ReadAllTextAsync(path, ct);
                if (TryValidateFacebookCookies(raw, out var count))
                    return (true, $"Đã có {count} cookie Facebook (c_user hợp lệ) tại {Path.GetFileName(path)}.");
            }
            catch { }
        }

        var profileCookiesPath = Path.Combine(ResolveAppDataPath("FbPlaywrightProfile"), "Default", "Network", "Cookies");
        var legacyCookiesPath = Path.Combine(ResolveAppDataPath("FbPlaywrightProfile"), "Default", "Cookies");
        if (File.Exists(profileCookiesPath) || File.Exists(legacyCookiesPath))
            return (true, "Đã có phiên trình duyệt Facebook trong App_Data/FbPlaywrightProfile.");

        return (false, "Chưa đăng nhập Facebook. Bấm 'Mở cửa sổ đăng nhập Facebook' hoặc dán Cookie JSON.");
    }

    public async Task<(bool Success, string Message)> SaveFacebookCookiesAsync(string rawCookieJson, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawCookieJson))
            return (false, "Vui lòng dán nội dung JSON cookie xuất từ Cookie-Editor hoặc J2Team.");

        if (!TryValidateFacebookCookies(rawCookieJson, out var count))
            return (false, "JSON không hợp lệ hoặc thiếu cookie 'c_user' của Facebook.");

        var destPath = ResolveAppDataPath("fb_cookies.json");
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        await File.WriteAllTextAsync(destPath, rawCookieJson.Trim(), ct);
        return (true, $"Đã lưu {count} cookie Facebook vào App_Data/fb_cookies.json. Bạn có thể quét Facebook ngay.");
    }

    public async Task<IReadOnlyList<string>> GetFacebookGroupUrlsAsync(CancellationToken ct = default)
    {
        var filePath = ResolveAppDataPath("fb_groups.json");
        if (File.Exists(filePath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(filePath, ct);
                var parsed = JsonSerializer.Deserialize<List<string>>(json);
                if (parsed is { Count: > 0 })
                {
                    return parsed
                        .Where(IsValidFacebookGroupUrl)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
            }
            catch { }
        }

        var configured = configuration.GetSection("MultiSourceCrawler:FacebookGroupUrls").Get<string[]>() ?? [];
        return configured
            .Where(IsValidFacebookGroupUrl)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<(bool Success, string Message)> SaveFacebookGroupUrlsAsync(string rawUrls, CancellationToken ct = default)
    {
        var lines = (rawUrls ?? string.Empty)
            .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var valid = new List<string>();
        var invalidCount = 0;
        foreach (var line in lines)
        {
            if (IsValidFacebookGroupUrl(line))
            {
                valid.Add(CrawlImportService.CanonicalUrl(line));
            }
            else
            {
                invalidCount++;
            }
        }

        if (lines.Count > 0 && valid.Count == 0)
            return (false, "Không có URL Group Facebook hợp lệ (phải có dạng https://www.facebook.com/groups/...).");

        var destPath = ResolveAppDataPath("fb_groups.json");
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        await File.WriteAllTextAsync(destPath, JsonSerializer.Serialize(valid, new JsonSerializerOptions { WriteIndented = true }), ct);

        if (valid.Count == 0)
            return (true, "Đã xóa danh sách Group whitelist; hệ thống sẽ quay về tìm kiếm Facebook toàn cục.");

        var suffix = invalidCount > 0 ? $" (bỏ qua {invalidCount} dòng không hợp lệ)" : "";
        return (true, $"Đã lưu {valid.Count} Group BĐS whitelist vào App_Data/fb_groups.json{suffix}.");
    }

    private static bool IsValidFacebookGroupUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return false;
        var host = uri.Host.ToLowerInvariant();
        if (host != "facebook.com" && host != "www.facebook.com" && host != "m.facebook.com") return false;
        return uri.AbsolutePath.Contains("/groups/", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<(bool Success, string Message)> OpenFacebookLoginWindowAsync(CancellationToken ct = default)
    {
        var profileDir = ResolveAppDataPath("FbPlaywrightProfile");
        Directory.CreateDirectory(profileDir);

        using var playwright = await Playwright.CreateAsync();
        var launchOptions = new BrowserTypeLaunchPersistentContextOptions
        {
            Headless = false,
            ViewportSize = new ViewportSize { Width = 1280, Height = 800 },
            Locale = "vi-VN",
            TimezoneId = "Asia/Ho_Chi_Minh",
            Args = ["--disable-blink-features=AutomationControlled", "--disable-notifications", "--no-sandbox"]
        };

        IBrowserContext? context = null;
        Exception? lastErr = null;
        foreach (var channel in new string?[] { "chrome", "msedge", null })
        {
            try
            {
                launchOptions.Channel = channel;
                context = await playwright.Chromium.LaunchPersistentContextAsync(profileDir, launchOptions);
                break;
            }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }
        if (context == null)
            return (false, "Không mở được trình duyệt đăng nhập: " + (lastErr?.Message ?? "Lỗi không xác định"));

        await using (context)
        {
            var page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync();
            await page.GotoAsync("https://www.facebook.com/", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45_000 });

            var deadline = DateTime.UtcNow.AddSeconds(180);
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                var cookies = await context.CookiesAsync("https://www.facebook.com");
                if (cookies.Any(c => string.Equals(c.Name, "c_user", StringComparison.OrdinalIgnoreCase))
                    && cookies.Any(c => string.Equals(c.Name, "xs", StringComparison.OrdinalIgnoreCase)))
                {
                    // Đợi thêm 1 giây để trình duyệt ghi đủ LocalStorage/Cookie xuống ổ đĩa.
                    await page.WaitForTimeoutAsync(1200);
                    return (true, "Đăng nhập Facebook thành công! Phiên đã được lưu vào App_Data/FbPlaywrightProfile.");
                }
                await Task.Delay(1500, ct);
            }

            return (false, "Hết thời gian chờ (3 phút) mà chưa thấy cookie đăng nhập Facebook (c_user).");
        }
    }

    private static bool TryValidateFacebookCookies(string rawJson, out int count)
    {
        count = 0;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var arr = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("cookies", out var cProp)
                ? cProp
                : doc.RootElement;
            if (arr.ValueKind != JsonValueKind.Array) return false;
            var hasUser = false;
            foreach (var item in arr.EnumerateArray())
            {
                var name = ReadJsonString(item, "name");
                var val = ReadJsonString(item, "value");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(val)) continue;
                count++;
                if (string.Equals(name, "c_user", StringComparison.OrdinalIgnoreCase))
                    hasUser = true;
            }
            return hasUser && count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<(string Status, string Message)?> DetectAuthOrCaptchaAsync(IPage page, string html, string title, string currentUrl)
    {
        var lowerUrl = currentUrl.ToLowerInvariant();
        if (lowerUrl.Contains("/login") || lowerUrl.Contains("/checkpoint") || lowerUrl.Contains("two_step_verification"))
            return ("STOPPED_LOGIN_REQUIRED", "Nguồn yêu cầu đăng nhập hoặc xác minh tài khoản.");

        try
        {
            var captchaLocator = page.Locator("#captcha-verify-image, .captcha_verify_container, [id*='captcha-verify'], iframe[src*='turnstile'], iframe[src*='recaptcha']");
            if (await captchaLocator.CountAsync() > 0 && await captchaLocator.First.IsVisibleAsync())
                return ("STOPPED_CAPTCHA_OR_CLOUDFLARE", "Nguồn hiển thị khung CAPTCHA thực tế trên trang nên đã dừng an toàn.");
        }
        catch { }

        // Loại bỏ thẻ <script> và <style> để tránh bắt nhầm chuỗi "captcha" nằm trong mã JS của TikTok/NhaTot.
        var visibleHtml = Regex.Replace(html, @"<(?:script|style)\b[^>]*>[\s\S]*?</(?:script|style)>", " ", RegexOptions.IgnoreCase);
        var visibleText = Regex.Replace(visibleHtml, @"<[^>]+>", " ");
        var norm = RealEstateTextExtractor.Normalize($"{title} {(visibleText.Length > 4000 ? visibleText[..4000] : visibleText)}");
        if (norm.Contains("just a moment", StringComparison.Ordinal)
            || norm.Contains("verify you are human", StringComparison.Ordinal)
            || norm.Contains("attention required", StringComparison.Ordinal)
            || norm.Contains("checking your browser", StringComparison.Ordinal))
        {
            return ("STOPPED_CAPTCHA_OR_CLOUDFLARE", "Nguồn hiển thị màn hình kiểm tra Cloudflare / CAPTCHA nên đã dừng an toàn.");
        }

        return null;
    }

    private static void ExtractTikTokItemsFromJson(string jsonText, string province, List<CrawledItemCandidate> items, HashSet<string> seenIds)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            CollectTikTokNodes(doc.RootElement, province, items, seenIds);
        }
        catch { }
    }

    private static void CollectTikTokNodes(JsonElement node, string province, List<CrawledItemCandidate> items, HashSet<string> seenIds)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var id = ReadJsonString(node, "id");
            var desc = ReadJsonString(node, "desc");
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(desc) && Regex.IsMatch(id, @"^\d{10,}$"))
            {
                if (seenIds.Add(id))
                {
                    var authorUnique = "";
                    var authorName = "";
                    if (node.TryGetProperty("author", out var auth) && auth.ValueKind == JsonValueKind.Object)
                    {
                        authorUnique = ReadJsonString(auth, "uniqueId") ?? "";
                        authorName = ReadJsonString(auth, "nickname") ?? authorUnique;
                    }
                    var videoUrl = string.IsNullOrWhiteSpace(authorUnique)
                        ? $"https://www.tiktok.com/@tiktok/video/{id}"
                        : $"https://www.tiktok.com/@{authorUnique}/video/{id}";

                    var createTime = ReadJsonLong(node, "createTime");
                    var resolvedPostedUtc = ParseUnixTimestampUtc(createTime)
                        ?? FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(id);
                    if (resolvedPostedUtc.HasValue && resolvedPostedUtc.Value < DateTime.UtcNow.AddDays(-180))
                    {
                        return;
                    }

                    items.Add(new CrawledItemCandidate(
                        ExternalId: id,
                        Url: videoUrl,
                        Title: desc.Split('\n')[0],
                        Content: desc,
                        AuthorName: authorName,
                        PropertyTypeHint: null,
                        ProvinceHint: null,
                        WardHint: null,
                        PriceTextHint: null,
                        ExactPriceHint: null,
                        AreaHint: null,
                        PhoneHint: null,
                        RawJson: node.GetRawText(),
                        PostedAtUtc: resolvedPostedUtc ?? DateTime.UtcNow));
                }
            }

            foreach (var prop in node.EnumerateObject())
                CollectTikTokNodes(prop.Value, province, items, seenIds);
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in node.EnumerateArray())
                CollectTikTokNodes(el, province, items, seenIds);
        }
    }

    private static void ExtractFacebookItemsFromPayload(string payload, string province, List<CrawledItemCandidate> items, HashSet<string> seenUrls)
    {
        foreach (var line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                CollectFacebookNodes(doc.RootElement, province, items, seenUrls);
            }
            catch { }
        }
    }

    private static void CollectFacebookNodes(JsonElement node, string province, List<CrawledItemCandidate> items, HashSet<string> seenUrls)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            string? message = null;
            if (node.TryGetProperty("message", out var msgObj) && msgObj.ValueKind == JsonValueKind.Object)
                message = ReadJsonString(msgObj, "text");
            if (string.IsNullOrWhiteSpace(message)
                && node.TryGetProperty("message_with_entities", out var mweObj)
                && mweObj.ValueKind == JsonValueKind.Object)
                message = ReadJsonString(mweObj, "text");

            var url = ReadJsonString(node, "url")
                ?? ReadJsonString(node, "permalink_url")
                ?? ReadJsonString(node, "wwwURL");
            var postId = ReadJsonString(node, "post_id") ?? ReadJsonString(node, "id");
            if (!string.IsNullOrWhiteSpace(message) && !string.IsNullOrWhiteSpace(url)
                && url.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
            {
                var canonical = CrawlImportService.CanonicalUrl(url);
                if (!string.IsNullOrWhiteSpace(canonical) && seenUrls.Add(canonical))
                {
                    var creationTs = ReadJsonLong(node, "creation_time") ?? ReadJsonLong(node, "publish_time");
                    if (!creationTs.HasValue
                        && node.TryGetProperty("comet_sections", out var csProp) && csProp.ValueKind == JsonValueKind.Object
                        && csProp.TryGetProperty("context_layout", out var clProp) && clProp.ValueKind == JsonValueKind.Object
                        && clProp.TryGetProperty("story", out var stProp) && stProp.ValueKind == JsonValueKind.Object)
                    {
                        creationTs = ReadJsonLong(stProp, "creation_time") ?? ReadJsonLong(stProp, "publish_time");
                    }
                    var parsedCreationUtc = ParseUnixTimestampUtc(creationTs);
                    if (parsedCreationUtc.HasValue && parsedCreationUtc.Value < DateTime.UtcNow.AddDays(-180))
                    {
                        return;
                    }
                    items.Add(new CrawledItemCandidate(
                        ExternalId: postId ?? ExtractFacebookPostId(canonical),
                        Url: canonical,
                        Title: message.Split('\n')[0],
                        Content: message,
                        AuthorName: null,
                        PropertyTypeHint: null,
                        ProvinceHint: null,
                        WardHint: null,
                        PriceTextHint: null,
                        ExactPriceHint: null,
                        AreaHint: null,
                        PhoneHint: ExtractFirstPhone(message),
                        RawJson: node.GetRawText(),
                        PostedAtUtc: parsedCreationUtc ?? DateTime.UtcNow));
                }
            }

            foreach (var prop in node.EnumerateObject())
                CollectFacebookNodes(prop.Value, province, items, seenUrls);
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in node.EnumerateArray())
                CollectFacebookNodes(el, province, items, seenUrls);
        }
    }

    private static JsonElement? FindJsonArrayByProperty(JsonElement node, string arrayName, string expectedItemProp)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty(arrayName, out var arr) && arr.ValueKind == JsonValueKind.Array
                && arr.GetArrayLength() > 0 && arr[0].ValueKind == JsonValueKind.Object
                && arr[0].TryGetProperty(expectedItemProp, out _))
            {
                return arr;
            }
            foreach (var prop in node.EnumerateObject())
            {
                var found = FindJsonArrayByProperty(prop.Value, arrayName, expectedItemProp);
                if (found.HasValue) return found;
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in node.EnumerateArray())
            {
                var found = FindJsonArrayByProperty(el, arrayName, expectedItemProp);
                if (found.HasValue) return found;
            }
        }
        return null;
    }

    private static string? ReadJsonString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop)) return null;
        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            JsonValueKind.Number => prop.GetRawText(),
            _ => null
        };
    }

    private static decimal? ReadJsonDecimal(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop)) return null;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var dec)) return dec;
        if (prop.ValueKind == JsonValueKind.String && decimal.TryParse(prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return null;
    }

    public static string BuildCompactSearchKeyword(
        string? transactionType,
        string? propertyTypeName,
        string? areaName,
        string? provinceName) =>
        BuildSearchKeywordInternal(
            string.Equals(transactionType, "CHO_THUE", StringComparison.OrdinalIgnoreCase) ? "cho thuê" : "bán",
            propertyTypeName,
            areaName,
            provinceName);

    public static string BuildDemandSearchKeyword(
        string? transactionType,
        string? propertyTypeName,
        string? areaName,
        string? provinceName) =>
        BuildSearchKeywordInternal(
            string.Equals(transactionType, "CHO_THUE", StringComparison.OrdinalIgnoreCase) ? "cần thuê" : "cần mua",
            propertyTypeName,
            areaName,
            provinceName);

    private static string BuildSearchKeywordInternal(
        string txPrefix,
        string? propertyTypeName,
        string? areaName,
        string? provinceName)
    {
        var typeNorm = RealEstateTextExtractor.Normalize(propertyTypeName ?? "");
        string? compactType = typeNorm switch
        {
            var t when t.Contains("dat", StringComparison.Ordinal) => "đất",
            var t when t.Contains("biet thu", StringComparison.Ordinal) => "biệt thự",
            var t when t.Contains("chung cu", StringComparison.Ordinal) || t.Contains("can ho", StringComparison.Ordinal) => "chung cư",
            var t when t.Contains("phong tro", StringComparison.Ordinal) => "phòng trọ",
            var t when t.Contains("mat bang", StringComparison.Ordinal) => "mặt bằng",
            var t when t.Contains("nha", StringComparison.Ordinal) => "nhà",
            var t when !string.IsNullOrWhiteSpace(t) => propertyTypeName!.Split('/')[0].Trim(),
            _ => "nhà đất"
        };

        var compactArea = areaName;
        if (!string.IsNullOrWhiteSpace(compactArea))
        {
            compactArea = Regex.Replace(compactArea.Trim(), @"^(?:Phường|Xã|Thị trấn|Quận|Huyện|Thành phố|Thị xã)\s+", "", RegexOptions.IgnoreCase);
        }

        var cleanProvince = StripProvincePrefix(provinceName);
        return string.Join(" ", new[] { txPrefix, compactType, compactArea, cleanProvince }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    private static string? StripProvincePrefix(string? provinceName)
    {
        if (string.IsNullOrWhiteSpace(provinceName)) return null;
        return Regex.Replace(provinceName.Trim(), @"^(?:Tỉnh|Thành phố|TP\.?)\s+", "", RegexOptions.IgnoreCase).Trim();
    }

    private static readonly string[] TikTokNgheAnAreas =
    [
        "TP Vinh Nghệ An", "Cửa Lò Nghệ An", "Nghi Lộc Nghệ An", "Hưng Nguyên Nghệ An",
        "Diễn Châu Nghệ An", "Quỳnh Lưu Nghệ An", "Hoàng Mai Nghệ An", "Đô Lương Nghệ An",
        "Nam Đàn Nghệ An", "Thái Hòa Nghệ An", "Yên Thành Nghệ An"
    ];

    private static readonly string[] TikTokHaTinhAreas =
    [
        "TP Hà Tĩnh", "Kỳ Anh Hà Tĩnh", "Nghi Xuân Hà Tĩnh", "Thạch Hà Hà Tĩnh",
        "Hồng Lĩnh Hà Tĩnh", "Cẩm Xuyên Hà Tĩnh", "Can Lộc Hà Tĩnh", "Đức Thọ Hà Tĩnh"
    ];

    private static List<string> BuildExpandedTikTokQueries(MultiSourceCrawlRequest request)
    {
        var prov = StripProvincePrefix(request.Province) ?? "Nghệ An";
        var primary = request.Keyword.Contains(prov, StringComparison.OrdinalIgnoreCase)
            ? request.Keyword.Trim()
            : $"{request.Keyword.Trim()} {prov}".Trim();

        var queries = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddQuery(string q)
        {
            if (!string.IsNullOrWhiteSpace(q) && seen.Add(q.Trim()))
                queries.Add(q.Trim());
        }

        AddQuery(primary);
        AddQuery(BuildBroadKeyword(request));

        var kwNorm = RealEstateTextExtractor.Normalize(request.Keyword);
        var isRent = string.Equals(request.TransactionType, "CHO_THUE", StringComparison.OrdinalIgnoreCase) || kwNorm.Contains("thue", StringComparison.Ordinal);
        string[] prefixes = request.DemandOnly
            ? (isRent ? ["cần thuê nhà đất", "tìm thuê nhà"] : ["cần mua đất", "cần mua nhà", "tìm mua đất"])
            : isRent
                ? ["cho thuê nhà", "cho thuê mặt bằng"]
                : kwNorm.Contains("dat", StringComparison.Ordinal)
                    ? ["bán đất", "bán đất nền"]
                    : kwNorm.Contains("chung cu", StringComparison.Ordinal) || kwNorm.Contains("can ho", StringComparison.Ordinal)
                        ? ["bán chung cư", "bán căn hộ"]
                        : kwNorm.Contains("nha", StringComparison.Ordinal) && !kwNorm.Contains("nha dat", StringComparison.Ordinal)
                            ? ["bán nhà", "nhà đẹp cần bán"]
                            : ["bán đất", "bán nhà", "bất động sản"];

        var areas = RealEstateTextExtractor.Normalize(prov).Contains("ha tinh", StringComparison.Ordinal)
            ? TikTokHaTinhAreas
            : TikTokNgheAnAreas;

        foreach (var area in areas)
        {
            foreach (var p in prefixes)
            {
                AddQuery($"{p} {area}");
            }
        }

        return queries;
    }

    private static string BuildBroadKeyword(MultiSourceCrawlRequest request)
    {
        var prov = StripProvincePrefix(request.Province) ?? "Nghệ An";
        if (request.DemandOnly)
        {
            var txPrefix = string.Equals(request.TransactionType, "CHO_THUE", StringComparison.OrdinalIgnoreCase)
                ? "cần thuê"
                : "cần mua";
            var kwNorm = RealEstateTextExtractor.Normalize(request.Keyword);
            var typePart = kwNorm.Contains("dat", StringComparison.Ordinal) ? "đất"
                : kwNorm.Contains("chung cu", StringComparison.Ordinal) ? "chung cư"
                : kwNorm.Contains("nha", StringComparison.Ordinal) ? "nhà"
                : "nhà đất";
            return $"{txPrefix} {typePart} {prov}";
        }

        return request.Keyword.Contains(prov, StringComparison.OrdinalIgnoreCase)
            ? request.Keyword
            : $"{request.Keyword} {prov}";
    }

    private static string? ExtractFirstPhone(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text, @"(?<!\d)(?:\+?84|0)(?:3|5|7|8|9)(?:[\s.\-]?\d){8}(?!\d)");
        if (!m.Success) return null;
        return Regex.Replace(m.Value, @"[\s.\-]", "");
    }

    private static bool IsLikelyBuyerDemandCandidate(CrawledItemCandidate item)
        => SalerDealMatcher.IsGenuineBuyerDemand(item.Title, item.Content);

    private static bool IsNhaTotRealEstateCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return true;
        var norm = RealEstateTextExtractor.Normalize(category);
        string[] reHints = ["nha", "dat", "can ho", "chung cu", "biet thu", "phong tro", "mat bang", "van phong", "bat dong san"];
        return reHints.Any(h => norm.Contains(h, StringComparison.Ordinal));
    }

    private static bool IsTargetProvince(string? region, string targetProvince)
    {
        if (string.IsNullOrWhiteSpace(region)) return true;
        var regNorm = RealEstateTextExtractor.Normalize(region);
        var targetNorm = RealEstateTextExtractor.Normalize(targetProvince);
        return regNorm.Contains(targetNorm, StringComparison.Ordinal);
    }

    private static bool IsRelevantRealEstateCandidate(CrawledItemCandidate item, string targetProvince)
    {
        if (SalerDealMatcher.IsSocialDirectoryNoise(item.Title, item.Content))
            return false;
        if (!IsNhaTotRealEstateCategory(item.PropertyTypeHint))
            return false;
        if (!IsTargetProvince(item.ProvinceHint, targetProvince))
            return false;

        var combined = RealEstateTextExtractor.Normalize($"{item.Title} {item.Content} {item.PropertyTypeHint}");
        if (string.IsNullOrWhiteSpace(combined) || combined.Length < 15)
            return false;

        string[] blockedNoise =
        [
            "capcut is a new", "tiktok awards", "bat coc", "khung bo", "chinh quyen",
            "tuyen dung", "tap vu", "lao dong pho thong", "gaming phone", "cho lap xuong",
            "ao thun", "may anh", "dslr", "thinkpad", "dell precision", "yamaha",
            "ford everest", "cap dieu khien", "vay tin chap", "vay nong", "sim so dep"
        ];
        if (blockedNoise.Any(b => combined.Contains(b, StringComparison.Ordinal)))
            return false;

        string[] realEstateSignals =
        [
            "nha", "dat", "can ho", "chung cu", "biet thu", "bds", "bat dong san",
            "phong tro", "mat bang", "lo dat", "so do", "so hong", "m2", "trieu/m2", "ty"
        ];
        if (!realEstateSignals.Any(s => combined.Contains(s, StringComparison.Ordinal)))
            return false;

        string[] otherProvinceSignals =
        [
            "ho chi minh", "tp hcm", "tphcm", "binh duong", "dong nai", "ha noi", "long an",
            "can tho", "hung yen", "thai binh", "tien hai", "da nang", "hai phong",
            "thu duc", "go vap", "binh thanh", "quan 10", "pho hien"
        ];
        string[] targetSignals = RealEstateTextExtractor.Normalize(targetProvince).Contains("ha tinh", StringComparison.Ordinal)
            ? [
                "ha tinh", "hong linh", "ky anh", "thach ha", "can loc", "duc tho",
                "nghi xuan", "xuan an", "cam xuyen", "loc ha", "huong son", "huong khe",
                "vu quang", "thien cam"
            ]
            : [
                "nghe an", "vinh", "cua lo", "hung nguyen", "dien chau", "nghi loc",
                "quynh luu", "nam dan", "do luong", "thai hoa", "hoang mai", "hung binh",
                "ben thuy", "truong thi", "le loi", "ha huy tap", "nghi kim", "nghi phu",
                "nghi an", "nghi duc", "nghi lien", "nghi phong", "nghi thai", "quan bau",
                "hung dung", "hung loc", "hung dong", "hung chinh", "hung phuc", "hung hoa",
                "dong vinh", "cua nam", "quang trung", "le mao", "hong son", "doi cung",
                "vinh tan", "trung do", "truong vinh", "thanh vinh", "vinh phu", "vinh loc",
                "vinh hung", "vsip", "ecopark vinh", "tan ky", "anh son", "thanh chuong",
                "yen thanh", "nghia dan", "quy hop", "con cuong", "nam cam", "ql46"
            ];

        var urlNorm = RealEstateTextExtractor.Normalize(item.Url);
        string[] targetUrlHints = RealEstateTextExtractor.Normalize(targetProvince).Contains("ha tinh", StringComparison.Ordinal)
            ? ["hatinh", "ha-tinh"]
            : ["nghean", "nghe-an", "tpvinh", "vinhna", "vinh-nghe-an"];

        var hasOtherProvince = otherProvinceSignals.Any(p => combined.Contains(p, StringComparison.Ordinal));
        var hasTargetProvince = targetSignals.Any(t => combined.Contains(t, StringComparison.Ordinal))
            || targetUrlHints.Any(u => urlNorm.Contains(u, StringComparison.Ordinal));
        if (hasOtherProvince && !hasTargetProvince)
            return false;
        if (string.IsNullOrWhiteSpace(item.ProvinceHint) && !hasTargetProvince)
            return false;

        return true;
    }

    private static string NormalizeProvinceSlug(string province) =>
        RealEstateTextExtractor.Normalize(province).Contains("ha tinh", StringComparison.Ordinal) ? "ha-tinh" : "nghe-an";

    private static string? ExtractFacebookPostId(string url)
    {
        var m = Regex.Match(url, @"(?:posts|permalink|videos)/(\d+)|story_fbid=(\d+)");
        if (!m.Success) return null;
        return !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value;
    }

    private static string ResolveAppDataPath(string child)
    {
        var cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web", "App_Data");
        if (Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web")))
            return Path.Combine(cwdCandidate, child);
        return Path.Combine(Directory.GetCurrentDirectory(), "App_Data", child);
    }

    private static string Sha256Hex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
