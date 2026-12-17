using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Email;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public class NguoiDungController : Controller
{
    private readonly NhaTotDbContext _context;
    private readonly PasswordHasher<string> _passwordHasher = new();

    public NguoiDungController(NhaTotDbContext context)
    {
        _context = context;
    }

    private long GetCurrentAdminId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(claim, out var id) ? id : 0;
    }

    public static bool IsSelfAdminLockOrDemote(long currentAdminId, long targetUserId, int? newRole = null, bool isLockToggle = false)
    {
        if (currentAdminId <= 0 || currentAdminId != targetUserId) return false;
        if (isLockToggle) return true;
        return newRole.HasValue && newRole.Value != 4;
    }

    private static string RoleDisplayName(int role) => role switch
    {
        4 => "Quản trị viên (Admin)",
        3 => "Tư vấn viên hệ thống",
        2 => "Nhà môi giới BĐS (Saler)",
        _ => "Khách hàng cá nhân"
    };

    // GET: Admin/NguoiDung
    public async Task<IActionResult> Index(int? vaiTro, string? trangThai)
    {
        ViewBag.SelectedVaiTro = vaiTro;
        ViewBag.SelectedTrangThai = trangThai;
        ViewBag.CurrentAdminId = GetCurrentAdminId();

        var query = _context.NguoiDungs.AsNoTracking().AsQueryable();

        if (vaiTro.HasValue && vaiTro > 0)
        {
            query = query.Where(u => u.VaiTro == vaiTro);
        }

        if (!string.IsNullOrEmpty(trangThai) && trangThai != "ALL")
        {
            query = query.Where(u => u.TrangThai == trangThai);
        }

        var list = await query.OrderByDescending(u => u.NgayTao).ToListAsync();

        // Thống kê số lượng theo vai trò
        ViewBag.CountTotal = await _context.NguoiDungs.CountAsync();
        ViewBag.CountUser = await _context.NguoiDungs.CountAsync(u => u.VaiTro == 1);
        ViewBag.CountBroker = await _context.NguoiDungs.CountAsync(u => u.VaiTro == 2);
        ViewBag.CountConsultant = await _context.NguoiDungs.CountAsync(u => u.VaiTro == 3);
        ViewBag.CountAdmin = await _context.NguoiDungs.CountAsync(u => u.VaiTro == 4);

        return View(list);
    }

    // GET: Admin/NguoiDung/GetById/5 (Chỉ trả DTO hồ sơ an toàn — tuyệt đối không trả HashMatKhau)
    [HttpGet]
    public async Task<IActionResult> GetById(long id)
    {
        var item = await _context.NguoiDungs
            .AsNoTracking()
            .Where(u => u.MaNguoiDung == id)
            .Select(u => new
            {
                maNguoiDung = u.MaNguoiDung,
                hoTen = u.HoTen,
                email = u.Email,
                soDienThoai = u.SoDienThoai,
                vaiTro = u.VaiTro,
                trangThai = u.TrangThai,
                emailNotificationsEnabled = u.EmailNotificationsEnabled,
                ngayTao = u.NgayTao
            })
            .FirstOrDefaultAsync();

        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy người dùng!" });

        return Json(new { success = true, data = item });
    }

    // POST: Admin/NguoiDung/UpdateRole (Thay đổi vai trò / Phân quyền RBAC)
    [HttpPost]
    public async Task<IActionResult> UpdateRole(
        [FromBody] UpdateRoleModel model,
        [FromServices] ITransactionalEmailService? transactionalEmail = null)
    {
        if (model.MaNguoiDung <= 0 || model.VaiTro < 1 || model.VaiTro > 4)
        {
            return Json(new { success = false, message = "Dữ liệu vai trò không hợp lệ!" });
        }

        if (IsSelfAdminLockOrDemote(GetCurrentAdminId(), model.MaNguoiDung, newRole: model.VaiTro))
        {
            return Json(new { success = false, message = "Không thể tự hạ quyền tài khoản Quản trị viên đang đăng nhập!" });
        }

        try
        {
            var user = await _context.NguoiDungs.FindAsync(model.MaNguoiDung);
            if (user == null)
                return Json(new { success = false, message = "Không tìm thấy tài khoản!" });

            user.VaiTro = model.VaiTro;
            user.NgayCapNhat = DateTime.Now;
            var roleLabel = RoleDisplayName(model.VaiTro);

            _context.NguoiDungs.Update(user);
            _context.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = user.MaNguoiDung,
                TieuDe = $"Vai trò tài khoản đã chuyển sang {roleLabel}",
                NoiDung = $"Quản trị viên đã cập nhật phân quyền tài khoản của bạn thành {roleLabel}. Vui lòng đăng xuất và đăng nhập lại nếu chưa thấy menu mới.",
                LoaiThongBao = "HE_THONG",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
            await _context.SaveChangesAsync();

            if (transactionalEmail != null && !string.IsNullOrWhiteSpace(user.Email))
            {
                var baseUrl = $"{Request.Scheme}://{Request.Host}";
                var html = TransactionalEmailService.BuildAdminSecurityNoticeHtml(
                    user.HoTen,
                    $"Vai trò tài khoản NhaTot.vn của bạn vừa được cập nhật thành {roleLabel}.",
                    "Nếu quyền truy cập mới chưa hiển thị ngay trên thanh menu, vui lòng đăng xuất và đăng nhập lại.",
                    "Mở Hồ sơ cá nhân",
                    $"{baseUrl}/NguoiDung/HoSo");
                _ = await transactionalEmail.SendImmediateEmailAsync(
                    user.Email,
                    user.HoTen,
                    $"[Nhà Tốt] Cập nhật vai trò tài khoản: {roleLabel}",
                    html,
                    allowWhenGlobalOptOut: true);
            }

            return Json(new { success = true, message = $"Cập nhật phân quyền thành {roleLabel} thành công!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi hệ thống: " + ex.Message });
        }
    }

    // POST: Admin/NguoiDung/ToggleStatus/5 (Khóa / Mở khóa tài khoản)
    [HttpPost]
    public async Task<IActionResult> ToggleStatus(
        long id,
        [FromServices] ITransactionalEmailService? transactionalEmail = null)
    {
        if (IsSelfAdminLockOrDemote(GetCurrentAdminId(), id, isLockToggle: true))
        {
            return Json(new { success = false, message = "Không thể tự khóa tài khoản Quản trị viên đang đăng nhập!" });
        }

        try
        {
            var user = await _context.NguoiDungs.FindAsync(id);
            if (user == null)
                return Json(new { success = false, message = "Không tìm thấy tài khoản!" });

            user.TrangThai = (user.TrangThai == "ACTIVE") ? "LOCKED" : "ACTIVE";
            user.NgayCapNhat = DateTime.Now;

            bool isNowActive = user.TrangThai == "ACTIVE";
            string actionName = isNowActive ? "Mở khóa" : "Khóa";

            _context.NguoiDungs.Update(user);
            _context.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = user.MaNguoiDung,
                TieuDe = isNowActive ? "Tài khoản của bạn đã được mở khóa" : "Tài khoản của bạn tạm thời bị khóa",
                NoiDung = isNowActive
                    ? "Quản trị viên đã mở khóa tài khoản NhaTot.vn của bạn. Bạn có thể đăng nhập và sử dụng bình thường."
                    : "Quản trị viên đã tạm khóa tài khoản của bạn. Vui lòng liên hệ tổng đài hỗ trợ 1900 6868 nếu cần giải đáp.",
                LoaiThongBao = "HE_THONG",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
            await _context.SaveChangesAsync();

            if (transactionalEmail != null && !string.IsNullOrWhiteSpace(user.Email))
            {
                var html = TransactionalEmailService.BuildAdminSecurityNoticeHtml(
                    user.HoTen,
                    isNowActive ? "Tài khoản NhaTot.vn của bạn đã được mở khóa trở lại." : "Tài khoản NhaTot.vn của bạn tạm thời bị khóa bởi Quản trị viên.",
                    isNowActive
                        ? "Bạn có thể đăng nhập và sử dụng toàn bộ tính năng trên hệ thống ngay bây giờ."
                        : "Nếu bạn cho rằng đây là nhầm lẫn, vui lòng phản hồi tới support@nhatot.vn hoặc gọi 1900 6868.",
                    isNowActive ? "Đăng nhập NhaTot.vn" : null,
                    isNowActive ? $"{Request.Scheme}://{Request.Host}/TaiKhoan/DangNhap" : null);
                _ = await transactionalEmail.SendImmediateEmailAsync(
                    user.Email,
                    user.HoTen,
                    isNowActive ? "[Nhà Tốt] Thông báo mở khóa tài khoản" : "[Nhà Tốt] Thông báo tạm khóa tài khoản",
                    html,
                    allowWhenGlobalOptOut: true);
            }

            return Json(new { success = true, message = $"{actionName} tài khoản thành công!", newStatus = user.TrangThai });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi khi xử lý: " + ex.Message });
        }
    }

    // POST: Admin/NguoiDung/ResetPassword (Đặt lại mật khẩu cho tài khoản + gửi email cảnh báo bảo mật)
    [HttpPost]
    public async Task<IActionResult> ResetPassword(
        [FromBody] ResetPasswordModel model,
        [FromServices] ITransactionalEmailService? transactionalEmail = null)
    {
        var cleanPass = (model.MatKhauMoi ?? string.Empty).Trim();
        if (model.MaNguoiDung <= 0 || cleanPass.Length < 6)
        {
            return Json(new { success = false, message = "Vui lòng nhập mật khẩu mới tối thiểu 6 ký tự!" });
        }

        try
        {
            var user = await _context.NguoiDungs.FindAsync(model.MaNguoiDung);
            if (user == null)
                return Json(new { success = false, message = "Không tìm thấy tài khoản!" });

            user.HashMatKhau = _passwordHasher.HashPassword(user.Email ?? string.Empty, cleanPass);
            user.NgayCapNhat = DateTime.Now;

            _context.NguoiDungs.Update(user);
            _context.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = user.MaNguoiDung,
                TieuDe = "Mật khẩu đăng nhập vừa được Quản trị viên cấp lại",
                NoiDung = "Quản trị viên vừa đặt lại mật khẩu cho tài khoản của bạn. Vui lòng đổi sang mật khẩu riêng tại mục Hồ sơ & Bảo mật sau khi đăng nhập.",
                LoaiThongBao = "HE_THONG",
                DaDoc = false,
                NgayTao = DateTime.Now
            });
            await _context.SaveChangesAsync();

            if (transactionalEmail != null && !string.IsNullOrWhiteSpace(user.Email))
            {
                var baseUrl = $"{Request.Scheme}://{Request.Host}";
                var html = TransactionalEmailService.BuildAdminSecurityNoticeHtml(
                    user.HoTen,
                    "Mật khẩu tài khoản NhaTot.vn của bạn vừa được Quản trị viên đặt lại.",
                    "Vì lý do bảo mật, mật khẩu mới không được hiển thị trực tiếp trong email này. Bạn hãy dùng mật khẩu quản trị viên vừa bàn giao để đăng nhập và đổi ngay tại mục Hồ sơ & Bảo mật, hoặc tự đặt lại bằng mã OTP 6 số qua trang Quên mật khẩu.",
                    "Tự đặt lại mật khẩu qua OTP",
                    $"{baseUrl}/TaiKhoan/QuenMatKhau");
                _ = await transactionalEmail.SendImmediateEmailAsync(
                    user.Email,
                    user.HoTen,
                    "[Nhà Tốt] Cảnh báo bảo mật: Mật khẩu tài khoản vừa được cấp lại",
                    html,
                    allowWhenGlobalOptOut: true);
            }

            return Json(new { success = true, message = "Cấp lại mật khẩu mới thành công và đã gửi email thông báo bảo mật!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi khi đổi mật khẩu: " + ex.Message });
        }
    }
}

public class UpdateRoleModel
{
    public long MaNguoiDung { get; set; }
    public int VaiTro { get; set; }
}

public class ResetPasswordModel
{
    public long MaNguoiDung { get; set; }
    public string MatKhauMoi { get; set; } = string.Empty;
}
