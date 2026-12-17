using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;

namespace NhaTot.Web.Services;

public sealed class CrawlSuggestionService(NhaTotDbContext context)
{
    internal static bool TryNormalizeHttpUrl(string? raw, out string? normalizedUrl, out bool isSocialHost)
    {
        normalizedUrl = null;
        isSocialHost = false;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        normalizedUrl = uri.AbsoluteUri;
        var host = uri.Host;
        isSocialHost = host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)
            || host.Contains("fb.com", StringComparison.OrdinalIgnoreCase)
            || host.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    internal static DateTime ToUtcFromLocalOrUnspecified(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Local).ToUniversalTime()
        };

    internal static DateTime ToUtcAssumingUtcIfUnspecified(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };

    internal static bool ProvinceMatches(string? targetProvinceName, string? sourceProvinceName)
    {
        if (string.IsNullOrWhiteSpace(targetProvinceName) || string.IsNullOrWhiteSpace(sourceProvinceName))
            return false;
        var tNorm = BayGiaRecommendationEngine.NormalizeText(targetProvinceName);
        var sNorm = BayGiaRecommendationEngine.NormalizeText(sourceProvinceName);
        return !string.IsNullOrEmpty(tNorm) && !string.IsNullOrEmpty(sNorm) && (tNorm.Contains(sNorm) || sNorm.Contains(tNorm));
    }

    public async Task<(int[] TypeIds, string? ResolvedTypeName)> ResolveEquivalentTypesWithNameAsync(
        int? typeId,
        string? typeName = null,
        CancellationToken ct = default)
    {
        if ((typeId is null or <= 0) && string.IsNullOrWhiteSpace(typeName))
            return ([], typeName);

        var allTypes = await context.LoaiBds.AsNoTracking()
            .Where(l => l.TrangThai == true)
            .Select(l => new { l.MaLoaiBds, l.TenLoaiBds })
            .ToListAsync(ct);

        var resolvedName = typeName;
        if (string.IsNullOrWhiteSpace(resolvedName) && typeId is > 0)
        {
            resolvedName = allTypes.FirstOrDefault(x => x.MaLoaiBds == typeId.Value)?.TenLoaiBds;
        }

        var ids = BayGiaRecommendationEngine.ResolveEquivalentTypeIds(
            allTypes,
            typeId,
            resolvedName,
            x => x.MaLoaiBds,
            x => x.TenLoaiBds);

        return (ids, resolvedName);
    }

    public async Task<int[]> ResolveEquivalentTypeIdsAsync(
        int? typeId,
        string? typeName = null,
        CancellationToken ct = default)
    {
        var (ids, _) = await ResolveEquivalentTypesWithNameAsync(typeId, typeName, ct);
        return ids;
    }

    public async Task<List<KetQuaKhopItemDto>> FindListingsAsync(int? districtId, int? wardId, int? typeId,
        string transaction, decimal? minimumPrice, decimal? maximumPrice, decimal? minimumArea,
        int? provinceId, IReadOnlyCollection<long> matchedListingIds)
    {
        if (typeId is null or <= 0) return [];
        var typeIds = await ResolveEquivalentTypeIdsAsync(typeId);
        if (typeIds.Length == 0) return [];
        var now = DateTime.Now;
        var query = from post in context.TinDangs.AsNoTracking()
                    join property in context.BatDongSans on post.MaBds equals property.MaBds
                    join ward in context.PhuongXas on property.MaPhuongXa equals ward.MaPhuongXa
                    join type in context.LoaiBds on property.MaLoaiBds equals type.MaLoaiBds
                    where post.TrangThai == "APPROVED" && post.ClosedAtUtc == null
                        && (!post.NgayHetHan.HasValue || post.NgayHetHan > now)
                        && post.LoaiGiaoDich == transaction
                        && ward.TrangThai == true && type.TrangThai == true
                    select new { Post = post, Property = property, Ward = ward, Type = type };
        query = BayGiaRecommendationEngine.WhereTypeIdIn(query, x => x.Property.MaLoaiBds, typeIds);
        if (wardId is > 0) query = query.Where(x => x.Ward.MaPhuongXa == wardId);
        else if (districtId is > 0) query = query.Where(x => x.Ward.MaQuanHuyen == districtId);
        else if (provinceId is > 0) query = query.Where(x => x.Ward.MaQuanHuyenNavigation != null && x.Ward.MaQuanHuyenNavigation.MaTinh == provinceId);
        else return [];
        var result = new List<KetQuaKhopItemDto>();
        await foreach (var x in query.OrderByDescending(x => x.Post.NgayDang).ThenByDescending(x => x.Post.MaTin).AsAsyncEnumerable())
        {
            if (matchedListingIds.Contains(x.Post.MaTin)) continue;
            var area = x.Property.DienTichDat ?? x.Property.DienTichSuDung;
            if (!CrawlSuggestionPolicy.Fits(x.Post.GiaRaoVnd, area, minimumPrice, maximumPrice, minimumArea)) continue;
            result.Add(new KetQuaKhopItemDto {
                Id = x.Post.MaTin, NguonTin = "TinDang", LoaiGiaoDich = string.IsNullOrWhiteSpace(x.Post.LoaiGiaoDich) ? transaction : x.Post.LoaiGiaoDich,
                TieuDe = x.Post.TieuDe ?? "Tin đăng Nhà Tốt",
                GiaRaoVnd = x.Post.GiaRaoVnd,
                GiaHienThi = $"{x.Post.GiaRaoVnd:N0} đ" + (transaction == "CHO_THUE" ? "/tháng" : ""),
                DienTich = area, TenLoaiBds = x.Type.TenLoaiBds, TenKhuVuc = x.Ward.TenPhuongXa,
                UrlTinGoc = $"/TinDang/ChiTiet/{x.Post.MaTin}", CoLinkMxh = false, NgayDang = x.Post.NgayDang
            });
            if (result.Count == 25) break;
        }
        return result;
    }

    public async Task<List<KetQuaKhopItemDto>> FindAsync(int? districtId, int? wardId, int? typeId,
        string transaction, decimal? minimumPrice, decimal? maximumPrice, decimal? minimumArea, int? provinceId)
    {
        if (typeId is null or <= 0) return [];
        var typeIds = await ResolveEquivalentTypeIdsAsync(typeId);
        if (typeIds.Length == 0) return [];
        string? provinceName = provinceId is > 0
            ? await context.TinhThanhs.AsNoTracking().Where(t => t.MaTinh == provinceId).Select(t => t.TenTinh).FirstOrDefaultAsync()
            : null;
        var crawlFreshnessCutoffUtc = DateTime.UtcNow.AddDays(-180);
        var query = from post in context.DuLieuThuThaps.AsNoTracking()
                    join type in context.LoaiBds on post.MaLoaiBdsDaDuyet equals type.MaLoaiBds
                    join w in context.PhuongXas on post.MaPhuongXaDaDuyet equals w.MaPhuongXa into wardGroup
                    from ward in wardGroup.DefaultIfEmpty()
                    where post.TrangThaiXuLy == "APPROVED" && post.LoaiNoiDungDaDuyet == "OFFER"
                        && post.LoaiGiaoDichDaDuyet == transaction
                        && (post.NgayDangNguon ?? post.NgayThuThap) >= crawlFreshnessCutoffUtc
                        && (post.MaNguonNavigation == null || post.MaNguonNavigation.TenNguon == null || !post.MaNguonNavigation.TenNguon.Contains("HuggingFace"))
                        && (ward == null || ward.TrangThai == true) && type.TrangThai == true
                    select new { Post = post, Ward = ward, Type = type };
        query = BayGiaRecommendationEngine.WhereTypeIdIn(query, x => x.Post.MaLoaiBdsDaDuyet, typeIds);
        if (wardId is > 0) query = query.Where(x => x.Ward != null && x.Ward.MaPhuongXa == wardId);
        else if (districtId is > 0) query = query.Where(x => x.Ward != null && x.Ward.MaQuanHuyen == districtId);
        else if (provinceId is > 0) query = query.Where(x =>
            (x.Ward != null && x.Ward.MaQuanHuyenNavigation != null && x.Ward.MaQuanHuyenNavigation.MaTinh == provinceId)
            || (x.Ward == null && provinceName != null && x.Post.TinhNguon != null));
        else return []; // Không đoán địa phương cho mục tiêu cũ thiếu mã tỉnh.
        var result = new List<KetQuaKhopItemDto>();
        await foreach (var x in query.OrderByDescending(x => x.Post.NgayDangNguon ?? x.Post.NgayThuThap).AsAsyncEnumerable())
        {
            var post = x.Post;
            if (wardId is null or <= 0 && districtId is null or <= 0 && provinceId is > 0 && x.Ward == null && !ProvinceMatches(provinceName, post.TinhNguon))
                continue;
            var parsedGia = RealEstateTextExtractor.TryParseGiaRaoVnd(post.GiaRaoVnd);
            var effMin = parsedGia ?? post.GiaMinVnd;
            var effMax = parsedGia ?? post.GiaMaxVnd;
            if (!CrawlSuggestionPolicy.FitsRange(effMin, effMax, post.DienTich, minimumPrice, maximumPrice, minimumArea)) continue;
            TryNormalizeHttpUrl(post.Urltin, out var normalizedUrl, out var isSocialHost);
            var areaLabel = x.Ward != null ? $"{x.Ward.TenPhuongXa}, {post.TinhNguon}" : (post.TinhNguon ?? "Nghệ An / Hà Tĩnh");
            var midPrice = parsedGia ?? (effMin.HasValue && effMax.HasValue ? (effMin.Value + effMax.Value) / 2m : (effMin ?? effMax));
            var basePriceLabel = parsedGia.HasValue
                ? RealEstateTextExtractor.FormatVndReadable(parsedGia.Value)
                : (!string.IsNullOrWhiteSpace(post.GiaRaoVnd)
                    ? post.GiaRaoVnd.Trim()
                    : RealEstateTextExtractor.FormatPriceRange(post.GiaMinVnd, post.GiaMaxVnd));
            var priceLabel = basePriceLabel
                + (transaction == "CHO_THUE" && (parsedGia.HasValue || (post.GiaMinVnd.HasValue && post.GiaMaxVnd.HasValue)) ? "/tháng" : "");
            result.Add(new KetQuaKhopItemDto {
                Id = post.MaDuLieu, NguonTin = "CrawlApproved", LoaiGiaoDich = string.IsNullOrWhiteSpace(post.LoaiGiaoDichDaDuyet) ? transaction : post.LoaiGiaoDichDaDuyet,
                TieuDe = string.IsNullOrWhiteSpace(post.TieuDe) ? "Tin thu thập đã duyệt" : post.TieuDe,
                GiaRaoVnd = midPrice, GiaHienThi = priceLabel,
                DienTich = post.DienTich, TenLoaiBds = x.Type.TenLoaiBds,
                TenKhuVuc = areaLabel, UrlTinGoc = normalizedUrl,
                CoLinkMxh = isSocialHost, NgayDang = post.NgayDangNguon ?? post.NgayThuThap
            });
            if (result.Count == 25) break;
        }
        return result;
    }

    public KetQuaKhopItemDto? EvaluateListingForDemand(
        BayGiaDemandProfile demand,
        TinDang t,
        double minSimilarityPercent = BayGiaRecommendationEngine.DefaultMinSimilarityPercent)
    {
        if (demand.PropertyTypeId <= 0 || demand.MaxPrice is <= 0) return null;
        if (demand.MinPrice.HasValue && demand.MaxPrice.HasValue && demand.MinPrice > demand.MaxPrice) return null;
        var now = DateTime.Now;
        if (t.TrangThai != "APPROVED" || t.ClosedAtUtc != null || (t.NgayHetHan.HasValue && t.NgayHetHan.Value <= now))
            return null;
        if (!string.Equals(t.LoaiGiaoDich, demand.TransactionType, StringComparison.OrdinalIgnoreCase))
            return null;
        var b = t.MaBdsNavigation;
        if (b == null || !BayGiaRecommendationEngine.AreEquivalentTypes(
                demand.PropertyTypeId, demand.PropertyTypeName, b.MaLoaiBds, b.MaLoaiBdsNavigation?.TenLoaiBds))
            return null;

        var ward = b.MaPhuongXaNavigation;
        var dist = ward?.MaQuanHuyenNavigation;
        var provinceId = dist?.MaTinh;
        if ((demand.WardId is > 0 && demand.WardId != ward?.MaPhuongXa) ||
            (demand.DistrictId is > 0 && demand.DistrictId != dist?.MaQuanHuyen) ||
            (demand.ProvinceId is > 0 && demand.ProvinceId != provinceId))
            return null;

        var area = b.DienTichDat ?? b.DienTichSuDung;
        if (!CrawlSuggestionPolicy.Fits(t.GiaRaoVnd, area, demand.MinPrice, demand.MaxPrice, demand.MinArea))
            return null;

        var nha = b.ChiTietNhas.FirstOrDefault();
        var dat = b.ChiTietDats.FirstOrDefault();
        var cand = new BayGiaCandidate(
            Source: "TinDang",
            Id: t.MaTin,
            TransactionType: t.LoaiGiaoDich ?? "BAN",
            PropertyTypeId: b.MaLoaiBds,
            PropertyTypeName: b.MaLoaiBdsNavigation?.TenLoaiBds,
            ProvinceId: provinceId,
            DistrictId: ward?.MaQuanHuyen,
            WardId: b.MaPhuongXa,
            Price: t.GiaRaoVnd,
            Area: area,
            Direction: b.Huong,
            LegalStatus: b.PhapLy,
            Bedrooms: nha?.SoPhongNgu,
            FrontageM: dat?.MatTienM,
            PublishedAt: t.NgayDang);

        var sim = BayGiaRecommendationEngine.CalculateSimilarity(demand, cand);
        if (sim.ScorePercent < minSimilarityPercent) return null;

        var areaLabel = ward != null
            ? $"{ward.TenPhuongXa}, {dist?.TenQuanHuyen}"
            : (b.DiaChiMoTa ?? "Nghệ An / Hà Tĩnh");
        var giaHienThi = !cand.Price.HasValue || cand.Price.Value <= 0
            ? "Giá: Liên hệ"
            : RealEstateTextExtractor.FormatVndReadable(cand.Price.Value) + (cand.TransactionType == "CHO_THUE" ? "/tháng" : "");

        return new KetQuaKhopItemDto
        {
            Id = t.MaTin,
            NguonTin = "TinDang",
            LoaiGiaoDich = cand.TransactionType,
            TieuDe = string.IsNullOrWhiteSpace(t.TieuDe) ? "Tin đăng Nhà Tốt" : t.TieuDe,
            GiaRaoVnd = cand.Price,
            GiaHienThi = giaHienThi,
            DienTich = cand.Area,
            Huong = cand.Direction,
            SoPhongNgu = cand.Bedrooms,
            MatTienM = cand.FrontageM,
            HinhAnh = t.DanhSachAnhDatDai,
            TenLoaiBds = b.MaLoaiBdsNavigation?.TenLoaiBds,
            TenKhuVuc = areaLabel,
            TenLienHe = t.MaNguoiDangNavigation?.HoTen ?? "Thành viên Nhà Tốt",
            SoDienThoai = t.MaNguoiDangNavigation?.SoDienThoai,
            UrlTinGoc = $"/TinDang/ChiTiet/{t.MaTin}",
            CoLinkMxh = false,
            NgayDang = t.NgayDang,
            SourceReceivedAtUtc = t.NgayDang.HasValue ? ToUtcFromLocalOrUnspecified(t.NgayDang.Value) : DateTime.UtcNow,
            ApprovedAtUtc = t.NgayDuyet.HasValue ? ToUtcFromLocalOrUnspecified(t.NgayDuyet.Value) : DateTime.UtcNow,
            DoTuongDongPhanTram = sim.ScorePercent,
            LyDoTuongDong = sim.Reasons
        };
    }

    public KetQuaKhopItemDto? EvaluateCrawlDataForDemand(
        BayGiaDemandProfile demand,
        DuLieuThuThap post,
        string? typeName,
        int? provinceId,
        int? districtId,
        string? districtName,
        string? wardName,
        string? demandProvinceName = null,
        double minSimilarityPercent = BayGiaRecommendationEngine.DefaultMinSimilarityPercent)
    {
        if (demand.PropertyTypeId <= 0 || demand.MaxPrice is <= 0) return null;
        if (demand.MinPrice.HasValue && demand.MaxPrice.HasValue && demand.MinPrice > demand.MaxPrice) return null;
        if (post.TrangThaiXuLy != "APPROVED" || post.LoaiNoiDungDaDuyet != "OFFER") return null;
        if (post.MaNguonNavigation?.TenNguon != null
            && post.MaNguonNavigation.TenNguon.Contains("HuggingFace", StringComparison.OrdinalIgnoreCase))
            return null;
        if (!string.Equals(post.LoaiGiaoDichDaDuyet, demand.TransactionType, StringComparison.OrdinalIgnoreCase)) return null;
        if (!BayGiaRecommendationEngine.AreEquivalentTypes(
                demand.PropertyTypeId, demand.PropertyTypeName, post.MaLoaiBdsDaDuyet, typeName))
            return null;

        if (demand.WardId is > 0 && demand.WardId != post.MaPhuongXaDaDuyet) return null;
        if (demand.DistrictId is > 0 && demand.DistrictId != districtId) return null;
        if (demand.ProvinceId is > 0)
        {
            if (provinceId.HasValue)
            {
                if (provinceId.Value != demand.ProvinceId.Value) return null;
            }
            else if (!ProvinceMatches(demandProvinceName, post.TinhNguon))
            {
                return null;
            }
        }

        var parsedGia = RealEstateTextExtractor.TryParseGiaRaoVnd(post.GiaRaoVnd);
        var effMin = parsedGia ?? post.GiaMinVnd;
        var effMax = parsedGia ?? post.GiaMaxVnd;
        if (!CrawlSuggestionPolicy.FitsRange(effMin, effMax, post.DienTich, demand.MinPrice, demand.MaxPrice, demand.MinArea))
            return null;

        var midPrice = parsedGia ?? (effMin.HasValue && effMax.HasValue ? (effMin.Value + effMax.Value) / 2m : (effMin ?? effMax));
        var cand = new BayGiaCandidate(
            Source: "CrawlApproved",
            Id: post.MaDuLieu,
            TransactionType: post.LoaiGiaoDichDaDuyet ?? "BAN",
            PropertyTypeId: post.MaLoaiBdsDaDuyet,
            PropertyTypeName: typeName,
            ProvinceId: provinceId ?? demand.ProvinceId,
            DistrictId: districtId,
            WardId: post.MaPhuongXaDaDuyet,
            Price: midPrice,
            Area: post.DienTich,
            Direction: null,
            LegalStatus: null,
            Bedrooms: null,
            FrontageM: null,
            PublishedAt: post.NgayDangNguon ?? post.NgayThuThap);

        var sim = BayGiaRecommendationEngine.CalculateSimilarity(demand, cand);
        if (sim.ScorePercent < minSimilarityPercent) return null;

        TryNormalizeHttpUrl(post.Urltin, out var normalizedUrl, out var isSocialHost);
        var priceLabel = parsedGia.HasValue
            ? RealEstateTextExtractor.FormatVndReadable(parsedGia.Value)
            : (!string.IsNullOrWhiteSpace(post.GiaRaoVnd)
                ? post.GiaRaoVnd.Trim()
                : RealEstateTextExtractor.FormatPriceRange(post.GiaMinVnd, post.GiaMaxVnd));
        if (demand.TransactionType == "CHO_THUE" && (parsedGia.HasValue || (post.GiaMinVnd.HasValue && post.GiaMaxVnd.HasValue)))
            priceLabel += "/tháng";

        var areaLabel = wardName != null
            ? $"{wardName}, {districtName ?? post.TinhNguon}"
            : (post.TinhNguon ?? "Nghệ An / Hà Tĩnh");
        var receivedAt = post.NgayThuThap ?? post.NgayDangNguon;

        return new KetQuaKhopItemDto
        {
            Id = post.MaDuLieu,
            NguonTin = "CrawlApproved",
            LoaiGiaoDich = cand.TransactionType,
            TieuDe = string.IsNullOrWhiteSpace(post.TieuDe) ? "Tin thu thập đã duyệt" : post.TieuDe,
            GiaRaoVnd = midPrice,
            GiaHienThi = priceLabel,
            DienTich = post.DienTich,
            TenLoaiBds = typeName,
            TenKhuVuc = areaLabel,
            UrlTinGoc = normalizedUrl,
            CoLinkMxh = isSocialHost,
            NgayDang = post.NgayDangNguon ?? post.NgayThuThap,
            SourceReceivedAtUtc = receivedAt.HasValue ? ToUtcAssumingUtcIfUnspecified(receivedAt.Value) : DateTime.UtcNow,
            ApprovedAtUtc = DateTime.UtcNow,
            DoTuongDongPhanTram = sim.ScorePercent,
            LyDoTuongDong = sim.Reasons
        };
    }

    /// <summary>
    /// Gợi ý bất động sản từ TinDang và DuLieuThuThap dựa trên độ tương đồng >= 80%, tách riêng 2 danh sách.
    /// </summary>
    public async Task<(List<KetQuaKhopItemDto> SystemListings, List<KetQuaKhopItemDto> FacebookPosts)> FindRecommendedBySourceAsync(
        BayGiaDemandProfile demand,
        IReadOnlyCollection<long>? excludeListingIds = null,
        double minSimilarityPercent = BayGiaRecommendationEngine.DefaultMinSimilarityPercent,
        int maxPerSource = 24)
    {
        if (demand.PropertyTypeId <= 0 || demand.MaxPrice is <= 0) return ([], []);
        if (demand.MinPrice.HasValue && demand.MaxPrice.HasValue && demand.MinPrice > demand.MaxPrice) return ([], []);

        var (typeIds, resolvedTypeName) = await ResolveEquivalentTypesWithNameAsync(demand.PropertyTypeId, demand.PropertyTypeName);
        if (typeIds.Length == 0) return ([], []);
        var effectiveDemand = string.IsNullOrWhiteSpace(demand.PropertyTypeName) && !string.IsNullOrWhiteSpace(resolvedTypeName)
            ? demand with { PropertyTypeName = resolvedTypeName }
            : demand;

        var excluded = excludeListingIds ?? Array.Empty<long>();
        var now = DateTime.Now;
        var demandProvinceName = effectiveDemand.ProvinceId is > 0
            ? await context.TinhThanhs.AsNoTracking().Where(t => t.MaTinh == effectiveDemand.ProvinceId).Select(t => t.TenTinh).FirstOrDefaultAsync()
            : null;

        // 1. Nguồn TinDang đã duyệt (ưu tiên cùng giao dịch & tỉnh/huyện/xã, không giới hạn Take)
        var tinQuery = context.TinDangs.AsNoTracking()
            .AsSplitQuery()
            .Include(t => t.MaNguoiDangNavigation)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.MaLoaiBdsNavigation)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.MaPhuongXaNavigation!).ThenInclude(w => w.MaQuanHuyenNavigation)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.ChiTietNhas)
            .Include(t => t.MaBdsNavigation!).ThenInclude(b => b.ChiTietDats)
            .Where(t => t.TrangThai == "APPROVED"
                && t.LoaiGiaoDich == effectiveDemand.TransactionType
                && t.MaBdsNavigation != null
                && t.ClosedAtUtc == null
                && (t.NgayHetHan == null || t.NgayHetHan > now)
                && t.GiaRaoVnd != null && t.GiaRaoVnd > 0);
        tinQuery = BayGiaRecommendationEngine.WhereTypeIdIn(tinQuery, t => t.MaBdsNavigation!.MaLoaiBds, typeIds);

        if (demand.WardId is > 0)
        {
            tinQuery = tinQuery.Where(t => t.MaBdsNavigation!.MaPhuongXa == demand.WardId);
        }
        else if (demand.DistrictId is > 0)
        {
            tinQuery = tinQuery.Where(t =>
                t.MaBdsNavigation!.MaPhuongXaNavigation != null &&
                t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyen == demand.DistrictId);
        }
        else if (demand.ProvinceId is > 0)
        {
            tinQuery = tinQuery.Where(t =>
                t.MaBdsNavigation!.MaPhuongXaNavigation != null &&
                t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation != null &&
                t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinh == demand.ProvinceId);
        }

        if (demand.MaxPrice is > 0)
            tinQuery = tinQuery.Where(t => t.GiaRaoVnd <= demand.MaxPrice.Value);
        if (demand.MinPrice is > 0)
            tinQuery = tinQuery.Where(t => t.GiaRaoVnd >= demand.MinPrice.Value);

        var tinRows = await tinQuery
            .OrderByDescending(t => t.NgayDang)
            .ToListAsync();

        var tinResults = new List<KetQuaKhopItemDto>();
        foreach (var t in tinRows)
        {
            if (excluded.Contains(t.MaTin)) continue;
            var dto = EvaluateListingForDemand(effectiveDemand, t, minSimilarityPercent);
            if (dto != null) tinResults.Add(dto);
        }
        tinResults = tinResults
            .OrderByDescending(x => x.NgayDang ?? DateTime.MinValue)
            .ThenByDescending(x => x.DoTuongDongPhanTram ?? 0)
            .Take(maxPerSource)
            .ToList();

        // 2. Nguồn DuLieuThuThap đã duyệt (web công khai + MXH, không lọc theo domain hay Take)
        var crawlFreshnessCutoffUtc = DateTime.UtcNow.AddDays(-180);
        var socialQuery = from post in context.DuLieuThuThaps.AsNoTracking()
                          join type in context.LoaiBds on post.MaLoaiBdsDaDuyet equals type.MaLoaiBds
                          join w in context.PhuongXas on post.MaPhuongXaDaDuyet equals w.MaPhuongXa into wardGroup
                          from ward in wardGroup.DefaultIfEmpty()
                          where post.TrangThaiXuLy == "APPROVED"
                              && post.LoaiNoiDungDaDuyet == "OFFER"
                              && post.LoaiGiaoDichDaDuyet == effectiveDemand.TransactionType
                              && (post.NgayDangNguon ?? post.NgayThuThap) >= crawlFreshnessCutoffUtc
                              && (post.MaNguonNavigation == null || post.MaNguonNavigation.TenNguon == null || !post.MaNguonNavigation.TenNguon.Contains("HuggingFace"))
                          orderby post.NgayDangNguon ?? post.NgayThuThap descending
                          select new
                          {
                              Post = post,
                              TypeName = type.TenLoaiBds,
                              WardId = ward != null ? (int?)ward.MaPhuongXa : null,
                              WardName = ward != null ? ward.TenPhuongXa : null,
                              DistrictId = ward != null ? ward.MaQuanHuyen : null,
                              DistrictName = ward != null && ward.MaQuanHuyenNavigation != null ? ward.MaQuanHuyenNavigation.TenQuanHuyen : null,
                              ProvinceId = ward != null && ward.MaQuanHuyenNavigation != null ? ward.MaQuanHuyenNavigation.MaTinh : null
                          };
        socialQuery = BayGiaRecommendationEngine.WhereTypeIdIn(socialQuery, x => x.Post.MaLoaiBdsDaDuyet, typeIds);

        if (demand.WardId is > 0)
            socialQuery = socialQuery.Where(x => x.WardId == demand.WardId);
        else if (demand.DistrictId is > 0)
            socialQuery = socialQuery.Where(x => x.DistrictId == demand.DistrictId);
        else if (demand.ProvinceId is > 0)
            socialQuery = socialQuery.Where(x => x.ProvinceId == demand.ProvinceId || (x.WardId == null && x.Post.TinhNguon != null));

        var socialRows = await socialQuery.ToListAsync();
        var fbResults = new List<KetQuaKhopItemDto>();
        foreach (var x in socialRows)
        {
            var dto = EvaluateCrawlDataForDemand(
                effectiveDemand,
                x.Post,
                x.TypeName,
                x.ProvinceId,
                x.DistrictId,
                x.DistrictName,
                x.WardName,
                demandProvinceName,
                minSimilarityPercent);
            if (dto != null) fbResults.Add(dto);
        }
        fbResults = fbResults
            .OrderByDescending(x => x.NgayDang ?? DateTime.MinValue)
            .ThenByDescending(x => x.DoTuongDongPhanTram ?? 0)
            .Take(maxPerSource)
            .ToList();

        return (tinResults, fbResults);
    }

    public async Task<List<KetQuaKhopItemDto>> FindCrawledNoiseForDemandAsync(
        BayGiaDemandProfile demand,
        IReadOnlyCollection<long>? excludeCrawlIds = null,
        int maxItems = 30)
    {
        var excluded = (excludeCrawlIds ?? Array.Empty<long>()).ToHashSet();
        var crawlFreshnessCutoffUtc = DateTime.UtcNow.AddDays(-180);
        var demandProvinceName = demand.ProvinceId is > 0
            ? await context.TinhThanhs.AsNoTracking().Where(t => t.MaTinh == demand.ProvinceId).Select(t => t.TenTinh).FirstOrDefaultAsync()
            : null;
        var provHint = demandProvinceName?.Contains("Hà Tĩnh", StringComparison.OrdinalIgnoreCase) == true ? "Hà Tĩnh" : "Nghệ An";

        var rows = await (from post in context.DuLieuThuThaps.AsNoTracking()
                          join t in context.LoaiBds on post.MaLoaiBdsDaDuyet equals t.MaLoaiBds into typeGroup
                          from type in typeGroup.DefaultIfEmpty()
                          join w in context.PhuongXas on post.MaPhuongXaDaDuyet equals w.MaPhuongXa into wardGroup
                          from ward in wardGroup.DefaultIfEmpty()
                          where post.TrangThaiXuLy != "REJECTED"
                              && (post.NgayDangNguon ?? post.NgayThuThap) >= crawlFreshnessCutoffUtc
                              && (post.MaNguonNavigation == null || post.MaNguonNavigation!.TenNguon == null || !post.MaNguonNavigation.TenNguon.Contains("HuggingFace"))
                              && (post.LoaiNoiDungDaDuyet == "NOISE"
                                  || post.LoaiNoiDungDaDuyet == "DEMAND"
                                  || post.TrangThaiXuLy != "APPROVED")
                              && ((ward != null && ward.MaQuanHuyenNavigation != null && demand.ProvinceId.HasValue && ward.MaQuanHuyenNavigation.MaTinh == demand.ProvinceId.Value)
                                  || (post.TinhNguon != null && post.TinhNguon!.Contains(provHint)))
                          orderby post.NgayDangNguon ?? post.NgayThuThap descending
                          select new
                          {
                              Post = post,
                              TypeName = type != null ? type.TenLoaiBds : post.LoaiBdsnguon,
                              WardName = ward != null ? ward.TenPhuongXa : post.PhuongXaNguon,
                              DistrictName = ward != null && ward.MaQuanHuyenNavigation != null ? ward.MaQuanHuyenNavigation.TenQuanHuyen : null
                          })
                          .Take(maxItems * 2)
                          .ToListAsync();

        var results = new List<KetQuaKhopItemDto>();
        foreach (var x in rows)
        {
            if (excluded.Contains(x.Post.MaDuLieu))
                continue;

            var post = x.Post;
            TryNormalizeHttpUrl(post.Urltin, out var normalizedUrl, out var isSocialHost);
            var parsedGia = RealEstateTextExtractor.TryParseGiaRaoVnd(post.GiaRaoVnd);
            var priceLabel = parsedGia.HasValue
                ? RealEstateTextExtractor.FormatVndReadable(parsedGia.Value)
                : (!string.IsNullOrWhiteSpace(post.GiaRaoVnd)
                    ? post.GiaRaoVnd.Trim()
                    : (post.GiaMinVnd.HasValue || post.GiaMaxVnd.HasValue)
                        ? RealEstateTextExtractor.FormatPriceRange(post.GiaMinVnd, post.GiaMaxVnd)
                        : "Chưa rõ giá");
            var label = string.IsNullOrWhiteSpace(post.LoaiNoiDungDaDuyet) ? "NOISE" : post.LoaiNoiDungDaDuyet.ToUpperInvariant();
            var reasonText = label switch
            {
                "DEMAND" => "Đang gán nhãn Cần mua (DEMAND) — bật Hiện nhiễu để rà nếu gán nhầm tin Bán",
                "OFFER" => "Đang chờ kiểm duyệt / dưới ngưỡng tương đồng 80%",
                _ => "Phân loại tự động: Nhiễu (NOISE) — bật Hiện nhiễu để rà lại"
            };
            var areaLabel = !string.IsNullOrWhiteSpace(x.WardName)
                ? $"{x.WardName}, {x.DistrictName ?? post.TinhNguon ?? provHint}"
                : (post.TinhNguon ?? provHint);

            results.Add(new KetQuaKhopItemDto
            {
                Id = post.MaDuLieu,
                NguonTin = "CrawlNoise",
                LoaiGiaoDich = string.IsNullOrWhiteSpace(post.LoaiGiaoDichDaDuyet) ? demand.TransactionType : post.LoaiGiaoDichDaDuyet,
                TieuDe = string.IsNullOrWhiteSpace(post.TieuDe) ? "Bài thu thập cần rà lại" : post.TieuDe,
                GiaRaoVnd = parsedGia ?? post.GiaMinVnd,
                GiaHienThi = priceLabel,
                DienTich = post.DienTich,
                TenLoaiBds = x.TypeName,
                TenKhuVuc = areaLabel,
                UrlTinGoc = normalizedUrl,
                CoLinkMxh = isSocialHost,
                NgayDang = post.NgayDangNguon ?? post.NgayThuThap,
                IsNoise = true,
                ContentLabel = label,
                NoiseReason = reasonText,
                LyDoTuongDong = [reasonText]
            });

            if (results.Count >= maxItems)
                break;
        }

        return results;
    }

    /// <summary>
    /// Gợi ý gộp cả TinDang và DuLieuThuThap đạt độ tương đồng >= 80%.
    /// </summary>
    public async Task<List<KetQuaKhopItemDto>> FindRecommendedAsync(
        BayGiaDemandProfile demand,
        IReadOnlyCollection<long> excludeListingIds,
        double minSimilarityPercent = BayGiaRecommendationEngine.DefaultMinSimilarityPercent,
        int maxResults = 18)
    {
        var (tinResults, fbResults) = await FindRecommendedBySourceAsync(demand, excludeListingIds, minSimilarityPercent, maxResults);
        return tinResults.Concat(fbResults)
            .OrderByDescending(x => x.NgayDang ?? DateTime.MinValue)
            .ThenByDescending(x => x.DoTuongDongPhanTram ?? 0)
            .Take(maxResults)
            .ToList();
    }
}
