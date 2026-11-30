using System;
using System.Collections.Generic;

namespace NhaTot.Domain.Entities;

public partial class MatchResult
{
    public long Id { get; set; }

    public string DedupeKey { get; set; } = "";

    public string RecipientType { get; set; } = "BUYER";

    public long RecipientUserId { get; set; }

    public long? TargetId { get; set; }

    public long? ListingId { get; set; }

    public long? SourceDataId { get; set; }

    public long? LeadId { get; set; }

    public decimal SimilarityScore { get; set; }

    public decimal? MatchedPriceVnd { get; set; }

    public string? MatchReasons { get; set; }

    public string TargetUrl { get; set; } = "";

    public string? SourceUrl { get; set; }

    public DateTime? SourceReceivedAtUtc { get; set; }

    public DateTime? ApprovedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public virtual NguoiDung RecipientUserNavigation { get; set; } = null!;

    public virtual MucTieuTheoDoiGia? TargetNavigation { get; set; }

    public virtual TinDang? ListingNavigation { get; set; }

    public virtual DuLieuThuThap? SourceDataNavigation { get; set; }

    public virtual LeadKhachHangNhuCau? LeadNavigation { get; set; }

    public virtual ICollection<EmailOutbox> EmailOutboxes { get; set; } = new List<EmailOutbox>();
}
