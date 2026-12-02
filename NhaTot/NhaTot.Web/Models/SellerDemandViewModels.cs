using System;
using System.Collections.Generic;

namespace NhaTot.Web.Models
{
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
        public bool ChiCoLink { get; set; }
        public int TongNhuCau { get; set; }
        public int TongCoLink { get; set; }
        public PaginationViewModel Pagination { get; set; } = new(1, 8, 0);
        public List<SellerDemandLeadItemDto> Leads { get; set; } = new();
    }

    public sealed class SellerDemandLeadItemDto
    {
        public long MaLead { get; set; }
        public long? MatchResultId { get; set; }
        public string TenKhachHangHienThi { get; set; } = string.Empty;
        public string? SoDienThoaiHienThi { get; set; }
        public bool AllowContactShare { get; set; }
        public string? NguonHienThi { get; set; }
        public string? UrlNguon { get; set; }
        public string? NoiDungNhuCau { get; set; }
        public string? NganSachHienThi { get; set; }
        public string? DienTichHienThi { get; set; }
        public string? LyDoKhop { get; set; }
        public double DoPhuHopPhanTram { get; set; }
        public DateTime? NgayTao { get; set; }
    }
}
