using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class LoaiBdsController : Controller
{
    private readonly NhaTotDbContext _context;

    public LoaiBdsController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/LoaiBds
    public async Task<IActionResult> Index()
    {
        var list = await _context.LoaiBds.ToListAsync();
        return View(list);
    }

    // GET: Admin/LoaiBds/GetById/5 (Lấy dữ liệu đổ vào Modal Sửa)
    [HttpGet]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await _context.LoaiBds.FindAsync(id);
        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy Loại BĐS!" });

        return Json(new { success = true, data = item });
    }

    // POST: Admin/LoaiBds/Save (Thêm mới / Cập nhật qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Save([FromBody] LoaiBd model)
    {
        if (string.IsNullOrWhiteSpace(model.TenLoaiBds))
        {
            return Json(new { success = false, message = "Tên Loại BĐS không được để trống!" });
        }

        try
        {
            if (model.MaLoaiBds == 0) // Thêm mới
            {
                model.TrangThai = model.TrangThai ?? true;
                _context.LoaiBds.Add(model);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Thêm mới Loại BĐS thành công!" });
            }
            else // Cập nhật
            {
                var existing = await _context.LoaiBds.FindAsync(model.MaLoaiBds);
                if (existing == null)
                    return Json(new { success = false, message = "Không tìm thấy bản ghi để cập nhật!" });

                existing.TenLoaiBds = model.TenLoaiBds;
                existing.MoTa = model.MoTa;
                existing.TrangThai = model.TrangThai;

                _context.LoaiBds.Update(existing);
                await _context.SaveChangesAsync();
                return Json(new { success = true, message = "Cập nhật Loại BĐS thành công!" });
            }
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi hệ thống: " + ex.Message });
        }
    }

    // POST: Admin/LoaiBds/Delete/5 (Xóa qua AJAX)
    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var item = await _context.LoaiBds.FindAsync(id);
            if (item == null)
                return Json(new { success = false, message = "Không tìm thấy Loại BĐS cần xóa!" });

            // Kiểm tra ràng buộc: Nếu đã có BĐS thuộc Loại này thì không cho xóa
            bool hasBds = await _context.BatDongSans.AnyAsync(b => b.MaLoaiBds == id);
            if (hasBds)
            {
                return Json(new { success = false, message = "Không thể xóa vì đang có Bất động sản thuộc Loại này!" });
            }

            _context.LoaiBds.Remove(item);
            await _context.SaveChangesAsync();
            return Json(new { success = true, message = "Xóa Loại BĐS thành công!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi khi xóa: " + ex.Message });
        }
    }
}
