using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class BaoCaoTinDangController : Controller
{
    private readonly NhaTotDbContext _context;

    public BaoCaoTinDangController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/BaoCaoTinDang?trangThai=PENDING
    public async Task<IActionResult> Index(string trangThai = "PENDING")
    {
        ViewBag.CurrentStatus = trangThai;

        var query = _context.BaoCaoTinDangs
            .Include(b => b.MaTinNavigation)
            .Include(b => b.MaNguoiBaoCaoNavigation)
            .Include(b => b.MaNguoiXuLyNavigation)
            .AsQueryable();

        if (!string.IsNullOrEmpty(trangThai) && trangThai != "ALL")
        {
            query = query.Where(b => b.TrangThai == trangThai);
        }

        var list = await query.OrderByDescending(b => b.NgayBaoCao).ToListAsync();

        ViewBag.CountPending = await _context.BaoCaoTinDangs.CountAsync(b => b.TrangThai == "PENDING");
        ViewBag.CountResolved = await _context.BaoCaoTinDangs.CountAsync(b => b.TrangThai == "RESOLVED");
        ViewBag.CountDismissed = await _context.BaoCaoTinDangs.CountAsync(b => b.TrangThai == "DISMISSED");

        return View(list);
    }

    // POST: Admin/BaoCaoTinDang/Process (Xử lý báo cáo: Khóa tin vi phạm hoặc Bỏ qua báo cáo)
    [HttpPost]
    public async Task<IActionResult> Process([FromBody] ProcessReportRequest model)
    {
        try
        {
            var report = await _context.BaoCaoTinDangs.FindAsync(model.MaBaoCao);
            if (report == null)
                return Json(new { success = false, message = "Không tìm thấy báo cáo!" });

            var adminIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            long adminId = long.TryParse(adminIdClaim, out var parsedId) ? parsedId : 1;

            report.NgayXuLy = DateTime.Now;
            report.MaNguoiXuLy = adminId;

            if (model.HanhDong == "KHOA_TIN")
            {
                report.TrangThai = "RESOLVED";

                // Khóa/Hạ tin đăng bị báo cáo vi phạm
                var tinDang = await _context.TinDangs.FindAsync(report.MaTin);
                if (tinDang != null)
                {
                    tinDang.TrangThai = "REJECTED";
                    tinDang.LyDoTuChoi = "Bị khóa do vi phạm báo cáo: " + report.LyDo;
                    _context.TinDangs.Update(tinDang);

                    if (tinDang.MaNguoiDang.HasValue)
                    {
                        _context.ThongBaos.Add(new ThongBao
                        {
                            MaNguoiDung = tinDang.MaNguoiDang.Value,
                            TieuDe = $"Tin đăng #{tinDang.MaTin} bị khóa do báo cáo vi phạm",
                            NoiDung = $"Tin \"{tinDang.TieuDe}\" đã bị tạm hạ. Lý do: {report.LyDo}. Vui lòng kiểm tra và chỉnh sửa lại tin.",
                            LoaiThongBao = "TIN_DANG",
                            DaDoc = false,
                            NgayTao = DateTime.Now
                        });
                    }
                }

                if (report.MaNguoiBaoCao.HasValue)
                {
                    _context.ThongBaos.Add(new ThongBao
                    {
                        MaNguoiDung = report.MaNguoiBaoCao.Value,
                        TieuDe = "Báo cáo vi phạm của bạn đã được xử lý",
                        NoiDung = $"Cảm ơn bạn đã phản hồi. Quản trị viên đã kiểm tra và khóa tin đăng #{report.MaTin} theo báo cáo \"{report.LyDo}\".",
                        LoaiThongBao = "BAO_CAO",
                        DaDoc = false,
                        NgayTao = DateTime.Now
                    });
                }
            }
            else if (model.HanhDong == "BO_QUA")
            {
                report.TrangThai = "DISMISSED";
                if (report.MaNguoiBaoCao.HasValue)
                {
                    _context.ThongBaos.Add(new ThongBao
                    {
                        MaNguoiDung = report.MaNguoiBaoCao.Value,
                        TieuDe = "Kết quả rà soát báo cáo tin đăng",
                        NoiDung = $"Quản trị viên đã kiểm tra báo cáo của bạn đối với tin #{report.MaTin} và chưa phát hiện vi phạm quy chuẩn.",
                        LoaiThongBao = "BAO_CAO",
                        DaDoc = false,
                        NgayTao = DateTime.Now
                    });
                }
            }

            _context.BaoCaoTinDangs.Update(report);
            await _context.SaveChangesAsync();

            return Json(new { success = true, message = "Xử lý báo cáo thành công!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi khi xử lý: " + ex.Message });
        }
    }
}

public class ProcessReportRequest
{
    public long MaBaoCao { get; set; }
    public string HanhDong { get; set; } = string.Empty; // "KHOA_TIN" hoặc "BO_QUA"
}
