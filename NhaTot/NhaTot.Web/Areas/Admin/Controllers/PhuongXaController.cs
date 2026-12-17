using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class PhuongXaController : Controller
{
    private readonly NhaTotDbContext _context;

    public PhuongXaController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/PhuongXa
    public async Task<IActionResult> Index(int? maQuanHuyen, int page = 1)
    {
        var query = _context.PhuongXas
            .Include(p => p.MaQuanHuyenNavigation)
            .ThenInclude(q => q!.MaTinhNavigation)
            .AsQueryable();

        // Lọc danh sách theo Quận/Huyện nếu người dùng chọn bộ lọc
        if (maQuanHuyen.HasValue && maQuanHuyen > 0)
        {
            query = query.Where(p => p.MaQuanHuyen == maQuanHuyen);
        }

        const int pageSize = 25;
        var totalItems = await query.CountAsync();
        page = PaginationViewModel.NormalizePage(page, pageSize, totalItems);
        ViewBag.Pagination = new PaginationViewModel(page, pageSize, totalItems);

        var list = await query
            .OrderBy(p => p.MaPhuongXa)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        // Lấy danh sách Quận/Huyện cho Dropdown lọc và Modal Thêm/Sửa
        ViewBag.QuanHuyens = await _context.QuanHuyens
            .Include(q => q.MaTinhNavigation)
            .Where(q => q.TrangThai == true)
            .OrderBy(q => q.TenQuanHuyen)
            .ToListAsync();

        ViewBag.SelectedQuanHuyen = maQuanHuyen;

        return View(list);
    }

    // GET: Admin/PhuongXa/GetById/5 (Lấy dữ liệu đổ vào Modal Sửa)
    [HttpGet]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await _context.PhuongXas.FindAsync(id);
        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy dữ liệu Phường / Xã!" });

        return Json(new { success = true, data = item });
    }

    // POST: Admin/PhuongXa/Save (Lưu Thêm mới / Cập nhật qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Save([FromBody] PhuongXa model)
    {
        if (string.IsNullOrWhiteSpace(model.TenPhuongXa))
        {
            return Json(new { success = false, message = "Tên Phường / Xã không được để trống!" });
        }

        if (model.MaQuanHuyen == null || model.MaQuanHuyen <= 0)
        {
            return Json(new { success = false, message = "Vui lòng chọn Quận / Huyện thuộc về!" });
        }

        try
        {
            if (model.MaPhuongXa == 0) // Thêm mới
            {
                model.TrangThai = model.TrangThai ?? true;
                _context.PhuongXas.Add(model);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Thêm mới Phường / Xã thành công!" });
            }
            else // Cập nhật
            {
                var existing = await _context.PhuongXas.FindAsync(model.MaPhuongXa);
                if (existing == null)
                    return Json(new { success = false, message = "Không tìm thấy bản ghi để cập nhật!" });

                existing.MaQuanHuyen = model.MaQuanHuyen;
                existing.TenPhuongXa = model.TenPhuongXa;
                existing.MaHanhChinh = model.MaHanhChinh;
                existing.TrangThai = model.TrangThai;

                _context.PhuongXas.Update(existing);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Cập nhật Phường / Xã thành công!" });
            }
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi hệ thống: " + ex.Message });
        }
    }

    // POST: Admin/PhuongXa/Delete/5 (Xóa qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var item = await _context.PhuongXas.FindAsync(id);
            if (item == null)
                return Json(new { success = false, message = "Không tìm thấy dữ liệu cần xóa!" });

            // Kiểm tra ràng buộc dữ liệu: Nếu có Bất động sản thuộc Phường/Xã này thì không cho xóa
            bool hasBds = await _context.BatDongSans.AnyAsync(b => b.MaPhuongXa == id);
            if (hasBds)
            {
                return Json(new { success = false, message = "Không thể xóa Phường / Xã này vì đang chứa dữ liệu Bất động sản!" });
            }

            _context.PhuongXas.Remove(item);
            await _context.SaveChangesAsync();
            return Json(new { success = true, message = "Xóa Phường / Xã thành công!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi khi xóa: " + ex.Message });
        }
    }
}
