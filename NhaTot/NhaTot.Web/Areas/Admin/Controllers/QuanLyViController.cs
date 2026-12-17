using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class QuanLyViController : Controller
{
    private readonly NhaTotDbContext _context;
    private readonly SaleDealUnlockService _dealUnlock;

    public QuanLyViController(NhaTotDbContext context, SaleDealUnlockService dealUnlock)
    {
        _context = context;
        _dealUnlock = dealUnlock;
    }

    // GET: Admin/QuanLyVi
    public async Task<IActionResult> Index(string? loaiGiaoDich, DateTime? tuNgay, DateTime? denNgay, string? searchKeyword)
    {
        ViewBag.LoaiGiaoDich = loaiGiaoDich;
        ViewBag.TuNgay = tuNgay?.ToString("yyyy-MM-dd");
        ViewBag.DenNgay = denNgay?.ToString("yyyy-MM-dd");
        ViewBag.SearchKeyword = searchKeyword;

        // Thống kê tổng quan dòng tiền hệ thống
        ViewBag.TongSoDuHeThong = await _context.ViTaiKhoans.SumAsync(v => (decimal?)v.SoDuDiem) ?? 0;
        ViewBag.TongViHoatDong = await _context.ViTaiKhoans.CountAsync(v => v.TrangThai == "ACTIVE");

        // Tổng điểm nạp & trừ từ lịch sử giao dịch
        ViewBag.TongDiemNap = await _context.LichSuGiaoDiches
            .Where(g => g.LoaiGiaoDich == "NAP_DIEM" || g.LoaiGiaoDich == "NAP_TIEN_QR")
            .SumAsync(g => (decimal?)g.SoDiem) ?? 0;

        ViewBag.TongDiemHoanCoc = await _context.LichSuGiaoDiches
            .Where(g => g.LoaiGiaoDich == "HOAN_COC" || g.LoaiGiaoDich == "HOAN_TIEN_COC")
            .SumAsync(g => (decimal?)g.SoDiem) ?? 0;

        ViewBag.TongDoanhThuMoKhoaMatch = await _context.LichSuGiaoDiches
            .Where(g => g.LoaiGiaoDich == SaleDealUnlockService.WalletTransactionTypeUnlockMatch)
            .SumAsync(g => (decimal?)g.SoDiem) ?? 0;

        ViewBag.TongKeoMatchDaMo = await _context.SaleDealReferrals.CountAsync();
        ViewBag.MatchUnlockFeePoints = await _dealUnlock.GetMatchUnlockFeePointsAsync();
        ViewBag.PendingTopups = await _context.LichSuGiaoDiches
            .AsNoTracking()
            .Include(g => g.MaViNavigation)
                .ThenInclude(v => v!.MaNguoiDungNavigation)
            .Where(g => g.LoaiGiaoDich == WalletTransactionHelper.TypePendingTopup)
            .OrderByDescending(g => g.NgayTao)
            .Take(30)
            .ToListAsync();
        var autoDemoCfg = await _context.CauHinhHeThongs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Khoa == WalletTransactionHelper.ConfigKeyAutoApproveVietQrDemo);
        ViewBag.AutoApproveVietQrDemo = string.Equals(autoDemoCfg?.GiaTri?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        ViewBag.RecentUnlockedDeals = await _context.SaleDealReferrals
            .AsNoTracking()
            .Include(r => r.BrokerUserNavigation)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(15)
            .ToListAsync();

        // Truy vấn lịch sử giao dịch
        var query = _context.LichSuGiaoDiches
            .Include(g => g.MaViNavigation)
                .ThenInclude(v => v!.MaNguoiDungNavigation)
            .AsQueryable();

        if (!string.IsNullOrEmpty(loaiGiaoDich) && loaiGiaoDich != "ALL")
        {
            query = query.Where(g => g.LoaiGiaoDich == loaiGiaoDich);
        }

        if (tuNgay.HasValue)
        {
            query = query.Where(g => g.NgayTao >= tuNgay.Value.Date);
        }

        if (denNgay.HasValue)
        {
            var endOfDay = denNgay.Value.Date.AddDays(1).AddTicks(-1);
            query = query.Where(g => g.NgayTao <= endOfDay);
        }

        if (!string.IsNullOrWhiteSpace(searchKeyword))
        {
            string kw = searchKeyword.Trim().ToLower();
            query = query.Where(g =>
                (g.MaViNavigation != null && g.MaViNavigation.MaNguoiDungNavigation != null &&
                 (g.MaViNavigation.MaNguoiDungNavigation.HoTen!.ToLower().Contains(kw) ||
                  g.MaViNavigation.MaNguoiDungNavigation.Email!.ToLower().Contains(kw) ||
                  g.MaViNavigation.MaNguoiDungNavigation.SoDienThoai!.Contains(kw))) ||
                (g.MoTa != null && g.MoTa.ToLower().Contains(kw)));
        }

        var list = await query.OrderByDescending(g => g.NgayTao).ToListAsync();

        // Lấy danh sách ví để dùng trong Modal Cộng/Trừ điểm
        ViewBag.DanhSachVi = await _context.ViTaiKhoans
            .Include(v => v.MaNguoiDungNavigation)
            .Where(v => v.TrangThai == "ACTIVE")
            .OrderBy(v => v.MaNguoiDungNavigation!.HoTen)
            .ToListAsync();

        return View(list);
    }

    // GET: Admin/QuanLyVi/GetDetail/5 (Chi tiết giao dịch)
    [HttpGet]
    public async Task<IActionResult> GetDetail(long id)
    {
        var item = await _context.LichSuGiaoDiches
            .Include(g => g.MaViNavigation)
                .ThenInclude(v => v!.MaNguoiDungNavigation)
            .FirstOrDefaultAsync(g => g.MaGiaoDich == id);

        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy giao dịch!" });

        return Json(new
        {
            success = true,
            data = new
            {
                maGiaoDich = item.MaGiaoDich,
                maVi = item.MaVi,
                loaiGiaoDich = item.LoaiGiaoDich,
                soDiem = item.SoDiem,
                soDuSauGiaoDich = item.SoDuSauGiaoDich,
                moTa = item.MoTa,
                ngayTao = item.NgayTao?.ToString("yyyy-MM-ddTHH:mm:ss"),
                ngayTaoHienThi = item.NgayTao?.ToString("dd/MM/yyyy HH:mm"),
                tenKhachHang = item.MaViNavigation?.MaNguoiDungNavigation?.HoTen ?? "Người dùng #" + item.MaViNavigation?.MaNguoiDung,
                emailKhachHang = item.MaViNavigation?.MaNguoiDungNavigation?.Email ?? "---",
                sdtKhachHang = item.MaViNavigation?.MaNguoiDungNavigation?.SoDienThoai ?? "---"
            }
        });
    }

    // POST: Admin/QuanLyVi/AdjustBalance (Cộng / Trừ điểm thủ công bởi Admin)
    [HttpPost]
    public async Task<IActionResult> AdjustBalance([FromBody] AdjustBalanceModel model)
    {
        if (model.MaVi <= 0 || model.SoDiem == 0)
        {
            return Json(new { success = false, message = "Thông tin ví hoặc số điểm không hợp lệ!" });
        }

        if (string.IsNullOrWhiteSpace(model.MoTa))
        {
            return Json(new { success = false, message = "Vui lòng nhập lý do / mô tả giao dịch!" });
        }

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var vi = await _context.ViTaiKhoans.FindAsync(model.MaVi);
            if (vi == null)
                return Json(new { success = false, message = "Không tìm thấy ví tài khoản!" });

            decimal currentBalance = vi.SoDuDiem ?? 0;

            // Nếu là trừ điểm, kiểm tra số dư đủ hay không
            if (model.LoaiGiaoDich == "TRU_DIEM" && currentBalance < model.SoDiem)
            {
                return Json(new { success = false, message = $"Số dư ví không đủ! (Hiện có: {currentBalance:N0} điểm)" });
            }

            decimal newBalance = model.LoaiGiaoDich == "TRU_DIEM"
                ? currentBalance - model.SoDiem
                : currentBalance + model.SoDiem;

            vi.SoDuDiem = newBalance;
            vi.NgayCapNhat = DateTime.Now;

            _context.ViTaiKhoans.Update(vi);

            // Ghi nhật ký giao dịch
            var history = new LichSuGiaoDich
            {
                MaVi = model.MaVi,
                LoaiGiaoDich = model.LoaiGiaoDich, // "NAP_DIEM" hoặc "TRU_DIEM"
                SoDiem = model.SoDiem,
                SoDuSauGiaoDich = newBalance,
                MoTa = $"[Admin Điều chỉnh] {model.MoTa.Trim()}",
                NgayTao = DateTime.Now
            };

            _context.LichSuGiaoDiches.Add(history);

            if (vi.MaNguoiDung.HasValue)
            {
                bool isMinus = model.LoaiGiaoDich == "TRU_DIEM";
                _context.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = vi.MaNguoiDung.Value,
                    TieuDe = isMinus ? "Ví điểm vừa được điều chỉnh trừ điểm" : "Ví điểm vừa được cộng điểm",
                    NoiDung = $"Quản trị viên đã {(isMinus ? "trừ" : "cộng")} {model.SoDiem:N0} điểm. Lý do: {model.MoTa.Trim()}. Số dư mới: {newBalance:N0} đ.",
                    LoaiThongBao = "VI_DIEM",
                    DaDoc = false,
                    NgayTao = DateTime.Now
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Json(new { success = true, message = "Điều chỉnh số dư ví thành công!" });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return Json(new { success = false, message = "Lỗi hệ thống: " + ex.Message });
        }
    }

    // POST: Admin/QuanLyVi/UpdateMatchUnlockFee
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateMatchUnlockFee(decimal feePoints, CancellationToken ct = default)
    {
        if (feePoints < 0 || feePoints > 10_000_000m)
        {
            TempData["ErrorMessage"] = "Phí mở khóa Kèo Match phải nằm trong khoảng 0 đến 10.000.000 điểm.";
            return RedirectToAction(nameof(Index));
        }

        var saved = await _dealUnlock.SetMatchUnlockFeePointsAsync(feePoints, ct);
        TempData["SuccessMessage"] = $"Đã cập nhật phí mở khóa mỗi cặp Kèo Match thành {saved:N0} điểm.";
        return RedirectToAction(nameof(Index));
    }

    // POST: Admin/QuanLyVi/ApproveTopupRequest
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveTopupRequest(long id, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var gd = await _context.LichSuGiaoDiches
                .Include(g => g.MaViNavigation)
                .FirstOrDefaultAsync(g => g.MaGiaoDich == id, ct);

            if (gd == null || gd.MaViNavigation == null)
            {
                TempData["ErrorMessage"] = "Không tìm thấy yêu cầu nạp ví cần duyệt.";
                return RedirectToAction(nameof(Index));
            }

            if (!string.Equals(gd.LoaiGiaoDich, WalletTransactionHelper.TypePendingTopup, StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = $"Giao dịch #{id} đã được xử lý trước đó ({gd.LoaiGiaoDich}).";
                return RedirectToAction(nameof(Index));
            }

            var amount = Math.Abs(gd.SoDiem ?? 0m);
            if (amount <= 0)
            {
                TempData["ErrorMessage"] = "Số điểm nạp không hợp lệ.";
                return RedirectToAction(nameof(Index));
            }

            var vi = gd.MaViNavigation;
            var newBalance = (vi.SoDuDiem ?? 0m) + amount;
            vi.SoDuDiem = newBalance;
            vi.NgayCapNhat = DateTime.Now;

            gd.LoaiGiaoDich = "NAP_TIEN_QR";
            gd.SoDiem = amount;
            gd.SoDuSauGiaoDich = newBalance;
            gd.MoTa = string.IsNullOrWhiteSpace(gd.MoTa)
                ? $"Nạp tiền VietQR (+{amount:N0} đ) [Admin đã duyệt]"
                : $"{gd.MoTa} [Admin đã duyệt]";

            if (vi.MaNguoiDung.HasValue)
            {
                _context.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = vi.MaNguoiDung.Value,
                    TieuDe = "Nạp ví VietQR thành công",
                    NoiDung = $"Yêu cầu nạp #{gd.MaGiaoDich} (+{amount:N0} đ) đã được Admin xác nhận. Số dư hiện tại: {newBalance:N0} đ.",
                    LoaiThongBao = "VI_DIEM",
                    DaDoc = false,
                    NgayTao = DateTime.Now
                });
            }

            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            TempData["SuccessMessage"] = $"Đã duyệt lệnh nạp #{id} (+{amount:N0} đ). Số dư mới của ví #{vi.MaVi}: {newBalance:N0} đ.";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            TempData["ErrorMessage"] = "Lỗi khi duyệt lệnh nạp: " + ex.Message;
            return RedirectToAction(nameof(Index));
        }
    }

    // POST: Admin/QuanLyVi/RejectTopupRequest
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectTopupRequest(long id, string? reason = null, CancellationToken ct = default)
    {
        var gd = await _context.LichSuGiaoDiches
            .Include(g => g.MaViNavigation)
            .FirstOrDefaultAsync(g => g.MaGiaoDich == id, ct);

        if (gd == null)
        {
            TempData["ErrorMessage"] = "Không tìm thấy yêu cầu nạp ví.";
            return RedirectToAction(nameof(Index));
        }

        if (!string.Equals(gd.LoaiGiaoDich, WalletTransactionHelper.TypePendingTopup, StringComparison.OrdinalIgnoreCase))
        {
            TempData["ErrorMessage"] = $"Giao dịch #{id} không ở trạng thái chờ duyệt.";
            return RedirectToAction(nameof(Index));
        }

        var cleanReason = string.IsNullOrWhiteSpace(reason) ? "Chưa nhận được tiền chuyển khoản tương ứng" : reason.Trim();
        gd.LoaiGiaoDich = WalletTransactionHelper.TypeRejectedTopup;
        gd.MoTa = $"{gd.MoTa} [Từ chối: {cleanReason}]";

        if (gd.MaViNavigation?.MaNguoiDung is long uid)
        {
            _context.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = uid,
                TieuDe = "Yêu cầu nạp ví VietQR bị từ chối",
                NoiDung = $"Yêu cầu nạp #{gd.MaGiaoDich} ({(gd.SoDiem ?? 0m):N0} đ) bị từ chối. Lý do: {cleanReason}.",
                LoaiThongBao = "VI_DIEM",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
        }

        await _context.SaveChangesAsync(ct);
        TempData["SuccessMessage"] = $"Đã từ chối lệnh nạp #{id}.";
        return RedirectToAction(nameof(Index));
    }

    // POST: Admin/QuanLyVi/ToggleAutoApproveDemo
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleAutoApproveDemo(bool enabled, CancellationToken ct = default)
    {
        var cfg = await _context.CauHinhHeThongs
            .FirstOrDefaultAsync(c => c.Khoa == WalletTransactionHelper.ConfigKeyAutoApproveVietQrDemo, ct);

        if (cfg == null)
        {
            _context.CauHinhHeThongs.Add(new CauHinhHeThong
            {
                Khoa = WalletTransactionHelper.ConfigKeyAutoApproveVietQrDemo,
                GiaTri = enabled ? "true" : "false",
                MoTa = "Bật tự động duyệt nạp VietQR (chỉ dùng cho chế độ Demo thuyết trình)",
                NgayCapNhat = DateTime.Now
            });
        }
        else
        {
            cfg.GiaTri = enabled ? "true" : "false";
            cfg.NgayCapNhat = DateTime.Now;
        }

        await _context.SaveChangesAsync(ct);
        TempData["SuccessMessage"] = enabled
            ? "Đã BẬT chế độ Demo: lệnh nạp VietQR sẽ cộng điểm ngay lập tức."
            : "Đã TẮT chế độ Demo: lệnh nạp VietQR sẽ ở trạng thái Chờ Admin duyệt đối soát.";
        return RedirectToAction(nameof(Index));
    }
}

public class AdjustBalanceModel
{
    public long MaVi { get; set; }
    public string LoaiGiaoDich { get; set; } = "NAP_DIEM"; // NAP_DIEM / TRU_DIEM
    public decimal SoDiem { get; set; }
    public string MoTa { get; set; } = string.Empty;
}
