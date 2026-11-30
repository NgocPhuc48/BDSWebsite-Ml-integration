using System;
using System.Collections.Generic;

namespace NhaTot.Domain.Entities;

public partial class LeadKhachHangNhuCau
{
    public long MaLead { get; set; }

    public long? MaDuLieu { get; set; }

    public string? TenKhachHang { get; set; }

    public string? SoDienThoai { get; set; }

    public string? LinkProfileMxh { get; set; }

    public string? NoiDungNhuCau { get; set; }

    public string? NguonMxh { get; set; }

    public int? MaPhuongXa { get; set; }

    public string? LoaiGiaoDich { get; set; }

    public DateTime? NgayQuet { get; set; }

    public int? MaLoaiBds { get; set; }

    public int? MaTinh { get; set; }

    public int? MaQuanHuyen { get; set; }

    public decimal? NganSachMinVnd { get; set; }

    public decimal? NganSachMaxVnd { get; set; }

    public decimal? DienTichMin { get; set; }

    public decimal? DienTichMax { get; set; }

    public bool AllowContactShare { get; set; } = false;

    public string ApprovalStatus { get; set; } = "PENDING";

    public long? CreatedByUserId { get; set; }

    public virtual NguoiDung? CreatedByUserNavigation { get; set; }

    public virtual DuLieuThuThap? MaDuLieuNavigation { get; set; }

    public virtual LoaiBd? MaLoaiBdsNavigation { get; set; }

    public virtual PhuongXa? MaPhuongXaNavigation { get; set; }

    public virtual QuanHuyen? MaQuanHuyenNavigation { get; set; }

    public virtual TinhThanh? MaTinhNavigation { get; set; }
}
