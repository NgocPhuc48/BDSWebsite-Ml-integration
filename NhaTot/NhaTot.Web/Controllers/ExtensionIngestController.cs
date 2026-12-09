using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Controllers;

[ApiController]
[Route("api/extension")]
public sealed class ExtensionIngestController(
    NhaTotDbContext db,
    ISaleRadarService saleRadar,
    SubscriptionService subscription) : ControllerBase
{
    [HttpOptions("ingest")]
    [HttpOptions("status")]
    public IActionResult Preflight()
    {
        ApplyExtensionCorsHeaders();
        return NoContent();
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct = default)
    {
        ApplyExtensionCorsHeaders();
        var (userId, errorResult) = await AuthenticateAdminAsync(ct);
        if (errorResult is not null)
            return errorResult;

        var plan = await subscription.GetUserPlanStatusAsync(userId!.Value);
        return Ok(new
        {
            success = true,
            planCode = plan.PlanCode,
            planName = plan.PlanName,
            scansUsed = plan.RadarScansUsedThisMonth,
            scansLimit = plan.RadarScansLimitPerMonth,
            leadsUsed = plan.RadarLeadsUsedThisMonth,
            leadsLimit = plan.RadarLeadsLimitPerMonth,
            quotaReached = plan.RadarQuotaReached,
            message = plan.RadarQuotaMessage ?? "Sẵn sàng nhận dữ liệu từ Chrome Extension."
        });
    }

    [HttpPost("ingest")]
    public async Task<IActionResult> Ingest([FromBody] ExtensionIngestRequest request, CancellationToken ct = default)
    {
        ApplyExtensionCorsHeaders();
        var (userId, errorResult) = await AuthenticateAdminAsync(ct);
        if (errorResult is not null)
            return errorResult;

        var response = await saleRadar.IngestFromExtensionAsync(userId!.Value, request, ct);
        return response.Success ? Ok(response) : BadRequest(response);
    }

    private async Task<(long? UserId, IActionResult? ErrorResult)> AuthenticateAdminAsync(CancellationToken ct)
    {
        var key = Request.Headers["X-NhaTot-Api-Key"].FirstOrDefault();
        var userId = await saleRadar.AuthenticateExtensionApiKeyAsync(key, ct);
        if (userId is null)
            return (null, Unauthorized(new { success = false, message = "API Key không hợp lệ hoặc bị thiếu (header X-NhaTot-Api-Key)." }));

        var isAdmin = await db.NguoiDungs
            .AsNoTracking()
            .AnyAsync(u => u.MaNguoiDung == userId.Value && u.VaiTro == 4 && u.TrangThai == "ACTIVE", ct);

        if (!isAdmin)
            return (null, StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Chrome Extension chỉ dành cho tài khoản Quản trị viên (Admin / nội bộ cào dữ liệu)." }));

        return (userId, null);
    }

    private void ApplyExtensionCorsHeaders()
    {
        var origin = Request.Headers.Origin.FirstOrDefault() ?? string.Empty;
        if (origin.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase)
            || origin.StartsWith("extension://", StringComparison.OrdinalIgnoreCase)
            || origin.StartsWith("moz-extension://", StringComparison.OrdinalIgnoreCase)
            || origin.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase)
            || origin.StartsWith("https://localhost", StringComparison.OrdinalIgnoreCase))
        {
            Response.Headers.AccessControlAllowOrigin = origin;
            Response.Headers.AccessControlAllowHeaders = "Content-Type, X-NhaTot-Api-Key";
            Response.Headers.AccessControlAllowMethods = "GET, POST, OPTIONS";
        }
    }
}
