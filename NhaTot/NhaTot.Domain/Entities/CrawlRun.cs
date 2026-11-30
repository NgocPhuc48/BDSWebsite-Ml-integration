using System;
using System.Collections.Generic;

namespace NhaTot.Domain.Entities;

public partial class CrawlRun
{
    public long Id { get; set; }

    public int? SourceId { get; set; }

    public string TriggerType { get; set; } = "SCHEDULED";

    public string Status { get; set; } = "RUNNING";

    public string? StopReason { get; set; }

    public int DiscoveredCount { get; set; }

    public int InsertedCount { get; set; }

    public int UpdatedCount { get; set; }

    public int DuplicateCount { get; set; }

    public int ErrorCount { get; set; }

    public int UserSharedCount { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime? CompletedAtUtc { get; set; }

    public virtual NguonDuLieu? SourceNavigation { get; set; }

    public virtual ICollection<CrawlJob> CrawlJobs { get; set; } = new List<CrawlJob>();

    public virtual ICollection<DuLieuThuThap> DuLieuThuThaps { get; set; } = new List<DuLieuThuThap>();
}
