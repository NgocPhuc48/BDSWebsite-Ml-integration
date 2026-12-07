using Microsoft.AspNetCore.Mvc;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Controllers;

[ApiController]
[Route("api/extension")]
public sealed class ExtensionIngestController(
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
        var userId = await AuthenticateAsync(ct);
        if (userId is null)
            return Unauthorized(new { success = false, message = "API Key không hợp lệ hoặc bị thiếu (header X-NhaTot-Api-Key)." });

        var plan = await subscription.GetUserPlanStatusAsync(userId.Value);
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
        var userId = await AuthenticateAsync(ct);
        if (userId is null)
            return Unauthorized(new { success = false, message = "API Key không hợp lệ hoặc bị thiếu (header X-NhaTot-Api-Key)." });

        var response = await saleRadar.IngestFromExtensionAsync(userId.Value, request, ct);
        return response.Success ? Ok(response) : BadRequest(response);
    }

    private async Task<long?> AuthenticateAsync(CancellationToken ct)
    {
        var key = Request.Headers["X-NhaTot-Api-Key"].FirstOrDefault();
        return await saleRadar.AuthenticateExtensionApiKeyAsync(key, ct);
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
