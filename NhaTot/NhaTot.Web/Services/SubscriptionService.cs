using System.Data;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public sealed record UserPlanStatusDto(
    bool IsPro,
    string PlanCode,
    string PlanName,
    decimal PriceVnd,
    int AiUsedThisMonth,
    int AiLimitPerMonth,
    int AiRemaining,
    int ActiveBayGiaCount,
    int MaxActiveBayGia,
    bool CanViewFullAnalytics,
    bool TuDongGiaHan,
    DateTime? NgayBatDau,
    DateTime? NgayHetHan,
    decimal SoDuVi,
    string? RenewalMessage = null);

public sealed record SubscriptionActionResult(bool Success, string Message);

public sealed class SubscriptionService(NhaTotDbContext db)
{
    public const decimal ProPriceVnd = 100_000m;
    public const int FreeAiLimitPerMonth = 1;
    public const int ProAiLimitPerMonth = 40;
    public const int FreeMaxActiveBayGia = 1;
    public const int ProMaxActiveBayGia = 10;

    public async Task<UserPlanStatusDto> GetUserPlanStatusAsync(long userId)
    {
        var now = DateTime.Now;
        string? renewalMessage = null;

        var vi = await LayHoacTaoViAsync(userId);
        var activePro = await db.GoiDichVuNguoiDungs
            .Where(g => g.MaNguoiDung == userId && g.MaGoi == "PRO" && g.TrangThai == "ACTIVE")
            .OrderByDescending(g => g.NgayHetHan)
            .FirstOrDefaultAsync();

        if (activePro != null && activePro.NgayHetHan.HasValue && activePro.NgayHetHan.Value <= now)
        {
            if (activePro.TuDongGiaHan && (vi.SoDuDiem ?? 0m) >= ProPriceVnd)
            {
                vi.SoDuDiem = (vi.SoDuDiem ?? 0m) - ProPriceVnd;
                vi.NgayCapNhat = now;
                db.LichSuGiaoDiches.Add(new LichSuGiaoDich
                {
                    MaVi = vi.MaVi,
                    LoaiGiaoDich = "GIA_HAN_PRO",
                    SoDiem = ProPriceVnd,
                    SoDuSauGiaoDich = vi.SoDuDiem,
                    MoTa = $"Tự động gia hạn gói Pro 1 tháng (-{ProPriceVnd:N0} đ)",
                    NgayTao = now
                });

                activePro.NgayBatDau = now;
                activePro.NgayHetHan = now.AddMonths(1);
                activePro.NgayCapNhat = now;
                await db.SaveChangesAsync();
                renewalMessage = "Gói Pro của bạn đã được tự động gia hạn thêm 1 tháng.";
            }
            else
            {
                activePro.TrangThai = "EXPIRED";
                activePro.NgayCapNhat = now;
                await db.SaveChangesAsync();
                activePro = null;
                renewalMessage = "Gói Pro đã hết hạn do tắt gia hạn hoặc số dư ví không đủ 100.000 đ.";
            }
        }

        var isPro = activePro != null;
        var monthStart = new DateTime(now.Year, now.Month, 1);

        var aiUsedThisMonth = await db.LichSuDinhGias
            .AsNoTracking()
            .CountAsync(x => x.MaNguoiDung == userId && x.ThoiGianDinhGia >= monthStart);

        var activeBayGiaCount = await db.MucTieuTheoDoiGias
            .AsNoTracking()
            .CountAsync(x => x.MaNguoiDung == userId
                             && (x.TrangThai == "DANG_THEO_DOI" || x.TrangThai == "ACTIVE")
                             && (!x.NgayHetHan.HasValue || x.NgayHetHan.Value > now));

        var aiLimit = isPro ? ProAiLimitPerMonth : FreeAiLimitPerMonth;
        var maxBayGia = isPro ? ProMaxActiveBayGia : FreeMaxActiveBayGia;

        return new UserPlanStatusDto(
            IsPro: isPro,
            PlanCode: isPro ? "PRO" : "FREE",
            PlanName: isPro ? "Pro (Người tìm nhà)" : "Free",
            PriceVnd: isPro ? ProPriceVnd : 0m,
            AiUsedThisMonth: aiUsedThisMonth,
            AiLimitPerMonth: aiLimit,
            AiRemaining: Math.Max(0, aiLimit - aiUsedThisMonth),
            ActiveBayGiaCount: activeBayGiaCount,
            MaxActiveBayGia: maxBayGia,
            CanViewFullAnalytics: isPro,
            TuDongGiaHan: activePro?.TuDongGiaHan ?? false,
            NgayBatDau: activePro?.NgayBatDau,
            NgayHetHan: activePro?.NgayHetHan,
            SoDuVi: vi.SoDuDiem ?? 0m,
            RenewalMessage: renewalMessage);
    }

    public async Task<SubscriptionActionResult> UpgradeToProAsync(long userId, bool autoRenew = true)
    {
        if (userId <= 0)
            return new SubscriptionActionResult(false, "Vui lòng đăng nhập để nâng cấp gói Pro.");

        var now = DateTime.Now;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var vi = await LayHoacTaoViAsync(userId);
        if ((vi.SoDuDiem ?? 0m) < ProPriceVnd)
        {
            return new SubscriptionActionResult(
                false,
                $"Số dư ví hiện tại ({vi.SoDuDiem ?? 0m:N0} đ) chưa đủ {ProPriceVnd:N0} đ để đăng ký gói Pro. Vui lòng nạp thêm tiền vào ví.");
        }

        vi.SoDuDiem = (vi.SoDuDiem ?? 0m) - ProPriceVnd;
        vi.NgayCapNhat = now;

        db.LichSuGiaoDiches.Add(new LichSuGiaoDich
        {
            MaVi = vi.MaVi,
            LoaiGiaoDich = "NANG_CAP_PRO",
            SoDiem = ProPriceVnd,
            SoDuSauGiaoDich = vi.SoDuDiem,
            MoTa = $"Thanh toán gói Pro 1 tháng (-{ProPriceVnd:N0} đ)",
            NgayTao = now
        });

        var existingPro = await db.GoiDichVuNguoiDungs
            .Where(g => g.MaNguoiDung == userId && g.MaGoi == "PRO" && g.TrangThai == "ACTIVE")
            .OrderByDescending(g => g.NgayHetHan)
            .FirstOrDefaultAsync();

        if (existingPro != null && existingPro.NgayHetHan.HasValue && existingPro.NgayHetHan.Value > now)
        {
            existingPro.NgayHetHan = existingPro.NgayHetHan.Value.AddMonths(1);
            existingPro.TuDongGiaHan = autoRenew;
            existingPro.NgayCapNhat = now;
        }
        else
        {
            if (existingPro != null)
            {
                existingPro.TrangThai = "EXPIRED";
                existingPro.NgayCapNhat = now;
            }

            db.GoiDichVuNguoiDungs.Add(new GoiDichVuNguoiDung
            {
                MaNguoiDung = userId,
                MaGoi = "PRO",
                TrangThai = "ACTIVE",
                TuDongGiaHan = autoRenew,
                GiaVnd = ProPriceVnd,
                NgayBatDau = now,
                NgayHetHan = now.AddMonths(1),
                NgayTao = now,
                NgayCapNhat = now
            });
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return new SubscriptionActionResult(
            true,
            $"Kích hoạt gói Pro thành công (-{ProPriceVnd:N0} đ). Hạn sử dụng đã được cộng thêm 1 tháng.");
    }

    public async Task<SubscriptionActionResult> SetAutoRenewAsync(long userId, bool enabled)
    {
        var activePro = await db.GoiDichVuNguoiDungs
            .Where(g => g.MaNguoiDung == userId && g.MaGoi == "PRO" && g.TrangThai == "ACTIVE")
            .OrderByDescending(g => g.NgayHetHan)
            .FirstOrDefaultAsync();

        if (activePro == null)
            return new SubscriptionActionResult(false, "Bạn chưa có gói Pro đang hoạt động.");

        activePro.TuDongGiaHan = enabled;
        activePro.NgayCapNhat = DateTime.Now;
        await db.SaveChangesAsync();

        return new SubscriptionActionResult(
            true,
            enabled ? "Đã bật tự động gia hạn gói Pro hàng tháng." : "Đã tắt tự động gia hạn gói Pro.");
    }

    private async Task<ViTaiKhoan> LayHoacTaoViAsync(long userId)
    {
        var vi = await db.ViTaiKhoans.FirstOrDefaultAsync(v => v.MaNguoiDung == userId);
        if (vi != null) return vi;

        vi = new ViTaiKhoan
        {
            MaNguoiDung = userId,
            SoDuDiem = 0,
            TrangThai = "ACTIVE",
            NgayTao = DateTime.Now,
            NgayCapNhat = DateTime.Now
        };
        db.ViTaiKhoans.Add(vi);
        await db.SaveChangesAsync();
        return vi;
    }
}
