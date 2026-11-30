using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public sealed record PropertyTypeCatalogItem(int Id, string Name);

public sealed record WardCatalogItem(int Id, string Name, int? DistrictId, int? ProvinceId, string? ProvinceName);

public sealed record CrawlExtractionCatalog(
    List<string> Provinces,
    List<WardCandidate> Wards,
    List<WardCatalogItem> WardItems,
    List<PropertyTypeCatalogItem> PropertyTypes);

public sealed class CrawlExtractionService(NhaTotDbContext context)
{
    public async Task<(List<string> Provinces, List<WardCandidate> Wards)> LoadLocationsAsync(CancellationToken ct)
    {
        var provinces = await context.TinhThanhs.AsNoTracking().Where(x => x.TenTinh != null)
            .Select(x => x.TenTinh!).ToListAsync(ct);
        var wards = await context.PhuongXas.AsNoTracking().Where(x => x.TenPhuongXa != null && x.TrangThai != false)
            .Select(x => new WardCandidate(x.TenPhuongXa!, x.MaQuanHuyenNavigation == null || x.MaQuanHuyenNavigation.MaTinhNavigation == null
                ? null : x.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh)).ToListAsync(ct);
        return (provinces, wards);
    }

    public async Task<CrawlExtractionCatalog> LoadCatalogAsync(CancellationToken ct)
    {
        var provinces = await context.TinhThanhs.AsNoTracking().Where(x => x.TenTinh != null)
            .Select(x => x.TenTinh!).ToListAsync(ct);

        var wardItems = await context.PhuongXas.AsNoTracking()
            .Where(x => x.TenPhuongXa != null && x.TrangThai != false)
            .Select(x => new WardCatalogItem(
                x.MaPhuongXa,
                x.TenPhuongXa!,
                x.MaQuanHuyen,
                x.MaQuanHuyenNavigation != null ? x.MaQuanHuyenNavigation.MaTinh : null,
                x.MaQuanHuyenNavigation != null && x.MaQuanHuyenNavigation.MaTinhNavigation != null
                    ? x.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh
                    : null))
            .ToListAsync(ct);

        var wards = wardItems
            .Select(w => new WardCandidate(w.Name, w.ProvinceName))
            .ToList();

        var propertyTypes = await context.LoaiBds.AsNoTracking()
            .Where(x => x.TrangThai == true && x.TenLoaiBds != null)
            .Select(x => new PropertyTypeCatalogItem(x.MaLoaiBds, x.TenLoaiBds!))
            .ToListAsync(ct);

        return new CrawlExtractionCatalog(provinces, wards, wardItems, propertyTypes);
    }

    private static string StripPrefix(string normalized)
    {
        if (normalized.StartsWith("phuong ", StringComparison.Ordinal)) return normalized[7..].Trim();
        if (normalized.StartsWith("thi tran ", StringComparison.Ordinal)) return normalized[9..].Trim();
        if (normalized.StartsWith("xa ", StringComparison.Ordinal)) return normalized[3..].Trim();
        return normalized.Trim();
    }

    public static void Apply(DuLieuThuThap entity, List<string> provinces, List<WardCandidate> wards)
    {
        Apply(entity, new CrawlExtractionCatalog(provinces, wards, [], []));
    }

    public static void Apply(DuLieuThuThap entity, CrawlExtractionCatalog catalog)
    {
        var result = RealEstateTextExtractor.ExtractDetailed(entity.NoiDungGoc ?? "", catalog.Provinces, catalog.Wards);
        if (string.IsNullOrWhiteSpace(entity.GiaRaoVnd) && !entity.GiaMinVnd.HasValue && !entity.GiaMaxVnd.HasValue)
        {
            if (result.ExactPrice.HasValue)
            {
                entity.GiaRaoVnd = result.ExactPrice.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                entity.GiaMinVnd = null;
                entity.GiaMaxVnd = null;
            }
            else if (result.PriceMin.HasValue && result.PriceMax.HasValue)
            {
                entity.GiaRaoVnd = null;
                entity.GiaMinVnd = result.PriceMin;
                entity.GiaMaxVnd = result.PriceMax;
            }
        }

        entity.DienTich ??= result.Area;
        entity.LoaiBdsnguon ??= result.Type;
        entity.TinhNguon ??= result.Province;
        entity.PhuongXaNguon ??= result.Ward;
        entity.LoaiNoiDungDaDuyet ??= result.ContentType;
        entity.LoaiGiaoDichDaDuyet ??= result.TransactionType;

        if (!entity.MaLoaiBdsDaDuyet.HasValue && !string.IsNullOrWhiteSpace(entity.LoaiBdsnguon) && catalog.PropertyTypes.Count > 0)
        {
            var targetType = entity.LoaiBdsnguon.Trim() == "Đất" ? "Đất nền" : entity.LoaiBdsnguon.Trim();
            var targetNorm = RealEstateTextExtractor.Normalize(targetType);
            var matchedType = catalog.PropertyTypes.FirstOrDefault(t =>
                string.Equals(RealEstateTextExtractor.Normalize(t.Name), targetNorm, StringComparison.Ordinal));
            if (matchedType != null)
            {
                entity.MaLoaiBdsDaDuyet = matchedType.Id;
            }
        }

        if (!entity.MaPhuongXaDaDuyet.HasValue && !string.IsNullOrWhiteSpace(entity.PhuongXaNguon) && catalog.WardItems.Count > 0)
        {
            var wardBare = StripPrefix(RealEstateTextExtractor.Normalize(entity.PhuongXaNguon));
            var provNorm = string.IsNullOrWhiteSpace(entity.TinhNguon) ? null : RealEstateTextExtractor.Normalize(entity.TinhNguon);
            var candidates = catalog.WardItems
                .Where(w => provNorm == null || string.Equals(RealEstateTextExtractor.Normalize(w.ProvinceName ?? ""), provNorm, StringComparison.Ordinal))
                .Where(w => string.Equals(StripPrefix(RealEstateTextExtractor.Normalize(w.Name)), wardBare, StringComparison.Ordinal))
                .ToList();
            if (candidates.Count == 1)
            {
                entity.MaPhuongXaDaDuyet = candidates[0].Id;
            }
        }

        var effectiveContentType = entity.LoaiNoiDungDaDuyet ?? result.ContentType;
        var hasPrice = !string.IsNullOrWhiteSpace(entity.GiaRaoVnd) || (entity.GiaMinVnd.HasValue && entity.GiaMaxVnd.HasValue);
        var isDemand = string.Equals(effectiveContentType, "DEMAND", StringComparison.OrdinalIgnoreCase);
        var hasLocation = !string.IsNullOrWhiteSpace(entity.TinhNguon)
            && (isDemand || !string.IsNullOrWhiteSpace(entity.PhuongXaNguon) || entity.MaPhuongXaDaDuyet.HasValue);
        var hasType = !string.IsNullOrWhiteSpace(entity.LoaiBdsnguon) || entity.MaLoaiBdsDaDuyet.HasValue;
        var hasArea = isDemand || entity.DienTich.HasValue;
        var isComplete = hasPrice && hasLocation && hasType && hasArea;

        // EXTRACTED vẫn cần kiểm duyệt trước khi dùng cho ghép tin hay đăng tin.
        entity.TrangThaiXuLy = isComplete ? "EXTRACTED" : "NEEDS_REVIEW";
        entity.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
        {
            BuocXuLy = "EXTRACT_RULES_V1",
            KetQua = isComplete ? "SUCCESS" : "PARTIAL",
            ThoiDiem = DateTime.UtcNow,
            ChiTiet = $"Bóc tách bằng quy tắc (nội dung: {effectiveContentType ?? "UNKNOWN"}, giao dịch: {entity.LoaiGiaoDichDaDuyet ?? "UNKNOWN"}); không suy đoán trường thiếu. Cần kiểm duyệt dữ liệu."
        });
    }

    public async Task<int> ProcessPendingAsync(CancellationToken ct)
    {
        var catalog = await LoadCatalogAsync(ct);
        var items = await context.DuLieuThuThaps.Where(x => x.TrangThaiXuLy == "NEW" && x.NoiDungGoc != null)
            .OrderBy(x => x.MaDuLieu).Take(100).ToListAsync(ct);
        foreach (var item in items) Apply(item, catalog);
        await context.SaveChangesAsync(ct);
        return items.Count;
    }
}
