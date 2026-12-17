using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using NhaTot.Web.Services.Crawler;

namespace NhaTot.Web.Services;

public sealed record TikTokVideoItem(
    string Id,
    string PostUrl,
    string Text,
    string Caption,
    string Transcript,
    string AuthorName,
    string AuthorId,
    string? PostedAt,
    long PlayCount,
    long Likes,
    long CommentCount,
    long ShareCount,
    string? LoaiBds,
    string PriceDisplay,
    string PriceSource,
    decimal? ExactPrice,
    decimal? PriceMin,
    decimal? PriceMax,
    decimal? Area,
    string Address,
    string? Province,
    string Phone,
    string? CoverUrl = null,
    string ContentLabel = "OFFER",
    bool IsNoise = false,
    string? NoiseReason = null);

public sealed class TikTokCrawlRunState
{
    public required string RunId { get; init; }
    public required string Owner { get; init; }
    public required string Keyword { get; init; }
    public required string RawIntentKeyword { get; init; }
    public required string TargetRegion { get; init; }
    public bool RequirePrice { get; init; }
    public int RequestedLimit { get; init; }
    public volatile string Status = "RUNNING"; // RUNNING | SUCCEEDED | ABORTED | FAILED
    public volatile string Message = "Đang khởi tạo trình duyệt chạy ngầm...";
    public ConcurrentDictionary<string, TikTokVideoItem> Videos { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, TikTokVideoItem> NoiseVideos { get; } = new(StringComparer.Ordinal);
    internal ConcurrentDictionary<string, TikTokRawVideoCandidate> Candidates { get; } = new(StringComparer.Ordinal);
    public CancellationTokenSource Cts { get; } = new();
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
}

internal sealed record TikTokRawVideoCandidate(
    string Id,
    string PostUrl,
    string Caption,
    string StickerText,
    string PoiAddress,
    string AuthorName,
    string AuthorId,
    string AuthorSignature,
    string? SubtitleUrl,
    string? PlayUrl,
    string? CoverUrl,
    string? PostedAt,
    long PlayCount,
    long Likes,
    long CommentCount,
    long ShareCount)
{
    public bool Enriched { get; set; }
    public string CachedTranscript { get; set; } = "";
    public TikTokVideoItem? LastBuiltItem { get; set; }
}

/// <summary>
/// Dịch vụ cào dữ liệu TikTok chạy ẩn (Headless) bằng C# Playwright:
/// 1) Bắt gói JSON nội bộ (/api/search/general/full/)
/// 2) Tải phụ đề giọng nói tiếng Việt (ASR WebVTT) của từng video
/// 3) Với các video chưa có giá ở tiêu đề &amp; lời thoại, tự động tải luồng video .mp4 nhẹ + quét chữ trên các khung hình trong video (EasyOCR tiếng Việt / WinRT OCR)
/// 4) Đối chiếu giá Tiêu đề vs Video: nếu khớp giữ nguyên tiêu đề, nếu tiêu đề không có giá thì lấy giá đọc từ trong video ra.
/// </summary>
public sealed class TikTokPlaywrightService : IDisposable
{
    private static readonly string[] SupportedProvinces = ["Nghệ An", "Hà Tĩnh"];
    private static readonly HttpClient SubtitleHttp = CreateHttpClient();
    private readonly ConcurrentDictionary<string, TikTokCrawlRunState> _runs = new(StringComparer.Ordinal);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        return client;
    }

    public TikTokCrawlRunState StartCrawl(string owner, string keyword, int limit, string targetRegion = "Nghệ An", string? rawIntentKeyword = null, bool requirePrice = false)
    {
        CleanupOldRuns();

        var runId = "tt-" + Guid.NewGuid().ToString("N")[..16];
        var state = new TikTokCrawlRunState
        {
            RunId = runId,
            Owner = owner,
            Keyword = keyword,
            RawIntentKeyword = string.IsNullOrWhiteSpace(rawIntentKeyword) ? keyword : rawIntentKeyword.Trim(),
            TargetRegion = targetRegion == "Hà Tĩnh" ? "Hà Tĩnh" : "Nghệ An",
            RequirePrice = requirePrice,
            RequestedLimit = limit
        };

        _runs[runId] = state;
        _ = Task.Run(() => ExecuteCrawlAsync(state, limit));
        return state;
    }

    public TikTokCrawlRunState? GetRun(string runId, string owner) =>
        _runs.TryGetValue(runId, out var state) && state.Owner == owner ? state : null;

    public bool AbortRun(string runId, string owner)
    {
        if (!_runs.TryGetValue(runId, out var state) || state.Owner != owner)
            return false;

        state.Message = "Đang dừng phiên cào TikTok...";
        state.Cts.Cancel();
        return true;
    }

    private void CleanupOldRuns()
    {
        var cutoff = DateTime.UtcNow.AddHours(-6);
        foreach (var kv in _runs)
        {
            if (kv.Value.CreatedUtc < cutoff && kv.Value.Status != "RUNNING")
            {
                if (_runs.TryRemove(kv.Key, out var removed))
                    removed.Cts.Dispose();
            }
        }
    }

    private static async Task<IBrowser> LaunchOptimalBrowserAsync(IPlaywright playwright)
    {
        string[] headlessArgs =
        [
            "--headless=new",
            "--disable-blink-features=AutomationControlled",
            "--disable-notifications",
            "--no-default-browser-check",
            "--lang=vi-VN"
        ];

        foreach (var channel in new[] { "chrome", "msedge" })
        {
            try
            {
                return await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    Channel = channel,
                    Headless = true,
                    Args = headlessArgs
                });
            }
            catch
            {
                // Thử trình duyệt tiếp theo
            }
        }

        return await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Args = headlessArgs
        });
    }

    private static readonly string[] NgheAnSubAreas =
    [
        "TP Vinh Nghệ An", "Phường Trường Thi TP Vinh", "Phường Hưng Dũng TP Vinh", "Phường Hưng Bình TP Vinh",
        "Phường Quán Bàu TP Vinh", "Phường Hà Huy Tập TP Vinh", "Phường Vinh Phú TP Vinh", "Phường Vinh Tân TP Vinh",
        "Phường Thành Vinh TP Vinh", "Nghi Phú TP Vinh", "Cửa Lò Nghệ An", "Nghi Lộc Nghệ An",
        "Hưng Nguyên Nghệ An", "Diễn Châu Nghệ An", "Đô Lương Nghệ An", "Quỳnh Lưu Nghệ An",
        "Nam Đàn Nghệ An", "Yên Thành Nghệ An", "Thái Hòa Nghệ An", "Hoàng Mai Nghệ An",
        "Tân Kỳ Nghệ An", "Quỳ Hợp Nghệ An", "Thanh Chương Nghệ An"
    ];

    private static readonly string[] HaTinhSubAreas =
    [
        "TP Hà Tĩnh", "Phường Thành Sen Hà Tĩnh", "Phường Bắc Hà Hà Tĩnh", "Phường Hà Huy Tập Hà Tĩnh",
        "Phường Trần Phú Hà Tĩnh", "Phường Thạch Quý Hà Tĩnh", "Thị xã Kỳ Anh Hà Tĩnh", "Thị xã Hồng Lĩnh Hà Tĩnh",
        "Nghi Xuân Hà Tĩnh", "Thạch Hà Hà Tĩnh", "Cẩm Xuyên Hà Tĩnh", "Can Lộc Hà Tĩnh",
        "Đức Thọ Hà Tĩnh", "Hương Sơn Hà Tĩnh", "Hương Khê Hà Tĩnh", "Lộc Hà Hà Tĩnh"
    ];

    private static List<string> BuildExpandedSearchQueries(TikTokCrawlRunState state)
    {
        var queries = new List<string> { state.Keyword };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { state.Keyword };

        var rawNorm = RealEstateTextExtractor.Normalize(state.RawIntentKeyword);
        string[] prefixes = rawNorm switch
        {
            "mua ban nha" => ["bán nhà", "mua bán nhà", "nhà đẹp cần bán"],
            "mua ban dat" => ["bán đất", "bán đất nền", "lô đất cần bán"],
            "mua bat dong san" => ["bất động sản", "bán nhà", "bán đất"],
            "thue nha" => ["cho thuê nhà", "cho thuê phòng trọ căn hộ"],
            "thue dat" => ["cho thuê đất", "cho thuê mặt bằng kho bãi"],
            "thue bat dong san" => ["cho thuê nhà", "cho thuê mặt bằng"],
            _ => [state.RawIntentKeyword]
        };

        var subAreas = state.TargetRegion == "Hà Tĩnh" ? HaTinhSubAreas : NgheAnSubAreas;
        foreach (var prefix in prefixes)
        {
            foreach (var area in subAreas)
            {
                var q = $"{prefix} {area}".Trim();
                if (seen.Add(q))
                    queries.Add(q);
            }
        }

        return queries;
    }

    private static async Task ExecuteCrawlAsync(TikTokCrawlRunState state, int limit)
    {
        var ct = state.Cts.Token;
        var isUnlimited = limit <= 0;
        var effectiveLimit = isUnlimited ? 5_000 : limit;
        var targetLabel = isUnlimited ? "∞" : effectiveLimit.ToString(CultureInfo.InvariantCulture);
        var pendingHandlers = new ConcurrentBag<Task>();

        try
        {
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await LaunchOptimalBrowserAsync(playwright);
            var realVersion = string.IsNullOrWhiteSpace(browser.Version) ? "131.0.0.0" : browser.Version;

            await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                UserAgent = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{realVersion} Safari/537.36",
                Locale = "vi-VN",
                TimezoneId = "Asia/Ho_Chi_Minh",
                ViewportSize = new ViewportSize { Width = 1366, Height = 860 }
            });

            await context.AddInitScriptAsync("Object.defineProperty(navigator, 'webdriver', { get: () => undefined });");

            var page = await context.NewPageAsync();

            var candidateCap = isUnlimited ? 15_000 : Math.Max(effectiveLimit * 4 + 20, 60);
            page.Response += (_, response) =>
            {
                if (ct.IsCancellationRequested) return;
                var url = response.Url;
                if (!url.Contains("/api/search/general/full", StringComparison.OrdinalIgnoreCase)
                    && !url.Contains("/api/search/general/preview", StringComparison.OrdinalIgnoreCase)
                    && !url.Contains("/api/search/item/full", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var task = Task.Run(async () =>
                {
                    try
                    {
                        if (response.Status != 200) return;
                        var body = await response.TextAsync();
                        if (string.IsNullOrWhiteSpace(body) || !body.TrimStart().StartsWith('{')) return;

                        using var doc = JsonDocument.Parse(body);
                        var added = ExtractCandidatesFromJson(doc.RootElement, state.Candidates, candidateCap);
                        if (added > 0)
                        {
                            await EnrichPendingCandidatesAsync(state, browserContext: null, includeVisualOcr: false, effectiveLimit, ct);
                            state.Message = $"Đã lọc được {state.Videos.Count}/{targetLabel} video chuẩn (đã quét {state.Candidates.Count} video)...";
                        }
                    }
                    catch
                    {
                        // Bỏ qua nếu gói tin bị ngắt hoặc không phải JSON
                    }
                });
                pendingHandlers.Add(task);
            };

            state.Message = "Đang khởi tạo phiên khách ngầm với TikTok...";
            await page.GotoAsync("https://www.tiktok.com/explore", new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 30_000
            });
            await Task.Delay(2000, ct);

            // Vượt giới hạn 30–50 video/từ khóa của TikTok Guest bằng cách tự động mở rộng quét qua từng phường/xã/huyện con
            var expandedQueries = BuildExpandedSearchQueries(state);
            var verifiedBlocked = false;

            for (var qIdx = 0; qIdx < expandedQueries.Count && state.Videos.Count < effectiveLimit && !verifiedBlocked; qIdx++)
            {
                ct.ThrowIfCancellationRequested();
                var currentQuery = expandedQueries[qIdx];
                var searchUrl = $"https://www.tiktok.com/search?q={Uri.EscapeDataString(currentQuery)}";
                state.Message = $"[Nhánh {qIdx + 1}/{expandedQueries.Count}] Đang quét \"{currentQuery}\" (đã thu {state.Videos.Count}/{targetLabel} video)...";

                var candsBeforeQuery = state.Candidates.Count;
                await page.GotoAsync(searchUrl, new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = 45_000
                });

                await Task.Delay(4500, ct);
                await Task.WhenAll(pendingHandlers);
                await TryExtractInitialRehydrationDataAsync(page, state.Candidates, candidateCap);

                if (state.Candidates.Count == candsBeforeQuery && !await HasVerificationGateAsync(page))
                {
                    try
                    {
                        var searchInput = page.Locator("input[data-e2e='search-user-input'], input[type='search']");
                        if (await searchInput.CountAsync() > 0 && await searchInput.First.IsVisibleAsync())
                        {
                            await searchInput.First.ClickAsync();
                            await searchInput.First.FillAsync(currentQuery);
                            await page.Keyboard.PressAsync("Enter");
                            await Task.Delay(4500, ct);
                            await Task.WhenAll(pendingHandlers);
                        }
                    }
                    catch { }
                }

                await EnrichPendingCandidatesAsync(state, browserContext: null, includeVisualOcr: false, effectiveLimit, ct);
                await page.Mouse.MoveAsync(680, 450);

                var idleScrolls = 0;
                const int maxScrollsPerSubQuery = 7;

                for (var step = 0; step < maxScrollsPerSubQuery && state.Videos.Count < effectiveLimit && idleScrolls < 2; step++)
                {
                    ct.ThrowIfCancellationRequested();

                    if (await HasVerificationGateAsync(page))
                    {
                        verifiedBlocked = true;
                        state.Message = $"TikTok tạm giới hạn tốc độ phiên khách — dừng an toàn (đã thu được {state.Videos.Count} video hợp lệ).";
                        break;
                    }

                    try { await page.Keyboard.PressAsync("Escape"); } catch { }

                    var before = state.Candidates.Count;
                    state.Message = $"[Nhánh {qIdx + 1}/{expandedQueries.Count}] Cuộn trang {step + 1} cho \"{currentQuery}\" (đã lọc {state.Videos.Count}/{targetLabel} video)...";

                    await page.Mouse.WheelAsync(0, 2400);
                    try { await page.EvaluateAsync("window.scrollBy(0, 2000);"); } catch { }
                    await Task.Delay(Random.Shared.Next(2400, 3900), ct);

                    await Task.WhenAll(pendingHandlers);
                    idleScrolls = state.Candidates.Count == before ? idleScrolls + 1 : 0;
                }

                // Quét bổ sung OCR khung hình cuối mỗi nhánh từ khóa
                await EnrichPendingCandidatesAsync(state, browserContext: context, includeVisualOcr: true, effectiveLimit, ct);

                if (state.Videos.Count < effectiveLimit && qIdx + 1 < expandedQueries.Count && !verifiedBlocked)
                {
                    await Task.Delay(Random.Shared.Next(1500, 2800), ct);
                }
            }

            await Task.WhenAll(pendingHandlers);

            state.Status = "SUCCEEDED";
            state.Message = state.Videos.Count > 0
                ? $"Hoàn tất! Đã lọc & bóc tách {state.Videos.Count} video BĐS hợp lệ tại {state.TargetRegion}."
                : $"Không tìm thấy video hợp lệ tại {state.TargetRegion} cho \"{state.RawIntentKeyword}\".";
        }
        catch (OperationCanceledException)
        {
            await Task.WhenAll(pendingHandlers);
            try { await EnrichPendingCandidatesAsync(state, browserContext: null, includeVisualOcr: false, effectiveLimit, CancellationToken.None); } catch { }
            state.Status = "ABORTED";
            state.Message = $"Đã dừng phiên cào TikTok (thu được {state.Videos.Count} video hợp lệ).";
        }
        catch (PlaywrightException ex)
        {
            state.Status = "FAILED";
            state.Message = "Lỗi trình duyệt Playwright: " + ex.Message;
        }
        catch (Exception ex)
        {
            state.Status = "FAILED";
            state.Message = "Lỗi khi cào dữ liệu TikTok: " + ex.Message;
        }
    }

    public static DateTime? ResolveVideoPostedUtc(TikTokVideoItem item) =>
        FacebookCommentScannerService.ParseSocialTimestampUtc(item.PostedAt)
        ?? FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(item.PostUrl)
        ?? FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(item.Id);

    private static bool PassesStrictVideoFilter(TikTokVideoItem item, TikTokCrawlRunState state)
        => EvaluateVideoFilter(item, state, out _, out _);

    private static bool EvaluateVideoFilter(
        TikTokVideoItem item,
        TikTokCrawlRunState state,
        out string? noiseLabel,
        out string? noiseReason)
    {
        noiseLabel = null;
        noiseReason = null;

        // 0. Loại bỏ cứng video cũ quá 180 ngày (từ 2024/2025) để luồng Mới nhất chỉ giữ video mới
        var postedUtc = ResolveVideoPostedUtc(item);
        if (postedUtc.HasValue && postedUtc.Value < DateTime.UtcNow.AddDays(-180))
            return false;

        // 1. Bắt buộc đúng Tỉnh đang chọn (Nghệ An không lẫn sang Hà Tĩnh và ngược lại)
        if (string.IsNullOrWhiteSpace(item.Province) || !string.Equals(item.Province, state.TargetRegion, StringComparison.OrdinalIgnoreCase))
            return false;

        var normAll = RealEstateTextExtractor.Normalize($"{item.Caption}\n{item.Transcript}\n{item.AuthorName}\n{item.AuthorId}");
        var normProse = Regex.Replace(normAll, @"#\S+", " ");
        var intentNorm = RealEstateTextExtractor.Normalize(state.RawIntentKeyword);
        var isRentIntent = Regex.IsMatch(intentNorm, @"\bthue\b");
        var isDemandPost = SalerDealMatcher.IsGenuineBuyerDemand(item.Caption, item.Text);

        // Loại bỏ tin tức hình sự / dịch vụ không phải BĐS
        if (Regex.IsMatch(normProse, @"\b(khoi to|lua dao|bat giu|tam giam|cong an|toa an|xet xu|cho thue xe|vay cuoi|ao cuoi|rap cuoi|chuyen nha|boc vac)\b"))
            return false;

        if (isRentIntent)
        {
            if (Regex.IsMatch(normProse, @"\b(can ban|ban gap|ban nha|ban dat|gia ban|so do chinh chu|so hong rieng|bia hong chinh chu|phan lo|cat lo)\b"))
            {
                noiseLabel = isDemandPost ? "DEMAND" : "OFFER";
                noiseReason = "Khác chiều giao dịch (tin Mua bán trong chế độ Thuê)";
                return false;
            }
            if (!Regex.IsMatch(normAll, @"\b(cho thue|can thue|tim thue|thue nha|thue dat|thue mat bang|thue can ho|thue phong|phong tro|nha tro|o ghep|chung cu mini)\b"))
            {
                noiseLabel = isDemandPost ? "DEMAND" : "NOISE";
                noiseReason = "Chưa rõ tín hiệu cho thuê BĐS";
                return false;
            }

            if (intentNorm.Contains("thue nha", StringComparison.Ordinal))
            {
                if (item.LoaiBds == "Đất nền" || !Regex.IsMatch(normProse, @"\b(nha|phong tro|nha tro|can ho|chung cu|biet thu|ki ot|kiot)\b"))
                {
                    noiseLabel = isDemandPost ? "DEMAND" : "OFFER";
                    noiseReason = "Khác phân khúc BĐS đang lọc";
                    return false;
                }
            }
            else if (intentNorm.Contains("thue dat", StringComparison.Ordinal))
            {
                if (Regex.IsMatch(normProse, @"\b(phong tro|nha tro|can ho|chung cu)\b") || !Regex.IsMatch(normProse, @"\b(dat|mat bang|kho|xuong|bai)\b"))
                {
                    noiseLabel = isDemandPost ? "DEMAND" : "OFFER";
                    noiseReason = "Khác phân khúc BĐS đang lọc";
                    return false;
                }
            }
        }
        else
        {
            var hasExplicitSale = Regex.IsMatch(normProse, @"\b(ban nha|ban dat|can ban|chao ban|gia ban|mua ban|ban lo|ban can|ra bia|sang ten)\b");
            if (isDemandPost && !hasExplicitSale)
            {
                noiseLabel = "DEMAND";
                noiseReason = "Tin Cần mua (khác chiều Bán — bật Hiện nhiễu để xem)";
                return false;
            }
            if (Regex.IsMatch(normAll, @"\b(phong tro|nha tro|ky tuc xa|sleepbox|o ghep|tim phong|cho thue phong|thue tro)\b") && !Regex.IsMatch(normProse, @"\b(ban day tro|ban nha tro)\b"))
            {
                noiseLabel = "NOISE";
                noiseReason = "Tin cho thuê / phòng trọ";
                return false;
            }
            if (Regex.IsMatch(normProse, @"\b(cho thue|can thue|tim thue)\b") && !hasExplicitSale)
            {
                noiseLabel = isDemandPost ? "DEMAND" : "NOISE";
                noiseReason = "Tin cho thuê / cần thuê";
                return false;
            }

            if (string.IsNullOrWhiteSpace(item.LoaiBds))
            {
                noiseLabel = isDemandPost ? "DEMAND" : "NOISE";
                noiseReason = "Chưa xác định rõ loại hình BĐS";
                return false;
            }

            if (intentNorm.Contains("mua ban nha", StringComparison.Ordinal) && item.LoaiBds == "Đất nền")
            {
                noiseLabel = "OFFER";
                noiseReason = "Tin Đất nền (đang lọc Mua bán nhà)";
                return false;
            }
            if (intentNorm.Contains("mua ban dat", StringComparison.Ordinal) && item.LoaiBds != "Đất nền")
            {
                noiseLabel = "OFFER";
                noiseReason = $"Tin {item.LoaiBds} (đang lọc Mua bán đất)";
                return false;
            }
        }

        var hasPrice = item.PriceDisplay != "—" && (item.ExactPrice > 0 || (item.PriceMin > 0 && item.PriceMax > 0));
        if (state.RequirePrice && !hasPrice)
        {
            noiseLabel = isDemandPost ? "DEMAND" : "NOISE";
            noiseReason = "Chưa bóc tách được mức giá cụ thể";
            return false;
        }

        var hasArea = item.Area.HasValue;
        var hasSpecificAddress = item.Address != "—"
            && !string.Equals(item.Address, "TP Vinh", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Address, "TP Hà Tĩnh", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Address, "Nghệ An", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Address, "Hà Tĩnh", StringComparison.OrdinalIgnoreCase);

        if (!hasPrice && !hasArea && !hasSpecificAddress)
        {
            noiseLabel = isDemandPost ? "DEMAND" : "NOISE";
            noiseReason = "Thiếu giá, diện tích và vị trí chi tiết";
            return false;
        }

        return true;
    }

    internal static async Task EnrichPendingCandidatesAsync(
        TikTokCrawlRunState state,
        IBrowserContext? browserContext,
        bool includeVisualOcr,
        int limit,
        CancellationToken ct)
    {
        var unenriched = state.Candidates.Values.Where(c => !c.Enriched).ToArray();
        if (unenriched.Length > 0)
        {
            using var gate = new SemaphoreSlim(6);
            var tasks = unenriched.Select(async candidate =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    candidate.Enriched = true;
                    var transcript = await DownloadWebVttTranscriptAsync(candidate.SubtitleUrl, ct);
                    candidate.CachedTranscript = transcript;
                    var built = BuildVideoItem(candidate, transcript, visualOcrText: "");
                    candidate.LastBuiltItem = built;
                    if (EvaluateVideoFilter(built, state, out var noiseLabel, out var noiseReason))
                    {
                        if (state.Videos.Count < limit)
                        {
                            state.Videos[candidate.Id] = built;
                            state.NoiseVideos.TryRemove(candidate.Id, out _);
                        }
                    }
                    else if (noiseReason != null && state.NoiseVideos.Count < Math.Min(Math.Max(limit, 20), 60))
                    {
                        state.NoiseVideos[candidate.Id] = built with
                        {
                            ContentLabel = noiseLabel ?? "NOISE",
                            IsNoise = true,
                            NoiseReason = noiseReason
                        };
                    }
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks);
        }

        if (!includeVisualOcr || !OperatingSystem.IsWindows())
            return;

        // Quét thêm khung hình / ảnh bìa cho các video đúng tỉnh nhưng chưa đọc ra Giá hoặc Diện tích
        var needVisualOcr = state.Candidates.Values
            .Where(c => (!string.IsNullOrWhiteSpace(c.PlayUrl) || !string.IsNullOrWhiteSpace(c.CoverUrl))
                && (state.Videos.TryGetValue(c.Id, out var existing)
                    ? (existing.PriceDisplay == "—" || !existing.Area.HasValue)
                    : (c.LastBuiltItem != null && c.LastBuiltItem.Province == state.TargetRegion && c.LastBuiltItem.PriceDisplay == "—")))
            .Take(8)
            .ToArray();

        if (needVisualOcr.Length == 0)
            return;

        var visualTexts = await RunVideoFrameAndCoverOcrBatchAsync(needVisualOcr, browserContext, ct);
        foreach (var candidate in needVisualOcr)
        {
            if (visualTexts.TryGetValue(candidate.Id, out var ocrText) && !string.IsNullOrWhiteSpace(ocrText))
            {
                var rebuilt = BuildVideoItem(candidate, candidate.CachedTranscript, ocrText);
                if (EvaluateVideoFilter(rebuilt, state, out var rebuiltNoiseLabel, out var rebuiltNoiseReason))
                {
                    if (state.Videos.ContainsKey(candidate.Id) || state.Videos.Count < limit)
                    {
                        state.Videos[candidate.Id] = rebuilt;
                        state.NoiseVideos.TryRemove(candidate.Id, out _);
                    }
                }
                else
                {
                    state.Videos.TryRemove(candidate.Id, out _);
                    if (rebuiltNoiseReason != null && (state.NoiseVideos.ContainsKey(candidate.Id) || state.NoiseVideos.Count < Math.Min(Math.Max(limit, 20), 60)))
                    {
                        state.NoiseVideos[candidate.Id] = rebuilt with
                        {
                            ContentLabel = rebuiltNoiseLabel ?? "NOISE",
                            IsNoise = true,
                            NoiseReason = rebuiltNoiseReason
                        };
                    }
                }
            }
        }
    }

    private static TikTokVideoItem BuildVideoItem(
        TikTokRawVideoCandidate c,
        string transcript,
        string visualOcrText)
    {
        var allPhones = RealEstateTextExtractor.ExtractPhones($"{c.Caption}\n{c.StickerText}\n{transcript}\n{c.AuthorSignature}\n{c.AuthorName}");
        if (allPhones.Count == 0 && !string.IsNullOrWhiteSpace(visualOcrText))
            allPhones = RealEstateTextExtractor.ExtractPhones(visualOcrText);
        var phoneStr = allPhones.Count > 0 ? string.Join(", ", allPhones) : "—";

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(c.Caption))
            sb.AppendLine($"[Mô tả]: {c.Caption.Trim()}");
        if (!string.IsNullOrWhiteSpace(c.StickerText))
            sb.AppendLine($"[Chữ trên video]: {c.StickerText.Trim()}");
        if (!string.IsNullOrWhiteSpace(transcript))
            sb.AppendLine($"[Lời thoại video]: {transcript.Trim()}");
        if (!string.IsNullOrWhiteSpace(visualOcrText))
            sb.AppendLine($"[Khung hình video]: {visualOcrText.Trim()}");
        if (!string.IsNullOrWhiteSpace(c.PoiAddress))
            sb.AppendLine($"[Vị trí ghim]: {c.PoiAddress.Trim()}");
        if (allPhones.Count > 0)
            sb.AppendLine($"Liên hệ SĐT: {phoneStr}");

        var fullText = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(fullText))
            fullText = c.Caption;

        var videoInnerContent = string.Join("\n", new[] { c.StickerText, transcript, visualOcrText }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var (_, _, priceSource) = RealEstateTextExtractor.ResolveTitleAndVideoPrice(c.Caption, videoInnerContent);

        var extracted = RealEstateTextExtractor.Extract(fullText, SupportedProvinces, []);
        var loaiBds = extracted.Type;
        if (loaiBds == null && Regex.IsMatch(RealEstateTextExtractor.Normalize(fullText), @"\b(phong tro|nha tro|nha nguyen can)\b"))
        {
            loaiBds = "Nhà";
        }
        var province = extracted.Province;
        if (province == null && !string.IsNullOrWhiteSpace(c.AuthorSignature))
        {
            var sigNorm = RealEstateTextExtractor.Normalize(c.AuthorSignature);
            if (sigNorm.Contains("nghe an", StringComparison.Ordinal) || sigNorm.Contains("tp.vinh", StringComparison.Ordinal) || sigNorm.Contains("tp vinh", StringComparison.Ordinal))
                province = "Nghệ An";
            else if (sigNorm.Contains("ha tinh", StringComparison.Ordinal))
                province = "Hà Tĩnh";
        }

        var priceDisplay = extracted.ExactPrice.HasValue
            ? RealEstateTextExtractor.FormatVndReadable(extracted.ExactPrice.Value)
            : (extracted.PriceMin.HasValue || extracted.PriceMax.HasValue)
                ? RealEstateTextExtractor.FormatPriceRange(extracted.PriceMin, extracted.PriceMax)
                : "—";

        var address = RealEstateTextExtractor.ExtractAddress(fullText);
        var combinedVideoRead = string.Join(" | ", new[] { transcript, visualOcrText }.Where(x => !string.IsNullOrWhiteSpace(x)));

        var resolvedPostedAt = !string.IsNullOrWhiteSpace(c.PostedAt)
            ? c.PostedAt
            : FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(c.Id)?.ToString("O");
        var detectedLabel = SalerDealMatcher.IsGenuineBuyerDemand(c.Caption, fullText) ? "DEMAND" : "OFFER";

        return new TikTokVideoItem(
            Id: c.Id,
            PostUrl: c.PostUrl,
            Text: fullText,
            Caption: c.Caption,
            Transcript: combinedVideoRead,
            AuthorName: c.AuthorName,
            AuthorId: c.AuthorId,
            PostedAt: resolvedPostedAt,
            PlayCount: c.PlayCount,
            Likes: c.Likes,
            CommentCount: c.CommentCount,
            ShareCount: c.ShareCount,
            LoaiBds: loaiBds,
            PriceDisplay: priceDisplay,
            PriceSource: priceDisplay == "—" ? "" : priceSource,
            ExactPrice: extracted.ExactPrice,
            PriceMin: extracted.PriceMin,
            PriceMax: extracted.PriceMax,
            Area: extracted.Area,
            Address: address,
            Province: province,
            Phone: phoneStr,
            CoverUrl: c.CoverUrl,
            ContentLabel: detectedLabel);
    }

    private static async Task<string> DownloadWebVttTranscriptAsync(string? subtitleUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(subtitleUrl))
            return "";

        try
        {
            using var res = await SubtitleHttp.GetAsync(subtitleUrl, ct);
            if (!res.IsSuccessStatusCode)
                return "";

            var rawVtt = await res.Content.ReadAsStringAsync(ct);
            return ParseWebVttToPlainText(rawVtt);
        }
        catch
        {
            return "";
        }
    }

    public static string ParseWebVttToPlainText(string? rawVtt)
    {
        if (string.IsNullOrWhiteSpace(rawVtt))
            return "";

        var lines = new List<string>();
        string? prev = null;

        foreach (var rawLine in rawVtt.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (line.Length == 0) continue;
            if (line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains("-->", StringComparison.Ordinal)) continue;
            if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;

            line = Regex.Replace(line, @"<[^>]+>", " ").Trim();
            if (line.Length == 0 || string.Equals(line, prev, StringComparison.OrdinalIgnoreCase))
                continue;

            lines.Add(line);
            prev = line;
        }

        return string.Join(" ", lines).Trim();
    }

    private static async Task<Dictionary<string, string>> RunVideoFrameAndCoverOcrBatchAsync(
        IReadOnlyList<TikTokRawVideoCandidate> candidates,
        IBrowserContext? browserContext,
        CancellationToken ct)
    {
        var results = new Dictionary<string, string>(StringComparer.Ordinal);
        var tempDir = Path.Combine(Path.GetTempPath(), "nhatot-tt-vocr-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(tempDir);
            var hasMedia = false;

            foreach (var c in candidates)
            {
                if (browserContext != null && !string.IsNullOrWhiteSpace(c.PlayUrl))
                {
                    try
                    {
                        var resp = await browserContext.APIRequest.GetAsync(c.PlayUrl, new APIRequestContextOptions
                        {
                            Headers = new Dictionary<string, string> { ["Referer"] = "https://www.tiktok.com/" },
                            Timeout = 7_500
                        });
                        if (resp.Status == 200)
                        {
                            var mp4Bytes = await resp.BodyAsync();
                            if (mp4Bytes.Length is > 5_000 and <= 15_000_000)
                            {
                                await File.WriteAllBytesAsync(Path.Combine(tempDir, c.Id + ".mp4"), mp4Bytes, ct);
                                hasMedia = true;
                            }
                        }
                    }
                    catch
                    {
                        // Nếu tải .mp4 quá thời gian thì chuyển sang ảnh bìa
                    }
                }

                if (!string.IsNullOrWhiteSpace(c.CoverUrl))
                {
                    try
                    {
                        var jpgBytes = await SubtitleHttp.GetByteArrayAsync(c.CoverUrl, ct);
                        if (jpgBytes.Length > 500)
                        {
                            await File.WriteAllBytesAsync(Path.Combine(tempDir, c.Id + "_cover.jpg"), jpgBytes, ct);
                            hasMedia = true;
                        }
                    }
                    catch { }
                }
            }

            if (!hasMedia)
                return results;

            // Bước 1: Dùng OpenCV (cv2) trích nhanh 5 khung hình đầu - giữa - cuối từ các video .mp4 (~0.3s, không tốn CPU nạp PyTorch)
            await TryExtractMp4KeyframesWithOpenCvAsync(tempDir, ct);

            // Bước 2: Dùng Windows.Media.Ocr bản địa đọc siêu tốc (< 1.5s cho toàn bộ lô ảnh bìa & khung hình video)
            await TryRunWinRtImageOcrAsync(tempDir, results, ct);
        }
        catch
        {
            // An toàn tuyệt đối nếu môi trường không có OCR
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }

        return results;
    }

    private static async Task TryExtractMp4KeyframesWithOpenCvAsync(
        string tempDir,
        CancellationToken ct)
    {
        try
        {
            if (Directory.GetFiles(tempDir, "*.mp4").Length == 0)
                return;

            var pyScript = @"
import sys, os, glob, cv2
folder = sys.argv[1]
for mp4 in glob.glob(os.path.join(folder, '*.mp4')):
    vid = os.path.splitext(os.path.basename(mp4))[0]
    cap = cv2.VideoCapture(mp4)
    total = int(cap.get(cv2.CAP_PROP_FRAME_COUNT) or 0)
    frames = []
    if total > 0:
        for ratio in [0.06, 0.28, 0.52, 0.76, 0.92]:
            cap.set(cv2.CAP_PROP_POS_FRAMES, max(0, min(total - 1, int(total * ratio))))
            ok, frm = cap.read()
            if ok and frm is not None:
                frames.append(frm)
    cap.release()
    if frames:
        cv2.imwrite(os.path.join(folder, vid + '.jpg'), cv2.vconcat(frames))
";
            var pyPath = Path.Combine(tempDir, "extract_frames.py");
            await File.WriteAllTextAsync(pyPath, pyScript, new UTF8Encoding(false), ct);

            var psi = new ProcessStartInfo
            {
                FileName = "python",
                Arguments = $"\"{pyPath}\" \"{tempDir}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch { }
    }

    private static async Task TryRunWinRtImageOcrAsync(
        string tempDir,
        Dictionary<string, string> results,
        CancellationToken ct)
    {
        try
        {
            var psScript = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType=WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Foundation, ContentType=WindowsRuntime]
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($WinRtTask, $ResultType) {
    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
    $netTask = $asTask.Invoke($null, @($WinRtTask))
    $netTask.Wait(-1) | Out-Null
    $netTask.Result
}
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($null -eq $engine) { exit 0 }
Get-ChildItem -LiteralPath $args[0] -Filter '*.jpg' | ForEach-Object {
    try {
        $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($_.FullName)) ([Windows.Storage.StorageFile])
        $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
        $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
        $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
        $ocr = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
        $stream.Dispose()
        Write-Output ($_.BaseName + '||' + ($ocr.Text -replace '[\r\n]+', ' '))
    } catch {}
}
";
            var scriptPath = Path.Combine(tempDir, "ocr.ps1");
            await File.WriteAllTextAsync(scriptPath, psScript, Encoding.UTF8, ct);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\" \"{tempDir}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc == null) return;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
            var stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);

            foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var sep = line.IndexOf("||", StringComparison.Ordinal);
                if (sep <= 0) continue;
                var rawId = line[..sep].Trim();
                var id = rawId.EndsWith("_cover", StringComparison.Ordinal) ? rawId[..^6] : rawId;
                var text = line[(sep + 2)..].Trim();
                if (text.Length >= 3)
                {
                    results[id] = results.TryGetValue(id, out var prev) ? $"{prev} | {text}" : text;
                }
            }
        }
        catch { }
    }

    private static async Task<bool> HasVerificationGateAsync(IPage page)
    {
        try
        {
            var locator = page.Locator("#captcha-verify-image, .captcha_verify_container, [id*='captcha-verify']");
            return await locator.CountAsync() > 0 && await locator.First.IsVisibleAsync();
        }
        catch
        {
            return false;
        }
    }

    private static async Task TryExtractInitialRehydrationDataAsync(
        IPage page,
        ConcurrentDictionary<string, TikTokRawVideoCandidate> target,
        int limit)
    {
        try
        {
            var scriptEl = page.Locator("script#__UNIVERSAL_DATA_FOR_REHYDRATION__");
            if (await scriptEl.CountAsync() == 0) return;
            var rawJson = await scriptEl.First.TextContentAsync();
            if (string.IsNullOrWhiteSpace(rawJson)) return;

            using var doc = JsonDocument.Parse(rawJson);
            ExtractCandidatesFromJson(doc.RootElement, target, limit);
        }
        catch { }
    }

    private static async Task TryExtractDomCardsFallbackAsync(
        IPage page,
        ConcurrentDictionary<string, TikTokRawVideoCandidate> target,
        int limit)
    {
        try
        {
            var links = page.Locator("a[href*='/video/']");
            var count = await links.CountAsync();
            for (var i = 0; i < count && target.Count < limit; i++)
            {
                var el = links.Nth(i);
                var href = await el.GetAttributeAsync("href");
                if (string.IsNullOrWhiteSpace(href)) continue;

                var vidIdx = href.IndexOf("/video/", StringComparison.OrdinalIgnoreCase);
                if (vidIdx < 0) continue;
                var idPart = href[(vidIdx + 7)..].Split(['?', '/'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (idPart.Length < 5) continue;

                var authorId = "";
                var atIdx = href.IndexOf("/@", StringComparison.Ordinal);
                if (atIdx >= 0 && atIdx < vidIdx)
                    authorId = href[(atIdx + 2)..vidIdx];

                var desc = (await el.InnerTextAsync())?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(desc))
                    desc = (await el.GetAttributeAsync("title"))?.Trim() ?? "";
                if (desc.Length < 4) continue;

                var fullUrl = href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? href.Split('?')[0]
                    : "https://www.tiktok.com" + href.Split('?')[0];

                target.TryAdd(idPart, new TikTokRawVideoCandidate(
                    Id: idPart,
                    PostUrl: fullUrl,
                    Caption: desc,
                    StickerText: "",
                    PoiAddress: "",
                    AuthorName: authorId,
                    AuthorId: authorId,
                    AuthorSignature: "",
                    SubtitleUrl: null,
                    PlayUrl: null,
                    CoverUrl: null,
                    PostedAt: FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(idPart)?.ToString("O"),
                    PlayCount: 0,
                    Likes: 0,
                    CommentCount: 0,
                    ShareCount: 0));
            }
        }
        catch { }
    }

    internal static int ExtractCandidatesFromJson(
        JsonElement root,
        ConcurrentDictionary<string, TikTokRawVideoCandidate> target,
        int limit)
    {
        var added = 0;

        void Visit(JsonElement node)
        {
            if (target.Count >= limit) return;

            if (node.ValueKind == JsonValueKind.Object)
            {
                if (TryParseVideoCandidate(node, out var candidate) && candidate != null)
                {
                    if (target.TryAdd(candidate.Id, candidate))
                        added++;
                    return;
                }

                foreach (var prop in node.EnumerateObject())
                {
                    if (target.Count >= limit) break;
                    Visit(prop.Value);
                }
            }
            else if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in node.EnumerateArray())
                {
                    if (target.Count >= limit) break;
                    Visit(el);
                }
            }
        }

        Visit(root);
        return added;
    }

    private static bool TryParseVideoCandidate(JsonElement node, out TikTokRawVideoCandidate? candidate)
    {
        candidate = null;
        if (!node.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
            return false;
        if (!node.TryGetProperty("desc", out var descProp) || descProp.ValueKind != JsonValueKind.String)
            return false;
        if (!node.TryGetProperty("author", out var authorProp) || authorProp.ValueKind != JsonValueKind.Object)
            return false;

        var id = idProp.GetString()?.Trim() ?? "";
        if (id.Length < 5)
            return false;

        var desc = descProp.GetString()?.Trim() ?? "";
        var uniqueId = ReadString(authorProp, "uniqueId");
        var nickname = ReadString(authorProp, "nickname");
        var signature = ReadString(authorProp, "signature");

        var stickerLines = new List<string>();
        if (node.TryGetProperty("stickersOnItem", out var stickers) && stickers.ValueKind == JsonValueKind.Array)
        {
            foreach (var st in stickers.EnumerateArray())
            {
                if (st.ValueKind == JsonValueKind.Object && st.TryGetProperty("stickerText", out var stArr) && stArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var line in stArr.EnumerateArray())
                    {
                        if (line.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(line.GetString()))
                            stickerLines.Add(line.GetString()!.Trim());
                    }
                }
            }
        }
        var stickerText = string.Join(" | ", stickerLines);

        if (string.IsNullOrWhiteSpace(desc) && node.TryGetProperty("imagePost", out var imgPost) && imgPost.ValueKind == JsonValueKind.Object)
        {
            desc = ReadString(imgPost, "title");
        }

        var poiAddress = "";
        if (node.TryGetProperty("poi", out var poi) && poi.ValueKind == JsonValueKind.Object)
        {
            var pAddr = ReadString(poi, "address");
            var pName = ReadString(poi, "name");
            poiAddress = !string.IsNullOrWhiteSpace(pAddr) ? pAddr : pName;
        }

        string? subtitleUrl = null;
        string? playUrl = null;
        string? coverUrl = null;
        if (node.TryGetProperty("video", out var videoProp) && videoProp.ValueKind == JsonValueKind.Object)
        {
            subtitleUrl = PickVietnameseSubtitleUrl(videoProp);
            playUrl = PickSmallestPlayUrl(videoProp);
            coverUrl = ReadString(videoProp, "originCover");
            if (string.IsNullOrWhiteSpace(coverUrl))
                coverUrl = ReadString(videoProp, "cover");
        }

        if (desc.Length < 2 && string.IsNullOrWhiteSpace(subtitleUrl) && string.IsNullOrWhiteSpace(stickerText))
            return false;

        string? postedIso = null;
        if (node.TryGetProperty("createTime", out var ctProp))
        {
            long unix = ctProp.ValueKind == JsonValueKind.Number && ctProp.TryGetInt64(out var n) ? n
                : ctProp.ValueKind == JsonValueKind.String && long.TryParse(ctProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s
                : 0;
            if (unix > 0)
                postedIso = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime.ToString("O");
        }
        postedIso ??= FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(id)?.ToString("O");

        long playCount = 0, likes = 0, comments = 0, shares = 0;
        if (node.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            playCount = ReadLong(stats, "playCount");
            likes = ReadLong(stats, "diggCount");
            comments = ReadLong(stats, "commentCount");
            shares = ReadLong(stats, "shareCount");
        }

        var postUrl = !string.IsNullOrWhiteSpace(uniqueId)
            ? $"https://www.tiktok.com/@{uniqueId}/video/{id}"
            : $"https://www.tiktok.com/video/{id}";

        candidate = new TikTokRawVideoCandidate(
            Id: id,
            PostUrl: postUrl,
            Caption: desc,
            StickerText: stickerText,
            PoiAddress: poiAddress,
            AuthorName: string.IsNullOrWhiteSpace(nickname) ? uniqueId : nickname,
            AuthorId: uniqueId,
            AuthorSignature: signature,
            SubtitleUrl: subtitleUrl,
            PlayUrl: playUrl,
            CoverUrl: coverUrl,
            PostedAt: postedIso,
            PlayCount: playCount,
            Likes: likes,
            CommentCount: comments,
            ShareCount: shares);

        return true;
    }

    private static string? PickSmallestPlayUrl(JsonElement videoProp)
    {
        string? bestUrl = null;
        var bestSize = long.MaxValue;

        if (videoProp.TryGetProperty("bitrateInfo", out var bitrates) && bitrates.ValueKind == JsonValueKind.Array)
        {
            foreach (var gear in bitrates.EnumerateArray())
            {
                if (gear.ValueKind != JsonValueKind.Object) continue;
                var size = ReadLong(gear, "DataSize");
                if (size <= 0) size = ReadLong(gear, "Bitrate");
                if (!gear.TryGetProperty("PlayAddr", out var pa) || pa.ValueKind != JsonValueKind.Object) continue;
                if (!pa.TryGetProperty("UrlList", out var list) || list.ValueKind != JsonValueKind.Array) continue;

                string? firstHttp = null;
                foreach (var u in list.EnumerateArray())
                {
                    if (u.ValueKind == JsonValueKind.String && (u.GetString()?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        firstHttp = u.GetString();
                        break;
                    }
                }
                if (firstHttp != null && size > 0 && size < bestSize)
                {
                    bestSize = size;
                    bestUrl = firstHttp;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(bestUrl))
            return bestUrl;

        var fallback = ReadString(videoProp, "playAddr");
        return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
    }

    private static string? PickVietnameseSubtitleUrl(JsonElement videoProp)
    {
        if (videoProp.TryGetProperty("subtitleInfos", out var subs) && subs.ValueKind == JsonValueKind.Array)
        {
            string? fallback = null;
            foreach (var sub in subs.EnumerateArray())
            {
                if (sub.ValueKind != JsonValueKind.Object) continue;
                var url = ReadString(sub, "Url");
                if (string.IsNullOrWhiteSpace(url)) url = ReadString(sub, "url");
                if (string.IsNullOrWhiteSpace(url)) continue;

                var lang = ReadString(sub, "LanguageCodeName");
                if (lang.StartsWith("vie", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("vi", StringComparison.OrdinalIgnoreCase))
                    return url;
                fallback ??= url;
            }
            if (fallback != null) return fallback;
        }

        if (videoProp.TryGetProperty("claInfo", out var cla) && cla.ValueKind == JsonValueKind.Object
            && cla.TryGetProperty("captionInfos", out var caps) && caps.ValueKind == JsonValueKind.Array)
        {
            string? fallback = null;
            foreach (var cap in caps.EnumerateArray())
            {
                if (cap.ValueKind != JsonValueKind.Object) continue;
                var url = ReadString(cap, "url");
                if (string.IsNullOrWhiteSpace(url)) continue;

                var lang = ReadString(cap, "language");
                if (lang.StartsWith("vie", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("vi", StringComparison.OrdinalIgnoreCase))
                    return url;
                fallback ??= url;
            }
            return fallback;
        }

        return null;
    }

    private static string ReadString(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString()?.Trim() ?? "") : "";

    private static long ReadLong(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v)) return v;
        if (p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv)) return sv;
        return 0;
    }

    public void Dispose()
    {
        foreach (var kv in _runs.Values)
        {
            try { kv.Cts.Cancel(); kv.Cts.Dispose(); } catch { }
        }
        _runs.Clear();
    }
}
