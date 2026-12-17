using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.Email;

namespace NhaTot.Web.Services.Crawler;

public sealed class FacebookCommentScannerService(
    NhaTotDbContext db,
    SubscriptionService subscription,
    ISmtpEmailTransport emailTransport,
    ISmtpRuntimeConfigStore runtimeSmtpConfig,
    IOptions<SmtpOptions> smtpSettings,
    IDataProtectionProvider dataProtection,
    IConfiguration configuration,
    IHostEnvironment? hostEnvironment,
    ILogger<FacebookCommentScannerService> logger) : ISaleRadarService
{
    private const string ApiKeyPurpose = "NhaTot.SaleRadar.ExtensionApiKey.v1";

    public static readonly string FacebookRecentPostsFilter = Uri.EscapeDataString(
        Convert.ToBase64String(Encoding.UTF8.GetBytes(
            "{\"rp_chrono_sort:0\":\"{\\\"name\\\":\\\"chronosort\\\",\\\"args\\\":\\\"\\\"}\",\"recent_posts:0\":\"{\\\"name\\\":\\\"recent_posts\\\",\\\"args\\\":\\\"\\\"}\"}")));

    /// <summary>Bảo đảm mọi URL Facebook (nhóm, tìm kiếm nhóm, tìm kiếm toàn cục) luôn ép chế độ sắp xếp bài viết mới nhất.</summary>
    public static string EnsureNewestFacebookUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return string.Empty;

        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || !uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var path = uri.AbsolutePath;
        if (path.Contains("/posts/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/permalink/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/videos/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/reel/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/photo", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("story_fbid", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("pfbid", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var isSearchTop = string.Equals(path, "/search/top", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, "/search/top/", StringComparison.OrdinalIgnoreCase);
        var isSearchPosts = string.Equals(path, "/search/posts", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, "/search/posts/", StringComparison.OrdinalIgnoreCase);
        var isGroup = path.Contains("/groups/", StringComparison.OrdinalIgnoreCase);
        var isGroupSearch = isGroup && (path.EndsWith("/search", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/search/", StringComparison.OrdinalIgnoreCase));

        if (!isSearchTop && !isSearchPosts && !isGroup)
            return trimmed;

        string targetKey;
        string targetVal;
        string basePart;

        if (isSearchTop || isSearchPosts || isGroupSearch)
        {
            targetKey = "filters";
            targetVal = FacebookRecentPostsFilter;
            basePart = isSearchTop
                ? $"{uri.Scheme}://{uri.Authority}/search/posts"
                : uri.GetLeftPart(UriPartial.Path);
        }
        else
        {
            targetKey = "sorting_setting";
            targetVal = "CHRONOLOGICAL";
            basePart = uri.GetLeftPart(UriPartial.Path);
        }

        var pairs = new List<(string Key, string RawPart)>();
        var rawQuery = uri.Query.TrimStart('?');
        var replaced = false;

        if (!string.IsNullOrEmpty(rawQuery))
        {
            foreach (var part in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eqIdx = part.IndexOf('=');
                var key = eqIdx >= 0 ? part[..eqIdx] : part;
                if (string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase))
                {
                    if (!replaced)
                    {
                        pairs.Add((targetKey, $"{targetKey}={targetVal}"));
                        replaced = true;
                    }
                }
                else
                {
                    pairs.Add((key, part));
                }
            }
        }

        if (!replaced)
        {
            pairs.Add((targetKey, $"{targetKey}={targetVal}"));
        }

        return $"{basePart}?{string.Join("&", pairs.Select(p => p.RawPart))}";
    }

    private static readonly Regex PhoneRegex = new(
        @"(?:\+?84|0)(?:3|5|7|8|9)[0-9\.\-\s]{7,10}[0-9]",
        RegexOptions.Compiled);

    private static readonly Regex FacebookUidRegex = new(
        @"(?:profile\.php\?id=(\d{6,})|facebook\.com/([A-Za-z0-9\.]{3,60}))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] StrongIntentPhrases =
    [
        "xin gia", "bao nhieu", "gia sao", "gia the nao", "ib gia", "inbox", "ib em", "ib minh",
        "xin vi tri", "gui vi tri", "cho xin dia chi", "o dau vay", "o dau a", "quan tam",
        "tu van", "chi tiet", "so do", "phap ly", "gui thong tin", "con khong", "con ko",
        "dat coc", "xem dat", "xem nha", "add zalo", "zalo minh", "lien he", "goi cho"
    ];

    private static readonly string[] WeakIntentTokens =
    [
        "ib", "gia", "qt", "cham", "lh", "zalo", "check ib", "check tin nhan"
    ];

    private static readonly string[] RealEstateKeywords =
    [
        "dat", "lo", "nen", "nha", "can ho", "chung cu", "mat tien", "huong", "dien tich",
        "m2", "ty", "trieu", "phong ngu", "tho cu"
    ];

    private static readonly string[] SpamBrokerPhrases =
    [
        "ban ke", "ke bai", "minh cung co lo", "ben em cung co", "tuyen ctv",
        "tuyen cong tac vien", "vay von", "sim so dep", "cho vay tien", "ban sim",
        "nguon f0", "em co vai lo", "co vai lo", "co lo dat", "em co lo",
        "ben em co", "chinh chu ban", "gui ban", "lo 1 :", "lo 2 :",
        "ban nhanh", "ban gap", "gia f0", "hang f0"
    ];

    private static readonly Regex BareTimestampNameRegex = new(
        @"^\d+\s*(?:s|m|h|d|w|y|giay|phut|gio|ngay|tuan|nam)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static (bool IsLead, double ScorePercent, string Reasons, string? Phone) EvaluateCommentIntent(
        string? commenterName,
        string? commentText,
        string? pageOrAuthorName = null)
    {
        if (string.IsNullOrWhiteSpace(commentText))
        {
            return (false, 0, "Nội dung bình luận trống.", null);
        }

        if (!string.IsNullOrWhiteSpace(commenterName) && BareTimestampNameRegex.IsMatch(NormalizeAscii(commenterName)))
        {
            return (false, 0, "Tên người bình luận chỉ là nhãn thời gian không hợp lệ.", null);
        }

        if (!string.IsNullOrWhiteSpace(commenterName)
            && !string.IsNullOrWhiteSpace(pageOrAuthorName)
            && string.Equals(commenterName.Trim(), pageOrAuthorName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return (false, 0, "Chính chủ trang phản hồi bình luận.", null);
        }

        var raw = commentText.Trim();
        var compact = NormalizeAscii(raw);
        if (compact == "." || compact == "..")
        {
            return (true, 60, "Thả chấm (.) quan tâm bài đăng", null);
        }

        var phone = ExtractPhone(raw);
        foreach (var spam in SpamBrokerPhrases)
        {
            if (compact.Contains(spam, StringComparison.Ordinal))
            {
                return (false, 10, "Nghi môi giới/spam bình luận ké", phone);
            }
        }

        double score = 0;
        var reasons = new List<string>();

        if (!string.IsNullOrEmpty(phone))
        {
            score += 50;
            reasons.Add("Để lại SĐT/Zalo");
        }

        if (StrongIntentPhrases.Any(p => compact.Contains(p, StringComparison.Ordinal)))
        {
            score += 55;
            reasons.Add("Hỏi giá / vị trí / tư vấn");
        }
        else if (ContainsToken(compact, WeakIntentTokens))
        {
            score += 40;
            reasons.Add("Từ khóa quan tâm (ib/zalo/giá/chấm)");
        }

        if (compact.Contains("?"))
        {
            score += 18;
            reasons.Add("Đặt câu hỏi về BĐS");
        }

        if (RealEstateKeywords.Any(k => compact.Contains(k, StringComparison.Ordinal)))
        {
            score += 20;
            reasons.Add("Nhắc thông số bất động sản");
        }

        score = Math.Clamp(score, 0, 100);
        var isLead = score >= 55 || (!string.IsNullOrEmpty(phone) && score >= 45);
        return (isLead, score, reasons.Count > 0 ? string.Join(", ", reasons) : "Bình luận thông thường", phone);
    }

    public static string ComputeCommentDedupeHash(
        long ownerUserId,
        string postUrl,
        string? commenterUid,
        string commenterName)
    {
        var canonicalPost = CrawlImportService.CanonicalUrl(postUrl);
        var identity = !string.IsNullOrWhiteSpace(commenterUid)
            ? commenterUid.Trim().ToLowerInvariant()
            : NormalizeAscii(commenterName);
        var payload = $"{ownerUserId}|{canonicalPost}|{identity}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public async Task<SaleRadarScanResult> ScanChannelAsync(
        long channelId,
        string triggerType = "MANUAL",
        CancellationToken ct = default)
    {
        var channel = await db.SaleWatchChannels
            .Include(c => c.OwnerUserNavigation)
            .FirstOrDefaultAsync(c => c.Id == channelId, ct);
        if (channel == null)
        {
            return new SaleRadarScanResult(false, "NOT_FOUND", 0, 0, 0, 0, 0, "Không tìm thấy kênh theo dõi.");
        }

        var isAdmin = channel.OwnerUserNavigation?.VaiTro == 4;
        var isPaidListingScan = string.Equals(triggerType, "PAID_LISTING_SCAN", StringComparison.OrdinalIgnoreCase);
        var quota = await subscription.CheckRadarQuotaAsync(channel.OwnerUserId);
        if (!isAdmin && !isPaidListingScan && !quota.Allowed)
        {
            channel.LastStatus = "QUOTA_REACHED";
            channel.LastSummary = quota.BlockReason;
            await db.SaveChangesAsync(ct);
            return new SaleRadarScanResult(false, "QUOTA_REACHED", 0, 0, 0, 0, 0, quota.BlockReason ?? "Đã hết hạn mức tháng.");
        }

        var remainingLeads = (isAdmin || isPaidListingScan) ? int.MaxValue : quota.RemainingLeads;
        var maxPosts = Math.Clamp(channel.MaxPostsPerScan, 3, 30);
        var skipComments = string.Equals(channel.WatchMode, "POSTS", StringComparison.OrdinalIgnoreCase);
        var captureDemandPosts = !string.Equals(channel.WatchMode, "COMMENTS", StringComparison.OrdinalIgnoreCase);
        var headless = configuration.GetValue<bool?>("MultiSourceCrawler:Headless") ?? true;

        var discoveredPosts = new List<(string PostUrl, string PostTitle, string? AuthorName, DateTime? PostedAtUtc, List<ExtensionCapturedCommentDto> Comments)>();
        var rawTargetsSnapshot = new List<FeedPostTarget>();
        var scanStatus = "COMPLETED";
        string? stopMsg = null;

        try
        {
            using var playwright = await Playwright.CreateAsync();
            var profileDir = ResolveAppDataPath("FbPlaywrightProfile");
            Directory.CreateDirectory(profileDir);

            IBrowserContext? context = null;
            foreach (var ch in new string?[] { "chrome", "msedge", null })
            {
                try
                {
                    context = await playwright.Chromium.LaunchPersistentContextAsync(profileDir, new BrowserTypeLaunchPersistentContextOptions
                    {
                        Channel = ch,
                        Headless = headless,
                        ViewportSize = new ViewportSize { Width = 1366, Height = 768 },
                        Locale = "vi-VN",
                        TimezoneId = "Asia/Ho_Chi_Minh",
                        Args = ["--disable-blink-features=AutomationControlled", "--disable-notifications", "--no-sandbox"]
                    });
                    break;
                }
                catch
                {
                    // thử channel tiếp theo
                }
            }

            if (context == null)
            {
                throw new InvalidOperationException("Không khởi tạo được trình duyệt Playwright.");
            }

            await using (context)
            {
                await LoadFacebookCookiesAsync(context);
                var existingCookies = await context.CookiesAsync("https://www.facebook.com");
                if (!existingCookies.Any(c => string.Equals(c.Name, "c_user", StringComparison.OrdinalIgnoreCase)))
                {
                    scanStatus = "LOGIN_REQUIRED";
                    stopMsg = "Chưa có phiên đăng nhập Facebook (thiếu cookie c_user). Hãy đăng nhập trong Admin SocialBot hoặc dùng Chrome Extension.";
                }
                else
                {
                    var page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync();
                    await page.RouteAsync("**/*", async route =>
                    {
                        var rType = route.Request.ResourceType;
                        if (rType is "image" or "media" or "font")
                        {
                            await route.AbortAsync();
                        }
                        else
                        {
                            await route.ContinueAsync();
                        }
                    });

                    var targetUrl = EnsureNewestFacebookUrl(channel.ChannelUrl);
                    var isDirectPermalink = targetUrl.Contains("/posts/", StringComparison.OrdinalIgnoreCase)
                        || targetUrl.Contains("/permalink/", StringComparison.OrdinalIgnoreCase)
                        || targetUrl.Contains("story_fbid", StringComparison.OrdinalIgnoreCase)
                        || targetUrl.Contains("pfbid", StringComparison.OrdinalIgnoreCase);

                    var rawTargets = new List<FeedPostTarget>();
                    var byUrl = new Dictionary<string, FeedPostTarget>(StringComparer.OrdinalIgnoreCase);
                    var feedSyncLock = new object();
                    EventHandler<IResponse>? onFeedGraphQl = null;

                    if (!isDirectPermalink)
                    {
                        onFeedGraphQl = async (_, resp) =>
                        {
                            try
                            {
                                if (!resp.Url.Contains("/api/graphql", StringComparison.OrdinalIgnoreCase) || resp.Status != 200)
                                    return;
                                var payload = await resp.TextAsync();
                                ExtractFacebookPostTargetsFromJson(payload, rawTargets, byUrl, feedSyncLock);
                            }
                            catch { }
                        };
                        page.Response += onFeedGraphQl;
                    }

                    await page.GotoAsync(targetUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45_000 });
                    await page.WaitForTimeoutAsync(Random.Shared.Next(1800, 2800));

                    var title = await page.TitleAsync();
                    if (page.Url.Contains("/login", StringComparison.OrdinalIgnoreCase)
                        || page.Url.Contains("/checkpoint", StringComparison.OrdinalIgnoreCase))
                    {
                        if (onFeedGraphQl != null) page.Response -= onFeedGraphQl;
                        scanStatus = "CHECKPOINT";
                        stopMsg = "Facebook yêu cầu xác minh/đăng nhập lại. Nên chuyển sang dùng Chrome Extension trên trình duyệt thật.";
                    }
                    else
                    {
                        List<FeedPostTarget> postTargets;
                        if (isDirectPermalink)
                        {
                            var singleTarget = new FeedPostTarget { Url = targetUrl, Title = channel.ChannelName };
                            rawTargetsSnapshot.Add(singleTarget);
                            postTargets = skipComments ? new List<FeedPostTarget>() : [singleTarget];
                        }
                        else
                        {
                            try
                            {
                                await page.WaitForSelectorAsync("div[role=\"article\"]", new PageWaitForSelectorOptions { Timeout = 6000 });
                            }
                            catch { }

                            var groupResorted = await TrySelectNewestGroupSortAsync(page, ct);
                            if (groupResorted)
                            {
                                lock (feedSyncLock)
                                {
                                    rawTargets.Clear();
                                    byUrl.Clear();
                                }
                            }

                            var desiredPool = Math.Min(Math.Max(maxPosts * 2, 24), 60);
                            var maxFeedScrolls = Math.Clamp((maxPosts / 2) + 5, 8, 18);
                            var staleScrolls = 0;
                            for (var s = 0; s < maxFeedScrolls && !ct.IsCancellationRequested; s++)
                            {
                                int beforeCount;
                                lock (feedSyncLock) { beforeCount = rawTargets.Count; }
                                if (beforeCount >= desiredPool) break;

                                await page.EvaluateAsync("window.scrollBy(0, 1500)");
                                await page.WaitForTimeoutAsync(Random.Shared.Next(1100, 1700));

                                int afterCount;
                                lock (feedSyncLock) { afterCount = rawTargets.Count; }
                                if (afterCount >= desiredPool) break;

                                if (afterCount == beforeCount)
                                {
                                    staleScrolls++;
                                    if (staleScrolls >= 3 && s >= 4) break;
                                }
                                else
                                {
                                    staleScrolls = 0;
                                }
                            }

                            try
                            {
                                var ssrBlocks = await page.EvaluateAsync<string[]>(@"() =>
                                    Array.from(document.querySelectorAll('script[type=""application/json""]'))
                                        .map(s => s.textContent || '')
                                        .filter(t => t.includes('permalink_url') || t.includes('comet_sections'))");
                                if (ssrBlocks != null)
                                {
                                    foreach (var block in ssrBlocks)
                                    {
                                        ExtractFacebookPostTargetsFromJson(block, rawTargets, byUrl, feedSyncLock);
                                    }
                                }
                            }
                            catch { }

                            var postLinksJson = await page.EvaluateAsync<JsonElement>(@"(limit) => {
                                const out = [];
                                const seen = new Set();
                                const arts = Array.from(document.querySelectorAll('div[role=""article""]'));
                                for (const art of arts) {
                                    const a = art.querySelector('a[href*=""/posts/""], a[href*=""/permalink/""], a[href*=""story_fbid""], a[href*=""pfbid""], a[href*=""multi_permalinks""], a[href*=""/videos/""]');
                                    if (!a || !a.href) continue;
                                    const href = a.href.split('?__cft__')[0].split('&__cft__')[0];
                                    if (seen.has(href)) continue;
                                    seen.add(href);
                                    const abbrEl = art.querySelector('abbr');
                                    const timeText = (a.innerText || a.getAttribute('aria-label') || abbrEl?.innerText || abbrEl?.getAttribute('aria-label') || '').trim().split('\n')[0].trim();
                                    const fullMsg = (art.querySelector('div[data-ad-preview=""message""]')?.innerText || art.innerText || '').trim();
                                    const authorEl = art.querySelector('h2 a, h3 a, h4 a, strong a');
                                    const authorName = (authorEl?.innerText || '').trim();
                                    const authorUrl = authorEl?.href ? authorEl.href.split('?__cft__')[0].split('&__cft__')[0] : '';
                                    const cmtMatch = (art.innerText || '').match(/(\d+)\s*(?:bình luận|comments?)/i);
                                    const commentCount = cmtMatch ? parseInt(cmtMatch[1], 10) || 0 : 0;
                                    out.push({ url: href, title: fullMsg.split('\n')[0].slice(0, 300), fullMessage: fullMsg.slice(0, 2500), authorName, authorUrl, timeText, commentCount });
                                    if (out.length >= limit) break;
                                }
                                return out;
                            }", Math.Max(maxPosts * 3, 45));

                            if (onFeedGraphQl != null) page.Response -= onFeedGraphQl;

                            var scanRefUtc = DateTime.UtcNow;
                            foreach (var el in postLinksJson.EnumerateArray())
                            {
                                var u = el.TryGetProperty("url", out var uProp) ? uProp.GetString() : null;
                                var t = el.TryGetProperty("title", out var tProp) ? tProp.GetString() : null;
                                var fm = el.TryGetProperty("fullMessage", out var fmProp) ? fmProp.GetString() : null;
                                var an = el.TryGetProperty("authorName", out var anProp) ? anProp.GetString() : null;
                                var au = el.TryGetProperty("authorUrl", out var auProp) ? auProp.GetString() : null;
                                var tt = el.TryGetProperty("timeText", out var ttProp) ? ttProp.GetString() : null;
                                var cc = el.TryGetProperty("commentCount", out var ccProp) && ccProp.TryGetInt32(out var ccVal) ? ccVal : 0;
                                if (string.IsNullOrWhiteSpace(u)) continue;
                                var canon = CrawlImportService.CanonicalUrl(u);
                                if (string.IsNullOrWhiteSpace(canon)) continue;
                                var parsedTs = ParseSocialTimestampUtc(tt, scanRefUtc);
                                lock (feedSyncLock)
                                {
                                    if (byUrl.TryGetValue(canon, out var existing))
                                    {
                                        if (!string.IsNullOrWhiteSpace(fm) && fm.Length > existing.FullMessage.Length)
                                        {
                                            existing.FullMessage = fm;
                                            if (!string.IsNullOrWhiteSpace(t) && existing.Title == "Bài viết Facebook")
                                                existing.Title = t;
                                        }
                                        if (string.IsNullOrWhiteSpace(existing.AuthorName) && !string.IsNullOrWhiteSpace(an))
                                            existing.AuthorName = an;
                                        if (string.IsNullOrWhiteSpace(existing.AuthorUrl) && !string.IsNullOrWhiteSpace(au))
                                            existing.AuthorUrl = au;
                                        if (!existing.PostedAtUtc.HasValue && parsedTs.HasValue)
                                            existing.PostedAtUtc = parsedTs;
                                        if (cc > existing.CommentCount)
                                            existing.CommentCount = cc;
                                    }
                                    else
                                    {
                                        var item = new FeedPostTarget
                                        {
                                            Url = canon,
                                            Title = string.IsNullOrWhiteSpace(t) ? "Bài viết Facebook" : t,
                                            FullMessage = fm ?? string.Empty,
                                            AuthorName = an,
                                            AuthorUrl = au,
                                            PostedAtUtc = parsedTs,
                                            CommentCount = cc,
                                            DomIdx = rawTargets.Count
                                        };
                                        rawTargets.Add(item);
                                        byUrl[canon] = item;
                                    }
                                }
                            }

                            lock (feedSyncLock)
                            {
                                var freshnessCutoffUtc = scanRefUtc.AddDays(-180);
                                var freshTargets = rawTargets
                                    .Where(x => !x.PostedAtUtc.HasValue || x.PostedAtUtc.Value >= freshnessCutoffUtc)
                                    .ToList();

                                rawTargetsSnapshot = freshTargets
                                    .OrderBy(x => x.PostedAtUtc.HasValue ? 0 : 1)
                                    .ThenByDescending(x => x.PostedAtUtc ?? DateTime.MinValue)
                                    .ThenBy(x => x.DomIdx)
                                    .ToList();

                                postTargets = skipComments
                                    ? new List<FeedPostTarget>()
                                    : freshTargets
                                        .OrderBy(x => x.CommentCount > 0 ? 0 : 1)
                                        .ThenBy(x => x.PostedAtUtc.HasValue ? 0 : 1)
                                        .ThenByDescending(x => x.PostedAtUtc ?? DateTime.MinValue)
                                        .ThenByDescending(x => x.CommentCount)
                                        .ThenBy(x => x.DomIdx)
                                        .Take(maxPosts)
                                        .ToList();
                            }
                        }

                        if (rawTargetsSnapshot.Count == 0)
                        {
                            var bodyCue = await page.EvaluateAsync<string>(@"() => (document.body?.innerText || '').slice(0, 2500)");
                            var normCue = NormalizeAscii(bodyCue);
                            if (normCue.Contains("nhom rieng tu", StringComparison.Ordinal)
                                || normCue.Contains("private group", StringComparison.Ordinal)
                                || normCue.Contains("tham gia nhom", StringComparison.Ordinal)
                                || normCue.Contains("join group", StringComparison.Ordinal))
                            {
                                stopMsg = "Nhóm Facebook là nhóm riêng tư / chưa tham gia nên tài khoản quét chưa đọc được bài viết. Nên dùng Chrome Extension trên tab Chrome đã tham gia nhóm.";
                            }
                            else if (normCue.Contains("noi dung nay hien khong hien thi", StringComparison.Ordinal)
                                || normCue.Contains("content isn't available", StringComparison.Ordinal)
                                || normCue.Contains("dang nhap", StringComparison.Ordinal))
                            {
                                stopMsg = "Facebook hạn chế xem nội dung bằng phiên tự động (yêu cầu tham gia/đăng nhập lại). Khuyên dùng Chrome Extension trên trình duyệt thật.";
                            }
                        }

                        foreach (var target in postTargets)
                        {
                            if (ct.IsCancellationRequested) break;
                            var postGqlComments = new List<ExtensionCapturedCommentDto>();
                            var cmtSyncLock = new object();
                            EventHandler<IResponse> onPostGraphQl = async (_, resp) =>
                            {
                                try
                                {
                                    if (!resp.Url.Contains("/api/graphql", StringComparison.OrdinalIgnoreCase) || resp.Status != 200)
                                        return;
                                    var payload = await resp.TextAsync();
                                    var parsed = ExtractFacebookCommentsFromJson(payload, DateTime.UtcNow);
                                    if (parsed.Count > 0)
                                    {
                                        lock (cmtSyncLock) { postGqlComments.AddRange(parsed); }
                                    }
                                }
                                catch { }
                            };

                            page.Response += onPostGraphQl;
                            try
                            {
                                await page.GotoAsync(target.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 35_000 });
                                await page.WaitForTimeoutAsync(Random.Shared.Next(1500, 2200));

                                await page.EvaluateAsync("window.scrollBy(0, 750)");
                                await page.WaitForTimeoutAsync(600);

                                var expandedCmtPanel = await page.EvaluateAsync<bool>(@"() => {
                                    const pat = /^(?:\d+\s*)?(?:bình luận|comments?)$/i;
                                    const btns = Array.from(document.querySelectorAll('div[role=""button""], span[role=""button""]'));
                                    for (const b of btns.slice(0, 30)) {
                                        const txt = (b.innerText || '').trim().split('\n')[0].trim();
                                        if (pat.test(txt)) {
                                            try { b.click(); return true; } catch {}
                                        }
                                    }
                                    return false;
                                }");
                                if (expandedCmtPanel)
                                {
                                    await page.WaitForTimeoutAsync(900);
                                }

                                await TrySelectNewestCommentsSortAsync(page, ct);

                                await page.EvaluateAsync(@"() => {
                                    const btns = Array.from(document.querySelectorAll('div[role=""button""], span[role=""button""]'));
                                    for (const b of btns.slice(0, 25)) {
                                        const txt = (b.innerText || '').trim();
                                        if (/xem thêm.*(?:bình luận|phản hồi)|view more (?:comments|replies)|bình luận khác/i.test(txt)) {
                                            try { b.click(); } catch {}
                                        }
                                    }
                                }");
                                await page.WaitForTimeoutAsync(1300);

                                var postSsrComments = new List<ExtensionCapturedCommentDto>();
                                try
                                {
                                    var ssrBlocks = await page.EvaluateAsync<string[]>(@"() =>
                                        Array.from(document.querySelectorAll('script[type=""application/json""]'))
                                            .map(s => s.textContent || '')
                                            .filter(t => t.includes('""author""') && (t.includes('""body""') || t.includes('""preferred_body""')))");
                                    if (ssrBlocks != null)
                                    {
                                        var refUtc = DateTime.UtcNow;
                                        foreach (var block in ssrBlocks)
                                        {
                                            postSsrComments.AddRange(ExtractFacebookCommentsFromJson(block, refUtc));
                                        }
                                    }
                                }
                                catch { }

                                var commentsJson = await page.EvaluateAsync<JsonElement>(@"() => {
                                    const out = [];
                                    const seen = new Set();
                                    const tsRegex = /^\d+\s*(?:s|m|h|d|w|y|giây|phút|giờ|ngày|tuần|năm|sec|min|hr|day|wk|yr)s?$/i;
                                    const actionRegex = /^(Follow|Theo dõi|Like|Thích|Reply|Trả lời|Phản hồi|Share|Chia sẻ|Comment|Bình luận)$/i;
                                    const items = Array.from(document.querySelectorAll('div[role=""article""]'));
                                    for (const item of items) {
                                        const rawLinks = Array.from(item.querySelectorAll('a[href*=""facebook.com/""]'))
                                            .map(a => ({ a, txt: (a.innerText || '').trim(), aria: (a.getAttribute('aria-label') || '').trim(), href: a.href || '' }));
                                        const candidateLinks = rawLinks.filter(x => x.txt && !tsRegex.test(x.txt) && !actionRegex.test(x.txt));
                                        const picked = candidateLinks.find(x => !x.href.includes('comment_id=')) || candidateLinks[0];
                                        const name = picked?.txt || '';
                                        const profileUrl = picked?.href ? picked.href.split('?__cft__')[0].split('&__cft__')[0] : '';
                                        const cmtTimeLink = rawLinks.find(x => x.href.includes('comment_id=') && (tsRegex.test(x.txt) || x.txt.length > 0))
                                            || rawLinks.find(x => tsRegex.test(x.txt));
                                        const abbrEl = item.querySelector('abbr');
                                        const timeText = (cmtTimeLink?.txt || cmtTimeLink?.aria || abbrEl?.innerText || abbrEl?.getAttribute('aria-label') || '').trim().split('\n')[0].trim();
                                        const texts = Array.from(item.querySelectorAll('div[dir=""auto""], span[dir=""auto""]'))
                                            .map(x => (x.innerText || '').trim())
                                            .filter(t => t && t !== name && !/^(Thích|Trả lời|Phản hồi|Like|Reply|Share)$/i.test(t));
                                        const body = texts.join(' ').trim();
                                        if (!name || !body || body.length < 1) continue;
                                        const key = name + '|' + body.slice(0, 60);
                                        if (seen.has(key)) continue;
                                        seen.add(key);
                                        out.push({ name: name.slice(0, 180), profileUrl, text: body.slice(0, 1500), timeText });
                                    }
                                    return out;
                                }");

                                var mergedByKey = new Dictionary<string, ExtensionCapturedCommentDto>(StringComparer.Ordinal);
                                void MergeComment(ExtensionCapturedCommentDto dto)
                                {
                                    if (string.IsNullOrWhiteSpace(dto.CommenterName) || string.IsNullOrWhiteSpace(dto.CommentText))
                                        return;
                                    var normBody = NormalizeAscii(dto.CommentText);
                                    if (!string.IsNullOrWhiteSpace(target.FullMessage))
                                    {
                                        var normPostPrefix = NormalizeAscii(target.FullMessage.Length > 120 ? target.FullMessage[..120] : target.FullMessage);
                                        if (normPostPrefix.Length >= 25 && (normBody == normPostPrefix || normBody.StartsWith(normPostPrefix, StringComparison.Ordinal)))
                                            return;
                                    }
                                    var keyPart = !string.IsNullOrWhiteSpace(dto.CommenterUid)
                                        ? dto.CommenterUid.Trim().ToLowerInvariant()
                                        : NormalizeAscii(dto.CommenterName);
                                    var dedupeKey = $"{keyPart}|{normBody}";
                                    if (!mergedByKey.TryGetValue(dedupeKey, out var existingCmt)
                                        || (!existingCmt.CommentedAtUtc.HasValue && dto.CommentedAtUtc.HasValue))
                                    {
                                        mergedByKey[dedupeKey] = dto;
                                    }
                                }

                                List<ExtensionCapturedCommentDto> gqlSnapshot;
                                lock (cmtSyncLock) { gqlSnapshot = [.. postGqlComments]; }
                                foreach (var gc in gqlSnapshot) MergeComment(gc);
                                foreach (var sc in postSsrComments) MergeComment(sc);

                                var cmtRefUtc = DateTime.UtcNow;
                                foreach (var cEl in commentsJson.EnumerateArray())
                                {
                                    var cName = cEl.TryGetProperty("name", out var np) ? np.GetString() : null;
                                    var cProf = cEl.TryGetProperty("profileUrl", out var pp) ? pp.GetString() : null;
                                    var cText = cEl.TryGetProperty("text", out var tp) ? tp.GetString() : null;
                                    var cTimeText = cEl.TryGetProperty("timeText", out var ttp) ? ttp.GetString() : null;
                                    if (!string.IsNullOrWhiteSpace(cName) && !string.IsNullOrWhiteSpace(cText))
                                    {
                                        MergeComment(new ExtensionCapturedCommentDto(
                                            cName,
                                            ExtractUidFromUrl(cProf),
                                            cProf,
                                            cText,
                                            cTimeText,
                                            ParseSocialTimestampUtc(cTimeText, cmtRefUtc)));
                                    }
                                }

                                var mergedList = mergedByKey.Values
                                    .OrderByDescending(c => c.CommentedAtUtc ?? DateTime.MinValue)
                                    .ToList();
                                discoveredPosts.Add((target.Url, target.Title, target.AuthorName ?? channel.ChannelName, target.PostedAtUtc, mergedList));
                            }
                            finally
                            {
                                page.Response -= onPostGraphQl;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Quét comment kênh #{ChannelId} gặp lỗi.", channelId);
            scanStatus = "FAILED";
            stopMsg = ex.Message;
        }

        var (commentsDiscovered, leadsInserted, duplicates, filteredOut, newLeads) = await PersistCapturedCommentsAsync(
            channel.OwnerUserId,
            channel.Id,
            "PLAYWRIGHT",
            discoveredPosts,
            remainingLeads,
            ct);

        var demandPostsDiscovered = 0;
        var demandInserted = 0;
        var demandDuplicates = 0;
        if (captureDemandPosts && rawTargetsSnapshot.Count > 0)
        {
            var demandBaseUtc = DateTime.UtcNow;
            var batchDemandHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var demandIdx = 0;
            foreach (var post in rawTargetsSnapshot)
            {
                var postContent = !string.IsNullOrWhiteSpace(post.FullMessage) ? post.FullMessage : post.Title;
                if (!SalerDealMatcher.IsGenuineBuyerDemand(post.Title, postContent))
                    continue;

                demandPostsDiscovered++;
                var authorDisplay = !string.IsNullOrWhiteSpace(post.AuthorName) ? post.AuthorName.Trim() : channel.ChannelName;
                var hash = ComputeCommentDedupeHash(channel.OwnerUserId, post.Url, "POST_DEMAND", authorDisplay);
                if (!batchDemandHashes.Add(hash))
                {
                    demandDuplicates++;
                    continue;
                }

                var exists = await db.SocialCommentLeads
                    .AsNoTracking()
                    .AnyAsync(x => x.OwnerUserId == channel.OwnerUserId && x.DedupeHash == hash, ct);
                if (exists)
                {
                    demandDuplicates++;
                    continue;
                }

                if (leadsInserted + demandInserted >= remainingLeads)
                    break;

                var createdUtc = post.PostedAtUtc.HasValue
                    ? DateTime.SpecifyKind((post.PostedAtUtc.Value <= demandBaseUtc ? post.PostedAtUtc.Value : demandBaseUtc).AddMilliseconds(-demandIdx), DateTimeKind.Utc)
                    : DateTime.SpecifyKind(demandBaseUtc.AddMilliseconds(-demandIdx), DateTimeKind.Utc);
                demandIdx++;

                var demandLead = new SocialCommentLead
                {
                    ChannelId = channel.Id,
                    OwnerUserId = channel.OwnerUserId,
                    SourcePlatform = "FACEBOOK",
                    CaptureMethod = "CHANNEL_POST",
                    PostUrl = Truncate(post.Url, 1000)!,
                    PostTitle = Truncate(post.Title, 500),
                    CommenterName = Truncate(!string.IsNullOrWhiteSpace(post.AuthorName) ? post.AuthorName.Trim() : "Khách đăng tìm mua", 200)!,
                    CommenterUid = Truncate(ExtractUidFromUrl(post.AuthorUrl), 120),
                    CommenterProfileUrl = Truncate(post.AuthorUrl, 1000),
                    CommentText = Truncate(postContent.Trim(), 2000)!,
                    PhoneNumber = Truncate(ExtractPhone(postContent), 30),
                    IntentScore = 90m,
                    IntentReasons = "Bài đăng tìm mua trong kênh",
                    DedupeHash = hash,
                    Status = "NEW",
                    CreatedAtUtc = createdUtc
                };

                db.SocialCommentLeads.Add(demandLead);
                newLeads.Add(demandLead);
                demandInserted++;
            }
        }

        var totalInserted = leadsInserted + demandInserted;
        var totalDuplicates = duplicates + demandDuplicates;
        var postsReported = discoveredPosts.Count > 0 ? discoveredPosts.Count : rawTargetsSnapshot.Count;

        var summaryMsg = stopMsg ?? (demandPostsDiscovered > 0
            ? $"Quét {postsReported} bài: Phát hiện {commentsDiscovered} comment + {demandPostsDiscovered} bài cần mua = Khách mới {totalInserted} + Trùng {totalDuplicates} + Lọc nhiễu {filteredOut}."
            : $"Quét {postsReported} bài: Phát hiện {commentsDiscovered} comment = Khách mới {totalInserted} + Trùng {totalDuplicates} + Lọc nhiễu {filteredOut}.");
        channel.LastScanAtUtc = DateTime.UtcNow;
        channel.NextScanAtUtc = channel.IntervalMinutes > 0
            ? DateTime.UtcNow.AddMinutes(Math.Max(30, channel.IntervalMinutes))
            : null;
        channel.LastStatus = scanStatus;
        channel.LastSummary = Truncate(summaryMsg, 500);

        if (scanStatus == "COMPLETED" || totalInserted > 0 || commentsDiscovered > 0 || demandPostsDiscovered > 0)
        {
            db.SaleRadarScanLogs.Add(new SaleRadarScanLog
            {
                OwnerUserId = channel.OwnerUserId,
                ChannelId = channel.Id,
                TriggerType = triggerType,
                Status = scanStatus,
                PostsScanned = postsReported,
                CommentsDiscovered = commentsDiscovered + demandPostsDiscovered,
                LeadsInserted = totalInserted,
                DuplicateCount = totalDuplicates,
                FilteredOutCount = filteredOut,
                Summary = Truncate(summaryMsg, 500),
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        if (newLeads.Count > 0)
        {
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = channel.OwnerUserId,
                TieuDe = $"Kênh \"{channel.ChannelName}\" có {newLeads.Count} khách mua mới",
                NoiDung = $"Vừa phát hiện {newLeads.Count} bình luận/nhu cầu mua mới trên kênh theo dõi. Bấm để mở Bàn việc Saler & ghép kèo!",
                LoaiThongBao = "KEO_MATCH",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
        }
        await db.SaveChangesAsync(ct);

        if (channel.NotifyByEmail
            && newLeads.Count > 0
            && channel.OwnerUserNavigation != null
            && channel.OwnerUserNavigation.EmailNotificationsEnabled)
        {
            await TrySendRadarDigestEmailAsync(channel.OwnerUserNavigation, channel.ChannelName, channel.Id, newLeads, ct);
        }

        return new SaleRadarScanResult(
            scanStatus == "COMPLETED",
            scanStatus,
            postsReported,
            commentsDiscovered + demandPostsDiscovered,
            totalInserted,
            totalDuplicates,
            filteredOut,
            summaryMsg);
    }

    public async Task<ExtensionIngestResponse> IngestFromExtensionAsync(
        long userId,
        ExtensionIngestRequest request,
        CancellationToken ct = default)
    {
        var owner = await db.NguoiDungs.AsNoTracking().FirstOrDefaultAsync(u => u.MaNguoiDung == userId, ct);
        var isAdmin = owner?.VaiTro == 4;
        var quota = await subscription.CheckRadarQuotaAsync(userId);
        if (!isAdmin && !quota.Allowed)
        {
            return new ExtensionIngestResponse(
                false,
                quota.BlockReason ?? "Đã chạm trần hạn mức tháng.",
                0, 0, 0, 0, 0,
                quota.Status.RadarScansUsedThisMonth,
                quota.Status.RadarScansLimitPerMonth,
                quota.Status.RadarLeadsUsedThisMonth,
                quota.Status.RadarLeadsLimitPerMonth);
        }

        long? matchedChannelId = null;
        if (!string.IsNullOrWhiteSpace(request.ChannelUrl))
        {
            var canonicalChannel = CrawlImportService.CanonicalUrl(request.ChannelUrl);
            matchedChannelId = await db.SaleWatchChannels
                .AsNoTracking()
                .Where(c => c.OwnerUserId == userId && c.ChannelUrl.Contains(canonicalChannel))
                .Select(c => (long?)c.Id)
                .FirstOrDefaultAsync(ct);
        }

        var ingestRefUtc = DateTime.UtcNow;
        var postsInput = (request.Posts ?? Array.Empty<ExtensionCapturedPostDto>())
            .Where(p => !string.IsNullOrWhiteSpace(p.PostUrl))
            .Select(p => (
                PostUrl: p.PostUrl!.Trim(),
                PostTitle: string.IsNullOrWhiteSpace(p.PostTitle) ? "Bài viết Facebook" : p.PostTitle.Trim(),
                AuthorName: p.AuthorName,
                PostedAtUtc: p.PostedAtUtc ?? ParseSocialTimestampUtc(p.PostedAtText, ingestRefUtc),
                Comments: (p.Comments ?? Array.Empty<ExtensionCapturedCommentDto>()).ToList()))
            .ToList();

        var remainingLeads = isAdmin ? int.MaxValue : quota.RemainingLeads;
        var (commentsDiscovered, leadsInserted, duplicates, filteredOut, newLeads) = await PersistCapturedCommentsAsync(
            userId,
            matchedChannelId,
            "EXTENSION",
            postsInput,
            remainingLeads,
            ct);

        var summary = $"Chrome Extension ({postsInput.Count} bài): {commentsDiscovered} comment = Khách mới {leadsInserted} + Trùng {duplicates} + Lọc nhiễu {filteredOut}.";
        db.SaleRadarScanLogs.Add(new SaleRadarScanLog
        {
            OwnerUserId = userId,
            ChannelId = matchedChannelId,
            TriggerType = "EXTENSION",
            Status = "COMPLETED",
            PostsScanned = postsInput.Count,
            CommentsDiscovered = commentsDiscovered,
            LeadsInserted = leadsInserted,
            DuplicateCount = duplicates,
            FilteredOutCount = filteredOut,
            Summary = Truncate(summary, 500),
            CreatedAtUtc = DateTime.UtcNow
        });
        SaleWatchChannel? matchedChannel = null;
        if (matchedChannelId.HasValue)
        {
            matchedChannel = await db.SaleWatchChannels
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == matchedChannelId.Value, ct);
        }

        if (newLeads.Count > 0)
        {
            var chLabel = matchedChannel?.ChannelName ?? request.ChannelName ?? "Chrome Extension";
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = userId,
                TieuDe = $"Thu thập mới {newLeads.Count} khách từ \"{chLabel}\"",
                NoiDung = $"Đã nạp {newLeads.Count} khách hàng tiềm năng mới vào Bàn việc Saler để tự động ghép kèo.",
                LoaiThongBao = "KEO_MATCH",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
        }
        await db.SaveChangesAsync(ct);

        if (owner != null
            && owner.EmailNotificationsEnabled
            && (matchedChannel?.NotifyByEmail ?? true)
            && newLeads.Count > 0)
        {
            await TrySendRadarDigestEmailAsync(
                owner,
                matchedChannel?.ChannelName ?? request.ChannelName ?? "Chrome Extension",
                matchedChannelId,
                newLeads,
                ct);
        }

        var updatedStatus = await subscription.GetUserPlanStatusAsync(userId);
        return new ExtensionIngestResponse(
            true,
            summary,
            postsInput.Count,
            commentsDiscovered,
            leadsInserted,
            duplicates,
            filteredOut,
            updatedStatus.RadarScansUsedThisMonth,
            updatedStatus.RadarScansLimitPerMonth,
            updatedStatus.RadarLeadsUsedThisMonth,
            updatedStatus.RadarLeadsLimitPerMonth);
    }

    public async Task<(string PlainKey, string Prefix)> CreateOrRotateApiKeyAsync(long userId, CancellationToken ct = default)
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        var plainKey = "ntk_" + Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var hash = Sha256Hex(plainKey);
        var prefix = plainKey[..12] + "...";
        var protector = dataProtection.CreateProtector(ApiKeyPurpose);
        var cipher = protector.Protect(plainKey);

        var existing = await db.UserExtensionApiKeys.FirstOrDefaultAsync(k => k.UserId == userId, ct);
        if (existing == null)
        {
            db.UserExtensionApiKeys.Add(new UserExtensionApiKey
            {
                UserId = userId,
                KeyHash = hash,
                KeyPrefix = prefix,
                KeyCiphertext = cipher,
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            existing.KeyHash = hash;
            existing.KeyPrefix = prefix;
            existing.KeyCiphertext = cipher;
            existing.CreatedAtUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return (plainKey, prefix);
    }

    public async Task<string?> TryGetVisibleApiKeyAsync(long userId, CancellationToken ct = default)
    {
        var row = await db.UserExtensionApiKeys.AsNoTracking().FirstOrDefaultAsync(k => k.UserId == userId, ct);
        if (row == null) return null;
        try
        {
            return dataProtection.CreateProtector(ApiKeyPurpose).Unprotect(row.KeyCiphertext);
        }
        catch
        {
            return null;
        }
    }

    public async Task<long?> AuthenticateExtensionApiKeyAsync(string? rawApiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawApiKey)) return null;
        var hash = Sha256Hex(rawApiKey.Trim());
        var row = await db.UserExtensionApiKeys.FirstOrDefaultAsync(k => k.KeyHash == hash, ct);
        if (row == null) return null;

        row.LastUsedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return row.UserId;
    }

    /// <summary>Sắp xếp các bài và bình luận mới nhất trước và gán CreatedAtUtc giảm dần đơn điệu theo thứ tự lô.</summary>
    public static List<(string PostUrl, string PostTitle, string? AuthorName, ExtensionCapturedCommentDto Comment, DateTime AssignedCreatedAtUtc)>
        OrderCommentsForBatch(
            IEnumerable<(string PostUrl, string PostTitle, string? AuthorName, DateTime? PostedAtUtc, List<ExtensionCapturedCommentDto> Comments)> posts,
            DateTime? batchBaseUtc = null)
    {
        var baseUtc = batchBaseUtc.HasValue
            ? (batchBaseUtc.Value.Kind == DateTimeKind.Utc ? batchBaseUtc.Value : DateTime.SpecifyKind(batchBaseUtc.Value, DateTimeKind.Utc))
            : DateTime.UtcNow;
        var orderedPosts = posts
            .Select((post, idx) => (post, idx))
            .OrderBy(x => x.post.PostedAtUtc.HasValue ? 0 : 1)
            .ThenByDescending(x => x.post.PostedAtUtc ?? DateTime.MinValue)
            .ThenBy(x => x.idx)
            .Select(x => x.post)
            .ToList();

        var results = new List<(string PostUrl, string PostTitle, string? AuthorName, ExtensionCapturedCommentDto Comment, DateTime AssignedCreatedAtUtc)>();
        var orderIndex = 0;

        foreach (var post in orderedPosts)
        {
            var orderedComments = (post.Comments ?? [])
                .Select((c, idx) =>
                {
                    var resolvedTs = c.CommentedAtUtc ?? ParseSocialTimestampUtc(c.CommentedAtText, baseUtc);
                    return (Comment: c, Index: idx, ResolvedTs: resolvedTs, SortKey: resolvedTs ?? baseUtc.AddMilliseconds(-idx));
                })
                .OrderByDescending(x => x.SortKey)
                .ThenBy(x => x.Index)
                .ToList();

            foreach (var entry in orderedComments)
            {
                DateTime assigned;
                if (entry.ResolvedTs.HasValue)
                {
                    var clamped = entry.ResolvedTs.Value <= baseUtc ? entry.ResolvedTs.Value : baseUtc;
                    assigned = DateTime.SpecifyKind(clamped.AddMilliseconds(-orderIndex), DateTimeKind.Utc);
                }
                else
                {
                    assigned = DateTime.SpecifyKind(baseUtc.AddMilliseconds(-orderIndex), DateTimeKind.Utc);
                }
                orderIndex++;
                results.Add((post.PostUrl, post.PostTitle, post.AuthorName, entry.Comment, assigned));
            }
        }

        return results;
    }

    private async Task<(int Discovered, int Inserted, int Duplicate, int FilteredOut, List<SocialCommentLead> NewLeads)> PersistCapturedCommentsAsync(
        long ownerUserId,
        long? channelId,
        string captureMethod,
        List<(string PostUrl, string PostTitle, string? AuthorName, DateTime? PostedAtUtc, List<ExtensionCapturedCommentDto> Comments)> posts,
        int remainingLeadQuota,
        CancellationToken ct)
    {
        var discovered = 0;
        var inserted = 0;
        var duplicate = 0;
        var filteredOut = 0;
        var newLeads = new List<SocialCommentLead>();
        var batchHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batchBaseUtc = DateTime.UtcNow;

        foreach (var entry in OrderCommentsForBatch(posts, batchBaseUtc))
        {
            var canonicalPostUrl = CrawlImportService.CanonicalUrl(entry.PostUrl);
            if (string.IsNullOrWhiteSpace(canonicalPostUrl)) continue;

            var c = entry.Comment;
            if (string.IsNullOrWhiteSpace(c.CommenterName) || string.IsNullOrWhiteSpace(c.CommentText))
                continue;

            discovered++;
            var (isLead, score, reasons, phone) = EvaluateCommentIntent(c.CommenterName, c.CommentText, entry.AuthorName);
            if (!isLead)
            {
                filteredOut++;
                continue;
            }

            var uid = !string.IsNullOrWhiteSpace(c.CommenterUid) ? c.CommenterUid.Trim() : ExtractUidFromUrl(c.CommenterProfileUrl);
            var hash = ComputeCommentDedupeHash(ownerUserId, canonicalPostUrl, uid, c.CommenterName);
            if (!batchHashes.Add(hash))
            {
                duplicate++;
                continue;
            }

            var exists = await db.SocialCommentLeads
                .AsNoTracking()
                .AnyAsync(x => x.OwnerUserId == ownerUserId && x.DedupeHash == hash, ct);
            if (exists)
            {
                duplicate++;
                continue;
            }

            if (inserted >= remainingLeadQuota)
            {
                break;
            }

            var lead = new SocialCommentLead
            {
                ChannelId = channelId,
                OwnerUserId = ownerUserId,
                SourcePlatform = "FACEBOOK",
                CaptureMethod = captureMethod,
                PostUrl = Truncate(canonicalPostUrl, 1000)!,
                PostTitle = Truncate(entry.PostTitle, 500),
                CommenterName = Truncate(c.CommenterName.Trim(), 200)!,
                CommenterUid = Truncate(uid, 120),
                CommenterProfileUrl = Truncate(c.CommenterProfileUrl?.Trim(), 1000),
                CommentText = Truncate(c.CommentText.Trim(), 2000)!,
                PhoneNumber = Truncate(phone, 30),
                IntentScore = (decimal)score,
                IntentReasons = Truncate(reasons, 300),
                DedupeHash = hash,
                Status = "NEW",
                CreatedAtUtc = entry.AssignedCreatedAtUtc
            };

            db.SocialCommentLeads.Add(lead);
            newLeads.Add(lead);
            inserted++;
        }

        if (newLeads.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return (discovered, inserted, duplicate, filteredOut, newLeads);
    }

    private async Task TrySendRadarDigestEmailAsync(
        NguoiDung owner,
        string channelName,
        long? channelId,
        List<SocialCommentLead> newLeads,
        CancellationToken ct)
    {
        try
        {
            if (!owner.EmailNotificationsEnabled)
                return;

            var options = runtimeSmtpConfig.ResolveEffectiveOptions(smtpSettings.Value);
            if (!options.IsConfigured || string.IsNullOrWhiteSpace(owner.Email))
                return;
            if (!SmtpOptions.IsLoopbackHost(options.Host) && EmailOutboxService.IsPlaceholderEmailDomain(owner.Email))
                return;

            var baseUrl = configuration["PublicBaseUrl"]?.TrimEnd('/') ?? "http://localhost:5000";
            var bodyHtml = TransactionalEmailService.BuildSalerRadarDigestHtml(
                owner.HoTen,
                channelName,
                channelId,
                newLeads,
                baseUrl);

            var hasHotLead = newLeads.Any(l => !string.IsNullOrWhiteSpace(l.PhoneNumber) || l.IntentScore >= 85m);
            var hotPrefix = hasHotLead ? "🔥 [KHÁCH NÓNG] " : "";

            var payload = new EmailMessagePayload(
                ToEmail: owner.Email.Trim(),
                ToName: owner.HoTen,
                Subject: $"{hotPrefix}[Nhà Tốt Săn Khách] Có {newLeads.Count} khách quan tâm mới từ {channelName}",
                BodyHtml: bodyHtml,
                MessageId: $"<nt-radar-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}@nhatot.local>");

            var res = await emailTransport.SendAsync(payload, options, ct);
            if (res.Outcome == SmtpSendOutcome.Sent)
            {
                foreach (var l in newLeads) l.NotifiedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không gửi được email Digest Săn khách tới {Email}.", owner.Email);
        }
    }

    private async Task LoadFacebookCookiesAsync(IBrowserContext context)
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
                var name = item.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                var val = item.TryGetProperty("value", out var vEl) ? vEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || val == null) continue;
                list.Add(new Cookie
                {
                    Name = name,
                    Value = val,
                    Domain = item.TryGetProperty("domain", out var dEl) ? dEl.GetString() ?? ".facebook.com" : ".facebook.com",
                    Path = item.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "/" : "/",
                    Secure = true,
                    HttpOnly = item.TryGetProperty("httpOnly", out var ho) && ho.ValueKind == JsonValueKind.True,
                    SameSite = SameSiteAttribute.Lax
                });
            }
            if (list.Count > 0) await context.AddCookiesAsync(list);
        }
        catch { }
    }

    private string ResolveAppDataPath(string name)
    {
        var root = !string.IsNullOrWhiteSpace(hostEnvironment?.ContentRootPath)
            ? hostEnvironment.ContentRootPath
            : Directory.GetCurrentDirectory();
        return Path.Combine(root, "App_Data", name);
    }

    private static string NormalizeAscii(string text)
    {
        var s = text.Trim().ToLowerInvariant().Replace('đ', 'd');
        var decomposed = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    private static bool ContainsToken(string normalized, string[] tokens)
    {
        var words = Regex.Split(normalized, @"[^a-z0-9]+").Where(w => w.Length > 0).ToHashSet(StringComparer.Ordinal);
        return tokens.Any(t => t.Contains(' ') ? normalized.Contains(t, StringComparison.Ordinal) : words.Contains(t));
    }

    private static string? ExtractPhone(string text)
    {
        var m = PhoneRegex.Match(text);
        if (!m.Success) return null;
        var digits = Regex.Replace(m.Value, @"[^\d\+]", "");
        return digits.Length >= 9 ? digits : null;
    }

    private static string? ExtractUidFromUrl(string? profileUrl)
    {
        if (string.IsNullOrWhiteSpace(profileUrl)) return null;
        var m = FacebookUidRegex.Match(profileUrl);
        if (!m.Success) return null;
        var val = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        if (val is "groups" or "pages" or "watch" or "reel" or "photo" or "hashtag") return null;
        return val;
    }

    private static string Sha256Hex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

    /// <summary>Giải mã mốc thời gian tạo video thật từ Snowflake Video ID 18–20 chữ số của TikTok ((videoId &gt;&gt; 32) = Unix epoch seconds).</summary>
    public static DateTime? TryExtractTikTokSnowflakeUtc(string? idOrUrl)
    {
        if (string.IsNullOrWhiteSpace(idOrUrl))
            return null;

        var raw = idOrUrl.Trim();
        var m = Regex.Match(raw, @"(?:/video/|^)(\d{18,20})(?:[/?#]|$)", RegexOptions.IgnoreCase);
        if (!m.Success)
            m = Regex.Match(raw, @"\b(\d{18,20})\b");
        if (!m.Success || !ulong.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var snow))
            return null;

        var unixSec = (long)(snow >> 32);
        var minEpoch = 1_514_764_800L; // 2018-01-01T00:00:00Z
        var maxEpoch = DateTimeOffset.UtcNow.AddDays(2).ToUnixTimeSeconds();
        if (unixSec < minEpoch || unixSec > maxEpoch)
            return null;

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSec).UtcDateTime;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Phân tích mốc thời gian đăng bài/bình luận MXH (tương đối hoặc tuyệt đối) về UTC, giới hạn không vượt quá thời điểm tham chiếu.</summary>
    public static DateTime? ParseSocialTimestampUtc(string? text, DateTime? referenceUtc = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var refUtc = referenceUtc.HasValue
            ? (referenceUtc.Value.Kind == DateTimeKind.Utc ? referenceUtc.Value : DateTime.SpecifyKind(referenceUtc.Value, DateTimeKind.Utc))
            : DateTime.UtcNow;

        DateTime ClampToRef(DateTime utc)
        {
            var asUtc = utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            return asUtc > refUtc ? refUtc : asUtc;
        }

        var raw = text.Trim();

        if (Regex.IsMatch(raw, @"^\d{10,13}$")
            && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawUnix)
            && rawUnix > 1_200_000_000L)
        {
            try
            {
                var unixUtc = rawUnix > 10_000_000_000L
                    ? DateTimeOffset.FromUnixTimeMilliseconds(rawUnix).UtcDateTime
                    : DateTimeOffset.FromUnixTimeSeconds(rawUnix).UtcDateTime;
                return ClampToRef(unixUtc);
            }
            catch
            {
                return null;
            }
        }

        if (Regex.IsMatch(raw, @"^\d{4}-\d{2}-\d{2}")
            && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var isoDto))
        {
            return ClampToRef(isoDto.UtcDateTime);
        }

        var ymdLooseMatch = Regex.Match(raw, @"^(\d{4})-(\d{1,2})-(\d{1,2})(?:\s+(\d{1,2}):(\d{2}))?$");
        if (ymdLooseMatch.Success
            && int.TryParse(ymdLooseMatch.Groups[1].Value, out var ly)
            && int.TryParse(ymdLooseMatch.Groups[2].Value, out var lm)
            && int.TryParse(ymdLooseMatch.Groups[3].Value, out var ld))
        {
            var lhh = ymdLooseMatch.Groups[4].Success && int.TryParse(ymdLooseMatch.Groups[4].Value, out var lhVal) ? Math.Clamp(lhVal, 0, 23) : 0;
            var lmm = ymdLooseMatch.Groups[5].Success && int.TryParse(ymdLooseMatch.Groups[5].Value, out var lmVal) ? Math.Clamp(lmVal, 0, 59) : 0;
            try
            {
                var localVn = new DateTime(ly, lm, ld, lhh, lmm, 0, DateTimeKind.Unspecified);
                return ClampToRef(DateTime.SpecifyKind(localVn.AddHours(-7), DateTimeKind.Utc));
            }
            catch
            {
                return null;
            }
        }

        var mdShortMatch = Regex.Match(raw, @"^(\d{1,2})-(\d{1,2})$");
        if (mdShortMatch.Success
            && int.TryParse(mdShortMatch.Groups[1].Value, out var sm)
            && int.TryParse(mdShortMatch.Groups[2].Value, out var sd)
            && sm is >= 1 and <= 12
            && sd is >= 1 and <= 31)
        {
            var refVn = refUtc.AddHours(7);
            try
            {
                var candidateUtc = DateTime.SpecifyKind(new DateTime(refVn.Year, sm, sd, 0, 0, 0, DateTimeKind.Unspecified).AddHours(-7), DateTimeKind.Utc);
                if (candidateUtc > refUtc.AddDays(1))
                    candidateUtc = DateTime.SpecifyKind(new DateTime(refVn.Year - 1, sm, sd, 0, 0, 0, DateTimeKind.Unspecified).AddHours(-7), DateTimeKind.Utc);
                return ClampToRef(candidateUtc);
            }
            catch
            {
                return null;
            }
        }

        var dmyMatch = Regex.Match(raw, @"\b(\d{1,2})/(\d{1,2})/(\d{4})(?:\s*(?:luc|lúc|at|,)?\s*(\d{1,2}):(\d{2}))?\b", RegexOptions.IgnoreCase);
        if (dmyMatch.Success
            && int.TryParse(dmyMatch.Groups[1].Value, out var d)
            && int.TryParse(dmyMatch.Groups[2].Value, out var m)
            && int.TryParse(dmyMatch.Groups[3].Value, out var y))
        {
            var hh = dmyMatch.Groups[4].Success && int.TryParse(dmyMatch.Groups[4].Value, out var hVal) ? Math.Clamp(hVal, 0, 23) : 0;
            var mm = dmyMatch.Groups[5].Success && int.TryParse(dmyMatch.Groups[5].Value, out var minVal) ? Math.Clamp(minVal, 0, 59) : 0;
            try
            {
                var localVn = new DateTime(y, m, d, hh, mm, 0, DateTimeKind.Unspecified);
                return ClampToRef(DateTime.SpecifyKind(localVn.AddHours(-7), DateTimeKind.Utc));
            }
            catch
            {
                return null;
            }
        }

        var norm = NormalizeAscii(raw);

        var viMonthMatch = Regex.Match(norm, @"\b(\d{1,2})\s+thang\s+(\d{1,2})(?:\s*(?:nam\s*)?(\d{4}))?(?:\s*(?:luc|at|,)?\s*(\d{1,2}):(\d{2}))?\b");
        if (viMonthMatch.Success
            && int.TryParse(viMonthMatch.Groups[1].Value, out var vd)
            && int.TryParse(viMonthMatch.Groups[2].Value, out var vm))
        {
            var refVn = refUtc.AddHours(7);
            var vy = viMonthMatch.Groups[3].Success && int.TryParse(viMonthMatch.Groups[3].Value, out var yVal) ? yVal : refVn.Year;
            var hh = viMonthMatch.Groups[4].Success && int.TryParse(viMonthMatch.Groups[4].Value, out var hVal) ? Math.Clamp(hVal, 0, 23) : 0;
            var mm = viMonthMatch.Groups[5].Success && int.TryParse(viMonthMatch.Groups[5].Value, out var mVal) ? Math.Clamp(mVal, 0, 59) : 0;
            try
            {
                var candidateUtc = DateTime.SpecifyKind(new DateTime(vy, vm, vd, hh, mm, 0, DateTimeKind.Unspecified).AddHours(-7), DateTimeKind.Utc);
                if (!viMonthMatch.Groups[3].Success && candidateUtc > refUtc.AddDays(1))
                    candidateUtc = DateTime.SpecifyKind(new DateTime(vy - 1, vm, vd, hh, mm, 0, DateTimeKind.Unspecified).AddHours(-7), DateTimeKind.Utc);
                return ClampToRef(candidateUtc);
            }
            catch
            {
                return null;
            }
        }

        if (norm is "vua xong" or "just now" or "now"
            || norm.Contains("vua xong", StringComparison.Ordinal)
            || norm.Contains("just now", StringComparison.Ordinal))
        {
            return refUtc;
        }

        var secMatch = Regex.Match(norm, @"\b(\d+)\s*(?:giay|sec|secs|second|seconds|s)\b");
        if (secMatch.Success && int.TryParse(secMatch.Groups[1].Value, out var secs))
            return ClampToRef(refUtc.AddSeconds(-secs));

        var minMatch = Regex.Match(norm, @"\b(\d+)\s*(?:phut|min|mins|minute|minutes|m)\b");
        if (minMatch.Success && int.TryParse(minMatch.Groups[1].Value, out var mins))
            return ClampToRef(refUtc.AddMinutes(-mins));

        var hrMatch = Regex.Match(norm, @"\b(\d+)\s*(?:gio|hr|hrs|hour|hours|h)\b");
        if (hrMatch.Success && int.TryParse(hrMatch.Groups[1].Value, out var hrs))
            return ClampToRef(refUtc.AddHours(-hrs));

        if (norm.Contains("hom nay", StringComparison.Ordinal) || norm.Contains("today", StringComparison.Ordinal))
            return ClampToRef(refUtc.AddMinutes(-15));

        if (norm.Contains("hom qua", StringComparison.Ordinal) || norm.Contains("yesterday", StringComparison.Ordinal))
            return ClampToRef(refUtc.AddDays(-1));

        var dayMatch = Regex.Match(norm, @"\b(\d+)\s*(?:ngay|day|days|d)\b");
        if (dayMatch.Success && int.TryParse(dayMatch.Groups[1].Value, out var days))
            return ClampToRef(refUtc.AddDays(-days));

        var weekMatch = Regex.Match(norm, @"\b(\d+)\s*(?:tuan|wk|wks|week|weeks|w)\b");
        if (weekMatch.Success && int.TryParse(weekMatch.Groups[1].Value, out var weeks))
            return ClampToRef(refUtc.AddDays(-7 * weeks));

        var monthMatch = Regex.Match(norm, @"\b(\d+)\s*(?:thang|mo|mos|month|months)\b");
        if (monthMatch.Success && int.TryParse(monthMatch.Groups[1].Value, out var months))
            return ClampToRef(refUtc.AddMonths(-months));

        var yearMatch = Regex.Match(norm, @"\b(\d+)\s*(?:nam|yr|yrs|year|years|y)\b");
        if (yearMatch.Success && int.TryParse(yearMatch.Groups[1].Value, out var years))
            return ClampToRef(refUtc.AddYears(-years));

        return null;
    }

    private static async Task<bool> TrySelectNewestGroupSortAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;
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
            // Bỏ qua nếu Facebook không hiển thị bộ chọn sắp xếp nhóm
        }
        return false;
    }

    public sealed class FeedPostTarget
    {
        public string Url { get; set; } = string.Empty;
        public string Title { get; set; } = "Bài viết Facebook";
        public string FullMessage { get; set; } = string.Empty;
        public string? AuthorName { get; set; }
        public string? AuthorUrl { get; set; }
        public DateTime? PostedAtUtc { get; set; }
        public int CommentCount { get; set; }
        public int DomIdx { get; set; }
    }

    public static void ExtractFacebookPostTargetsFromJson(
        string payload,
        List<FeedPostTarget> targets,
        Dictionary<string, FeedPostTarget> byUrl,
        object syncLock)
    {
        if (string.IsNullOrWhiteSpace(payload)) return;
        foreach (var line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                CollectFacebookPostTargets(doc.RootElement, targets, byUrl, syncLock);
            }
            catch { }
        }
    }

    private static int ExtractCommentCountFromFeedback(JsonElement obj, int depth = 0)
    {
        if (obj.ValueKind != JsonValueKind.Object || depth > 4) return 0;

        static int ReadInt(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var p)) return 0;
            if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v)) return Math.Max(0, v);
            if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return Math.Max(0, parsed);
            return 0;
        }

        var best = ReadInt(obj, "total_comment_count");
        if (obj.TryGetProperty("comment_count", out var cc) && cc.ValueKind == JsonValueKind.Object)
            best = Math.Max(best, ReadInt(cc, "total_count"));
        if (obj.TryGetProperty("comments", out var cmts) && cmts.ValueKind == JsonValueKind.Object)
        {
            best = Math.Max(best, ReadInt(cmts, "count"));
            best = Math.Max(best, ReadInt(cmts, "total_count"));
        }
        if (obj.TryGetProperty("comment_rendering_instance", out var cri) && cri.ValueKind == JsonValueKind.Object
            && cri.TryGetProperty("comments", out var criCmts) && criCmts.ValueKind == JsonValueKind.Object)
        {
            best = Math.Max(best, ReadInt(criCmts, "total_count"));
        }
        if (obj.TryGetProperty("feedback", out var fb) && fb.ValueKind == JsonValueKind.Object)
            best = Math.Max(best, ExtractCommentCountFromFeedback(fb, depth + 1));

        return best;
    }

    private static void CollectFacebookPostTargets(
        JsonElement node,
        List<FeedPostTarget> targets,
        Dictionary<string, FeedPostTarget> byUrl,
        object syncLock)
    {
        static string? ReadStr(JsonElement obj, string prop)
            => obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

        static long? ReadLong(JsonElement obj, string prop)
        {
            if (!obj.TryGetProperty(prop, out var el)) return null;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var val)) return val;
            if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            return null;
        }

        if (node.ValueKind == JsonValueKind.Object)
        {
            var rawUrl = ReadStr(node, "permalink_url")
                ?? ReadStr(node, "wwwURL")
                ?? ReadStr(node, "url");

            if (!string.IsNullOrWhiteSpace(rawUrl)
                && rawUrl.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)
                && !rawUrl.Contains("comment_id=", StringComparison.OrdinalIgnoreCase)
                && (rawUrl.Contains("/posts/", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.Contains("/permalink/", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.Contains("story_fbid", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.Contains("pfbid", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.Contains("/videos/", StringComparison.OrdinalIgnoreCase)))
            {
                var message = node.TryGetProperty("message", out var msgObj) && msgObj.ValueKind == JsonValueKind.Object
                    ? ReadStr(msgObj, "text")
                    : null;
                if (string.IsNullOrWhiteSpace(message)
                    && node.TryGetProperty("message_with_entities", out var mweObj)
                    && mweObj.ValueKind == JsonValueKind.Object)
                {
                    message = ReadStr(mweObj, "text");
                }

                string? authorName = null;
                string? authorUrl = null;
                if (node.TryGetProperty("actors", out var actors) && actors.ValueKind == JsonValueKind.Array && actors.GetArrayLength() > 0)
                {
                    var a0 = actors[0];
                    if (a0.ValueKind == JsonValueKind.Object)
                    {
                        authorName = ReadStr(a0, "name");
                        authorUrl = ReadStr(a0, "url") ?? ReadStr(a0, "profile_url");
                    }
                }
                else if (node.TryGetProperty("author", out var auth) && auth.ValueKind == JsonValueKind.Object)
                {
                    authorName = ReadStr(auth, "name");
                    authorUrl = ReadStr(auth, "url") ?? ReadStr(auth, "profile_url");
                }

                var ts = ReadLong(node, "creation_time") ?? ReadLong(node, "publish_time");
                var commentCount = ExtractCommentCountFromFeedback(node);
                if (node.TryGetProperty("comet_sections", out var cs) && cs.ValueKind == JsonValueKind.Object)
                {
                    if (!ts.HasValue
                        && cs.TryGetProperty("context_layout", out var cl) && cl.ValueKind == JsonValueKind.Object
                        && cl.TryGetProperty("story", out var st) && st.ValueKind == JsonValueKind.Object)
                    {
                        ts = ReadLong(st, "creation_time") ?? ReadLong(st, "publish_time");
                    }
                    if (cs.TryGetProperty("feedback", out var csFb) && csFb.ValueKind == JsonValueKind.Object
                        && csFb.TryGetProperty("story", out var fbStory) && fbStory.ValueKind == JsonValueKind.Object
                        && fbStory.TryGetProperty("feedback_context", out var fc) && fc.ValueKind == JsonValueKind.Object
                        && fc.TryGetProperty("feedback_target_with_context", out var ftwc) && ftwc.ValueKind == JsonValueKind.Object
                        && ftwc.TryGetProperty("ufi_renderer", out var ufi) && ufi.ValueKind == JsonValueKind.Object
                        && ufi.TryGetProperty("feedback", out var innerFb) && innerFb.ValueKind == JsonValueKind.Object)
                    {
                        commentCount = Math.Max(commentCount, ExtractCommentCountFromFeedback(innerFb));
                    }
                }

                var canon = CrawlImportService.CanonicalUrl(rawUrl);
                if (!string.IsNullOrWhiteSpace(canon))
                {
                    DateTime? postedAtUtc = null;
                    if (ts is > 1_000_000_000L)
                    {
                        try
                        {
                            postedAtUtc = ts.Value > 10_000_000_000L
                                ? DateTimeOffset.FromUnixTimeMilliseconds(ts.Value).UtcDateTime
                                : DateTimeOffset.FromUnixTimeSeconds(ts.Value).UtcDateTime;
                        }
                        catch { }
                    }

                    var trimmedMsg = string.IsNullOrWhiteSpace(message) ? null : Truncate(message.Trim(), 3000);
                    var titleText = !string.IsNullOrWhiteSpace(trimmedMsg)
                        ? Truncate(trimmedMsg.Split('\n')[0].Trim(), 300)!
                        : "Bài viết Facebook";

                    lock (syncLock)
                    {
                        if (byUrl.TryGetValue(canon, out var existing))
                        {
                            if (!string.IsNullOrWhiteSpace(trimmedMsg) && trimmedMsg.Length > existing.FullMessage.Length)
                            {
                                existing.FullMessage = trimmedMsg;
                                existing.Title = titleText;
                            }
                            if (string.IsNullOrWhiteSpace(existing.AuthorName) && !string.IsNullOrWhiteSpace(authorName))
                                existing.AuthorName = authorName.Trim();
                            if (string.IsNullOrWhiteSpace(existing.AuthorUrl) && !string.IsNullOrWhiteSpace(authorUrl))
                                existing.AuthorUrl = authorUrl.Trim();
                            if (postedAtUtc.HasValue && (!existing.PostedAtUtc.HasValue || postedAtUtc.Value > existing.PostedAtUtc.Value))
                                existing.PostedAtUtc = postedAtUtc;
                            if (commentCount > existing.CommentCount)
                                existing.CommentCount = commentCount;
                        }
                        else
                        {
                            var item = new FeedPostTarget
                            {
                                Url = canon,
                                Title = titleText,
                                FullMessage = trimmedMsg ?? string.Empty,
                                AuthorName = authorName?.Trim(),
                                AuthorUrl = authorUrl?.Trim(),
                                PostedAtUtc = postedAtUtc,
                                CommentCount = commentCount,
                                DomIdx = targets.Count
                            };
                            targets.Add(item);
                            byUrl[canon] = item;
                        }
                    }
                }
            }

            foreach (var prop in node.EnumerateObject())
            {
                CollectFacebookPostTargets(prop.Value, targets, byUrl, syncLock);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in node.EnumerateArray())
            {
                CollectFacebookPostTargets(el, targets, byUrl, syncLock);
            }
        }
    }

    public static List<ExtensionCapturedCommentDto> ExtractFacebookCommentsFromJson(string payload, DateTime? referenceUtc = null)
    {
        var results = new Dictionary<string, ExtensionCapturedCommentDto>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(payload))
            return [];

        var refUtc = referenceUtc.HasValue
            ? (referenceUtc.Value.Kind == DateTimeKind.Utc ? referenceUtc.Value : DateTime.SpecifyKind(referenceUtc.Value, DateTimeKind.Utc))
            : DateTime.UtcNow;

        foreach (var line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                CollectFacebookComments(doc.RootElement, refUtc, results);
            }
            catch { }
        }

        return results.Values
            .OrderByDescending(c => c.CommentedAtUtc ?? DateTime.MinValue)
            .ToList();
    }

    private static void CollectFacebookComments(
        JsonElement node,
        DateTime refUtc,
        Dictionary<string, ExtensionCapturedCommentDto> deduped)
    {
        static string? ReadStr(JsonElement obj, string prop)
            => obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

        static long? ReadLong(JsonElement obj, string prop)
        {
            if (!obj.TryGetProperty(prop, out var el)) return null;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var val)) return val;
            if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            return null;
        }

        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty("author", out var authObj) && authObj.ValueKind == JsonValueKind.Object
                && ((node.TryGetProperty("body", out var bodyObj) && bodyObj.ValueKind == JsonValueKind.Object)
                    || (node.TryGetProperty("preferred_body", out bodyObj) && bodyObj.ValueKind == JsonValueKind.Object)))
            {
                var name = ReadStr(authObj, "name")?.Trim();
                var text = ReadStr(bodyObj, "text")?.Trim();
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(text))
                {
                    var authorUrl = ReadStr(authObj, "url") ?? ReadStr(authObj, "profile_url");
                    var uid = ReadStr(authObj, "id")?.Trim();
                    if (string.IsNullOrWhiteSpace(uid))
                        uid = ExtractUidFromUrl(authorUrl);
                    if (string.IsNullOrWhiteSpace(authorUrl) && !string.IsNullOrWhiteSpace(uid) && Regex.IsMatch(uid, @"^\d{6,}$"))
                        authorUrl = $"https://www.facebook.com/profile.php?id={uid}";

                    var ts = ReadLong(node, "created_time") ?? ReadLong(node, "creation_time");
                    DateTime? createdUtc = null;
                    if (ts is > 1_000_000_000L)
                    {
                        try
                        {
                            createdUtc = ts.Value > 10_000_000_000L
                                ? DateTimeOffset.FromUnixTimeMilliseconds(ts.Value).UtcDateTime
                                : DateTimeOffset.FromUnixTimeSeconds(ts.Value).UtcDateTime;
                            if (createdUtc.Value > refUtc) createdUtc = refUtc;
                        }
                        catch { }
                    }

                    var keyPart = !string.IsNullOrWhiteSpace(uid) ? uid.ToLowerInvariant() : NormalizeAscii(name);
                    var dedupeKey = $"{keyPart}|{NormalizeAscii(text)}";
                    var dto = new ExtensionCapturedCommentDto(
                        Truncate(name, 180),
                        Truncate(uid, 120),
                        Truncate(authorUrl, 1000),
                        Truncate(text, 1500),
                        null,
                        createdUtc);

                    if (!deduped.TryGetValue(dedupeKey, out var existing)
                        || (!existing.CommentedAtUtc.HasValue && dto.CommentedAtUtc.HasValue))
                    {
                        deduped[dedupeKey] = dto;
                    }
                }
            }

            foreach (var prop in node.EnumerateObject())
            {
                CollectFacebookComments(prop.Value, refUtc, deduped);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in node.EnumerateArray())
            {
                CollectFacebookComments(el, refUtc, deduped);
            }
        }
    }

    private static async Task TrySelectNewestCommentsSortAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            var opened = await page.EvaluateAsync<bool>(@"() => {
                const triggerPattern = /^(phù hợp nhất|bình luận hàng đầu|tất cả bình luận|most relevant|top comments|all comments)$/i;
                const nodes = Array.from(document.querySelectorAll('div[role=""button""], span[role=""button""]'));
                for (const el of nodes) {
                    const txt = (el.innerText || '').trim().split('\n')[0].trim();
                    if (triggerPattern.test(txt)) {
                        el.click();
                        return true;
                    }
                }
                return false;
            }");

            if (!opened) return;
            await page.WaitForTimeoutAsync(700);

            var picked = await page.EvaluateAsync<bool>(@"() => {
                const strictNewest = /^(mới nhất|newest|gần đây nhất|most recent)$/i;
                const fallbackAll = /^(tất cả bình luận|all comments)$/i;
                const options = Array.from(document.querySelectorAll('div[role=""menuitem""], div[role=""menuitemradio""], span'));
                for (const opt of options) {
                    const firstLine = (opt.innerText || '').trim().split('\n')[0].trim();
                    if (firstLine && strictNewest.test(firstLine)) {
                        opt.click();
                        return true;
                    }
                }
                for (const opt of options) {
                    const firstLine = (opt.innerText || '').trim().split('\n')[0].trim();
                    if (firstLine && fallbackAll.test(firstLine)) {
                        opt.click();
                        return true;
                    }
                }
                return false;
            }");

            if (picked)
            {
                await page.WaitForTimeoutAsync(1500);
            }
        }
        catch
        {
            // Bỏ qua nếu bài viết không có bộ chọn sắp xếp bình luận
        }
    }

    private static string? Truncate(string? value, int maxLen) =>
        value == null ? null : (value.Length <= maxLen ? value : value[..maxLen]);
}
