using System;
using System.Text.RegularExpressions;

namespace NhaTot.Web.Services;

public static class UserNotificationHelper
{
    public readonly record struct NotificationMeta(
        string IconClass,
        string BadgeClass,
        string Label,
        string DefaultUrl);

    private static readonly Regex HashIdRegex = new(@"#(\d{1,12})\b", RegexOptions.Compiled);
    private static readonly Regex TargetIdRegex = new(@"Mục tiêu\s*#(\d{1,12})\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ListingRefRegex = new(@"(?:tin|BĐS)\s*#(\d{1,12})\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EmbeddedNameRegex = new(@"Họ\s*tên\s*:\s*([^-\]\r\n]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EmbeddedPhoneRegex = new(@"SĐT\s*:\s*([0-9+\s.\-]{8,16})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FallbackVnPhoneRegex = new(@"(?<!\d)((?:0|\+84)\d{8,10})(?!\d)", RegexOptions.Compiled);

    public static NotificationMeta GetMeta(string? loaiThongBao)
    {
        var code = (loaiThongBao ?? string.Empty).Trim().ToUpperInvariant();
        return code switch
        {
            "LICH_HEN" => new NotificationMeta("bi-calendar-check", "bg-primary-subtle text-primary border border-primary-subtle", "Lịch hẹn", "/NguoiDung/LichHen"),
            "TU_VAN" => new NotificationMeta("bi-headset", "bg-info-subtle text-info border border-info-subtle", "Tư vấn BĐS", "/NguoiDung/LichHen"),
            "VI_DIEM" => new NotificationMeta("bi-wallet2", "bg-success-subtle text-success border border-success-subtle", "Ví điểm", "/NguoiDung/QuanLyVi"),
            "TIN_DANG" => new NotificationMeta("bi-journal-check", "bg-info-subtle text-info border border-info-subtle", "Tin đăng", "/NguoiDung/QuanLyTin"),
            "NHU_CAU" => new NotificationMeta("bi-people", "bg-success-subtle text-success border border-success-subtle", "Khách cần mua", "/NguoiDung/QuanLyTin"),
            "BAY_GIA" => new NotificationMeta("bi-crosshair", "bg-danger-subtle text-danger border border-danger-subtle", "Bẫy giá", "/BayGia"),
            "GOI_Y_TIN_DANG" => new NotificationMeta("bi-house-heart", "bg-primary-subtle text-primary border border-primary-subtle", "Chủ nhà mời xem", "/TinDang"),
            "KEO_MATCH" => new NotificationMeta("bi-radar", "bg-warning-subtle text-dark border border-warning-subtle", "Kèo Match", "/SaleRadar"),
            "BAO_CAO" => new NotificationMeta("bi-shield-exclamation", "bg-warning-subtle text-dark border border-warning-subtle", "Báo cáo", "/NguoiDung/QuanLyTin"),
            _ => new NotificationMeta("bi-bell", "bg-secondary-subtle text-secondary border border-secondary-subtle", "Hệ thống", "/NguoiDung/ThongBao")
        };
    }

    public static string ResolveTargetUrl(string? loaiThongBao, string? tieuDe = null, string? noiDung = null)
    {
        var code = (loaiThongBao ?? string.Empty).Trim().ToUpperInvariant();
        var combined = $"{tieuDe} {noiDung}";

        switch (code)
        {
            case "BAY_GIA":
            {
                var m = TargetIdRegex.Match(combined);
                if (m.Success)
                    return $"/BayGia/ChiTiet/{m.Groups[1].Value}";
                return "/BayGia";
            }
            case "NHU_CAU":
            {
                var m = HashIdRegex.Match(combined);
                if (m.Success)
                    return $"/TinDang/NhuCau/{m.Groups[1].Value}";
                return "/NguoiDung/QuanLyTin";
            }
            case "GOI_Y_TIN_DANG":
            {
                var directMatch = Regex.Match(combined, @"/TinDang/ChiTiet/(\d{1,12})\b", RegexOptions.IgnoreCase);
                if (directMatch.Success)
                    return $"/TinDang/ChiTiet/{directMatch.Groups[1].Value}";
                var m = HashIdRegex.Match(combined);
                if (m.Success)
                    return $"/TinDang/ChiTiet/{m.Groups[1].Value}";
                return "/TinDang";
            }
            case "TIN_DANG":
            {
                var lower = combined.ToLowerInvariant();
                var m = HashIdRegex.Match(combined);
                if (lower.Contains("từ chối") || lower.Contains("chỉnh sửa") || lower.Contains("bị khóa"))
                {
                    return "/NguoiDung/QuanLyTin?status=REJECTED";
                }
                if (m.Success && lower.Contains("đã được duyệt"))
                {
                    return $"/TinDang/ChiTiet/{m.Groups[1].Value}";
                }
                return "/NguoiDung/QuanLyTin";
            }
            case "LICH_HEN":
            {
                var lower = (tieuDe ?? string.Empty).ToLowerInvariant();
                if (lower.Contains("khách hẹn") || lower.Contains("khách đặt") || lower.Contains("khách hàng đã hủy"))
                {
                    return "/NguoiDung/LichHen?scope=HOSTED";
                }
                return "/NguoiDung/LichHen";
            }
            case "TU_VAN":
            {
                var tinMatch = ListingRefRegex.Match(combined);
                if (tinMatch.Success)
                    return $"/TinDang/ChiTiet/{tinMatch.Groups[1].Value}";
                return "/NguoiDung/LichHen";
            }
            default:
                return GetMeta(code).DefaultUrl;
        }
    }

    public static string FormatRelativeTime(DateTime? ngayTao, DateTime? nowOverride = null)
    {
        if (!ngayTao.HasValue) return "--";
        var now = nowOverride ?? DateTime.Now;
        var span = now - ngayTao.Value;
        if (span.TotalSeconds < 60) return "Vừa xong";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} phút trước";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} giờ trước";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} ngày trước";
        return ngayTao.Value.ToString("dd/MM/yyyy HH:mm");
    }

    public static bool IsPending(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(s) || s == "CHO_XAC_NHAN";
    }

    public static bool IsConfirmedOrUpcoming(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is "DA_XAC_NHAN" or "SAP_DIEN_RA" or "SCHEDULED" or "CONFIRMED";
    }

    public static bool IsCompleted(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is "DA_XEM_NHA" or "COMPLETED";
    }

    public static bool IsCancelled(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is "DA_HUY" or "CANCELLED" or "HUY";
    }

    public static bool CanUserCancelAppointment(
        long userId,
        long? maNguoiTao,
        long? maNguoiGuiYeuCau,
        long? maChuTin,
        string? status,
        bool isAdmin = false)
    {
        if (userId <= 0) return false;
        if (IsCompleted(status) || IsCancelled(status)) return false;
        if (isAdmin) return true;
        return maNguoiTao == userId || maNguoiGuiYeuCau == userId || maChuTin == userId;
    }

    public static bool CanOwnerConfirmAppointment(
        long userId,
        long? maChuTin,
        string? status,
        bool isAdmin = false)
    {
        if (userId <= 0 || !IsPending(status)) return false;
        return isAdmin || (maChuTin.HasValue && maChuTin.Value == userId);
    }

    public static bool CanOwnerCompleteAppointment(
        long userId,
        long? maChuTin,
        string? status,
        bool isAdmin = false)
    {
        if (userId <= 0 || !IsConfirmedOrUpcoming(status)) return false;
        return isAdmin || (maChuTin.HasValue && maChuTin.Value == userId);
    }

    public static bool IsConsultPending(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(s) || s is "PENDING" or "CHO_XU_LY" or "MOI";
    }

    public static bool IsConsultInProgress(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is "IN_PROGRESS" or "DANG_TU_VAN";
    }

    public static bool IsConsultClosed(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is "CLOSED" or "DA_XU_LY" or "DA_HUY" or "COMPLETED" or "DA_HOAN_THANH" or "DA_DONG";
    }

    public static bool CanViewListingDetail(
        string? trangThai,
        DateTime? closedAtUtc,
        long? ownerUserId,
        long? viewerUserId,
        bool isPrivilegedStaff)
    {
        if (string.Equals((trangThai ?? string.Empty).Trim(), "APPROVED", StringComparison.OrdinalIgnoreCase)
            && !closedAtUtc.HasValue)
        {
            return true;
        }

        if (isPrivilegedStaff)
            return true;

        return viewerUserId.HasValue
            && viewerUserId.Value > 0
            && ownerUserId.HasValue
            && ownerUserId.Value == viewerUserId.Value;
    }

    public static bool TryExtractReferencedListingId(string? tieuDe, string? noiDung, out long maTin)
    {
        maTin = 0;
        var combined = $"{tieuDe} {noiDung}";
        var m = ListingRefRegex.Match(combined);
        return m.Success && long.TryParse(m.Groups[1].Value, out maTin) && maTin > 0;
    }

    public static (string Name, string? Phone) ResolveConsultationContact(
        string? senderFullName,
        string? senderPhone,
        string? creatorFullName = null,
        string? creatorPhone = null,
        string? requestContent = null,
        string? requestTitle = null,
        int? creatorVaiTro = null)
    {
        string? parsedName = null;
        string? parsedPhone = null;
        var combined = $"{requestTitle} {requestContent}";
        if (!string.IsNullOrWhiteSpace(combined))
        {
            var nameMatch = EmbeddedNameRegex.Match(combined);
            if (nameMatch.Success)
            {
                var candidate = nameMatch.Groups[1].Value.Trim();
                if (!string.IsNullOrWhiteSpace(candidate))
                    parsedName = candidate;
            }

            var phoneMatch = EmbeddedPhoneRegex.Match(combined);
            if (phoneMatch.Success)
            {
                var cleaned = Regex.Replace(phoneMatch.Groups[1].Value, @"[\s.\-]", "");
                if (!string.IsNullOrWhiteSpace(cleaned))
                    parsedPhone = cleaned;
            }
            else
            {
                var fallbackPhone = FallbackVnPhoneRegex.Match(combined);
                if (fallbackPhone.Success)
                    parsedPhone = fallbackPhone.Groups[1].Value.Trim();
            }
        }

        var allowCreatorFallback = creatorVaiTro is null or (< 3);
        var resolvedName = !string.IsNullOrWhiteSpace(senderFullName)
            ? senderFullName.Trim()
            : (!string.IsNullOrWhiteSpace(parsedName)
                ? parsedName
                : (allowCreatorFallback && !string.IsNullOrWhiteSpace(creatorFullName)
                    ? creatorFullName.Trim()
                    : "Khách hàng"));

        var resolvedPhone = !string.IsNullOrWhiteSpace(senderPhone)
            ? senderPhone.Trim()
            : (!string.IsNullOrWhiteSpace(parsedPhone)
                ? parsedPhone
                : (allowCreatorFallback && !string.IsNullOrWhiteSpace(creatorPhone)
                    ? creatorPhone.Trim()
                    : null));

        return (resolvedName, resolvedPhone);
    }
}
