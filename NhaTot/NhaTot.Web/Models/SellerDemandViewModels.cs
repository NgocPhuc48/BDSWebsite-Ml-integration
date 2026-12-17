using System;
using System.Collections.Generic;

namespace NhaTot.Web.Models
{
    public sealed class SellerManualScanSummaryDto
    {
        public string Keyword { get; set; } = string.Empty;
        public string SourcesLabel { get; set; } = string.Empty;
        public int RawPostsRead { get; set; }
        public int BuyerCandidatesFound { get; set; }
        public int NewLeadsInserted { get; set; }
        public int DuplicateSkipped { get; set; }
        public int NoiseFiltered { get; set; }
        public string? Note { get; set; }
        public DateTime ScannedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class SellerDemandListViewModel
    {
        public long MaTin { get; set; }
        public string TieuDeTin { get; set; } = string.Empty;
        public string LoaiGiaoDich { get; set; } = "BAN";
        public decimal? GiaRaoVnd { get; set; }
        public string? TenLoaiBds { get; set; }
        public string? TenKhuVuc { get; set; }
        public string? TrangThaiTin { get; set; }
        public bool ReceiveDemandNotifications { get; set; }
        public DateTime? ClosedAtUtc { get; set; }

        // Trạng thái cổng trả phí mở khóa (Pay-per-Listing + Miễn phí Gói Pro / Admin)
        public bool IsUnlocked { get; set; }
        public DateTime? UnlockedAtUtc { get; set; }
        public bool IsProFreeUnlock { get; set; }
        public bool CanUnlockListing { get; set; }
        public string? UnlockBlockReason { get; set; }
        public decimal UnlockFeePoints { get; set; } = 30_000m;
        public decimal WalletBalancePoints { get; set; }
        public bool HasSufficientBalance => IsProFreeUnlock || WalletBalancePoints >= UnlockFeePoints;

        // Trạm tự bấm quét MXH thật (On-Demand Manual Crawl)
        public int ScansUsedToday { get; set; }
        public int DailyScanLimit { get; set; } = 5;
        public int RemainingScansToday => Math.Max(0, DailyScanLimit - ScansUsedToday);
        public DateTime? LastScannedAtUtc { get; set; }
        public string SuggestedKeyword { get; set; } = string.Empty;
        public string ActiveKeyword { get; set; } = string.Empty;
        public string ActiveCustomFacebookUrls { get; set; } = string.Empty;
        public string[] ActiveSources { get; set; } = ["FACEBOOK"];
        public SellerManualScanSummaryDto? LastScanSummary { get; set; }

        // Bộ lọc & thống kê nhanh
        public bool ChiCoLink { get; set; }
        public bool OnlyContactable { get; set; }
        public bool ShowNoise { get; set; }
        public int SelectedTier { get; set; }
        public int TongNhuCau { get; set; }
        public int TongBaiNhieu { get; set; }
        public int TongCoLink { get; set; }
        public int TongCoLienHe { get; set; }
        public int TongTang1 { get; set; }
        public int TongTang2 { get; set; }
        public int TongTang3 { get; set; }

        public PaginationViewModel Pagination { get; set; } = new(1, 8, 0);
        public List<SellerDemandLeadItemDto> PreviewLeads { get; set; } = new();
        public List<SellerDemandLeadItemDto> Leads { get; set; } = new();
    }

    public sealed class SellerDemandLeadItemDto
    {
        public string DemandKey { get; set; } = string.Empty;
        public string SourceKind { get; set; } = "SOCIAL_POST";
        public long MaLead { get; set; }
        public long? MatchResultId { get; set; }
        public string TenKhachHangHienThi { get; set; } = string.Empty;
        public string? SoDienThoaiHienThi { get; set; }
        public bool AllowContactShare { get; set; }
        public bool IsLockedPreview { get; set; }
        public string? NguonHienThi { get; set; }
        public string? UrlNguon { get; set; }
        public string? ZaloUrl { get; set; }
        public string? FacebookProfileUrl { get; set; }
        public string? NoiDungNhuCau { get; set; }
        public string? NganSachHienThi { get; set; }
        public string? DienTichHienThi { get; set; }
        public string? KhuVucHienThi { get; set; }
        public int LocationTier { get; set; } = 3;
        public string LocationTierLabel { get; set; } = "Cùng tỉnh";
        public string? LyDoKhop { get; set; }
        public double DoPhuHopPhanTram { get; set; }
        public DateTime? NgayTao { get; set; }
        public long? BayGiaTargetId { get; set; }
        public bool CanSendPlatformInvite { get; set; }
        public bool AlreadyInvited { get; set; }
        public string? OutreachMessage { get; set; }
        public bool IsNoise { get; set; }
        public string ContentLabel { get; set; } = "DEMAND";
        public string? NoiseReason { get; set; }
    }
}
