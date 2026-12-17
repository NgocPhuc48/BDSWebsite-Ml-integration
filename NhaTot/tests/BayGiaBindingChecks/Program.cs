using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using NhaTot.Web.Controllers;
using NhaTot.Web.Models;
using NhaTot.Web.Services;

var builder = WebApplication.CreateBuilder();
builder.Services.AddControllersWithViews();
using var provider = builder.Services.BuildServiceProvider();
var parameter = typeof(BayGiaController).GetMethod("TaoMucTieu")!.GetParameters()[0];
var binding = BindingInfo.GetBindingInfo(parameter.GetCustomAttributes(false))!;
if (binding.BinderModelName != "FormTao") throw new Exception("Action prefix is incorrect");
// vi-VN chạy trước để phát hiện lỗi parse giới hạn ngay lần validation đầu tiên.
foreach (var culture in new[] { "vi-VN", "en-US" })
{
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture;
foreach (var price in new[] { "1000000000", "0", "abc" })
{
    using var scope = provider.CreateScope();
    var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
    var action = new ActionContext(http, new RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor());
    var values = new Dictionary<string, StringValues> {
        ["FormTao.MaLoaiBds"] = "1", ["FormTao.MaTinh"] = "1", ["FormTao.MaQuanHuyen"] = "2",
        ["FormTao.NganSachMaxVnd"] = price, ["FormTao.DienTichMin"] = "80",
        ["FormTao.SoPhongNgu"] = "3", ["FormTao.PhapLy"] = "Sổ đỏ", ["FormTao.LoaiGiaoDich"] = "BAN",
        ["FormTao.EmailNotificationsEnabled"] = "true"
    };
    var metadata = scope.ServiceProvider.GetRequiredService<IModelMetadataProvider>().GetMetadataForType(typeof(TaoMucTieuBayGiaViewModel));
    var binder = scope.ServiceProvider.GetRequiredService<IModelBinderFactory>().CreateBinder(new ModelBinderFactoryContext { Metadata = metadata, BindingInfo = binding, CacheToken = parameter });
    var context = DefaultModelBindingContext.CreateBindingContext(action,
        new FormValueProvider(BindingSource.Form, new FormCollection(values), CultureInfo.InvariantCulture), metadata, binding, "FormTao");
    await binder.BindModelAsync(context);
    var model = (TaoMucTieuBayGiaViewModel)context.Result.Model!;
    scope.ServiceProvider.GetRequiredService<IObjectModelValidator>().Validate(action, null, "FormTao", model);
    if (price == "1000000000")
    {
        if (!action.ModelState.IsValid || model.NganSachMaxVnd != 1000000000m || model.DienTichMin != 80 || model.SoPhongNgu != 3 || model.PhapLy != "Sổ đỏ" || !model.EmailNotificationsEnabled)
            throw new Exception("Valid prefixed form lost values or failed validation");
    }
    else if (action.ModelState.IsValid) throw new Exception("Invalid price accepted");
}
foreach (var type in new[] { typeof(TaoMucTieuBayGiaViewModel), typeof(NhaTot.Web.Areas.Admin.Models.CrawlReviewModel) })
foreach (var property in type.GetProperties())
foreach (var range in property.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.RangeAttribute), false)
    .Cast<System.ComponentModel.DataAnnotations.RangeAttribute>().Where(x => x.OperandType == typeof(decimal)))
{
    var min = decimal.Parse((string)range.Minimum, CultureInfo.InvariantCulture);
    var max = decimal.Parse((string)range.Maximum, CultureInfo.InvariantCulture);
    if (!range.IsValid(min) || !range.IsValid(max) || range.IsValid(min - .01m) || range.IsValid(max + .01m))
        throw new Exception($"Decimal validation bounds failed for {type.Name}.{property.Name} under {culture}");
}
}
Console.WriteLine("Passed vi-VN/en-US: MVC binding of 1 billion and full criteria; invalid prices rejected; decimal boundaries verified for BayGia and Admin review. No wallet changes.");

// --- BayGia >= 80% Recommendation Engine Tests ---
var demandBase = new NhaTot.Web.Services.BayGiaDemandProfile(
    TransactionType: "BAN",
    PropertyTypeId: 9,
    PropertyTypeName: "Đất nền",
    ProvinceId: 1,
    DistrictId: 1,
    WardId: 1,
    MinPrice: 1_500_000_000m,
    MaxPrice: 2_500_000_000m,
    MinArea: 100m,
    Direction: "Đông Nam",
    LegalStatus: "Sổ đỏ",
    MinBedrooms: null,
    MinFrontageM: 5m);

var exactCand = new NhaTot.Web.Services.BayGiaCandidate(
    "TinDang", 101, "BAN", 9, "Đất nền", 1, 1, 1,
    2_200_000_000m, 120m, "DongNam", "Sổ đỏ chính chủ", null, 6m, DateTime.UtcNow);
var exactRes = NhaTot.Web.Services.BayGiaRecommendationEngine.CalculateSimilarity(demandBase, exactCand);
if (exactRes.ScorePercent != 100.0)
    throw new Exception($"Expected 100% for exact match, got {exactRes.ScorePercent}%");

var nearCand = new NhaTot.Web.Services.BayGiaCandidate(
    "TinDang", 102, "BAN", 1, "Đất nền / Đất thổ cư", 1, 1, 2,
    2_625_000_000m, 110m, "DongNam", "Sổ hồng", null, 5m, DateTime.UtcNow.AddDays(-1));
var nearRes = NhaTot.Web.Services.BayGiaRecommendationEngine.CalculateSimilarity(demandBase, nearCand);
if (nearRes.ScorePercent < 80.0 || nearRes.ScorePercent >= 100.0)
    throw new Exception($"Expected near match in [80, 100), got {nearRes.ScorePercent}%");

var lowCand = new NhaTot.Web.Services.BayGiaCandidate(
    "TinDang", 103, "BAN", 7, "Căn hộ", 2, 10, 50,
    4_500_000_000m, 65m, "Tay", "Chờ sổ", null, 3m, DateTime.UtcNow);
var lowRes = NhaTot.Web.Services.BayGiaRecommendationEngine.CalculateSimilarity(demandBase, lowCand);
if (lowRes.ScorePercent >= 80.0)
    throw new Exception($"Expected low match < 80%, got {lowRes.ScorePercent}%");

var wrongTxCand = exactCand with { Id = 104, TransactionType = "CHO_THUE" };
var wrongTxRes = NhaTot.Web.Services.BayGiaRecommendationEngine.CalculateSimilarity(demandBase, wrongTxCand);
if (wrongTxRes.ScorePercent != 0.0)
    throw new Exception($"Expected 0% for wrong transaction type, got {wrongTxRes.ScorePercent}%");

var filtered = NhaTot.Web.Services.BayGiaRecommendationEngine.FilterRecommendations(
    demandBase, new[] { lowCand, nearCand, wrongTxCand, exactCand });
if (filtered.Count != 2 || filtered[0].Candidate.Id != 101 || filtered[1].Candidate.Id != 102)
    throw new Exception("FilterRecommendations did not enforce >= 80% threshold and descending sort order.");

Console.WriteLine($"Passed BayGiaRecommendationEngine tests: exact={exactRes.ScorePercent}%, near={nearRes.ScorePercent}%, low={lowRes.ScorePercent}%, wrongTx={wrongTxRes.ScorePercent}%, filtered={filtered.Count}/4 (>=80%).");

// --- Functional tests for BayGia/ChiTiet & separate TinDang vs Facebook >= 80% lists ---
var chiTietMethod = typeof(BayGiaController).GetMethod("ChiTiet", new[] { typeof(long) });
if (chiTietMethod == null || !chiTietMethod.GetCustomAttributes(typeof(HttpGetAttribute), false).Any())
    throw new Exception("BayGiaController.ChiTiet(long) with [HttpGet] is missing.");
if (!typeof(BayGiaController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Any())
    throw new Exception("BayGiaController must require [Authorize].");

var fbMatch = new NhaTot.Web.Services.BayGiaCandidate(
    "CrawlApproved", 201, "BAN", 9, "Đất nền", 1, 1, 1,
    2_300_000_000m, 110m, null, null, null, null, DateTime.UtcNow);
var fbLow = new NhaTot.Web.Services.BayGiaCandidate(
    "CrawlApproved", 202, "BAN", 7, "Căn hộ", 2, 10, 50,
    5_500_000_000m, 65m, null, null, null, null, DateTime.UtcNow);

var fbFiltered = NhaTot.Web.Services.BayGiaRecommendationEngine.FilterRecommendations(
    demandBase, new[] { fbMatch, fbLow });
if (fbFiltered.Count != 1 || fbFiltered[0].Candidate.Id != 201 || fbFiltered[0].Similarity.ScorePercent < 80.0)
    throw new Exception($"Facebook recommendation filter failed: count={fbFiltered.Count}, score={(fbFiltered.Count > 0 ? fbFiltered[0].Similarity.ScorePercent : 0)}%");

var chiTietViewPath = Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web", "Views", "BayGia", "ChiTiet.cshtml");
var bangMucTieuViewPath = Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web", "Views", "BayGia", "_BangMucTieu.cshtml");
if (File.Exists(chiTietViewPath) && File.Exists(bangMucTieuViewPath))
{
    var ctHtml = File.ReadAllText(chiTietViewPath);
    var tableHtml = File.ReadAllText(bangMucTieuViewPath);
    if (!ctHtml.Contains("TinDangTuongDong", StringComparison.Ordinal) || !ctHtml.Contains("TinFacebookTuongDong", StringComparison.Ordinal))
        throw new Exception("ChiTiet.cshtml missing TinDangTuongDong or TinFacebookTuongDong sections.");
    if (!ctHtml.Contains("ToggleEmail", StringComparison.Ordinal))
        throw new Exception("ChiTiet.cshtml missing ToggleEmail action form.");
    if (!tableHtml.Contains("/BayGia/ChiTiet/", StringComparison.Ordinal))
        throw new Exception("_BangMucTieu.cshtml does not link to /BayGia/ChiTiet/.");
}

Console.WriteLine($"Passed BayGia ChiTiet functional tests: action verified, fbMatch={fbFiltered[0].Similarity.ScorePercent}% (>=80%), view links verified.");

// --- M3 Extensions: Seller Demand Binding, Policy Strictness, 80.0% vs 79.9%, Auth Contracts & Static Guards ---
if (new TaoMucTieuBayGiaViewModel().EmailNotificationsEnabled)
    throw new Exception("TaoMucTieuBayGiaViewModel.EmailNotificationsEnabled must default to false.");
if (new DangTinViewModel().ReceiveDemandNotifications)
    throw new Exception("DangTinViewModel.ReceiveDemandNotifications must default to false.");

foreach (var optInFlag in new[] { "true", "false" })
{
    using var scope = provider.CreateScope();
    var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
    var action = new ActionContext(http, new RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor());
    var formValues = new Dictionary<string, StringValues>
    {
        ["TieuDe"] = "Bán nhà Cửa Lò",
        ["MoTa"] = "Nhà 2 tầng mặt đường",
        ["GiaRaoVnd"] = "2800000000",
        ["LoaiGiaoDich"] = "BAN",
        ["MaLoaiBds"] = "1",
        ["MaPhuongXa"] = "1",
        ["DienTichDatM2"] = "120",
        ["ReceiveDemandNotifications"] = optInFlag
    };
    var metadata = scope.ServiceProvider.GetRequiredService<IModelMetadataProvider>().GetMetadataForType(typeof(DangTinViewModel));
    var binder = scope.ServiceProvider.GetRequiredService<IModelBinderFactory>().CreateBinder(new ModelBinderFactoryContext { Metadata = metadata });
    var ctx = DefaultModelBindingContext.CreateBindingContext(action,
        new FormValueProvider(BindingSource.Form, new FormCollection(formValues), CultureInfo.InvariantCulture), metadata, new BindingInfo(), "");
    await binder.BindModelAsync(ctx);
    var model = (DangTinViewModel)ctx.Result.Model!;
    scope.ServiceProvider.GetRequiredService<IObjectModelValidator>().Validate(action, null, "", model);
    if (!action.ModelState.IsValid || model.ReceiveDemandNotifications != bool.Parse(optInFlag))
        throw new Exception($"DangTinViewModel binding failed for ReceiveDemandNotifications={optInFlag}");
}

// Strict budget & optional area policy
if (NhaTot.Web.Services.CrawlSuggestionPolicy.Fits(1_050_000_000m, 100m, null, 1_000_000_000m, null))
    throw new Exception("CrawlSuggestionPolicy.Fits must reject over-budget (1.05B > 1.0B).");
if (!NhaTot.Web.Services.CrawlSuggestionPolicy.Fits(900_000_000m, null, null, 1_000_000_000m, null))
    throw new Exception("CrawlSuggestionPolicy.Fits must allow null area when minimumArea is null.");
if (NhaTot.Web.Services.CrawlSuggestionPolicy.Fits(900_000_000m, null, null, 1_000_000_000m, 80m))
    throw new Exception("CrawlSuggestionPolicy.Fits must reject null area when minimumArea > 0.");
if (NhaTot.Web.Services.CrawlSuggestionPolicy.Fits(900_000_000m, 100m, 1_200_000_000m, 1_000_000_000m, null))
    throw new Exception("CrawlSuggestionPolicy.Fits must reject MinPrice > MaxPrice.");
if (NhaTot.Web.Services.CrawlSuggestionPolicy.FitsRange(1_050_000_000m, 1_100_000_000m, null, null, 1_000_000_000m, null))
    throw new Exception("CrawlSuggestionPolicy.FitsRange must enforce strict budget without 1.1x multiplier.");
if (!NhaTot.Web.Services.CrawlSuggestionPolicy.FitsRange(900_000_000m, 1_000_000_000m, null, 800_000_000m, 1_000_000_000m, null))
    throw new Exception("CrawlSuggestionPolicy.FitsRange must allow null area when minimumArea is null.");

// Exact 80.0% vs 79.9% similarity boundary
var boundaryDemand = new NhaTot.Web.Services.BayGiaDemandProfile(
    "BAN", 9, "Đất nền", 1, 1, 1, null, 1_000_000_000m, 100m, null, null, 2, null);
var cand80 = new NhaTot.Web.Services.BayGiaCandidate(
    "TinDang", 901, "BAN", 9, "Đất nền", 1, 1, 1, 1_200_000_000m, 100m, null, null, 2, null, DateTime.UtcNow);
var cand799 = cand80 with { Id = 902, Price = 1_201_000_000m };
var score80 = NhaTot.Web.Services.BayGiaRecommendationEngine.CalculateSimilarity(boundaryDemand, cand80).ScorePercent;
var score799 = NhaTot.Web.Services.BayGiaRecommendationEngine.CalculateSimilarity(boundaryDemand, cand799).ScorePercent;
if (score80 != 80.0 || score799 != 79.9)
    throw new Exception($"Boundary scores unexpected: score80={score80}, score799={score799}");
var boundaryFiltered = NhaTot.Web.Services.BayGiaRecommendationEngine.FilterRecommendations(boundaryDemand, new[] { cand799, cand80 });
if (boundaryFiltered.Count != 1 || boundaryFiltered[0].Candidate.Id != 901)
    throw new Exception("FilterRecommendations failed exact 80.0% vs 79.9% boundary check.");

// Controller & Auth contract checks
void AssertAction(Type ctrl, string methodName, Type httpAttr, bool requireAuthorize, bool requireAntiForgery)
{
    var m = ctrl.GetMethod(methodName) ?? throw new Exception($"{ctrl.Name}.{methodName} missing");
    if (!m.GetCustomAttributes(httpAttr, false).Any())
        throw new Exception($"{ctrl.Name}.{methodName} missing [{httpAttr.Name}]");
    if (requireAuthorize && !m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Any()
        && !ctrl.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Any())
        throw new Exception($"{ctrl.Name}.{methodName} missing [Authorize]");
    if (requireAntiForgery && !m.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false).Any())
        throw new Exception($"{ctrl.Name}.{methodName} missing [ValidateAntiForgeryToken]");
}

AssertAction(typeof(BayGiaController), nameof(BayGiaController.ToggleEmail), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(BayGiaController), nameof(BayGiaController.HuyMucTieu), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(TinDangController), nameof(TinDangController.ToggleReceiveDemand), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(TinDangController), nameof(TinDangController.CloseListing), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(TinDangController), nameof(TinDangController.NhuCau), typeof(HttpGetAttribute), true, false);

var kiemDuyetCtor = typeof(NhaTot.Web.Areas.Admin.Controllers.KiemDuyetTinController).GetConstructors().FirstOrDefault()
    ?? throw new Exception("KiemDuyetTinController constructor missing");
if (!kiemDuyetCtor.GetParameters().Any(p => p.ParameterType == typeof(NhaTot.Web.Services.Contracts.IMatchingNotificationService)))
    throw new Exception("KiemDuyetTinController must inject IMatchingNotificationService");

// Static regression & hygiene guards (when run from repo root)
var webRoot = Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web");
if (Directory.Exists(webRoot))
{
    var forbiddenPatterns = new[] { "0988888888", "0945112233", "https://facebook.com" };
    var m3Paths = new[]
    {
        Path.Combine(webRoot, "Services", "CrawlSuggestionService.cs"),
        Path.Combine(webRoot, "Services", "MatchingNotificationService.cs"),
        Path.Combine(webRoot, "Controllers", "BayGiaController.cs"),
        Path.Combine(webRoot, "Areas", "Admin", "Controllers", "BayGiaController.cs"),
        Path.Combine(webRoot, "Controllers", "TinDangController.cs"),
        Path.Combine(webRoot, "Views", "BayGia", "ChiTiet.cshtml"),
        Path.Combine(webRoot, "Views", "BayGia", "_GoiYMxh.cshtml"),
        Path.Combine(webRoot, "Views", "BayGia", "_BangMucTieu.cshtml"),
        Path.Combine(webRoot, "Views", "BayGia", "Index.cshtml"),
        Path.Combine(webRoot, "Views", "TinDang", "DangTin.cshtml"),
        Path.Combine(webRoot, "Views", "TinDang", "NhuCau.cshtml"),
        Path.Combine(webRoot, "Views", "NguoiDung", "QuanLyTin.cshtml")
    };
    foreach (var path in m3Paths)
    {
        if (!File.Exists(path)) throw new Exception($"Expected M3 file missing: {path}");
        var content = File.ReadAllText(path);
        foreach (var bad in forbiddenPatterns)
        {
            if (content.Contains(bad, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Forbidden placeholder '{bad}' found in {path}");
        }
    }

    var suggestionCs = File.ReadAllText(Path.Combine(webRoot, "Services", "CrawlSuggestionService.cs"));
    var adminBayGiaCs = File.ReadAllText(Path.Combine(webRoot, "Areas", "Admin", "Controllers", "BayGiaController.cs"));
    var publicBayGiaCs = File.ReadAllText(Path.Combine(webRoot, "Controllers", "BayGiaController.cs"));
    foreach (var bad in new[] { ".Take(300)", ".Take(500)", "DuLieuGocJson == null", "Bài rao từ Facebook" })
    {
        if (suggestionCs.Contains(bad, StringComparison.Ordinal) || adminBayGiaCs.Contains(bad, StringComparison.Ordinal))
            throw new Exception($"Legacy matching bug pattern '{bad}' detected");
    }
    if (publicBayGiaCs.Contains(".Take(50)", StringComparison.Ordinal))
        throw new Exception("BayGiaController still contains .Take(50) cap");
    if (adminBayGiaCs.Contains("LeadKhachHangNhuCaus", StringComparison.Ordinal))
        throw new Exception("Admin BayGiaController must not mix LeadKhachHangNhuCaus into supply match counts");

    var dangTinCshtml = File.ReadAllText(Path.Combine(webRoot, "Views", "TinDang", "DangTin.cshtml"));
    var quanLyTinCshtml = File.ReadAllText(Path.Combine(webRoot, "Views", "NguoiDung", "QuanLyTin.cshtml"));
    var nhuCauCshtml = File.ReadAllText(Path.Combine(webRoot, "Views", "TinDang", "NhuCau.cshtml"));
    if (!dangTinCshtml.Contains("ReceiveDemandNotifications", StringComparison.Ordinal))
        throw new Exception("DangTin.cshtml missing ReceiveDemandNotifications");
    if (!quanLyTinCshtml.Contains("ToggleReceiveDemand", StringComparison.Ordinal)
        || !quanLyTinCshtml.Contains("CloseListing", StringComparison.Ordinal)
        || !quanLyTinCshtml.Contains("/TinDang/NhuCau/", StringComparison.Ordinal))
        throw new Exception("QuanLyTin.cshtml missing seller demand/close controls");
    if (!nhuCauCshtml.Contains("AllowContactShare", StringComparison.Ordinal))
        throw new Exception("NhuCau.cshtml missing AllowContactShare handling");
}

Console.WriteLine("Passed M3 binding, policy strictness, 80.0%/79.9% boundary, controller auth contracts, and static regression guards.");

// --- Stage 2 & 3 checks: Comment Lead Intent, DedupeHash, Dual-Quota & SaleRadar auth ---
var leadPhone = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EvaluateCommentIntent("Nguyễn A", "ib giá giúp em 0912345678 ạ", "Đất Xanh Nghệ An");
if (!leadPhone.IsLead || leadPhone.ScorePercent < 80 || leadPhone.Phone != "0912345678")
    throw new Exception($"Expected strong lead with phone, got IsLead={leadPhone.IsLead}, Score={leadPhone.ScorePercent}, Phone={leadPhone.Phone}");

var leadInquiry = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EvaluateCommentIntent("Trần B", "cho em xin vị trí với sổ đỏ lô này ạ?", "Đất Xanh Nghệ An");
if (!leadInquiry.IsLead || leadInquiry.ScorePercent < 55)
    throw new Exception($"Expected inquiry comment to qualify as lead, got IsLead={leadInquiry.IsLead}, Score={leadInquiry.ScorePercent}");

var leadOwnerReply = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EvaluateCommentIntent("Đất Xanh Nghệ An", "ib em gửi giá nha anh", "Đất Xanh Nghệ An");
if (leadOwnerReply.IsLead)
    throw new Exception("Page author self-reply must NOT be classified as a buyer lead.");

var leadBrokerSpam = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EvaluateCommentIntent("Môi Giới X", "mình cũng có lô bên cạnh bán ké giá rẻ 0987654321", "Đất Xanh Nghệ An");
if (leadBrokerSpam.IsLead)
    throw new Exception("Cross-selling broker spam comment must be rejected.");

var h1 = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ComputeCommentDedupeHash(1, "https://www.facebook.com/groups/1/posts/2/?__cft__[0]=abc", "1000123456", "Nguyễn A");
var h2 = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ComputeCommentDedupeHash(1, "https://www.facebook.com/groups/1/posts/2", "1000123456", "Nguyễn A");
if (h1 != h2)
    throw new Exception("Comment dedupe hash must normalize tracking params deterministically.");

var dqScanHit = SubscriptionService.EvaluateDualQuotaLimits(true, "Pro", 100, 200);
var dqLeadHit = SubscriptionService.EvaluateDualQuotaLimits(true, "Pro", 15, 1000);
var dqOk = SubscriptionService.EvaluateDualQuotaLimits(true, "Pro", 15, 200);
if (!dqScanHit.QuotaReached || !dqLeadHit.QuotaReached || dqOk.QuotaReached)
    throw new Exception("Dual-Quota must block when either scans or leads hits cap, whichever comes first.");

AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.AddChannel), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.ScanChannel), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.DeleteChannel), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.RegenerateExtensionKey), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.QuickCrawlForSaler), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.UpdateLeadStatus), typeof(HttpPostAttribute), true, true);

// --- SalerDealMatcher (Khách cần mua & Bình luận <-> Nguồn bán) checks ---
if (SalerDealMatcher.ExtractPhone("lh +84.912-345-678 ạ") != "0912345678")
    throw new Exception("ExtractPhone failed to normalize +84 format.");
if (SalerDealMatcher.BuildZaloUrl("0912.345.678") != "https://zalo.me/0912345678")
    throw new Exception("BuildZaloUrl failed.");

var salerProvinces = new[] { "Tỉnh Nghệ An", "Tỉnh Hà Tĩnh" };
var salerWards = new[]
{
    new WardCandidate("Phường Hưng Bình", "Tỉnh Nghệ An"),
    new WardCandidate("Phường Quán Bàu", "Tỉnh Nghệ An")
};
var cmtLead = new NhaTot.Domain.Entities.SocialCommentLead
{
    Id = 10,
    CommenterName = "Khách An",
    PostTitle = "Bán lô đất đẹp phường Hưng Bình Nghệ An 100m2 giá 2 tỷ",
    PostUrl = "https://www.facebook.com/groups/1/posts/10",
    CommentText = "ib giá giúp em 0912345678",
    IntentScore = 90m,
    CaptureMethod = "EXTENSION",
    CreatedAtUtc = DateTime.UtcNow
};
var buyerFromCmt = SalerDealMatcher.BuildBuyerFromComment(cmtLead, salerProvinces, salerWards);
if (buyerFromCmt.Ward != "Phường Hưng Bình" || buyerFromCmt.BuyerPhone != "0912345678")
    throw new Exception($"Comment buyer should inherit ward from post title, got Ward={buyerFromCmt.Ward}, Phone={buyerFromCmt.BuyerPhone}");

var offerExact = new SalerSellerOfferDto
{
    OfferKey = "OFFER_1",
    Title = "Đất mặt đường Hưng Bình 100m2",
    Province = "Tỉnh Nghệ An",
    Ward = "Phường Hưng Bình",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    PriceVnd = 1_950_000_000m,
    PriceDisplay = "1 tỷ 950",
    Area = 100m,
    SellerName = "Chủ Nhà",
    SellerPhone = "0988777666",
    CreatedAtUtc = DateTime.UtcNow
};
var offerWrongProvince = new SalerSellerOfferDto
{
    OfferKey = "OFFER_2",
    Title = "Đất Hà Tĩnh 100m2",
    Province = "Tỉnh Hà Tĩnh",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    PriceVnd = 1_950_000_000m,
    CreatedAtUtc = DateTime.UtcNow
};
var sExact = SalerDealMatcher.ScoreMatch(buyerFromCmt, offerExact);
var sWrong = SalerDealMatcher.ScoreMatch(buyerFromCmt, offerWrongProvince);
if (sExact.Score < 80 || sWrong.Score != 0)
    throw new Exception($"Expected exact score >=80 and wrong province =0, got exact={sExact.Score}, wrong={sWrong.Score}");

var deals = SalerDealMatcher.MatchDeals([buyerFromCmt], [offerWrongProvince, offerExact]);
if (deals.Count != 1 || deals[0].MatchedOffers.Count != 1 || string.IsNullOrWhiteSpace(deals[0].MatchedOffers[0].SellerOutreachScript) || string.IsNullOrWhiteSpace(deals[0].MatchedOffers[0].BuyerOutreachScript))
    throw new Exception("MatchDeals should produce 1 deal with both seller and buyer outreach scripts.");

// --- Newest-first enforcement checks ---
var newestGroup1 = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/groups/batdongsannghean");
if (!newestGroup1.Contains("sorting_setting=CHRONOLOGICAL", StringComparison.Ordinal))
    throw new Exception($"Expected CHRONOLOGICAL query on group URL, got: {newestGroup1}");

var newestGroup2 = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/groups/batdongsannghean/?sorting_setting=TOP_POSTS&ref=share");
if (!newestGroup2.Contains("sorting_setting=CHRONOLOGICAL", StringComparison.Ordinal)
    || newestGroup2.Contains("TOP_POSTS", StringComparison.Ordinal)
    || !newestGroup2.Contains("ref=share", StringComparison.Ordinal))
    throw new Exception($"Expected TOP_POSTS replaced with CHRONOLOGICAL preserving ref=share, got: {newestGroup2}");

var postUrlInput = "https://www.facebook.com/groups/1/posts/123";
if (NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl(postUrlInput) != postUrlInput)
    throw new Exception("Individual post URL should not be modified.");

if (Directory.Exists(webRoot))
{
    var crawlerSrc = File.ReadAllText(Path.Combine(webRoot, "Services", "Crawler", "MultiSourcePlaywrightCrawler.cs"));
    if (crawlerSrc.Contains("/search/top", StringComparison.OrdinalIgnoreCase))
        throw new Exception("MultiSourcePlaywrightCrawler must NOT use /search/top.");
    if (!crawlerSrc.Contains("sortValue=1", StringComparison.Ordinal))
        throw new Exception("MultiSourcePlaywrightCrawler should enforce sortValue=1 (newest) on Batdongsan.");
}

var olderOffer = new SalerSellerOfferDto
{
    OfferKey = "OFFER_OLD",
    Title = "Đất mặt đường Hưng Bình cũ hơn",
    Province = "Tỉnh Nghệ An",
    Ward = "Phường Hưng Bình",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    PriceVnd = 1_950_000_000m,
    SellerPhone = "0988777665",
    CreatedAtUtc = DateTime.UtcNow.AddDays(-10)
};
var newerOffer = new SalerSellerOfferDto
{
    OfferKey = "OFFER_NEW",
    Title = "Đất mặt đường Hưng Bình mới đăng",
    Province = "Tỉnh Nghệ An",
    Ward = "Phường Hưng Bình",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    PriceVnd = 1_900_000_000m,
    SellerPhone = "0988777666",
    CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5)
};
var olderBuyer = new SalerBuyerDemandDto
{
    DemandKey = "BUYER_OLD",
    BuyerName = "Khách Cũ",
    Province = "Tỉnh Nghệ An",
    Ward = "Phường Hưng Bình",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    BudgetMaxVnd = 2_000_000_000m,
    CreatedAtUtc = DateTime.UtcNow.AddDays(-5)
};
var newerBuyer = new SalerBuyerDemandDto
{
    DemandKey = "BUYER_NEW",
    BuyerName = "Khách Mới",
    Province = "Tỉnh Nghệ An",
    Ward = "Phường Hưng Bình",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    BudgetMaxVnd = 2_000_000_000m,
    CreatedAtUtc = DateTime.UtcNow.AddMinutes(-2)
};
var orderedDeals = SalerDealMatcher.MatchDeals([olderBuyer, newerBuyer], [olderOffer, newerOffer]);
if (orderedDeals.Count != 2
    || orderedDeals[0].Buyer.DemandKey != "BUYER_NEW"
    || orderedDeals[0].MatchedOffers[0].Offer.OfferKey != "OFFER_NEW")
{
    throw new Exception("MatchDeals must rank newest qualifying buyer and newest qualifying offer first.");
}

// --- Buyer demand precision & noise guards ---
string[] realBuyerSamples =
[
    "Cần mua nhà đất hoặc đất vuông vắn khu vực Nghi Kim, Hưng Nguyên, Hưng Chính…(quanh Vsip).",
    "💥Tài chính ~4tỷ! Khách cần mua đất đẹp khu vực Hưng Nguyên, Hưng Chính gần trục QL46.",
    "Khách cần mua dự án tối thiểu 1hecta dọc đường ql46 ra Kcn Nam Cấm hoặc Cửa Lò"
];
foreach (var sample in realBuyerSamples)
{
    if (!SalerDealMatcher.IsGenuineBuyerDemand(sample, sample))
        throw new Exception($"Genuine buyer sample was falsely rejected: {sample}");
}

string[] fakeBuyerSamples =
[
    "Tài chính 1.X tỷ, đất Nghi Ân đoạn gần Nghi Phú #bđsvinh #bđsnghệan #cuongvinhland #datnghian",
    "👉Cần tiền làm việc lớn B.án lô Đất đẹp Trung Tâm Thị trấn Hưng Nguyên(nay là xóm Tân Hưng xã Hưng Nguyên,Nghệ An)",
    "Tài chính dưới 4ty nên tham khảo lô đất này.Ngõ Nguyễn Kiệm,tp.Vinh - Nghệ An",
    "18 cơ quan đơn vị về trung tâm hành chính tỉnh nghệ an. Ace nào sắp tới cần mua đất trên các tuyến đường quy hoạch lớn thì lh e : 097.297.8118 đất chính chủ.",
    "Muốn mua đất an toàn? Nhất định không được bỏ qua bước này! #batdongsannghean"
];
foreach (var fake in fakeBuyerSamples)
{
    if (SalerDealMatcher.IsGenuineBuyerDemand(fake, fake))
        throw new Exception($"Fake buyer/seller/advice sample should have been rejected: {fake}");
}

if (!SalerDealMatcher.IsSocialDirectoryNoise("Pages", "Pages\nCần Mua Đất Chính Chủ Tại Vinh\nEstate agent · 1.8K followers\nSee all")
    || !SalerDealMatcher.IsSocialDirectoryNoise("Groups", "Groups\nHội mua bán đất Nghệ An"))
{
    throw new Exception("Social directory DOM noise (Pages/Groups) must be detected.");
}

var brokerF0Comment = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EvaluateCommentIntent(
    "Phan Thanh Ngọc",
    "NGUỒN F0 EM CÓ VÀI LÔ LH : 0372 38 3456 LÔ 1 : ĐẤT CỬA NAM - NGÕ SIÊU HẢI",
    "Đất Xanh Nghệ An");
if (brokerF0Comment.IsLead)
    throw new Exception("Broker F0 self-advertisement comment must NOT be flagged as a buyer lead.");

var timestampNameComment = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EvaluateCommentIntent(
    "59m",
    "ib giá giúp em 0912345678",
    "Đất Xanh Nghệ An");
if (timestampNameComment.IsLead)
    throw new Exception("Timestamp-only commenter name ('59m') must be rejected.");

// --- Shorthand "2,5t", 3-tier location & asymmetric price tolerance checks ---
var shorthandPrice = RealEstateTextExtractor.ExtractPriceInfo("Cần mua nhà đất Nghi Kim. Tài chính 2,5t quay đầu.");
if (shorthandPrice.ExactPrice != 2_500_000_000m)
    throw new Exception($"Expected 2.5 billion for 'Tài chính 2,5t quay đầu', got Exact={shorthandPrice.ExactPrice}, Min={shorthandPrice.PriceMin}, Max={shorthandPrice.PriceMax}");

var tierBuyer = new SalerBuyerDemandDto
{
    DemandKey = "TIER_BUYER",
    BuyerName = "Khách Nghi Kim",
    Province = "Tỉnh Nghệ An",
    District = "Thành phố Vinh",
    Ward = "Xã Nghi Kim",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    BudgetMinVnd = 2_000_000_000m,
    BudgetMaxVnd = 2_000_000_000m,
    SummaryText = "Cần mua đất Nghi Kim tài chính 2 tỷ",
    CreatedAtUtc = DateTime.UtcNow
};
var offerTier1 = new SalerSellerOfferDto
{
    OfferKey = "TIER1",
    Title = "Đất Xã Nghi Kim đẹp",
    Province = "Tỉnh Nghệ An",
    District = "Thành phố Vinh",
    Ward = "Xã Nghi Kim",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    PriceVnd = 2_050_000_000m,
    CreatedAtUtc = DateTime.UtcNow.AddDays(-3)
};
var offerTier2 = new SalerSellerOfferDto
{
    OfferKey = "TIER2",
    Title = "Đất Xã Hưng Chính gần Vsip",
    Province = "Tỉnh Nghệ An",
    District = "Thành phố Vinh",
    Ward = "Xã Hưng Chính",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    PriceVnd = 2_050_000_000m,
    CreatedAtUtc = DateTime.UtcNow.AddDays(-2)
};
var offerTier3 = new SalerSellerOfferDto
{
    OfferKey = "TIER3",
    Title = "Đất Thị xã Hoàng Mai",
    Province = "Tỉnh Nghệ An",
    District = "Thị xã Hoàng Mai",
    Ward = "Phường Quỳnh Thiện",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    PriceVnd = 2_050_000_000m,
    CreatedAtUtc = DateTime.UtcNow.AddMinutes(-1)
};
var tieredDeals = SalerDealMatcher.MatchDeals([tierBuyer], [offerTier3, offerTier2, offerTier1]);
if (tieredDeals.Count != 1
    || tieredDeals[0].MatchedOffers.Count != 3
    || tieredDeals[0].MatchedOffers[0].Offer.OfferKey != "TIER1"
    || tieredDeals[0].MatchedOffers[1].Offer.OfferKey != "TIER2"
    || tieredDeals[0].MatchedOffers[2].Offer.OfferKey != "TIER3")
{
    throw new Exception("3-tier location ranking must prioritize Tier 1 (Exact) -> Tier 2 (Nearby/District) -> Tier 3 (Province) even when Tier 3 is newer.");
}

var tightLow = new SalerSellerOfferDto { OfferKey = "TL", Title = "Đất Nghi Kim 1.75 tỷ", Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", PropertyType = "Đất nền", TransactionType = "BAN", PriceVnd = 1_750_000_000m, CreatedAtUtc = DateTime.UtcNow };
var tightHigh = new SalerSellerOfferDto { OfferKey = "TH", Title = "Đất Nghi Kim 2.18 tỷ", Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", PropertyType = "Đất nền", TransactionType = "BAN", PriceVnd = 2_180_000_000m, CreatedAtUtc = DateTime.UtcNow };
var extHigh = new SalerSellerOfferDto { OfferKey = "EH", Title = "Đất Nghi Kim 2.38 tỷ", Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", PropertyType = "Đất nền", TransactionType = "BAN", PriceVnd = 2_380_000_000m, CreatedAtUtc = DateTime.UtcNow };
var tooHigh = new SalerSellerOfferDto { OfferKey = "TOOHIGH", Title = "Đất Nghi Kim 2.6 tỷ", Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", PropertyType = "Đất nền", TransactionType = "BAN", PriceVnd = 2_600_000_000m, CreatedAtUtc = DateTime.UtcNow };
var tooLow = new SalerSellerOfferDto { OfferKey = "TOOLOW", Title = "Đất Nghi Kim 1.1 tỷ", Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", PropertyType = "Đất nền", TransactionType = "BAN", PriceVnd = 1_100_000_000m, CreatedAtUtc = DateTime.UtcNow };

if (SalerDealMatcher.ScoreMatchDetailed(tierBuyer, tightLow).Score < 80
    || SalerDealMatcher.ScoreMatchDetailed(tierBuyer, tightHigh).Score < 80)
    throw new Exception("Tight price band (-15%..+10%) on Tier 1 should score >= 80.");
if (SalerDealMatcher.ScoreMatchDetailed(tierBuyer, extHigh).Score < 55)
    throw new Exception("Extended price band (+19% <= +20%) on Tier 1 should qualify.");
if (SalerDealMatcher.ScoreMatchDetailed(tierBuyer, tooHigh).Score != 0
    || SalerDealMatcher.ScoreMatchDetailed(tierBuyer, tooLow).Score != 0)
    throw new Exception("Prices > +25% or < -40% must be hard-rejected with score 0.");

var quayDauBuyer = new SalerBuyerDemandDto
{
    DemandKey = "QUAY_DAU",
    BuyerName = "Khách quay đầu",
    Province = "Tỉnh Nghệ An",
    Ward = "Xã Nghi Kim",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    BudgetMinVnd = 2_000_000_000m,
    BudgetMaxVnd = 2_000_000_000m,
    SummaryText = "Cần mua đất Nghi Kim tài chính 2t quay đầu",
    CreatedAtUtc = DateTime.UtcNow
};
var overQuayDau = new SalerSellerOfferDto { OfferKey = "OQD", Title = "Đất Nghi Kim 2.35 tỷ", Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", PropertyType = "Đất nền", TransactionType = "BAN", PriceVnd = 2_350_000_000m, CreatedAtUtc = DateTime.UtcNow };
if (SalerDealMatcher.ScoreMatchDetailed(quayDauBuyer, overQuayDau).Score != 0)
    throw new Exception("Strict ceiling ('quay đầu') must hard-reject prices > +15%.");

// --- Newest-first URL builder checks across all crawler modes ---
var fbGroupFeed = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/groups/bdsnghean");
var fbGroupTop = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/groups/bdsnghean?sorting_setting=TOP_POSTS");
var fbGroupSearch = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/groups/bdsnghean/search/?q=dat");
var fbSearchTop = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/search/top?q=dat");
var fbSearchPosts = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/search/posts?q=dat");
var fbPermalink = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.EnsureNewestFacebookUrl("https://www.facebook.com/groups/bdsnghean/posts/123456/");

if (!fbGroupFeed.Contains("sorting_setting=CHRONOLOGICAL", StringComparison.Ordinal)
    || !fbGroupTop.Contains("sorting_setting=CHRONOLOGICAL", StringComparison.Ordinal)
    || fbGroupTop.Contains("TOP_POSTS", StringComparison.Ordinal))
    throw new Exception("Facebook group feed URLs must enforce sorting_setting=CHRONOLOGICAL.");
if (!fbGroupSearch.Contains("filters=", StringComparison.Ordinal)
    || !fbSearchPosts.Contains("filters=", StringComparison.Ordinal)
    || !fbSearchTop.Contains("/search/posts", StringComparison.Ordinal)
    || !fbSearchTop.Contains("filters=", StringComparison.Ordinal))
    throw new Exception("Facebook search URLs (including /search/top) must rewrite to /search/posts with newest filters.");
if (fbPermalink != "https://www.facebook.com/groups/bdsnghean/posts/123456/")
    throw new Exception("Facebook post permalink must remain unchanged.");

var ntPage1 = NhaTot.Web.Services.Crawler.MultiSourcePlaywrightCrawler.BuildNhaTotSearchUrl("mua-ban-bat-dong-san", "nghe-an", "đất vinh", 1);
var ntPage2 = NhaTot.Web.Services.Crawler.MultiSourcePlaywrightCrawler.BuildNhaTotSearchUrl("mua-ban-bat-dong-san", "nghe-an", null, 2);
var ntGeneric = NhaTot.Web.Services.Crawler.MultiSourcePlaywrightCrawler.BuildNhaTotSearchUrl("mua-ban-bat-dong-san", "nghe-an", "nhà đất", 1);
if (!ntPage1.Contains("sp=0", StringComparison.Ordinal) || !ntPage1.Contains("q=", StringComparison.Ordinal)
    || !ntPage2.Contains("sp=0", StringComparison.Ordinal) || !ntPage2.Contains("page=2", StringComparison.Ordinal)
    || !ntGeneric.Contains("sp=0", StringComparison.Ordinal) || ntGeneric.Contains("q=", StringComparison.Ordinal))
    throw new Exception("BuildNhaTotSearchUrl must enforce sp=0 and omit q= on generic keywords like 'nhà đất'.");

var bdsGeneric = NhaTot.Web.Services.Crawler.MultiSourcePlaywrightCrawler.BuildBatdongsanSearchUrl("nha-dat-ban", "nghe-an", "mua ban nha dat", 1);
var bdsSpecific = NhaTot.Web.Services.Crawler.MultiSourcePlaywrightCrawler.BuildBatdongsanSearchUrl("nha-dat-ban", "nghe-an", "đất Nghi Kim", 2);
if (!bdsGeneric.Contains("sortValue=1", StringComparison.Ordinal) || bdsGeneric.Contains("?k=", StringComparison.Ordinal)
    || !bdsSpecific.Contains("sortValue=1", StringComparison.Ordinal) || !bdsSpecific.Contains("/p2?k=", StringComparison.Ordinal))
    throw new Exception("BuildBatdongsanSearchUrl must always enforce sortValue=1 (newest-first).");

var tiktokSearch = NhaTot.Web.Services.Crawler.MultiSourcePlaywrightCrawler.BuildTikTokSearchUrl("bán đất TP Vinh");
if (!tiktokSearch.StartsWith("https://www.tiktok.com/search/video?q=", StringComparison.Ordinal))
    throw new Exception($"BuildTikTokSearchUrl must target /search/video?q=, got {tiktokSearch}");

// --- SaleRadar noise classification checks (EvaluateOfferNoise / EvaluateBuyerNoise) ---
var outOfProvinceOffer = new SalerSellerOfferDto { OfferKey = "NOISE1", SourceDataId = 101, Title = "Nhỉnh 6 tỷ nhà 5 tầng 46m2 - Thang máy xịn ở Long Biên, đã hết ngáo giá chưa các bác?", PriceVnd = 6_000_000_000m, CreatedAtUtc = DateTime.UtcNow };
var chatterOffer = new SalerSellerOfferDto { OfferKey = "NOISE2", SourceDataId = 102, Title = "Khách xem đất Nghi Phong sáng nay 😋", Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Phong", PriceVnd = 2_000_000_000m, CreatedAtUtc = DateTime.UtcNow };
var incompleteOffer = new SalerSellerOfferDto { OfferKey = "NOISE3", SourceDataId = 103, Title = "Bất động sản vị trí tốt cần bán", CreatedAtUtc = DateTime.UtcNow };
var cleanOffer = new SalerSellerOfferDto { OfferKey = "CLEAN1", SourceDataId = 104, Title = "Chính chủ bán căn hộ Chung cư Quán Bàu 2.6 tỷ", Province = "Tỉnh Nghệ An", Ward = "Quán Bàu", PriceVnd = 2_600_000_000m, Area = 90m, CreatedAtUtc = DateTime.UtcNow };

if (!SalerDealMatcher.EvaluateOfferNoise(outOfProvinceOffer, outOfProvinceOffer.Title, "NEEDS_REVIEW").IsNoise
    || !SalerDealMatcher.EvaluateOfferNoise(chatterOffer, chatterOffer.Title, "APPROVED").IsNoise
    || !SalerDealMatcher.EvaluateOfferNoise(incompleteOffer, incompleteOffer.Title, "NEEDS_REVIEW").IsNoise
    || SalerDealMatcher.EvaluateOfferNoise(cleanOffer, cleanOffer.Title, "APPROVED").IsNoise)
{
    throw new Exception("EvaluateOfferNoise failed to distinguish noise (Long Biên / chatter / incomplete) vs clean Nghệ An offer.");
}

var tsBuyer = new SalerBuyerDemandDto { DemandKey = "NB1", LeadId = 1, BuyerName = "59m", SummaryText = "ib giá 0912345678", Status = "NEW", CreatedAtUtc = DateTime.UtcNow };
var f0Buyer = new SalerBuyerDemandDto { DemandKey = "NB2", LeadId = 2, BuyerName = "Môi giới", SummaryText = "NGUỒN F0 EM CÓ VÀI LÔ LH 0372383456", Status = "NEW", CreatedAtUtc = DateTime.UtcNow };
var cleanBuyer = new SalerBuyerDemandDto { DemandKey = "CB1", LeadId = 3, BuyerName = "Nguyễn Văn A", SummaryText = "Cần mua đất Nghi Kim tài chính 2 tỷ 0912345678", Status = "NEW", CreatedAtUtc = DateTime.UtcNow };
if (!SalerDealMatcher.EvaluateBuyerNoise(tsBuyer).IsNoise
    || !SalerDealMatcher.EvaluateBuyerNoise(f0Buyer).IsNoise
    || SalerDealMatcher.EvaluateBuyerNoise(cleanBuyer).IsNoise)
{
    throw new Exception("EvaluateBuyerNoise failed to distinguish timestamp/F0 spam vs genuine buyer.");
}

// --- 6 Saler intelligence features unit checks ---
var bench = new SalerValuationBenchmark
{
    WardMedianPerM2 = new Dictionary<(int, string), decimal> { [(10, "DAT")] = 20_000_000m }
};
var bargainLot = new SalerSellerOfferDto
{
    OfferKey = "B1", Title = "Chính chủ bán đất Nghi Kim 100m2", TransactionType = "BAN", PropertyType = "Đất nền",
    Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", WardId = 10, PriceVnd = 1_640_000_000m, PriceDisplay = "1,64 tỷ", Area = 100m, CreatedAtUtc = DateTime.UtcNow
};
var normalLot = new SalerSellerOfferDto
{
    OfferKey = "N1", Title = "Đất Nghi Kim 100m2 mặt đường", TransactionType = "BAN", PropertyType = "Đất nền",
    Province = "Tỉnh Nghệ An", Ward = "Xã Nghi Kim", WardId = 10, PriceVnd = 2_400_000_000m, PriceDisplay = "2,4 tỷ", Area = 100m, CreatedAtUtc = DateTime.UtcNow
};
SalerDealMatcher.ApplyAiValuationBenchmark(bargainLot, bench);
SalerDealMatcher.ApplyAiValuationBenchmark(normalLot, bench);
if (!bargainLot.IsBargain || bargainLot.AiDiffPercent != -18.0 || normalLot.IsBargain)
    throw new Exception($"ApplyAiValuationBenchmark mismatch: bargain={bargainLot.IsBargain} ({bargainLot.AiDiffPercent}%), normal={normalLot.IsBargain}");

var ownerOffer = new SalerSellerOfferDto { OfferKey = "OWN", Title = "Chính chủ bán đất Xã Nghi Kim 120m2", Ward = "Xã Nghi Kim", Area = 120m, PriceVnd = 2_000_000_000m, PriceDisplay = "2 tỷ", SellerPhone = "0911222333", TransactionType = "BAN", CreatedAtUtc = DateTime.UtcNow.AddDays(-1) };
var brokerCloneOffer = new SalerSellerOfferDto { OfferKey = "BRK", Title = "Chính chủ gửi bán đất Xã Nghi Kim 120m2", Ward = "Xã Nghi Kim", Area = 120m, PriceVnd = 2_050_000_000m, PriceDisplay = "2,05 tỷ", SellerPhone = "0988777666", TransactionType = "BAN", CreatedAtUtc = DateTime.UtcNow };
var brokerOtherOffer = new SalerSellerOfferDto { OfferKey = "BRK2", Title = "Lô 2 đất Hưng Bình 80m2", Ward = "Phường Hưng Bình", Area = 80m, PriceVnd = 1_900_000_000m, SellerPhone = "0988777666", TransactionType = "BAN", CreatedAtUtc = DateTime.UtcNow };
SalerDealMatcher.AnalyzeOfferOwnershipAndDuplicates([ownerOffer, brokerCloneOffer, brokerOtherOffer]);
if (ownerOffer.SellerRole != "OWNER" || brokerCloneOffer.SellerRole != "BROKER" || !brokerCloneOffer.IsDuplicateOffer || ownerOffer.IsDuplicateOffer)
    throw new Exception($"Ownership/duplicate clustering failed: ownerRole={ownerOffer.SellerRole}, cloneRole={brokerCloneOffer.SellerRole}, cloneDup={brokerCloneOffer.IsDuplicateOffer}");

var blindCmp = SalerDealMatcher.BuildBlindComparisonText("Anh Minh", [ownerOffer, bargainLot]);
if (blindCmp.Contains("0911222333", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(blindCmp, @"(?:\+?84|0)[35789]\d{8}") || !blindCmp.Contains("1,64 tỷ"))
    throw new Exception("BuildBlindComparisonText leaked seller phone or omitted expected price.");

var crmLeadUpcoming = new SalerBuyerDemandDto { DemandKey = "CRM1", LeadId = 10, BuyerName = "A", SummaryText = "tìm đất 2.5 tỷ", Status = "VIEWING", ViewingAtUtc = DateTime.UtcNow.AddHours(6), CommissionPercent = 1.5m, EstimatedDealValueVnd = 2_500_000_000m, CreatedAtUtc = DateTime.UtcNow.AddDays(-1) };
var crmLeadOverdue = new SalerBuyerDemandDto { DemandKey = "CRM2", LeadId = 11, BuyerName = "B", SummaryText = "tìm nhà", Status = "CONTACTED", LastContactedAtUtc = DateTime.UtcNow.AddDays(-5), BuyerPhone = "0912345678", CreatedAtUtc = DateTime.UtcNow.AddDays(-6) };
SalerDealMatcher.ApplyCrmPipelineMetrics(crmLeadUpcoming, DateTime.UtcNow);
SalerDealMatcher.ApplyCrmPipelineMetrics(crmLeadOverdue, DateTime.UtcNow);
if (crmLeadUpcoming.EstimatedCommissionVnd != 37_500_000m || crmLeadUpcoming.FollowUpAlertCode != "UPCOMING_VIEWING" || crmLeadOverdue.FollowUpAlertCode != "NEED_FOLLOWUP")
    throw new Exception("ApplyCrmPipelineMetrics commission or reminder alert failed.");

var dupB1 = new SalerBuyerDemandDto { DemandKey = "D1", LeadId = 21, BuyerName = "Anh Tuấn", BuyerPhone = "0912345678", SummaryText = "Xin giá lô Nghi Kim", IntentScore = 80m, Status = "NEW", CreatedAtUtc = DateTime.UtcNow.AddHours(-2) };
var dupB2 = new SalerBuyerDemandDto { DemandKey = "D2", BuyerName = "Anh Tuấn FB", BuyerPhone = "0912345678", SummaryText = "Cần mua đất Nghi Kim 2 tỷ", IntentScore = 90m, Status = "NEW", CreatedAtUtc = DateTime.UtcNow };
var deduped = SalerDealMatcher.DeduplicateBuyers([dupB1, dupB2]);
if (deduped.Count != 1 || deduped[0].MergedInquiryCount != 2 || !deduped[0].IsHotLead && dupB2.IntentScore < 85m)
    throw new Exception("DeduplicateBuyers failed to merge identical phone buyers.");

var revMatches = SalerDealMatcher.MatchReverseOfferToBuyers(ownerOffer, [tierBuyer]);
if (revMatches.Count != 1 || revMatches[0].LocationTier != 1 || string.IsNullOrWhiteSpace(revMatches[0].BuyerOutreachScript))
    throw new Exception("MatchReverseOfferToBuyers failed Tier-1 lookup.");

var sanitizedTimeTitle = SalerDealMatcher.SanitizeListingTitle(
    "14 ngày trước",
    "1 tỷ 9\nBán lô đất đẹp gần đường 72m Xã Nghi Phú\nLiên hệ ngay",
    "Đất nền",
    "Phường Nghi Phú",
    "Tỉnh Nghệ An",
    107m,
    "BAN",
    999);
if (sanitizedTimeTitle.Contains("14 ngày trước", StringComparison.OrdinalIgnoreCase) || !sanitizedTimeTitle.Contains("Nghi Phú"))
    throw new Exception($"SanitizeListingTitle failed on relative timestamp title: {sanitizedTimeTitle}");

var sanitizedFallbackTitle = SalerDealMatcher.SanitizeListingTitle(
    "3 giờ trước",
    null,
    "Đất nền",
    "Xã Nghi Kim",
    "Tỉnh Nghệ An",
    115m,
    "BAN",
    888);
if (sanitizedFallbackTitle != "Bán Đất nền 115m² tại Xã Nghi Kim, Tỉnh Nghệ An")
    throw new Exception($"SanitizeListingTitle failed structured fallback: {sanitizedFallbackTitle}");

var demandWithEmoji = SalerDealMatcher.BuildBuyerFromDemandPost(
    new NhaTot.Domain.Entities.DuLieuThuThap
    {
        MaDuLieu = 777,
        TieuDe = "💥Tài chính ~4tỷ! Cần mua đất đẹp khu vực Hưng Nguyên gần trục đường lớn",
        NoiDungGoc = "Tài chính 4 tỷ cần mua đất khu vực Hưng Nguyên 0923268682",
        TinhNguon = "Tỉnh Nghệ An",
        PhuongXaNguon = "Xã Hưng Nguyên"
    },
    new[] { "Tỉnh Nghệ An" },
    Array.Empty<WardCandidate>());
if (demandWithEmoji.BuyerName.Contains("💥") || demandWithEmoji.BuyerName.Length > 52)
    throw new Exception($"BuildBuyerFromDemandPost failed emoji/length cleanup: {demandWithEmoji.BuyerName}");

AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.HotLeadAlerts), typeof(HttpGetAttribute), true, false);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.BuildComparisonCard), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.ReverseMatchOffer), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.ClaimDemandPost), typeof(HttpPostAttribute), true, true);
var exportMethod = typeof(SaleRadarController).GetMethod(nameof(SaleRadarController.ExportLeadsCsv));
if (exportMethod == null || !exportMethod.GetParameters().Any(p => p.Name == "showNoise"))
    throw new Exception("SaleRadarController.ExportLeadsCsv must accept showNoise parameter.");

// --- Newest-first timestamp parsing, timezone normalization, dedup leader & comment batch ordering ---
var refTs = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
var tsJustNow = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("vừa xong", refTs);
var ts5m = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("5 phút", refTs);
var ts2h = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("2 giờ", refTs);
var tsYesterday = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("Hôm qua", refTs);
var ts3d = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("3 ngày trước", refTs);
var tsEn15m = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("15m", refTs);
var tsEn4h = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("4h", refTs);
var tsEn2d = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("2d", refTs);
var tsExactDmy = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("10/12/2026", refTs);

if (tsJustNow != refTs
    || ts5m != refTs.AddMinutes(-5)
    || ts2h != refTs.AddHours(-2)
    || tsYesterday != refTs.AddDays(-1)
    || ts3d != refTs.AddDays(-3)
    || tsEn15m != refTs.AddMinutes(-15)
    || tsEn4h != refTs.AddHours(-4)
    || tsEn2d != refTs.AddDays(-2)
    || !tsExactDmy.HasValue || tsExactDmy.Value > refTs)
{
    throw new Exception("ParseSocialTimestampUtc failed relative or exact Vietnamese/English timestamp checks.");
}

var tieDupOld = new SalerSellerOfferDto { OfferKey = "TIE_OLD", Title = "Bán đất Quán Bàu 100m2 đường 9m", Ward = "Phường Quán Bàu", Area = 100m, PriceVnd = 2_000_000_000m, SellerPhone = "0912000111", TransactionType = "BAN", CreatedAtUtc = refTs.AddDays(-3) };
var tieDupNew = new SalerSellerOfferDto { OfferKey = "TIE_NEW", Title = "Bán đất Quán Bàu 100m2 đường 9m", Ward = "Phường Quán Bàu", Area = 100m, PriceVnd = 2_000_000_000m, SellerPhone = "0912000222", TransactionType = "BAN", CreatedAtUtc = refTs.AddHours(-1) };
SalerDealMatcher.AnalyzeOfferOwnershipAndDuplicates([tieDupOld, tieDupNew]);
if (tieDupNew.IsDuplicateOffer || !tieDupOld.IsDuplicateOffer)
    throw new Exception("AnalyzeOfferOwnershipAndDuplicates must keep the NEWEST offer as cluster leader on role/phone ties.");

var mergeOld = new SalerBuyerDemandDto { DemandKey = "M1", LeadId = 50, BuyerName = "Khách Merge", BuyerPhone = "0912555888", SummaryText = "tìm đất", IntentScore = 85m, Status = "CONTACTED", CreatedAtUtc = refTs.AddDays(-2) };
var mergeNew = new SalerBuyerDemandDto { DemandKey = "M2", SourceDataId = 51, BuyerName = "Khách Merge FB", BuyerPhone = "0912555888", SummaryText = "cần mua đất gấp", IntentScore = 90m, Status = "NEW", CreatedAtUtc = refTs.AddMinutes(-10) };
var mergedBuyers = SalerDealMatcher.DeduplicateBuyers([mergeOld, mergeNew]);
if (mergedBuyers.Count != 1 || mergedBuyers[0].CreatedAtUtc != mergeNew.CreatedAtUtc)
    throw new Exception("DeduplicateBuyers must advance primary.CreatedAtUtc to Max(CreatedAtUtc).");

var vnLocalPosted = new DateTime(2026, 12, 10, 14, 30, 0, DateTimeKind.Unspecified);
var utcPosted = new DateTime(2026, 12, 10, 7, 30, 0, DateTimeKind.Utc);
var mappedVn = SalerDealMatcher.BuildOfferFromListing(new NhaTot.Domain.Entities.TinDang { MaTin = 9001, TieuDe = "Test VN", LoaiGiaoDich = "BAN", NgayDang = vnLocalPosted });
var mappedUtc = SalerDealMatcher.BuildOfferFromListing(new NhaTot.Domain.Entities.TinDang { MaTin = 9002, TieuDe = "Test UTC", LoaiGiaoDich = "BAN", NgayDang = utcPosted });
if (mappedVn.CreatedAtUtc != utcPosted || mappedUtc.CreatedAtUtc != utcPosted)
    throw new Exception($"BuildOfferFromListing timezone normalization mismatch: vn={mappedVn.CreatedAtUtc:O}, utc={mappedUtc.CreatedAtUtc:O}");

var batchPosts = new List<(string PostUrl, string PostTitle, string? AuthorName, DateTime? PostedAtUtc, List<NhaTot.Web.Services.Contracts.ExtensionCapturedCommentDto> Comments)>
{
    (
        "https://www.facebook.com/groups/1/posts/1001",
        "Bán đất Nghệ An",
        "Page A",
        refTs.AddMinutes(-30),
        [
            new("Old Cmt", "1", null, "ib giá", "3 giờ"),
            new("New Cmt", "2", null, "ib giá ngay 0912345678", "5 phút"),
            new("Undated 1", "3", null, "xin giá"),
            new("Undated 2", "4", null, "cho xin vị trí")
        ]
    )
};
var orderedBatch = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.OrderCommentsForBatch(batchPosts, refTs);
if (orderedBatch.Count != 4
    || orderedBatch[0].Comment.CommenterName != "Undated 1"
    || orderedBatch[1].Comment.CommenterName != "Undated 2"
    || orderedBatch[2].Comment.CommenterName != "New Cmt"
    || orderedBatch[3].Comment.CommenterName != "Old Cmt")
{
    throw new Exception("OrderCommentsForBatch failed newest-first comment ranking and DOM tie-break.");
}
if (!(orderedBatch[0].AssignedCreatedAtUtc > orderedBatch[1].AssignedCreatedAtUtc
    && orderedBatch[1].AssignedCreatedAtUtc > orderedBatch[2].AssignedCreatedAtUtc
    && orderedBatch[2].AssignedCreatedAtUtc > orderedBatch[3].AssignedCreatedAtUtc))
{
    throw new Exception("OrderCommentsForBatch must produce strictly descending AssignedCreatedAtUtc.");
}

// --- Facebook GraphQL post target enrichment & comment extraction checks ---
var gqlFeedPayload = """
{"data":{"node":{"permalink_url":"https://www.facebook.com/groups/bds/posts/12345/?__cft__[0]=abc","feedback":{"total_comment_count":0}}}}
{"data":{"node":{"permalink_url":"https://www.facebook.com/groups/bds/posts/12345/","actors":[{"name":"Nguyễn Môi Giới","url":"https://www.facebook.com/mg1"}],"message":{"text":"Cần mua đất Nghi Kim tài chính 2 tỷ 0912345678\nLiên hệ ngay"},"comet_sections":{"context_layout":{"story":{"creation_time":1796870000}},"feedback":{"story":{"feedback_context":{"feedback_target_with_context":{"ufi_renderer":{"feedback":{"comment_count":{"total_count":7}}}}}}}}}}}
{"data":{"node":{"permalink_url":"https://www.facebook.com/groups/bds/posts/67890/","message_with_entities":{"text":"Bán đất Hưng Bình 100m2"},"creation_time":1796870900,"feedback":{"total_comment_count":2}}}}
""";
var gqlTargets = new List<NhaTot.Web.Services.Crawler.FacebookCommentScannerService.FeedPostTarget>();
var gqlByUrl = new Dictionary<string, NhaTot.Web.Services.Crawler.FacebookCommentScannerService.FeedPostTarget>(StringComparer.OrdinalIgnoreCase);
NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ExtractFacebookPostTargetsFromJson(gqlFeedPayload, gqlTargets, gqlByUrl, new object());
if (gqlTargets.Count != 2)
    throw new Exception($"Expected 2 deduped FeedPostTarget entries, got {gqlTargets.Count}");
var enrichedFirst = gqlTargets[0];
if (enrichedFirst.CommentCount != 7
    || enrichedFirst.AuthorName != "Nguyễn Môi Giới"
    || !enrichedFirst.FullMessage.Contains("Cần mua đất Nghi Kim")
    || !enrichedFirst.PostedAtUtc.HasValue
    || !SalerDealMatcher.IsGenuineBuyerDemand(enrichedFirst.Title, enrichedFirst.FullMessage))
{
    throw new Exception($"FeedPostTarget stub enrichment failed: CommentCount={enrichedFirst.CommentCount}, Author={enrichedFirst.AuthorName}, FullMessage={enrichedFirst.FullMessage}");
}

var gqlCommentsPayload = """
{"data":{"comment":{"author":{"id":"1000111222","name":"Trần Văn B"},"body":{"text":"ib giá 0987654321"},"created_time":1796860000}}}
{"data":{"comment":{"author":{"id":"1000111222","name":"Trần Văn B"},"preferred_body":{"text":"ib giá 0987654321"},"created_time":1796860000}}}
{"data":{"comment":{"author":{"name":"Lê Thị C","url":"https://www.facebook.com/lethic"},"preferred_body":{"text":"xin vị trí lô này ạ?"},"created_time":1796870000}}}
{"data":{"post_only":{"author":{"name":"Page Owner"},"message":{"text":"Không phải comment"}}}}
""";
var extractedGqlComments = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ExtractFacebookCommentsFromJson(gqlCommentsPayload, new DateTime(2026, 12, 12, 18, 0, 0, DateTimeKind.Utc));
if (extractedGqlComments.Count != 2
    || extractedGqlComments[0].CommenterName != "Lê Thị C"
    || extractedGqlComments[1].CommenterName != "Trần Văn B"
    || extractedGqlComments[1].CommenterUid != "1000111222")
{
    throw new Exception($"ExtractFacebookCommentsFromJson mismatch: count={extractedGqlComments.Count}");
}

// --- Verify crawled demand & offer timestamps prefer original NgayDangNguon over re-crawl NgayThuThap ---
var oldPostTime = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
var recentCrawlTime = new DateTime(2026, 12, 12, 18, 0, 0, DateTimeKind.Utc);
var crawledOfferTimeRow = new NhaTot.Domain.Entities.DuLieuThuThap
{
    MaDuLieu = 99001,
    TieuDe = "Bán đất TP Vinh 100m2 giá 2 tỷ",
    NoiDungGoc = "Bán đất TP Vinh 100m2 giá 2 tỷ 0912345678",
    Urltin = "https://www.tiktok.com/@test/video/123",
    NgayDangNguon = oldPostTime,
    NgayThuThap = recentCrawlTime
};
var mappedCrawledOffer = SalerDealMatcher.BuildOfferFromCrawledPost(crawledOfferTimeRow, ["Nghệ An"], []);
var mappedCrawledDemand = SalerDealMatcher.BuildBuyerFromDemandPost(new NhaTot.Domain.Entities.DuLieuThuThap
{
    MaDuLieu = 99002,
    TieuDe = "Cần mua đất Vinh tầm 2 tỷ",
    NoiDungGoc = "Cần mua đất Vinh tầm 2 tỷ 0912345678",
    NgayDangNguon = oldPostTime,
    NgayThuThap = recentCrawlTime
}, ["Nghệ An"], []);
if (mappedCrawledOffer.CreatedAtUtc != oldPostTime || mappedCrawledOffer.SourceLabel != "Tool Cào TikTok"
    || mappedCrawledDemand.CreatedAtUtc != oldPostTime)
{
    throw new Exception($"SalerDealMatcher must prefer NgayDangNguon over NgayThuThap and keep TikTok SourceLabel fallback: offer={mappedCrawledOffer.CreatedAtUtc:O}/{mappedCrawledOffer.SourceLabel}, demand={mappedCrawledDemand.CreatedAtUtc:O}");
}

// --- Pay-per-Match Dual Pitch, Blind Sanitization, Competitor Interception, Auth & BayGia Source Binding checks ---
if (SalerDealMatcher.MaskPhone("0912345678") != "0912***678")
    throw new Exception($"MaskPhone failed: {SalerDealMatcher.MaskPhone("0912345678")}");

var compBuyer = new SalerBuyerDemandDto
{
    DemandKey = "LEAD_888",
    BuyerName = "Nguyễn Văn Khách",
    BuyerPhone = "0988777666",
    Ward = "Phường Hưng Dũng",
    Province = "Tỉnh Nghệ An",
    BudgetMaxVnd = 2_600_000_000m,
    ChannelName = "BĐS Đất Xanh Nghệ An",
    SummaryText = "ib giá lô này ạ 0988777666"
};
var leakyOffer = new SalerSellerOfferDto
{
    OfferKey = "CRAWL_777",
    Title = "Bán đất số nhà 12B ngõ 45 Hưng Dũng 100m2 giá 2.4 tỷ LH 0912345678 https://facebook.com/groups/abc/posts/999",
    Ward = "Phường Hưng Dũng",
    District = "Thành phố Vinh",
    Province = "Tỉnh Nghệ An",
    PropertyType = "Đất nền",
    TransactionType = "BAN",
    Area = 100m,
    PriceVnd = 2_400_000_000m,
    PriceDisplay = "2 tỷ 400",
    IsBargain = true,
    AiDiffPercent = -12.5,
    SellerRole = "OWNER",
    SellerName = "Chủ Nhà Thật",
    SellerPhone = "0912345678",
    ListingUrl = "https://facebook.com/groups/abc/posts/999"
};
var dualPitch = SalerDealMatcher.BuildStructuredDualPitch(
    compBuyer,
    leakyOffer,
    92,
    ["Đúng phường/xã (Tầng 1)", "Giá sát ngân sách"],
    "NT-261216-ABCD");

if (!dualPitch.IsCompetitorInterception || dualPitch.CompetitorChannelName != "BĐS Đất Xanh Nghệ An")
    throw new Exception("BuildStructuredDualPitch failed competitor channel interception detection.");
if (dualPitch.BuyerPitch.Contains("0912345678", StringComparison.Ordinal)
    || dualPitch.BuyerPitch.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)
    || dualPitch.BuyerPitch.Contains("12B", StringComparison.OrdinalIgnoreCase)
    || dualPitch.BuyerPitch.Contains("ngõ 45", StringComparison.OrdinalIgnoreCase)
    || dualPitch.BuyerPitch.Contains("/Keo/", StringComparison.OrdinalIgnoreCase)
    || !dualPitch.BuyerPitch.Contains("12.5%", StringComparison.Ordinal))
{
    throw new Exception($"BuyerPitch leaked sensitive info, contained /Keo/ link, or missed AI insight: {dualPitch.BuyerPitch}");
}
if (dualPitch.SellerPitch.Contains("0988777666", StringComparison.Ordinal)
    || dualPitch.SellerPitch.Contains("Nguyễn Văn Khách", StringComparison.Ordinal)
    || dualPitch.SellerPitch.Contains("/Keo/", StringComparison.OrdinalIgnoreCase)
    || !dualPitch.SellerPitch.Contains("NT-261216-ABCD", StringComparison.Ordinal))
{
    throw new Exception($"SellerPitch leaked buyer identity, contained /Keo/ link, or missed deal code: {dualPitch.SellerPitch}");
}

if (Directory.Exists(webRoot))
{
    if (File.Exists(Path.Combine(webRoot, "Controllers", "KeoController.cs"))
        || Directory.Exists(Path.Combine(webRoot, "Views", "Keo")))
    {
        throw new Exception("Unrealistic /Keo self-confirmation controller or views must remain removed.");
    }
    var saleRadarView = File.ReadAllText(Path.Combine(webRoot, "Views", "SaleRadar", "Index.cshtml"));
    if (saleRadarView.Contains("/Keo/", StringComparison.OrdinalIgnoreCase)
        || saleRadarView.Contains("BienBan", StringComparison.OrdinalIgnoreCase))
    {
        throw new Exception("SaleRadar/Index.cshtml must not contain /Keo/ or BienBan links.");
    }
}

AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.UnlockMatchedDeal), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.UpdateUnlockedDealStatus), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController), nameof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController.UpdateMatchUnlockFee), typeof(HttpPostAttribute), true, true);

// Verify BayGia TaoMucTieu binds SelectedSources & CustomFacebookUrls cleanly
{
    using var scope = provider.CreateScope();
    var form = new FormCollection(new Dictionary<string, StringValues>
    {
        ["FormTao.MaLoaiBds"] = "1",
        ["FormTao.LoaiGiaoDich"] = "BAN",
        ["FormTao.NganSachMaxVnd"] = "2000000000",
        ["FormTao.SelectedSources"] = new StringValues(new[] { "FACEBOOK", "TIKTOK" }),
        ["FormTao.CustomFacebookUrls"] = "https://www.facebook.com/groups/batdongsannghean247"
    });
    var action = new ActionContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider }, new RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor());
    var metadata = scope.ServiceProvider.GetRequiredService<IModelMetadataProvider>().GetMetadataForType(typeof(TaoMucTieuBayGiaViewModel));
    var binder = scope.ServiceProvider.GetRequiredService<IModelBinderFactory>().CreateBinder(new ModelBinderFactoryContext { Metadata = metadata, BindingInfo = binding, CacheToken = parameter });
    var ctx = DefaultModelBindingContext.CreateBindingContext(action, new FormValueProvider(BindingSource.Form, form, CultureInfo.InvariantCulture), metadata, binding, "FormTao");
    await binder.BindModelAsync(ctx);
    var bound = (TaoMucTieuBayGiaViewModel)ctx.Result.Model!;
    if (bound.SelectedSources == null || bound.SelectedSources.Count != 2
        || !bound.SelectedSources.Contains("FACEBOOK")
        || string.IsNullOrWhiteSpace(bound.CustomFacebookUrls))
    {
        throw new Exception("TaoMucTieuBayGiaViewModel failed to bind SelectedSources / CustomFacebookUrls.");
    }
}

// --- Group 1 User Features: Wallet sign/label helper, Safe role upgrade guard & Auth/CSRF contracts ---
if (WalletTransactionHelper.GetSignKind("MO_KHOA_KEO_MATCH", 20000m) != "MINUS"
    || WalletTransactionHelper.GetSignKind("NANG_CAP_PRO", 100000m) != "MINUS"
    || WalletTransactionHelper.GetSignKind("TAM_GIU_COC", 100000m) != "MINUS"
    || WalletTransactionHelper.GetSignKind("TRU_DIEM", 50000m) != "MINUS"
    || WalletTransactionHelper.GetSignKind("NAP_TIEN_QR", 50000m) != "PLUS"
    || WalletTransactionHelper.GetSignKind("HOAN_COC", 100000m) != "PLUS"
    || WalletTransactionHelper.GetSignKind("CHO_DUYET_NAP", 100000m) != "PENDING"
    || WalletTransactionHelper.GetSignKind("TU_CHOI_NAP", 100000m) != "REJECTED"
    || WalletTransactionHelper.GetLabel("MO_KHOA_KEO_MATCH") != "Mở khóa Kèo Match")
{
    throw new Exception("WalletTransactionHelper sign classification or label mapping failed.");
}

if (NguoiDungController.ResolveSafeRoleTransition(1, true) != 2
    || NguoiDungController.ResolveSafeRoleTransition(1, false) != 1
    || NguoiDungController.ResolveSafeRoleTransition(2, true) != 2
    || NguoiDungController.ResolveSafeRoleTransition(3, true) != 3
    || NguoiDungController.ResolveSafeRoleTransition(4, true) != 4
    || NguoiDungController.ResolveSafeRoleTransition(4, false) != 4)
{
    throw new Exception("NguoiDungController.ResolveSafeRoleTransition violated privilege escalation guard.");
}

AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.HoSo), typeof(HttpGetAttribute), true, false);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.CapNhatHoSo), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.DoiMatKhau), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.NapTienTest), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(TinDangController), nameof(TinDangController.CapNhatGia), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(TinDangController), nameof(TinDangController.ReopenListing), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController), nameof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController.ApproveTopupRequest), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController), nameof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController.RejectTopupRequest), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController), nameof(NhaTot.Web.Areas.Admin.Controllers.QuanLyViController.ToggleAutoApproveDemo), typeof(HttpPostAttribute), true, true);

var editGet = typeof(TinDangController).GetMethod(nameof(TinDangController.ChinhSua), [typeof(long), typeof(CancellationToken)]);
var editPost = typeof(TinDangController).GetMethod(nameof(TinDangController.ChinhSua), [typeof(long), typeof(ChinhSuaTinViewModel), typeof(CancellationToken)]);
if (editGet == null || !editGet.GetCustomAttributes(typeof(HttpGetAttribute), false).Any()
    || editPost == null || !editPost.GetCustomAttributes(typeof(HttpPostAttribute), false).Any()
    || !editPost.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false).Any())
{
    throw new Exception("TinDangController.ChinhSua GET/POST auth or CSRF attributes missing.");
}

// --- Group 2 User Features: UserNotificationHelper deep-links, appointment permission rules & Auth/CSRF contracts ---
if (UserNotificationHelper.GetMeta("LICH_HEN").DefaultUrl != "/NguoiDung/LichHen"
    || UserNotificationHelper.GetMeta("VI_DIEM").DefaultUrl != "/NguoiDung/QuanLyVi"
    || UserNotificationHelper.GetMeta("TIN_DANG").DefaultUrl != "/NguoiDung/QuanLyTin"
    || UserNotificationHelper.GetMeta("BAY_GIA").DefaultUrl != "/BayGia"
    || UserNotificationHelper.GetMeta("KEO_MATCH").DefaultUrl != "/SaleRadar"
    || UserNotificationHelper.GetMeta("UNKNOWN_KIND").DefaultUrl != "/NguoiDung/ThongBao")
{
    throw new Exception("UserNotificationHelper.GetMeta default URL mapping failed.");
}

if (UserNotificationHelper.ResolveTargetUrl("BAY_GIA", "Bẫy Giá tìm thấy 2 tin", "Mục tiêu #88 vừa khớp 2 tin mới.") != "/BayGia/ChiTiet/88"
    || UserNotificationHelper.ResolveTargetUrl("NHU_CAU", "Có 3 khách mua khớp tin #412", "Chi tiết") != "/TinDang/NhuCau/412"
    || UserNotificationHelper.ResolveTargetUrl("TIN_DANG", "Tin đăng #501 đã được duyệt hiển thị", "Chi tiết") != "/TinDang/ChiTiet/501"
    || UserNotificationHelper.ResolveTargetUrl("TIN_DANG", "Tin đăng #501 bị từ chối kiểm duyệt", "Lý do: thiếu ảnh") != "/NguoiDung/QuanLyTin?status=REJECTED"
    || UserNotificationHelper.ResolveTargetUrl("LICH_HEN", "Khách hẹn xem BĐS #501", "Chi tiết") != "/NguoiDung/LichHen?scope=HOSTED"
    || UserNotificationHelper.ResolveTargetUrl("LICH_HEN", "Lịch hẹn #10 đã được Chủ tin xác nhận!", "Chi tiết") != "/NguoiDung/LichHen")
{
    throw new Exception("UserNotificationHelper.ResolveTargetUrl smart deep-link resolution failed.");
}

var refNow = new DateTime(2026, 12, 16, 12, 0, 0);
if (UserNotificationHelper.FormatRelativeTime(refNow.AddSeconds(-15), refNow) != "Vừa xong"
    || UserNotificationHelper.FormatRelativeTime(refNow.AddMinutes(-8), refNow) != "8 phút trước"
    || UserNotificationHelper.FormatRelativeTime(refNow.AddHours(-3), refNow) != "3 giờ trước")
{
    throw new Exception("UserNotificationHelper.FormatRelativeTime failed.");
}

// Verify listing owner CAN cancel, confirm, and complete appointments, while strangers cannot
if (!UserNotificationHelper.CanUserCancelAppointment(userId: 20, maNguoiTao: 10, maNguoiGuiYeuCau: 10, maChuTin: 20, status: "CHO_XAC_NHAN")
    || !UserNotificationHelper.CanUserCancelAppointment(userId: 10, maNguoiTao: 10, maNguoiGuiYeuCau: 10, maChuTin: 20, status: "DA_XAC_NHAN")
    || UserNotificationHelper.CanUserCancelAppointment(userId: 99, maNguoiTao: 10, maNguoiGuiYeuCau: 10, maChuTin: 20, status: "CHO_XAC_NHAN")
    || UserNotificationHelper.CanUserCancelAppointment(userId: 20, maNguoiTao: 10, maNguoiGuiYeuCau: 10, maChuTin: 20, status: "DA_XEM_NHA")
    || UserNotificationHelper.CanUserCancelAppointment(userId: 20, maNguoiTao: 10, maNguoiGuiYeuCau: 10, maChuTin: 20, status: "DA_HUY"))
{
    throw new Exception("UserNotificationHelper.CanUserCancelAppointment authorization or state rule failed.");
}

if (!UserNotificationHelper.CanOwnerConfirmAppointment(userId: 20, maChuTin: 20, status: "CHO_XAC_NHAN")
    || UserNotificationHelper.CanOwnerConfirmAppointment(userId: 10, maChuTin: 20, status: "CHO_XAC_NHAN")
    || UserNotificationHelper.CanOwnerConfirmAppointment(userId: 20, maChuTin: 20, status: "DA_XAC_NHAN")
    || !UserNotificationHelper.CanOwnerCompleteAppointment(userId: 20, maChuTin: 20, status: "DA_XAC_NHAN")
    || UserNotificationHelper.CanOwnerCompleteAppointment(userId: 10, maChuTin: 20, status: "DA_XAC_NHAN")
    || UserNotificationHelper.CanOwnerCompleteAppointment(userId: 20, maChuTin: 20, status: "CHO_XAC_NHAN"))
{
    throw new Exception("UserNotificationHelper owner confirm/complete rules failed.");
}

AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.XacNhanLichHen), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.HoanThanhLichHen), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.HuyLichHen), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.ThongBao), typeof(HttpGetAttribute), true, false);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.MoThongBao), typeof(HttpGetAttribute), true, false);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.DanhDauDaDoc), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.DanhDauDaDocTatCa), typeof(HttpPostAttribute), true, true);
AssertAction(typeof(NguoiDungController), nameof(NguoiDungController.BoLuuTin), typeof(HttpPostAttribute), true, true);

// --- Gmail OTP Password Reset, Pay-per-Match Saler Gmail Digest Masking & Channel Email Toggle checks ---
{
    var otpSvc = new NhaTot.Web.Services.Email.PasswordResetOtpService();
    var t0 = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
    var issued = otpSvc.IssueOtp("TestUser@gmail.com", t0);
    if (!issued.Allowed || string.IsNullOrEmpty(issued.OtpCode) || issued.OtpCode.Length != 6)
        throw new Exception("PasswordResetOtpService failed to issue 6-digit OTP.");

    var cooldownHit = otpSvc.IssueOtp("testuser@gmail.com", t0.AddSeconds(10));
    if (cooldownHit.Allowed || cooldownHit.CooldownRemainingSeconds <= 0)
        throw new Exception("PasswordResetOtpService failed to enforce resend cooldown.");

    var wrongOtp = otpSvc.VerifyAndConsume("testuser@gmail.com", "000000", t0.AddSeconds(15));
    if (wrongOtp.Valid && issued.OtpCode != "000000")
        throw new Exception("PasswordResetOtpService accepted wrong OTP.");

    var okVerify = otpSvc.VerifyAndConsume("testuser@gmail.com", issued.OtpCode, t0.AddSeconds(20));
    if (!okVerify.Valid)
        throw new Exception($"PasswordResetOtpService rejected valid OTP: {okVerify.ErrorMessage}");

    var replayVerify = otpSvc.VerifyAndConsume("testuser@gmail.com", issued.OtpCode, t0.AddSeconds(25));
    if (replayVerify.Valid)
        throw new Exception("PasswordResetOtpService allowed single-use OTP replay!");

    // 5-attempt brute-force lockout
    var issued2 = otpSvc.IssueOtp("lockout@gmail.com", t0);
    var badCode = issued2.OtpCode == "111111" ? "222222" : "111111";
    for (int i = 0; i < 5; i++)
    {
        otpSvc.VerifyAndConsume("lockout@gmail.com", badCode, t0.AddMinutes(1));
    }
    var afterLockout = otpSvc.VerifyAndConsume("lockout@gmail.com", issued2.OtpCode, t0.AddMinutes(1));
    if (afterLockout.Valid)
        throw new Exception("PasswordResetOtpService failed to invalidate OTP after 5 failed attempts.");

    // Saler Gmail Digest MUST mask phone numbers & strip raw contact to protect Pay-per-Match
    var sampleLead = new NhaTot.Domain.Entities.SocialCommentLead
    {
        CommenterName = "Nguyễn Khách Nóng",
        PhoneNumber = "0912888999",
        CommentText = "Tôi cần mua lô này, gọi tôi 0912888999 hoặc kết bạn https://facebook.com/khachnong",
        IntentScore = 92m,
        PostTitle = "Đất nền Đất Xanh TP Vinh"
    };
    var digestHtml = NhaTot.Web.Services.Email.TransactionalEmailService.BuildSalerRadarDigestHtml(
        "Trần Saler",
        "Fanpage Đất Xanh Nghệ An",
        77,
        [sampleLead],
        "http://localhost:5000");

    if (digestHtml.Contains("0912888999", StringComparison.Ordinal)
        || digestHtml.Contains("facebook.com/khachnong", StringComparison.Ordinal)
        || !digestHtml.Contains("0912***999", StringComparison.Ordinal)
        || !digestHtml.Contains("channelId=77", StringComparison.Ordinal))
    {
        throw new Exception("BuildSalerRadarDigestHtml leaked raw phone/profile URL or missed channel deep-link!");
    }
}

AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.ToggleChannelEmail), typeof(HttpPostAttribute), true, true);
var qmkPost = typeof(TaiKhoanController).GetMethod(nameof(TaiKhoanController.QuenMatKhau), [typeof(QuenMatKhauViewModel)]);
var dlmkPost = typeof(TaiKhoanController).GetMethod(nameof(TaiKhoanController.DatLaiMatKhau), [typeof(DatLaiMatKhauViewModel)]);
if (qmkPost == null || !qmkPost.GetCustomAttributes(typeof(HttpPostAttribute), false).Any() || !qmkPost.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false).Any()
    || dlmkPost == null || !dlmkPost.GetCustomAttributes(typeof(HttpPostAttribute), false).Any() || !dlmkPost.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false).Any())
{
    throw new Exception("TaiKhoanController QuenMatKhau / DatLaiMatKhau POST CSRF attributes missing.");
}

// --- Admin Overhaul: Consult status normalization, Admin self-lockout guard & Zero-Mojibake static regression check ---
if (!UserNotificationHelper.IsConsultPending("CHO_XU_LY")
    || !UserNotificationHelper.IsConsultPending("MOI")
    || !UserNotificationHelper.IsConsultPending("PENDING")
    || !UserNotificationHelper.IsConsultPending(null)
    || !UserNotificationHelper.IsConsultInProgress("DANG_TU_VAN")
    || !UserNotificationHelper.IsConsultInProgress("IN_PROGRESS")
    || !UserNotificationHelper.IsConsultClosed("DA_XU_LY")
    || !UserNotificationHelper.IsConsultClosed("DA_HUY")
    || !UserNotificationHelper.IsConsultClosed("CLOSED"))
{
    throw new Exception("UserNotificationHelper consult status normalization failed.");
}

if (!NhaTot.Web.Areas.Admin.Controllers.NguoiDungController.IsSelfAdminLockOrDemote(1, 1, isLockToggle: true)
    || !NhaTot.Web.Areas.Admin.Controllers.NguoiDungController.IsSelfAdminLockOrDemote(1, 1, newRole: 2)
    || NhaTot.Web.Areas.Admin.Controllers.NguoiDungController.IsSelfAdminLockOrDemote(1, 1, newRole: 4)
    || NhaTot.Web.Areas.Admin.Controllers.NguoiDungController.IsSelfAdminLockOrDemote(1, 2, isLockToggle: true)
    || NhaTot.Web.Areas.Admin.Controllers.NguoiDungController.IsSelfAdminLockOrDemote(1, 2, newRole: 1))
{
    throw new Exception("Admin NguoiDungController.IsSelfAdminLockOrDemote guard failed.");
}

{
    var adminRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "NhaTot.Web", "Areas", "Admin"));
    if (Directory.Exists(adminRoot))
    {
        var mojibakeTokens = new[] { "KhÃ´ng", "Lá»—i", "ThÃªm", "Cáº­p", "Ä‘Äƒng", "Ä Ã£", "PhÆ°á»", "Quáº­n" };
        foreach (var file in Directory.EnumerateFiles(adminRoot, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase)))
        {
            var text = File.ReadAllText(file);
            foreach (var bad in mojibakeTokens)
            {
                if (text.Contains(bad, StringComparison.Ordinal))
                    throw new Exception($"Mojibake token '{bad}' detected in {file}!");
            }
        }
    }
}

// --- Equivalent Property Type Group & Canonical Dropdown Deduplication checks ---
{
    var sampleTypes = new[]
    {
        (Id: 1, Name: "Đất nền / Đất thổ cư"),
        (Id: 2, Name: "Nhà phố / Nhà riêng"),
        (Id: 3, Name: "Căn hộ chung cư"),
        (Id: 4, Name: "Biệt thự / Liền kề"),
        (Id: 5, Name: "Mặt bằng / Cửa hàng cho thuê"),
        (Id: 6, Name: "Nhà"),
        (Id: 7, Name: "Căn hộ"),
        (Id: 8, Name: "Chung cư"),
        (Id: 9, Name: "Đất nền"),
        (Id: 10, Name: "Biệt thự")
    };

    if (!BayGiaRecommendationEngine.AreEquivalentTypes(1, "Đất nền / Đất thổ cư", 9, "Đất nền")
        || !BayGiaRecommendationEngine.AreEquivalentTypes(3, "Căn hộ chung cư", 7, "Căn hộ")
        || !BayGiaRecommendationEngine.AreEquivalentTypes(3, "Căn hộ chung cư", 8, "Chung cư")
        || BayGiaRecommendationEngine.AreEquivalentTypes(5, "Mặt bằng / Cửa hàng cho thuê", 6, "Nhà")
        || BayGiaRecommendationEngine.AreEquivalentTypes(1, "Đất nền / Đất thổ cư", 6, "Nhà"))
    {
        throw new Exception("BayGiaRecommendationEngine.AreEquivalentTypes failed group equivalence checks.");
    }

    var datEquivIds = BayGiaRecommendationEngine.ResolveEquivalentTypeIds(sampleTypes, 1, null, x => x.Id, x => x.Name);
    if (!datEquivIds.Contains(1) || !datEquivIds.Contains(9) || datEquivIds.Length != 2)
        throw new Exception($"Expected equivalent DAT IDs {{1, 9}}, got [{string.Join(", ", datEquivIds)}]");

    var canHoEquivIds = BayGiaRecommendationEngine.ResolveEquivalentTypeIds(sampleTypes, 3, null, x => x.Id, x => x.Name);
    if (!canHoEquivIds.Contains(3) || !canHoEquivIds.Contains(7) || !canHoEquivIds.Contains(8) || canHoEquivIds.Length != 3)
        throw new Exception($"Expected equivalent CAN_HO IDs {{3, 7, 8}}, got [{string.Join(", ", canHoEquivIds)}]");

    var canonical = BayGiaRecommendationEngine.SelectCanonicalPropertyTypes(sampleTypes, x => x.Id, x => x.Name);
    if (canonical.Count != 5
        || canonical[0].Id != 9
        || canonical[1].Id != 6
        || canonical[2].Id != 7
        || canonical[3].Id != 10
        || canonical[4].Id != 5)
    {
        throw new Exception($"SelectCanonicalPropertyTypes unexpected order/count: [{string.Join(", ", canonical.Select(c => $"{c.Id}:{c.Name}"))}]");
    }
}

// --- SaleRadar Cohesion, Comment Dedupe Without Phone/Ward & Multi-Source/Province/Token Filter checks ---
{
    AssertAction(typeof(SaleRadarController), nameof(SaleRadarController.CauHinhExtension), typeof(HttpGetAttribute), true, false);

    var dupCmt1 = new SalerBuyerDemandDto
    {
        DemandKey = "COMMENT_43",
        LeadId = 43,
        ChannelId = 8,
        BuyerName = "Duyên Hồ",
        FacebookProfileUrl = "https://www.facebook.com/duyen.ho.120047",
        OriginalPostUrl = "https://www.facebook.com/groups/batdongsannghean247/posts/40664507706530417",
        SummaryText = "Lô sát Lucky Arita này giá thương lượng còn bớt được không anh chị?",
        IntentScore = 78m,
        Status = "NEW",
        CreatedAtUtc = refTs.AddMinutes(-20)
    };
    var dupCmt2 = new SalerBuyerDemandDto
    {
        DemandKey = "COMMENT_44",
        LeadId = 44,
        ChannelId = 8,
        BuyerName = "Duyên Hồ",
        FacebookProfileUrl = "https://www.facebook.com/duyen.ho.120047",
        OriginalPostUrl = "https://www.facebook.com/groups/batdongsannghean247/permalink/40664507706530417",
        SummaryText = "Lô sát Lucky Arita này giá thương lượng còn bớt được không anh chị?",
        IntentScore = 82m,
        Status = "NEW",
        CreatedAtUtc = refTs.AddMinutes(-5)
    };
    var distinctCmt = new SalerBuyerDemandDto
    {
        DemandKey = "COMMENT_45",
        LeadId = 45,
        ChannelId = 8,
        BuyerName = "Hoàng Tuấn",
        SummaryText = "Lô sát Lucky Arita này giá thương lượng còn bớt được không anh chị?",
        IntentScore = 80m,
        Status = "NEW",
        CreatedAtUtc = refTs.AddMinutes(-3)
    };
    var dedupedCmts = SalerDealMatcher.DeduplicateBuyers([dupCmt1, dupCmt2, distinctCmt]);
    if (dedupedCmts.Count != 2 || dedupedCmts.Count(x => x.BuyerName == "Duyên Hồ") != 1)
        throw new Exception($"DeduplicateBuyers failed to merge identical unkeyed comments: count={dedupedCmts.Count}");

    if (SaleRadarController.NormalizeOfferSourceFilter("nhatot, batdongsan, INVALID") != "NHATOT,BATDONGSAN"
        || SaleRadarController.NormalizeProvinceFilter("Nghệ An") != "NGHE_AN"
        || SaleRadarController.NormalizeProvinceFilter("Tỉnh Hà Tĩnh") != "HA_TINH")
    {
        throw new Exception("SaleRadarController source/province filter normalization failed.");
    }

    var nhatotOffer = new SalerSellerOfferDto { OfferKey = "CRAWL_1", SourceDataId = 1, SourceLabel = "NhaTot.com (Playwright)", Title = "Bán lô góc mặt đường Nguyễn Văn Cừ", Ward = "Phường Hưng Bình", Province = "Tỉnh Nghệ An", PropertyType = "Đất nền" };
    var fbOffer = new SalerSellerOfferDto { OfferKey = "CRAWL_2", SourceDataId = 2, SourceLabel = "Facebook (Playwright)", Title = "Đất Hưng Bình chính chủ", Ward = "Phường Hưng Bình", Province = "Tỉnh Nghệ An", PropertyType = "Đất nền" };

    if (!SaleRadarController.MatchesSourceFilterSet("NHATOT,BATDONGSAN", SaleRadarController.ResolveOfferPlatformCode(nhatotOffer), true)
        || SaleRadarController.MatchesSourceFilterSet("NHATOT,BATDONGSAN", SaleRadarController.ResolveOfferPlatformCode(fbOffer), true))
    {
        throw new Exception("SaleRadarController.MatchesSourceFilterSet failed multi-source crawl filter check.");
    }

    var normHungBinh = SalerDealMatcher.NormalizeKey("đất Hưng Bình");
    if (!SaleRadarController.MatchesTokenizedQuery(normHungBinh, $"{nhatotOffer.Title} {nhatotOffer.Ward} {nhatotOffer.PropertyType}")
        || SaleRadarController.MatchesTokenizedQuery(normHungBinh, "Căn hộ chung cư Phường Trường Thi Tỉnh Nghệ An"))
    {
        throw new Exception("SaleRadarController.MatchesTokenizedQuery failed non-contiguous token matching.");
    }

    if (!SaleRadarController.MatchesProvinceCode("NGHE_AN", "Tỉnh Nghệ An", null, "Phường Hưng Bình")
        || SaleRadarController.MatchesProvinceCode("HA_TINH", "Tỉnh Nghệ An", null, "Phường Hưng Bình")
        || !SaleRadarController.MatchesProvinceCode("HA_TINH", null, null, "Huyện Nghi Xuân"))
    {
        throw new Exception("SaleRadarController.MatchesProvinceCode failed province isolation checks.");
    }

    // --- Part VIII: Paid Seller Buyer Discovery (MoKhoaTimNguoiMua, TimNguoiMuaMxh, MoiKhachBayGiaXemTin) ---
    AssertAction(typeof(TinDangController), nameof(TinDangController.MoKhoaTimNguoiMua), typeof(HttpPostAttribute), true, true);
    AssertAction(typeof(TinDangController), nameof(TinDangController.TimNguoiMuaMxh), typeof(HttpPostAttribute), true, true);
    AssertAction(typeof(TinDangController), nameof(TinDangController.MoiKhachBayGiaXemTin), typeof(HttpPostAttribute), true, true);

    if (WalletTransactionHelper.GetSignKind(WalletTransactionHelper.TypeUnlockBuyerSearch) != "MINUS"
        || WalletTransactionHelper.GetLabel(WalletTransactionHelper.TypeUnlockBuyerSearch) != "Mở khóa Tìm người mua")
    {
        throw new Exception("WalletTransactionHelper MO_TIM_NGUOI_MUA sign/label check failed.");
    }

    if (UserNotificationHelper.ResolveTargetUrl("GOI_Y_TIN_DANG", "Chủ nhà mời bạn xem tin #2214", "Chi tiết tại /TinDang/ChiTiet/2214") != "/TinDang/ChiTiet/2214")
    {
        throw new Exception("UserNotificationHelper GOI_Y_TIN_DANG target URL resolution failed.");
    }

    if (SellerBuyerDiscoveryService.CanListingUseBuyerDiscovery(new NhaTot.Domain.Entities.TinDang { TrangThai = "PENDING" }, out var pendingReason)
        || string.IsNullOrWhiteSpace(pendingReason)
        || SellerBuyerDiscoveryService.CanListingUseBuyerDiscovery(new NhaTot.Domain.Entities.TinDang { TrangThai = "REJECTED" }, out _)
        || SellerBuyerDiscoveryService.CanListingUseBuyerDiscovery(new NhaTot.Domain.Entities.TinDang { TrangThai = "APPROVED", ClosedAtUtc = DateTime.UtcNow }, out _)
        || !SellerBuyerDiscoveryService.CanListingUseBuyerDiscovery(new NhaTot.Domain.Entities.TinDang { TrangThai = "APPROVED", ClosedAtUtc = null }, out _))
    {
        throw new Exception("SellerBuyerDiscoveryService.CanListingUseBuyerDiscovery status guard failed.");
    }

    var tier1 = SellerBuyerDiscoveryService.EvaluateLocationTier(122, "hung binh", 1, "vinh", 1, "nghe an", 122, "hung binh", 1, "vinh", 1, "nghe an");
    var tier2 = SellerBuyerDiscoveryService.EvaluateLocationTier(122, "hung binh", 1, "vinh", 1, "nghe an", 123, "hung dung", 1, "vinh", 1, "nghe an");
    var tier3 = SellerBuyerDiscoveryService.EvaluateLocationTier(122, "hung binh", 1, "vinh", 1, "nghe an", null, "", 2, "nghi loc", 1, "nghe an");
    var tierOtherProv = SellerBuyerDiscoveryService.EvaluateLocationTier(122, "hung binh", 1, "vinh", 1, "nghe an", null, "", 10, "ha tinh", 2, "ha tinh");
    if (tier1.Tier != 1 || tier2.Tier != 2 || tier3.Tier != 3 || tierOtherProv.Tier != 0)
    {
        throw new Exception($"SellerBuyerDiscoveryService.EvaluateLocationTier failed: t1={tier1.Tier}, t2={tier2.Tier}, t3={tier3.Tier}, other={tierOtherProv.Tier}");
    }

    if (!SellerBuyerDiscoveryService.EvaluateBudgetCompatibility(3_600_000_000m, 4_000_000_000m, 4_000_000_000m).IsCompatible
        || !SellerBuyerDiscoveryService.EvaluateBudgetCompatibility(4_400_000_000m, 4_000_000_000m, 4_000_000_000m).IsCompatible
        || SellerBuyerDiscoveryService.EvaluateBudgetCompatibility(7_000_000_000m, 4_000_000_000m, 4_000_000_000m).IsCompatible
        || SellerBuyerDiscoveryService.EvaluateBudgetCompatibility(1_500_000_000m, 4_000_000_000m, 4_000_000_000m).IsCompatible)
    {
        throw new Exception("SellerBuyerDiscoveryService.EvaluateBudgetCompatibility tolerance check failed.");
    }

    if (SellerBuyerDiscoveryService.MaskPhoneForPreview("0923268682") != "0923***682")
    {
        throw new Exception("SellerBuyerDiscoveryService.MaskPhoneForPreview failed.");
    }

    // --- Part IX: Full-System Multi-Actor Cross-Flow & Real-Data Hygiene Guards (BUG-01..BUG-06) ---
    {
        // BUG-01: HuggingFace static training rows excluded from CrawlSuggestionService & Admin BayGia
        var dummyService = new CrawlSuggestionService(null!);
        var demandProfile = new BayGiaDemandProfile("BAN", 9, "Đất nền", 1, 1, 122, 1_500_000_000m, 3_500_000_000m, 80m, null, null, null, null);
        var hfPost = new NhaTot.Domain.Entities.DuLieuThuThap
        {
            MaDuLieu = 99001,
            TrangThaiXuLy = "APPROVED",
            LoaiNoiDungDaDuyet = "OFFER",
            LoaiGiaoDichDaDuyet = "BAN",
            MaLoaiBdsDaDuyet = 9,
            MaPhuongXaDaDuyet = 122,
            GiaRaoVnd = "2500000000",
            DienTich = 100m,
            TieuDe = "Bán đất Hưng Bình mẫu tĩnh",
            MaNguonNavigation = new NhaTot.Domain.Entities.NguonDuLieu { TenNguon = "HuggingFace vietnam-real-estates-2" }
        };
        if (dummyService.EvaluateCrawlDataForDemand(demandProfile, hfPost, "Đất nền", 1, 1, "TP Vinh", "Phường Hưng Bình", "Nghệ An") != null)
        {
            throw new Exception("BUG-01 regression: HuggingFace static row must be excluded from EvaluateCrawlDataForDemand.");
        }

        var realCrawlPost = new NhaTot.Domain.Entities.DuLieuThuThap
        {
            MaDuLieu = 99002,
            TrangThaiXuLy = "APPROVED",
            LoaiNoiDungDaDuyet = "OFFER",
            LoaiGiaoDichDaDuyet = "BAN",
            MaLoaiBdsDaDuyet = 9,
            MaPhuongXaDaDuyet = 122,
            GiaRaoVnd = "2500000000",
            DienTich = 100m,
            TieuDe = "Bán đất Hưng Bình chính chủ",
            MaNguonNavigation = new NhaTot.Domain.Entities.NguonDuLieu { TenNguon = "NhaTot.com" }
        };
        if (dummyService.EvaluateCrawlDataForDemand(demandProfile, realCrawlPost, "Đất nền", 1, 1, "TP Vinh", "Phường Hưng Bình", "Nghệ An") == null)
        {
            throw new Exception("BUG-01 regression: Real NhaTot.com crawled row must still qualify in EvaluateCrawlDataForDemand.");
        }

        // BUG-02: Unapproved / closed listing visibility protection
        if (!UserNotificationHelper.CanViewListingDetail("APPROVED", null, 10, null, false)
            || UserNotificationHelper.CanViewListingDetail("PENDING", null, 10, null, false)
            || UserNotificationHelper.CanViewListingDetail("PENDING", null, 10, 99, false)
            || !UserNotificationHelper.CanViewListingDetail("PENDING", null, 10, 10, false)
            || !UserNotificationHelper.CanViewListingDetail("PENDING", null, 10, 5, true)
            || UserNotificationHelper.CanViewListingDetail("APPROVED", DateTime.UtcNow, 10, null, false)
            || !UserNotificationHelper.CanViewListingDetail("APPROVED", DateTime.UtcNow, 10, 10, false))
        {
            throw new Exception("BUG-02 regression: UserNotificationHelper.CanViewListingDetail visibility guard failed.");
        }

        // BUG-03 & BUG-04: Consultation contact fallback & TU_VAN notification routing
        if (UserNotificationHelper.GetMeta("TU_VAN").Label != "Tư vấn BĐS"
            || UserNotificationHelper.ResolveTargetUrl("TU_VAN", "Chuyên viên tiếp nhận yêu cầu", "Tư vấn tin #2214 — Nguyễn Văn A") != "/TinDang/ChiTiet/2214"
            || UserNotificationHelper.ResolveTargetUrl("TU_VAN", "Cập nhật tiến độ", "Yêu cầu #18 đang được xử lý") != "/NguoiDung/LichHen")
        {
            throw new Exception("BUG-03 regression: TU_VAN notification meta/URL resolution failed.");
        }

        var guestParsed = UserNotificationHelper.ResolveConsultationContact(
            null,
            null,
            "Chuyên viên Tư vấn",
            "0900111222",
            "[Yêu cầu tư vấn tin #2214 - Họ tên: Trần Khách Vãng Lai - SĐT: 0912345678]: Cần xem đất chiều nay",
            "Tư vấn tin #2214 — Trần Khách Vãng Lai",
            creatorVaiTro: 3);
        if (guestParsed.Name != "Trần Khách Vãng Lai" || guestParsed.Phone != "0912345678")
        {
            throw new Exception($"BUG-03 regression: Guest contact extraction failed: Name='{guestParsed.Name}', Phone='{guestParsed.Phone}'");
        }

        var directBuyerAppt = UserNotificationHelper.ResolveConsultationContact(
            null,
            null,
            "Lê Người Mua",
            "0987654321",
            "Xem thực địa buổi sáng",
            null,
            creatorVaiTro: 1);
        if (directBuyerAppt.Name != "Lê Người Mua" || directBuyerAppt.Phone != "0987654321")
        {
            throw new Exception($"BUG-04 regression: Direct buyer appointment contact fallback failed: Name='{directBuyerAppt.Name}', Phone='{directBuyerAppt.Phone}'");
        }

        if (!UserNotificationHelper.IsConsultClosed("DA_HOAN_THANH") || !UserNotificationHelper.IsConsultClosed("DA_DONG"))
        {
            throw new Exception("BUG-03 regression: IsConsultClosed must recognize DA_HOAN_THANH and DA_DONG.");
        }

        // BUG-05 & BUG-06 static source assertions
        if (Directory.Exists(webRoot))
        {
            var homeCs = File.ReadAllText(Path.Combine(webRoot, "Controllers", "HomeController.cs"));
            if (!homeCs.Contains("SelectCanonicalPropertyTypes", StringComparison.Ordinal)
                || !homeCs.Contains("WhereTypeIdIn", StringComparison.Ordinal))
            {
                throw new Exception("BUG-05 regression: HomeController must use canonical property types and WhereTypeIdIn.");
            }

            var consultantYcCs = File.ReadAllText(Path.Combine(webRoot, "Areas", "Consultant", "Controllers", "YeuCauTuVanController.cs"));
            if (!consultantYcCs.Contains("ClosedAtUtc == null", StringComparison.Ordinal)
                || !consultantYcCs.Contains("WhereTypeIdIn", StringComparison.Ordinal)
                || !consultantYcCs.Contains("ResolveConsultationContact", StringComparison.Ordinal))
            {
                throw new Exception("BUG-03/05 regression: Consultant YeuCauTuVanController missing ClosedAtUtc/WhereTypeIdIn/ResolveConsultationContact.");
            }

            var dashboardCs = File.ReadAllText(Path.Combine(webRoot, "Areas", "Admin", "Controllers", "DashboardController.cs"));
            if (!dashboardCs.Contains("TypeUnlockBuyerSearch", StringComparison.Ordinal)
                || !dashboardCs.Contains("NANG_CAP_PRO", StringComparison.Ordinal)
                || !dashboardCs.Contains("TongDoanhThuDichVu", StringComparison.Ordinal))
            {
                throw new Exception("BUG-06 regression: Admin DashboardController missing full platform service revenue aggregation.");
            }

            var schemaInitCs = File.ReadAllText(Path.Combine(webRoot, "Services", "SocialBotSchemaInitializer.cs"));
            if (!schemaInitCs.Contains("READ_COMMITTED_SNAPSHOT ON", StringComparison.Ordinal)
                || !schemaInitCs.Contains("IX_TinDang_Status_Open_Newest", StringComparison.Ordinal)
                || !schemaInitCs.Contains("IX_DuLieuThuThap_Admin_Sort", StringComparison.Ordinal))
            {
                throw new Exception("BUG-07/09 regression: SocialBotSchemaInitializer missing READ_COMMITTED_SNAPSHOT ON or covering indexes.");
            }

            var extractionCtrlCs = File.ReadAllText(Path.Combine(webRoot, "Areas", "Admin", "Controllers", "SocialBotExtractionController.cs"));
            if (!extractionCtrlCs.Contains("Select(x => x.MaDuLieu)", StringComparison.Ordinal)
                || !extractionCtrlCs.Contains("showNoise", StringComparison.Ordinal))
            {
                throw new Exception("BUG-09/Noise regression: SocialBotExtractionController.DuLieu must use ID-first pagination and support showNoise.");
            }

            // TikTok Snowflake true-date extraction & anti-2025 checks
            var snowUrlUtc = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(
                "https://www.tiktok.com/@thuythaohandan/video/7391066544064744705");
            var snowIdUtc = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc("7391066544064744705");
            if (!snowUrlUtc.HasValue || !snowIdUtc.HasValue || snowUrlUtc.Value.Year != 2024 || snowUrlUtc != snowIdUtc)
            {
                throw new Exception($"TryExtractTikTokSnowflakeUtc failed to decode true creation date from Snowflake ID: got {snowUrlUtc:O}");
            }

            var refDec2026 = new DateTime(2026, 12, 17, 3, 0, 0, DateTimeKind.Utc);
            var parsedUnixStr = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("1797200000", refDec2026);
            var parsedLoose2025 = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("2025-8-14", refDec2026);
            var parsedShortMd = NhaTot.Web.Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc("12-16", refDec2026);
            if (!parsedUnixStr.HasValue || parsedUnixStr.Value.Year != 2026
                || !parsedLoose2025.HasValue || parsedLoose2025.Value.Year != 2025
                || !parsedShortMd.HasValue || parsedShortMd.Value.Year != 2026)
            {
                throw new Exception($"ParseSocialTimestampUtc failed Unix/loose-YMD/short-MD parsing: unix={parsedUnixStr:O}, y2025={parsedLoose2025:O}, md={parsedShortMd:O}");
            }

            // Multi-source quota & showNoise presence across all 5 crawler pages
            var multiCrawlerCs = File.ReadAllText(Path.Combine(webRoot, "Services", "Crawler", "MultiSourcePlaywrightCrawler.cs"));
            if (multiCrawlerCs.Contains("items.Count >= 3", StringComparison.Ordinal)
                || !multiCrawlerCs.Contains("BuildExpandedTikTokQueries", StringComparison.Ordinal)
                || !multiCrawlerCs.Contains("autoPages", StringComparison.Ordinal))
            {
                throw new Exception("Crawler quota regression: MultiSourcePlaywrightCrawler must expand TikTok sub-queries and Batdongsan/NhaTot pages up to MaxItemsPerSource.");
            }

            string[] crawlerViewsRequiringNoiseToggle =
            [
                Path.Combine(webRoot, "Views", "SaleRadar", "Index.cshtml"),
                Path.Combine(webRoot, "Views", "TinDang", "NhuCau.cshtml"),
                Path.Combine(webRoot, "Views", "BayGia", "ChiTiet.cshtml"),
                Path.Combine(webRoot, "Areas", "Admin", "Views", "SocialBot", "DuLieu.cshtml"),
                Path.Combine(webRoot, "Areas", "Admin", "Views", "SocialBot", "ToolCaoDuLieu.cshtml"),
                Path.Combine(webRoot, "Areas", "Admin", "Views", "SocialBot", "ToolCaoTikTok.cshtml")
            ];
            foreach (var viewPath in crawlerViewsRequiringNoiseToggle)
            {
                var viewSrc = File.ReadAllText(viewPath);
                if (!viewSrc.Contains("Hiện nhiễu", StringComparison.Ordinal))
                    throw new Exception($"Missing 'Hiện nhiễu' toggle in crawler view: {Path.GetFileName(viewPath)}");
            }

            var duyetViewSrc = File.ReadAllText(Path.Combine(webRoot, "Areas", "Admin", "Views", "SocialBot", "Duyet.cshtml"));
            if (!duyetViewSrc.Contains("value=\"NOISE\"", StringComparison.Ordinal))
                throw new Exception("Missing NOISE option in Admin SocialBot Duyet.cshtml.");
        }
    }
}

Console.WriteLine("Passed SaleRadar comment intent, UID+PostUrl dedupe, Dual-Quota limits, SaleRadarController auth, SalerDealMatcher, newest-first across all modes, noise toggle rules, all 6 Saler intelligence features, buyer-demand, 3-tier location, price tolerance, newest-first search/comment/GraphQL extraction, Pay-per-Match dual-pitch/auth, BayGia source-selection, Group-1 user profile/wallet/listing-edit, Group-2 2-way appointments/notifications/saved-listings, Gmail OTP/Saler-Digest/Appointment-Email, Admin overhaul/zero-mojibake, equivalent LoaiBds group, SaleRadar cohesion/live-filter, Paid Seller Buyer Discovery, and Full-System Multi-Actor BUG-01..BUG-06 checks.");
