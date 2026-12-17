using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Playwright;
using NhaTot.Web.Services.Crawler;

namespace NhaTot.Web.Services;

public sealed record FacebookPostItem(
    string Id,
    string PostUrl,
    string Text,
    string AuthorName,
    string GroupName,
    string? PostedAt,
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
    IReadOnlyList<string>? Images = null,
    string ContentLabel = "OFFER",
    bool IsNoise = false,
    string? NoiseReason = null);

public sealed class FacebookCrawlRunState
{
    public required string RunId { get; init; }
    public required string Owner { get; init; }
    public required string Keyword { get; init; }
    public required string RawIntentKeyword { get; init; }
    public required string TargetRegion { get; init; }
    public bool RequirePrice { get; init; }
    public bool DemandOnly { get; init; }
    public int RequestedLimit { get; init; }
    public string[] ExtraGroupUrls { get; init; } = [];
    public volatile string Status = "RUNNING"; // RUNNING | SUCCEEDED | ABORTED | FAILED
    public volatile string Message = "Đang khởi tạo trình duyệt chạy ngầm...";
    public ConcurrentDictionary<string, FacebookPostItem> Posts { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, FacebookPostItem> NoisePosts { get; } = new(StringComparer.Ordinal);
    internal ConcurrentDictionary<string, FacebookRawCandidate> Candidates { get; } = new(StringComparer.Ordinal);
    public CancellationTokenSource Cts { get; } = new();
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
}

internal sealed record FacebookRawCandidate(
    string Fingerprint,
    string PostId,
    string PostUrl,
    string Text,
    string AuthorName,
    string GroupName,
    long CreationTime,
    long Likes,
    long CommentCount,
    long ShareCount,
    IReadOnlyList<string> Images);

/// <summary>
/// Dịch vụ cào dữ liệu Facebook chạy ẩn (Headless) bằng C# Playwright — cùng kiến trúc với TikTokPlaywrightService:
/// 1) Tự động tìm các Group Facebook BĐS công khai theo khu vực &amp; từ khóa (ưu tiên nguồn admin cấu hình + Bing RSS + danh sách nhóm công khai).
/// 2) Chạy Chromium headless truy cập nhóm công khai (không cần đăng nhập, không cần Apify), bắt trực tiếp gói JSON /api/graphql và dữ liệu SSR.
/// 3) Bóc tách trọn vẹn 6 cột BĐS chuẩn (Loại BĐS, Khoảng giá / Giá, Diện tích, Địa chỉ, Tỉnh, SĐT) bằng RealEstateTextExtractor và lọc chặt theo tỉnh/loại hình/giá.
/// </summary>
public sealed class FacebookPlaywrightService : IDisposable
{
    private static readonly string[] SupportedProvinces = ["Nghệ An", "Hà Tĩnh"];
    private static readonly HttpClient DiscoveryHttp = CreateDiscoveryHttpClient();
    private readonly ConcurrentDictionary<string, FacebookCrawlRunState> _runs = new(StringComparer.Ordinal);

    private static readonly string[] DefaultNgheAnGroups =
    [
        "https://www.facebook.com/groups/1487254131597952/",
        "https://www.facebook.com/groups/muabanchothuenhadatnghean/",
        "https://www.facebook.com/groups/batdongsanngheanhatinh/",
        "https://www.facebook.com/groups/muabannhadattpvinhnghean/",
        "https://www.facebook.com/groups/nhadatthanhphovinh/",
        "https://www.facebook.com/groups/batdongsanvinhnghean/",
        "https://www.facebook.com/groups/muabannhadatnghean/",
        "https://www.facebook.com/groups/chothuenhaphongtrotpvinh/",
        "https://www.facebook.com/groups/batdongsancualonghean/",
        "https://www.facebook.com/groups/nhadatnghilochungnguyen/",
        "https://www.facebook.com/groups/nhadatdienchauquynhluu/",
        "https://www.facebook.com/groups/batdongsandoluongnghean/",
        "https://www.facebook.com/groups/muabannhadatthanhphovinh/",
        "https://www.facebook.com/groups/chungcutpvinh/",
        "https://www.facebook.com/groups/datnenvinhnghean/"
    ];

    private static readonly string[] DefaultHaTinhGroups =
    [
        "https://www.facebook.com/groups/muabannhadathatinh/",
        "https://www.facebook.com/groups/batdongsanhatinh/",
        "https://www.facebook.com/groups/1487254131597952/",
        "https://www.facebook.com/groups/batdongsanngheanhatinh/",
        "https://www.facebook.com/groups/nhadattphatinh/",
        "https://www.facebook.com/groups/muabannhadattphatinh/",
        "https://www.facebook.com/groups/batdongsankyanhhatinh/",
        "https://www.facebook.com/groups/batdongsannghixuanhatinh/",
        "https://www.facebook.com/groups/nhadathonglinhhatinh/",
        "https://www.facebook.com/groups/chothuenhaphongtrohatinh/",
        "https://www.facebook.com/groups/datnenhatinh/",
        "https://www.facebook.com/groups/batdongsancamxuyenhatinh/"
    ];

    private static readonly Regex GroupUrlRegex = new(
        @"^https?://(?:www\.|m\.|mbasic\.)?facebook\.com/groups/(?<slug>[^/?#]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NewsCrimePattern = new(
        @"\b(khoi to|doi tuong|lua dao|chiem doat|bat giu|tam giam|cong an|canh sat|toa an|xet xu|bi can|bi cao|truy to|pham toi|thu doan|gian doi|huy dong von|vu an|tai nan giao thong)\b",
        RegexOptions.Compiled);

    private static readonly Regex StoryWarningCommentaryPattern = new(
        @"\b(chuyen kho tin|bai hoc canh tinh|canh tinh|canh bao|vi du bang|mot cau chuyen|1 cau chuyen|cau chuyen co that|a ban cho b|chia se kinh nghiem|kinh nghiem mua|kinh nghiem di mua|luu y khi mua|bay dat coc|mat coc|mat trang|tranh chap|boc phot|to cao|kien tung|luat dat dai|luat su tu van|nghi dinh|thong tu|quy dinh moi|sot dat|bong bong|phan tich thi truong|nhan dinh thi truong|du bao gia|ngao gia|tam su|goc canh bao|goc boc phot|goc tim nguoi|tim nguoi than|tim giay to|nhat duoc|roi giay to|mat giay to|bi mat xe|su that dang sau|su that ve|hay tinh tao|dung de bi lua|chieu tro)\b",
        RegexOptions.Compiled);

    private static readonly Regex IrrelevantPattern = new(
        @"\b(tuyen dung|tuyen nhan vien|tuyen ctv|tuyen sale|tuyen moi gioi|tuyen tho|tim viec|viec lam|vay von|cho vay|cam do|dao han|lai suat ngan hang|ho tro vay von|nhan lam so|dich vu lam so|dich vu sang ten|dich vu cong chung|xay nha tron goi|thiet ke thi cong|sua chua nha|chong tham|khoan gieng|lap dat camera|ban vat lieu|thanh ly|my pham|quan ao|giay dep|sim so dep|ca cuoc|lo de|cho thue xe|thue xe tu lai|thue vay|thue ao cuoi|thue loa dai|chuyen nha tron goi|chuyen tro|boc vac|may xuc|gian giao|giup viec|tap vu)\b",
        RegexOptions.Compiled);

    private static readonly Regex DiscussionQuestionPattern = new(
        @"\b(cho minh hoi|cho em hoi|cho toi hoi|moi nguoi cho hoi|anh chi cho hoi|cac bac cho hoi|ai da mua|co nen mua|xin kinh nghiem|xin review|xin y kien|nho moi nguoi tu van|nho anh chi tu van|tu van giup minh|tu van giup em|dang tim hieu|cho hoi o vinh|cho hoi o nghe an|cho hoi o ha tinh)\b",
        RegexOptions.Compiled);

    private static readonly Regex BuyerDemandPattern = new(
        @"\b(can mua|tim mua|muon mua|khach can mua|khach tim mua|khach tim dat|khach tim nha|co khach tim|em can tim|minh can tim|toi can tim|can tim mua|tai chinh .{0,30}(?:can tim|tim mua|can mua))\b",
        RegexOptions.Compiled);

    private static readonly Regex RentActionPattern = new(
        @"\b(cho thue|can thue|tim thue|thue nha|thue phong|thue tro|thue can ho|thue chung cu|thue mat bang|thue ki\s*ot|thue kiot|thue nguyen can|thue dat|thue kho|thue xuong|o ghep|pass phong|sang mat bang|nhuong phong)\b",
        RegexOptions.Compiled);

    private static readonly Regex RentDormOnlyPattern = new(
        @"\b(phong tro|nha tro|ky tuc xa|sleepbox|o ghep|tim phong|cho thue phong|thue tro)\b",
        RegexOptions.Compiled);

    private static readonly Regex SaleInRentModePattern = new(
        @"\b(can ban|ban gap|ban nha|ban dat|ban can ho|ban chung cu|ban biet thu|gia ban|sang ten so|so do chinh chu|so hong rieng|dat dau gia|phan lo ban nen|cat lo)\b",
        RegexOptions.Compiled);

    private static readonly Regex ExplicitSalePattern = new(
        @"\b(ban nha|ban dat|can ban|ban gap|ban nhanh|chao ban|gia ban|mua ban|ban lo|ban can|ra bia|sang ten|chuyen nhuong|cat lo|chinh chu ban)\b",
        RegexOptions.Compiled);

    private static readonly Regex NgheAnCuePattern = new(
        @"\b(nghe an|tp vinh|thanh pho vinh|vinh|dai hoc vinh|dh vinh|ecopark vinh|cua lo|nghi loc|hung nguyen|dien chau|quynh luu|hoang mai|thai hoa|nam dan|do luong|thanh chuong|yen thanh|nghia dan|quy hop|tan ky|anh son|con cuong|ben thuy|trung do|truong thi|hung dung|hung binh|hung phuc|hung loc|hung dong|quang trung|le loi|le mao|ha huy tap|quan bau|dong vinh|doi cung|cua nam|vinh tan|vinh phu|vinh loc|truong vinh|thanh vinh|nghi phu|nghi kim|nghi an|nghi duc|nghi lien)\b",
        RegexOptions.Compiled);

    private static readonly Regex HaTinhCuePattern = new(
        @"\b(ha tinh|tp ha tinh|thanh pho ha tinh|hong linh|ky anh|nghi xuan|duc tho|huong son|huong khe|can loc|cam xuyen|thach ha|loc ha|vu quang|bac ha|nam ha|tran phu|tan giang|thach quy|thach linh|dai nai|van yen|thanh sen|vung ang|song tri)\b",
        RegexOptions.Compiled);

    private static readonly Regex OtherProvincePattern = new(
        @"\b(ha noi|tp\s*hcm|tphcm|sai gon|go vap|binh thanh|tan binh|thu duc|da nang|hai phong|can tho|binh duong|dong nai|long an|vung tau|nha trang|da lat|bac ninh|hung yen|quang ninh|thanh hoa)\b",
        RegexOptions.Compiled);

    private static HttpClient CreateDiscoveryHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "vi-VN,vi;q=0.9,en;q=0.8");
        return client;
    }

    public FacebookCrawlRunState StartCrawl(
        string owner,
        string keyword,
        int limit,
        string targetRegion = "Nghệ An",
        string? rawIntentKeyword = null,
        bool requirePrice = true,
        string[]? extraGroupUrls = null,
        int maxGroups = 10,
        bool demandOnly = false)
    {
        CleanupOldRuns();

        var runId = "fb-" + Guid.NewGuid().ToString("N")[..16];
        var state = new FacebookCrawlRunState
        {
            RunId = runId,
            Owner = owner,
            Keyword = keyword,
            RawIntentKeyword = string.IsNullOrWhiteSpace(rawIntentKeyword) ? keyword : rawIntentKeyword.Trim(),
            TargetRegion = targetRegion == "Hà Tĩnh" ? "Hà Tĩnh" : "Nghệ An",
            RequirePrice = requirePrice,
            DemandOnly = demandOnly,
            RequestedLimit = limit,
            ExtraGroupUrls = extraGroupUrls ?? []
        };

        _runs[runId] = state;
        _ = Task.Run(() => ExecuteCrawlAsync(state, limit, maxGroups));
        return state;
    }

    public FacebookCrawlRunState? GetRun(string runId, string owner) =>
        _runs.TryGetValue(runId, out var state) && state.Owner == owner ? state : null;

    public bool AbortRun(string runId, string owner)
    {
        if (!_runs.TryGetValue(runId, out var state) || state.Owner != owner)
            return false;

        state.Message = "Đang dừng phiên cào Facebook...";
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

    private static string? CanonicalizeGroupUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return null;
        var m = GroupUrlRegex.Match(rawUrl.Trim());
        if (!m.Success) return null;
        var slug = m.Groups["slug"].Value.Trim();
        if (string.IsNullOrWhiteSpace(slug)
            || slug.Equals("feed", StringComparison.OrdinalIgnoreCase)
            || slug.Equals("discover", StringComparison.OrdinalIgnoreCase)
            || slug.Equals("search", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return $"https://www.facebook.com/groups/{slug}/";
    }

    private static List<string> BuildDiscoveryQueries(FacebookCrawlRunState state)
    {
        var rawNorm = RealEstateTextExtractor.Normalize(state.RawIntentKeyword);
        var loc = state.TargetRegion;

        if (loc == "Hà Tĩnh")
        {
            return rawNorm switch
            {
                "thue nha" or "thue dat" or "thue bat dong san" =>
                [
                    "site:facebook.com/groups cho thuê nhà phòng trọ Hà Tĩnh",
                    "site:facebook.com/groups cho thuê mặt bằng nhà đất TP Hà Tĩnh",
                    "site:facebook.com/groups bất động sản Hà Tĩnh",
                    "site:facebook.com/groups mua bán nhà đất Hà Tĩnh"
                ],
                _ =>
                [
                    $"site:facebook.com/groups {state.RawIntentKeyword} Hà Tĩnh",
                    "site:facebook.com/groups mua bán nhà đất Hà Tĩnh",
                    "site:facebook.com/groups bất động sản TP Hà Tĩnh",
                    "site:facebook.com/groups nhà đất Kỳ Anh Hồng Lĩnh Hà Tĩnh",
                    "site:facebook.com/groups nhà đất Nghi Xuân Thạch Hà Cẩm Xuyên"
                ]
            };
        }

        return rawNorm switch
        {
            "thue nha" or "thue dat" or "thue bat dong san" =>
            [
                "site:facebook.com/groups cho thuê nhà phòng trọ TP Vinh Nghệ An",
                "site:facebook.com/groups cho thuê mặt bằng nhà đất Nghệ An",
                "site:facebook.com/groups mua bán cho thuê nhà đất Nghệ An",
                "site:facebook.com/groups bất động sản TP Vinh Nghệ An"
            ],
            _ =>
            [
                $"site:facebook.com/groups {state.RawIntentKeyword} Nghệ An",
                "site:facebook.com/groups mua bán nhà đất Nghệ An",
                "site:facebook.com/groups mua bán nhà đất TP Vinh",
                "site:facebook.com/groups bất động sản Cửa Lò Nghi Lộc Hưng Nguyên",
                "site:facebook.com/groups nhà đất Diễn Châu Đô Lương Quỳnh Lưu Yên Thành"
            ]
        };
    }

    private static async Task<List<string>> DiscoverPublicGroupsAsync(FacebookCrawlRunState state, int maxGroups, CancellationToken ct)
    {
        var discoveryCap = maxGroups <= 0 ? 60 : Math.Clamp(maxGroups, 1, 100);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddIfValid(string? url)
        {
            if (result.Count >= discoveryCap) return;
            var canonical = CanonicalizeGroupUrl(url);
            if (canonical != null && seen.Add(canonical))
                result.Add(canonical);
        }

        // 1. Ưu tiên nguồn Group Facebook mà Admin đang bật trong SocialBot
        foreach (var extra in state.ExtraGroupUrls)
            AddIfValid(extra);

        // 2. Tìm động thêm các Group công khai theo từ khóa & khu vực qua Bing RSS (song song để khởi chạy nhanh)
        var queries = BuildDiscoveryQueries(state);
        var rssTasks = queries.Select(async query =>
        {
            var urls = new List<string>();
            try
            {
                var rssUrl = $"https://www.bing.com/search?format=rss&q={Uri.EscapeDataString(query)}";
                var xml = await DiscoveryHttp.GetStringAsync(rssUrl, ct);
                var doc = XDocument.Parse(xml);
                foreach (var linkEl in doc.Descendants("item").Elements("link"))
                    urls.Add(linkEl.Value);
            }
            catch
            {
                // Bỏ qua nếu một truy vấn RSS bị timeout
            }
            return urls;
        }).ToArray();

        foreach (var batch in await Task.WhenAll(rssTasks))
        {
            foreach (var u in batch)
            {
                if (result.Count >= discoveryCap) break;
                AddIfValid(u);
            }
        }

        // 2b. Dự phòng tìm thêm qua DuckDuckGo HTML nếu Bing RSS chưa đủ số nhóm yêu cầu
        if (result.Count < discoveryCap)
        {
            var ddgTasks = queries.Take(3).Select(async query =>
            {
                var urls = new List<string>();
                try
                {
                    var ddgUrl = $"https://html.duckduckgo.com/html/?q={Uri.EscapeDataString(query)}";
                    var html = await DiscoveryHttp.GetStringAsync(ddgUrl, ct);
                    foreach (Match m in Regex.Matches(html, @"https?%3A%2F%2F(?:www\.|m\.)?facebook\.com%2Fgroups%2F[^&""'\s]+|https?://(?:www\.|m\.)?facebook\.com/groups/[^""'\s<>]+", RegexOptions.IgnoreCase))
                    {
                        urls.Add(Uri.UnescapeDataString(m.Value));
                    }
                }
                catch
                {
                    // Bỏ qua nếu DuckDuckGo bị timeout
                }
                return urls;
            }).ToArray();

            foreach (var batch in await Task.WhenAll(ddgTasks))
            {
                foreach (var u in batch)
                {
                    if (result.Count >= discoveryCap) break;
                    AddIfValid(u);
                }
            }
        }

        // 3. Bổ sung danh sách Group công khai dự phòng theo tỉnh cho đủ số lượng yêu cầu
        var defaults = state.TargetRegion == "Hà Tĩnh" ? DefaultHaTinhGroups : DefaultNgheAnGroups;
        foreach (var url in defaults)
        {
            if (result.Count >= discoveryCap) break;
            AddIfValid(url);
        }

        return result;
    }

    private static async Task ExecuteCrawlAsync(FacebookCrawlRunState state, int limit, int maxGroups)
    {
        var ct = state.Cts.Token;
        var isUnlimited = limit <= 0;
        var effectiveLimit = isUnlimited ? 5_000 : limit;
        var targetLabel = isUnlimited ? "∞" : effectiveLimit.ToString(CultureInfo.InvariantCulture);
        var pendingHandlers = new ConcurrentBag<Task>();

        try
        {
            state.Message = $"Đang tìm tối đa {(maxGroups <= 0 ? "tất cả" : maxGroups.ToString(CultureInfo.InvariantCulture))} Group Facebook BĐS công khai tại {state.TargetRegion}...";
            var groupUrls = await DiscoverPublicGroupsAsync(state, maxGroups, ct);
            if (groupUrls.Count == 0)
            {
                state.Status = "FAILED";
                state.Message = "Không tìm thấy Group Facebook công khai nào phù hợp.";
                return;
            }

            state.Message = $"Đã tìm thấy {groupUrls.Count} Group công khai. Đang khởi chạy trình duyệt ngầm Playwright...";

            using var playwright = await Playwright.CreateAsync();
            await using var browser = await LaunchOptimalBrowserAsync(playwright);
            var realVersion = string.IsNullOrWhiteSpace(browser.Version) ? "131.0.0.0" : browser.Version;

            await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                UserAgent = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{realVersion} Safari/537.36",
                Locale = "vi-VN",
                TimezoneId = "Asia/Ho_Chi_Minh",
                ViewportSize = new ViewportSize { Width = 1366, Height = 900 }
            });

            await context.AddInitScriptAsync("Object.defineProperty(navigator, 'webdriver', { get: () => undefined });");
            var page = await context.NewPageAsync();

            var activeGroupUrl = "";
            var activeGroupName = "";

            page.Response += (_, response) =>
            {
                if (ct.IsCancellationRequested) return;
                if (response.Status != 200 || !response.Url.Contains("/api/graphql", StringComparison.OrdinalIgnoreCase))
                    return;

                var capturedGroupUrl = activeGroupUrl;
                var capturedGroupName = activeGroupName;
                var task = Task.Run(async () =>
                {
                    try
                    {
                        var body = await response.TextAsync();
                        if (string.IsNullOrWhiteSpace(body)) return;
                        var added = ParseAndProcessPayload(body, capturedGroupUrl, capturedGroupName, state, effectiveLimit);
                        if (added > 0)
                        {
                            state.Message = $"Đã lọc được {state.Posts.Count}/{targetLabel} bài chuẩn (đã đọc {state.Candidates.Count} bài Facebook)...";
                        }
                    }
                    catch
                    {
                        // Bỏ qua nếu gói GraphQL bị ngắt
                    }
                });
                pendingHandlers.Add(task);
            };

            var scrollsPerGroup = isUnlimited ? 10 : Math.Clamp(effectiveLimit / 3 + 3, 4, 12);

            for (var gIdx = 0; gIdx < groupUrls.Count && state.Posts.Count < effectiveLimit; gIdx++)
            {
                ct.ThrowIfCancellationRequested();
                activeGroupUrl = groupUrls[gIdx];
                activeGroupName = "";

                var targetUrl = activeGroupUrl + "?sorting_setting=CHRONOLOGICAL";
                state.Message = $"[Group {gIdx + 1}/{groupUrls.Count}] Đang quét {activeGroupUrl} (đã thu {state.Posts.Count}/{targetLabel} bài)...";

                try
                {
                    await page.GotoAsync(targetUrl, new PageGotoOptions
                    {
                        WaitUntil = WaitUntilState.DOMContentLoaded,
                        Timeout = 35_000
                    });
                }
                catch (TimeoutException)
                {
                    continue;
                }
                catch (PlaywrightException)
                {
                    continue;
                }

                await Task.Delay(3200, ct);

                // Nếu Group là nhóm riêng tư hoặc bị chuyển hướng sang trang đăng nhập -> chuyển nhanh sang Group tiếp theo
                var currentUrl = page.Url;
                if (currentUrl.Contains("/login", StringComparison.OrdinalIgnoreCase)
                    || currentUrl.Contains("checkpoint", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var pageTitle = (await page.TitleAsync())?.Trim() ?? "";
                    activeGroupName = Regex.Replace(pageTitle, @"\s*\|\s*Facebook\s*$", "", RegexOptions.IgnoreCase).Trim();
                }
                catch { }

                // Đọc ngay các bài viết được render sẵn trong SSR <script type="application/json">
                try
                {
                    var ssrScripts = await page.EvaluateAsync<string[]>(@"() =>
                        Array.from(document.querySelectorAll('script[type=""application/json""]'))
                            .map(s => s.textContent || '')
                            .filter(t => t.includes('""message"":{""text"":') || t.includes('""post_id""'))");
                    foreach (var script in ssrScripts)
                    {
                        ParseAndProcessPayload(script, activeGroupUrl, activeGroupName, state, effectiveLimit);
                    }
                }
                catch { }

                // Đóng popup đăng nhập khách nếu xuất hiện
                await DismissGuestModalAsync(page);

                var stagnantRounds = 0;
                for (var round = 0; round < scrollsPerGroup && state.Posts.Count < effectiveLimit; round++)
                {
                    ct.ThrowIfCancellationRequested();
                    var beforeCandidates = state.Candidates.Count;

                    try
                    {
                        await page.EvaluateAsync("window.scrollBy(0, 1500)");
                    }
                    catch { break; }

                    await Task.Delay(2200, ct);
                    await DismissGuestModalAsync(page);

                    if (state.Candidates.Count == beforeCandidates)
                    {
                        stagnantRounds++;
                        if (stagnantRounds >= 2) break;
                    }
                    else
                    {
                        stagnantRounds = 0;
                    }
                }
            }

            try { await Task.WhenAll(pendingHandlers); } catch { }

            state.Status = "SUCCEEDED";
            state.Message = state.Posts.Count > 0
                ? $"Hoàn tất! Đã đọc {state.Candidates.Count} bài Facebook và lọc được {state.Posts.Count} bài BĐS chuẩn tại {state.TargetRegion}."
                : $"Hoàn tất quét {groupUrls.Count} Group ({state.Candidates.Count} bài thô) nhưng chưa có bài nào khớp đủ điều kiện lọc tại {state.TargetRegion}.";
        }
        catch (OperationCanceledException)
        {
            state.Status = "ABORTED";
            state.Message = $"Đã dừng cào Facebook. Hiện có {state.Posts.Count} bài hợp lệ.";
        }
        catch (Exception ex)
        {
            state.Status = "FAILED";
            state.Message = $"Lỗi Playwright Facebook: {ex.Message}";
        }
    }

    private static async Task DismissGuestModalAsync(IPage page)
    {
        try
        {
            await page.Keyboard.PressAsync("Escape");
            await page.EvaluateAsync(@"() => {
                const closeBtn = document.querySelector('[aria-label=""Đóng""], [aria-label=""Close""]');
                if (closeBtn && closeBtn.offsetParent !== null) closeBtn.click();
            }");
        }
        catch { }
    }

    private static int ParseAndProcessPayload(
        string body,
        string groupUrl,
        string groupName,
        FacebookCrawlRunState state,
        int effectiveLimit)
    {
        var addedPosts = 0;
        var localCandidates = new Dictionary<string, FacebookRawCandidate>(StringComparer.Ordinal);

        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith('{')) continue;
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                WalkGraphQlNode(doc.RootElement, groupUrl, groupName, localCandidates, null, null, null, 0, 0, 0, 0, null);
            }
            catch
            {
                // Bỏ qua dòng không phải JSON hợp lệ
            }
        }

        foreach (var cand in localCandidates.Values)
        {
            if (state.Posts.Count >= effectiveLimit) break;

            var merged = state.Candidates.AddOrUpdate(
                cand.Fingerprint,
                cand,
                (_, existing) => MergeCandidate(existing, cand));

            var (built, noiseBuilt) = BuildValidatedPost(merged, state);
            if (built != null)
            {
                if (state.Posts.TryAdd(merged.Fingerprint, built))
                    addedPosts++;
                else
                    state.Posts[merged.Fingerprint] = built;
                state.NoisePosts.TryRemove(merged.Fingerprint, out _);
            }
            else if (noiseBuilt != null && !state.Posts.ContainsKey(merged.Fingerprint)
                && (state.NoisePosts.ContainsKey(merged.Fingerprint) || state.NoisePosts.Count < Math.Min(Math.Max(effectiveLimit, 20), 60)))
            {
                state.NoisePosts[merged.Fingerprint] = noiseBuilt;
            }
        }

        return addedPosts;
    }

    private static FacebookRawCandidate MergeCandidate(FacebookRawCandidate a, FacebookRawCandidate b)
    {
        var bestUrl = PreferGroupPostUrl(a.PostUrl, b.PostUrl);
        var mergedImages = a.Images
            .Concat(b.Images)
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToArray();
        return new FacebookRawCandidate(
            a.Fingerprint,
            !string.IsNullOrWhiteSpace(a.PostId) ? a.PostId : b.PostId,
            bestUrl,
            b.Text.Length > a.Text.Length ? b.Text : a.Text,
            !string.IsNullOrWhiteSpace(a.AuthorName) ? a.AuthorName : b.AuthorName,
            !string.IsNullOrWhiteSpace(a.GroupName) ? a.GroupName : b.GroupName,
            Math.Max(a.CreationTime, b.CreationTime),
            Math.Max(a.Likes, b.Likes),
            Math.Max(a.CommentCount, b.CommentCount),
            Math.Max(a.ShareCount, b.ShareCount),
            mergedImages);
    }

    private static string PreferGroupPostUrl(string a, string b)
    {
        static int Score(string u)
        {
            if (string.IsNullOrWhiteSpace(u)) return 0;
            if (u.Contains("/groups/", StringComparison.OrdinalIgnoreCase) && u.Contains("/posts/", StringComparison.OrdinalIgnoreCase)) return 4;
            if (u.Contains("/permalink/", StringComparison.OrdinalIgnoreCase)) return 3;
            if (u.Contains("/posts/", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }
        return Score(b) > Score(a) ? b : a;
    }

    private static void WalkGraphQlNode(
        JsonElement el,
        string groupUrl,
        string groupName,
        Dictionary<string, FacebookRawCandidate> sink,
        string? inheritedUrl,
        string? inheritedPostId,
        string? inheritedAuthor,
        long inheritedTime,
        long inheritedLikes,
        long inheritedComments,
        long inheritedShares,
        IReadOnlyList<string>? inheritedImages)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            var url = inheritedUrl;
            var postId = inheritedPostId;
            var author = inheritedAuthor;
            var time = inheritedTime;
            var likes = inheritedLikes;
            var comments = inheritedComments;
            var shares = inheritedShares;
            var images = inheritedImages;

            if (el.TryGetProperty("attachments", out var attEl) && attEl.ValueKind == JsonValueKind.Array && attEl.GetArrayLength() > 0)
            {
                var found = ExtractAttachmentImages(attEl);
                if (found.Count > 0)
                {
                    images = images is { Count: > 0 }
                        ? images.Concat(found).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray()
                        : found;
                }
            }

            if (el.TryGetProperty("post_id", out var pidEl) && pidEl.ValueKind == JsonValueKind.String)
            {
                var pid = pidEl.GetString();
                if (!string.IsNullOrWhiteSpace(pid)) postId = pid;
            }

            if (el.TryGetProperty("wwwURL", out var wu) && wu.ValueKind == JsonValueKind.String)
            {
                var s = wu.GetString() ?? "";
                if (s.Contains("/posts/", StringComparison.OrdinalIgnoreCase) || s.Contains("/permalink/", StringComparison.OrdinalIgnoreCase))
                    url = StripQuery(s);
            }
            else if (el.TryGetProperty("permalink_url", out var pu) && pu.ValueKind == JsonValueKind.String)
            {
                var s = pu.GetString() ?? "";
                if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    url = StripQuery(s);
            }
            else if (el.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String)
            {
                var s = u.GetString() ?? "";
                if (s.Contains("/posts/", StringComparison.OrdinalIgnoreCase) || s.Contains("/permalink/", StringComparison.OrdinalIgnoreCase))
                    url = StripQuery(s);
            }

            if (el.TryGetProperty("creation_time", out var ctEl) && ctEl.ValueKind == JsonValueKind.Number
                && ctEl.TryGetInt64(out var ts) && ts > 1_500_000_000)
            {
                time = ts;
            }

            if (el.TryGetProperty("actors", out var actors) && actors.ValueKind == JsonValueKind.Array && actors.GetArrayLength() > 0)
            {
                var a0 = actors[0];
                if (a0.ValueKind == JsonValueKind.Object && a0.TryGetProperty("name", out var an) && an.ValueKind == JsonValueKind.String)
                {
                    var name = an.GetString();
                    if (!string.IsNullOrWhiteSpace(name)) author = name;
                }
            }

            if (el.TryGetProperty("reaction_count", out var rc) && rc.ValueKind == JsonValueKind.Object
                && rc.TryGetProperty("count", out var rcc) && rcc.TryGetInt64(out var rcv))
                likes = Math.Max(likes, rcv);

            if (el.TryGetProperty("comment_rendering_instance", out var cri) && cri.ValueKind == JsonValueKind.Object
                && cri.TryGetProperty("comments", out var cm) && cm.ValueKind == JsonValueKind.Object
                && cm.TryGetProperty("total_count", out var ctc) && ctc.TryGetInt64(out var cv))
                comments = Math.Max(comments, cv);

            if (el.TryGetProperty("share_count", out var sc) && sc.ValueKind == JsonValueKind.Object
                && sc.TryGetProperty("count", out var scc) && scc.TryGetInt64(out var sv))
                shares = Math.Max(shares, sv);

            if (el.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object
                && msg.TryGetProperty("text", out var mt) && mt.ValueKind == JsonValueKind.String)
            {
                var text = (mt.GetString() ?? "").Trim();
                if (text.Length >= 25)
                {
                    var resolvedUrl = url;
                    if (string.IsNullOrWhiteSpace(resolvedUrl) && !string.IsNullOrWhiteSpace(postId) && !string.IsNullOrWhiteSpace(groupUrl))
                        resolvedUrl = $"{groupUrl.TrimEnd('/')}/posts/{postId}/";
                    resolvedUrl ??= groupUrl;

                    var fp = ComputeFingerprint(text);
                    var cand = new FacebookRawCandidate(
                        fp,
                        postId ?? fp[..16],
                        resolvedUrl,
                        text,
                        author ?? "",
                        groupName,
                        time,
                        likes,
                        comments,
                        shares,
                        images ?? []);

                    sink[fp] = sink.TryGetValue(fp, out var existing) ? MergeCandidate(existing, cand) : cand;
                }
            }

            foreach (var prop in el.EnumerateObject())
            {
                WalkGraphQlNode(prop.Value, groupUrl, groupName, sink, url, postId, author, time, likes, comments, shares, images);
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                WalkGraphQlNode(item, groupUrl, groupName, sink, inheritedUrl, inheritedPostId, inheritedAuthor, inheritedTime, inheritedLikes, inheritedComments, inheritedShares, inheritedImages);
            }
        }
    }

    private static string GetCanonicalImageKey(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            var fileName = Path.GetFileName(parsed.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(fileName) && fileName.Contains('.'))
                return fileName.ToLowerInvariant();
            return (parsed.Host + parsed.AbsolutePath).ToLowerInvariant();
        }
        return uri.ToLowerInvariant();
    }

    private static List<string> ExtractAttachmentImages(JsonElement root)
    {
        var list = new List<string>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Collect(JsonElement node, int depth)
        {
            if (depth > 10 || list.Count >= 10) return;
            if (node.ValueKind == JsonValueKind.Object)
            {
                // Mỗi node media chỉ lấy 1 ảnh đại diện tốt nhất (ưu tiên photo_image -> viewer_image -> image)
                foreach (var imgKey in new[] { "photo_image", "viewer_image", "image", "flexible_height_share_image" })
                {
                    if (node.TryGetProperty(imgKey, out var imgObj) && imgObj.ValueKind == JsonValueKind.Object
                        && imgObj.TryGetProperty("uri", out var uriEl) && uriEl.ValueKind == JsonValueKind.String)
                    {
                        var uri = (uriEl.GetString() ?? "").Trim();
                        var width = imgObj.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var w) ? w : 400;
                        if (width >= 180
                            && uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                            && (uri.Contains("fbcdn.net", StringComparison.OrdinalIgnoreCase) || uri.Contains("scontent", StringComparison.OrdinalIgnoreCase))
                            && !uri.Contains("emoji.php", StringComparison.OrdinalIgnoreCase)
                            && !uri.Contains("rsrc.php", StringComparison.OrdinalIgnoreCase))
                        {
                            var canonicalKey = GetCanonicalImageKey(uri);
                            if (seenKeys.Add(canonicalKey))
                            {
                                list.Add(uri);
                            }
                            break;
                        }
                    }
                }

                foreach (var prop in node.EnumerateObject())
                {
                    if (prop.Name is "attachments" or "styles" or "attachment" or "media" or "all_subattachments" or "subattachments" or "nodes" or "target")
                    {
                        Collect(prop.Value, depth + 1);
                    }
                }
            }
            else if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray())
                {
                    Collect(item, depth + 1);
                    if (list.Count >= 10) return;
                }
            }
        }

        Collect(root, 0);
        return list;
    }

    private static string StripQuery(string url)
    {
        var idx = url.IndexOf('?');
        return idx > 0 ? url[..idx] : url;
    }

    private static string ComputeFingerprint(string text)
    {
        var norm = RealEstateTextExtractor.Normalize(text);
        norm = Regex.Replace(norm, @"\s+", " ").Trim();
        var sample = norm.Length > 180 ? norm[..180] : norm;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sample)))[..24];
    }

    private static (FacebookPostItem? Clean, FacebookPostItem? Noise) BuildValidatedPost(FacebookRawCandidate c, FacebookCrawlRunState state)
    {
        // 0. Chặn bài ghim cũ từ 2024/2025 (> 180 ngày) trong Group Facebook để đảm bảo kết quả luôn Mới nhất
        if (c.CreationTime > 1_500_000_000)
        {
            var postUtc = DateTimeOffset.FromUnixTimeSeconds(c.CreationTime).UtcDateTime;
            if (postUtc < DateTime.UtcNow.AddDays(-180))
                return (null, null);
        }

        var cleanText = RealEstateTextExtractor.CleanIcons(c.Text);
        if (string.IsNullOrWhiteSpace(cleanText) || cleanText.Length < 20)
            return (null, null);

        var normText = RealEstateTextExtractor.Normalize(cleanText);
        var proseOnly = Regex.Replace(normText, @"#\S+", " ");
        var deobfuscated = Regex.Replace(proseOnly, @"(?<=[a-z])[._\-]+(?=[a-z])", "");

        if (NewsCrimePattern.IsMatch(proseOnly) || NewsCrimePattern.IsMatch(deobfuscated))
            return (null, null);
        if (IrrelevantPattern.IsMatch(proseOnly))
            return (null, null);

        var extracted = RealEstateTextExtractor.Extract(cleanText, SupportedProvinces, Array.Empty<WardCandidate>());
        var (exactPrice, priceMin, priceMax) = RealEstateTextExtractor.ExtractPriceInfo(cleanText);
        var hasPrice = exactPrice.HasValue || (priceMin.HasValue && priceMax.HasValue);

        // Xác định tỉnh: ưu tiên nội dung bài viết, chỉ dùng tên Group làm ngữ cảnh bổ sung nếu bài không nhắc tỉnh khác
        var province = extracted.Province;
        var normGroup = RealEstateTextExtractor.Normalize(c.GroupName);
        if (string.IsNullOrWhiteSpace(province))
        {
            if (OtherProvincePattern.IsMatch(proseOnly)) return (null, null);
            if (NgheAnCuePattern.IsMatch(proseOnly) && !HaTinhCuePattern.IsMatch(proseOnly))
                province = "Nghệ An";
            else if (HaTinhCuePattern.IsMatch(proseOnly) && !NgheAnCuePattern.IsMatch(proseOnly))
                province = "Hà Tĩnh";
            else if (state.TargetRegion == "Hà Tĩnh" && HaTinhCuePattern.IsMatch(normGroup) && !NgheAnCuePattern.IsMatch(proseOnly))
                province = "Hà Tĩnh";
            else if (state.TargetRegion == "Nghệ An" && NgheAnCuePattern.IsMatch(normGroup) && !HaTinhCuePattern.IsMatch(proseOnly))
                province = "Nghệ An";
        }

        if (!string.Equals(province, state.TargetRegion, StringComparison.OrdinalIgnoreCase))
            return (null, null);

        var intentNorm = RealEstateTextExtractor.Normalize(state.RawIntentKeyword);
        var isRent = Regex.IsMatch(intentNorm, @"\bthue\b");
        var resolvedType = extracted.Type;
        var isBuyDemand = BuyerDemandPattern.IsMatch(proseOnly) || SalerDealMatcher.IsGenuineBuyerDemand(null, cleanText);
        var isRentDemand = Regex.IsMatch(proseOnly, @"\b(can thue|tim thue|muon thue|khach can thue|khach tim thue|can tim phong|can tim nha thue|can tim mat bang)\b");
        var isAnyDemand = isBuyDemand || isRentDemand;

        var address = RealEstateTextExtractor.ExtractAddress(cleanText);
        var phone = RealEstateTextExtractor.ExtractPhonesDisplay(cleanText);
        var hasPhone = !string.IsNullOrWhiteSpace(phone) && phone != "—";
        var hasArea = extracted.Area.HasValue && extracted.Area.Value > 0;
        var hasSpecificAddress = address != "—" && !Regex.IsMatch(address, @"^(TP Vinh|TP Hà Tĩnh|Nghệ An|Hà Tĩnh)$", RegexOptions.IgnoreCase);
        var priceDisplay = FormatPriceDisplay(exactPrice, priceMin, priceMax);
        var priceSource = hasPrice ? "Từ bài viết Facebook" : "";
        string? postedAtIso = c.CreationTime > 1_500_000_000
            ? DateTimeOffset.FromUnixTimeSeconds(c.CreationTime).UtcDateTime.ToString("O")
            : null;

        FacebookPostItem MakeItem(string label, bool isNoise, string? reason) =>
            new(
                Id: c.PostId,
                PostUrl: c.PostUrl,
                Text: cleanText,
                AuthorName: c.AuthorName,
                GroupName: c.GroupName,
                PostedAt: postedAtIso,
                Likes: c.Likes,
                CommentCount: c.CommentCount,
                ShareCount: c.ShareCount,
                LoaiBds: resolvedType,
                PriceDisplay: priceDisplay,
                PriceSource: priceSource,
                ExactPrice: exactPrice,
                PriceMin: priceMin,
                PriceMax: priceMax,
                Area: extracted.Area,
                Address: address,
                Province: province,
                Phone: phone,
                Images: c.Images,
                ContentLabel: label,
                IsNoise: isNoise,
                NoiseReason: reason);

        if (StoryWarningCommentaryPattern.IsMatch(proseOnly) || StoryWarningCommentaryPattern.IsMatch(deobfuscated) || DiscussionQuestionPattern.IsMatch(proseOnly))
            return (null, MakeItem("NOISE", true, "Bài thảo luận / hỏi đáp / chia sẻ thị trường"));

        if (state.DemandOnly)
        {
            if (isRent)
            {
                if (SaleInRentModePattern.IsMatch(proseOnly) || !isRentDemand)
                    return (null, MakeItem(isAnyDemand ? "DEMAND" : "OFFER", true, "Tin rao bán / cho thuê (khác nhu cầu cần thuê)"));
            }
            else
            {
                if (!isBuyDemand || Regex.IsMatch(proseOnly, @"\b(chinh chu ban|can ban gap|ban nhanh lo|gia cong khai)\b"))
                    return (null, MakeItem("OFFER", true, "Tin chào bán (khác chiều Cần mua)"));
            }

            if (string.IsNullOrWhiteSpace(resolvedType))
            {
                if (Regex.IsMatch(proseOnly, @"\b(can ho|chung cu)\b")) resolvedType = "Căn hộ chung cư";
                else if (Regex.IsMatch(proseOnly, @"\b(biet thu)\b")) resolvedType = "Biệt thự";
                else if (Regex.IsMatch(proseOnly, @"\b(mat bang|kiot|cua hang)\b")) resolvedType = "Mặt bằng kinh doanh";
                else if (Regex.IsMatch(proseOnly, @"\b(nha)\b") && !Regex.IsMatch(proseOnly, @"\b(nha dat)\b")) resolvedType = "Nhà ở";
                else if (Regex.IsMatch(proseOnly, @"\b(dat|lo|nen|nha dat|bds|bat dong san)\b")) resolvedType = "Đất nền";
                else return (null, MakeItem("DEMAND", true, "Chưa rõ loại hình BĐS cần mua"));
            }
        }
        else if (isRent)
        {
            if (SaleInRentModePattern.IsMatch(proseOnly))
                return (null, MakeItem(isAnyDemand ? "DEMAND" : "OFFER", true, "Tin mua bán trong chế độ tìm thuê"));
            if (!RentActionPattern.IsMatch(proseOnly))
                return (null, MakeItem(isAnyDemand ? "DEMAND" : "NOISE", true, "Chưa rõ tín hiệu cho thuê"));
            if (intentNorm == "thue dat" && RentDormOnlyPattern.IsMatch(proseOnly))
                return (null, MakeItem("OFFER", true, "Tin phòng trọ (đang lọc thuê đất)"));
        }
        else
        {
            if (RentDormOnlyPattern.IsMatch(proseOnly) && !Regex.IsMatch(proseOnly, @"\b(ban day tro|ban nha tro)\b"))
                return (null, MakeItem("NOISE", true, "Tin phòng trọ / nhà trọ cho thuê"));
            if (Regex.IsMatch(proseOnly, @"\b(cho thue|can thue|tim thue)\b") && !ExplicitSalePattern.IsMatch(proseOnly))
                return (null, MakeItem(isRentDemand ? "DEMAND" : "NOISE", true, "Tin cho thuê / cần thuê"));
            if (isBuyDemand && !ExplicitSalePattern.IsMatch(proseOnly))
                return (null, MakeItem("DEMAND", true, "Tin Cần mua (khác chiều Bán — bật Hiện nhiễu để xem)"));
            if (string.IsNullOrWhiteSpace(resolvedType))
                return (null, MakeItem(isAnyDemand ? "DEMAND" : "NOISE", true, "Chưa bóc được loại hình BĐS"));

            var typeNorm = RealEstateTextExtractor.Normalize(resolvedType);
            if (intentNorm == "mua ban nha" && typeNorm == "dat nen")
                return (null, MakeItem("OFFER", true, "Tin Đất nền (đang lọc Mua bán nhà)"));
            if (intentNorm == "mua ban dat" && typeNorm != "dat nen")
                return (null, MakeItem("OFFER", true, $"Tin {resolvedType} (đang lọc Mua bán đất)"));
        }

        if (state.RequirePrice && !hasPrice)
            return (null, MakeItem(state.DemandOnly || isAnyDemand ? "DEMAND" : "OFFER", true, "Chưa có mức giá rõ ràng trong bài"));

        if (state.DemandOnly)
        {
            if (!hasPrice && !hasArea && !hasSpecificAddress && !hasPhone)
                return (null, MakeItem("DEMAND", true, "Thiếu thông tin giá, diện tích, địa chỉ và SĐT"));
        }
        else
        {
            if (!hasArea && !hasSpecificAddress && !hasPhone)
                return (null, MakeItem("NOISE", true, "Thiếu diện tích, địa chỉ cụ thể và SĐT"));

            if (!isRent)
            {
                var hasListingCue = ExplicitSalePattern.IsMatch(proseOnly)
                    || Regex.IsMatch(proseOnly, @"\b(so do|so hong|bia hong|chinh chu|gia chi|gia cong khai|lien he|lh\b|dien tich|mat tien|duong rong)\b");
                if (!hasListingCue && !(hasArea && hasSpecificAddress))
                    return (null, MakeItem("NOISE", true, "Nghi bài chia sẻ / chưa rõ tin rao bán"));
            }
        }

        return (MakeItem(state.DemandOnly ? "DEMAND" : "OFFER", false, null), null);
    }

    private static string FormatPriceDisplay(decimal? exact, decimal? min, decimal? max)
    {
        static string Fmt(decimal vnd)
        {
            if (vnd >= 1_000_000_000m)
            {
                var ty = Math.Floor(vnd / 1_000_000_000m);
                var tr = Math.Round((vnd - ty * 1_000_000_000m) / 1_000_000m, 0);
                return tr > 0 ? $"{ty:0} tỷ {tr:000}" : $"{ty:0} tỷ";
            }
            if (vnd >= 1_000_000m)
                return $"{Math.Round(vnd / 1_000_000m, 1):0.#} triệu";
            return $"{vnd:N0} đ";
        }

        if (exact.HasValue && exact.Value > 0) return Fmt(exact.Value);
        if (min.HasValue && max.HasValue && max.Value > 0)
            return min.Value == max.Value ? Fmt(min.Value) : $"{Fmt(min.Value)} - {Fmt(max.Value)}";
        return "—";
    }

    public void Dispose()
    {
        foreach (var kv in _runs)
        {
            try { kv.Value.Cts.Cancel(); } catch { }
            kv.Value.Cts.Dispose();
        }
        _runs.Clear();
    }
}
