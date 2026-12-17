using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Areas.Admin.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.Crawler;

namespace NhaTot.Web.Areas.Admin.Controllers;

public partial class SocialBotController
{
    private static string? NormalizeProvinceChoice(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var norm = RealEstateTextExtractor.Normalize(value);
        if (norm.Contains("nghe an", StringComparison.Ordinal))
            return "Nghệ An";
        if (norm.Contains("ha tinh", StringComparison.Ordinal))
            return "Hà Tĩnh";
        return null;
    }

    private static string StripWardPrefixForReview(string normalizedWard)
    {
        if (normalizedWard.StartsWith("phuong ", StringComparison.Ordinal)) return normalizedWard[7..].Trim();
        if (normalizedWard.StartsWith("thi tran ", StringComparison.Ordinal)) return normalizedWard[9..].Trim();
        if (normalizedWard.StartsWith("xa ", StringComparison.Ordinal)) return normalizedWard[3..].Trim();
        return normalizedWard.Trim();
    }

    private static bool IsSocialUrl(Uri url)
    {
        var host = url.Host.ToLowerInvariant();
        return host == "facebook.com"
            || host.EndsWith(".facebook.com", StringComparison.OrdinalIgnoreCase)
            || host == "fb.com"
            || host.EndsWith(".fb.com", StringComparison.OrdinalIgnoreCase)
            || host == "fb.watch"
            || host.EndsWith(".fb.watch", StringComparison.OrdinalIgnoreCase)
            || host == "tiktok.com"
            || host.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSourceAllowlistedUrl(Uri url, NguonDuLieu source)
    {
        Uri? seedUri = null;
        if (!string.IsNullOrWhiteSpace(source.DiaChiWebsite)
            && Uri.TryCreate(source.DiaChiWebsite.Trim(), UriKind.Absolute, out var parsedSeed)
            && (parsedSeed.Scheme == Uri.UriSchemeHttp || parsedSeed.Scheme == Uri.UriSchemeHttps))
        {
            seedUri = parsedSeed;
        }

        var allowedTargets = PublicWebCrawlerService.BuildAllowedTargets(source.AllowedDomains, seedUri);
        return allowedTargets.Count > 0 && PublicWebCrawlerService.IsUriAllowed(url, allowedTargets);
    }

    private async Task ReviewChoices(CrawlReviewModel model, DuLieuThuThap entity, CancellationToken ct = default)
    {
        model.RawContent = RealEstateTextExtractor.CleanIcons(entity.NoiDungGoc);
        model.OriginalUrl = entity.Urltin;
        model.ExtractedLocation = string.Join(", ", new[] { entity.PhuongXaNguon, entity.TinhNguon }.Where(s => !string.IsNullOrWhiteSpace(s)));
        model.ExtractedType = entity.LoaiBdsnguon;
        model.Status = entity.TrangThaiXuLy;

        var types = await _context.LoaiBds.AsNoTracking().Where(x => x.TrangThai == true).ToListAsync(ct);
        model.PropertyTypes = types
            .OrderBy(x => (x.TenLoaiBds ?? "").StartsWith("Cho thuê", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(x => x.TenLoaiBds)
            .Select(x => new SelectListItem(x.TenLoaiBds, x.MaLoaiBds.ToString()))
            .ToList();

        var wards = await _context.PhuongXas.AsNoTracking()
            .Where(x => x.TrangThai == true)
            .Include(x => x.MaQuanHuyenNavigation)
                .ThenInclude(q => q!.MaTinhNavigation)
            .OrderBy(x => x.MaQuanHuyenNavigation!.MaTinhNavigation!.TenTinh)
            .ThenBy(x => x.MaQuanHuyenNavigation!.TenQuanHuyen)
            .ThenBy(x => x.TenPhuongXa)
            .ToListAsync(ct);

        model.Wards = wards.Select(w => new SelectListItem(
            $"{w.TenPhuongXa} ({w.MaQuanHuyenNavigation?.TenQuanHuyen}, {w.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh})",
            w.MaPhuongXa.ToString(),
            model.WardId == w.MaPhuongXa)).ToList();
    }

    [HttpGet]
    public async Task<IActionResult> Duyet(long id, CancellationToken ct = default)
    {
        var item = await _context.DuLieuThuThaps.FindAsync([id], ct);
        if (item == null) return NotFound();
        var detectedProvince = NormalizeProvinceChoice(item.TinhNguon) ?? NormalizeProvinceChoice(item.NoiDungGoc);
        int? propertyTypeId = item.MaLoaiBdsDaDuyet;
        if (!propertyTypeId.HasValue && !string.IsNullOrWhiteSpace(item.LoaiBdsnguon))
        {
            var mappedName = item.LoaiBdsnguon == "Đất" ? "Đất nền" : item.LoaiBdsnguon;
            propertyTypeId = await _context.LoaiBds
                .Where(x => x.TrangThai == true && x.TenLoaiBds == mappedName)
                .Select(x => (int?)x.MaLoaiBds)
                .FirstOrDefaultAsync(ct);
        }
        var cleanTitle = RealEstateTextExtractor.CleanIcons(item.TieuDe);
        var model = new CrawlReviewModel
        {
            Id = id,
            Title = string.IsNullOrWhiteSpace(cleanTitle) ? (item.TieuDe ?? "") : cleanTitle,
            ExactPrice = item.GiaRaoVnd,
            PriceMin = !string.IsNullOrWhiteSpace(item.GiaRaoVnd) ? null : item.GiaMinVnd,
            PriceMax = !string.IsNullOrWhiteSpace(item.GiaRaoVnd) ? null : item.GiaMaxVnd,
            Area = item.DienTich,
            PropertyTypeId = propertyTypeId,
            Province = detectedProvince,
            WardId = item.MaPhuongXaDaDuyet,
            TransactionType = item.LoaiGiaoDichDaDuyet ?? "BAN",
            ContentType = item.LoaiNoiDungDaDuyet ?? "OFFER"
        };
        await ReviewChoices(model, item, ct);
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Duyet(
        CrawlReviewModel model,
        string operation,
        [FromServices] IMatchingNotificationService matching,
        [FromServices] CrawlPublishService publisher,
        CancellationToken ct = default)
    {
        var item = await _context.DuLieuThuThaps.FindAsync([model.Id], ct);
        if (item == null) return NotFound();
        if (operation is not ("APPROVED" or "REJECTED" or "NEEDS_REVIEW")) return BadRequest();
        if (model.TransactionType is not ("BAN" or "CHO_THUE") || model.ContentType is not ("OFFER" or "DEMAND" or "NOISE"))
            ModelState.AddModelError("", "Loại giao dịch hoặc nội dung không hợp lệ.");
        if (operation == "APPROVED" && model.ContentType == "NOISE")
            ModelState.AddModelError(nameof(model.ContentType), "Bài đang gán nhãn Nhiễu (NOISE) không thể duyệt đăng lên Trang chủ. Hãy đổi nhãn sang Chào bán / Cần mua hoặc bấm Lưu nháp / Từ chối.");

        var type = await _context.LoaiBds.FirstOrDefaultAsync(x => x.MaLoaiBds == model.PropertyTypeId && x.TrangThai == true, ct);
        var normalizedProvince = NormalizeProvinceChoice(model.Province);

        string? finalExact = null;
        decimal? finalMin = null;
        decimal? finalMax = null;

        if (!string.IsNullOrWhiteSpace(model.ExactPrice))
        {
            finalExact = model.ExactPrice.Trim();
        }
        else if (model.PriceMin.HasValue || model.PriceMax.HasValue)
        {
            if (!model.PriceMin.HasValue || !model.PriceMax.HasValue)
                ModelState.AddModelError("", "Nếu nhập Khoảng giá thì cần nhập đủ cả GiaMinVND và GiaMaxVND.");
            else if (model.PriceMin.Value > model.PriceMax.Value)
                ModelState.AddModelError("", "Giá tối thiểu (GiaMinVND) không được lớn hơn Giá tối đa (GiaMaxVND).");
            else if (model.PriceMin.Value == model.PriceMax.Value)
                finalExact = model.PriceMin.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            else
            {
                finalMin = model.PriceMin.Value;
                finalMax = model.PriceMax.Value;
            }
        }

        if (model.PropertyTypeId.HasValue && type == null)
            ModelState.AddModelError(nameof(model.PropertyTypeId), "Loại BĐS không hợp lệ.");
        if (!string.IsNullOrWhiteSpace(model.Province) && normalizedProvince == null)
            ModelState.AddModelError(nameof(model.Province), "Địa phương chỉ hỗ trợ Nghệ An hoặc Hà Tĩnh.");

        if (operation == "APPROVED")
        {
            var hasAnyPrice = !string.IsNullOrWhiteSpace(finalExact) || (finalMin.HasValue && finalMax.HasValue);
            var areaRequired = model.ContentType == "OFFER";
            if (type == null || normalizedProvince == null || !hasAnyPrice || (areaRequired && model.Area is null))
                ModelState.AddModelError("", areaRequired
                    ? "Cần đủ loại BĐS, địa phương, Giá (hoặc Khoảng giá) và diện tích để duyệt tin chào bán/cho thuê."
                    : "Cần đủ loại BĐS, địa phương và Giá/Ngân sách để duyệt bài nhu cầu.");

            if (!Uri.TryCreate(item.Urltin, UriKind.Absolute, out var url)
                || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
            {
                ModelState.AddModelError("", "Bài gốc phải có URL http:// hoặc https:// hợp lệ.");
            }
            else if (item.MaNguon.HasValue)
            {
                var source = await _context.NguonDuLieus.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.MaNguon == item.MaNguon.Value, ct);
                if (source == null || !IsSourceAllowlistedUrl(url, source))
                {
                    ModelState.AddModelError("", "URL bài gốc không thuộc tên miền được phép của nguồn dữ liệu.");
                }
            }
            else if (!IsSocialUrl(url))
            {
                ModelState.AddModelError("", "Bài chia sẻ MXH phải có URL hợp lệ từ Facebook hoặc TikTok.");
            }
        }

        if (!ModelState.IsValid)
        {
            await ReviewChoices(model, item, ct);
            return View(model);
        }

        int? resolvedWardId = null;
        int? resolvedDistrictId = null;
        int? resolvedProvinceId = null;

        if (model.WardId.HasValue)
        {
            var selectedWard = await _context.PhuongXas.AsNoTracking()
                .Include(w => w.MaQuanHuyenNavigation)
                .FirstOrDefaultAsync(w => w.MaPhuongXa == model.WardId.Value && w.TrangThai == true, ct);
            if (selectedWard != null)
            {
                resolvedWardId = selectedWard.MaPhuongXa;
                resolvedDistrictId = selectedWard.MaQuanHuyen;
                resolvedProvinceId = selectedWard.MaQuanHuyenNavigation?.MaTinh;
            }
        }

        if (!resolvedWardId.HasValue && item.MaPhuongXaDaDuyet.HasValue)
        {
            var existingWard = await _context.PhuongXas.AsNoTracking()
                .Include(w => w.MaQuanHuyenNavigation)
                .FirstOrDefaultAsync(w => w.MaPhuongXa == item.MaPhuongXaDaDuyet.Value, ct);
            if (existingWard != null)
            {
                resolvedWardId = existingWard.MaPhuongXa;
                resolvedDistrictId = existingWard.MaQuanHuyen;
                resolvedProvinceId = existingWard.MaQuanHuyenNavigation?.MaTinh;
            }
        }

        if (!resolvedWardId.HasValue && normalizedProvince != null && !string.IsNullOrWhiteSpace(item.PhuongXaNguon))
        {
            var provNorm = RealEstateTextExtractor.Normalize(normalizedProvince);
            var wardBare = StripWardPrefixForReview(RealEstateTextExtractor.Normalize(item.PhuongXaNguon));
            var candidateWards = await _context.PhuongXas.AsNoTracking()
                .Include(x => x.MaQuanHuyenNavigation)
                    .ThenInclude(q => q!.MaTinhNavigation)
                .Where(x => x.TrangThai == true
                    && x.TenPhuongXa != null
                    && x.MaQuanHuyenNavigation != null
                    && x.MaQuanHuyenNavigation.MaTinhNavigation != null)
                .ToListAsync(ct);

            var matchedWard = candidateWards.FirstOrDefault(w =>
                RealEstateTextExtractor.Normalize(w.MaQuanHuyenNavigation!.MaTinhNavigation!.TenTinh ?? "").Contains(provNorm, StringComparison.Ordinal)
                && string.Equals(StripWardPrefixForReview(RealEstateTextExtractor.Normalize(w.TenPhuongXa!)), wardBare, StringComparison.Ordinal));

            if (matchedWard != null)
            {
                resolvedWardId = matchedWard.MaPhuongXa;
                resolvedDistrictId = matchedWard.MaQuanHuyen;
                resolvedProvinceId = matchedWard.MaQuanHuyenNavigation?.MaTinh;
            }
        }

        if (!resolvedProvinceId.HasValue && normalizedProvince != null)
        {
            var provNorm = RealEstateTextExtractor.Normalize(normalizedProvince);
            var provinces = await _context.TinhThanhs.AsNoTracking().Where(t => t.TenTinh != null).ToListAsync(ct);
            resolvedProvinceId = provinces
                .FirstOrDefault(t => RealEstateTextExtractor.Normalize(t.TenTinh!).Contains(provNorm, StringComparison.Ordinal))
                ?.MaTinh;
        }

        var before = JsonSerializer.Serialize(new
        {
            item.TieuDe, item.GiaRaoVnd, item.GiaMinVnd, item.GiaMaxVnd, item.DienTich, item.MaLoaiBdsDaDuyet,
            item.MaPhuongXaDaDuyet, item.TinhNguon, item.LoaiGiaoDichDaDuyet, item.LoaiNoiDungDaDuyet, item.TrangThaiXuLy
        });

        item.TieuDe = model.Title.Trim();
        item.GiaRaoVnd = finalExact;
        item.GiaMinVnd = finalMin;
        item.GiaMaxVnd = finalMax;
        item.DienTich = model.Area;
        item.MaLoaiBdsDaDuyet = model.PropertyTypeId;
        item.MaPhuongXaDaDuyet = resolvedWardId;
        item.LoaiGiaoDichDaDuyet = model.TransactionType;
        item.LoaiNoiDungDaDuyet = model.ContentType;
        item.LoaiBdsnguon = type?.TenLoaiBds;
        item.TinhNguon = normalizedProvince;
        item.TrangThaiXuLy = operation;

        var audit = $"Admin {User.FindFirstValue(ClaimTypes.NameIdentifier)}; Before: {before}; After: " +
            JsonSerializer.Serialize(new { model.Title, ExactPrice = finalExact, PriceMin = finalMin, PriceMax = finalMax, model.Area, model.PropertyTypeId, Province = normalizedProvince, WardId = resolvedWardId, model.TransactionType, model.ContentType, operation });
        for (var i = 0; i < audit.Length; i += 900)
        {
            item.LichSuXuLyDuLieus.Add(new LichSuXuLyDuLieu
            {
                BuocXuLy = "REVIEW_POST",
                KetQua = operation,
                ThoiDiem = DateTime.UtcNow,
                ChiTiet = audit.Substring(i, Math.Min(900, audit.Length - i))
            });
        }

        LeadKhachHangNhuCau? demandLead = null;
        if (model.ContentType == "DEMAND")
        {
            demandLead = await _context.LeadKhachHangNhuCaus
                .FirstOrDefaultAsync(l => l.MaDuLieu == item.MaDuLieu, ct);

            var exactNum = RealEstateTextExtractor.TryParseGiaRaoVnd(finalExact);
            var budgetMin = finalMin ?? exactNum;
            var budgetMax = finalMax ?? exactNum;

            if (demandLead == null)
            {
                var (allowShare, custName, phone) = ReadIntakeMetadata(item.DuLieuGocJson);
                long? createdByUserId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;

                demandLead = new LeadKhachHangNhuCau
                {
                    MaDuLieu = item.MaDuLieu,
                    TenKhachHang = custName,
                    SoDienThoai = phone,
                    AllowContactShare = allowShare,
                    NguonMxh = "Bài do người dùng chia sẻ",
                    NgayQuet = DateTime.UtcNow,
                    CreatedByUserId = createdByUserId
                };
                _context.LeadKhachHangNhuCaus.Add(demandLead);
            }

            demandLead.MaLoaiBds = model.PropertyTypeId;
            demandLead.MaTinh = resolvedProvinceId;
            demandLead.MaQuanHuyen = resolvedDistrictId;
            demandLead.MaPhuongXa = resolvedWardId;
            demandLead.LoaiGiaoDich = model.TransactionType;
            demandLead.NganSachMinVnd = budgetMin;
            demandLead.NganSachMaxVnd = budgetMax;
            demandLead.DienTichMin = model.Area;
            demandLead.LinkProfileMxh = item.Urltin;
            demandLead.NoiDungNhuCau = string.IsNullOrWhiteSpace(item.NoiDungGoc) ? item.TieuDe : item.NoiDungGoc;
            demandLead.ApprovalStatus = operation;
        }
        else
        {
            var existingLead = await _context.LeadKhachHangNhuCaus
                .FirstOrDefaultAsync(l => l.MaDuLieu == item.MaDuLieu, ct);
            if (existingLead != null)
            {
                existingLead.ApprovalStatus = "REJECTED";
            }
        }

        await _context.SaveChangesAsync(ct);

        long? publishedTinId = null;
        if (operation == "APPROVED")
        {
            if (model.ContentType == "DEMAND" && demandLead != null)
            {
                await matching.OnDemandLeadApprovedAsync(demandLead.MaLead, ct);
            }
            else if (model.ContentType == "OFFER")
            {
                long? adminId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedAdminId) ? parsedAdminId : null;
                var pubResult = await publisher.PublishAsync(item, adminId, ct);
                publishedTinId = pubResult?.MaTin;
                await matching.OnCrawlDataApprovedAsync(item.MaDuLieu, ct);
            }
        }

        TempData["ExtractionMessage"] = publishedTinId.HasValue
            ? $"Đã duyệt bài #{item.MaDuLieu} và đăng lên Trang chủ (Tin #{publishedTinId.Value})."
            : $"Đã cập nhật bài #{item.MaDuLieu} ({operation}).";
        return RedirectToAction(nameof(DuLieu));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PublishToHome(
        long id,
        string? status,
        [FromServices] CrawlPublishService publisher,
        [FromServices] IMatchingNotificationService matching,
        CancellationToken ct = default)
    {
        var item = await _context.DuLieuThuThaps
            .Include(x => x.MaNguonNavigation)
            .FirstOrDefaultAsync(x => x.MaDuLieu == id, ct);
        if (item == null) return NotFound();

        if (string.Equals(item.LoaiNoiDungDaDuyet, "DEMAND", StringComparison.OrdinalIgnoreCase))
        {
            TempData["ExtractionMessage"] = $"Bài #{id} là tin nhu cầu cần mua (DEMAND) nên không đăng vào danh sách tin rao bán/cho thuê.";
            return RedirectToAction(nameof(DuLieu), new { status });
        }

        long? adminId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedAdminId) ? parsedAdminId : null;
        var res = await publisher.PublishAsync(item, adminId, ct);
        if (res != null)
        {
            await matching.OnCrawlDataApprovedAsync(item.MaDuLieu, ct);
            TempData["ExtractionMessage"] = res.Created
                ? $"Đã duyệt & đăng bài #{id} lên Trang chủ (Tin #{res.MaTin})."
                : $"Đã đồng bộ cập nhật bài #{id} lên Trang chủ (Tin #{res.MaTin}).";
        }
        else
        {
            TempData["ExtractionMessage"] = $"Không thể đăng bài #{id} lên Trang chủ.";
        }

        return RedirectToAction(nameof(DuLieu), new { status });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PublishBatchToHome(
        string? status,
        string? returnUrl,
        [FromServices] CrawlPublishService publisher,
        [FromServices] IMatchingNotificationService matching,
        CancellationToken ct = default)
    {
        long? adminId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedAdminId) ? parsedAdminId : null;
        var candidates = await _context.DuLieuThuThaps
            .Include(x => x.MaNguonNavigation)
            .Where(x => x.TrangThaiXuLy != "REJECTED"
                && (x.LoaiNoiDungDaDuyet == null || x.LoaiNoiDungDaDuyet == "OFFER"))
            .OrderByDescending(x => x.TrangThaiXuLy == "APPROVED" ? 1 : 0)
            .ThenByDescending(x => x.NgayThuThap ?? x.NgayDangNguon)
            .ThenByDescending(x => x.MaDuLieu)
            .Take(100)
            .ToListAsync(ct);

        var alreadyPublished = await publisher.GetPublishedListingMapAsync(candidates.Select(x => x.MaDuLieu), ct);
        var toPublish = candidates.Where(x => !alreadyPublished.ContainsKey(x.MaDuLieu)).Take(50).ToList();

        var created = 0;
        var skipped = 0;
        foreach (var item in toPublish)
        {
            if (ct.IsCancellationRequested) break;
            var res = await publisher.PublishAsync(item, adminId, ct);
            if (res != null && res.Created)
            {
                created++;
                await matching.OnCrawlDataApprovedAsync(item.MaDuLieu, ct);
            }
            else
            {
                skipped++;
            }
        }

        var msg = created > 0
            ? $"Đã duyệt & đăng hàng loạt {created} tin mới lên Trang chủ (bỏ qua: {skipped})."
            : "Tất cả các tin chào bán/cho thuê hợp lệ hiện tại đều đã được đăng lên Trang chủ.";
        TempData["ExtractionMessage"] = msg;
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            TempData["HomeAlertMessage"] = msg;
            return LocalRedirect(returnUrl);
        }
        return RedirectToAction(nameof(DuLieu), new { status });
    }

    private static (bool AllowContactShare, string? CustomerName, string? Phone) ReadIntakeMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (false, null, null);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (false, null, null);

            var allowShare = root.TryGetProperty("allowContactShare", out var acs) && acs.ValueKind == JsonValueKind.True;
            var custName = root.TryGetProperty("customerName", out var cn) && cn.ValueKind == JsonValueKind.String ? cn.GetString() : null;
            var phone = root.TryGetProperty("phone", out var ph) && ph.ValueKind == JsonValueKind.String ? ph.GetString() : null;
            return (allowShare, custName, phone);
        }
        catch
        {
            return (false, null, null);
        }
    }
}
