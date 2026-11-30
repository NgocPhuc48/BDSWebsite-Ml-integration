using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrawlNotifyE2EChecks.Drivers;

public enum ActorRole
{
    Anonymous,
    Buyer1,
    Buyer2,
    Seller1,
    Seller2,
    Admin
}

public sealed record HttpStepResponse(
    HttpStatusCode StatusCode,
    Uri? FinalUri,
    string Body,
    IReadOnlyDictionary<string, string> Headers);

public sealed record BuyerTargetCreateRequest(
    int MaLoaiBds,
    int MaTinh,
    int? MaQuanHuyen,
    int? MaPhuongXa,
    string LoaiGiaoDich,
    decimal? NganSachMinVnd,
    decimal NganSachMaxVnd,
    decimal? DienTichMin,
    bool EmailNotificationsEnabled = true);

public sealed record SellerListingCreateRequest(
    string TieuDe,
    string MoTa,
    decimal GiaRaoVnd,
    string LoaiGiaoDich,
    int MaLoaiBds,
    int MaTinh,
    int MaQuanHuyen,
    int MaPhuongXa,
    decimal DienTichDatM2,
    bool ReceiveDemandNotifications = true);

public sealed class NhaTotAppDriver : IDisposable
{
    private readonly Uri _baseUri;
    private readonly Dictionary<ActorRole, ActorSession> _sessions = new();

    public NhaTotAppDriver(string baseUrl)
    {
        _baseUri = new Uri(baseUrl.TrimEnd('/') + "/");
    }

    public void DisposeActor(ActorRole role)
    {
        if (_sessions.Remove(role, out var session))
        {
            session.Dispose();
        }
    }

    public ActorSession GetSession(ActorRole role)
    {
        if (!_sessions.TryGetValue(role, out var session))
        {
            session = new ActorSession(_baseUri);
            _sessions[role] = session;
        }
        return session;
    }

    public static string? ExtractAntiForgeryToken(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return null;
        }

        // Attribute order 1: name="__RequestVerificationToken" ... value="..."
        var m1 = Regex.Match(
            html,
            @"<input\b[^>]*\bname\s*=\s*[""']__RequestVerificationToken[""'][^>]*\bvalue\s*=\s*[""']([^""']+)[""']",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (m1.Success)
        {
            return WebUtility.HtmlDecode(m1.Groups[1].Value);
        }

        // Attribute order 2: value="..." ... name="__RequestVerificationToken"
        var m2 = Regex.Match(
            html,
            @"<input\b[^>]*\bvalue\s*=\s*[""']([^""']+)[""'][^>]*\bname\s*=\s*[""']__RequestVerificationToken[""']",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (m2.Success)
        {
            return WebUtility.HtmlDecode(m2.Groups[1].Value);
        }

        return null;
    }

    public static IReadOnlyList<string> DiscoverFormActions(string html)
    {
        var matches = Regex.Matches(html, @"<form\b[^>]*\baction\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        return matches.Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static IReadOnlyList<string> DiscoverLinks(string html, string? containsFilter = null)
    {
        var matches = Regex.Matches(html, @"<a\b[^>]*\bhref\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        var links = matches.Select(m => WebUtility.HtmlDecode(m.Groups[1].Value));
        if (!string.IsNullOrWhiteSpace(containsFilter))
        {
            links = links.Where(l => l.Contains(containsFilter, StringComparison.OrdinalIgnoreCase));
        }
        return links.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<HttpStepResponse> GetAsync(ActorRole role, string relativeOrAbsoluteUrl, CancellationToken ct = default)
    {
        var session = GetSession(role);
        using var resp = await session.Client.GetAsync(relativeOrAbsoluteUrl, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return ToStepResponse(resp, body);
    }

    public async Task<HttpStepResponse> GetNoRedirectAsync(ActorRole role, string relativeOrAbsoluteUrl, CancellationToken ct = default)
    {
        var session = GetSession(role);
        using var resp = await session.NoRedirectClient.GetAsync(relativeOrAbsoluteUrl, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return ToStepResponse(resp, body);
    }

    public async Task<HttpStepResponse> PostFormAsync(
        ActorRole role,
        string formPageUrl,
        string? postUrlOverride,
        IDictionary<string, string> fields,
        CancellationToken ct = default)
    {
        var session = GetSession(role);
        var getResp = await session.Client.GetAsync(formPageUrl, ct);
        var formHtml = await getResp.Content.ReadAsStringAsync(ct);
        var token = ExtractAntiForgeryToken(formHtml);

        var payload = new Dictionary<string, string>(fields, StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(token))
        {
            payload["__RequestVerificationToken"] = token;
        }

        using var content = new FormUrlEncodedContent(payload);
        var target = string.IsNullOrWhiteSpace(postUrlOverride) ? formPageUrl : postUrlOverride;
        using var resp = await session.Client.PostAsync(target, content, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return ToStepResponse(resp, body);
    }

    public async Task<HttpStepResponse> PostJsonAsync(
        ActorRole role,
        string? csrfSourcePageUrl,
        string postUrl,
        object bodyObj,
        CancellationToken ct = default)
    {
        var session = GetSession(role);
        string? token = null;
        if (!string.IsNullOrWhiteSpace(csrfSourcePageUrl))
        {
            var pageResp = await session.Client.GetAsync(csrfSourcePageUrl, ct);
            var pageHtml = await pageResp.Content.ReadAsStringAsync(ct);
            token = ExtractAntiForgeryToken(pageHtml);
        }

        var json = JsonSerializer.Serialize(bodyObj);
        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrEmpty(token))
        {
            req.Headers.TryAddWithoutValidation("RequestVerificationToken", token);
        }

        using var resp = await session.Client.SendAsync(req, ct);
        var respBody = await resp.Content.ReadAsStringAsync(ct);
        return ToStepResponse(resp, respBody);
    }

    public async Task<bool> RegisterAndLoginAsync(
        ActorRole role,
        string fullName,
        string email,
        string phone,
        string password,
        int vaiTro = 1,
        CancellationToken ct = default)
    {
        await PostFormAsync(
            role,
            "/TaiKhoan/DangKy",
            "/TaiKhoan/DangKy",
            new Dictionary<string, string>
            {
                ["HoTen"] = fullName,
                ["Email"] = email,
                ["SoDienThoai"] = phone,
                ["VaiTro"] = vaiTro.ToString(CultureInfo.InvariantCulture),
                ["MatKhau"] = password,
                ["XacNhanMatKhau"] = password
            },
            ct);

        return await LoginAsync(role, email, password, ct);
    }

    public async Task<bool> LoginAsync(ActorRole role, string emailOrPhone, string password, CancellationToken ct = default)
    {
        var resp = await PostFormAsync(
            role,
            "/TaiKhoan/DangNhap",
            "/TaiKhoan/DangNhap",
            new Dictionary<string, string>
            {
                ["EmailHoacSdt"] = emailOrPhone,
                ["MatKhau"] = password,
                ["GhiNhoDangNhap"] = "false"
            },
            ct);

        var cookies = GetSession(role).Cookies.GetCookies(_baseUri);
        return cookies.Cast<Cookie>().Any(c => c.Name.Contains("AspNetCore.Cookies", StringComparison.OrdinalIgnoreCase))
               || (resp.StatusCode == HttpStatusCode.OK && !resp.FinalUri!.AbsolutePath.Contains("DangNhap", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<HttpStepResponse> TopUpWalletAsync(ActorRole role, decimal amount, CancellationToken ct = default)
    {
        return await PostJsonAsync(
            role,
            "/NguoiDung/QuanLyVi",
            "/NguoiDung/NapTienTest",
            new { SoDiem = amount, GhiChu = "E2E Test TopUp" },
            ct);
    }

    public async Task<HttpStepResponse> UpgradeToProAsync(ActorRole role, bool autoRenew = false, CancellationToken ct = default)
    {
        return await PostFormAsync(
            role,
            "/GoiDichVu",
            "/GoiDichVu/NangCapPro",
            new Dictionary<string, string>
            {
                ["tuDongGiaHan"] = autoRenew ? "true" : "false"
            },
            ct);
    }

    public async Task<(long? TargetId, HttpStepResponse Response)> CreateBuyerTargetAsync(
        ActorRole role,
        BuyerTargetCreateRequest req,
        CancellationToken ct = default)
    {
        var bayGiaPage = await GetAsync(role, "/BayGia", ct);
        var fields = new Dictionary<string, string>
        {
            ["FormTao.MaLoaiBds"] = req.MaLoaiBds.ToString(CultureInfo.InvariantCulture),
            ["FormTao.MaTinh"] = req.MaTinh.ToString(CultureInfo.InvariantCulture),
            ["FormTao.LoaiGiaoDich"] = req.LoaiGiaoDich,
            ["FormTao.NganSachMaxVnd"] = req.NganSachMaxVnd.ToString("0.##", CultureInfo.InvariantCulture)
        };
        if (req.MaQuanHuyen.HasValue)
        {
            fields["FormTao.MaQuanHuyen"] = req.MaQuanHuyen.Value.ToString(CultureInfo.InvariantCulture);
        }
        if (req.MaPhuongXa.HasValue)
        {
            fields["FormTao.MaPhuongXa"] = req.MaPhuongXa.Value.ToString(CultureInfo.InvariantCulture);
        }
        if (req.NganSachMinVnd.HasValue)
        {
            fields["FormTao.NganSachMinVnd"] = req.NganSachMinVnd.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }
        if (req.DienTichMin.HasValue)
        {
            fields["FormTao.DienTichMin"] = req.DienTichMin.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // Discover optional M3 email opt-in checkbox name dynamically
        if (bayGiaPage.Body.Contains("EmailNotificationsEnabled", StringComparison.OrdinalIgnoreCase))
        {
            var fieldName = bayGiaPage.Body.Contains("FormTao.EmailNotificationsEnabled", StringComparison.OrdinalIgnoreCase)
                ? "FormTao.EmailNotificationsEnabled"
                : "EmailNotificationsEnabled";
            fields[fieldName] = req.EmailNotificationsEnabled ? "true" : "false";
        }

        var resp = await PostFormAsync(role, "/BayGia", "/BayGia/TaoMucTieu", fields, ct);
        long? targetId = TryParseQueryLong(resp.FinalUri, "targetId");
        return (targetId, resp);
    }

    public async Task<HttpStepResponse> ToggleBuyerEmailOptInAsync(
        ActorRole role,
        long targetId,
        bool enabled,
        CancellationToken ct = default)
    {
        var detail = await GetAsync(role, $"/BayGia/ChiTiet/{targetId}", ct);
        var discovered = DiscoverFormActions(detail.Body)
            .FirstOrDefault(a => a.Contains("Email", StringComparison.OrdinalIgnoreCase)
                              || a.Contains("ThongBao", StringComparison.OrdinalIgnoreCase));
        var postUrl = discovered ?? $"/BayGia/ToggleEmail/{targetId}";
        return await PostFormAsync(
            role,
            $"/BayGia/ChiTiet/{targetId}",
            postUrl,
            new Dictionary<string, string>
            {
                ["id"] = targetId.ToString(CultureInfo.InvariantCulture),
                ["targetId"] = targetId.ToString(CultureInfo.InvariantCulture),
                ["enabled"] = enabled ? "true" : "false",
                ["emailNotificationsEnabled"] = enabled ? "true" : "false"
            },
            ct);
    }

    public async Task<HttpStepResponse> CancelBuyerTargetAsync(ActorRole role, long targetId, CancellationToken ct = default)
    {
        return await PostFormAsync(
            role,
            "/BayGia",
            $"/BayGia/HuyMucTieu/{targetId}",
            new Dictionary<string, string>(),
            ct);
    }

    public async Task<(long? ListingId, HttpStepResponse Response)> CreateSellerListingAsync(
        ActorRole role,
        SellerListingCreateRequest req,
        CancellationToken ct = default)
    {
        var page = await GetAsync(role, "/TinDang/DangTin", ct);
        var fields = new Dictionary<string, string>
        {
            ["TieuDe"] = req.TieuDe,
            ["MoTa"] = req.MoTa,
            ["GiaRaoVnd"] = req.GiaRaoVnd.ToString("0.##", CultureInfo.InvariantCulture),
            ["LoaiGiaoDich"] = req.LoaiGiaoDich,
            ["MaLoaiBds"] = req.MaLoaiBds.ToString(CultureInfo.InvariantCulture),
            ["MaTinh"] = req.MaTinh.ToString(CultureInfo.InvariantCulture),
            ["MaQuanHuyen"] = req.MaQuanHuyen.ToString(CultureInfo.InvariantCulture),
            ["MaPhuongXa"] = req.MaPhuongXa.ToString(CultureInfo.InvariantCulture),
            ["DienTichDatM2"] = req.DienTichDatM2.ToString("0.##", CultureInfo.InvariantCulture),
            ["ViDo"] = "18.6738",
            ["KinhDo"] = "105.6925"
        };

        if (page.Body.Contains("ReceiveDemandNotifications", StringComparison.OrdinalIgnoreCase))
        {
            fields["ReceiveDemandNotifications"] = req.ReceiveDemandNotifications ? "true" : "false";
        }

        var resp = await PostFormAsync(role, "/TinDang/DangTin", "/TinDang/DangTin", fields, ct);
        long? listingId = TryParseLastPathLong(resp.FinalUri, "/TinDang/ChiTiet/");
        return (listingId, resp);
    }

    public async Task<HttpStepResponse> ApproveListingAsync(long listingId, CancellationToken ct = default)
    {
        return await PostJsonAsync(
            ActorRole.Admin,
            "/Admin/KiemDuyetTin",
            $"/Admin/KiemDuyetTin/Approve/{listingId}",
            new { },
            ct);
    }

    public async Task<HttpStepResponse> ToggleSellerReceiveDemandAsync(
        ActorRole role,
        long listingId,
        bool enabled,
        CancellationToken ct = default)
    {
        var manage = await GetAsync(role, "/NguoiDung/QuanLyTin", ct);
        var discovered = DiscoverFormActions(manage.Body)
            .FirstOrDefault(a => a.Contains(listingId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                              && (a.Contains("Demand", StringComparison.OrdinalIgnoreCase)
                                  || a.Contains("NhuCau", StringComparison.OrdinalIgnoreCase)
                                  || a.Contains("Receive", StringComparison.OrdinalIgnoreCase)));
        var postUrl = discovered ?? $"/TinDang/ToggleReceiveDemand/{listingId}";
        return await PostFormAsync(
            role,
            "/NguoiDung/QuanLyTin",
            postUrl,
            new Dictionary<string, string>
            {
                ["id"] = listingId.ToString(CultureInfo.InvariantCulture),
                ["enabled"] = enabled ? "true" : "false"
            },
            ct);
    }

    public async Task<HttpStepResponse> CloseSellerListingAsync(ActorRole role, long listingId, CancellationToken ct = default)
    {
        var manage = await GetAsync(role, "/NguoiDung/QuanLyTin", ct);
        var discovered = DiscoverFormActions(manage.Body)
            .FirstOrDefault(a => a.Contains(listingId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                              && (a.Contains("Close", StringComparison.OrdinalIgnoreCase)
                                  || a.Contains("Dong", StringComparison.OrdinalIgnoreCase)));
        var postUrl = discovered ?? $"/TinDang/CloseListing/{listingId}";
        return await PostFormAsync(
            role,
            "/NguoiDung/QuanLyTin",
            postUrl,
            new Dictionary<string, string> { ["id"] = listingId.ToString(CultureInfo.InvariantCulture) },
            ct);
    }

    public async Task<HttpStepResponse> OpenSellerDemandListAsync(ActorRole role, long listingId, string? explicitUrl = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(explicitUrl))
        {
            return await GetAsync(role, explicitUrl, ct);
        }

        var manage = await GetAsync(role, "/NguoiDung/QuanLyTin", ct);
        var link = DiscoverLinks(manage.Body)
            .FirstOrDefault(l => l.Contains(listingId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                              && (l.Contains("NhuCau", StringComparison.OrdinalIgnoreCase)
                                  || l.Contains("Demand", StringComparison.OrdinalIgnoreCase)));
        return await GetAsync(role, link ?? $"/TinDang/NhuCau/{listingId}", ct);
    }

    public async Task<HttpStepResponse> SaveCrawlSourceAsync(
        int sourceId,
        string name,
        string websiteUrl,
        string allowedDomains,
        string sourceType,
        int minIntervalSeconds,
        string status = "ACTIVE",
        CancellationToken ct = default)
    {
        return await PostJsonAsync(
            ActorRole.Admin,
            "/Admin/SocialBot",
            "/Admin/SocialBot/SaveSource",
            new
            {
                MaNguon = sourceId,
                TenNguon = name,
                DiaChiWebsite = websiteUrl,
                PhamViSuDung = "PUBLIC_WEB",
                GhiChuGiayPhep = "Local E2E test feed",
                TrangThai = status,
                AllowedDomains = allowedDomains,
                SourceType = sourceType,
                MinRequestIntervalSeconds = minIntervalSeconds
            },
            ct);
    }

    public async Task<HttpStepResponse> ToggleCrawlSourceAsync(int sourceId, CancellationToken ct = default)
    {
        return await PostJsonAsync(
            ActorRole.Admin,
            "/Admin/SocialBot",
            $"/Admin/SocialBot/ToggleSource/{sourceId}",
            new { },
            ct);
    }

    public async Task<HttpStepResponse> UpdateCrawlScheduleAsync(
        bool enabled,
        int intervalMinutes,
        int postsPerSource,
        int lookbackDays,
        CancellationToken ct = default)
    {
        return await PostFormAsync(
            ActorRole.Admin,
            "/Admin/SocialBot/LichCao",
            "/Admin/SocialBot/LichCao",
            new Dictionary<string, string>
            {
                ["Enabled"] = enabled ? "true" : "false",
                ["IntervalMinutes"] = intervalMinutes.ToString(CultureInfo.InvariantCulture),
                ["PostsPerSource"] = postsPerSource.ToString(CultureInfo.InvariantCulture),
                ["LookbackDays"] = lookbackDays.ToString(CultureInfo.InvariantCulture)
            },
            ct);
    }

    public async Task<HttpStepResponse> TriggerRunNowAsync(int? sourceId = null, CancellationToken ct = default)
    {
        var index = await GetAsync(ActorRole.Admin, "/Admin/SocialBot", ct);
        var discovered = DiscoverFormActions(index.Body)
            .FirstOrDefault(a => a.Contains("RunNow", StringComparison.OrdinalIgnoreCase)
                              || a.Contains("QuetNgay", StringComparison.OrdinalIgnoreCase));
        var url = discovered ?? "/Admin/SocialBot/RunNow";
        var fields = new Dictionary<string, string>();
        if (sourceId.HasValue)
        {
            fields["sourceId"] = sourceId.Value.ToString(CultureInfo.InvariantCulture);
        }
        return await PostFormAsync(ActorRole.Admin, "/Admin/SocialBot", url, fields, ct);
    }

    public async Task<HttpStepResponse> SubmitSocialDemandIntakeAsync(
        string content,
        string originalUrl,
        bool allowContactShare,
        string? customerName = null,
        string? phone = null,
        string transactionType = "BAN",
        CancellationToken ct = default)
    {
        var index = await GetAsync(ActorRole.Admin, "/Admin/SocialBot", ct);
        var candidatePath = DiscoverLinks(index.Body)
            .Concat(DiscoverFormActions(index.Body))
            .FirstOrDefault(u => u.Contains("SocialIntake", StringComparison.OrdinalIgnoreCase)
                              || u.Contains("NhapMxh", StringComparison.OrdinalIgnoreCase)
                              || u.Contains("SocialDemand", StringComparison.OrdinalIgnoreCase))
            ?? "/Admin/SocialBot/SocialIntake";

        return await PostFormAsync(
            ActorRole.Admin,
            candidatePath,
            candidatePath,
            new Dictionary<string, string>
            {
                ["Content"] = content,
                ["NoiDung"] = content,
                ["OriginalUrl"] = originalUrl,
                ["AllowContactShare"] = allowContactShare ? "true" : "false",
                ["CustomerName"] = customerName ?? "E2E Buyer Lead",
                ["Phone"] = phone ?? "0919998877",
                ["TransactionType"] = transactionType
            },
            ct);
    }

    public async Task<HttpStepResponse> ApproveSocialBotItemAsync(
        long id,
        string title,
        int propertyTypeId,
        string province,
        int? wardId,
        string contentType,
        string transactionType,
        decimal? exactPrice,
        decimal? priceMin,
        decimal? priceMax,
        decimal? area,
        string operation = "APPROVED",
        CancellationToken ct = default)
    {
        var fields = new Dictionary<string, string>
        {
            ["Id"] = id.ToString(CultureInfo.InvariantCulture),
            ["Title"] = title,
            ["PropertyTypeId"] = propertyTypeId.ToString(CultureInfo.InvariantCulture),
            ["Province"] = province,
            ["ContentType"] = contentType,
            ["TransactionType"] = transactionType,
            ["operation"] = operation
        };
        if (wardId.HasValue)
        {
            fields["WardId"] = wardId.Value.ToString(CultureInfo.InvariantCulture);
        }
        if (exactPrice.HasValue)
        {
            fields["ExactPrice"] = exactPrice.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }
        if (priceMin.HasValue)
        {
            fields["PriceMin"] = priceMin.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }
        if (priceMax.HasValue)
        {
            fields["PriceMax"] = priceMax.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }
        if (area.HasValue)
        {
            fields["Area"] = area.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }
        return await PostFormAsync(ActorRole.Admin, $"/Admin/SocialBot/Duyet/{id}", "/Admin/SocialBot/Duyet", fields, ct);
    }

    public async Task<HttpStepResponse> GetAdminEmailDeliveryLogsAsync(CancellationToken ct = default)
    {
        var resp = await GetAsync(ActorRole.Admin, "/Admin/EmailDelivery", ct);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return await GetAsync(ActorRole.Admin, "/Admin/SocialBot/EmailLogs", ct);
        }
        return resp;
    }

    public static async Task<T> WaitForAsync<T>(
        Func<Task<(bool Done, T Value)>> probe,
        TimeSpan timeout,
        TimeSpan? pollInterval = null,
        string? timeoutMessage = null,
        CancellationToken ct = default)
    {
        var interval = pollInterval ?? TimeSpan.FromMilliseconds(250);
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var (done, val) = await probe();
            if (done)
            {
                return val;
            }
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(timeoutMessage ?? $"Timed out after {timeout.TotalSeconds:0.#}s waiting for condition.");
            }
            await Task.Delay(interval, ct);
        }
    }

    private static HttpStepResponse ToStepResponse(HttpResponseMessage resp, string body)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in resp.Headers)
        {
            headers[h.Key] = string.Join(", ", h.Value);
        }
        foreach (var h in resp.Content.Headers)
        {
            headers[h.Key] = string.Join(", ", h.Value);
        }
        return new HttpStepResponse(resp.StatusCode, resp.RequestMessage?.RequestUri, body, headers);
    }

    private static long? TryParseQueryLong(Uri? uri, string paramName)
    {
        if (uri is null || string.IsNullOrEmpty(uri.Query))
        {
            return null;
        }
        var match = Regex.Match(uri.Query, $@"(?:^|[?&]){Regex.Escape(paramName)}=(\d+)", RegexOptions.IgnoreCase);
        return match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
    }

    private static long? TryParseLastPathLong(Uri? uri, string prefix)
    {
        if (uri is null)
        {
            return null;
        }
        var idx = uri.AbsolutePath.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }
        var tail = uri.AbsolutePath[(idx + prefix.Length)..].Trim('/');
        return long.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    public void Dispose()
    {
        foreach (var session in _sessions.Values)
        {
            session.Dispose();
        }
        _sessions.Clear();
    }

    public sealed class ActorSession : IDisposable
    {
        public CookieContainer Cookies { get; } = new();
        public HttpClient Client { get; }
        public HttpClient NoRedirectClient { get; }

        public ActorSession(Uri baseUri)
        {
            var handler = new HttpClientHandler
            {
                CookieContainer = Cookies,
                AllowAutoRedirect = true,
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            };
            Client = new HttpClient(handler)
            {
                BaseAddress = baseUri,
                Timeout = TimeSpan.FromSeconds(30)
            };

            var noRedirectHandler = new HttpClientHandler
            {
                CookieContainer = Cookies,
                AllowAutoRedirect = false,
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            };
            NoRedirectClient = new HttpClient(noRedirectHandler)
            {
                BaseAddress = baseUri,
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        public void Dispose()
        {
            Client.Dispose();
            NoRedirectClient.Dispose();
        }
    }
}
