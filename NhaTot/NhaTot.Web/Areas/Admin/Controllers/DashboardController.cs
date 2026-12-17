using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class DashboardController : Controller
{
    private readonly NhaTotDbContext _context;

    public DashboardController(NhaTotDbContext context)
    {
        _context = context;
    }

    public async Task<IActionResult> Index()
    {
        // 1. Thống kê số lượng tổng quan
        ViewBag.TongNguoiDung = await _context.NguoiDungs.CountAsync();
        ViewBag.TongMoiGioi = await _context.NguoiDungs.CountAsync(u => u.VaiTro == 2);

        ViewBag.TongTinDang = await _context.TinDangs.CountAsync();
        ViewBag.TinChoDuyet = await _context.TinDangs.CountAsync(t => t.TrangThai == "PENDING");
        ViewBag.TinDaDuyet = await _context.TinDangs.CountAsync(t => t.TrangThai == "APPROVED");

        ViewBag.TongLoaiBds = await _context.LoaiBds.CountAsync();
        ViewBag.TongQuanHuyen = await _context.QuanHuyens.CountAsync();

        // 2. Thống kê Phân hệ Ví & Doanh thu Dịch vụ Hệ thống (Kèo Match + Tìm người mua + Gói Pro)
        ViewBag.TongSoDuDiem = await _context.ViTaiKhoans.SumAsync(v => (decimal?)v.SoDuDiem) ?? 0;

        var feeRows = await _context.LichSuGiaoDiches
            .AsNoTracking()
            .Where(g => g.LoaiGiaoDich == NhaTot.Web.Services.SaleDealUnlockService.WalletTransactionTypeUnlockMatch
                || g.LoaiGiaoDich == NhaTot.Web.Services.WalletTransactionHelper.TypeUnlockBuyerSearch
                || g.LoaiGiaoDich == "NANG_CAP_PRO"
                || g.LoaiGiaoDich == "GIA_HAN_PRO")
            .Select(g => new { g.LoaiGiaoDich, g.SoDiem })
            .ToListAsync();

        decimal doanhThuMatch = feeRows
            .Where(g => g.LoaiGiaoDich == NhaTot.Web.Services.SaleDealUnlockService.WalletTransactionTypeUnlockMatch)
            .Sum(g => Math.Abs(g.SoDiem ?? 0m));
        decimal doanhThuTimNguoiMua = feeRows
            .Where(g => g.LoaiGiaoDich == NhaTot.Web.Services.WalletTransactionHelper.TypeUnlockBuyerSearch)
            .Sum(g => Math.Abs(g.SoDiem ?? 0m));
        decimal doanhThuPro = feeRows
            .Where(g => g.LoaiGiaoDich == "NANG_CAP_PRO" || g.LoaiGiaoDich == "GIA_HAN_PRO")
            .Sum(g => Math.Abs(g.SoDiem ?? 0m));

        ViewBag.TongDoanhThuMoKhoaMatch = doanhThuMatch;
        ViewBag.TongDoanhThuTimNguoiMua = doanhThuTimNguoiMua;
        ViewBag.TongDoanhThuGoiPro = doanhThuPro;
        ViewBag.TongDoanhThuDichVu = doanhThuMatch + doanhThuTimNguoiMua + doanhThuPro;
        ViewBag.TongKeoMatchDaMo = await _context.SaleDealReferrals.CountAsync();
        ViewBag.TongTinMoTimNguoiMua = await _context.TinDangs.CountAsync(t => t.BuyerSearchUnlockedAtUtc != null);
        ViewBag.TongLeadsMxH = await _context.LeadKhachHangNhuCaus.CountAsync();
        ViewBag.TongLuotDinhGia = await _context.LichSuDinhGias.CountAsync();

        // 3. Lấy 5 Tin đăng đang chờ duyệt mới nhất
        var tinChoDuyetList = await _context.TinDangs
            .Where(t => t.TrangThai == "PENDING")
            .OrderByDescending(t => t.NgayDang)
            .Take(5)
            .ToListAsync();

        ViewBag.TinChoDuyetList = tinChoDuyetList;

        // 4. Lấy 5 Thành viên vừa mới đăng ký
        var nguoiDungMoiList = await _context.NguoiDungs
            .OrderByDescending(u => u.NgayTao)
            .Take(5)
            .ToListAsync();

        ViewBag.NguoiDungMoiList = nguoiDungMoiList;

        return View();
    }
}
