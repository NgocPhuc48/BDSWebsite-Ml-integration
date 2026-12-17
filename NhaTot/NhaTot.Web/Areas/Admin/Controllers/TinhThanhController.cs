using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class TinhThanhController : Controller
{
    private readonly NhaTotDbContext _context;

    public TinhThanhController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/TinhThanh
    public async Task<IActionResult> Index()
    {
        var list = await _context.TinhThanhs.ToListAsync();
        return View(list);
    }

    // GET: Admin/TinhThanh/GetById/5 (Lấy dữ liệu đổ vào Popup Sửa)
    [HttpGet]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await _context.TinhThanhs.FindAsync(id);
        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy dữ liệu!" });

        return Json(new { success = true, data = item });
    }

    // POST: Admin/TinhThanh/Save (Lưu dữ liệu Thêm mới / Cập nhật qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Save([FromBody] TinhThanh model)
    {
        if (string.IsNullOrWhiteSpace(model.TenTinh))
        {
            return Json(new { success = false, message = "Tên tỉnh/thành không được để trống!" });
        }

        try
        {
            if (model.MaTinh == 0) // Thêm mới
            {
                model.TrangThai = model.TrangThai ?? true;
                _context.TinhThanhs.Add(model);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Thêm mới tỉnh/thành thành công!" });
            }
            else // Cập nhật
            {
                var existing = await _context.TinhThanhs.FindAsync(model.MaTinh);
                if (existing == null)
                    return Json(new { success = false, message = "Không tìm thấy bản ghi để cập nhật!" });

                existing.TenTinh = model.TenTinh;
                existing.MaHanhChinh = model.MaHanhChinh;
                existing.TrangThai = model.TrangThai;

                _context.TinhThanhs.Update(existing);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Cập nhật tỉnh/thành thành công!" });
            }
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi hệ thống: " + ex.Message });
        }
    }

    // POST: Admin/TinhThanh/Delete/5 (Xóa qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var item = await _context.TinhThanhs.FindAsync(id);
            if (item == null)
                return Json(new { success = false, message = "Không tìm thấy tỉnh/thành cần xóa!" });

            // Kiểm tra ràng buộc dữ liệu: Nếu có Quận/Huyện thuộc Tỉnh này thì không cho xóa
            bool hasQuanHuyen = await _context.QuanHuyens.AnyAsync(q => q.MaTinh == id);
            if (hasQuanHuyen)
            {
                return Json(new { success = false, message = "Không thể xóa tỉnh/thành này vì đang chứa dữ liệu Quận/Huyện!" });
            }

            _context.TinhThanhs.Remove(item);
            await _context.SaveChangesAsync();
            return Json(new { success = true, message = "Xóa tỉnh/thành thành công!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi khi xóa: " + ex.Message });
        }
    }
}
