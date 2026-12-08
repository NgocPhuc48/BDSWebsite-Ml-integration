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

Console.WriteLine("Passed SaleRadar comment intent, UID+PostUrl dedupe, Dual-Quota limits, SaleRadarController auth, and SalerDealMatcher checks.");
