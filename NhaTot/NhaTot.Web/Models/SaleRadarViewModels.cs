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

    public long? FilterChannelId { get; set; }
    public string FilterStatus { get; set; } = "ALL";
    public bool OnlyWithPhone { get; set; }
    public PaginationViewModel Pagination { get; set; } = new(1, 15, 0);
}
