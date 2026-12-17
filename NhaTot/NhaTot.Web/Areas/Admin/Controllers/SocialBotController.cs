using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Areas.Admin.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Crawler;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public partial class SocialBotController : Controller
{
    private readonly NhaTotDbContext _context;

    public SocialBotController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: Admin/SocialBot (Trang quản lý danh mục Nguồn cào)
    public async Task<IActionResult> Index()
    {
        var nguonList = await _context.NguonDuLieus
            .AsNoTracking()
            .OrderByDescending(n => n.MaNguon)
            .ToListAsync();

        var countsBySource = await _context.DuLieuThuThaps
            .AsNoTracking()
            .Where(d => d.MaNguon != null)
            .GroupBy(d => d.MaNguon!.Value)
            .Select(g => new { MaNguon = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.MaNguon, x => x.Count);

        ViewBag.CountsBySource = countsBySource;
        ViewBag.TongSoNguon = nguonList.Count;
        ViewBag.SoNguonHoatDong = nguonList.Count(n => n.TrangThai == "ACTIVE");
        ViewBag.TongSoBaiCao = await _context.DuLieuThuThaps.CountAsync();

        return View(nguonList);
    }

    // GET: Admin/SocialBot/GetSourceById/5 (Lấy dữ liệu nguồn cào cho Modal Sửa)
    [HttpGet]
    public async Task<IActionResult> GetSourceById(int id)
    {
        var item = await _context.NguonDuLieus.AsNoTracking().FirstOrDefaultAsync(x => x.MaNguon == id);
        if (item == null)
            return Json(new { success = false, message = "Không tìm thấy nguồn dữ liệu!" });

        return Json(new { success = true, data = item });
    }

    // POST: Admin/SocialBot/ToggleSource/5 (Bật / Tắt Bot cào tự động)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleSource(int id)
    {
        try
        {
            var item = await _context.NguonDuLieus.FindAsync(id);
            if (item == null)
                return Json(new { success = false, message = "Không tìm thấy nguồn dữ liệu!" });

            item.TrangThai = (item.TrangThai == "ACTIVE") ? "INACTIVE" : "ACTIVE";
            _context.NguonDuLieus.Update(item);
            await _context.SaveChangesAsync();

            return Json(new
            {
                success = true,
                message = $"Đã {(item.TrangThai == "ACTIVE" ? "BẬT" : "TẮT")} nguồn: {item.TenNguon}",
                newStatus = item.TrangThai
            });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = "Lỗi hệ thống: " + ex.Message });
        }
    }

    // POST: Admin/SocialBot/SaveSource (Thêm mới / Cập nhật Nguồn cào)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSource([FromBody] NguonDuLieu model)
    {
        if (model == null || string.IsNullOrWhiteSpace(model.TenNguon))
            return BadRequest(new { success = false, message = "Tên nguồn cào không được để trống!" });

        var website = model.DiaChiWebsite?.Trim();
        if (string.IsNullOrWhiteSpace(website)
            || !Uri.TryCreate(website, UriKind.Absolute, out var seedUri)
            || (seedUri.Scheme != Uri.UriSchemeHttp && seedUri.Scheme != Uri.UriSchemeHttps))
        {
            return BadRequest(new { success = false, message = "URL nguồn phải là địa chỉ http:// hoặc https:// hợp lệ!" });
        }

        if (IsBlockedSocialHost(seedUri.Host) || HasBlockedSocialDomain(model.AllowedDomains))
        {
            return BadRequest(new { success = false, message = "Không hỗ trợ cào tự động Facebook/TikTok; vui lòng dùng biểu mẫu Nhập bài MXH." });
        }

        var normalizedSourceType = string.IsNullOrWhiteSpace(model.SourceType)
            ? "HTML_LISTING"
            : model.SourceType.Trim().ToUpperInvariant();
        if (normalizedSourceType is not ("HTML_LISTING" or "RSS_SITEMAP" or "JSON_FEED"))
        {
            return BadRequest(new { success = false, message = "Loại nguồn không hợp lệ (chỉ hỗ trợ HTML_LISTING, RSS_SITEMAP, JSON_FEED)." });
        }

        var normalizedAllowedDomains = NormalizeAllowedDomains(model.AllowedDomains, seedUri);
        var normalizedInterval = model.MinRequestIntervalSeconds <= 0
            ? 5
            : Math.Clamp(model.MinRequestIntervalSeconds, 1, 300);
        var normalizedStatus = string.Equals(model.TrangThai, "INACTIVE", StringComparison.OrdinalIgnoreCase)
            ? "INACTIVE"
            : "ACTIVE";

        try
        {
            if (model.MaNguon == 0)
            {
                var entity = new NguonDuLieu
                {
                    TenNguon = model.TenNguon.Trim(),
                    DiaChiWebsite = website,
                    PhamViSuDung = model.PhamViSuDung?.Trim(),
                    GhiChuGiayPhep = model.GhiChuGiayPhep?.Trim(),
                    TrangThai = normalizedStatus,
                    AllowedDomains = normalizedAllowedDomains,
                    SourceType = normalizedSourceType,
                    ParserConfigJson = model.ParserConfigJson?.Trim(),
                    MinRequestIntervalSeconds = normalizedInterval
                };
                _context.NguonDuLieus.Add(entity);
                await _context.SaveChangesAsync();
                return Json(new { success = true, maNguon = entity.MaNguon, message = "Thêm nguồn cào dữ liệu mới thành công!" });
            }
            else
            {
                var existing = await _context.NguonDuLieus.FindAsync(model.MaNguon);
                if (existing == null)
                    return NotFound(new { success = false, message = "Không tìm thấy nguồn dữ liệu!" });

                existing.TenNguon = model.TenNguon.Trim();
                existing.DiaChiWebsite = website;
                existing.PhamViSuDung = model.PhamViSuDung?.Trim();
                existing.GhiChuGiayPhep = model.GhiChuGiayPhep?.Trim();
                existing.TrangThai = string.IsNullOrWhiteSpace(model.TrangThai) ? existing.TrangThai : normalizedStatus;
                existing.AllowedDomains = normalizedAllowedDomains;
                existing.SourceType = normalizedSourceType;
                existing.ParserConfigJson = model.ParserConfigJson?.Trim();
                existing.MinRequestIntervalSeconds = normalizedInterval;

                _context.NguonDuLieus.Update(existing);
                await _context.SaveChangesAsync();
                return Json(new { success = true, maNguon = existing.MaNguon, message = "Cập nhật cấu hình nguồn cào thành công!" });
            }
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { success = false, message = "Lỗi khi lưu dữ liệu: " + ex.Message });
        }
    }

    // POST: Admin/SocialBot/DeleteSource/5 (Xóa nguồn cào)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSource(int id)
    {
        try
        {
            var item = await _context.NguonDuLieus.FindAsync(id);
            if (item == null)
                return NotFound(new { success = false, message = "Không tìm thấy nguồn dữ liệu cần xóa!" });

            bool hasData = await _context.DuLieuThuThaps.AnyAsync(d => d.MaNguon == id);
            bool hasRuns = await _context.CrawlRuns.AnyAsync(r => r.SourceId == id);
            if (hasData || hasRuns)
            {
                return BadRequest(new { success = false, message = "Không thể xóa nguồn này vì đã có dữ liệu hoặc lịch sử lượt quét lưu trữ trong hệ thống!" });
            }

            _context.NguonDuLieus.Remove(item);
            await _context.SaveChangesAsync();
            return Json(new { success = true, message = "Xóa nguồn cào thành công!" });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { success = false, message = "Lỗi khi xóa: " + ex.Message });
        }
    }

    // GET: Admin/SocialBot/SocialIntake (Biểu mẫu nhập bài nhu cầu từ MXH - không cào ngầm FB/TikTok)
    [HttpGet]
    public IActionResult SocialIntake()
    {
        return View(new SocialIntakeModel());
    }

    // POST: Admin/SocialBot/SocialIntake
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SocialIntake(
        SocialIntakeModel model,
        [FromServices] CrawlExtractionService extraction,
        CancellationToken ct = default)
    {
        var rawText = !string.IsNullOrWhiteSpace(model.Content)
            ? model.Content.Trim()
            : (model.NoiDung ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(rawText))
        {
            ModelState.AddModelError(nameof(model.Content), "Vui lòng nhập nội dung bài viết cần nạp.");
        }

        var rawUrl = model.OriginalUrl?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var origUri)
            || (origUri.Scheme != Uri.UriSchemeHttp && origUri.Scheme != Uri.UriSchemeHttps))
        {
            ModelState.AddModelError(nameof(model.OriginalUrl), "URL bài viết gốc phải là liên kết http:// hoặc https:// hợp lệ.");
        }

        if (!ModelState.IsValid)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(model);
        }

        var canonicalUrl = CrawlImportService.CanonicalUrl(origUri!.AbsoluteUri);
        if (string.IsNullOrWhiteSpace(canonicalUrl))
            canonicalUrl = origUri.AbsoluteUri;
        if (canonicalUrl.Length > 1500)
            canonicalUrl = canonicalUrl[..1500];

        var cleanTitle = RealEstateTextExtractor.CleanIcons(rawText);
        if (string.IsNullOrWhiteSpace(cleanTitle)) cleanTitle = rawText;
        if (cleanTitle.Length > 500) cleanTitle = cleanTitle[..500];

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawText.Normalize().Trim())));
        var catalog = await extraction.LoadCatalogAsync(ct);

        var entity = new DuLieuThuThap
        {
            MaNguon = null,
            Urltin = canonicalUrl,
            CanonicalUrlHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalUrl))),
            TieuDe = cleanTitle,
            NoiDungGoc = rawText,
            HashNoiDung = hash,
            NgayThuThap = DateTime.UtcNow,
            TrangThaiXuLy = "NEW"
        };

        CrawlExtractionService.Apply(entity, catalog);

        var submittedTx = model.TransactionType is "BAN" or "CHO_THUE" ? model.TransactionType : null;
        if (string.IsNullOrWhiteSpace(entity.LoaiGiaoDichDaDuyet) && !string.IsNullOrWhiteSpace(entity.LoaiNoiDungDaDuyet))
        {
            entity.LoaiGiaoDichDaDuyet = submittedTx;
        }

        entity.DuLieuGocJson = JsonSerializer.Serialize(new
        {
            origin = "USER_SHARED",
            provenance = "Bài do người dùng chia sẻ",
            allowContactShare = model.AllowContactShare,
            customerName = model.CustomerName?.Trim(),
            phone = model.Phone?.Trim(),
            transactionType = entity.LoaiGiaoDichDaDuyet ?? submittedTx,
            contentType = entity.LoaiNoiDungDaDuyet
        });

        entity.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
        {
            BuocXuLy = "SOCIAL_INTAKE_USER_SHARED",
            KetQua = "USER_SHARED",
            ThoiDiem = DateTime.UtcNow,
            ChiTiet = Truncate($"Bài do người dùng chia sẻ (MXH); URL gốc: {canonicalUrl}; chia sẻ liên hệ: {(model.AllowContactShare ? "Có" : "Không")}", 1000)
        });

        var existingByHash = await _context.DuLieuThuThaps
            .FirstOrDefaultAsync(x => x.HashNoiDung == hash, ct);
        if (existingByHash != null)
        {
            TempData["IntakeMessage"] = $"Bài viết đã tồn tại trong hệ thống (#{existingByHash.MaDuLieu}). Vui lòng kiểm duyệt bài hiện có.";
            return RedirectToAction(nameof(Duyet), new { id = existingByHash.MaDuLieu });
        }

        _context.DuLieuThuThaps.Add(entity);
        await _context.SaveChangesAsync(ct);

        int? resolvedProvinceId = null;
        int? resolvedDistrictId = null;
        if (entity.MaPhuongXaDaDuyet.HasValue)
        {
            var wardMeta = catalog.WardItems.FirstOrDefault(w => w.Id == entity.MaPhuongXaDaDuyet.Value);
            resolvedDistrictId = wardMeta?.DistrictId;
            resolvedProvinceId = wardMeta?.ProvinceId;
        }
        else if (!string.IsNullOrWhiteSpace(entity.TinhNguon))
        {
            var provNorm = RealEstateTextExtractor.Normalize(entity.TinhNguon);
            var provMatch = await _context.TinhThanhs.AsNoTracking()
                .Where(t => t.TenTinh != null)
                .ToListAsync(ct);
            resolvedProvinceId = provMatch
                .FirstOrDefault(t => RealEstateTextExtractor.Normalize(t.TenTinh!).Contains(provNorm, StringComparison.Ordinal))
                ?.MaTinh;
        }

        var exactNum = RealEstateTextExtractor.TryParseGiaRaoVnd(entity.GiaRaoVnd);
        var budgetMin = entity.GiaMinVnd ?? exactNum;
        var budgetMax = entity.GiaMaxVnd ?? exactNum;

        long? createdByUserId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;

        var lead = new LeadKhachHangNhuCau
        {
            MaDuLieu = entity.MaDuLieu,
            TenKhachHang = TruncateNullable(model.CustomerName, 150),
            SoDienThoai = TruncateNullable(model.Phone, 30),
            LinkProfileMxh = canonicalUrl,
            NoiDungNhuCau = rawText,
            NguonMxh = "Bài do người dùng chia sẻ",
            MaPhuongXa = entity.MaPhuongXaDaDuyet,
            MaQuanHuyen = resolvedDistrictId,
            MaTinh = resolvedProvinceId,
            MaLoaiBds = entity.MaLoaiBdsDaDuyet,
            LoaiGiaoDich = entity.LoaiGiaoDichDaDuyet ?? submittedTx,
            NganSachMinVnd = budgetMin,
            NganSachMaxVnd = budgetMax,
            DienTichMin = entity.DienTich,
            AllowContactShare = model.AllowContactShare,
            ApprovalStatus = "PENDING",
            NgayQuet = DateTime.UtcNow,
            CreatedByUserId = createdByUserId
        };
        _context.LeadKhachHangNhuCaus.Add(lead);
        await _context.SaveChangesAsync(ct);

        TempData["IntakeMessage"] = $"Đã nạp bài chia sẻ #{entity.MaDuLieu} ({entity.TrangThaiXuLy}). Bài chỉ được ghép sau khi Admin kiểm duyệt.";
        return RedirectToAction(nameof(Duyet), new { id = entity.MaDuLieu });
    }

    // GET: Admin/SocialBot/NhatKyXuLy (Xem nhật ký bóc tách dữ liệu ETL / NLP)
    public async Task<IActionResult> NhatKyXuLy(string? ketQua, string? searchKeyword)
    {
        ViewBag.CurrentKetQua = ketQua ?? "ALL";
        ViewBag.SearchKeyword = searchKeyword;

        var query = _context.LichSuXuLyDuLieus
            .Include(l => l.MaDuLieuNavigation)
                .ThenInclude(d => d!.MaNguonNavigation)
            .AsQueryable();

        if (!string.IsNullOrEmpty(ketQua) && ketQua != "ALL")
        {
            query = query.Where(l => l.KetQua == ketQua);
        }

        if (!string.IsNullOrWhiteSpace(searchKeyword))
        {
            string kw = searchKeyword.Trim().ToLower();
            query = query.Where(l => (l.BuocXuLy != null && l.BuocXuLy.ToLower().Contains(kw)) ||
                                     (l.ChiTiet != null && l.ChiTiet.ToLower().Contains(kw)));
        }

        var list = await query.OrderByDescending(l => l.ThoiDiem).Take(250).ToListAsync();
        return View(list);
    }

    private static readonly string[] BlockedSocialHosts =
    [
        "facebook.com", "fb.com", "fb.watch", "tiktok.com"
    ];

    private static bool IsBlockedSocialHost(string host)
    {
        var h = host.Trim().TrimStart('.').ToLowerInvariant();
        return BlockedSocialHosts.Any(b => h == b || h.EndsWith("." + b, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasBlockedSocialDomain(string? allowedDomains)
    {
        if (string.IsNullOrWhiteSpace(allowedDomains)) return false;

        foreach (var part in allowedDomains.Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var clean = part.Trim().ToLowerInvariant();
            if (PublicWebCrawlerService.TryParseAllowedEntry(clean, out var parsedHost, out _))
            {
                clean = parsedHost;
            }
            else if (Uri.TryCreate(clean.Contains("://", StringComparison.Ordinal) ? clean : "http://" + clean, UriKind.Absolute, out var u))
            {
                clean = u.Host.ToLowerInvariant();
            }
            else
            {
                var slashIdx = clean.IndexOf('/');
                if (slashIdx > 0) clean = clean[..slashIdx];
                var colonIdx = clean.IndexOf(':');
                if (colonIdx > 0 && clean.IndexOf(':', colonIdx + 1) < 0)
                    clean = clean[..colonIdx];
            }

            if (!string.IsNullOrWhiteSpace(clean) && IsBlockedSocialHost(clean))
                return true;
        }

        return false;
    }

    private static string NormalizeAllowedDomains(string? allowedDomains, Uri seedUri)
    {
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            PublicWebCrawlerService.FormatUriHostPort(seedUri)
        };

        if (!string.IsNullOrWhiteSpace(allowedDomains))
        {
            foreach (var part in allowedDomains.Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                var clean = part.Trim();
                if (string.IsNullOrWhiteSpace(clean)) continue;

                string? normalized = null;
                if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    if (Uri.TryCreate(clean, UriKind.Absolute, out var u))
                        normalized = PublicWebCrawlerService.FormatUriHostPort(u);
                }
                else if (PublicWebCrawlerService.TryParseAllowedEntry(clean, out var parsedHost, out var parsedPort))
                {
                    normalized = parsedPort.HasValue ? $"{parsedHost}:{parsedPort.Value}" : parsedHost;
                }

                if (!string.IsNullOrWhiteSpace(normalized))
                    hosts.Add(normalized);
            }
        }

        var joined = string.Join(",", hosts.OrderBy(h => h, StringComparer.OrdinalIgnoreCase));
        return joined.Length <= 1000 ? joined : joined[..1000];
    }

    private static string Truncate(string value, int maxLen) =>
        value.Length <= maxLen ? value : value[..maxLen];

    private static string? TruncateNullable(string? value, int maxLen) =>
        string.IsNullOrWhiteSpace(value) ? null : Truncate(value.Trim(), maxLen);
}
