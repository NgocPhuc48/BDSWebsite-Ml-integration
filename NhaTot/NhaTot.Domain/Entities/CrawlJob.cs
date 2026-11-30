using System;

namespace NhaTot.Domain.Entities;

public partial class CrawlJob
{
    public long Id { get; set; }

    public string CooldownKey { get; set; } = "";

    public int? ProvinceId { get; set; }

    public int? WardId { get; set; }

    public int? PropertyTypeId { get; set; }

    public string TransactionType { get; set; } = "BAN";

    public string Status { get; set; } = "PENDING";

    public long? TriggeredByUserId { get; set; }

    public long? TargetId { get; set; }

    public int SharedRequestCount { get; set; } = 1;

    public long? CrawlRunId { get; set; }

    public DateTime CooldownUntilUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? StartedAtUtc { get; set; }

    public DateTime? CompletedAtUtc { get; set; }

    public string? ErrorMessage { get; set; }

    public virtual TinhThanh? ProvinceNavigation { get; set; }

    public virtual PhuongXa? WardNavigation { get; set; }

    public virtual LoaiBd? PropertyTypeNavigation { get; set; }

    public virtual NguoiDung? TriggeredByUserNavigation { get; set; }

    public virtual MucTieuTheoDoiGia? TargetNavigation { get; set; }

    public virtual CrawlRun? CrawlRunNavigation { get; set; }
}
