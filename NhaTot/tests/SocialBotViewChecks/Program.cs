using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NhaTot.Domain.Entities;
using NhaTot.Web.Areas.Admin.Controllers;
using NhaTot.Web.Areas.Admin.Models;
using NhaTot.Web.Models;

var webRoot = Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    ApplicationName = typeof(SocialBotController).Assembly.GetName().Name,
    ContentRootPath = webRoot
});
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(SocialBotController).Assembly);
builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
foreach (var registration in builder.Services.Where(x => x.ServiceType == typeof(IHostedService)
    && x.ImplementationType?.Name == "DataProtectionHostedService").ToArray()) builder.Services.Remove(registration);
builder.Logging.ClearProviders();
await using var app = builder.Build();
app.MapControllerRoute("areas", "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");
app.Urls.Add("http://127.0.0.1:0");
await app.StartAsync();
using var scope = app.Services.CreateScope();

async Task<string> Render<T>(string action, T model, Action<ViewDataDictionary<T>>? configureViewData = null)
{
    var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
    http.Request.Scheme = "https";
    http.Request.Host = new HostString("localhost");
    http.Request.RouteValues = new RouteValueDictionary(new { area = "Admin", controller = "SocialBot", action });
    http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(), "view-check"));
    var route = new RouteData();
    route.Values["area"] = "Admin";
    route.Values["controller"] = "SocialBot";
    route.Values["action"] = action;
    var descriptor = new ControllerActionDescriptor
    {
        ControllerName = "SocialBot",
        ActionName = action,
        RouteValues = new Dictionary<string, string?> { ["area"] = "Admin", ["controller"] = "SocialBot", ["action"] = action }
    };
    var context = new ActionContext(http, route, descriptor);
    var engine = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>();
    var found = engine.GetView(null, $"/Areas/Admin/Views/SocialBot/{action}.cshtml", true);
    if (!found.Success) throw new Exception("View missing: " + action);
    var data = new ViewDataDictionary<T>(scope.ServiceProvider.GetRequiredService<IModelMetadataProvider>(), new ModelStateDictionary()) { Model = model };
    data["TongSoNguon"] = 1;
    data["SoNguonHoatDong"] = 1;
    data["TongSoBaiCao"] = 0;
    data["CurrentKetQua"] = "ALL";
    data["Schedule"] = new LichCaoDuLieu { Id = 1 };
    configureViewData?.Invoke(data);
    using var writer = new StringWriter();
    await found.View.RenderAsync(new ViewContext(context, found.View, data,
        new TempDataDictionary(http, scope.ServiceProvider.GetRequiredService<ITempDataProvider>()), writer, new HtmlHelperOptions()));
    return writer.ToString();
}

var ketNoiPath = Path.Combine(webRoot, "Areas", "Admin", "Views", "SocialBot", "KetNoi.cshtml");
if (File.Exists(ketNoiPath)) throw new Exception("Legacy KetNoi.cshtml must not exist");

var index = await Render("Index", new[] { new NguonDuLieu { MaNguon = 1, TenNguon = "Nhà O'Brien", TrangThai = "ACTIVE" } }.AsEnumerable());
if (index.Contains("asp-action=") || index.Contains("asp-append-version=") || index.Contains("src=\"~/"))
    throw new Exception("Tag helpers were not applied");
if (!index.Contains("href=\"/Admin/SocialBot/ToolCaoDuLieu\"")
    || !index.Contains("href=\"/Admin/SocialBot/SocialIntake\"")
    || !index.Contains("href=\"/Admin/SocialBot/DuLieu\"")
    || !index.Contains("href=\"/Admin/SocialBot/LichCao\"")
    || !index.Contains("href=\"/Admin/SocialBot/NhatKyXuLy\"")
    || !index.Contains("src=\"/lib/bootstrap/dist/js/bootstrap.bundle.min.js\""))
    throw new Exception("Admin links/scripts unresolved on Index");
if (index.Contains("KetNoi", StringComparison.OrdinalIgnoreCase)
    || index.Contains("Apify", StringComparison.OrdinalIgnoreCase)
    || index.Contains("ToolCaoData", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Residual Apify/KetNoi/ToolCaoData reference found on Index");
if (index.Contains("onclick=\"confirmDelete(1, '") || !index.Contains("data-source-name="))
    throw new Exception("Source name embedded in JavaScript");

var crawlTool = await Render<object?>("ToolCaoDuLieu", null, data =>
{
    data["Sources"] = Array.Empty<NguonDuLieu>();
    data["RecentRuns"] = Array.Empty<CrawlRun>();
    data["RecentJobs"] = Array.Empty<CrawlJob>();
});
if (!crawlTool.Contains("src=\"/js/socialbot-crawl.js?v=") || !crawlTool.Contains("id=\"crawlRunNow\""))
    throw new Exception("ToolCaoDuLieu missing crawler script or RunNow button");

var crawlJsPath = Path.Combine(webRoot, "wwwroot", "js", "socialbot-crawl.js");
var crawlJs = await File.ReadAllTextAsync(crawlJsPath);
if (!crawlJs.Contains("/Admin/SocialBot/RunNow") || crawlJs.Contains("StartCrawl", StringComparison.OrdinalIgnoreCase))
    throw new Exception("socialbot-crawl.js must target /Admin/SocialBot/RunNow and not StartCrawl");

var intake = await Render("SocialIntake", new SocialIntakeModel());
if (!intake.Contains("action=\"/Admin/SocialBot/SocialIntake\"")
    || !intake.Contains("name=\"__RequestVerificationToken\"")
    || !intake.Contains("name=\"OriginalUrl\"")
    || !intake.Contains("name=\"AllowContactShare\"")
    || !intake.Contains("name=\"Content\""))
    throw new Exception("SocialIntake form fields or antiforgery token missing");

var rawData = await Render("DuLieu", new[]
{
    new DuLieuThuThap { MaDuLieu = 1, TieuDe = "Cần mua đất TP Vinh", NoiDungGoc = "Cần mua đất TP Vinh giá 2 tỷ", LoaiNoiDungDaDuyet = "DEMAND", LoaiGiaoDichDaDuyet = "BAN", TrangThaiXuLy = "EXTRACTED" }
}.AsEnumerable(), data =>
{
    data["Pagination"] = new PaginationViewModel(1, 25, 1);
});
var rawDataDecoded = System.Net.WebUtility.HtmlDecode(rawData);
if (rawDataDecoded.Contains("Tool Cào Facebook") || !rawDataDecoded.Contains("Bài do người dùng chia sẻ"))
    throw new Exception("DuLieu view must label social items as 'Bài do người dùng chia sẻ'");

var logs = await Render("NhatKyXuLy", Array.Empty<LichSuXuLyDuLieu>().AsEnumerable());
if (!logs.Contains("action=\"/Admin/SocialBot/NhatKyXuLy\""))
    throw new Exception("Log filter action missing");

var schedule = await Render("LichCao", new CrawlScheduleModel());
if (!schedule.Contains("action=\"/Admin/SocialBot/LichCao\"") || !schedule.Contains("name=\"IntervalMinutes\""))
    throw new Exception("Schedule form not bound");

var review = await Render("Duyet", new CrawlReviewModel { Id = 1, Title = "Test" });
if (!review.Contains("action=\"/Admin/SocialBot/Duyet\"")
    || !review.Contains("name=\"PropertyTypeId\"")
    || !review.Contains("name=\"WardId\"")
    || !review.Contains("name=\"ContentType\"")
    || !review.Contains("name=\"TransactionType\""))
    throw new Exception("Review form fields not bound");

Console.WriteLine("SocialBot rendered HTML checks passed: Index, ToolCaoDuLieu, SocialIntake, DuLieu, NhatKyXuLy, LichCao, Duyet, and RunNow JS.");
