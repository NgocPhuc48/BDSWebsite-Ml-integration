using System;
using System.Collections.Generic;

namespace NhaTot.Domain.Entities;

public partial class NguonDuLieu
{
    public int MaNguon { get; set; }

    public string? TenNguon { get; set; }

    public string? DiaChiWebsite { get; set; }

    public string? PhamViSuDung { get; set; }

    public string? GhiChuGiayPhep { get; set; }

    public string? TrangThai { get; set; }

    public string? AllowedDomains { get; set; }

    public string? SourceType { get; set; }

    public string? ParserConfigJson { get; set; }

    public int MinRequestIntervalSeconds { get; set; } = 5;

    public DateTime? LastCrawledAtUtc { get; set; }

    public string? LastError { get; set; }

    public virtual ICollection<CrawlRun> CrawlRuns { get; set; } = new List<CrawlRun>();

    public virtual ICollection<DuLieuThuThap> DuLieuThuThaps { get; set; } = new List<DuLieuThuThap>();
}
