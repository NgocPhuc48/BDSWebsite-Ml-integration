using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class MlOpsController : Controller
{
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Train([FromServices] NhaTot.Web.Services.ValuationTrainingService training)
    {
        try { TempData["TrainingMessage"] = await training.TrainAsync(); }
        catch (InvalidOperationException ex) { TempData["TrainingMessage"] = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbUpdateException)
        { TempData["TrainingMessage"] = "Không lưu được mô hình. Kiểm tra quyền ghi artifact và database; mô hình đang dùng được giữ nguyên."; }
        return RedirectToAction(nameof(Index));
    }
    private readonly NhaTotDbContext _context;

    public MlOpsController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/MlOps (Danh sÃ¡ch cÃ¡c phiÃªn báº£n Model AI + ÄÃ¡nh giÃ¡)
    public async Task<IActionResult> Index([FromServices] NhaTot.Web.Services.ValuationTrainingService training)
    {
        var modelList = await _context.PhienBanMoHinhs
            .Include(m => m.KetQuaDanhGiaMoHinhs)
            .OrderByDescending(m => m.NgayHuanLuyen)
            .ToListAsync();

        var internalCount = await _context.TinDangs.AsNoTracking().CountAsync(t =>
            t.TrangThai == "APPROVED"
            && t.LoaiGiaoDich == "BAN"
            && t.MaBdsNavigation != null
            && t.MaBdsNavigation.MaPhuongXaNavigation != null
            && t.GiaRaoVnd > 0
            && t.NgayDang != null);

        var crawlReadyCount = await (from p in _context.DuLieuThuThaps.AsNoTracking()
            join w in _context.PhuongXas.AsNoTracking() on p.MaPhuongXaDaDuyet equals w.MaPhuongXa
            where p.TrangThaiXuLy == "APPROVED"
                  && p.LoaiNoiDungDaDuyet == "OFFER"
                  && p.LoaiGiaoDichDaDuyet == "BAN"
                  && p.NgayDangNguon != null
            select p.MaDuLieu).CountAsync();

        var crawlPendingCount = await _context.DuLieuThuThaps.AsNoTracking().CountAsync(p =>
            p.TrangThaiXuLy == "EXTRACTED" || p.TrangThaiXuLy == "NEEDS_REVIEW");

        var cleanSamples = await training.DataAsync();

        ViewBag.ActiveModel = modelList.FirstOrDefault(m => m.TrangThai == "ACTIVE" && m.TenMoHinh == NhaTot.Web.Services.ValuationTrainingService.ModelName);
        ViewBag.TongSoModel = modelList.Count;
        ViewBag.TrainingTotalSamples = cleanSamples.Length;
        ViewBag.TrainingInternalCount = internalCount;
        ViewBag.TrainingCrawlCount = crawlReadyCount;
        ViewBag.TrainingCrawlPendingCount = crawlPendingCount;

        return View(modelList);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CrawlTrainingData(
        string? provinceScope,
        string[]? sources,
        int maxPages,
        bool autoTrain,
        [FromServices] NhaTot.Web.Services.Contracts.IMultiSourcePlaywrightCrawler crawler,
        [FromServices] NhaTot.Web.Services.ValuationTrainingService training,
        CancellationToken ct)
    {
        var provinces = (provinceScope ?? "NGHE_AN").Trim().ToUpperInvariant() switch
        {
            "HA_TINH" => new[] { "Hà Tĩnh" },
            "BOTH" => new[] { "Nghệ An", "Hà Tĩnh" },
            _ => new[] { "Nghệ An" }
        };

        var selectedSources = (sources ?? [])
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => s is "nhatot" or "batdongsan")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (selectedSources.Length == 0)
            selectedSources = ["nhatot", "batdongsan"];

        var clampedPages = Math.Clamp(maxPages <= 0 ? 3 : maxPages, 1, 10);

        var report = await crawler.CrawlForTrainingAsync(provinces, selectedSources, clampedPages, ct);
        var details = string.Join(" | ", report.Sources.Select(s =>
            $"{s.SourceName}: {s.Status} (tìm {s.Discovered}, mới {s.Inserted}, trùng {s.Duplicate}, đạt chuẩn ML {s.AutoApproved}" +
            (string.IsNullOrWhiteSpace(s.Message) ? ")" : $" — {s.Message})")));

        TempData["CrawlTrainingMessage"] =
            $"Thu thập dữ liệu huấn luyện xong ({string.Join(", ", provinces)}, {clampedPages} trang/nguồn): " +
            $"tìm thấy {report.TotalDiscovered} tin, thêm mới {report.TotalInserted} tin, đạt chuẩn ML tự duyệt {report.TotalAutoApproved} tin. {details}";

        if (autoTrain)
        {
            try { TempData["TrainingMessage"] = await training.TrainAsync(); }
            catch (InvalidOperationException ex) { TempData["TrainingMessage"] = ex.Message; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbUpdateException)
            { TempData["TrainingMessage"] = "Không lưu được mô hình. Kiểm tra quyền ghi artifact và database; mô hình đang dùng được giữ nguyên."; }
        }

        return RedirectToAction(nameof(Index));
    }

    // GET: Admin/MlOps/GetEvaluationMetrics/5 (Láº¥y cÃ¡c chá»‰ sá»‘ MAE, RMSE, R2 qua AJAX)
    [HttpGet]
    public async Task<IActionResult> GetEvaluationMetrics(int id)
    {
        var modelInfo = await _context.PhienBanMoHinhs
            .Include(m => m.KetQuaDanhGiaMoHinhs)
            .FirstOrDefaultAsync(m => m.MaPhienBan == id);

        if (modelInfo == null)
            return Json(new { success = false, message = "KhÃ´ng tÃ¬m tháº¥y thÃ´ng tin mÃ´ hÃ¬nh!" });

        var metrics = modelInfo.KetQuaDanhGiaMoHinhs.Select(k => new
        {
            k.MaKetQua,
            k.TapDuLieu,
            k.Mae,
            k.Rmse,
            k.R2,
            k.SoMau,
            NgayDanhGia = k.NgayDanhGia?.ToString("dd/MM/yyyy HH:mm")
        });

        return Json(new { 
            success = true, 
            modelName = modelInfo.TenMoHinh, 
            version = modelInfo.PhienBan, 
            metrics = metrics 
        });
    }

    // POST: Admin/MlOps/SetActiveModel/5 (KÃ­ch hoáº¡t phiÃªn báº£n lÃ m Production Model)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActiveModel(int id, [FromServices] NhaTot.Web.Services.ValuationTrainingService training)
    {
        var candidate = await _context.PhienBanMoHinhs.AsNoTracking().FirstOrDefaultAsync(x => x.MaPhienBan == id);
        if (candidate == null || await training.LoadAsync(candidate) == null)
            return Json(new { success = false, message = "Artifact chưa hợp lệ hoặc mô hình chưa đạt ngưỡng đánh giá." });
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var selectedModel = await _context.PhienBanMoHinhs.FindAsync(id);
            if (selectedModel == null)
                return Json(new { success = false, message = "KhÃ´ng tÃ¬m tháº¥y phiÃªn báº£n mÃ´ hÃ¬nh!" });

            // 1. Chuyá»ƒn táº¥t cáº£ cÃ¡c model cÅ© vá» tráº¡ng thÃ¡i DEPRECATED
            var activeModels = await _context.PhienBanMoHinhs
                .Where(m => m.TrangThai == "ACTIVE")
                .ToListAsync();

            foreach (var m in activeModels)
            {
                m.TrangThai = "DEPRECATED";
            }

            // 2. KÃ­ch hoáº¡t model má»›i Ä‘Æ°á»£c chá»n
            selectedModel.TrangThai = "ACTIVE";

            _context.PhienBanMoHinhs.UpdateRange(activeModels);
            _context.PhienBanMoHinhs.Update(selectedModel);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Json(new { 
                success = true, 
                message = $"ÄÃ£ kÃ­ch hoáº¡t phiÃªn báº£n v{selectedModel.PhienBan} lÃ m Production Model chÃ­nh!" 
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return Json(new { success = false, message = "Lá»—i khi kÃ­ch hoáº¡t Model: " + ex.Message });
        }
    }
}
