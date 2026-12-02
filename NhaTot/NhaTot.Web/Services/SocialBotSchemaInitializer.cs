using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public static class SocialBotSchemaInitializer
{
    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();

        // Tự động tạo toàn bộ bảng trên MySQL nếu database mới tạo còn trống (ví dụ trên GitHub Codespaces)
        await db.Database.EnsureCreatedAsync();

        await db.Database.OpenConnectionAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        async Task ExecuteAsync(string sql)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        await ExecuteAsync("CREATE TABLE IF NOT EXISTS SocialBotSchemaVersions (Version varchar(20) NOT NULL PRIMARY KEY, AppliedUtc datetime NOT NULL DEFAULT CURRENT_TIMESTAMP)");

        await ExecuteAsync(@"
            CREATE TABLE IF NOT EXISTS LichCaoDuLieu (
                Id int NOT NULL PRIMARY KEY,
                Enabled boolean NOT NULL DEFAULT FALSE,
                IntervalMinutes int NOT NULL DEFAULT 60,
                PostsPerSource int NOT NULL DEFAULT 10,
                LookbackDays int NOT NULL DEFAULT 1,
                NextRunUtc datetime NULL,
                LastStartedUtc datetime NULL,
                ActiveRunId varchar(100) NULL,
                SourcesJson longtext NULL,
                Status varchar(30) NOT NULL DEFAULT 'IDLE',
                LastMessage varchar(1000) NULL,
                EncryptedApifyToken longtext NULL
            ) ENGINE=InnoDB");

        await ExecuteAsync("INSERT IGNORE INTO LichCaoDuLieu(Id, Enabled, IntervalMinutes, PostsPerSource, LookbackDays, Status) VALUES(1, FALSE, 60, 10, 1, 'IDLE')");

        async Task EnsureColumnAsync(string columnName, string definition)
        {
            await using var check = db.Database.GetDbConnection().CreateCommand();
            check.Transaction = transaction.GetDbTransaction();
            check.CommandText = "SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'DuLieuThuThap' AND COLUMN_NAME = @columnName";
            var parameter = check.CreateParameter();
            parameter.ParameterName = "@columnName";
            parameter.Value = columnName;
            check.Parameters.Add(parameter);
            var exists = Convert.ToInt32(await check.ExecuteScalarAsync()) > 0;
            if (!exists) await ExecuteAsync($"ALTER TABLE DuLieuThuThap ADD COLUMN {columnName} {definition}");
        }

        await EnsureColumnAsync("NoiDungGoc", "longtext NULL");
        await EnsureColumnAsync("DuLieuGocJson", "longtext NULL");
        await EnsureColumnAsync("MaLoaiBdsDaDuyet", "int NULL");
        await EnsureColumnAsync("MaPhuongXaDaDuyet", "int NULL");
        await EnsureColumnAsync("LoaiGiaoDichDaDuyet", "varchar(30) NULL");
        await EnsureColumnAsync("LoaiNoiDungDaDuyet", "varchar(30) NULL");
        await EnsureColumnAsync("GiaRaoVND", "decimal(18, 2) NULL");
        await EnsureColumnAsync("GiaMinVND", "decimal(18, 2) NULL");
        await EnsureColumnAsync("GiaMaxVND", "decimal(18, 2) NULL");

        // Đảm bảo loại trừ lẫn nhau: nếu GiaMinVND == GiaMaxVND thì chuyển sang GiaRaoVND và để trống khoảng giá;
        // nếu có GiaRaoVND cụ thể thì để trống GiaMinVND/GiaMaxVND.
        await ExecuteAsync("UPDATE DuLieuThuThap SET GiaRaoVND = GiaMinVND, GiaMinVND = NULL, GiaMaxVND = NULL WHERE GiaMinVND IS NOT NULL AND GiaMaxVND IS NOT NULL AND GiaMinVND = GiaMaxVND");
        await ExecuteAsync("UPDATE DuLieuThuThap SET GiaMinVND = NULL, GiaMaxVND = NULL WHERE GiaRaoVND IS NOT NULL AND GiaMinVND IS NOT NULL");

        await transaction.CommitAsync();

        await EnsurePropertyTypesAsync(db);
        await EnsureSeedDataForFreshDatabaseAsync(db);
        await BackfillPriceRangesAsync(db);
    }

    private static async Task EnsureSeedDataForFreshDatabaseAsync(NhaTotDbContext db)
    {
        if (!await db.TinhThanhs.AnyAsync())
        {
            var ngheAn = new TinhThanh { TenTinh = "Nghệ An", MaHanhChinh = "NA", TrangThai = true };
            var haTinh = new TinhThanh { TenTinh = "Hà Tĩnh", MaHanhChinh = "HT", TrangThai = true };
            db.TinhThanhs.AddRange(ngheAn, haTinh);
            await db.SaveChangesAsync();

            var tpVinh = new QuanHuyen { MaTinh = ngheAn.MaTinh, TenQuanHuyen = "Thành phố Vinh", MaHanhChinh = "VINH", TrangThai = true };
            var tpHaTinh = new QuanHuyen { MaTinh = haTinh.MaTinh, TenQuanHuyen = "Thành phố Hà Tĩnh", MaHanhChinh = "HATINH", TrangThai = true };
            db.QuanHuyens.AddRange(tpVinh, tpHaTinh);
            await db.SaveChangesAsync();

            db.PhuongXas.AddRange(
                new PhuongXa { MaQuanHuyen = tpVinh.MaQuanHuyen, TenPhuongXa = "Phường Trường Vinh", MaHanhChinh = "NA-1", TrangThai = true },
                new PhuongXa { MaQuanHuyen = tpVinh.MaQuanHuyen, TenPhuongXa = "Phường Thành Vinh", MaHanhChinh = "NA-2", TrangThai = true },
                new PhuongXa { MaQuanHuyen = tpVinh.MaQuanHuyen, TenPhuongXa = "Phường Vinh Hưng", MaHanhChinh = "NA-3", TrangThai = true },
                new PhuongXa { MaQuanHuyen = tpVinh.MaQuanHuyen, TenPhuongXa = "Phường Vinh Phú", MaHanhChinh = "NA-4", TrangThai = true },
                new PhuongXa { MaQuanHuyen = tpHaTinh.MaQuanHuyen, TenPhuongXa = "Phường Thành Sen", MaHanhChinh = "HT-131", TrangThai = true },
                new PhuongXa { MaQuanHuyen = tpHaTinh.MaQuanHuyen, TenPhuongXa = "Phường Trần Phú", MaHanhChinh = "HT-132", TrangThai = true }
            );
            await db.SaveChangesAsync();
        }

        if (!await db.NguoiDungs.AnyAsync())
        {
            var hasher = new PasswordHasher<string>();
            var admin = new NguoiDung
            {
                HoTen = "Quản Trị Viên",
                Email = "admin@nhatot.vn",
                SoDienThoai = "0988888888",
                HashMatKhau = hasher.HashPassword("admin@nhatot.vn", "123456"),
                VaiTro = 4,
                TrangThai = "ACTIVE",
                NgayTao = DateTime.Now,
                NgayCapNhat = DateTime.Now
            };
            db.NguoiDungs.Add(admin);
            await db.SaveChangesAsync();

            db.ViTaiKhoans.Add(new ViTaiKhoan
            {
                MaNguoiDung = admin.MaNguoiDung,
                SoDuDiem = 999999m,
                TrangThai = "ACTIVE",
                NgayTao = DateTime.Now,
                NgayCapNhat = DateTime.Now
            });
            await db.SaveChangesAsync();
        }
    }

    private static async Task BackfillPriceRangesAsync(NhaTotDbContext db)
    {
        var provinces = await db.TinhThanhs.AsNoTracking().Where(x => x.TenTinh != null).Select(x => x.TenTinh!).ToListAsync();
        var wards = await db.PhuongXas.AsNoTracking().Where(x => x.TenPhuongXa != null)
            .Select(x => new WardCandidate(x.TenPhuongXa!, x.MaQuanHuyenNavigation == null || x.MaQuanHuyenNavigation.MaTinhNavigation == null
                ? null : x.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh)).ToListAsync();

        var candidates = await db.DuLieuThuThaps
            .Where(x => x.TrangThaiXuLy != "APPROVED" && x.NoiDungGoc != null)
            .ToListAsync();

        var updated = false;
        foreach (var row in candidates)
        {
            var extracted = RealEstateTextExtractor.Extract(row.NoiDungGoc!, provinces, wards);
            if (extracted.ExactPrice.HasValue)
            {
                if (row.GiaRaoVnd != extracted.ExactPrice || row.GiaMinVnd != null || row.GiaMaxVnd != null)
                {
                    row.GiaRaoVnd = extracted.ExactPrice;
                    row.GiaMinVnd = null;
                    row.GiaMaxVnd = null;
                    updated = true;
                }
            }
            else if (extracted.PriceMin.HasValue && extracted.PriceMax.HasValue)
            {
                if (row.GiaRaoVnd != null || row.GiaMinVnd != extracted.PriceMin || row.GiaMaxVnd != extracted.PriceMax)
                {
                    row.GiaRaoVnd = null;
                    row.GiaMinVnd = extracted.PriceMin;
                    row.GiaMaxVnd = extracted.PriceMax;
                    updated = true;
                }
            }

            if (!row.DienTich.HasValue && extracted.Area.HasValue)
            {
                row.DienTich = extracted.Area;
                updated = true;
            }
            if (string.IsNullOrWhiteSpace(row.LoaiBdsnguon) && !string.IsNullOrWhiteSpace(extracted.Type))
            {
                row.LoaiBdsnguon = extracted.Type;
                updated = true;
            }
            if (string.IsNullOrWhiteSpace(row.TinhNguon) && !string.IsNullOrWhiteSpace(extracted.Province))
            {
                row.TinhNguon = extracted.Province;
                updated = true;
            }
            if (row.TrangThaiXuLy == "NEEDS_REVIEW"
                && (row.GiaRaoVnd.HasValue || (row.GiaMinVnd.HasValue && row.GiaMaxVnd.HasValue))
                && !string.IsNullOrWhiteSpace(row.LoaiBdsnguon)
                && !string.IsNullOrWhiteSpace(row.TinhNguon))
            {
                row.TrangThaiXuLy = "EXTRACTED";
                updated = true;
            }
        }
        if (updated)
            await db.SaveChangesAsync();
    }

    private static async Task EnsurePropertyTypesAsync(NhaTotDbContext db)
    {
        var existing = await db.LoaiBds.ToListAsync();
        var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Bán Căn hộ chung cư"] = "Căn hộ",
            ["Bán Đất nền"] = "Đất nền",
            ["Bán Nhà riêng / Biệt thự"] = "Nhà",
            ["Bán Nhà riêng"] = "Nhà",
            ["Cho thuê Nhà trọ / Căn hộ"] = "Cho thuê căn hộ"
        };

        var changed = false;
        foreach (var item in existing)
        {
            var currentName = (item.TenLoaiBds ?? "").Trim();
            if (renames.TryGetValue(currentName, out var targetName))
            {
                item.TenLoaiBds = targetName;
                item.TrangThai ??= true;
                changed = true;
            }
            else if (currentName.StartsWith("Bán ", StringComparison.OrdinalIgnoreCase))
            {
                item.TenLoaiBds = currentName[4..].Trim();
                changed = true;
            }
        }

        var requiredTypes = new (string Name, string Description)[]
        {
            ("Nhà", "Nhà ở riêng lẻ, nhà phố"),
            ("Căn hộ", "Căn hộ"),
            ("Chung cư", "Chung cư"),
            ("Đất nền", "Đất nền, đất thổ cư, đất dự án"),
            ("Biệt thự", "Biệt thự, liền kề")
        };

        foreach (var (name, desc) in requiredTypes)
        {
            var match = existing.FirstOrDefault(x => string.Equals((x.TenLoaiBds ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                var added = new LoaiBd { TenLoaiBds = name, MoTa = desc, TrangThai = true };
                db.LoaiBds.Add(added);
                existing.Add(added);
                changed = true;
            }
            else if (match.TrangThai != true)
            {
                match.TrangThai = true;
                changed = true;
            }
        }

        var rentalItems = existing
            .Where(x => (x.TenLoaiBds ?? "").Trim().StartsWith("Cho thuê", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var rentItem in rentalItems)
        {
            var id = rentItem.MaLoaiBds;
            var inUse = id > 0 && (
                await db.BatDongSans.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.LichSuDinhGias.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.MucTieuTheoDoiGias.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.NhuCauTimKiems.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.DuLieuThuThaps.AnyAsync(x => x.MaLoaiBdsDaDuyet == id));

            if (inUse)
            {
                if (rentItem.TrangThai != false)
                {
                    rentItem.TrangThai = false;
                    changed = true;
                }
            }
            else
            {
                db.LoaiBds.Remove(rentItem);
                changed = true;
            }
        }

        if (changed)
            await db.SaveChangesAsync();
    }
}
