using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Email;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class PhanCongTuVanController : Controller
{
    private readonly NhaTotDbContext _context;

    public PhanCongTuVanController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/PhanCongTuVan
    public async Task<IActionResult> Index(string? trangThai, int? mucDoUuTien)
    {
        var normalizedStatus = (trangThai ?? "PENDING").Trim().ToUpperInvariant();
        if (normalizedStatus is not ("PENDING" or "IN_PROGRESS" or "CLOSED" or "ALL"))
        {
            normalizedStatus = "PENDING";
        }

        ViewBag.CurrentStatus = normalizedStatus;
        ViewBag.CurrentPriority = mucDoUuTien;

        var allItems = await _context.YeuCauTuVans
            .AsNoTracking()
            .Include(y => y.MaNguoiGuiNavigation)
            .Include(y => y.MaNhuCauNavigation)
            .Include(y => y.PhanCongTuVans)
                .ThenInclude(p => p.MaTuVanVienNavigation)
            .OrderByDescending(y => y.NgayTao)
            .ThenByDescending(y => y.MaYeuCau)
            .ToListAsync();

        // Thống kê đồng bộ theo chuẩn cả trang khách (CHO_XU_LY / MOI), tư vấn viên (DANG_TU_VAN / DA_XU_LY / DA_HUY) và mã cũ
        ViewBag.CountPending = allItems.Count(y => UserNotificationHelper.IsConsultPending(y.TrangThai));
        ViewBag.CountInProgress = allItems.Count(y => UserNotificationHelper.IsConsultInProgress(y.TrangThai));
        ViewBag.CountClosed = allItems.Count(y => UserNotificationHelper.IsConsultClosed(y.TrangThai));

        IEnumerable<YeuCauTuVan> filtered = normalizedStatus switch
        {
            "PENDING" => allItems.Where(y => UserNotificationHelper.IsConsultPending(y.TrangThai)),
            "IN_PROGRESS" => allItems.Where(y => UserNotificationHelper.IsConsultInProgress(y.TrangThai)),
            "CLOSED" => allItems.Where(y => UserNotificationHelper.IsConsultClosed(y.TrangThai)),
            _ => allItems
        };

        if (mucDoUuTien.HasValue && mucDoUuTien > 0)
        {
            filtered = filtered.Where(y => y.MucDoUuTien == mucDoUuTien.Value);
        }

        ViewBag.DanhSachTuVanVien = await _context.NguoiDungs
            .AsNoTracking()
            .Where(u => (u.VaiTro == 3 || u.VaiTro == 4) && u.TrangThai == "ACTIVE")
            .OrderBy(u => u.HoTen)
            .ToListAsync();

        return View(filtered.ToList());
    }

    // GET: Admin/PhanCongTuVan/GetDetail/5 (Chi tiết yêu cầu & Lịch sử phân công — chiếu DTO phẳng chống lỗi vòng lặp JSON)
    [HttpGet]
    public async Task<IActionResult> GetDetail(long id)
    {
        var item = await _context.YeuCauTuVans
            .AsNoTracking()
            .Include(y => y.MaNguoiGuiNavigation)
            .Include(y => y.PhanCongTuVans)
                .ThenInclude(p => p.MaTuVanVienNavigation)
            .Include(y => y.PhanCongTuVans)
                .ThenInclude(p => p.MaNguoiPhanCongNavigation)
            .FirstOrDefaultAsync(y => y.MaYeuCau == id);

        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy yêu cầu tư vấn!" });

        var contact = UserNotificationHelper.ResolveConsultationContact(
            item.MaNguoiGuiNavigation?.HoTen,
            item.MaNguoiGuiNavigation?.SoDienThoai,
            null,
            null,
            item.NoiDung,
            item.TieuDe);

        var dto = new
        {
            maYeuCau = item.MaYeuCau,
            tieuDe = string.IsNullOrWhiteSpace(item.TieuDe) ? $"Yêu cầu tư vấn #{item.MaYeuCau}" : item.TieuDe,
            noiDung = item.NoiDung ?? "Không có nội dung",
            trangThai = item.TrangThai ?? "CHO_XU_LY",
            ngayTao = item.NgayTao,
            maNguoiGuiNavigation = new
            {
                hoTen = contact.Name,
                soDienThoai = contact.Phone ?? "---",
                email = item.MaNguoiGuiNavigation?.Email ?? "---"
            },
            phanCongTuVans = item.PhanCongTuVans
                .OrderByDescending(p => p.NgayPhanCong)
                .Select(p => new
                {
                    maPhanCong = p.MaPhanCong,
                    ngayPhanCong = p.NgayPhanCong,
                    ghiChu = p.GhiChu,
                    maTuVanVienNavigation = p.MaTuVanVienNavigation == null
                        ? null
                        : new
                        {
                            hoTen = p.MaTuVanVienNavigation.HoTen ?? "Tư vấn viên",
                            soDienThoai = p.MaTuVanVienNavigation.SoDienThoai ?? "---"
                        },
                    maNguoiPhanCongNavigation = p.MaNguoiPhanCongNavigation == null
                        ? null
                        : new
                        {
                            hoTen = p.MaNguoiPhanCongNavigation.HoTen ?? "Quản trị viên"
                        }
                })
                .ToList()
        };

        return Json(new { success = true, data = dto });
    }

    // POST: Admin/PhanCongTuVan/Assign (Phân công Yêu cầu cho Tư vấn viên + bắn Chuông & Gmail)
    [HttpPost]
    public async Task<IActionResult> Assign(
        [FromBody] AssignConsultantModel model,
        [FromServices] ITransactionalEmailService? transactionalEmail = null)
    {
        if (model.MaYeuCau <= 0 || model.MaTuVanVien <= 0)
        {
            return Json(new { success = false, message = "Thông tin phân công không hợp lệ!" });
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var yeuCau = await _context.YeuCauTuVans
                .Include(y => y.MaNguoiGuiNavigation)
                .FirstOrDefaultAsync(y => y.MaYeuCau == model.MaYeuCau);
            if (yeuCau == null)
                return Json(new { success = false, message = "Không tìm thấy yêu cầu tư vấn!" });

            var consultant = await _context.NguoiDungs
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.MaNguoiDung == model.MaTuVanVien && (u.VaiTro == 3 || u.VaiTro == 4) && u.TrangThai == "ACTIVE");
            if (consultant == null)
                return Json(new { success = false, message = "Tư vấn viên được chọn không tồn tại hoặc đã bị khóa!" });

            var adminIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            long adminId = long.TryParse(adminIdClaim, out var parsedId) ? parsedId : 1;
            var cleanNote = model.GhiChu?.Trim();

            var phanCong = new PhanCongTuVan
            {
                MaYeuCau = model.MaYeuCau,
                MaTuVanVien = model.MaTuVanVien,
                MaNguoiPhanCong = adminId,
                NgayPhanCong = DateTime.Now,
                GhiChu = cleanNote
            };

            _context.PhanCongTuVans.Add(phanCong);

            // Chuyển sang DANG_TU_VAN để đồng bộ 100% với kênh /Consultant/YeuCauTuVan
            yeuCau.TrangThai = "DANG_TU_VAN";
            _context.YeuCauTuVans.Update(yeuCau);

            var reqTitle = string.IsNullOrWhiteSpace(yeuCau.TieuDe) ? $"Yêu cầu #{yeuCau.MaYeuCau}" : yeuCau.TieuDe.Trim();
            var resolvedContact = UserNotificationHelper.ResolveConsultationContact(
                yeuCau.MaNguoiGuiNavigation?.HoTen,
                yeuCau.MaNguoiGuiNavigation?.SoDienThoai,
                null,
                null,
                yeuCau.NoiDung,
                yeuCau.TieuDe);
            var customerInfo = $"{resolvedContact.Name} ({resolvedContact.Phone ?? "Chưa có SĐT"})";

            _context.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = consultant.MaNguoiDung,
                TieuDe = $"Bạn được phân công xử lý yêu cầu tư vấn #{yeuCau.MaYeuCau}",
                NoiDung = $"Khách hàng: {customerInfo} — {reqTitle}. {(string.IsNullOrWhiteSpace(cleanNote) ? "" : "Chỉ đạo Admin: " + cleanNote)}",
                LoaiThongBao = "TU_VAN",
                DaDoc = false,
                NgayTao = DateTime.Now
            });

            if (yeuCau.MaNguoiGui.HasValue && yeuCau.MaNguoiGui.Value > 0 && yeuCau.MaNguoiGui.Value != consultant.MaNguoiDung)
            {
                _context.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = yeuCau.MaNguoiGui.Value,
                    TieuDe = $"Chuyên viên {consultant.HoTen} đã tiếp nhận yêu cầu #{yeuCau.MaYeuCau}",
                    NoiDung = $"Yêu cầu \"{reqTitle}\" của bạn đã được phân công cho chuyên viên {consultant.HoTen} ({consultant.SoDienThoai ?? "Hỗ trợ NhaTot"}). Chuyên viên sẽ sớm liên hệ hỗ trợ bạn.",
                    LoaiThongBao = "TU_VAN",
                    DaDoc = false,
                    NgayTao = DateTime.Now
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (transactionalEmail != null && !string.IsNullOrWhiteSpace(consultant.Email))
            {
                var baseUrl = $"{Request.Scheme}://{Request.Host}";
                var emailHtml = TransactionalEmailService.BuildAdminSecurityNoticeHtml(
                    consultant.HoTen,
                    $"Quản trị viên vừa phân công yêu cầu tư vấn #{yeuCau.MaYeuCau} cho bạn.",
                    $"Khách hàng: {customerInfo}. Tiêu đề: {reqTitle}. Nội dung: {yeuCau.NoiDung ?? "Không có"}. {(string.IsNullOrWhiteSpace(cleanNote) ? "" : "Ghi chú từ Admin: " + cleanNote)}",
                    "Mở Kênh Tư Vấn Viên",
                    $"{baseUrl}/Consultant/YeuCauTuVan");

                _ = await transactionalEmail.SendImmediateEmailAsync(
                    consultant.Email,
                    consultant.HoTen,
                    $"[Nhà Tốt] Phân công xử lý yêu cầu tư vấn #{yeuCau.MaYeuCau}",
                    emailHtml,
                    allowWhenGlobalOptOut: true);
            }

            return Json(new { success = true, message = $"Đã phân công chuyên viên {consultant.HoTen} tiếp nhận yêu cầu #{yeuCau.MaYeuCau}!" });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return Json(new { success = false, message = "Lỗi khi phân công: " + ex.Message });
        }
    }
}

public class AssignConsultantModel
{
    public long MaYeuCau { get; set; }
    public long MaTuVanVien { get; set; }
    public string? GhiChu { get; set; }
}
