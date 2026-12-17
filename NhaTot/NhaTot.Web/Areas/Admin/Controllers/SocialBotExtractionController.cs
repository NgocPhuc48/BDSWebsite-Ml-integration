using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NhaTot.Web.Areas.Admin.Controllers;

public partial class SocialBotController
{
    [HttpGet]
    public async Task<IActionResult> DuLieu(
        int page = 1,
        string? status = null,
        string? contentLabel = null,
        bool showNoise = false,
        [FromServices] RealEstatePostClassifierService? classifier = null,
        [FromServices] CrawlPublishService? publisher = null,
        CancellationToken ct = default)
    {
        const int pageSize = 25;
        var currentStatus = (status ?? "ALL").Trim().ToUpperInvariant();
        var currentLabel = (contentLabel ?? "ALL").Trim().ToUpperInvariant();
        if (currentLabel is not ("ALL" or "OFFER" or "DEMAND" or "NOISE"))
            currentLabel = "ALL";
        if (currentLabel == "NOISE")
            showNoise = true;

        var statusQuery = _context.DuLieuThuThaps.AsNoTracking();
        statusQuery = currentStatus switch
        {
            "PENDING" => statusQuery.Where(x => x.TrangThaiXuLy == "NEW" || x.TrangThaiXuLy == "EXTRACTED" || x.TrangThaiXuLy == "NEEDS_REVIEW"),
            "APPROVED" => statusQuery.Where(x => x.TrangThaiXuLy == "APPROVED"),
            "REJECTED" => statusQuery.Where(x => x.TrangThaiXuLy == "REJECTED"),
            _ => statusQuery
        };

        var noiseCount = await statusQuery.CountAsync(x => x.LoaiNoiDungDaDuyet == "NOISE", ct);

        var query = statusQuery;
        if (currentLabel is "OFFER" or "DEMAND" or "NOISE")
        {
            query = query.Where(x => x.LoaiNoiDungDaDuyet == currentLabel);
        }
        else if (!showNoise && currentStatus != "REJECTED")
        {
            query = query.Where(x => x.LoaiNoiDungDaDuyet == null || x.LoaiNoiDungDaDuyet != "NOISE");
        }

        var totalItems = await query.CountAsync(ct);
        page = PaginationViewModel.NormalizePage(page, pageSize, totalItems);
        ViewBag.Pagination = new PaginationViewModel(page, pageSize, totalItems)
        {
            ExtraQuery = new Dictionary<string, string>
            {
                ["status"] = currentStatus,
                ["contentLabel"] = currentLabel,
                ["showNoise"] = showNoise ? "true" : "false"
            }
        };
        ViewBag.CurrentStatus = currentStatus;
        ViewBag.CurrentLabel = currentLabel;
        ViewBag.ShowNoise = showNoise;
        ViewBag.NoiseCount = noiseCount;

        // Phase 1 (ID-first pagination): sort only lightweight scalar columns so SQL Server never spills NVARCHAR(MAX) LOBs (DuLieuGocJson/NoiDungGoc) into tempdb
        var pageIds = await query
            .OrderByDescending(x => x.NgayDangNguon ?? x.NgayThuThap)
            .ThenByDescending(x => x.NgayThuThap)
            .ThenByDescending(x => x.MaDuLieu)
            .Select(x => x.MaDuLieu)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = new List<DuLieuThuThap>(pageIds.Count);
        if (pageIds.Count > 0)
        {
            System.Linq.Expressions.ParameterExpression param = System.Linq.Expressions.Expression.Parameter(typeof(DuLieuThuThap), "d");
            System.Linq.Expressions.MemberExpression prop = System.Linq.Expressions.Expression.Property(param, nameof(DuLieuThuThap.MaDuLieu));
            System.Linq.Expressions.Expression? orBody = null;
            foreach (var pid in pageIds)
            {
                var eq = System.Linq.Expressions.Expression.Equal(prop, System.Linq.Expressions.Expression.Constant(pid, typeof(long)));
                orBody = orBody == null ? eq : System.Linq.Expressions.Expression.OrElse(orBody, eq);
            }
            var idPredicate = System.Linq.Expressions.Expression.Lambda<Func<DuLieuThuThap, bool>>(orBody!, param);

            var fetchedRows = await _context.DuLieuThuThaps
                .AsNoTracking()
                .Where(idPredicate)
                .Select(x => new DuLieuThuThap
                {
                    MaDuLieu = x.MaDuLieu,
                    MaNguon = x.MaNguon,
                    MaTinNguon = x.MaTinNguon,
                    Urltin = x.Urltin,
                    TieuDe = x.TieuDe,
                    NoiDungGoc = x.NoiDungGoc,
                    MaLoaiBdsDaDuyet = x.MaLoaiBdsDaDuyet,
                    MaPhuongXaDaDuyet = x.MaPhuongXaDaDuyet,
                    LoaiGiaoDichDaDuyet = x.LoaiGiaoDichDaDuyet,
                    LoaiNoiDungDaDuyet = x.LoaiNoiDungDaDuyet,
                    LoaiBdsnguon = x.LoaiBdsnguon,
                    TinhNguon = x.TinhNguon,
                    PhuongXaNguon = x.PhuongXaNguon,
                    GiaRaoVnd = x.GiaRaoVnd,
                    GiaMinVnd = x.GiaMinVnd,
                    GiaMaxVnd = x.GiaMaxVnd,
                    DienTich = x.DienTich,
                    NgayDangNguon = x.NgayDangNguon,
                    NgayThuThap = x.NgayThuThap,
                    TrangThaiXuLy = x.TrangThaiXuLy,
                    MaNguonNavigation = x.MaNguonNavigation == null ? null : new NguonDuLieu
                    {
                        MaNguon = x.MaNguonNavigation.MaNguon,
                        TenNguon = x.MaNguonNavigation.TenNguon,
                        SourceType = x.MaNguonNavigation.SourceType
                    }
                })
                .ToListAsync(ct);

            var byId = fetchedRows.ToDictionary(x => x.MaDuLieu);
            foreach (var pid in pageIds)
            {
                if (byId.TryGetValue(pid, out var row))
                    items.Add(row);
            }
        }

        if (classifier != null && items.Count > 0)
        {
            var nlpModel = await classifier.GetModelAsync(ct);
            ViewBag.ClassifierMap = items.ToDictionary(x => x.MaDuLieu, x => nlpModel.Predict(x.TieuDe, x.NoiDungGoc));
        }

        if (publisher != null && items.Count > 0)
        {
            ViewBag.PublishedListingMap = await publisher.GetPublishedListingMapAsync(items.Select(x => x.MaDuLieu), ct);
        }

        return View(items);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AutoTriagePending(
        [FromServices] RealEstatePostClassifierService classifier,
        [FromServices] CrawlExtractionService extraction,
        [FromServices] IMatchingNotificationService matching,
        CancellationToken ct)
    {
        var nlpModel = await classifier.GetModelAsync(ct);
        var catalog = await extraction.LoadCatalogAsync(ct);
        var pendingItems = await _context.DuLieuThuThaps
            .Include(x => x.MaNguonNavigation)
            .Where(x => x.TrangThaiXuLy == "NEW" || x.TrangThaiXuLy == "EXTRACTED" || x.TrangThaiXuLy == "NEEDS_REVIEW")
            .OrderByDescending(x => x.NgayDangNguon ?? x.NgayThuThap)
            .ThenByDescending(x => x.NgayThuThap)
            .ThenByDescending(x => x.MaDuLieu)
            .Take(200)
            .ToListAsync(ct);

        var autoRejected = 0;
        var autoApproved = 0;
        var keptForReview = 0;

        foreach (var item in pendingItems)
        {
            if (ct.IsCancellationRequested) break;

            if (string.Equals(item.TrangThaiXuLy, "NEW", StringComparison.OrdinalIgnoreCase))
            {
                CrawlExtractionService.Apply(item, catalog);
            }

            var cls = nlpModel.Predict(item.TieuDe, item.NoiDungGoc);
            if (cls.Label == PostIntentLabel.Noise && cls.NoiseProb >= 0.65)
            {
                item.LoaiNoiDungDaDuyet = "NOISE";
                item.TrangThaiXuLy = "REJECTED";
                item.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
                {
                    BuocXuLy = "AUTO_REJECT_NLP_NOISE",
                    KetQua = "REJECTED",
                    ThoiDiem = DateTime.UtcNow,
                    ChiTiet = $"NLP phân loại NOISE ({cls.NoiseProb:P0}): {cls.Reason}"
                });
                autoRejected++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.LoaiNoiDungDaDuyet) && cls.Label != PostIntentLabel.Noise && cls.Confidence >= 0.72)
            {
                item.LoaiNoiDungDaDuyet = cls.Label == PostIntentLabel.Demand ? "DEMAND" : "OFFER";
            }

            var hasPrice = !string.IsNullOrWhiteSpace(item.GiaRaoVnd)
                || item.GiaMinVnd.HasValue
                || item.GiaMaxVnd.HasValue;
            var provNorm = RealEstateTextExtractor.Normalize(item.TinhNguon ?? "");
            var validProv = provNorm.Contains("nghe an", StringComparison.Ordinal) || provNorm.Contains("ha tinh", StringComparison.Ordinal);
            var validUrl = Uri.TryCreate(item.Urltin, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            var isDemand = string.Equals(item.LoaiNoiDungDaDuyet, "DEMAND", StringComparison.OrdinalIgnoreCase);
            var isOffer = string.Equals(item.LoaiNoiDungDaDuyet, "OFFER", StringComparison.OrdinalIgnoreCase);

            var confidentClean = cls.Label != PostIntentLabel.Noise
                && (cls.OfferProb >= 0.78 || cls.DemandProb >= 0.78)
                && item.MaLoaiBdsDaDuyet is > 0
                && hasPrice
                && validProv
                && validUrl
                && (isDemand || (isOffer && item.DienTich.HasValue));

            if (confidentClean)
            {
                item.TrangThaiXuLy = "APPROVED";
                item.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
                {
                    BuocXuLy = "AUTO_APPROVE_NLP_TRIAGE",
                    KetQua = "APPROVED",
                    ThoiDiem = DateTime.UtcNow,
                    ChiTiet = $"NLP phân loại {cls.Label} ({cls.Confidence:P0}) đủ trường sạch, tự động duyệt."
                });

                await _context.SaveChangesAsync(ct);

                if (isDemand)
                {
                    var lead = await _context.LeadKhachHangNhuCaus.FirstOrDefaultAsync(l => l.MaDuLieu == item.MaDuLieu, ct);
                    var exactNum = RealEstateTextExtractor.TryParseGiaRaoVnd(item.GiaRaoVnd);
                    int? districtId = null;
                    int? provinceId = null;
                    if (item.MaPhuongXaDaDuyet.HasValue)
                    {
                        var ward = await _context.PhuongXas.AsNoTracking()
                            .Include(w => w.MaQuanHuyenNavigation)
                            .FirstOrDefaultAsync(w => w.MaPhuongXa == item.MaPhuongXaDaDuyet.Value, ct);
                        districtId = ward?.MaQuanHuyen;
                        provinceId = ward?.MaQuanHuyenNavigation?.MaTinh;
                    }
                    if (!provinceId.HasValue && !string.IsNullOrWhiteSpace(item.TinhNguon))
                    {
                        var provs = await _context.TinhThanhs.AsNoTracking().Where(t => t.TenTinh != null).ToListAsync(ct);
                        provinceId = provs.FirstOrDefault(t => RealEstateTextExtractor.Normalize(t.TenTinh!).Contains(provNorm, StringComparison.Ordinal))?.MaTinh;
                    }

                    if (lead == null)
                    {
                        lead = new LeadKhachHangNhuCau
                        {
                            MaDuLieu = item.MaDuLieu,
                            AllowContactShare = false,
                            NguonMxh = item.MaNguonNavigation?.TenNguon ?? "SocialBot",
                            NgayQuet = DateTime.UtcNow
                        };
                        _context.LeadKhachHangNhuCaus.Add(lead);
                    }

                    lead.MaLoaiBds = item.MaLoaiBdsDaDuyet;
                    lead.MaTinh = provinceId;
                    lead.MaQuanHuyen = districtId;
                    lead.MaPhuongXa = item.MaPhuongXaDaDuyet;
                    lead.LoaiGiaoDich = item.LoaiGiaoDichDaDuyet ?? "BAN";
                    lead.NganSachMinVnd = item.GiaMinVnd ?? exactNum;
                    lead.NganSachMaxVnd = item.GiaMaxVnd ?? exactNum;
                    lead.DienTichMin = item.DienTich;
                    lead.LinkProfileMxh = item.Urltin;
                    lead.NoiDungNhuCau = string.IsNullOrWhiteSpace(item.NoiDungGoc) ? item.TieuDe : item.NoiDungGoc;
                    lead.ApprovalStatus = "APPROVED";
                    await _context.SaveChangesAsync(ct);
                    await matching.OnDemandLeadApprovedAsync(lead.MaLead, ct);
                }
                else
                {
                    await matching.OnCrawlDataApprovedAsync(item.MaDuLieu, ct);
                }

                autoApproved++;
            }
            else
            {
                keptForReview++;
            }
        }

        await _context.SaveChangesAsync(ct);
        TempData["ExtractionMessage"] =
            $"Đã phân loại tự động {pendingItems.Count} bài chờ xử lý: tự loại {autoRejected} bài rác (NOISE), tự duyệt & ghép {autoApproved} bài sạch, giữ lại {keptForReview} bài cần kiểm tra tay.";
        return RedirectToAction(nameof(DuLieu));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RetrainNlpClassifier(
        [FromServices] RealEstatePostClassifierService classifier,
        CancellationToken ct)
    {
        var (total, offerCount, demandCount, noiseCount, acc) = await classifier.RetrainAsync(ct);
        TempData["ExtractionMessage"] =
            $"Đã huấn luyện lại bộ phân loại NLP (TF-IDF + Logistic Regression): {total} mẫu (OFFER: {offerCount}, DEMAND: {demandCount}, NOISE: {noiseCount}), độ chính xác tập học {acc:P1}.";
        return RedirectToAction(nameof(DuLieu));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ExtractPending([FromServices] CrawlExtractionService extraction, CancellationToken ct)
    {
        try
        {
            var count = await extraction.ProcessPendingAsync(ct);
            TempData["ExtractionMessage"] = $"Đã bóc tách {count} bài NEW. Mỗi lần xử lý tối đa 100 bài; các bài thiếu thông tin cần kiểm tra lại.";
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            TempData["ExtractionMessage"] = "Không xử lý được dữ liệu. Kiểm tra kết nối database rồi thử lại.";
        }
        catch (DbUpdateException) { TempData["ExtractionMessage"] = "Không lưu được kết quả bóc tách. Hãy thử lại."; }
        return RedirectToAction(nameof(DuLieu));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAllDuLieu(CancellationToken ct)
    {
        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            await _context.LichSuXuLyDuLieus.Where(x => x.MaDuLieu != null).ExecuteDeleteAsync(ct);
            await _context.LeadKhachHangNhuCaus.Where(x => x.MaDuLieu != null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.MaDuLieu, (long?)null), ct);
            var deleted = await _context.DuLieuThuThaps.ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);

            var provider = _context.Database.ProviderName ?? "";
            if (provider.Contains("SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                await _context.Database.ExecuteSqlRawAsync("DBCC CHECKIDENT ('DuLieuThuThap', RESEED, 0)", ct);
            }
            else
            {
                await _context.Database.ExecuteSqlRawAsync("ALTER TABLE `DuLieuThuThap` AUTO_INCREMENT = 1", ct);
            }

            TempData["ExtractionMessage"] = $"Đã xóa toàn bộ {deleted} bài viết đã thu thập và đặt lại bộ đếm về 0.";
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            TempData["ExtractionMessage"] = "Không xóa được dữ liệu. Kiểm tra kết nối database rồi thử lại.";
        }
        catch (DbUpdateException)
        {
            TempData["ExtractionMessage"] = "Không xóa được dữ liệu do ràng buộc khóa ngoại.";
        }
        return RedirectToAction(nameof(DuLieu));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteDuLieu(long id, CancellationToken ct)
    {
        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            await _context.LichSuXuLyDuLieus.Where(x => x.MaDuLieu == id).ExecuteDeleteAsync(ct);
            await _context.LeadKhachHangNhuCaus.Where(x => x.MaDuLieu == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.MaDuLieu, (long?)null), ct);
            var deleted = await _context.DuLieuThuThaps.Where(x => x.MaDuLieu == id).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);

            if (deleted > 0 && !await _context.DuLieuThuThaps.AnyAsync(ct))
            {
                var provider = _context.Database.ProviderName ?? "";
                if (provider.Contains("SqlServer", StringComparison.OrdinalIgnoreCase))
                    await _context.Database.ExecuteSqlRawAsync("DBCC CHECKIDENT ('DuLieuThuThap', RESEED, 0)", ct);
                else
                    await _context.Database.ExecuteSqlRawAsync("ALTER TABLE `DuLieuThuThap` AUTO_INCREMENT = 1", ct);
            }

            TempData["ExtractionMessage"] = deleted > 0
                ? $"Đã xóa bài #{id}."
                : $"Không tìm thấy bài #{id} để xóa.";
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            TempData["ExtractionMessage"] = "Không xóa được dữ liệu. Kiểm tra kết nối database rồi thử lại.";
        }
        catch (DbUpdateException)
        {
            TempData["ExtractionMessage"] = "Không xóa được bài viết do ràng buộc khóa ngoại.";
        }
        return RedirectToAction(nameof(DuLieu));
    }

    public sealed record ResolveProvinceRequest(long Id, string? Address);

    private static string? DetectNgheAnHaTinh(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var norm = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var ch in norm)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch == 'đ' || ch == 'Đ' ? 'd' : char.ToLowerInvariant(ch));
        }
        var s = sb.ToString();
        if (s.Contains("nghe an") || s.Contains("vinh,")) return "Nghệ An";
        if (s.Contains("ha tinh")) return "Hà Tĩnh";
        return null;
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResolveProvince([FromBody] ResolveProvinceRequest req,
        [FromServices] IConfiguration config, [FromServices] IHttpClientFactory httpFactory,
        [FromServices] IMemoryCache cache, CancellationToken ct)
    {
        var address = (req?.Address ?? "").Trim();
        if (string.IsNullOrWhiteSpace(address) || address == "—")
            return Json(new { province = (string?)null });

        var cacheKey = "geo-province:" + address.ToLowerInvariant();
        if (!cache.TryGetValue<string?>(cacheKey, out var province))
        {
            province = DetectNgheAnHaTinh(address);
            var http = httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(10);

            if (province is null)
            {
                var apiKey = config["GoogleMaps:ApiKey"] ?? Environment.GetEnvironmentVariable("GOOGLE_MAPS_API_KEY");
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    try
                    {
                        var url = $"https://maps.googleapis.com/maps/api/geocode/json?address={Uri.EscapeDataString(address + ", Vietnam")}&language=vi&region=vn&key={Uri.EscapeDataString(apiKey)}";
                        using var res = await http.GetAsync(url, ct);
                        if (res.IsSuccessStatusCode)
                        {
                            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                            if (doc.RootElement.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in results.EnumerateArray())
                                {
                                    if (item.TryGetProperty("address_components", out var comps))
                                    {
                                        foreach (var c in comps.EnumerateArray())
                                        {
                                            var longName = c.TryGetProperty("long_name", out var ln) ? ln.GetString() : null;
                                            province = DetectNgheAnHaTinh(longName);
                                            if (province != null) break;
                                        }
                                    }
                                    if (province == null && item.TryGetProperty("formatted_address", out var fa))
                                        province = DetectNgheAnHaTinh(fa.GetString());
                                    if (province != null) break;
                                }
                            }
                        }
                    }
                    catch { /* Fallback bên dưới nếu Google Maps lỗi */ }
                }

                if (province is null)
                {
                    try
                    {
                        using var nomReq = new HttpRequestMessage(HttpMethod.Get,
                            $"https://nominatim.openstreetmap.org/search?q={Uri.EscapeDataString(address + ", Vietnam")}&format=json&addressdetails=1&countrycodes=vn&limit=1");
                        nomReq.Headers.UserAgent.ParseAdd("NhaTot-SocialBot/1.0");
                        using var nomRes = await http.SendAsync(nomReq, ct);
                        if (nomRes.IsSuccessStatusCode)
                        {
                            using var doc = await JsonDocument.ParseAsync(await nomRes.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                            {
                                var first = doc.RootElement[0];
                                if (first.TryGetProperty("display_name", out var dn))
                                    province = DetectNgheAnHaTinh(dn.GetString());
                            }
                        }
                    }
                    catch { /* Bỏ qua nếu không gọi được geocoder */ }
                }
            }

            cache.Set(cacheKey, province, TimeSpan.FromHours(12));
        }

        if (province != null && req!.Id > 0)
        {
            await _context.DuLieuThuThaps
                .Where(x => x.MaDuLieu == req.Id && (x.TinhNguon == null || x.TinhNguon == ""))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.TinhNguon, province), ct);
        }

        return Json(new { province });
    }
}
