using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace NhaTot.Web.Models
{
    public class TaoMucTieuBayGiaViewModel
    {
        public bool EmailNotificationsEnabled { get; set; }
        public int? MaTinh { get; set; }

        public int? MaQuanHuyen { get; set; }

        public int? MaPhuongXa { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn loại bất động sản.")]
        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn loại bất động sản.")]
        public int MaLoaiBds { get; set; }

        public string LoaiGiaoDich { get; set; } = "BAN"; // BAN hoặc CHO_THUE

        // --- Thuộc tính chung cho cả Đất và Nhà ---
        [Range(typeof(decimal), "0", "100000000", ParseLimitsInInvariantCulture = true, ErrorMessage = "Diện tích tối thiểu không được âm.")]
        public decimal? DienTichMin { get; set; } // Diện tích tối thiểu (m²)
        public string? Huong { get; set; } // Đông, Tây, Nam, Bắc, Đông Nam...
        public string? PhapLy { get; set; } // Sổ đỏ/Sổ hồng, Hợp đồng mua bán...

        // --- Thuộc tính riêng của ĐẤT (ChiTietDat) ---
        public string? LoaiDat { get; set; } // Đất thổ cư, Đất nền dự án...
        public decimal? MatTienMinM { get; set; } // Mặt tiền tối thiểu (m)
        public decimal? ChieuSauMinM { get; set; } // Chiều sâu tối thiểu (m)
        public string? LoaiDuong { get; set; } // Nhựa, Bê tông, Đất...
        public decimal? DoRongDuongMinM { get; set; } // Độ rộng đường tối thiểu (m)
        public string? HinhDangDat { get; set; } // Vuông vắn, Nở hậu...

        // --- Thuộc tính riêng của NHÀ / CĂN HỘ (ChiTietNha) ---
        public int? SoTangMin { get; set; } // Số tầng tối thiểu
        public int? SoPhongNgu { get; set; } // Số phòng ngủ tối thiểu
        public int? SoWcMin { get; set; } // Số WC tối thiểu
        public int? NamXayDungMin { get; set; } // Năm xây dựng (từ năm)
        public string? TinhTrangNha { get; set; } // Nhà mới, Đã qua sử dụng...
        public string? NoiThat { get; set; } // Đầy đủ, Cơ bản, Nhà trống

        // --- Khoảng giá ---
        public decimal? NganSachMinVnd { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập giá tối đa mong muốn.")]
        [Range(typeof(decimal), "1", "9999999999999999.99", ParseLimitsInInvariantCulture = true, ErrorMessage = "Giá mong muốn phải lớn hơn 0 và nằm trong giới hạn lưu trữ.")]
        public decimal NganSachMaxVnd { get; set; }

        public string? GhiChuTieuChi { get; set; }

        // --- Tùy chọn nguồn quét & link nhóm/trang Facebook cụ thể ---
        public List<string>? SelectedSources { get; set; }
        public string? CustomFacebookUrls { get; set; }
    }

    public class TieuChiBayGiaDetailDto
    {
        public decimal? DienTichMin { get; set; }
        public string? Huong { get; set; }
        public string? PhapLy { get; set; }

        // Đất
        public string? LoaiDat { get; set; }
        public decimal? MatTienMinM { get; set; }
        public decimal? ChieuSauMinM { get; set; }
        public string? LoaiDuong { get; set; }
        public decimal? DoRongDuongMinM { get; set; }
        public string? HinhDangDat { get; set; }

        // Nhà
        public int? SoTangMin { get; set; }
        public int? SoPhongNgu { get; set; }
        public int? SoWcMin { get; set; }
        public int? NamXayDungMin { get; set; }
        public string? TinhTrangNha { get; set; }
        public string? NoiThat { get; set; }

        public string? GhiChu { get; set; }
        public List<string>? SelectedSources { get; set; }
        public string? CustomFacebookUrls { get; set; }
    }

    public class KetQuaKhopItemDto
    {
        public string NguonTin { get; set; } = string.Empty; // "TinDang" hoặc "LeadMXH"
        public long Id { get; set; }
        public string LoaiGiaoDich { get; set; } = "BAN";
        public string TieuDe { get; set; } = string.Empty;
        public decimal? GiaRaoVnd { get; set; }
        public string GiaHienThi { get; set; } = string.Empty;
        public string? TenKhuVuc { get; set; }
        public string? TenLoaiBds { get; set; }
        public decimal? DienTich { get; set; }
        public string? Huong { get; set; }
        public int? SoPhongNgu { get; set; }
        public decimal? MatTienM { get; set; }
        public string? HinhAnh { get; set; }
        public string? SoDienThoai { get; set; }
        public string? TenLienHe { get; set; }
        public string? UrlTinGoc { get; set; } // Link chi tiết bài đăng hoặc Link Profile/Group FB
        public bool CoLinkMxh { get; set; }
        public DateTime? NgayDang { get; set; }
        public DateTime? SourceReceivedAtUtc { get; set; }
        public DateTime? ApprovedAtUtc { get; set; }
        public double? DoTuongDongPhanTram { get; set; }
        public List<string> LyDoTuongDong { get; set; } = new List<string>();
        public bool IsNoise { get; set; }
        public string ContentLabel { get; set; } = "OFFER";
        public string? NoiseReason { get; set; }
    }

    public class MucTieuTheoDoiChiTietDto
    {
        public long MaMucTieu { get; set; }
        public string? TenTinh { get; set; }
        public string? TenQuanHuyen { get; set; }
        public string? TenPhuongXa { get; set; }
        public string? TenLoaiBds { get; set; }
        public string? LoaiGiaoDich { get; set; }
        public decimal? NganSachMinVnd { get; set; }
        public decimal? NganSachMaxVnd { get; set; }
        public int? SoPhongNgu { get; set; }
        public decimal? PhiDaTruDiem { get; set; }
        public string? TrangThai { get; set; }
        public bool EmailNotificationsEnabled { get; set; }
        public bool HasActiveCrawlJob { get; set; }
        public DateTime? NgayTao { get; set; }
        public DateTime? NgayHetHan { get; set; }
        public bool DaHetHan { get; set; }
        public string? ThongBaoHoanTien { get; set; }

        // Tiêu chí chi tiết kèm theo
        public TieuChiBayGiaDetailDto? TieuChiChiTiet { get; set; }
        public List<string> DanhSachMoTaTieuChi { get; set; } = new List<string>();

        public List<KetQuaKhopItemDto> DanhSachKhop { get; set; } = new List<KetQuaKhopItemDto>();
        public List<KetQuaKhopItemDto> GoiYTuongDong { get; set; } = new();
    }

    public class BayGiaIndexViewModel
    {
        public decimal SoDuViHienTai { get; set; }
        public TaoMucTieuBayGiaViewModel FormTao { get; set; } = new TaoMucTieuBayGiaViewModel();
        public List<MucTieuTheoDoiChiTietDto> DanhSachMucTieu { get; set; } = new List<MucTieuTheoDoiChiTietDto>();
        public long? MucTieuDangXemId { get; set; }
    }

    public class BayGiaChiTietViewModel
    {
        public MucTieuTheoDoiChiTietDto MucTieu { get; set; } = new();
        public List<KetQuaKhopItemDto> TinDangTuongDong { get; set; } = new();
        public List<KetQuaKhopItemDto> TinFacebookTuongDong { get; set; } = new();
        public double NguongTuongDongPhanTram { get; set; } = 80.0;
        public decimal SoDuViHienTai { get; set; }
        public string ActiveTab { get; set; } = "tindang";
        public bool ChiCoLink { get; set; }
        public bool ShowNoise { get; set; }
        public int TongTinDang { get; set; }
        public int TongTinMxh { get; set; }
        public int TongTinNhieu { get; set; }
        public int TongTinMxhCoLink { get; set; }
        public PaginationViewModel TinDangPagination { get; set; } = new(1, 9, 0);
        public PaginationViewModel TinMxhPagination { get; set; } = new(1, 9, 0);
    }
}
