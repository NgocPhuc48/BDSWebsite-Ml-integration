using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services;
namespace NhaTot.Web.Controllers;

public class DinhGiaController(
    NhaTotDbContext db,
    IAiDinhGiaService valuation,
    SubscriptionService subscription,
    ILogger<DinhGiaController> logger) : Controller
{
    public async Task<IActionResult> Index()
    {
        ViewBag.DanhSachTinhThanh = await db.TinhThanhs.AsNoTracking()
            .Where(t => t.TrangThai == true)
            .OrderBy(t => t.MaTinh)
            .ToListAsync();

        var allTypes = await db.LoaiBds.AsNoTracking()
            .Where(l => l.TrangThai == true)
            .OrderBy(l => l.MaLoaiBds)
            .ToListAsync();
        var canonicalSaleTypes = BayGiaRecommendationEngine.SelectCanonicalPropertyTypes(
                allTypes,
                l => l.MaLoaiBds,
                l => l.TenLoaiBds)
            .Where(l => BayGiaRecommendationEngine.NormalizeTypeGroup(l.TenLoaiBds) != "MAT_BANG")
            .ToList();
        ViewBag.DanhSachLoaiBds = canonicalSaleTypes.Count > 0 ? canonicalSaleTypes : allTypes;

        var activeModel = await db.PhienBanMoHinhs.AsNoTracking()
            .Include(x => x.KetQuaDanhGiaMoHinhs)
            .Where(x => x.TenMoHinh == ValuationTrainingService.ModelName && x.TrangThai == "ACTIVE")
            .OrderByDescending(x => x.NgayHuanLuyen)
            .FirstOrDefaultAsync();
        ViewBag.ActiveModel = activeModel;
        ViewBag.ActiveEval = activeModel?.KetQuaDanhGiaMoHinhs.OrderByDescending(e => e.NgayDanhGia).FirstOrDefault();

        if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) && userId > 0)
        {
            var plan = await subscription.GetUserPlanStatusAsync(userId);
            ViewBag.PlanStatus = plan;
            if (plan.CanViewFullAnalytics)
            {
                ViewBag.LichSuDinhGia = await db.LichSuDinhGias.AsNoTracking()
                    .Include(x => x.MaLoaiBdsNavigation)
                    .Include(x => x.MaPhuongXaNavigation)
                    .Where(x => x.MaNguoiDung == userId)
                    .OrderByDescending(x => x.ThoiGianDinhGia)
                    .Take(10)
                    .ToListAsync();
            }
        }

        return View(new DinhGiaInputModel());
    }
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TinhGia([FromBody] DinhGiaInputModel input)
    {
        if (!ModelState.IsValid) return Json(new { success = false, message = "Vui lòng kiểm tra loại BĐS, phường/xã và diện tích." });

        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId <= 0)
        {
            return Json(new
            {
                success = false,
                requireLogin = true,
                message = "Vui lòng đăng nhập để sử dụng Định giá AI (Gói Free có 1 lượt miễn phí/tháng)."
            });
        }

        var plan = await subscription.GetUserPlanStatusAsync(userId);
        if (plan.AiUsedThisMonth >= plan.AiLimitPerMonth)
        {
            return Json(new
            {
                success = false,
                requireUpgrade = true,
                upgradeUrl = "/GoiDichVu",
                message = $"Bạn đã dùng hết {plan.AiLimitPerMonth} lượt Định giá AI trong tháng này ({plan.PlanName}). Nâng cấp gói Pro để mở khóa {SubscriptionService.ProAiLimitPerMonth} lượt/tháng."
            });
        }

        var result = (KetQuaDinhGiaViewModel)await valuation.DinhGiaBatDongSanAsync(input);
        if (result.Success)
        {
            try
            {
                db.LichSuDinhGias.Add(new LichSuDinhGia {
                    MaNguoiDung = userId,
                    MaPhienBan = result.MaPhienBan, MaPhuongXa = input.MaPhuongXa, MaLoaiBds = input.MaLoaiBds,
                    DienTich = input.DienTich, GiaDuDoanVnd = result.GiaDuDoanVnd,
                    GiaThapNhatVnd = result.GiaThapNhatVnd, GiaCaoNhatVnd = result.GiaCaoNhatVnd,
                    DoTinCay = result.DoTinCayPhanTram.HasValue ? (decimal)result.DoTinCayPhanTram.Value : null,
                    CanhBao = result.Message.Length > 1000 ? result.Message[..1000] : result.Message,
                    ThoiGianDinhGia = DateTime.Now });
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) { logger.LogWarning(ex, "Không lưu được lịch sử định giá."); }

            result.IsPro = plan.IsPro;
            result.AiLimit = plan.AiLimitPerMonth;
            result.AiRemaining = Math.Max(0, plan.AiLimitPerMonth - plan.AiUsedThisMonth - 1);

            if (!plan.CanViewFullAnalytics)
            {
                result.DoTinCayPhanTram = null;
                result.Message = "Đã hoàn tất định giá (Gói Free). Nâng cấp gói Pro (100.000đ/tháng) để xem đầy đủ Độ tin cậy (DoTinCay), Cảnh báo rủi ro và Lịch sử định giá.";
            }
        }
        return Json(result);
    }
}
