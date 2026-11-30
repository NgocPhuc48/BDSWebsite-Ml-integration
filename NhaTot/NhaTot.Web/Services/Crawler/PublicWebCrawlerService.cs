using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Crawler;

public sealed class PublicWebCrawlerService(
    NhaTotDbContext db,
    IHttpClientFactory httpClientFactory,
    CrawlExtractionService extraction,
    ILogger<PublicWebCrawlerService> logger) : IPublicWebCrawlerService
{
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> SourceGates = new();

    private static readonly Regex ScriptStyleRegex = new(
        @"<(?:script|style|noscript)\b[^>]*>[\s\S]*?</(?:script|style|noscript)>|<!--[\s\S]*?-->",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    private static readonly Regex HtmlTagRegex = new(
        @"<[^>]+>",
        RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    private static readonly Regex AnchorHrefRegex = new(
        @"<a\b[^>]*?\bhref\s*=\s*(?:""([^""]+)""|'([^']+)'|([^\s>""']+))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    private static readonly Regex JsonLdScriptRegex = new(
        @"<script\b[^>]*type\s*=\s*(?:""application/ld\+json""|'application/ld\+json'|application/ld\+json)[^>]*>([\s\S]*?)</script>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    private static readonly Regex H1Regex = new(
        @"<h1\b[^>]*>([\s\S]*?)</h1>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex TitleTagRegex = new(
        @"<title\b[^>]*>([\s\S]*?)</title>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex MetaTagRegex = new(
        @"<meta\b[^>]*?(?:property|name)\s*=\s*(?:""([^""]+)""|'([^']+)')[^>]*?content\s*=\s*(?:""([^""]*)""|'([^']*)')",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly string[] BlockedSocialHosts =
    [
        "facebook.com", "fb.com", "fb.watch", "tiktok.com"
    ];

    private static readonly string[] StaticAssetExtensions =
    [
        ".css", ".js", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".ico",
        ".woff", ".woff2", ".ttf", ".eot", ".pdf", ".zip", ".mp4", ".mp3"
    ];

    private sealed class RateState
    {
        public long? LastRequestTicks;
    }

    private sealed record FetchOutcome(
        bool Success,
        bool AuthCaptchaStopped,
        bool BlockedOffDomain,
        HttpStatusCode? StatusCode,
        Uri? FinalUri,
        string? ContentType,
        string? Body,
        string? ErrorReason);

    private sealed record CandidateTarget(Uri Uri, string? PreloadedHtml = null, JsonElement? InlineJson = null);

    internal sealed record AllowedTarget(string Host, int? Port, bool IsIpAddress);

    private sealed record DiscoveryResult(
        List<CandidateTarget> Candidates,
        bool AuthCaptchaStopped = false,
        string? AuthStopReason = null);

    private sealed record ParsedDetail(
        bool HasJsonLdRealEstate,
        string? Title,
        string? Description,
        decimal? JsonLdPriceVnd,
        string? PriceText,
        decimal? AreaM2,
        string? TransactionType,
        string? PropertyType,
        string? Province,
        string? District,
        string? Ward,
        string? Phone,
        string? ExternalId,
        string? JsonLdRaw,
        string VisibleText);

    public async Task<CrawlRunResult> RunSourceAsync(int sourceId, string triggerType, CancellationToken ct = default)
    {
        var source = await db.NguonDuLieus.FirstOrDefaultAsync(x => x.MaNguon == sourceId, ct);
        if (source == null)
        {
            return new CrawlRunResult(null, 0, "FAILED", $"Không tìm thấy nguồn dữ liệu #{sourceId}.", 0, 0, 0, 0, 1, Array.Empty<long>());
        }

        if (!string.Equals(source.TrangThai, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return new CrawlRunResult(null, 0, "IDLE", $"Nguồn #{sourceId} đang tắt ({source.TrangThai}).", 0, 0, 0, 0, 0, Array.Empty<long>());
        }

        var gate = SourceGates.GetOrAdd(sourceId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct))
        {
            var activeId = await db.CrawlRuns.AsNoTracking()
                .Where(r => r.SourceId == sourceId && r.Status == "RUNNING")
                .OrderByDescending(r => r.Id)
                .Select(r => (long?)r.Id)
                .FirstOrDefaultAsync(ct);

            return new CrawlRunResult(
                activeId,
                0,
                "ALREADY_RUNNING",
                "Nguồn này đang có lượt quét đang chạy.",
                0, 0, 0, 0, 0,
                activeId.HasValue ? new[] { activeId.Value } : Array.Empty<long>());
        }

        try
        {
            return await ExecuteSourceRunAsync(source, triggerType, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<CrawlRunResult> RunAllActiveAsync(
        string triggerType,
        int? provinceId = null,
        int? propertyTypeId = null,
        CancellationToken ct = default)
    {
        var sourceIds = await db.NguonDuLieus
            .AsNoTracking()
            .Where(x => x.TrangThai == "ACTIVE")
            .OrderBy(x => x.MaNguon)
            .Select(x => x.MaNguon)
            .ToListAsync(ct);

        if (sourceIds.Count == 0)
        {
            return new CrawlRunResult(null, 0, "IDLE", "Không có nguồn web công khai nào đang bật (ACTIVE).", 0, 0, 0, 0, 0, Array.Empty<long>());
        }

        var runIds = new List<long>();
        var totalDiscovered = 0;
        var totalInserted = 0;
        var totalUpdated = 0;
        var totalDuplicate = 0;
        var totalErrors = 0;
        var completedCount = 0;
        var stoppedAuthCount = 0;
        var failedCount = 0;
        string? lastReason = null;

        foreach (var sourceId in sourceIds)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var r = await RunSourceAsync(sourceId, triggerType, ct);
                if (r.CrawlRunId.HasValue) runIds.Add(r.CrawlRunId.Value);
                totalDiscovered += r.DiscoveredCount;
                totalInserted += r.InsertedCount;
                totalUpdated += r.UpdatedCount;
                totalDuplicate += r.DuplicateCount;
                totalErrors += r.ErrorCount;
                if (!string.IsNullOrWhiteSpace(r.StopReason)) lastReason = r.StopReason;

                if (r.Status == "COMPLETED" || r.Status == "ALREADY_RUNNING") completedCount++;
                else if (r.Status == "STOPPED_AUTH_CAPTCHA") stoppedAuthCount++;
                else if (r.Status == "FAILED") failedCount++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Lỗi không mong muốn khi quét nguồn #{SourceId}", sourceId);
                totalErrors++;
                failedCount++;
                lastReason = ex.Message;
            }
        }

        var overallStatus = completedCount > 0
            ? "COMPLETED"
            : stoppedAuthCount > 0
                ? "STOPPED_AUTH_CAPTCHA"
                : failedCount > 0 ? "FAILED" : "IDLE";

        return new CrawlRunResult(
            runIds.FirstOrDefault() is > 0 ? runIds[0] : null,
            sourceIds.Count,
            overallStatus,
            completedCount > 0 ? null : lastReason,
            totalDiscovered,
            totalInserted,
            totalUpdated,
            totalDuplicate,
            totalErrors,
            runIds);
    }

    private async Task<CrawlRunResult> ExecuteSourceRunAsync(NguonDuLieu source, string triggerType, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        // Recover stale RUNNING rows older than 15 minutes
        var staleThreshold = now.AddMinutes(-15);
        var staleRuns = await db.CrawlRuns
            .Where(r => r.SourceId == source.MaNguon && r.Status == "RUNNING" && r.StartedAtUtc < staleThreshold)
            .ToListAsync(ct);
        foreach (var stale in staleRuns)
        {
            stale.Status = "FAILED";
            stale.CompletedAtUtc = now;
            stale.StopReason = "Khôi phục trạng thái RUNNING quá hạn.";
        }
        if (staleRuns.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        var activeRun = await db.CrawlRuns.AsNoTracking()
            .Where(r => r.SourceId == source.MaNguon && r.Status == "RUNNING")
            .OrderByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);
        if (activeRun != null)
        {
            return new CrawlRunResult(
                activeRun.Id,
                0,
                "ALREADY_RUNNING",
                "Nguồn này đang có lượt quét đang chạy.",
                0, 0, 0, 0, 0,
                new[] { activeRun.Id });
        }

        if (!Uri.TryCreate(source.DiaChiWebsite?.Trim(), UriKind.Absolute, out var seedUri)
            || (seedUri.Scheme != Uri.UriSchemeHttp && seedUri.Scheme != Uri.UriSchemeHttps)
            || IsBlockedSocialHost(seedUri.Host))
        {
            var invalidRun = new CrawlRun
            {
                SourceId = source.MaNguon,
                TriggerType = NormalizeTrigger(triggerType),
                Status = "FAILED",
                StopReason = "URL nguồn không hợp lệ hoặc không được phép quét tự động.",
                ErrorCount = 1,
                StartedAtUtc = now,
                CompletedAtUtc = now
            };
            source.LastError = invalidRun.StopReason;
            db.CrawlRuns.Add(invalidRun);
            await db.SaveChangesAsync(ct);
            return new CrawlRunResult(invalidRun.Id, 1, invalidRun.Status, invalidRun.StopReason, 0, 0, 0, 0, 1, new[] { invalidRun.Id });
        }

        var allowedTargets = BuildAllowedTargets(source.AllowedDomains, seedUri);
        if (!IsUriAllowed(seedUri, allowedTargets))
        {
            var blockedRun = new CrawlRun
            {
                SourceId = source.MaNguon,
                TriggerType = NormalizeTrigger(triggerType),
                Status = "FAILED",
                StopReason = $"Tên miền {seedUri.Host} không nằm trong danh sách được phép.",
                ErrorCount = 1,
                StartedAtUtc = now,
                CompletedAtUtc = now
            };
            source.LastError = blockedRun.StopReason;
            db.CrawlRuns.Add(blockedRun);
            await db.SaveChangesAsync(ct);
            return new CrawlRunResult(blockedRun.Id, 1, blockedRun.Status, blockedRun.StopReason, 0, 0, 0, 0, 1, new[] { blockedRun.Id });
        }

        var crawlRun = new CrawlRun
        {
            SourceId = source.MaNguon,
            TriggerType = NormalizeTrigger(triggerType),
            Status = "RUNNING",
            StartedAtUtc = now
        };
        db.CrawlRuns.Add(crawlRun);
        await db.SaveChangesAsync(ct);

        var postsLimit = await db.LichCaoDuLieus.AsNoTracking()
            .Where(x => x.Id == 1)
            .Select(x => (int?)x.PostsPerSource)
            .FirstOrDefaultAsync(ct) ?? 20;
        postsLimit = Math.Clamp(postsLimit, 1, 100);

        var catalog = await extraction.LoadCatalogAsync(ct);
        var client = httpClientFactory.CreateClient("PublicWebCrawler");
        var minIntervalSeconds = Math.Max(1, source.MinRequestIntervalSeconds);
        var rateState = new RateState();

        try
        {
            var seedFetch = await FetchWithGuardsAsync(client, seedUri, allowedTargets, minIntervalSeconds, rateState, ct);
            if (seedFetch.AuthCaptchaStopped)
            {
                return await FinalizeAuthStopAsync(source, crawlRun, seedFetch.ErrorReason ?? "Gặp yêu cầu đăng nhập/CAPTCHA.", ct);
            }

            if (!seedFetch.Success || seedFetch.FinalUri == null || seedFetch.Body == null)
            {
                crawlRun.ErrorCount++;
                LogSystemError(
                    seedFetch.BlockedOffDomain ? "WEB_CRAWL_REDIRECT" : "WEB_CRAWL_FETCH",
                    seedFetch.ErrorReason ?? $"Không tải được URL nguồn: {seedUri.AbsoluteUri}");
                crawlRun.Status = "COMPLETED";
                crawlRun.CompletedAtUtc = DateTime.UtcNow;
                source.LastCrawledAtUtc = DateTime.UtcNow;
                source.LastError = seedFetch.ErrorReason;
                await db.SaveChangesAsync(CancellationToken.None);
                return ToResult(crawlRun);
            }

            var discovery = await DiscoverCandidatesAsync(
                client,
                source.SourceType,
                seedFetch.FinalUri,
                seedFetch.ContentType,
                seedFetch.Body,
                allowedTargets,
                crawlRun,
                minIntervalSeconds,
                rateState,
                postsLimit,
                ct);

            if (discovery.AuthCaptchaStopped)
            {
                return await FinalizeAuthStopAsync(source, crawlRun, discovery.AuthStopReason ?? "Gặp yêu cầu đăng nhập/CAPTCHA.", ct);
            }

            var candidates = discovery.Candidates;
            crawlRun.DiscoveredCount = candidates.Count;

            foreach (var candidate in candidates)
            {
                if (ct.IsCancellationRequested) break;

                string? detailHtml = candidate.PreloadedHtml;
                Uri effectiveUri = candidate.Uri;

                if (detailHtml == null && candidate.InlineJson == null)
                {
                    var detailFetch = await FetchWithGuardsAsync(client, candidate.Uri, allowedTargets, minIntervalSeconds, rateState, ct);
                    if (detailFetch.AuthCaptchaStopped)
                    {
                        return await FinalizeAuthStopAsync(source, crawlRun, detailFetch.ErrorReason ?? "Gặp yêu cầu đăng nhập/CAPTCHA.", ct);
                    }

                    if (!detailFetch.Success || detailFetch.FinalUri == null || detailFetch.Body == null)
                    {
                        crawlRun.ErrorCount++;
                        LogSystemError(
                            detailFetch.BlockedOffDomain ? "WEB_CRAWL_REDIRECT" : "WEB_CRAWL_FETCH",
                            detailFetch.ErrorReason ?? $"Lỗi tải trang chi tiết: {candidate.Uri.AbsoluteUri}");
                        continue;
                    }

                    effectiveUri = detailFetch.FinalUri;
                    detailHtml = detailFetch.Body;
                }

                ParsedDetail parsed;
                if (detailHtml != null)
                {
                    parsed = ParseHtmlDetail(detailHtml, effectiveUri, catalog);
                }
                else
                {
                    parsed = ParseInlineJsonDetail(candidate.InlineJson!.Value, effectiveUri);
                }

                var canonicalUrl = CrawlImportService.CanonicalUrl(effectiveUri.AbsoluteUri);
                if (string.IsNullOrEmpty(canonicalUrl))
                    canonicalUrl = effectiveUri.AbsoluteUri;
                if (canonicalUrl.Length > 1500)
                    canonicalUrl = canonicalUrl[..1500];

                var combinedForCheck = string.Join("\n", new[] { parsed.Title, parsed.PriceText, parsed.AreaM2?.ToString(CultureInfo.InvariantCulture), parsed.Ward, parsed.District, parsed.Province, parsed.Description, parsed.VisibleText }.Where(s => !string.IsNullOrWhiteSpace(s)));
                var checkExtract = RealEstateTextExtractor.ExtractDetailed(combinedForCheck, catalog.Provinces, catalog.Wards);

                var hasPrice = parsed.JsonLdPriceVnd is > 0
                    || checkExtract.ExactPrice.HasValue
                    || checkExtract.PriceMin.HasValue
                    || checkExtract.PriceMax.HasValue;
                var hasArea = parsed.AreaM2 is > 0 || checkExtract.Area.HasValue;
                var hasPropertyType = !string.IsNullOrWhiteSpace(parsed.PropertyType) || checkExtract.Type != null;
                var hasRealEstateIntent = checkExtract.ContentType != null;

                var isEmptySkeleton = !parsed.HasJsonLdRealEstate && (
                    parsed.VisibleText.Length < 40
                    || IsSkeletonText(parsed.VisibleText, hasPrice, hasArea)
                    || (!hasPrice
                        && !hasArea
                        && !hasPropertyType
                        && !hasRealEstateIntent));

                if (isEmptySkeleton)
                {
                    crawlRun.ErrorCount++;
                    LogSystemError(
                        "WEB_CRAWL_EXTRACT",
                        $"HTTP 200 nhưng thiếu nội dung chi tiết BĐS: {canonicalUrl}");
                    continue;
                }

                await UpsertCandidateAsync(source, crawlRun, canonicalUrl, parsed, catalog, ct);
            }

            crawlRun.Status = "COMPLETED";
            crawlRun.CompletedAtUtc = DateTime.UtcNow;
            source.LastCrawledAtUtc = DateTime.UtcNow;
            source.LastError = null;
            await db.SaveChangesAsync(CancellationToken.None);
            return ToResult(crawlRun);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            crawlRun.Status = "FAILED";
            crawlRun.StopReason = "Lượt quét đã bị hủy.";
            crawlRun.CompletedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Crawler gặp lỗi khi quét nguồn #{SourceId}", source.MaNguon);
            crawlRun.Status = "FAILED";
            crawlRun.StopReason = Truncate(ex.Message, 950);
            crawlRun.ErrorCount++;
            crawlRun.CompletedAtUtc = DateTime.UtcNow;
            source.LastError = crawlRun.StopReason;
            await db.SaveChangesAsync(CancellationToken.None);
            return ToResult(crawlRun);
        }
    }

    private async Task<CrawlRunResult> FinalizeAuthStopAsync(NguonDuLieu source, CrawlRun crawlRun, string reason, CancellationToken ct)
    {
        crawlRun.Status = "STOPPED_AUTH_CAPTCHA";
        crawlRun.StopReason = Truncate(reason, 950);
        crawlRun.CompletedAtUtc = DateTime.UtcNow;
        source.LastError = crawlRun.StopReason;
        source.LastCrawledAtUtc = DateTime.UtcNow;
        LogSystemError("WEB_CRAWL_AUTH_CAPTCHA", crawlRun.StopReason);
        await db.SaveChangesAsync(CancellationToken.None);
        return ToResult(crawlRun);
    }

    private void LogSystemError(string step, string detail)
    {
        db.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
        {
            MaDuLieu = null,
            BuocXuLy = Truncate(step, 100),
            KetQua = "ERROR",
            ChiTiet = Truncate(detail, 1000),
            ThoiDiem = DateTime.UtcNow
        });
    }

    private async Task UpsertCandidateAsync(
        NguonDuLieu source,
        CrawlRun crawlRun,
        string canonicalUrl,
        ParsedDetail parsed,
        CrawlExtractionCatalog catalog,
        CancellationToken ct)
    {
        var title = string.IsNullOrWhiteSpace(parsed.Title) ? canonicalUrl : parsed.Title.Trim();
        if (title.Length > 500) title = title[..500];

        var bodyParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(parsed.Title)) bodyParts.Add(parsed.Title.Trim());
        if (!string.IsNullOrWhiteSpace(parsed.TransactionType)) bodyParts.Add($"Giao dịch: {parsed.TransactionType}");
        if (!string.IsNullOrWhiteSpace(parsed.PropertyType)) bodyParts.Add($"Loại: {parsed.PropertyType}");
        if (!string.IsNullOrWhiteSpace(parsed.PriceText)) bodyParts.Add($"Giá: {parsed.PriceText}");
        else if (parsed.JsonLdPriceVnd is > 0) bodyParts.Add($"Giá: {parsed.JsonLdPriceVnd.Value:0.##} VND");
        if (parsed.AreaM2 is > 0) bodyParts.Add($"Diện tích: {parsed.AreaM2.Value.ToString("0.##", CultureInfo.InvariantCulture)} m2");

        var addrParts = new[] { parsed.Ward, parsed.District, parsed.Province }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        if (addrParts.Length > 0) bodyParts.Add($"Địa chỉ: {string.Join(", ", addrParts)}");
        if (!string.IsNullOrWhiteSpace(parsed.Description)) bodyParts.Add(parsed.Description.Trim());
        if (!string.IsNullOrWhiteSpace(parsed.Phone)) bodyParts.Add($"Liên hệ: {parsed.Phone.Trim()}");

        var noiDungGoc = string.Join("\n", bodyParts);
        if (string.IsNullOrWhiteSpace(noiDungGoc))
            noiDungGoc = parsed.VisibleText;

        var urlHash = Sha256UpperHex(canonicalUrl);
        var contentHash = Sha256UpperHex(noiDungGoc.Normalize().Trim());
        var maTinNguon = DeriveStableExternalId(parsed.ExternalId, canonicalUrl);

        decimal? giaMin = null;
        decimal? giaMax = null;
        string? giaRaoVnd = null;

        if (parsed.JsonLdPriceVnd is > 0)
        {
            giaRaoVnd = parsed.JsonLdPriceVnd.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }
        else
        {
            var priceInfo = RealEstateTextExtractor.ExtractPriceInfo(noiDungGoc);
            if (priceInfo.ExactPrice is > 0)
            {
                giaRaoVnd = priceInfo.ExactPrice.Value.ToString("0.##", CultureInfo.InvariantCulture);
            }
            else if (priceInfo.PriceMin.HasValue && priceInfo.PriceMax.HasValue)
            {
                giaMin = priceInfo.PriceMin;
                giaMax = priceInfo.PriceMax;
            }
        }

        var snapshotJson = JsonSerializer.Serialize(new
        {
            origin = "PUBLIC_WEB_CRAWL",
            sourceId = source.MaNguon,
            sourceUrl = canonicalUrl,
            title,
            priceVnd = parsed.JsonLdPriceVnd,
            priceText = parsed.PriceText,
            areaM2 = parsed.AreaM2,
            transactionType = parsed.TransactionType,
            propertyType = parsed.PropertyType,
            province = parsed.Province,
            district = parsed.District,
            ward = parsed.Ward,
            phone = parsed.Phone,
            jsonLd = parsed.JsonLdRaw
        });

        var existing = await FindExistingAsync(source.MaNguon, maTinNguon, urlHash, contentHash, ct);
        if (existing != null)
        {
            await HandleExistingMatchAsync(existing, crawlRun, title, noiDungGoc, snapshotJson, contentHash, giaRaoVnd, giaMin, giaMax, ct);
            return;
        }

        var entity = new DuLieuThuThap
        {
            MaNguon = source.MaNguon,
            MaTinNguon = maTinNguon,
            Urltin = canonicalUrl,
            CanonicalUrlHash = urlHash,
            TieuDe = title,
            NoiDungGoc = noiDungGoc,
            DuLieuGocJson = snapshotJson,
            HashNoiDung = contentHash,
            GiaRaoVnd = giaRaoVnd,
            GiaMinVnd = giaMin,
            GiaMaxVnd = giaMax,
            DienTich = parsed.AreaM2,
            LoaiBdsnguon = TruncateNullable(parsed.PropertyType, 150),
            TinhNguon = TruncateNullable(parsed.Province, 150),
            PhuongXaNguon = TruncateNullable(parsed.Ward, 150),
            LoaiGiaoDichDaDuyet = NormalizeTx(parsed.TransactionType),
            LoaiNoiDungDaDuyet = "OFFER",
            NgayThuThap = DateTime.UtcNow,
            CrawlRunId = crawlRun.Id,
            TrangThaiXuLy = "NEW"
        };

        CrawlExtractionService.Apply(entity, catalog);
        // Never auto-approve newly crawled items
        if (entity.TrangThaiXuLy == "APPROVED")
            entity.TrangThaiXuLy = "EXTRACTED";

        entity.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
        {
            BuocXuLy = "WEB_CRAWL_IMPORT",
            KetQua = "SUCCESS",
            ThoiDiem = DateTime.UtcNow,
            ChiTiet = Truncate($"Thu thập từ nguồn web #{source.MaNguon} (CrawlRun #{crawlRun.Id}): {canonicalUrl}", 1000)
        });

        db.DuLieuThuThaps.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
            crawlRun.InsertedCount++;
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            db.Entry(entity).State = EntityState.Detached;
            foreach (var h in entity.LichSuXuLyDuLieus)
            {
                db.Entry(h).State = EntityState.Detached;
            }

            var raceExisting = await FindExistingAsync(source.MaNguon, maTinNguon, urlHash, contentHash, ct);
            if (raceExisting != null)
            {
                await HandleExistingMatchAsync(raceExisting, crawlRun, title, noiDungGoc, snapshotJson, contentHash, giaRaoVnd, giaMin, giaMax, ct);
            }
            else
            {
                crawlRun.DuplicateCount++;
            }
        }
    }

    private async Task<DuLieuThuThap?> FindExistingAsync(
        int sourceId,
        string? maTinNguon,
        string urlHash,
        string contentHash,
        CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(maTinNguon))
        {
            var byPost = await db.DuLieuThuThaps
                .FirstOrDefaultAsync(x => x.MaNguon == sourceId && x.MaTinNguon == maTinNguon, ct);
            if (byPost != null) return byPost;
        }

        var byUrl = await db.DuLieuThuThaps
            .FirstOrDefaultAsync(x => x.MaNguon == sourceId && x.CanonicalUrlHash == urlHash, ct);
        if (byUrl != null) return byUrl;

        return await db.DuLieuThuThaps
            .FirstOrDefaultAsync(x => x.HashNoiDung == contentHash, ct);
    }

    private async Task HandleExistingMatchAsync(
        DuLieuThuThap existing,
        CrawlRun crawlRun,
        string title,
        string noiDungGoc,
        string snapshotJson,
        string contentHash,
        string? giaRaoVnd,
        decimal? giaMin,
        decimal? giaMax,
        CancellationToken ct)
    {
        var oldNumeric = RealEstateTextExtractor.TryParseGiaRaoVnd(existing.GiaRaoVnd);
        var newNumeric = RealEstateTextExtractor.TryParseGiaRaoVnd(giaRaoVnd);

        var priceChanged =
            oldNumeric != newNumeric
            || (!oldNumeric.HasValue && !newNumeric.HasValue
                && !string.Equals(existing.GiaRaoVnd?.Trim(), giaRaoVnd?.Trim(), StringComparison.OrdinalIgnoreCase))
            || existing.GiaMinVnd != giaMin
            || existing.GiaMaxVnd != giaMax;

        if (priceChanged)
        {
            var prev = !string.IsNullOrWhiteSpace(existing.GiaRaoVnd)
                ? existing.GiaRaoVnd
                : RealEstateTextExtractor.FormatPriceRange(existing.GiaMinVnd, existing.GiaMaxVnd);
            existing.PreviousGiaRaoVnd = TruncateNullable(string.IsNullOrWhiteSpace(prev) || prev == "—" ? "0" : prev, 200);
            existing.LastPriceChangeAtUtc = DateTime.UtcNow;
            existing.GiaRaoVnd = giaRaoVnd;
            existing.GiaMinVnd = giaMin;
            existing.GiaMaxVnd = giaMax;
            existing.TieuDe = title;
            existing.NoiDungGoc = noiDungGoc;
            existing.DuLieuGocJson = snapshotJson;
            existing.HashNoiDung = contentHash;
            existing.CrawlRunId = crawlRun.Id;
            existing.NgayThuThap = DateTime.UtcNow;
            existing.TrangThaiXuLy = "NEEDS_REVIEW";

            existing.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
            {
                BuocXuLy = "WEB_CRAWL_PRICE_CHANGE",
                KetQua = "SUCCESS",
                ThoiDiem = DateTime.UtcNow,
                ChiTiet = Truncate($"Phát hiện thay đổi giá từ '{existing.PreviousGiaRaoVnd}' sang '{giaRaoVnd ?? RealEstateTextExtractor.FormatPriceRange(giaMin, giaMax)}'. Chuyển về NEEDS_REVIEW.", 1000)
            });

            await db.SaveChangesAsync(ct);
            crawlRun.UpdatedCount++;
        }
        else
        {
            crawlRun.DuplicateCount++;
        }
    }

    private async Task<FetchOutcome> FetchWithGuardsAsync(
        HttpClient client,
        Uri startUri,
        IReadOnlyList<AllowedTarget> allowedTargets,
        int minIntervalSeconds,
        RateState rateState,
        CancellationToken ct)
    {
        var currentUri = startUri;
        const int maxHops = 5;

        for (var hop = 0; hop <= maxHops; hop++)
        {
            if (!IsUriAllowed(currentUri, allowedTargets))
            {
                return new FetchOutcome(false, false, true, null, currentUri, null, null,
                    $"Chuyển hướng/URL ngoài danh sách tên miền/cổng được phép: {currentUri.AbsoluteUri}");
            }

            const int maxRateRetries = 2;
            for (var attempt = 0; attempt <= maxRateRetries; attempt++)
            {
                await EnforcePacingAsync(minIntervalSeconds, rateState, ct);

                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                rateState.LastRequestTicks = Stopwatch.GetTimestamp();

                HttpResponseMessage response;
                try
                {
                    response = await client.SendAsync(request, ct);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    return new FetchOutcome(false, false, false, null, currentUri, null, null,
                        $"Lỗi kết nối tới {currentUri.AbsoluteUri}: {ex.Message}");
                }

                using (response)
                {
                    if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < maxRateRetries)
                    {
                        var delay = ResolveRetryAfter(response, minIntervalSeconds);
                        await Task.Delay(delay, ct);
                        continue;
                    }

                    var body = await response.Content.ReadAsStringAsync(ct);
                    var contentType = response.Content.Headers.ContentType?.MediaType;

                    if (IsAuthOrCaptchaResponse(response, body, out var stopReason))
                    {
                        return new FetchOutcome(false, true, false, response.StatusCode, currentUri, contentType, body, stopReason);
                    }

                    if (IsRedirect(response.StatusCode))
                    {
                        var loc = response.Headers.Location;
                        if (loc == null)
                        {
                            return new FetchOutcome(false, false, false, response.StatusCode, currentUri, contentType, body,
                                $"HTTP {(int)response.StatusCode} không có header Location.");
                        }

                        var nextUri = loc.IsAbsoluteUri ? loc : new Uri(currentUri, loc);
                        if (!IsUriAllowed(nextUri, allowedTargets))
                        {
                            return new FetchOutcome(false, false, true, response.StatusCode, nextUri, contentType, null,
                                $"Chặn chuyển hướng ra ngoài tên miền/cổng được phép: {nextUri.AbsoluteUri}");
                        }

                        currentUri = nextUri;
                        break;
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        return new FetchOutcome(false, false, false, response.StatusCode, currentUri, contentType, body,
                            $"HTTP {(int)response.StatusCode} tại {currentUri.AbsoluteUri}");
                    }

                    return new FetchOutcome(true, false, false, response.StatusCode, currentUri, contentType, body, null);
                }
            }
        }

        return new FetchOutcome(false, false, false, null, currentUri, null, null, $"Quá số lần chuyển hướng tối đa ({maxHops}).");
    }

    private static async Task EnforcePacingAsync(int minIntervalSeconds, RateState rateState, CancellationToken ct)
    {
        if (!rateState.LastRequestTicks.HasValue) return;
        var elapsed = Stopwatch.GetElapsedTime(rateState.LastRequestTicks.Value);
        var minGap = TimeSpan.FromSeconds(Math.Max(1, minIntervalSeconds));
        if (elapsed < minGap)
        {
            await Task.Delay(minGap - elapsed, ct);
        }
    }

    private static TimeSpan ResolveRetryAfter(HttpResponseMessage response, int minIntervalSeconds)
    {
        var ra = response.Headers.RetryAfter;
        if (ra?.Delta is TimeSpan delta)
        {
            var sec = Math.Clamp(delta.TotalSeconds, 1, 30);
            return TimeSpan.FromSeconds(sec);
        }
        if (ra?.Date is DateTimeOffset dto)
        {
            var sec = Math.Clamp((dto - DateTimeOffset.UtcNow).TotalSeconds, 1, 30);
            return TimeSpan.FromSeconds(sec);
        }
        return TimeSpan.FromSeconds(Math.Clamp(Math.Max(2, minIntervalSeconds), 1, 30));
    }

    private static bool IsAuthOrCaptchaResponse(HttpResponseMessage response, string body, out string reason)
    {
        if (response.Headers.TryGetValues("Cf-Mitigated", out var cfValues)
            && cfValues.Any(v => v.Contains("challenge", StringComparison.OrdinalIgnoreCase)))
        {
            reason = $"Dừng lượt quét do gặp thử thách Cloudflare CAPTCHA (HTTP {(int)response.StatusCode}).";
            return true;
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            reason = $"Dừng lượt quét do nguồn trả về HTTP {(int)response.StatusCode} (yêu cầu đăng nhập/CAPTCHA).";
            return true;
        }

        if (!string.IsNullOrWhiteSpace(body))
        {
            if (body.Contains("Attention Required! | Cloudflare", StringComparison.OrdinalIgnoreCase)
                || body.Contains("Vui lòng xác minh CAPTCHA", StringComparison.OrdinalIgnoreCase)
                || body.Contains("g-recaptcha", StringComparison.OrdinalIgnoreCase)
                || body.Contains("h-captcha", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Dừng lượt quét do phát hiện trang xác minh CAPTCHA.";
                return true;
            }

            if (body.Contains("<form", StringComparison.OrdinalIgnoreCase)
                && (body.Contains("type=\"password\"", StringComparison.OrdinalIgnoreCase) || body.Contains("name=\"captcha\"", StringComparison.OrdinalIgnoreCase))
                && (body.Contains("đăng nhập", StringComparison.OrdinalIgnoreCase) || body.Contains("login", StringComparison.OrdinalIgnoreCase)))
            {
                reason = "Dừng lượt quét do phát hiện biểu mẫu yêu cầu đăng nhập.";
                return true;
            }
        }

        reason = string.Empty;
        return false;
    }

    private async Task<DiscoveryResult> DiscoverCandidatesAsync(
        HttpClient client,
        string? configuredSourceType,
        Uri seedUri,
        string? contentType,
        string body,
        IReadOnlyList<AllowedTarget> allowedTargets,
        CrawlRun crawlRun,
        int minIntervalSeconds,
        RateState rateState,
        int limit,
        CancellationToken ct)
    {
        var type = (configuredSourceType ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(type))
        {
            var trimmed = body.TrimStart();
            if (contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true || trimmed.StartsWith('[') || trimmed.StartsWith('{'))
                type = "JSON_FEED";
            else if (contentType?.Contains("xml", StringComparison.OrdinalIgnoreCase) == true || trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("<urlset", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("<rss", StringComparison.OrdinalIgnoreCase))
                type = "RSS_SITEMAP";
            else
                type = "HTML_LISTING";
        }

        var results = new List<CandidateTarget>();
        var seenCanonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAddUrl(Uri candidateUri, JsonElement? inlineJson = null)
        {
            if (results.Count >= limit) return;
            if (!IsUriAllowed(candidateUri, allowedTargets)) return;
            if (HasStaticExtension(candidateUri.AbsolutePath)) return;
            var canon = CrawlImportService.CanonicalUrl(candidateUri.AbsoluteUri);
            if (string.IsNullOrEmpty(canon)) return;
            if (seenCanonical.Add(canon))
            {
                results.Add(new CandidateTarget(candidateUri, null, inlineJson));
            }
        }

        if (type == "JSON_FEED")
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                JsonElement arrayEl = default;
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    arrayEl = doc.RootElement;
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in new[] { "items", "listings", "data", "ads", "results" })
                    {
                        if (doc.RootElement.TryGetProperty(prop, out var arr) && arr.ValueKind == JsonValueKind.Array)
                        {
                            arrayEl = arr;
                            break;
                        }
                    }
                }

                if (arrayEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arrayEl.EnumerateArray())
                    {
                        if (results.Count >= limit) break;
                        if (el.ValueKind != JsonValueKind.Object) continue;
                        var urlStr = ReadJsonString(el, "url", "link", "permalink", "detailUrl");
                        if (!string.IsNullOrWhiteSpace(urlStr) && Uri.TryCreate(seedUri, urlStr.Trim(), out var targetUri))
                        {
                            TryAddUrl(targetUri);
                        }
                        else
                        {
                            var slug = ReadJsonString(el, "slug", "id");
                            if (!string.IsNullOrWhiteSpace(slug))
                            {
                                var synthetic = new Uri(seedUri, slug.Trim());
                                TryAddUrl(synthetic, el.Clone());
                            }
                        }
                    }
                }
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "Không phân tích được JSON_FEED tại {Url}", seedUri);
            }
            return new DiscoveryResult(results);
        }

        if (type == "RSS_SITEMAP")
        {
            var (authStopped, stopReason) = await CollectRssOrSitemapUrlsAsync(
                client,
                seedUri,
                body,
                allowedTargets,
                crawlRun,
                minIntervalSeconds,
                rateState,
                limit,
                0,
                results,
                TryAddUrl,
                ct);
            return new DiscoveryResult(results, authStopped, stopReason);
        }

        // HTML_LISTING
        var seedCanon = CrawlImportService.CanonicalUrl(seedUri.AbsoluteUri);
        foreach (Match m in AnchorHrefRegex.Matches(body))
        {
            if (results.Count >= limit) break;
            var rawHref = WebUtility.HtmlDecode(
                m.Groups[1].Success ? m.Groups[1].Value :
                m.Groups[2].Success ? m.Groups[2].Value :
                m.Groups[3].Value).Trim();

            if (string.IsNullOrWhiteSpace(rawHref)
                || rawHref.StartsWith('#')
                || rawHref.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
                || rawHref.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || rawHref.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!Uri.TryCreate(seedUri, rawHref, out var resolved)) continue;
            var resolvedCanon = CrawlImportService.CanonicalUrl(resolved.AbsoluteUri);
            if (string.Equals(resolvedCanon, seedCanon, StringComparison.OrdinalIgnoreCase)) continue;

            TryAddUrl(resolved);
        }

        // Single-page / empty-200 direct target fallback (T2-F4-01)
        if (results.Count == 0 && !body.Contains("listing-feed", StringComparison.OrdinalIgnoreCase))
        {
            results.Add(new CandidateTarget(seedUri, body));
        }

        return new DiscoveryResult(results);
    }

    private async Task<(bool AuthCaptchaStopped, string? StopReason)> CollectRssOrSitemapUrlsAsync(
        HttpClient client,
        Uri currentUri,
        string xmlBody,
        IReadOnlyList<AllowedTarget> allowedTargets,
        CrawlRun crawlRun,
        int minIntervalSeconds,
        RateState rateState,
        int limit,
        int depth,
        List<CandidateTarget> results,
        Action<Uri, JsonElement?> addUrl,
        CancellationToken ct)
    {
        if (depth > 2) return (false, null);
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xmlBody);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không phân tích được XML RSS/Sitemap tại {Url}", currentUri);
            crawlRun.ErrorCount++;
            LogSystemError("WEB_CRAWL_FETCH", $"XML RSS/Sitemap không hợp lệ tại {currentUri.AbsoluteUri}: {ex.Message}");
            return (false, null);
        }

        var root = doc.Root;
        if (root == null) return (false, null);

        var rootName = root.Name.LocalName.ToLowerInvariant();
        if (rootName == "sitemapindex")
        {
            foreach (var loc in root.Elements().Where(e => e.Name.LocalName == "sitemap")
                         .Select(e => e.Elements().FirstOrDefault(x => x.Name.LocalName == "loc")?.Value?.Trim())
                         .Where(v => !string.IsNullOrWhiteSpace(v)))
            {
                if (results.Count >= limit) break;
                if (!Uri.TryCreate(currentUri, loc!, out var childUri))
                    continue;

                if (!IsUriAllowed(childUri, allowedTargets))
                {
                    crawlRun.ErrorCount++;
                    LogSystemError("WEB_CRAWL_FETCH", $"URL sitemap con ngoài danh sách tên miền/cổng được phép: {childUri.AbsoluteUri}");
                    continue;
                }

                var childFetch = await FetchWithGuardsAsync(client, childUri, allowedTargets, minIntervalSeconds, rateState, ct);
                if (childFetch.AuthCaptchaStopped)
                {
                    return (true, childFetch.ErrorReason ?? $"Gặp yêu cầu đăng nhập/CAPTCHA tại sitemap con: {childUri.AbsoluteUri}");
                }

                if (!childFetch.Success || childFetch.FinalUri == null || childFetch.Body == null)
                {
                    crawlRun.ErrorCount++;
                    LogSystemError(
                        "WEB_CRAWL_FETCH",
                        childFetch.ErrorReason ?? $"Không tải được sitemap con: {childUri.AbsoluteUri}");
                    continue;
                }

                var nested = await CollectRssOrSitemapUrlsAsync(
                    client,
                    childFetch.FinalUri,
                    childFetch.Body,
                    allowedTargets,
                    crawlRun,
                    minIntervalSeconds,
                    rateState,
                    limit,
                    depth + 1,
                    results,
                    addUrl,
                    ct);
                if (nested.AuthCaptchaStopped)
                {
                    return nested;
                }
            }
            return (false, null);
        }

        if (rootName == "urlset")
        {
            foreach (var loc in root.Elements().Where(e => e.Name.LocalName == "url")
                         .Select(e => e.Elements().FirstOrDefault(x => x.Name.LocalName == "loc")?.Value?.Trim())
                         .Where(v => !string.IsNullOrWhiteSpace(v)))
            {
                if (Uri.TryCreate(currentUri, loc!, out var targetUri))
                    addUrl(targetUri, null);
            }
            return (false, null);
        }

        if (rootName == "rss")
        {
            var channel = root.Elements().FirstOrDefault(e => e.Name.LocalName == "channel");
            if (channel == null) return (false, null);
            foreach (var link in channel.Elements().Where(e => e.Name.LocalName == "item")
                         .Select(e => e.Elements().FirstOrDefault(x => x.Name.LocalName == "link")?.Value?.Trim())
                         .Where(v => !string.IsNullOrWhiteSpace(v)))
            {
                if (Uri.TryCreate(currentUri, link!, out var targetUri))
                    addUrl(targetUri, null);
            }
            return (false, null);
        }

        if (rootName == "feed")
        {
            foreach (var entry in root.Elements().Where(e => e.Name.LocalName == "entry"))
            {
                var href = entry.Elements().FirstOrDefault(x => x.Name.LocalName == "link")?.Attribute("href")?.Value?.Trim()
                    ?? entry.Elements().FirstOrDefault(x => x.Name.LocalName == "link")?.Value?.Trim();
                if (!string.IsNullOrWhiteSpace(href) && Uri.TryCreate(currentUri, href, out var targetUri))
                    addUrl(targetUri, null);
            }
        }

        return (false, null);
    }

    private static ParsedDetail ParseHtmlDetail(string html, Uri uri, CrawlExtractionCatalog catalog)
    {
        bool hasJsonLd = false;
        string? ldTitle = null, ldDesc = null, ldProvince = null, ldDistrict = null, ldWard = null, ldPhone = null, ldId = null, ldRaw = null;
        decimal? ldPrice = null, ldArea = null;

        foreach (Match m in JsonLdScriptRegex.Matches(html))
        {
            var json = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (string.IsNullOrWhiteSpace(json)) continue;
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var obj in EnumerateJsonLdObjects(doc.RootElement))
                {
                    var typeVal = ReadJsonString(obj, "@type");
                    if (string.IsNullOrWhiteSpace(typeVal) ||
                        (!typeVal.Contains("RealEstate", StringComparison.OrdinalIgnoreCase)
                         && !typeVal.Contains("Offer", StringComparison.OrdinalIgnoreCase)
                         && !typeVal.Contains("Product", StringComparison.OrdinalIgnoreCase)
                         && !typeVal.Contains("Residence", StringComparison.OrdinalIgnoreCase)
                         && !typeVal.Contains("House", StringComparison.OrdinalIgnoreCase)
                         && !typeVal.Contains("Apartment", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    hasJsonLd = true;
                    ldRaw ??= obj.GetRawText();
                    ldTitle ??= ReadJsonString(obj, "name", "headline", "title");
                    ldDesc ??= ReadJsonString(obj, "description");
                    ldId ??= ReadJsonString(obj, "identifier", "sku", "url");
                    ldPhone ??= ReadJsonString(obj, "telephone");

                    if (obj.TryGetProperty("offers", out var offers))
                    {
                        var offerObj = offers.ValueKind == JsonValueKind.Array && offers.GetArrayLength() > 0 ? offers[0] : offers;
                        if (offerObj.ValueKind == JsonValueKind.Object)
                        {
                            ldPrice ??= ReadJsonDecimal(offerObj, "price") ?? ReadJsonDecimal(offerObj, "lowPrice");
                        }
                    }

                    if (ldPrice == null)
                        ldPrice = ReadJsonDecimal(obj, "price");

                    if (obj.TryGetProperty("floorSize", out var floorSize) && floorSize.ValueKind == JsonValueKind.Object)
                    {
                        ldArea ??= ReadJsonDecimal(floorSize, "value");
                    }

                    if (obj.TryGetProperty("address", out var addr))
                    {
                        if (addr.ValueKind == JsonValueKind.Object)
                        {
                            ldWard ??= ReadJsonString(addr, "streetAddress");
                            ldDistrict ??= ReadJsonString(addr, "addressLocality");
                            ldProvince ??= ReadJsonString(addr, "addressRegion");
                        }
                        else if (addr.ValueKind == JsonValueKind.String)
                        {
                            ldWard ??= addr.GetString();
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed JSON-LD block and rely on HTML fallbacks
            }
        }

        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in MetaTagRegex.Matches(html))
        {
            var key = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim();
            var val = WebUtility.HtmlDecode(m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value).Trim();
            if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(val))
                meta.TryAdd(key, val);
        }

        var h1 = StripHtml(H1Regex.Match(html).Groups[1].Value);
        var titleTag = StripHtml(TitleTagRegex.Match(html).Groups[1].Value);
        var htmlTx = ExtractElementByClass(html, "tx");
        var htmlType = ExtractElementByClass(html, "type");
        var htmlPrice = ExtractElementByClass(html, "price");
        var htmlArea = ExtractElementByClass(html, "area");
        var htmlAddr = ExtractElementByClass(html, "address");
        var htmlDesc = ExtractElementByClass(html, "description");
        var htmlPhone = ExtractElementByClass(html, "phone");

        var visibleText = StripHtml(html);

        var finalTitle = FirstNonEmpty(ldTitle, h1, meta.GetValueOrDefault("og:title"), titleTag);
        var finalDesc = FirstNonEmpty(ldDesc, htmlDesc, meta.GetValueOrDefault("description"));
        var finalArea = ldArea ?? ParseFirstDecimal(htmlArea);
        var finalTx = NormalizeTx(htmlTx);
        var finalType = FirstNonEmpty(htmlType);
        var finalProvince = FirstNonEmpty(ldProvince);
        var finalWard = FirstNonEmpty(ldWard);
        var finalDistrict = FirstNonEmpty(ldDistrict);
        var finalPhone = FirstNonEmpty(ldPhone, htmlPhone);

        if ((finalProvince == null || finalWard == null || finalType == null) && !string.IsNullOrWhiteSpace(visibleText))
        {
            var textSummary = string.Join(" ", new[] { finalTitle, htmlAddr, finalDesc, visibleText }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var ext = RealEstateTextExtractor.ExtractDetailed(textSummary, catalog.Provinces, catalog.Wards);
            finalProvince ??= ext.Province;
            finalWard ??= ext.Ward;
            finalType ??= ext.Type;
            finalTx ??= ext.TransactionType;
            finalArea ??= ext.Area;
        }

        return new ParsedDetail(
            hasJsonLd,
            finalTitle,
            finalDesc,
            ldPrice,
            htmlPrice,
            finalArea,
            finalTx,
            finalType,
            finalProvince,
            finalDistrict,
            finalWard,
            finalPhone,
            ldId,
            ldRaw,
            visibleText);
    }

    private static ParsedDetail ParseInlineJsonDetail(JsonElement el, Uri uri)
    {
        var title = ReadJsonString(el, "title", "name");
        var desc = ReadJsonString(el, "description", "text");
        var price = ReadJsonDecimal(el, "priceVnd", "price");
        var priceText = ReadJsonString(el, "priceText");
        var area = ReadJsonDecimal(el, "areaM2", "area");
        var tx = NormalizeTx(ReadJsonString(el, "transactionType"));
        var propType = ReadJsonString(el, "propertyType");
        var prov = ReadJsonString(el, "province");
        var dist = ReadJsonString(el, "district");
        var ward = ReadJsonString(el, "ward");
        var phone = ReadJsonString(el, "phone");
        var extId = ReadJsonString(el, "slug", "id");

        return new ParsedDetail(
            true,
            title,
            desc,
            price,
            priceText,
            area,
            tx,
            propType,
            prov,
            dist,
            ward,
            phone,
            extId,
            el.GetRawText(),
            $"{title} {desc}".Trim());
    }

    private static IEnumerable<JsonElement> EnumerateJsonLdObjects(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            yield return root;
            if (root.TryGetProperty("@graph", out var graph) && graph.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in graph.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object) yield return item;
                }
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                foreach (var nested in EnumerateJsonLdObjects(item))
                    yield return nested;
            }
        }
    }

    private static string? ExtractElementByClass(string html, string className)
    {
        var m = Regex.Match(
            html,
            $@"<[a-z0-9]+\b[^>]*\bclass\s*=\s*(?:""[^""]*\b{Regex.Escape(className)}\b[^""]*""|'[^']*\b{Regex.Escape(className)}\b[^']*')[^>]*>([\s\S]*?)</[a-z0-9]+>",
            RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        if (!m.Success) return null;
        var text = StripHtml(m.Groups[1].Value);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string StripHtml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var noScripts = ScriptStyleRegex.Replace(raw, " ");
        var noTags = HtmlTagRegex.Replace(noScripts, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return WhitespaceRegex.Replace(decoded, " ").Trim();
    }

    private static bool IsSkeletonText(string visibleText, bool hasPrice, bool hasArea)
    {
        var t = visibleText.Trim();
        if (t.Equals("Loading...", StringComparison.OrdinalIgnoreCase)
            || t.Equals("Đang tải Loading...", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(t, @"^(?:đang\s*tải\s*)?loading\.{0,3}$", RegexOptions.IgnoreCase))
        {
            return true;
        }

        if (!hasPrice && !hasArea && t.Length < 300)
        {
            if (t.Contains("javascript required", StringComparison.OrdinalIgnoreCase)
                || t.Contains("enable javascript", StringComparison.OrdinalIgnoreCase)
                || t.Contains("bật javascript", StringComparison.OrdinalIgnoreCase)
                || t.Contains("loading listing", StringComparison.OrdinalIgnoreCase)
                || t.Contains("đang tải dữ liệu", StringComparison.OrdinalIgnoreCase)
                || (t.Contains("loading...", StringComparison.OrdinalIgnoreCase) && t.Contains("please wait", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static decimal? ParseFirstDecimal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = Regex.Match(raw, @"\d+(?:[.,]\d+)?");
        if (!m.Success) return null;
        var norm = m.Value.Replace(',', '.');
        return decimal.TryParse(norm, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : null;
    }

    private static string? ReadJsonString(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var val) && val.ValueKind == JsonValueKind.String)
            {
                var s = val.GetString()?.Trim();
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        return null;
    }

    private static decimal? ReadJsonDecimal(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (!el.TryGetProperty(k, out var val)) continue;
            if (val.ValueKind == JsonValueKind.Number && val.TryGetDecimal(out var d) && d > 0) return d;
            if (val.ValueKind == JsonValueKind.String && decimal.TryParse(val.GetString()?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var ds) && ds > 0) return ds;
        }
        return null;
    }

    internal static string FormatUriHostPort(Uri uri)
    {
        var host = uri.Host.TrimStart('.').ToLowerInvariant();
        if (host.Contains(':') && !host.StartsWith('['))
            host = $"[{host}]";
        return uri.IsDefaultPort ? host : $"{host}:{uri.Port}";
    }

    internal static List<AllowedTarget> BuildAllowedTargets(string? allowedDomains, Uri? seedUri)
    {
        var targets = new List<AllowedTarget>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddTarget(string host, int? port)
        {
            var normHost = host.Trim().TrimStart('.').ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(normHost)) return;
            var isIp = IPAddress.TryParse(normHost.Trim('[', ']'), out var ip);
            if (isIp && ip!.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && !normHost.StartsWith('['))
                normHost = $"[{ip.ToString().ToLowerInvariant()}]";
            var key = $"{normHost}|{port?.ToString(CultureInfo.InvariantCulture) ?? "*"}";
            if (seen.Add(key))
            {
                targets.Add(new AllowedTarget(normHost, port, isIp));
            }
        }

        if (seedUri != null)
        {
            AddTarget(seedUri.Host, seedUri.Port);
        }

        if (!string.IsNullOrWhiteSpace(allowedDomains))
        {
            foreach (var part in allowedDomains.Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryParseAllowedEntry(part, out var host, out var port))
                    continue;

                if (!port.HasValue && seedUri != null && string.Equals(host, seedUri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    port = seedUri.Port;
                }

                AddTarget(host, port);
            }
        }

        return targets;
    }

    internal static bool TryParseAllowedEntry(string rawEntry, out string host, out int? port)
    {
        host = string.Empty;
        port = null;
        var clean = rawEntry.Trim();
        if (string.IsNullOrWhiteSpace(clean)) return false;

        if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(clean, UriKind.Absolute, out var u))
            {
                host = u.Host.TrimStart('.').ToLowerInvariant();
                if (host.Contains(':') && !host.StartsWith('['))
                    host = $"[{host}]";
                port = u.Port;
                return !string.IsNullOrWhiteSpace(host);
            }
            return false;
        }

        var bareCandidate = clean.TrimStart('.');
        if (bareCandidate.StartsWith('['))
        {
            if (Uri.TryCreate("http://" + bareCandidate, UriKind.Absolute, out var ipv6Uri))
            {
                host = ipv6Uri.Host.ToLowerInvariant();
                port = bareCandidate.Contains("]:", StringComparison.Ordinal) ? ipv6Uri.Port : null;
                return !string.IsNullOrWhiteSpace(host);
            }
            return false;
        }

        if (IPAddress.TryParse(bareCandidate, out var parsedIp))
        {
            host = parsedIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                ? $"[{parsedIp.ToString().ToLowerInvariant()}]"
                : parsedIp.ToString().ToLowerInvariant();
            return true;
        }

        var colonIdx = bareCandidate.IndexOf(':');
        if (colonIdx > 0 && bareCandidate.IndexOf(':', colonIdx + 1) < 0)
        {
            var hostPart = bareCandidate[..colonIdx].Trim().TrimStart('.');
            var portPart = bareCandidate[(colonIdx + 1)..].Trim();
            if (!string.IsNullOrWhiteSpace(hostPart)
                && int.TryParse(portPart, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedPort)
                && parsedPort is >= 1 and <= 65535)
            {
                host = hostPart.ToLowerInvariant();
                port = parsedPort;
                return true;
            }
            return false;
        }

        host = bareCandidate.ToLowerInvariant();
        return !string.IsNullOrWhiteSpace(host);
    }

    internal static bool IsUriAllowed(Uri uri, IReadOnlyList<AllowedTarget> allowedTargets)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var host = uri.Host.ToLowerInvariant();
        if (IsBlockedSocialHost(host))
            return false;

        var isIp = IPAddress.TryParse(host.Trim('[', ']'), out _);
        var defaultPort = uri.Scheme == Uri.UriSchemeHttps ? 443 : 80;

        foreach (var target in allowedTargets)
        {
            var hostMatches = string.Equals(host, target.Host, StringComparison.OrdinalIgnoreCase)
                || (!isIp && !target.IsIpAddress && host.EndsWith("." + target.Host, StringComparison.OrdinalIgnoreCase));
            if (!hostMatches) continue;

            var expectedPort = target.Port ?? defaultPort;
            if (uri.Port == expectedPort)
                return true;
        }

        return false;
    }

    private static bool IsBlockedSocialHost(string host)
    {
        var h = host.ToLowerInvariant();
        return BlockedSocialHosts.Any(b => h == b || h.EndsWith("." + b, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasStaticExtension(string path)
    {
        foreach (var ext in StaticAssetExtensions)
        {
            if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool IsRedirect(HttpStatusCode code) =>
        code is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static string? DeriveStableExternalId(string? jsonLdId, string canonicalUrl)
    {
        static string? DeriveFromUri(Uri u)
        {
            var seg = u.Segments.LastOrDefault(s => s != "/")?.Trim('/');
            if (!string.IsNullOrEmpty(u.Query))
            {
                var queryHash = Sha256UpperHex(u.PathAndQuery)[..12];
                return string.IsNullOrWhiteSpace(seg)
                    ? queryHash
                    : Truncate($"{Truncate(seg, 185)}--{queryHash}", 200);
            }

            return !string.IsNullOrWhiteSpace(seg) ? Truncate(seg, 200) : null;
        }

        if (!string.IsNullOrWhiteSpace(jsonLdId))
        {
            var trimmed = jsonLdId.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var idUri))
            {
                var normUrl = CrawlImportService.CanonicalUrl(idUri.AbsoluteUri);
                var effectiveUri = Uri.TryCreate(normUrl, UriKind.Absolute, out var nu) ? nu : idUri;
                var derived = DeriveFromUri(effectiveUri);
                if (!string.IsNullOrWhiteSpace(derived))
                    return derived;
            }
            return Truncate(trimmed, 200);
        }

        if (Uri.TryCreate(canonicalUrl, UriKind.Absolute, out var uri))
        {
            return DeriveFromUri(uri);
        }

        return null;
    }

    private static string Sha256UpperHex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static string NormalizeTrigger(string? triggerType) =>
        string.IsNullOrWhiteSpace(triggerType) ? "MANUAL" : Truncate(triggerType.Trim().ToUpperInvariant(), 30);

    private static string? NormalizeTx(string? tx)
    {
        if (string.IsNullOrWhiteSpace(tx)) return null;
        var norm = tx.Trim().ToUpperInvariant();
        if (norm is "BAN" or "SALE" or "MUA_BAN") return "BAN";
        if (norm is "CHO_THUE" or "RENT") return "CHO_THUE";
        return null;
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private static string Truncate(string value, int maxLen) =>
        value.Length <= maxLen ? value : value[..maxLen];

    private static string? TruncateNullable(string? value, int maxLen) =>
        string.IsNullOrWhiteSpace(value) ? null : Truncate(value.Trim(), maxLen);

    private static CrawlRunResult ToResult(CrawlRun run) =>
        new(
            run.Id,
            1,
            run.Status,
            run.StopReason,
            run.DiscoveredCount,
            run.InsertedCount,
            run.UpdatedCount,
            run.DuplicateCount,
            run.ErrorCount,
            new[] { run.Id });

    internal static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        for (Exception? cur = ex.InnerException; cur != null; cur = cur.InnerException)
        {
            var type = cur.GetType();
            var numberProp = type.GetProperty("Number");
            if (numberProp?.GetValue(cur) is int num && num is 2601 or 2627 or 1062)
                return true;

            var sqlStateProp = type.GetProperty("SqlState");
            if (sqlStateProp?.GetValue(cur) is string state && state is "23000" or "23505")
                return true;

            if (cur.Message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase)
                || cur.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
                || cur.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
