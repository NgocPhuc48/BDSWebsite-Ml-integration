using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public sealed record SaleDealUnlockResult(
    bool Success,
    bool AlreadyUnlocked,
    decimal FeeCharged,
    decimal CurrentBalance,
    SaleDealReferral? Referral,
    SalerDualPitchDto? DualPitch,
    string? ErrorCode = null,
    string? Message = null);

public sealed class SaleDealUnlockService(NhaTotDbContext db)
{
    public const string ConfigKeyMatchUnlockFee = "MATCH_UNLOCK_FEE_POINTS";
    public const decimal DefaultMatchUnlockFeePoints = 20_000m;
    public const string WalletTransactionTypeUnlockMatch = "MO_KHOA_KEO_MATCH";

    public async Task<decimal> GetMatchUnlockFeePointsAsync(CancellationToken ct = default)
    {
        var cfg = await db.CauHinhHeThongs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Khoa == ConfigKeyMatchUnlockFee, ct);

        if (cfg != null
            && !string.IsNullOrWhiteSpace(cfg.GiaTri)
            && decimal.TryParse(cfg.GiaTri.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            && parsed >= 0m
            && parsed <= 10_000_000m)
        {
            return Math.Round(parsed, 0);
        }

        return DefaultMatchUnlockFeePoints;
    }

    public async Task<decimal> SetMatchUnlockFeePointsAsync(decimal feePoints, CancellationToken ct = default)
    {
        var clamped = Math.Clamp(Math.Round(feePoints, 0), 0m, 10_000_000m);
        var cfg = await db.CauHinhHeThongs
            .FirstOrDefaultAsync(c => c.Khoa == ConfigKeyMatchUnlockFee, ct);

        if (cfg == null)
        {
            db.CauHinhHeThongs.Add(new CauHinhHeThong
            {
                Khoa = ConfigKeyMatchUnlockFee,
                GiaTri = clamped.ToString(CultureInfo.InvariantCulture),
                MoTa = "Phí điểm mở khóa 1 cặp Kèo Match (Mua <-> Bán) trên Bàn việc Saler",
                NgayCapNhat = DateTime.Now
            });
        }
        else
        {
            cfg.GiaTri = clamped.ToString(CultureInfo.InvariantCulture);
            cfg.MoTa = "Phí điểm mở khóa 1 cặp Kèo Match (Mua <-> Bán) trên Bàn việc Saler";
            cfg.NgayCapNhat = DateTime.Now;
        }

        await db.SaveChangesAsync(ct);
        return clamped;
    }

    public async Task<decimal> GetUserWalletBalanceAsync(long userId, CancellationToken ct = default)
    {
        if (userId <= 0) return 0m;
        var vi = await db.ViTaiKhoans
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.MaNguoiDung == userId, ct);
        return vi?.SoDuDiem ?? 0m;
    }

    public async Task<SaleDealUnlockResult> UnlockMatchedDealAsync(
        long userId,
        bool isAdmin,
        SalerBuyerDemandDto buyer,
        SalerSellerOfferDto offer,
        int matchScore,
        IReadOnlyList<string>? matchReasons,
        CancellationToken ct = default)
    {
        var pairKey = SalerDealMatcher.BuildPairDedupeKey(buyer.DemandKey, offer.OfferKey);

        var existing = await db.SaleDealReferrals
            .FirstOrDefaultAsync(r => r.BrokerUserId == userId && r.PairDedupeKey == pairKey, ct);

        if (existing != null)
        {
            var refreshedPitch = SalerDealMatcher.BuildStructuredDualPitch(
                buyer, offer, matchScore, matchReasons, existing.DealCode);

            if (string.IsNullOrWhiteSpace(existing.BuyerPitchText)
                || string.IsNullOrWhiteSpace(existing.SellerPitchText))
            {
                existing.BuyerPitchText = Truncate(refreshedPitch.BuyerPitch, 2500);
                existing.SellerPitchText = Truncate(refreshedPitch.SellerPitch, 2500);
                existing.UpdatedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }

            var currentBal = await GetUserWalletBalanceAsync(userId, ct);
            return new SaleDealUnlockResult(
                Success: true,
                AlreadyUnlocked: true,
                FeeCharged: 0m,
                CurrentBalance: currentBal,
                Referral: existing,
                DualPitch: refreshedPitch,
                Message: $"Kèo {existing.DealCode} đã được mở khóa trước đó (không trừ thêm điểm).");
        }

        var fee = isAdmin ? 0m : await GetMatchUnlockFeePointsAsync(ct);
        var useTransaction = db.Database.IsRelational();
        await using var txScope = useTransaction ? await db.Database.BeginTransactionAsync(ct) : null;

        var vi = await db.ViTaiKhoans.FirstOrDefaultAsync(v => v.MaNguoiDung == userId, ct);
        var balanceBefore = vi?.SoDuDiem ?? 0m;

        if (fee > 0m)
        {
            if (vi == null || balanceBefore < fee)
            {
                return new SaleDealUnlockResult(
                    Success: false,
                    AlreadyUnlocked: false,
                    FeeCharged: 0m,
                    CurrentBalance: balanceBefore,
                    Referral: null,
                    DualPitch: null,
                    ErrorCode: "INSUFFICIENT_BALANCE",
                    Message: $"Số dư ví hiện có {balanceBefore:N0} điểm, cần {fee:N0} điểm để mở khóa cặp Kèo Match này. Vui lòng nạp thêm điểm tại Ví tài khoản.");
            }
        }

        var dealCode = await GenerateUniqueDealCodeAsync(ct);
        var dualPitch = SalerDealMatcher.BuildStructuredDualPitch(
            buyer, offer, matchScore, matchReasons, dealCode);

        long? walletTxId = null;
        var balanceAfter = balanceBefore;

        if (fee > 0m && vi != null)
        {
            balanceAfter = balanceBefore - fee;
            vi.SoDuDiem = balanceAfter;
            vi.NgayCapNhat = DateTime.Now;
            db.ViTaiKhoans.Update(vi);

            var history = new LichSuGiaoDich
            {
                MaVi = vi.MaVi,
                LoaiGiaoDich = WalletTransactionTypeUnlockMatch,
                SoDiem = fee,
                SoDuSauGiaoDich = balanceAfter,
                MoTa = Truncate($"Mở khóa Kèo Match {dealCode}: {buyer.BuyerName} ↔ {offer.Title}", 500),
                NgayTao = DateTime.Now
            };
            db.LichSuGiaoDiches.Add(history);
            await db.SaveChangesAsync(ct);
            walletTxId = history.MaGiaoDich;
        }

        var referral = new SaleDealReferral
        {
            DealCode = dealCode,
            BrokerUserId = userId,
            PairDedupeKey = Truncate(pairKey, 160),
            UnlockFeePoints = fee,
            WalletTransactionId = walletTxId,
            DemandKey = Truncate(buyer.DemandKey, 80),
            LeadId = buyer.LeadId,
            DemandSourceDataId = buyer.SourceDataId,
            BuyerName = Truncate(string.IsNullOrWhiteSpace(buyer.BuyerName) ? "Khách cần mua" : buyer.BuyerName, 200),
            BuyerPhone = string.IsNullOrWhiteSpace(buyer.BuyerPhone) ? null : Truncate(buyer.BuyerPhone, 30),
            BuyerBudgetDisplay = Truncate(buyer.BudgetDisplay, 150),
            BuyerNeedSummary = Truncate(buyer.SummaryText, 1000),
            CompetitorChannelName = string.IsNullOrWhiteSpace(buyer.ChannelName) ? null : Truncate(buyer.ChannelName, 200),
            CompetitorPostTitle = string.IsNullOrWhiteSpace(buyer.PostTitle) ? null : Truncate(buyer.PostTitle, 500),
            OfferKey = Truncate(offer.OfferKey, 80),
            ListingId = offer.ListingId,
            OfferSourceDataId = offer.SourceDataId,
            OfferTitle = Truncate(string.IsNullOrWhiteSpace(offer.Title) ? "Sản phẩm BĐS" : offer.Title, 500),
            PropertyType = string.IsNullOrWhiteSpace(offer.PropertyType) ? null : Truncate(offer.PropertyType, 100),
            TransactionType = Truncate(string.IsNullOrWhiteSpace(offer.TransactionType) ? "BAN" : offer.TransactionType, 20),
            Ward = string.IsNullOrWhiteSpace(offer.Ward) ? null : Truncate(offer.Ward, 150),
            District = string.IsNullOrWhiteSpace(offer.District) ? null : Truncate(offer.District, 150),
            Province = string.IsNullOrWhiteSpace(offer.Province) ? null : Truncate(offer.Province, 150),
            AreaM2 = offer.Area,
            AskingPriceVnd = offer.PriceVnd,
            AskingPriceDisplay = Truncate(offer.PriceDisplay, 150),
            AiDiffPercent = offer.AiDiffPercent,
            SellerName = string.IsNullOrWhiteSpace(offer.SellerName) ? null : Truncate(offer.SellerName, 200),
            SellerPhone = string.IsNullOrWhiteSpace(offer.SellerPhone) ? null : Truncate(offer.SellerPhone, 30),
            OriginalOfferUrl = string.IsNullOrWhiteSpace(offer.ListingUrl) ? null : Truncate(offer.ListingUrl, 1000),
            CommissionPercent = 0m,
            BuyerPitchText = Truncate(dualPitch.BuyerPitch, 2500),
            SellerPitchText = Truncate(dualPitch.SellerPitch, 2500),
            Status = "UNLOCKED",
            CreatedAtUtc = DateTime.UtcNow
        };

        db.SaleDealReferrals.Add(referral);
        await db.SaveChangesAsync(ct);

        if (txScope != null)
            await txScope.CommitAsync(ct);

        var successMsg = fee > 0m
            ? $"Đã mở khóa Kèo Match {dealCode} (-{fee:N0} điểm). Bạn đã có đầy đủ SĐT, Zalo, link bài gốc 2 đầu và lời chào mẫu."
            : $"Đã mở khóa Kèo Match {dealCode} (miễn phí Admin).";

        return new SaleDealUnlockResult(
            Success: true,
            AlreadyUnlocked: false,
            FeeCharged: fee,
            CurrentBalance: balanceAfter,
            Referral: referral,
            DualPitch: dualPitch,
            Message: successMsg);
    }

    private async Task<string> GenerateUniqueDealCodeAsync(CancellationToken ct)
    {
        var datePart = DateTime.UtcNow.AddHours(7).ToString("yyMMdd", CultureInfo.InvariantCulture);
        for (var i = 0; i < 10; i++)
        {
            var suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(2));
            var code = $"NT-{datePart}-{suffix}";
            var exists = await db.SaleDealReferrals.AsNoTracking().AnyAsync(r => r.DealCode == code, ct);
            if (!exists) return code;
        }

        return $"NT-{datePart}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(3))}";
    }

    private static string Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : (value.Length <= maxLength ? value : value[..maxLength]);
}
