using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class QuanHuyenController : Controller
{
    private readonly NhaTotDbContext _context;

    public QuanHuyenController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/QuanHuyen
    public async Task<IActionResult> Index(int page = 1)
    {
        var query = _context.QuanHuyens
            .Include(q => q.MaTinhNavigation)
            .AsQueryable();

        const int pageSize = 20;
        var totalItems = await query.CountAsync();
        page = PaginationViewModel.NormalizePage(page, pageSize, totalItems);
        ViewBag.Pagination = new PaginationViewModel(page, pageSize, totalItems);

        // Lấy danh sách Quận/Huyện kèm thông tin Tỉnh/Thành theo trang
        var list = await query
            .OrderBy(q => q.MaQuanHuyen)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        // Lấy danh sách Tỉnh/Thành đang hoạt động đổ vào ViewBag cho Dropdown
        ViewBag.TinhThanhs = await _context.TinhThanhs
            .Where(t => t.TrangThai == true)
            .OrderBy(t => t.TenTinh)
            .ToListAsync();

        return View(list);
    }

    // GET: Admin/QuanHuyen/GetById/5 (Lấy dữ liệu đổ vào Modal Sửa)
    [HttpGet]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await _context.QuanHuyens.FindAsync(id);
        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy dữ liệu!" });

        return Json(new { success = true, data = item });
    }

    // POST: Admin/QuanHuyen/Save (Lưu Thêm mới / Cập nhật qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Save([FromBody] QuanHuyen model)
    {
        if (string.IsNullOrWhiteSpace(model.TenQuanHuyen))
        {
            return Json(new { success = false, message = "Tên Quận / Huyện không được để trống!" });
        }

        if (model.MaTinh == null || model.MaTinh <= 0)
        {
            return Json(new { success = false, message = "Vui lòng chọn Tỉnh / Thành phố thuộc về!" });
        }

        try
        {
            if (model.MaQuanHuyen == 0) // Thêm mới
            {
                model.TrangThai = model.TrangThai ?? true;
                _context.QuanHuyens.Add(model);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Thêm mới Quận / Huyện thành công!" });
            }
            else // Cập nhật
            {
                var existing = await _context.QuanHuyens.FindAsync(model.MaQuanHuyen);
                if (existing == null)
                    return Json(new { success = false, message = "Không tìm thấy bản ghi để cập nhật!" });

                existing.MaTinh = model.MaTinh;
                existing.TenQuanHuyen = model.TenQuanHuyen;
                existing.MaHanhChinh = model.MaHanhChinh;
                existing.TrangThai = model.TrangThai;

                _context.QuanHuyens.Update(existing);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Cập nhật Quận / Huyện thành công!" });
            }
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi hệ thống: " + ex.Message });
        }
    }

    // POST: Admin/QuanHuyen/Delete/5 (Xóa qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var item = await _context.QuanHuyens.FindAsync(id);
            if (item == null)
                return Json(new { success = false, message = "Không tìm thấy dữ liệu cần xóa!" });

            // Kiểm tra ràng buộc dữ liệu: Nếu đang chứa Phường/Xã con thì không cho xóa
            bool hasPhuongXa = await _context.PhuongXas.AnyAsync(p => p.MaQuanHuyen == id);
            if (hasPhuongXa)
            {
                return Json(new { success = false, message = "Không thể xóa Quận/Huyện này vì đang chứa dữ liệu Phường/Xã!" });
            }

            _context.QuanHuyens.Remove(item);
            await _context.SaveChangesAsync();
            return Json(new { success = true, message = "Xóa Quận / Huyện thành công!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi khi xóa: " + ex.Message });
        }
    }
}
