using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Email;

public interface ITransactionalEmailService
{
    bool IsSmtpConfigured { get; }

    Task<(bool Sent, string Message)> SendImmediateEmailAsync(
        string? toEmail,
        string? toName,
        string subject,
        string bodyHtml,
        bool allowWhenGlobalOptOut = false,
        bool? userEmailNotificationsEnabled = null,
        CancellationToken ct = default);
}

public sealed class TransactionalEmailService(
    ISmtpEmailTransport transport,
    ISmtpRuntimeConfigStore runtimeConfig,
    IOptions<SmtpOptions> smtpSettings,
    ILogger<TransactionalEmailService> logger) : ITransactionalEmailService
{
    public bool IsSmtpConfigured => ResolveEffectiveOptions().IsConfigured;

    private SmtpOptions ResolveEffectiveOptions() =>
        runtimeConfig.ResolveEffectiveOptions(smtpSettings.Value);

    public async Task<(bool Sent, string Message)> SendImmediateEmailAsync(
        string? toEmail,
        string? toName,
        string subject,
        string bodyHtml,
        bool allowWhenGlobalOptOut = false,
        bool? userEmailNotificationsEnabled = null,
        CancellationToken ct = default)
    {
        if (!allowWhenGlobalOptOut && userEmailNotificationsEnabled == false)
        {
            return (false, "Người dùng đang tắt nhận thông báo qua Email.");
        }

        var options = ResolveEffectiveOptions();
        if (!options.IsConfigured)
        {
            return (false, "Hệ thống chưa cấu hình Gmail SMTP. Vui lòng liên hệ Quản trị viên cấu hình tại /Admin/EmailDelivery.");
        }

        var cleanEmail = (toEmail ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanEmail) || !MailAddress.TryCreate(cleanEmail, out var parsed))
        {
            return (false, "Địa chỉ email người nhận không hợp lệ.");
        }

        if (!SmtpOptions.IsLoopbackHost(options.Host) && EmailOutboxService.IsPlaceholderEmailDomain(parsed.Address))
        {
            return (false, "Tài khoản đang sử dụng email mẫu/nội bộ (@nhatot.vn / @local.test). Vui lòng cập nhật địa chỉ Gmail thật để nhận thư.");
        }

        var payload = new EmailMessagePayload(
            ToEmail: parsed.Address,
            ToName: string.IsNullOrWhiteSpace(toName) ? "Quý khách" : toName.Trim(),
            Subject: subject.Length > 450 ? subject[..450] : subject,
            BodyHtml: bodyHtml,
            MessageId: $"<nt-tx-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}@nhatot.local>");

        try
        {
            var result = await transport.SendAsync(payload, options, ct);
            if (result.Outcome == SmtpSendOutcome.Sent)
            {
                return (true, $"Đã gửi email tới {parsed.Address}.");
            }

            var safeErr = SmtpEmailTransport.RedactSecrets(
                result.ErrorMessage ?? result.SmtpResponse ?? result.Outcome.ToString(),
                options,
                400);
            logger.LogWarning("Gửi email giao dịch thất bại tới {Email}: {Error}", parsed.Address, safeErr);
            return (false, $"Không gửi được email qua SMTP: {safeErr}");
        }
        catch (Exception ex)
        {
            var safeErr = SmtpEmailTransport.RedactSecrets(ex.Message, options, 400);
            logger.LogWarning(ex, "Lỗi ngoại lệ khi gửi email giao dịch tới {Email}", parsed.Address);
            return (false, $"Lỗi kết nối máy chủ gửi mail: {safeErr}");
        }
    }

    public static string BuildPasswordResetOtpHtml(string? userName, string otpCode, int validMinutes = 10)
    {
        var enc = HtmlEncoder.Default;
        var safeName = enc.Encode(string.IsNullOrWhiteSpace(userName) ? "Quý khách" : userName.Trim());
        var safeOtp = enc.Encode(otpCode);

        return $@"
<div style=""font-family:'Segoe UI',Arial,sans-serif;max-width:560px;margin:0 auto;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden;"">
  <div style=""background:#0d6efd;color:#ffffff;padding:18px 24px;"">
    <h2 style=""margin:0;font-size:18px;"">Nhà Tốt — Mã xác thực đặt lại mật khẩu</h2>
  </div>
  <div style=""padding:24px;color:#1e293b;line-height:1.6;"">
    <p style=""margin-top:0;"">Xin chào <strong>{safeName}</strong>,</p>
    <p>Hệ thống vừa nhận được yêu cầu đặt lại mật khẩu cho tài khoản <strong>NhaTot.vn</strong> của bạn. Vui lòng nhập mã OTP gồm 6 chữ số bên dưới:</p>
    <div style=""margin:20px 0;padding:16px;background:#eff6ff;border:1px dashed #3b82f6;border-radius:10px;text-align:center;"">
      <span style=""font-size:28px;font-weight:800;letter-spacing:6px;color:#1d4ed8;"">{safeOtp}</span>
    </div>
    <p style=""font-size:13px;color:#64748b;"">Mã có hiệu lực trong vòng <strong>{validMinutes} phút</strong> và chỉ sử dụng 1 lần. Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email này — tài khoản của bạn vẫn an toàn.</p>
  </div>
</div>";
    }

    public static string BuildAppointmentEmailHtml(
        string? recipientName,
        string headline,
        string? propertyTitle,
        long? maTin,
        DateTime? thoiGianHen,
        string? diaDiem,
        string? partnerDisplay,
        string? note,
        string publicBaseUrl,
        string scopeQuery = "ALL")
    {
        var enc = HtmlEncoder.Default;
        var safeRecipient = enc.Encode(string.IsNullOrWhiteSpace(recipientName) ? "Quý khách" : recipientName.Trim());
        var safeHeadline = enc.Encode(headline);
        var safeTitle = enc.Encode(string.IsNullOrWhiteSpace(propertyTitle) ? $"BĐS #{maTin}" : propertyTitle.Trim());
        var safeTime = enc.Encode(thoiGianHen?.ToString("HH:mm - dd/MM/yyyy") ?? "Đang cập nhật");
        var safePlace = enc.Encode(string.IsNullOrWhiteSpace(diaDiem) ? "Tại bất động sản" : diaDiem.Trim());
        var safePartner = enc.Encode(string.IsNullOrWhiteSpace(partnerDisplay) ? "—" : partnerDisplay.Trim());
        var safeNote = enc.Encode(string.IsNullOrWhiteSpace(note) ? "Không có" : note.Trim());
        var baseClean = (publicBaseUrl ?? "http://localhost:5000").TrimEnd('/');
        var manageHref = enc.Encode($"{baseClean}/NguoiDung/LichHen?scope={scopeQuery}");

        return $@"
<div style=""font-family:'Segoe UI',Arial,sans-serif;max-width:580px;margin:0 auto;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden;"">
  <div style=""background:#0f172a;color:#ffffff;padding:16px 22px;"">
    <h3 style=""margin:0;font-size:17px;"">Nhà Tốt — Thông báo Lịch hẹn xem nhà</h3>
  </div>
  <div style=""padding:22px;color:#1e293b;line-height:1.55;"">
    <p style=""margin-top:0;"">Xin chào <strong>{safeRecipient}</strong>,</p>
    <p><strong>{safeHeadline}</strong></p>
    <table style=""width:100%;border-collapse:collapse;font-size:14px;background:#f8fafc;border-radius:8px;"">
      <tr><td style=""padding:8px 12px;color:#64748b;width:130px;"">Bất động sản:</td><td style=""padding:8px 12px;font-weight:600;"">{safeTitle}</td></tr>
      <tr><td style=""padding:8px 12px;color:#64748b;"">Thời gian hẹn:</td><td style=""padding:8px 12px;font-weight:600;color:#0d6efd;"">{safeTime}</td></tr>
      <tr><td style=""padding:8px 12px;color:#64748b;"">Địa điểm gặp:</td><td style=""padding:8px 12px;"">{safePlace}</td></tr>
      <tr><td style=""padding:8px 12px;color:#64748b;"">Đối tác liên hệ:</td><td style=""padding:8px 12px;"">{safePartner}</td></tr>
      <tr><td style=""padding:8px 12px;color:#64748b;"">Ghi chú:</td><td style=""padding:8px 12px;"">{safeNote}</td></tr>
    </table>
    <p style=""margin-top:18px;"">
      <a href=""{manageHref}"" style=""display:inline-block;padding:10px 18px;background:#0d6efd;color:#ffffff;text-decoration:none;border-radius:8px;font-weight:600;"">Quản lý lịch hẹn trên NhaTot.vn</a>
    </p>
  </div>
</div>";
    }

    public static string BuildSalerRadarDigestHtml(
        string? ownerName,
        string channelName,
        long? channelId,
        IReadOnlyList<SocialCommentLead> newLeads,
        string publicBaseUrl)
    {
        var enc = HtmlEncoder.Default;
        var baseClean = (publicBaseUrl ?? "http://localhost:5000").TrimEnd('/');
        var radarUrl = channelId is > 0
            ? $"{baseClean}/SaleRadar?tab=deals&channelId={channelId.Value}"
            : $"{baseClean}/SaleRadar?tab=deals";

        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:'Segoe UI',Arial,sans-serif;max-width:620px;margin:0 auto;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden;\">");
        sb.Append("<div style=\"background:#065f46;color:#ffffff;padding:16px 22px;\"><h3 style=\"margin:0;font-size:17px;\">Nhà Tốt — Báo động Khách mới từ Kênh theo dõi</h3></div>");
        sb.Append("<div style=\"padding:22px;color:#1e293b;line-height:1.55;\">");
        sb.Append($"<p style=\"margin-top:0;\">Xin chào <strong>{enc.Encode(string.IsNullOrWhiteSpace(ownerName) ? "Saler" : ownerName.Trim())}</strong>,</p>");
        sb.Append($"<p>Kênh theo dõi <strong>{enc.Encode(channelName)}</strong> vừa phát hiện <strong>{newLeads.Count}</strong> khách hàng bình luận/đăng nhu cầu mua mới:</p>");
        sb.Append("<table style=\"border-collapse:collapse;width:100%;font-size:14px;\">");

        foreach (var lead in newLeads.Take(10))
        {
            // Che SĐT & lọc thông tin gốc để bảo vệ cơ chế mở khóa Pay-per-Match trên Bàn việc Saler
            var maskedPhone = string.IsNullOrWhiteSpace(lead.PhoneNumber)
                ? ""
                : $" &middot; <span style=\"color:#dc2626;font-weight:600;\">SĐT: {enc.Encode(SalerDealMatcher.MaskPhone(lead.PhoneNumber))}</span>";
            var cleanComment = SalerDealMatcher.StripSensitiveContactAndAddress(lead.CommentText);
            if (cleanComment.Length > 180) cleanComment = cleanComment[..180] + "...";

            sb.Append("<tr><td style=\"padding:10px 0;border-bottom:1px solid #e2e8f0;\">");
            sb.Append($"<div><strong>{enc.Encode(lead.CommenterName)}</strong> <span style=\"color:#059669;font-weight:600;\">(Ý định mua {lead.IntentScore:0.#}%)</span>{maskedPhone}</div>");
            sb.Append($"<div style=\"color:#334155;margin-top:2px;\">{enc.Encode(cleanComment)}</div>");
            if (!string.IsNullOrWhiteSpace(lead.PostTitle))
            {
                sb.Append($"<div style=\"color:#64748b;font-size:12px;margin-top:2px;\">Bài viết: {enc.Encode(lead.PostTitle ?? string.Empty)}</div>");
            }
            sb.Append("</td></tr>");
        }
        sb.Append("</table>");

        if (newLeads.Count > 10)
        {
            sb.Append($"<p style=\"color:#64748b;font-size:13px;\">...và còn <strong>{newLeads.Count - 10}</strong> khách tiềm năng khác.</p>");
        }

        sb.Append("<p style=\"font-size:12px;color:#64748b;margin-top:14px;\">Mở Bàn việc Saler để hệ thống tự ghép với nguồn hàng phù hợp, mở khóa SĐT đầy đủ và lấy Kịch bản chào 2 đầu chống cắt cầu.</p>");
        sb.Append($"<p style=\"margin-top:14px;\"><a href=\"{enc.Encode(radarUrl)}\" style=\"display:inline-block;padding:10px 20px;background:#059669;color:#ffffff;text-decoration:none;border-radius:8px;font-weight:600;\">Mở Bàn việc Saler &amp; Ghép Kèo ngay</a></p>");
        sb.Append("</div></div>");
        return sb.ToString();
    }

    public static string BuildAdminSecurityNoticeHtml(
        string? recipientName,
        string headline,
        string detailBody,
        string? actionLabel,
        string? actionUrl)
    {
        var enc = HtmlEncoder.Default;
        var safeName = enc.Encode(string.IsNullOrWhiteSpace(recipientName) ? "Quý khách" : recipientName.Trim());
        var safeHeadline = enc.Encode(headline);
        var safeDetail = enc.Encode(detailBody);
        var btnHtml = !string.IsNullOrWhiteSpace(actionLabel) && !string.IsNullOrWhiteSpace(actionUrl)
            ? $@"<p style=""margin-top:18px;""><a href=""{enc.Encode(actionUrl)}"" style=""display:inline-block;padding:10px 18px;background:#0d6efd;color:#ffffff;text-decoration:none;border-radius:8px;font-weight:600;"">{enc.Encode(actionLabel)}</a></p>"
            : string.Empty;

        return $@"
<div style=""font-family:'Segoe UI',Arial,sans-serif;max-width:560px;margin:0 auto;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden;"">
  <div style=""background:#1e293b;color:#ffffff;padding:16px 22px;"">
    <h3 style=""margin:0;font-size:17px;"">Nhà Tốt — Thông báo từ Quản trị hệ thống</h3>
  </div>
  <div style=""padding:22px;color:#1e293b;line-height:1.6;"">
    <p style=""margin-top:0;"">Xin chào <strong>{safeName}</strong>,</p>
    <p><strong>{safeHeadline}</strong></p>
    <p style=""color:#475569;font-size:14px;"">{safeDetail}</p>
    {btnHtml}
    <p style=""font-size:12px;color:#94a3b8;margin-bottom:0;"">Thời điểm ghi nhận: {DateTime.Now:HH:mm dd/MM/yyyy} · Hệ thống bất động sản NhaTot.vn</p>
  </div>
</div>";
    }
}
