using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public sealed record CrawlPublishResult(long MaTin, bool Created);

public sealed class CrawlPublishService(NhaTotDbContext context, IWebHostEnvironment env)
{
    public const string PublishStepName = "PUBLISH_TINDANG";
    private static readonly HttpClient ImageHttp = CreateImageHttpClient();

    private static HttpClient CreateImageHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        return client;
    }

    public async Task<Dictionary<long, long>> GetPublishedListingMapAsync(
        IEnumerable<long> dataIds,
        CancellationToken ct = default)
    {
        var idList = dataIds.Distinct().ToList();
        if (idList.Count == 0) return new Dictionary<long, long>();

        var logs = await context.LichSuXuLyDuLieus
            .AsNoTracking()
            .Where(l => l.MaDuLieu.HasValue && idList.Contains(l.MaDuLieu.Value) && l.BuocXuLy == PublishStepName)
            .OrderByDescending(l => l.ThoiDiem)
            .Select(l => new { MaDuLieu = l.MaDuLieu!.Value, l.KetQua })
            .ToListAsync(ct);

        var candidateMap = new Dictionary<long, long>();
        foreach (var log in logs)
        {
            if (candidateMap.ContainsKey(log.MaDuLieu)) continue;
            if (long.TryParse(log.KetQua, out var maTin) && maTin > 0)
            {
                candidateMap[log.MaDuLieu] = maTin;
            }
        }

        if (candidateMap.Count == 0) return candidateMap;

        var tinIds = candidateMap.Values.Distinct().ToList();
        var existingTinIds = (await context.TinDangs
            .AsNoTracking()
            .Where(t => tinIds.Contains(t.MaTin) && t.ClosedAtUtc == null)
            .Select(t => t.MaTin)
            .ToListAsync(ct))
            .ToHashSet();

        var validMap = new Dictionary<long, long>();
        foreach (var (dataId, tinId) in candidateMap)
        {
            if (existingTinIds.Contains(tinId))
            {
                validMap[dataId] = tinId;
            }
        }

        return validMap;
    }

    public async Task<CrawlPublishResult?> PublishAsync(
        DuLieuThuThap item,
        long? adminUserId,
        CancellationToken ct = default)
    {
        if (string.Equals(item.LoaiNoiDungDaDuyet, "DEMAND", StringComparison.OrdinalIgnoreCase))
            return null;

        var rawBody = RealEstateTextExtractor.CleanIcons(item.NoiDungGoc);
        var cleanTitle = RealEstateTextExtractor.CleanIcons(item.TieuDe);
        if (string.IsNullOrWhiteSpace(cleanTitle))
            cleanTitle = !string.IsNullOrWhiteSpace(rawBody) ? rawBody : $"Tin BĐS #{item.MaDuLieu}";
        cleanTitle = cleanTitle.Trim();
        if (cleanTitle.Length > 250) cleanTitle = cleanTitle[..250].Trim();

        var loaiGiaoDich = ResolveTransactionType(item, cleanTitle, rawBody);
        var maLoaiBds = await ResolvePropertyTypeIdAsync(item, loaiGiaoDich, ct);
        var maPhuongXa = await ResolveWardIdAsync(item, ct);
        var ownerId = await ResolvePublisherUserIdAsync(adminUserId, ct);

        var priceVnd = RealEstateTextExtractor.TryParseGiaRaoVnd(item.GiaRaoVnd)
            ?? (item.GiaMinVnd.HasValue && item.GiaMaxVnd.HasValue
                ? Math.Round((item.GiaMinVnd.Value + item.GiaMaxVnd.Value) / 2m, 0)
                : item.GiaMinVnd ?? item.GiaMaxVnd);

        var extractedAddress = RealEstateTextExtractor.ExtractAddress(item.NoiDungGoc);
        var diaChiMoTa = !string.IsNullOrWhiteSpace(extractedAddress) && extractedAddress != "—"
            ? extractedAddress
            : string.Join(", ", new[] { item.PhuongXaNguon, item.TinhNguon }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(diaChiMoTa))
            diaChiMoTa = item.TinhNguon ?? "Nghệ An";
        if (diaChiMoTa.Length > 300) diaChiMoTa = diaChiMoTa[..300];

        var moTa = BuildListingDescription(item, rawBody);
        var imageListJson = await ResolveAndDownloadImagesJsonAsync(item, ct);

        // Kiểm tra đã từng xuất bản lên TinDang chưa (tránh trùng lặp)
        var existingLog = await context.LichSuXuLyDuLieus
            .AsNoTracking()
            .Where(l => l.MaDuLieu == item.MaDuLieu && l.BuocXuLy == PublishStepName)
            .OrderByDescending(l => l.ThoiDiem)
            .FirstOrDefaultAsync(ct);

        TinDang? existingTin = null;
        if (existingLog != null && long.TryParse(existingLog.KetQua, out var existingMaTin) && existingMaTin > 0)
        {
            existingTin = await context.TinDangs
                .Include(t => t.MaBdsNavigation)
                .FirstOrDefaultAsync(t => t.MaTin == existingMaTin, ct);
        }

        var now = DateTime.UtcNow;
        item.TrangThaiXuLy = "APPROVED";
        item.LoaiNoiDungDaDuyet ??= "OFFER";
        item.LoaiGiaoDichDaDuyet = loaiGiaoDich;
        item.MaLoaiBdsDaDuyet ??= maLoaiBds;
        item.MaPhuongXaDaDuyet ??= maPhuongXa;

        if (existingTin != null)
        {
            if (existingTin.MaBdsNavigation != null)
            {
                existingTin.MaBdsNavigation.MaLoaiBds = maLoaiBds;
                existingTin.MaBdsNavigation.MaPhuongXa = maPhuongXa;
                existingTin.MaBdsNavigation.DiaChiMoTa = diaChiMoTa;
                existingTin.MaBdsNavigation.DienTichDat = item.DienTich;
                existingTin.MaBdsNavigation.DienTichSuDung = item.DienTich;
            }

            existingTin.LoaiGiaoDich = loaiGiaoDich;
            existingTin.TieuDe = cleanTitle;
            existingTin.MoTa = moTa;
            existingTin.GiaRaoVnd = priceVnd;
            if (!string.IsNullOrWhiteSpace(imageListJson))
                existingTin.DanhSachAnhDatDai = imageListJson;
            existingTin.TrangThai = "APPROVED";
            existingTin.ClosedAtUtc = null;
            existingTin.NgayDuyet = now;
            existingTin.MaNguoiDuyet = ownerId;

            await context.SaveChangesAsync(ct);
            return new CrawlPublishResult(existingTin.MaTin, Created: false);
        }

        var bds = new BatDongSan
        {
            MaLoaiBds = maLoaiBds,
            MaPhuongXa = maPhuongXa,
            DiaChiMoTa = diaChiMoTa,
            DienTichDat = item.DienTich,
            DienTichSuDung = item.DienTich,
            MoTaDacDiem = $"Tổng hợp từ {DetectSourceLabel(item)}",
            NgayTao = now
        };
        context.BatDongSans.Add(bds);
        await context.SaveChangesAsync(ct);

        var tinDang = new TinDang
        {
            MaBds = bds.MaBds,
            MaNguoiDang = ownerId,
            MaNguoiDuyet = ownerId,
            LoaiGiaoDich = loaiGiaoDich,
            TieuDe = cleanTitle,
            MoTa = moTa,
            GiaRaoVnd = priceVnd,
            DanhSachAnhDatDai = imageListJson,
            TrangThai = "APPROVED",
            NgayDang = now,
            NgayDuyet = now,
            NgayHetHan = now.AddDays(30)
        };
        context.TinDangs.Add(tinDang);
        await context.SaveChangesAsync(ct);

        context.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
        {
            MaDuLieu = item.MaDuLieu,
            BuocXuLy = PublishStepName,
            KetQua = tinDang.MaTin.ToString(),
            ThoiDiem = now,
            ChiTiet = $"Đã xuất bản lên Trang chủ (TinDang #{tinDang.MaTin})."
        });
        await context.SaveChangesAsync(ct);

        return new CrawlPublishResult(tinDang.MaTin, Created: true);
    }

    private static string ResolveTransactionType(DuLieuThuThap item, string title, string body)
    {
        if (string.Equals(item.LoaiGiaoDichDaDuyet, "CHO_THUE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.LoaiGiaoDichDaDuyet, "THUE", StringComparison.OrdinalIgnoreCase))
            return "CHO_THUE";
        if (string.Equals(item.LoaiGiaoDichDaDuyet, "BAN", StringComparison.OrdinalIgnoreCase))
            return "BAN";

        var norm = RealEstateTextExtractor.Normalize($"{title} {body}");
        var isRentText = norm.Contains("cho thue", StringComparison.Ordinal)
            || norm.Contains("thue nha", StringComparison.Ordinal)
            || norm.Contains("thue dat", StringComparison.Ordinal)
            || norm.Contains("thue phong", StringComparison.Ordinal)
            || norm.Contains("thue tro", StringComparison.Ordinal)
            || norm.Contains("thue mat bang", StringComparison.Ordinal)
            || norm.Contains("thue can ho", StringComparison.Ordinal);
        if (isRentText
            && !norm.Contains("can ban", StringComparison.Ordinal)
            && !norm.Contains("ban dat", StringComparison.Ordinal)
            && !norm.Contains("ban nha", StringComparison.Ordinal))
            return "CHO_THUE";

        return "BAN";
    }

    private async Task<int?> ResolvePropertyTypeIdAsync(DuLieuThuThap item, string loaiGiaoDich, CancellationToken ct)
    {
        if (item.MaLoaiBdsDaDuyet.HasValue) return item.MaLoaiBdsDaDuyet.Value;

        var activeTypes = await context.LoaiBds
            .AsNoTracking()
            .Where(l => l.TrangThai == true)
            .OrderBy(l => l.MaLoaiBds)
            .ToListAsync(ct);
        if (activeTypes.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(item.LoaiBdsnguon))
        {
            var srcNorm = RealEstateTextExtractor.Normalize(item.LoaiBdsnguon);
            var exact = activeTypes.FirstOrDefault(l =>
                !string.IsNullOrWhiteSpace(l.TenLoaiBds) &&
                RealEstateTextExtractor.Normalize(l.TenLoaiBds).Equals(srcNorm, StringComparison.Ordinal));
            if (exact != null) return exact.MaLoaiBds;

            if (srcNorm.Contains("dat", StringComparison.Ordinal))
            {
                var land = activeTypes.FirstOrDefault(l =>
                    !string.IsNullOrWhiteSpace(l.TenLoaiBds) &&
                    RealEstateTextExtractor.Normalize(l.TenLoaiBds).Contains("dat", StringComparison.Ordinal));
                if (land != null) return land.MaLoaiBds;
            }
            if (srcNorm.Contains("chung cu", StringComparison.Ordinal) || srcNorm.Contains("can ho", StringComparison.Ordinal))
            {
                var apt = activeTypes.FirstOrDefault(l =>
                    !string.IsNullOrWhiteSpace(l.TenLoaiBds) &&
                    (RealEstateTextExtractor.Normalize(l.TenLoaiBds).Contains("chung cu", StringComparison.Ordinal)
                     || RealEstateTextExtractor.Normalize(l.TenLoaiBds).Contains("can ho", StringComparison.Ordinal)));
                if (apt != null) return apt.MaLoaiBds;
            }
            if (srcNorm.Contains("nha", StringComparison.Ordinal) || srcNorm.Contains("biet thu", StringComparison.Ordinal))
            {
                var house = activeTypes.FirstOrDefault(l =>
                    !string.IsNullOrWhiteSpace(l.TenLoaiBds) &&
                    RealEstateTextExtractor.Normalize(l.TenLoaiBds).Contains("nha", StringComparison.Ordinal));
                if (house != null) return house.MaLoaiBds;
            }
        }

        if (loaiGiaoDich == "CHO_THUE")
        {
            var rentType = activeTypes.FirstOrDefault(l =>
                !string.IsNullOrWhiteSpace(l.TenLoaiBds) &&
                RealEstateTextExtractor.Normalize(l.TenLoaiBds).Contains("thue", StringComparison.Ordinal));
            if (rentType != null) return rentType.MaLoaiBds;
        }

        return activeTypes[0].MaLoaiBds;
    }

    private async Task<int?> ResolveWardIdAsync(DuLieuThuThap item, CancellationToken ct)
    {
        if (item.MaPhuongXaDaDuyet.HasValue) return item.MaPhuongXaDaDuyet.Value;

        var wards = await context.PhuongXas
            .AsNoTracking()
            .Where(w => w.TrangThai == true && w.TenPhuongXa != null)
            .Include(w => w.MaQuanHuyenNavigation)
                .ThenInclude(q => q!.MaTinhNavigation)
            .ToListAsync(ct);

        if (wards.Count == 0) return null;

        var provNorm = RealEstateTextExtractor.Normalize(item.TinhNguon ?? item.NoiDungGoc ?? "");
        string? targetProv = provNorm.Contains("ha tinh", StringComparison.Ordinal)
            ? "ha tinh"
            : (provNorm.Contains("nghe an", StringComparison.Ordinal) || provNorm.Contains("vinh", StringComparison.Ordinal)
                ? "nghe an"
                : null);

        var provinceWards = targetProv != null
            ? wards.Where(w => w.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh != null &&
                               RealEstateTextExtractor.Normalize(w.MaQuanHuyenNavigation.MaTinhNavigation.TenTinh).Contains(targetProv, StringComparison.Ordinal))
                .ToList()
            : wards;

        if (provinceWards.Count == 0) provinceWards = wards;

        if (!string.IsNullOrWhiteSpace(item.PhuongXaNguon))
        {
            var wardNorm = StripWardPrefix(RealEstateTextExtractor.Normalize(item.PhuongXaNguon));
            var matched = provinceWards.FirstOrDefault(w =>
                StripWardPrefix(RealEstateTextExtractor.Normalize(w.TenPhuongXa!)).Equals(wardNorm, StringComparison.Ordinal));
            if (matched != null) return matched.MaPhuongXa;
        }

        // Thử khớp tên phường/xã xuất hiện trong nội dung gốc
        var bodyNorm = RealEstateTextExtractor.Normalize($"{item.TieuDe} {item.NoiDungGoc}");
        if (!string.IsNullOrWhiteSpace(bodyNorm))
        {
            var matchedInBody = provinceWards
                .OrderByDescending(w => w.TenPhuongXa!.Length)
                .FirstOrDefault(w =>
                {
                    var key = StripWardPrefix(RealEstateTextExtractor.Normalize(w.TenPhuongXa!));
                    return key.Length >= 4 && bodyNorm.Contains(key, StringComparison.Ordinal);
                });
            if (matchedInBody != null) return matchedInBody.MaPhuongXa;
        }

        return provinceWards[0].MaPhuongXa;
    }

    private async Task<long?> ResolvePublisherUserIdAsync(long? adminUserId, CancellationToken ct)
    {
        if (adminUserId.HasValue && adminUserId.Value > 0 &&
            await context.NguoiDungs.AsNoTracking().AnyAsync(u => u.MaNguoiDung == adminUserId.Value, ct))
        {
            return adminUserId.Value;
        }

        var fallbackAdmin = await context.NguoiDungs
            .AsNoTracking()
            .Where(u => u.VaiTro == 4)
            .OrderBy(u => u.MaNguoiDung)
            .Select(u => (long?)u.MaNguoiDung)
            .FirstOrDefaultAsync(ct);

        if (fallbackAdmin.HasValue) return fallbackAdmin.Value;

        return await context.NguoiDungs
            .AsNoTracking()
            .OrderBy(u => u.MaNguoiDung)
            .Select(u => (long?)u.MaNguoiDung)
            .FirstOrDefaultAsync(ct);
    }

    private static string DetectSourceLabel(DuLieuThuThap item)
    {
        if (!string.IsNullOrWhiteSpace(item.MaNguonNavigation?.TenNguon))
            return item.MaNguonNavigation.TenNguon;
        if (!string.IsNullOrWhiteSpace(item.Urltin))
        {
            if (item.Urltin.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase)) return "TikTok";
            if (item.Urltin.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)) return "Facebook";
        }
        return "Mạng xã hội";
    }

    private static string BuildListingDescription(DuLieuThuThap item, string cleanBody)
    {
        return string.IsNullOrWhiteSpace(cleanBody) ? string.Empty : cleanBody.Trim();
    }

    private static string StripWardPrefix(string normalized)
    {
        if (normalized.StartsWith("phuong ", StringComparison.Ordinal)) return normalized[7..].Trim();
        if (normalized.StartsWith("thi tran ", StringComparison.Ordinal)) return normalized[9..].Trim();
        if (normalized.StartsWith("xa ", StringComparison.Ordinal)) return normalized[3..].Trim();
        return normalized.Trim();
    }

    private async Task<string?> ResolveAndDownloadImagesJsonAsync(DuLieuThuThap item, CancellationToken ct)
    {
        var rawUrls = ExtractImageUrlsFromJson(item.DuLieuGocJson);
        if (rawUrls.Count == 0) return null;

        var webRoot = string.IsNullOrWhiteSpace(env.WebRootPath)
            ? Path.Combine(env.ContentRootPath, "wwwroot")
            : env.WebRootPath;
        var relDir = $"/uploads/crawled/dl_{item.MaDuLieu}";
        var absDir = Path.Combine(webRoot, "uploads", "crawled", $"dl_{item.MaDuLieu}");

        var savedPaths = new List<string>();
        var seenHashes = new HashSet<string>(StringComparer.Ordinal);
        var idx = 0;

        foreach (var rawUrl in rawUrls.Take(10))
        {
            if (ct.IsCancellationRequested) break;
            if (rawUrl.StartsWith("/", StringComparison.Ordinal))
            {
                if (!savedPaths.Contains(rawUrl, StringComparer.OrdinalIgnoreCase))
                    savedPaths.Add(rawUrl);
                continue;
            }

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, rawUrl);
                if (rawUrl.Contains("tiktok", StringComparison.OrdinalIgnoreCase))
                    req.Headers.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");
                else if (rawUrl.Contains("fbcdn", StringComparison.OrdinalIgnoreCase) || rawUrl.Contains("facebook", StringComparison.OrdinalIgnoreCase))
                    req.Headers.TryAddWithoutValidation("Referer", "https://www.facebook.com/");

                using var resp = await ImageHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode) continue;

                var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "";
                if (!mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) continue;

                var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                if (bytes.Length < 1024 || bytes.Length > 8 * 1024 * 1024) continue;

                var hash = Convert.ToHexString(SHA256.HashData(bytes));
                if (!seenHashes.Add(hash)) continue;

                var ext = mediaType.ToLowerInvariant() switch
                {
                    "image/png" => ".png",
                    "image/webp" => ".webp",
                    "image/gif" => ".gif",
                    _ => ".jpg"
                };

                idx++;
                Directory.CreateDirectory(absDir);
                var fileName = $"img_{idx}{ext}";
                var absFile = Path.Combine(absDir, fileName);
                await File.WriteAllBytesAsync(absFile, bytes, ct);
                savedPaths.Add($"{relDir}/{fileName}");
            }
            catch
            {
                // Bỏ qua ảnh lỗi mạng hoặc link CDN đã hết hạn
            }
        }

        return savedPaths.Count > 0 ? string.Join(",", savedPaths) : null;
    }

    private static List<string> ExtractImageUrlsFromJson(string? json)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(json)) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddUrl(string? u)
        {
            var clean = (u ?? "").Trim();
            if (clean.Length < 8) return;
            if (!clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !clean.StartsWith("/", StringComparison.Ordinal))
                return;

            var key = clean;
            if (Uri.TryCreate(clean, UriKind.Absolute, out var parsed))
            {
                var fileName = Path.GetFileName(parsed.AbsolutePath);
                if (!string.IsNullOrWhiteSpace(fileName) && fileName.Contains('.'))
                    key = fileName.ToLowerInvariant();
            }

            if (seen.Add(key)) result.Add(clean);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return result;

            foreach (var arrKey in new[] { "images", "Images", "imageUrls", "ImageUrls", "photos", "Photos", "media", "Media" })
            {
                if (!root.TryGetProperty(arrKey, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                foreach (var el in arr.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.String)
                    {
                        AddUrl(el.GetString());
                    }
                    else if (el.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var subKey in new[] { "url", "uri", "src", "thumbnail", "image" })
                        {
                            if (el.TryGetProperty(subKey, out var sub) && sub.ValueKind == JsonValueKind.String)
                                AddUrl(sub.GetString());
                        }
                    }
                }
            }

            foreach (var singleKey in new[] { "coverUrl", "CoverUrl", "imageUrl", "ImageUrl", "thumbnail", "Thumbnail", "photoUrl", "anhDaiDien" })
            {
                if (root.TryGetProperty(singleKey, out var val) && val.ValueKind == JsonValueKind.String)
                    AddUrl(val.GetString());
            }
        }
        catch
        {
            // Bỏ qua JSON không hợp lệ
        }

        return result;
    }
}
