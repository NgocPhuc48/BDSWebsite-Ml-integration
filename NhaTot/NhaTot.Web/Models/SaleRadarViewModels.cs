using NhaTot.Domain.Entities;
using NhaTot.Web.Services;

namespace NhaTot.Web.Models;

public sealed class SaleRadarIndexViewModel
{
    public UserPlanStatusDto PlanStatus { get; set; } = default!;
    public List<SaleWatchChannel> Channels { get; set; } = new();
    public List<SocialCommentLead> Leads { get; set; } = new();
    public List<SaleRadarScanLog> RecentLogs { get; set; } = new();
    public string? ExtensionApiKey { get; set; }

    public string ActiveTab { get; set; } = "deals";
    public long? FilterChannelId { get; set; }
    public string FilterStatus { get; set; } = "ALL";
    public bool OnlyWithPhone { get; set; }
    public string? SearchQuery { get; set; }
    public string ProvinceFilter { get; set; } = "ALL";
    public string OfferSourceFilter { get; set; } = "ALL";
    public bool ShowNoise { get; set; }
    public bool OnlyBargain { get; set; }
    public string SellerRoleFilter { get; set; } = "ALL";
    public bool HideDuplicates { get; set; } = true;
    public string CrawlMode { get; set; } = "offer";
    public long? ActiveScanLogId { get; set; }
    public SaleRadarScanLog? ActiveScanLog { get; set; }
    public string? ActiveScanCriteriaLabel { get; set; }
    public Dictionary<long, int> ChannelLeadCounts { get; set; } = new();

    public int TotalBuyerDemandsCount { get; set; }
    public int TotalSellerOffersCount { get; set; }
    public int TotalMatchedDealsCount { get; set; }
    public int HiddenBuyerNoiseCount { get; set; }
    public int HiddenOfferNoiseCount { get; set; }
    public int TotalHiddenNoiseCount => HiddenBuyerNoiseCount + HiddenOfferNoiseCount;

    public int BargainOffersCount { get; set; }
    public int OwnerOffersCount { get; set; }
    public int DuplicateOffersCount { get; set; }
    public int HotLeadsCount { get; set; }
    public int UpcomingViewingsCount { get; set; }
    public int OverdueFollowUpsCount { get; set; }
    public decimal TotalEstimatedCommissionVnd { get; set; }

    public List<SalerBuyerDemandDto> HotLeads { get; set; } = new();
    public List<SalerBuyerDemandDto> FollowUpReminders { get; set; } = new();

    public List<SalerDealPairDto> DealPairs { get; set; } = new();
    public List<SalerBuyerDemandDto> BuyerDemands { get; set; } = new();
    public List<SalerSellerOfferDto> SellerOffers { get; set; } = new();
    public Dictionary<string, int> LeadMatchCountByKey { get; set; } = new(StringComparer.Ordinal);

    public decimal MatchUnlockFeePoints { get; set; } = SaleDealUnlockService.DefaultMatchUnlockFeePoints;
    public decimal WalletBalancePoints { get; set; }
    public int UnlockedDealsCount { get; set; }
    public List<SaleDealReferral> UnlockedDeals { get; set; } = new();

    public PaginationViewModel Pagination { get; set; } = new(1, 15, 0);
}
