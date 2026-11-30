using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NhaTot.Web.Services;

namespace NhaTot.Web.Controllers;

public class GoiDichVuController(SubscriptionService subscription) : Controller
{
    private long GetCurrentUserId()
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(claim, out var id) ? id : 0;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        UserPlanStatusDto? status = null;
        var userId = GetCurrentUserId();
        if (userId > 0)
        {
            status = await subscription.GetUserPlanStatusAsync(userId);
        }

        ViewBag.PlanStatus = status;
        return View();
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NangCapPro(bool tuDongGiaHan = true)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var result = await subscription.UpgradeToProAsync(userId, tuDongGiaHan);
        if (result.Success)
            TempData["SuccessMessage"] = result.Message;
        else
            TempData["ErrorMessage"] = result.Message;

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CapNhatGiaHan(bool tuDongGiaHan)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var result = await subscription.SetAutoRenewAsync(userId, tuDongGiaHan);
        if (result.Success)
            TempData["SuccessMessage"] = result.Message;
        else
            TempData["ErrorMessage"] = result.Message;

        return RedirectToAction(nameof(Index));
    }
}
