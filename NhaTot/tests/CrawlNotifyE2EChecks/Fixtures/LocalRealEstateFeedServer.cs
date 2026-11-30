using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CrawlNotifyE2EChecks.Fixtures;

public sealed record RecordedFeedRequest(
    string Method,
    string Path,
    string Query,
    DateTime TimestampUtc);

public sealed record FeedListingItem
{
    public required string Slug { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required decimal PriceVnd { get; init; }
    public required string PriceText { get; init; }
    public decimal? AreaM2 { get; init; }
    public required string TransactionType { get; init; }
    public required string PropertyType { get; init; }
    public required string Province { get; init; }
    public required string District { get; init; }
    public required string Ward { get; init; }
    public string? Phone { get; init; }
    public DateTime PublishedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class LocalRealEstateFeedServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<RecordedFeedRequest> _requests = new();
    private readonly ConcurrentDictionary<string, FeedListingItem> _listings = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _priceLock = new();
    private int _rateLimitHits;

    private LocalRealEstateFeedServer(WebApplication app, string baseUrl)
    {
        _app = app;
        BaseUrl = baseUrl.TrimEnd('/');
        SeedDefaultListings();
    }

    public string BaseUrl { get; }
    public int Port => new Uri(BaseUrl).Port;

    public static async Task<LocalRealEstateFeedServer> StartAsync(CancellationToken ct = default)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();

        // Placeholder replaced right after StartAsync resolves ephemeral port
        LocalRealEstateFeedServer? instance = null;

        app.Use(async (ctx, next) =>
        {
            if (instance is not null && !ctx.Request.Path.StartsWithSegments("/_control", StringComparison.OrdinalIgnoreCase))
            {
                instance._requests.Enqueue(new RecordedFeedRequest(
                    ctx.Request.Method,
                    ctx.Request.Path.Value ?? "/",
                    ctx.Request.QueryString.Value ?? string.Empty,
                    DateTime.UtcNow));
            }
            await next();
        });

        app.MapGet("/feed/index.html", (HttpContext ctx) =>
        {
            var self = instance!;
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang=\"vi\"><head><meta charset=\"utf-8\"/><title>Nguồn tin BĐS Nghệ An - Hà Tĩnh</title></head><body>");
            sb.AppendLine("<h1>Danh sách tin BĐS Nghệ An &amp; Hà Tĩnh</h1><ul class=\"listing-feed\">");
            foreach (var item in self.GetOrderedListings())
            {
                var url = $"{self.BaseUrl}/listings/{Uri.EscapeDataString(item.Slug)}";
                sb.AppendLine($"  <li><a href=\"{WebUtility.HtmlEncode(url)}\">{WebUtility.HtmlEncode(item.Title)}</a> - <span>{WebUtility.HtmlEncode(item.PriceText)}</span></li>");
            }
            sb.AppendLine("</ul></body></html>");
            return Results.Content(sb.ToString(), "text/html; charset=utf-8");
        });

        app.MapGet("/feed/rss.xml", () =>
        {
            var self = instance!;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine("<rss version=\"2.0\"><channel>");
            sb.AppendLine("  <title>NhaTot Local Real Estate Feed</title>");
            sb.AppendLine($"  <link>{SecurityEscapeXml(self.BaseUrl)}/feed/index.html</link>");
            sb.AppendLine("  <description>Public real estate listings for Nghe An and Ha Tinh</description>");
            foreach (var item in self.GetOrderedListings())
            {
                var url = $"{self.BaseUrl}/listings/{Uri.EscapeDataString(item.Slug)}";
                sb.AppendLine("  <item>");
                sb.AppendLine($"    <title>{SecurityEscapeXml(item.Title)}</title>");
                sb.AppendLine($"    <link>{SecurityEscapeXml(url)}</link>");
                sb.AppendLine($"    <guid>{SecurityEscapeXml(url)}</guid>");
                sb.AppendLine($"    <description>{SecurityEscapeXml(item.Description)}</description>");
                sb.AppendLine($"    <pubDate>{item.PublishedAtUtc.ToString("R", CultureInfo.InvariantCulture)}</pubDate>");
                sb.AppendLine("  </item>");
            }
            sb.AppendLine("</channel></rss>");
            return Results.Content(sb.ToString(), "application/rss+xml; charset=utf-8");
        });

        app.MapGet("/feed/sitemap.xml", () =>
        {
            var self = instance!;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">");
            foreach (var item in self.GetOrderedListings())
            {
                var url = $"{self.BaseUrl}/listings/{Uri.EscapeDataString(item.Slug)}";
                sb.AppendLine("  <url>");
                sb.AppendLine($"    <loc>{SecurityEscapeXml(url)}</loc>");
                sb.AppendLine($"    <lastmod>{item.PublishedAtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}</lastmod>");
                sb.AppendLine("  </url>");
            }
            sb.AppendLine("</urlset>");
            return Results.Content(sb.ToString(), "application/xml; charset=utf-8");
        });

        app.MapGet("/feed/listings.json", () =>
        {
            var self = instance!;
            var payload = self.GetOrderedListings().Select(item => new
            {
                slug = item.Slug,
                url = $"{self.BaseUrl}/listings/{Uri.EscapeDataString(item.Slug)}",
                title = item.Title,
                description = item.Description,
                priceVnd = item.PriceVnd,
                priceText = item.PriceText,
                areaM2 = item.AreaM2,
                transactionType = item.TransactionType,
                propertyType = item.PropertyType,
                province = item.Province,
                district = item.District,
                ward = item.Ward,
                phone = item.Phone,
                publishedAtUtc = item.PublishedAtUtc
            });
            return Results.Json(payload);
        });

        app.MapGet("/listings/empty-200", () =>
            Results.Content("<!DOCTYPE html><html><head><title>Đang tải</title></head><body><div>Loading...</div></body></html>", "text/html; charset=utf-8"));

        app.MapGet("/listings/login-wall", (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            return ctx.Response.WriteAsync(
                "<!DOCTYPE html><html><body><h1>Đăng nhập để xem tin</h1>" +
                "<form action=\"/login\" method=\"post\"><input name=\"username\"/><input name=\"captcha\"/><p>Vui lòng xác minh CAPTCHA</p></form></body></html>");
        });

        app.MapGet("/listings/off-domain-redirect", (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = StatusCodes.Status302Found;
            ctx.Response.Headers.Location = "http://evil-external.invalid/trap";
            return Task.CompletedTask;
        });

        app.MapGet("/listings/{slug}", (string slug) =>
        {
            var self = instance!;
            if (!self._listings.TryGetValue(slug, out var item))
            {
                return Results.NotFound(new { error = "Listing not found", slug });
            }

            var detailUrl = $"{self.BaseUrl}/listings/{Uri.EscapeDataString(item.Slug)}";
            var jsonLd = JsonSerializer.Serialize(new
            {
                @context = "https://schema.org",
                @type = "RealEstateListing",
                name = item.Title,
                description = item.Description,
                url = detailUrl,
                offers = new
                {
                    @type = "Offer",
                    price = item.PriceVnd,
                    priceCurrency = "VND"
                },
                floorSize = item.AreaM2.HasValue
                    ? new { @type = "QuantitativeValue", value = item.AreaM2.Value, unitCode = "MTK" }
                    : null,
                address = new
                {
                    @type = "PostalAddress",
                    streetAddress = item.Ward,
                    addressLocality = item.District,
                    addressRegion = item.Province,
                    addressCountry = "VN"
                }
            });

            var phoneHtml = string.IsNullOrWhiteSpace(item.Phone)
                ? string.Empty
                : $"<p class=\"contact\">Liên hệ: <span class=\"phone\">{WebUtility.HtmlEncode(item.Phone)}</span></p>";

            var areaHtml = item.AreaM2.HasValue
                ? $"<span class=\"area\">{item.AreaM2.Value.ToString("0.##", CultureInfo.InvariantCulture)} m2</span>"
                : string.Empty;

            var html = $"""
                <!DOCTYPE html>
                <html lang="vi">
                <head>
                  <meta charset="utf-8" />
                  <title>{WebUtility.HtmlEncode(item.Title)}</title>
                  <script type="application/ld+json">{jsonLd}</script>
                </head>
                <body>
                  <article class="listing-detail">
                    <h1>{WebUtility.HtmlEncode(item.Title)}</h1>
                    <div class="meta">
                      <span class="tx">{WebUtility.HtmlEncode(item.TransactionType)}</span>
                      <span class="type">{WebUtility.HtmlEncode(item.PropertyType)}</span>
                      <span class="price">{WebUtility.HtmlEncode(item.PriceText)}</span>
                      {areaHtml}
                    </div>
                    <p class="address">{WebUtility.HtmlEncode(item.Ward)}, {WebUtility.HtmlEncode(item.District)}, {WebUtility.HtmlEncode(item.Province)}</p>
                    <div class="description">{WebUtility.HtmlEncode(item.Description)}</div>
                    {phoneHtml}
                  </article>
                </body>
                </html>
                """;
            return Results.Content(html, "text/html; charset=utf-8");
        });

        app.MapGet("/feed/captcha", (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.Headers["Cf-Mitigated"] = "challenge";
            ctx.Response.ContentType = "text/html; charset=utf-8";
            return ctx.Response.WriteAsync("<!DOCTYPE html><html><body><h1>Attention Required! | Cloudflare CAPTCHA</h1></body></html>");
        });

        app.MapGet("/feed/rate-limit", (HttpContext ctx) =>
        {
            var self = instance!;
            var hit = Interlocked.Increment(ref self._rateLimitHits);
            if (hit == 1)
            {
                ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                ctx.Response.Headers["Retry-After"] = "1";
                return ctx.Response.WriteAsync("Too Many Requests");
            }

            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            var firstUrl = $"{self.BaseUrl}/listings/vinh-hung-dung-dat-nen-2ty3";
            return ctx.Response.WriteAsync($"<!DOCTYPE html><html><body><a href=\"{WebUtility.HtmlEncode(firstUrl)}\">Tin sau rate-limit</a></body></html>");
        });

        app.MapPost("/_control/set-price/{slug}", (string slug, decimal price, string? priceText) =>
        {
            var self = instance!;
            if (!self.TryUpdatePriceInternal(slug, price, priceText, out var updated) || updated is null)
            {
                return Results.NotFound(new { ok = false, error = "Listing not found", slug });
            }

            return Results.Json(new { ok = true, slug = updated.Slug, priceVnd = updated.PriceVnd, priceText = updated.PriceText });
        });

        app.MapGet("/_control/requests", () =>
        {
            var self = instance!;
            return Results.Json(self._requests.ToArray());
        });

        app.MapPost("/_control/reset-requests", () =>
        {
            var self = instance!;
            self.ClearRequests();
            return Results.Json(new { ok = true });
        });

        app.MapPost("/_control/reset-rate-limit", () =>
        {
            var self = instance!;
            Interlocked.Exchange(ref self._rateLimitHits, 0);
            return Results.Json(new { ok = true });
        });

        await app.StartAsync(ct);

        var addresses = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses;
        var address = addresses?.FirstOrDefault()
            ?? throw new InvalidOperationException("Failed to bind LocalRealEstateFeedServer to an ephemeral port.");

        instance = new LocalRealEstateFeedServer(app, address);
        return instance;
    }

    public IReadOnlyList<RecordedFeedRequest> GetRequests() => _requests.ToArray();

    public void ClearRequests()
    {
        while (_requests.TryDequeue(out _))
        {
        }
    }

    public void ResetRateLimit() => Interlocked.Exchange(ref _rateLimitHits, 0);

    public void UpsertListing(FeedListingItem item)
    {
        lock (_priceLock)
        {
            _listings[item.Slug] = item;
        }
    }

    public bool TrySetPrice(string slug, decimal priceVnd, string? priceText = null) =>
        TryUpdatePriceInternal(slug, priceVnd, priceText, out _);

    private bool TryUpdatePriceInternal(string slug, decimal priceVnd, string? priceText, out FeedListingItem? updated)
    {
        lock (_priceLock)
        {
            if (!_listings.TryGetValue(slug, out var existing))
            {
                updated = null;
                return false;
            }

            var resolvedPriceText = string.IsNullOrWhiteSpace(priceText)
                ? FormatVietnamesePrice(priceVnd, existing.TransactionType)
                : priceText;

            updated = existing with
            {
                PriceVnd = priceVnd,
                PriceText = resolvedPriceText,
                Description = $"{existing.Title} - Cập nhật giá mới {resolvedPriceText} tại {existing.Ward}, {existing.District}, {existing.Province}."
            };
            _listings[slug] = updated;
            return true;
        }
    }

    public void ResetToDefaultListings()
    {
        lock (_priceLock)
        {
            _listings.Clear();
            SeedDefaultListings();
        }
        ClearRequests();
        ResetRateLimit();
    }

    public string GetListingUrl(string slug) => $"{BaseUrl}/listings/{Uri.EscapeDataString(slug)}";

    private IReadOnlyList<FeedListingItem> GetOrderedListings() =>
        _listings.Values.OrderBy(x => x.Slug, StringComparer.OrdinalIgnoreCase).ToArray();

    private void SeedDefaultListings()
    {
        UpsertListing(new FeedListingItem
        {
            Slug = "vinh-hung-dung-dat-nen-2ty3",
            Title = "Bán đất nền phường Hưng Dũng, TP Vinh, Nghệ An - 120m2 - 2.3 tỷ",
            Description = "Bán đất nền chính chủ tại phường Hưng Dũng, Thành phố Vinh, Nghệ An. Diện tích 120m2, đường rộng 9m, sổ đỏ lâu dài, giá 2.3 tỷ.",
            PriceVnd = 2_300_000_000m,
            PriceText = "2.3 tỷ",
            AreaM2 = 120m,
            TransactionType = "BAN",
            PropertyType = "Đất nền",
            Province = "Nghệ An",
            District = "Thành phố Vinh",
            Ward = "Phường Hưng Dũng",
            Phone = "0912345678"
        });

        UpsertListing(new FeedListingItem
        {
            Slug = "cua-lo-nha-2-tang-2ty8",
            Title = "Bán nhà 2 tầng Thị xã Cửa Lò, Nghệ An - 120m2 - 2.8 tỷ",
            Description = "Bán nhà 2 tầng gần biển tại Thị xã Cửa Lò, Nghệ An. Diện tích 120m2, 3 phòng ngủ, pháp lý sổ hồng, giá 2.8 tỷ.",
            PriceVnd = 2_800_000_000m,
            PriceText = "2.8 tỷ",
            AreaM2 = 120m,
            TransactionType = "BAN",
            PropertyType = "Nhà",
            Province = "Nghệ An",
            District = "Thị xã Cửa Lò",
            Ward = "Phường Cửa Lò",
            Phone = "0987654321"
        });

        UpsertListing(new FeedListingItem
        {
            Slug = "ha-tinh-thanh-sen-nha-3ty",
            Title = "Bán nhà phường Thành Sen, TP Hà Tĩnh - 110m2 - 3 tỷ",
            Description = "Bán nhà trung tâm phường Thành Sen, Thành phố Hà Tĩnh, Hà Tĩnh. Diện tích 110m2, giá 3 tỷ, sổ đỏ chính chủ.",
            PriceVnd = 3_000_000_000m,
            PriceText = "3 tỷ",
            AreaM2 = 110m,
            TransactionType = "BAN",
            PropertyType = "Nhà",
            Province = "Hà Tĩnh",
            District = "Thành phố Hà Tĩnh",
            Ward = "Phường Thành Sen",
            Phone = "0901234567"
        });

        UpsertListing(new FeedListingItem
        {
            Slug = "ha-tinh-can-ho-cho-thue-7tr",
            Title = "Cho thuê căn hộ TP Hà Tĩnh - 65m2 - 7 triệu/tháng",
            Description = "Cho thuê căn hộ chung cư đầy đủ nội thất tại Thành phố Hà Tĩnh, Hà Tĩnh. Diện tích 65m2, giá thuê 7 triệu/tháng.",
            PriceVnd = 7_000_000m,
            PriceText = "7 triệu/tháng",
            AreaM2 = 65m,
            TransactionType = "CHO_THUE",
            PropertyType = "Căn hộ",
            Province = "Hà Tĩnh",
            District = "Thành phố Hà Tĩnh",
            Ward = "Phường Thành Sen",
            Phone = "0911223344"
        });

        UpsertListing(new FeedListingItem
        {
            Slug = "vinh-hung-binh-no-phone",
            Title = "Bán đất phường Hưng Bình, TP Vinh, Nghệ An - 100m2 - 1.9 tỷ",
            Description = "Cần bán lô đất phường Hưng Bình, TP Vinh, Nghệ An, diện tích 100m2, giá 1.9 tỷ.",
            PriceVnd = 1_900_000_000m,
            PriceText = "1.9 tỷ",
            AreaM2 = 100m,
            TransactionType = "BAN",
            PropertyType = "Đất nền",
            Province = "Nghệ An",
            District = "Thành phố Vinh",
            Ward = "Phường Hưng Bình",
            Phone = null
        });
    }

    private static string FormatVietnamesePrice(decimal priceVnd, string tx)
    {
        if (tx == "CHO_THUE" && priceVnd < 100_000_000m)
        {
            return $"{(priceVnd / 1_000_000m).ToString("0.##", CultureInfo.InvariantCulture)} triệu/tháng";
        }
        if (priceVnd >= 1_000_000_000m)
        {
            return $"{(priceVnd / 1_000_000_000m).ToString("0.##", CultureInfo.InvariantCulture)} tỷ";
        }
        return $"{(priceVnd / 1_000_000m).ToString("0.##", CultureInfo.InvariantCulture)} triệu";
    }

    private static string SecurityEscapeXml(string value) =>
        System.Security.SecurityElement.Escape(value) ?? string.Empty;

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
