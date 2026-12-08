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
    public string OfferSourceFilter { get; set; } = "ALL";

    public int TotalBuyerDemandsCount { get; set; }
    public int TotalSellerOffersCount { get; set; }
    public int TotalMatchedDealsCount { get; set; }

    public List<SalerDealPairDto> DealPairs { get; set; } = new();
    public List<SalerBuyerDemandDto> BuyerDemands { get; set; } = new();
    public List<SalerSellerOfferDto> SellerOffers { get; set; } = new();
    public Dictionary<string, int> LeadMatchCountByKey { get; set; } = new(StringComparer.Ordinal);

    public PaginationViewModel Pagination { get; set; } = new(1, 15, 0);
}
