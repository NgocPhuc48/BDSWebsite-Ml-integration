using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class DiaChinhController : Controller
{
    private readonly NhaTotDbContext _context;

    public DiaChinhController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/DiaChinh
    public async Task<IActionResult> Index()
    {
        var quanHuyens = await _context.QuanHuyens
            .Include(q => q.PhuongXas)
            .OrderBy(q => q.TenQuanHuyen)
            .ToListAsync();

        ViewBag.PhuongXas = await _context.PhuongXas
            .Include(p => p.MaQuanHuyenNavigation)
            .OrderBy(p => p.TenPhuongXa)
            .ToListAsync();

        return View(quanHuyens);
    }

    #region -- QUẬN / HUYỆN --

    // POST: Admin/DiaChinh/CreateQuanHuyen
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateQuanHuyen(QuanHuyen model)
    {
        if (string.IsNullOrWhiteSpace(model.TenQuanHuyen))
        {
            TempData["ErrorMessage"] = "Tên Quận/Huyện không được để trống!";
            return RedirectToAction(nameof(Index));
        }

        model.MaTinh = 1; // Mặc định Tỉnh Nghệ An (ID = 1)
        model.TrangThai = true;
        _context.QuanHuyens.Add(model);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Thêm Quận/Huyện '{model.TenQuanHuyen}' thành công!";
        return RedirectToAction(nameof(Index));
    }

    // POST: Admin/DiaChinh/EditQuanHuyen
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditQuanHuyen(QuanHuyen model)
    {
        var item = await _context.QuanHuyens.FindAsync(model.MaQuanHuyen);
        if (item == null)
        {
            TempData["ErrorMessage"] = "Không tìm thấy dữ liệu Quận/Huyện!";
            return RedirectToAction(nameof(Index));
        }

        item.TenQuanHuyen = model.TenQuanHuyen;
        item.MaHanhChinh = model.MaHanhChinh;
        item.TrangThai = model.TrangThai;

        _context.Update(item);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Cập nhật Quận/Huyện '{item.TenQuanHuyen}' thành công!";
        return RedirectToAction(nameof(Index));
    }

    // POST: Admin/DiaChinh/DeleteQuanHuyen (Popup xóa trên trang Index)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuanHuyen(int maQuanHuyen)
    {
        var item = await _context.QuanHuyens
            .Include(q => q.PhuongXas)
            .FirstOrDefaultAsync(q => q.MaQuanHuyen == maQuanHuyen);

        if (item == null)
        {
            TempData["ErrorMessage"] = "Quận/Huyện không tồn tại!";
            return RedirectToAction(nameof(Index));
        }

        // Kiểm tra xem có Phường/Xã phụ thuộc không
        if (item.PhuongXas != null && item.PhuongXas.Any())
        {
            TempData["ErrorMessage"] = $"Không thể xóa '{item.TenQuanHuyen}' vì vẫn còn {item.PhuongXas.Count} Phường/Xã trực thuộc!";
            return RedirectToAction(nameof(Index));
        }

        _context.QuanHuyens.Remove(item);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Đã xóa Quận/Huyện '{item.TenQuanHuyen}' thành công!";
        return RedirectToAction(nameof(Index));
    }

    #endregion

    #region -- PHƯỜNG / XÃ --

    // POST: Admin/DiaChinh/CreatePhuongXa
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePhuongXa(PhuongXa model)
    {
        if (string.IsNullOrWhiteSpace(model.TenPhuongXa) || model.MaQuanHuyen <= 0)
        {
            TempData["ErrorMessage"] = "Vui lòng điền đủ Tên Phường/Xã và chọn Quận/Huyện trực thuộc!";
            return RedirectToAction(nameof(Index));
        }

        model.TrangThai = true;
        _context.PhuongXas.Add(model);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Thêm Phường/Xã '{model.TenPhuongXa}' thành công!";
        return RedirectToAction(nameof(Index));
    }

    // POST: Admin/DiaChinh/EditPhuongXa
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditPhuongXa(PhuongXa model)
    {
        var item = await _context.PhuongXas.FindAsync(model.MaPhuongXa);
        if (item == null)
        {
            TempData["ErrorMessage"] = "Không tìm thấy Phường/Xã!";
            return RedirectToAction(nameof(Index));
        }

        item.TenPhuongXa = model.TenPhuongXa;
        item.MaQuanHuyen = model.MaQuanHuyen;
        item.MaHanhChinh = model.MaHanhChinh;
        item.TrangThai = model.TrangThai;

        _context.Update(item);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Cập nhật Phường/Xã '{item.TenPhuongXa}' thành công!";
        return RedirectToAction(nameof(Index));
    }

    // POST: Admin/DiaChinh/DeletePhuongXa (Popup xóa trên trang Index)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePhuongXa(int maPhuongXa)
    {
        var item = await _context.PhuongXas.FindAsync(maPhuongXa);
        if (item == null)
        {
            TempData["ErrorMessage"] = "Phường/Xã không tồn tại!";
            return RedirectToAction(nameof(Index));
        }

        // Kiểm tra Bất động sản liên kết
        bool hasBds = await _context.BatDongSans.AnyAsync(b => b.MaPhuongXa == maPhuongXa);
        if (hasBds)
        {
            TempData["ErrorMessage"] = $"Không thể xóa '{item.TenPhuongXa}' vì đã có Bất động sản thuộc khu vực này!";
            return RedirectToAction(nameof(Index));
        }

        _context.PhuongXas.Remove(item);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Đã xóa Phường/Xã '{item.TenPhuongXa}' thành công!";
        return RedirectToAction(nameof(Index));
    }

    #endregion
}
