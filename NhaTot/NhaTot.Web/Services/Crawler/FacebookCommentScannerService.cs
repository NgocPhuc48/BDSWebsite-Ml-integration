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

        var isAdmin = channel.OwnerUserNavigation?.VaiTro == 0;
        var quota = await subscription.CheckRadarQuotaAsync(channel.OwnerUserId);
        if (!isAdmin && !quota.Allowed)
        {
            channel.LastStatus = "QUOTA_REACHED";
            channel.LastSummary = quota.BlockReason;
            await db.SaveChangesAsync(ct);
            return new SaleRadarScanResult(false, "QUOTA_REACHED", 0, 0, 0, 0, 0, quota.BlockReason ?? "Đã hết hạn mức tháng.");
        }

        var remainingLeads = isAdmin ? int.MaxValue : quota.RemainingLeads;
        var maxPosts = Math.Clamp(channel.MaxPostsPerScan, 3, 20);
        var headless = configuration.GetValue<bool?>("MultiSourceCrawler:Headless") ?? true;

        var discoveredPosts = new List<(string PostUrl, string PostTitle, string? AuthorName, List<ExtensionCapturedCommentDto> Comments)>();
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
                    await page.GotoAsync(targetUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45_000 });
                    await page.WaitForTimeoutAsync(Random.Shared.Next(2000, 3200));

                    var title = await page.TitleAsync();
                    if (page.Url.Contains("/login", StringComparison.OrdinalIgnoreCase)
                        || page.Url.Contains("/checkpoint", StringComparison.OrdinalIgnoreCase))
                    {
                        scanStatus = "CHECKPOINT";
                        stopMsg = "Facebook yêu cầu xác minh/đăng nhập lại. Nên chuyển sang dùng Chrome Extension trên trình duyệt thật.";
                    }
                    else
                    {
                        await TrySelectNewestGroupSortAsync(page, ct);

                        for (var s = 0; s < 3 && !ct.IsCancellationRequested; s++)
                        {
                            await page.EvaluateAsync("window.scrollBy(0, 1200)");
                            await page.WaitForTimeoutAsync(Random.Shared.Next(1300, 2200));
                        }

                        var postLinksJson = await page.EvaluateAsync<JsonElement>(@"(limit) => {
                            const out = [];
                            const seen = new Set();
                            const arts = Array.from(document.querySelectorAll('div[role=""article""]'));
                            for (const art of arts) {
                                const a = art.querySelector('a[href*=""/posts/""], a[href*=""/permalink/""], a[href*=""story_fbid""], a[href*=""pfbid""], a[href*=""/videos/""]');
                                if (!a || !a.href) continue;
                                const href = a.href.split('?__cft__')[0].split('&__cft__')[0];
                                if (seen.has(href)) continue;
                                seen.add(href);
                                const msg = (art.querySelector('div[data-ad-preview=""message""]')?.innerText || art.innerText || '').trim();
                                out.push({ url: href, title: msg.split('\n')[0].slice(0, 300) });
                                if (out.length >= limit) break;
                            }
                            return out;
                        }", maxPosts);

                        var postTargets = new List<(string Url, string Title)>();
                        foreach (var el in postLinksJson.EnumerateArray())
                        {
                            var u = el.TryGetProperty("url", out var uProp) ? uProp.GetString() : null;
                            var t = el.TryGetProperty("title", out var tProp) ? tProp.GetString() : null;
                            if (!string.IsNullOrWhiteSpace(u))
                            {
                                postTargets.Add((u, t ?? "Bài viết Facebook"));
                            }
                        }

                        foreach (var (postUrl, postTitle) in postTargets)
                        {
                            if (ct.IsCancellationRequested) break;
                            await page.GotoAsync(postUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 40_000 });
                            await page.WaitForTimeoutAsync(Random.Shared.Next(1500, 2700));

                            await TrySelectNewestCommentsSortAsync(page, ct);

                            await page.EvaluateAsync(@"() => {
                                const btns = Array.from(document.querySelectorAll('div[role=""button""], span[role=""button""]'));
                                for (const b of btns.slice(0, 25)) {
                                    const txt = (b.innerText || '').trim();
                                    if (/xem thêm.*bình luận|view more comments|bình luận khác/i.test(txt)) {
                                        try { b.click(); } catch {}
                                    }
                                }
                            }");
                            await page.WaitForTimeoutAsync(1200);

                            var commentsJson = await page.EvaluateAsync<JsonElement>(@"() => {
                                const out = [];
                                const seen = new Set();
                                const tsRegex = /^\d+\s*(?:s|m|h|d|w|y|giây|phút|giờ|ngày|tuần|năm|sec|min|hr|day|wk|yr)s?$/i;
                                const actionRegex = /^(Follow|Theo dõi|Like|Thích|Reply|Trả lời|Phản hồi|Share|Chia sẻ|Comment|Bình luận)$/i;
                                const items = Array.from(document.querySelectorAll('div[role=""article""]'));
                                for (const item of items) {
                                    const candidateLinks = Array.from(item.querySelectorAll('a[href*=""facebook.com/""]'))
                                        .map(a => ({ a, txt: (a.innerText || '').trim(), href: a.href || '' }))
                                        .filter(x => x.txt && !tsRegex.test(x.txt) && !actionRegex.test(x.txt));
                                    const picked = candidateLinks.find(x => !x.href.includes('comment_id=')) || candidateLinks[0];
                                    const name = picked?.txt || '';
                                    const profileUrl = picked?.href ? picked.href.split('?__cft__')[0].split('&__cft__')[0] : '';
                                    const texts = Array.from(item.querySelectorAll('div[dir=""auto""], span[dir=""auto""]'))
                                        .map(x => (x.innerText || '').trim())
                                        .filter(t => t && t !== name && !/^(Thích|Trả lời|Phản hồi|Like|Reply|Share)$/i.test(t));
                                    const body = texts.join(' ').trim();
                                    if (!name || !body || body.length < 1) continue;
                                    const key = name + '|' + body.slice(0, 60);
                                    if (seen.has(key)) continue;
                                    seen.add(key);
                                    out.push({ name: name.slice(0, 180), profileUrl, text: body.slice(0, 1500) });
                                }
                                return out;
                            }");

                            var list = new List<ExtensionCapturedCommentDto>();
                            foreach (var cEl in commentsJson.EnumerateArray())
                            {
                                var cName = cEl.TryGetProperty("name", out var np) ? np.GetString() : null;
                                var cProf = cEl.TryGetProperty("profileUrl", out var pp) ? pp.GetString() : null;
                                var cText = cEl.TryGetProperty("text", out var tp) ? tp.GetString() : null;
                                if (!string.IsNullOrWhiteSpace(cName) && !string.IsNullOrWhiteSpace(cText))
                                {
                                    list.Add(new ExtensionCapturedCommentDto(cName, ExtractUidFromUrl(cProf), cProf, cText));
                                }
                            }
                            discoveredPosts.Add((postUrl, postTitle, channel.ChannelName, list));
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

        var summaryMsg = stopMsg ?? $"Quét {discoveredPosts.Count} bài: Phát hiện {commentsDiscovered} comment = Khách mới {leadsInserted} + Trùng {duplicates} + Lọc nhiễu {filteredOut}.";
        channel.LastScanAtUtc = DateTime.UtcNow;
        channel.NextScanAtUtc = channel.IntervalMinutes > 0
            ? DateTime.UtcNow.AddMinutes(Math.Max(30, channel.IntervalMinutes))
            : null;
        channel.LastStatus = scanStatus;
        channel.LastSummary = Truncate(summaryMsg, 500);

        if (scanStatus == "COMPLETED" || leadsInserted > 0 || commentsDiscovered > 0)
        {
            db.SaleRadarScanLogs.Add(new SaleRadarScanLog
            {
                OwnerUserId = channel.OwnerUserId,
                ChannelId = channel.Id,
                TriggerType = triggerType,
                Status = scanStatus,
                PostsScanned = discoveredPosts.Count,
                CommentsDiscovered = commentsDiscovered,
                LeadsInserted = leadsInserted,
                DuplicateCount = duplicates,
                FilteredOutCount = filteredOut,
                Summary = Truncate(summaryMsg, 500),
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync(ct);

        if (channel.NotifyByEmail && newLeads.Count > 0 && channel.OwnerUserNavigation != null)
        {
            await TrySendRadarDigestEmailAsync(channel.OwnerUserNavigation, channel.ChannelName, newLeads, ct);
        }

        return new SaleRadarScanResult(
            scanStatus == "COMPLETED",
            scanStatus,
            discoveredPosts.Count,
            commentsDiscovered,
            leadsInserted,
            duplicates,
            filteredOut,
            summaryMsg);
    }

    public async Task<ExtensionIngestResponse> IngestFromExtensionAsync(
        long userId,
        ExtensionIngestRequest request,
        CancellationToken ct = default)
    {
        var owner = await db.NguoiDungs.AsNoTracking().FirstOrDefaultAsync(u => u.MaNguoiDung == userId, ct);
        var isAdmin = owner?.VaiTro == 0;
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

        var postsInput = (request.Posts ?? Array.Empty<ExtensionCapturedPostDto>())
            .Where(p => !string.IsNullOrWhiteSpace(p.PostUrl))
            .Select(p => (
                PostUrl: p.PostUrl!.Trim(),
                PostTitle: string.IsNullOrWhiteSpace(p.PostTitle) ? "Bài viết Facebook" : p.PostTitle.Trim(),
                AuthorName: p.AuthorName,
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
        await db.SaveChangesAsync(ct);

        if (owner != null && owner.EmailNotificationsEnabled && newLeads.Count > 0)
        {
            await TrySendRadarDigestEmailAsync(owner, request.ChannelName ?? "Chrome Extension", newLeads, ct);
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

    private async Task<(int Discovered, int Inserted, int Duplicate, int FilteredOut, List<SocialCommentLead> NewLeads)> PersistCapturedCommentsAsync(
        long ownerUserId,
        long? channelId,
        string captureMethod,
        List<(string PostUrl, string PostTitle, string? AuthorName, List<ExtensionCapturedCommentDto> Comments)> posts,
        int remainingLeadQuota,
        CancellationToken ct)
    {
        var discovered = 0;
        var inserted = 0;
        var duplicate = 0;
        var filteredOut = 0;
        var newLeads = new List<SocialCommentLead>();
        var batchHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var post in posts)
        {
            var canonicalPostUrl = CrawlImportService.CanonicalUrl(post.PostUrl);
            if (string.IsNullOrWhiteSpace(canonicalPostUrl)) continue;

            foreach (var c in post.Comments)
            {
                if (string.IsNullOrWhiteSpace(c.CommenterName) || string.IsNullOrWhiteSpace(c.CommentText))
                    continue;

                discovered++;
                var (isLead, score, reasons, phone) = EvaluateCommentIntent(c.CommenterName, c.CommentText, post.AuthorName);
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
                    PostTitle = Truncate(post.PostTitle, 500),
                    CommenterName = Truncate(c.CommenterName.Trim(), 200)!,
                    CommenterUid = Truncate(uid, 120),
                    CommenterProfileUrl = Truncate(c.CommenterProfileUrl?.Trim(), 1000),
                    CommentText = Truncate(c.CommentText.Trim(), 2000)!,
                    PhoneNumber = Truncate(phone, 30),
                    IntentScore = (decimal)score,
                    IntentReasons = Truncate(reasons, 300),
                    DedupeHash = hash,
                    Status = "NEW",
                    CreatedAtUtc = DateTime.UtcNow
                };

                db.SocialCommentLeads.Add(lead);
                newLeads.Add(lead);
                inserted++;
            }

            if (inserted >= remainingLeadQuota)
                break;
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
        List<SocialCommentLead> newLeads,
        CancellationToken ct)
    {
        try
        {
            var options = runtimeSmtpConfig.ResolveEffectiveOptions(smtpSettings.Value);
            if (!options.IsConfigured || string.IsNullOrWhiteSpace(owner.Email))
                return;
            if (!SmtpOptions.IsLoopbackHost(options.Host) && EmailOutboxService.IsPlaceholderEmailDomain(owner.Email))
                return;

            var encode = HtmlEncoder.Default;
            var baseUrl = configuration["PublicBaseUrl"]?.TrimEnd('/') ?? "";
            var sb = new StringBuilder();
            sb.Append($"<p>Xin chào <strong>{encode.Encode(owner.HoTen ?? "Bạn")}</strong>,</p>");
            sb.Append($"<p>Hệ thống <strong>Săn Khách Đối Thủ (Nhà Tốt)</strong> vừa thu thập được <strong>{newLeads.Count}</strong> bình luận khách hàng tiềm năng mới từ <strong>{encode.Encode(channelName)}</strong>:</p>");
            sb.Append("<table style=\"border-collapse:collapse;width:100%;font-size:14px;\">");
            foreach (var lead in newLeads.Take(10))
            {
                var phoneHtml = string.IsNullOrWhiteSpace(lead.PhoneNumber) ? "" : $" &middot; SĐT: <strong>{encode.Encode(lead.PhoneNumber)}</strong>";
                var profileHtml = !string.IsNullOrWhiteSpace(lead.CommenterProfileUrl)
                    ? $" &middot; <a href=\"{encode.Encode(lead.CommenterProfileUrl)}\">Mở Facebook</a>"
                    : "";
                sb.Append("<tr><td style=\"padding:8px 0;border-bottom:1px solid #eee;\">");
                sb.Append($"<div><strong>{encode.Encode(lead.CommenterName)}</strong> <span style=\"color:#198754;\">({lead.IntentScore:0.#}%)</span>{phoneHtml}{profileHtml}</div>");
                sb.Append($"<div style=\"color:#333;\">{encode.Encode(lead.CommentText)}</div>");
                sb.Append($"<div style=\"color:#666;font-size:12px;\"><a href=\"{encode.Encode(lead.PostUrl)}\">Bài viết gốc</a></div>");
                sb.Append("</td></tr>");
            }
            sb.Append("</table>");
            if (newLeads.Count > 10)
            {
                sb.Append($"<p>...và còn <strong>{newLeads.Count - 10}</strong> khách hàng khác.</p>");
            }
            sb.Append($"<p style=\"margin-top:14px;\"><a href=\"{encode.Encode(baseUrl + "/SaleRadar")}\" style=\"display:inline-block;padding:10px 18px;background:#0d6efd;color:#fff;text-decoration:none;border-radius:6px;\">Mở bảng Săn khách đối thủ</a></p>");

            var payload = new EmailMessagePayload(
                ToEmail: owner.Email.Trim(),
                ToName: owner.HoTen,
                Subject: $"[Nhà Tốt Săn Khách] Có {newLeads.Count} khách bình luận quan tâm mới từ {channelName}",
                BodyHtml: sb.ToString(),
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

    private static async Task TrySelectNewestGroupSortAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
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

            if (!opened) return;
            await page.WaitForTimeoutAsync(900);

            var picked = await page.EvaluateAsync<bool>(@"() => {
                const newestPattern = /(bài viết mới|mới nhất|new posts|most recent)/i;
                const options = Array.from(document.querySelectorAll('div[role=""menuitem""], div[role=""menuitemradio""], span'));
                for (const opt of options) {
                    const txt = (opt.innerText || '').trim();
                    if (txt.length > 40) continue;
                    if (newestPattern.test(txt)) {
                        opt.click();
                        return true;
                    }
                }
                return false;
            }");

            if (picked)
            {
                await page.WaitForTimeoutAsync(1800);
            }
        }
        catch
        {
            // Bỏ qua nếu Facebook không hiển thị bộ chọn sắp xếp nhóm
        }
    }

    private static async Task TrySelectNewestCommentsSortAsync(IPage page, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            var opened = await page.EvaluateAsync<bool>(@"() => {
                const triggerPattern = /^(phù hợp nhất|bình luận hàng đầu|most relevant|top comments)$/i;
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
                const newestPattern = /^(mới nhất|newest|tất cả bình luận|all comments)$/i;
                const options = Array.from(document.querySelectorAll('div[role=""menuitem""], div[role=""menuitemradio""], span'));
                for (const opt of options) {
                    const txt = (opt.innerText || '').trim();
                    if (newestPattern.test(txt)) {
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
