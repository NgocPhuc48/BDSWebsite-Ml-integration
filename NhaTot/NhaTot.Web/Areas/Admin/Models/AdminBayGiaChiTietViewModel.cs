using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Areas.Admin.Models;

public class AdminBayGiaChiTietViewModel
{
    public AdminMucTieuItemDto MucTieu { get; set; } = new();
    public List<string> DanhSachMoTaTieuChi { get; set; } = new();
    public MultiSourceCrawlReport? CrawlReport { get; set; }
    public List<KetQuaKhopItemDto> TinDangTuongDong { get; set; } = new();
    public List<KetQuaKhopItemDto> TinNguonNgoaiTuongDong { get; set; } = new();
    public List<DuLieuThuThap> DuLieuMoiThuThap { get; set; } = new();
    public int NguongTuongDongPhanTram { get; set; } = 80;
}
