using System;

namespace NhaTot.Domain.Entities;

public partial class GoiDichVuNguoiDung
{
    public long MaGoiNguoiDung { get; set; }

    public long MaNguoiDung { get; set; }

    public string MaGoi { get; set; } = "FREE";

    public string TrangThai { get; set; } = "ACTIVE";

    public bool TuDongGiaHan { get; set; } = true;

    public decimal GiaVnd { get; set; }

    public DateTime NgayBatDau { get; set; }

    public DateTime? NgayHetHan { get; set; }

    public DateTime NgayTao { get; set; }

    public DateTime? NgayCapNhat { get; set; }

    public virtual NguoiDung? MaNguoiDungNavigation { get; set; }
}
