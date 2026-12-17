using System;

namespace NhaTot.Domain.Entities;

public class SaleDealReferral
{
    public long Id { get; set; }

    public string DealCode { get; set; } = string.Empty;

    public long BrokerUserId { get; set; }

    public string PairDedupeKey { get; set; } = string.Empty;

    public decimal UnlockFeePoints { get; set; }

    public long? WalletTransactionId { get; set; }

    // Buyer side snapshot
    public string DemandKey { get; set; } = string.Empty;

    public long? LeadId { get; set; }

    public long? DemandSourceDataId { get; set; }

    public string BuyerName { get; set; } = string.Empty;

    public string? BuyerPhone { get; set; }

    public string? BuyerBudgetDisplay { get; set; }

    public string? BuyerNeedSummary { get; set; }

    public string? CompetitorChannelName { get; set; }

    public string? CompetitorPostTitle { get; set; }

    // Seller side snapshot
    public string OfferKey { get; set; } = string.Empty;

    public long? ListingId { get; set; }

    public long? OfferSourceDataId { get; set; }

    public string OfferTitle { get; set; } = string.Empty;

    public string? PropertyType { get; set; }

    public string TransactionType { get; set; } = "BAN";

    public string? Ward { get; set; }

    public string? District { get; set; }

    public string? Province { get; set; }

    public decimal? AreaM2 { get; set; }

    public decimal? AskingPriceVnd { get; set; }

    public string? AskingPriceDisplay { get; set; }

    public double? AiDiffPercent { get; set; }

    public string? SellerName { get; set; }

    public string? SellerPhone { get; set; }

    public string? OriginalOfferUrl { get; set; }

    // Dual-pitch & Anti-bypass confirmation proof
    public decimal CommissionPercent { get; set; } = 2.00m;

    public string? BuyerPitchText { get; set; }

    public string? SellerPitchText { get; set; }

    public DateTime? SellerConfirmedAtUtc { get; set; }

    public string? SellerConfirmedPhoneLast4 { get; set; }

    public string? SellerConfirmedIp { get; set; }

    public string? SellerCommitmentNote { get; set; }

    public DateTime? BuyerConfirmedAtUtc { get; set; }

    public string? BuyerConfirmedPhoneLast4 { get; set; }

    public string? BuyerConfirmedIp { get; set; }

    public DateTime? ScheduledViewingAtUtc { get; set; }

    public string? BuyerConfirmNote { get; set; }

    public string Status { get; set; } = "UNLOCKED";

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public virtual NguoiDung? BrokerUserNavigation { get; set; }
}
