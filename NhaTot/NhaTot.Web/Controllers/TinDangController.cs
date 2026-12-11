using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Controllers
{
    public class TinDangController : Controller
    {
        private readonly NhaTotDbContext _context;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly IMatchingNotificationService _matching;
        private static readonly ConcurrentDictionary<long, DateTime> _demandSearchCooldown = new();

        public TinDangController(
            NhaTotDbContext context,
            IWebHostEnvironment webHostEnvironment,
            IMatchingNotificationService matching)
        {
            _context = context;
            _webHostEnvironment = webHostEnvironment;
            _matching = matching;
        }

        private bool TryGetCurrentUserId(out long userId)
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return long.TryParse(claim, out userId) && userId > 0;
        }

        // GET: /TinDang/ChiTiet/5
        public async Task<IActionResult> ChiTiet(long id)
        {
            var tinDang = await _context.TinDangs
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaLoaiBdsNavigation)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaPhuongXaNavigation)
                        .ThenInclude(p => p!.MaQuanHuyenNavigation)
                            .ThenInclude(q => q!.MaTinhNavigation)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietNhas)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietDats)
                .Include(t => t.MaNguoiDangNavigation)
                .FirstOrDefaultAsync(t => t.MaTin == id);

            if (tinDang == null)
            {
                return NotFound();
            }

            BatDongSan? bds = tinDang.MaBdsNavigation;
            ChiTietNha? chiTietNha = bds?.ChiTietNhas?.FirstOrDefault();
            ChiTietDat? chiTietDat = bds?.ChiTietDats?.FirstOrDefault();

            if (chiTietNha == null && bds != null)
            {
                chiTietNha = await _context.ChiTietNhas.FirstOrDefaultAsync(n => n.MaBds == bds.MaBds);
            }
            if (chiTietDat == null && bds != null)
            {
                chiTietDat = await _context.ChiTietDats.FirstOrDefaultAsync(d => d.MaBds == bds.MaBds);
            }

            decimal? giaAi = null;
            decimal? chechLech = null;
            double? phanTramChechLech = null;

            var lsDinhGia = bds != null
                ? await _context.LichSuDinhGias
                    .Where(x => x.MaBds == bds.MaBds)
                    .OrderByDescending(x => x.MaDinhGia)
                    .FirstOrDefaultAsync()
                : null;

            if (lsDinhGia != null && lsDinhGia.GiaDuDoanVnd.HasValue)
            {
                giaAi = lsDinhGia.GiaDuDoanVnd.Value;
                if (tinDang.GiaRaoVnd.HasValue && giaAi > 0)
                {
                    chechLech = tinDang.GiaRaoVnd.Value - giaAi.Value;
                    phanTramChechLech = (double)(Math.Abs(chechLech.Value) / giaAi.Value * 100);
                }
            }

            var tinLienQuan = await _context.TinDangs
                .Where(t => t.MaTin != id && t.TrangThai == "APPROVED" && t.ClosedAtUtc == null && (!t.NgayHetHan.HasValue || t.NgayHetHan > DateTime.Now))
                .OrderByDescending(t => t.NgayDang)
                .Take(4)
                .Select(t => new TinDangItemDto
                {
                    MaTin = t.MaTin,
                    TieuDe = t.TieuDe ?? "Chưa có tiêu đề",
                    GiaRaoVnd = t.GiaRaoVnd,
                    HinhAnh = t.DanhSachAnhDatDai,
                    AnhDaiDien = t.DanhSachAnhDatDai,
                    NgayDang = t.NgayDang
                })
                .ToListAsync();

            var publishLog = await _context.LichSuXuLyDuLieus
                .AsNoTracking()
                .Where(l => l.BuocXuLy == CrawlPublishService.PublishStepName && l.KetQua == id.ToString() && l.MaDuLieu.HasValue)
                .OrderByDescending(l => l.ThoiDiem)
                .FirstOrDefaultAsync();

            bool isCrawled = false;
            string? crawledSellerName = null;
            string? crawledSellerPhone = null;
            string? crawledSourceLabel = null;
            string? crawledOriginalUrl = null;

            if (publishLog?.MaDuLieu is long maDuLieu)
            {
                var duLieu = await _context.DuLieuThuThaps
                    .AsNoTracking()
                    .Include(d => d.MaNguonNavigation)
                    .FirstOrDefaultAsync(d => d.MaDuLieu == maDuLieu);

                if (duLieu != null)
                {
                    isCrawled = true;
                    crawledOriginalUrl = duLieu.Urltin;
                    crawledSourceLabel = !string.IsNullOrWhiteSpace(duLieu.MaNguonNavigation?.TenNguon)
                        ? duLieu.MaNguonNavigation.TenNguon
                        : (duLieu.Urltin != null && duLieu.Urltin.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase)
                            ? "TikTok"
                            : (duLieu.Urltin != null && duLieu.Urltin.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)
                                ? "Facebook"
                                : "Mạng xã hội"));

                    if (!string.IsNullOrWhiteSpace(duLieu.DuLieuGocJson))
                    {
                        try
                        {
                            using var doc = System.Text.Json.JsonDocument.Parse(duLieu.DuLieuGocJson);
                            var root = doc.RootElement;
                            if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                            {
                                foreach (var k in new[] { "authorName", "AuthorName", "userName", "author", "authorId", "AuthorId" })
                                {
                                    if (root.TryGetProperty(k, out var val) && val.ValueKind == System.Text.Json.JsonValueKind.String)
                                    {
                                        var s = (val.GetString() ?? "").Trim();
                                        if (!string.IsNullOrWhiteSpace(s))
                                        {
                                            crawledSellerName = k.EndsWith("Id", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("@") ? $"@{s}" : s;
                                            break;
                                        }
                                    }
                                }
                                foreach (var pk in new[] { "phone", "Phone" })
                                {
                                    if (root.TryGetProperty(pk, out var pval) && pval.ValueKind == System.Text.Json.JsonValueKind.String)
                                    {
                                        var ps = (pval.GetString() ?? "").Trim();
                                        if (!string.IsNullOrWhiteSpace(ps) && ps != "—")
                                        {
                                            crawledSellerPhone = ps;
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    if (string.IsNullOrWhiteSpace(crawledSellerPhone))
                    {
                        var extractedPhone = RealEstateTextExtractor.ExtractPhonesDisplay($"{duLieu.TieuDe} {duLieu.NoiDungGoc}");
                        if (!string.IsNullOrWhiteSpace(extractedPhone) && extractedPhone != "—")
                            crawledSellerPhone = extractedPhone;
                    }

                    if (string.IsNullOrWhiteSpace(crawledSellerName))
                    {
                        crawledSellerName = $"Người bán từ {crawledSourceLabel}";
                    }
                }
            }

            var viewModel = new ChiTietTinDangViewModel
            {
                TinDang = tinDang,
                BatDongSan = bds,
                ChiTietNha = chiTietNha,
                ChiTietDat = chiTietDat,
                NguoiDang = tinDang.MaNguoiDangNavigation,
                GiaDinhGiaAi = giaAi,
                MucChechLechGia = chechLech,
                PhamViChechLechPhanTram = phanTramChechLech,
                DanhSachBdsLienQuan = tinLienQuan,
                IsCrawledListing = isCrawled,
                CrawledSellerName = crawledSellerName,
                CrawledSellerPhone = crawledSellerPhone,
                CrawledSourceLabel = crawledSourceLabel,
                CrawledOriginalUrl = crawledOriginalUrl
            };

            return View(viewModel);
        }

        // GET: /TinDang/DangTin
        [Authorize]
        public async Task<IActionResult> DangTin()
        {
            ViewBag.DanhSachLoaiBds = await _context.LoaiBds.Where(l => l.TrangThai == true).ToListAsync();
            ViewBag.DanhSachTinhThanh = await _context.TinhThanhs.Where(t => t.TrangThai == true).ToListAsync();
            return View(new DangTinViewModel());
        }

        // POST: /TinDang/DangTin
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DangTin(DangTinViewModel model)
        {
            if (!ModelState.IsValid)
            {
                ViewBag.DanhSachLoaiBds = await _context.LoaiBds.Where(l => l.TrangThai == true).ToListAsync();
                ViewBag.DanhSachTinhThanh = await _context.TinhThanhs.Where(t => t.TrangThai == true).ToListAsync();
                return View(model);
            }

            // Lấy ID người dùng từ Identity Claims
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            // Xử lý lưu các tập tin hình ảnh upload
            List<string> imagePaths = new List<string>();
            string uploadsFolder = Path.Combine(_webHostEnvironment.WebRootPath, "uploads", "tindang");
            if (!Directory.Exists(uploadsFolder))
            {
                Directory.CreateDirectory(uploadsFolder);
            }

            if (model.HinhAnhFiles != null && model.HinhAnhFiles.Count > 0)
            {
                foreach (var file in model.HinhAnhFiles)
                {
                    if (file.Length > 0)
                    {
                        string uniqueFileName = Guid.NewGuid().ToString() + "_" + Path.GetFileName(file.FileName);
                        string filePath = Path.Combine(uploadsFolder, uniqueFileName);

                        using (var fileStream = new FileStream(filePath, FileMode.Create))
                        {
                            await file.CopyToAsync(fileStream);
                        }
                        imagePaths.Add("/uploads/tindang/" + uniqueFileName);
                    }
                }
            }

            // Xử lý lưu các tập tin ảnh sổ đỏ / sổ hồng
            List<string> soDoPaths = new List<string>();
            if (model.AnhSoDoFiles != null && model.AnhSoDoFiles.Count > 0)
            {
                string sodoFolder = Path.Combine(_webHostEnvironment.WebRootPath, "uploads", "sodo");
                if (!Directory.Exists(sodoFolder))
                {
                    Directory.CreateDirectory(sodoFolder);
                }

                foreach (var file in model.AnhSoDoFiles)
                {
                    if (file.Length > 0)
                    {
                        string uniqueFileName = Guid.NewGuid().ToString() + "_" + Path.GetFileName(file.FileName);
                        string filePath = Path.Combine(sodoFolder, uniqueFileName);

                        using (var fileStream = new FileStream(filePath, FileMode.Create))
                        {
                            await file.CopyToAsync(fileStream);
                        }
                        soDoPaths.Add("/uploads/sodo/" + uniqueFileName);
                    }
                }
            }

            // Lấy tọa độ người dùng chọn từ bản đồ hoặc tự định vị, xử lý format và chống tràn số SQL DECIMAL(10, 7)
            decimal viDoDefault = 18.6738m;
            decimal kinhDoDefault = 105.6925m;

            // Đọc trực tiếp từ form để tránh lỗi model binder bị ảnh hưởng bởi Culture (dấu chấm vs dấu phẩy)
            string? rawViDo = Request.Form["ViDo"].FirstOrDefault();
            string? rawKinhDo = Request.Form["KinhDo"].FirstOrDefault();

            decimal? parsedViDo = null;
            if (!string.IsNullOrWhiteSpace(rawViDo))
            {
                string cleanViDo = rawViDo.Trim().Replace(',', '.');
                if (decimal.TryParse(cleanViDo, NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                {
                    parsedViDo = v;
                }
            }
            if (!parsedViDo.HasValue && model.ViDo.HasValue)
            {
                parsedViDo = model.ViDo.Value;
            }

            decimal? parsedKinhDo = null;
            if (!string.IsNullOrWhiteSpace(rawKinhDo))
            {
                string cleanKinhDo = rawKinhDo.Trim().Replace(',', '.');
                if (decimal.TryParse(cleanKinhDo, NumberStyles.Any, CultureInfo.InvariantCulture, out var k))
                {
                    parsedKinhDo = k;
                }
            }
            if (!parsedKinhDo.HasValue && model.KinhDo.HasValue)
            {
                parsedKinhDo = model.KinhDo.Value;
            }

            // Kiểm tra khoảng hợp lệ: ViDo từ -90 đến 90, KinhDo từ -180 đến 180 và làm tròn Math.Round(..., 7)
            decimal viDoValue;
            if (parsedViDo.HasValue && parsedViDo.Value >= -90m && parsedViDo.Value <= 90m)
            {
                viDoValue = Math.Round(parsedViDo.Value, 7);
            }
            else
            {
                viDoValue = viDoDefault;
            }

            decimal kinhDoValue;
            if (parsedKinhDo.HasValue && parsedKinhDo.Value >= -180m && parsedKinhDo.Value <= 180m)
            {
                kinhDoValue = Math.Round(parsedKinhDo.Value, 7);
            }
            else
            {
                kinhDoValue = kinhDoDefault;
            }

            // Tạo đối tượng BatDongSan đầy đủ các thuộc tính (Diện tích đất, Diện tích sử dụng, Hướng, Pháp lý, Tên dự án, Địa chỉ mô tả, Tọa độ GIS)
            var bds = new BatDongSan
            {
                MaLoaiBds = model.MaLoaiBds,
                MaPhuongXa = model.MaPhuongXa,
                DiaChiMoTa = model.DiaChiMoTa,
                TenDuAn = model.TenDuAn,
                DienTichDat = model.DienTichDatM2,
                DienTichSuDung = model.DienTichSuDungM2,
                Huong = model.Huong,
                PhapLy = model.PhapLy,
                MoTaDacDiem = model.MoTaDacDiem,
                ViDo = viDoValue,
                KinhDo = kinhDoValue,
                NgayTao = DateTime.Now
            };
            _context.BatDongSans.Add(bds);
            await _context.SaveChangesAsync();

            // Kiểm tra loại BĐS để lưu thông tin tương ứng (Đất hoặc Nhà)
            var loaiBds = await _context.LoaiBds.FindAsync(model.MaLoaiBds);
            bool isDat = loaiBds != null && (loaiBds.TenLoaiBds?.IndexOf("Đất", StringComparison.OrdinalIgnoreCase) >= 0
                                          || loaiBds.TenLoaiBds?.IndexOf("Dat", StringComparison.OrdinalIgnoreCase) >= 0);

            // Lưu thông tin chi tiết nhà (ChiTietNha) nếu không phải thuần đất và có dữ liệu nhập
            if (!isDat && (model.SoTang.HasValue || model.SoPhongNgu.HasValue || model.SoWc.HasValue || model.NamXayDung.HasValue || !string.IsNullOrEmpty(model.TinhTrangNha) || !string.IsNullOrEmpty(model.NoiThat)))
            {
                var chiTietNha = new ChiTietNha
                {
                    MaBds = bds.MaBds,
                    SoTang = model.SoTang,
                    SoPhongNgu = model.SoPhongNgu,
                    SoWc = model.SoWc,
                    NamXayDung = model.NamXayDung,
                    TinhTrangNha = model.TinhTrangNha,
                    NoiThat = model.NoiThat
                };
                _context.ChiTietNhas.Add(chiTietNha);
            }

            // Lưu thông tin chi tiết đất (ChiTietDat) nếu có dữ liệu đất
            if (!string.IsNullOrEmpty(model.LoaiDat) || model.MatTienM.HasValue || model.ChieuSauM.HasValue || !string.IsNullOrEmpty(model.LoaiDuong) || model.DoRongDuongM.HasValue || !string.IsNullOrEmpty(model.HinhDang))
            {
                var chiTietDat = new ChiTietDat
                {
                    MaBds = bds.MaBds,
                    LoaiDat = model.LoaiDat,
                    MatTienM = model.MatTienM,
                    ChieuSauM = model.ChieuSauM,
                    LoaiDuong = model.LoaiDuong,
                    DoRongDuongM = model.DoRongDuongM,
                    HinhDang = model.HinhDang
                };
                _context.ChiTietDats.Add(chiTietDat);
            }

            // Tạo bản ghi TinDang
            var tinDang = new TinDang
            {
                MaBds = bds.MaBds,
                MaNguoiDang = currentUserId,
                LoaiGiaoDich = model.LoaiGiaoDich ?? "BAN",
                TieuDe = model.TieuDe,
                MoTa = model.MoTa,
                GiaRaoVnd = model.GiaRaoVnd,
                TienCocVnd = model.TienCocVnd,
                KyHanThanhToanThang = model.KyHanThanhToanThang,
                ThoiHanHopDongMinThang = model.ThoiHanHopDongMinThang,
                DanhSachAnhDatDai = imagePaths.Count > 0 ? string.Join(",", imagePaths) : null,
                DanhSachAnhSoDoSoHong = soDoPaths.Count > 0 ? string.Join(",", soDoPaths) : null,
                NgayDang = DateTime.Now,
                TrangThai = "PENDING",
                ReceiveDemandNotifications = model.ReceiveDemandNotifications
            };

            _context.TinDangs.Add(tinDang);
            if (model.ReceiveDemandNotifications)
            {
                var account = await _context.NguoiDungs.FindAsync(currentUserId);
                if (account != null) account.EmailNotificationsEnabled = true;
            }
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "Đăng tin thành công! Tin của bạn đang chờ duyệt.";
            return RedirectToAction("ChiTiet", "TinDang", new { id = tinDang.MaTin });
        }

        // POST: /TinDang/ToggleReceiveDemand/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleReceiveDemand(long id, bool? enabled, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs.FirstOrDefaultAsync(t => t.MaTin == id, ct);
            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId) return StatusCode(StatusCodes.Status403Forbidden);

            bool next = enabled ?? !tin.ReceiveDemandNotifications;
            tin.ReceiveDemandNotifications = next;

            if (next)
            {
                var account = await _context.NguoiDungs.FindAsync([currentUserId], ct);
                if (account != null) account.EmailNotificationsEnabled = true;
            }

            await _context.SaveChangesAsync(ct);

            if (next && tin.TrangThai == "APPROVED" && tin.ClosedAtUtc == null)
            {
                await _matching.OnListingApprovedOrOptedInAsync(tin.MaTin, ct);
            }

            TempData["SuccessMessage"] = next
                ? "Đã bật nhận thông báo nhu cầu mua phù hợp cho tin đăng."
                : "Đã tắt nhận thông báo nhu cầu mua cho tin đăng.";
            return RedirectToAction("QuanLyTin", "NguoiDung");
        }

        // POST: /TinDang/CloseListing/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CloseListing(long id, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs.FirstOrDefaultAsync(t => t.MaTin == id, ct);
            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId) return StatusCode(StatusCodes.Status403Forbidden);

            tin.ClosedAtUtc ??= DateTime.UtcNow;
            tin.ReceiveDemandNotifications = false;
            await _context.SaveChangesAsync(ct);

            TempData["SuccessMessage"] = "Đã đóng tin đăng.";
            return RedirectToAction("QuanLyTin", "NguoiDung");
        }

        // GET: /TinDang/NhuCau/5
        [HttpGet]
        [Authorize]
        public async Task<IActionResult> NhuCau(long id, int page = 1, bool chiCoLink = false, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs
                .AsNoTracking()
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaLoaiBdsNavigation)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaPhuongXaNavigation)
                        .ThenInclude(w => w!.MaQuanHuyenNavigation)
                            .ThenInclude(q => q!.MaTinhNavigation)
                .FirstOrDefaultAsync(t => t.MaTin == id, ct);

            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId && !User.IsInRole("Admin")) return StatusCode(StatusCodes.Status403Forbidden);

            var property = tin.MaBdsNavigation;
            var ward = property?.MaPhuongXaNavigation;
            var district = ward?.MaQuanHuyenNavigation;
            var province = district?.MaTinhNavigation;

            var matchedRows = await _context.MatchResults
                .AsNoTracking()
                .Include(m => m.LeadNavigation!)
                    .ThenInclude(l => l.MaDuLieuNavigation)
                .Where(m => m.ListingId == id && m.RecipientType == "SELLER" && m.LeadId != null)
                .OrderByDescending(m => m.CreatedAtUtc)
                .ToListAsync(ct);

            var leadsById = new Dictionary<long, SellerDemandLeadItemDto>();
            var area = property?.DienTichDat ?? property?.DienTichSuDung;

            foreach (var m in matchedRows)
            {
                if (m.LeadNavigation is not { } lead) continue;
                if (!string.Equals(lead.ApprovalStatus, "APPROVED", StringComparison.OrdinalIgnoreCase)) continue;
                if (leadsById.ContainsKey(lead.MaLead)) continue;
                var computed = property != null
                    ? MatchingNotificationService.CalculateSellerLeadScore(lead, property, ward, tin.GiaRaoVnd, area).ScorePercent
                    : (double)m.SimilarityScore;
                leadsById[lead.MaLead] = BuildSellerLeadDto(lead, m.Id, m.MatchReasons, m.CreatedAtUtc, computed);
            }

            // Bổ sung các LeadKhachHangNhuCau APPROVED khớp điều kiện (bao gồm trường hợp dữ liệu được duyệt/nạp trực tiếp vào DB)
            if (property != null && tin.GiaRaoVnd is > 0)
            {
                var tx = string.IsNullOrWhiteSpace(tin.LoaiGiaoDich) ? "BAN" : tin.LoaiGiaoDich.Trim();

                var eligibleLeads = await _context.LeadKhachHangNhuCaus
                    .AsNoTracking()
                    .Include(l => l.MaDuLieuNavigation)
                    .Where(l => l.ApprovalStatus == "APPROVED"
                        && (l.MaDuLieu == null || (l.MaDuLieuNavigation != null && l.MaDuLieuNavigation.TrangThaiXuLy == "APPROVED" && l.MaDuLieuNavigation.LoaiNoiDungDaDuyet == "DEMAND"))
                        && l.MaLoaiBds == property.MaLoaiBds
                        && (l.LoaiGiaoDich == null || l.LoaiGiaoDich == tx)
                        && (l.NganSachMinVnd == null || l.NganSachMinVnd <= tin.GiaRaoVnd)
                        && (l.NganSachMaxVnd == null || l.NganSachMaxVnd >= tin.GiaRaoVnd))
                    .OrderByDescending(l => l.NgayQuet)
                    .ToListAsync(ct);

                foreach (var lead in eligibleLeads)
                {
                    if (leadsById.ContainsKey(lead.MaLead)) continue;
                    if (!MatchingNotificationService.LeadMatchesListing(lead, property, ward, area)) continue;
                    var (score, reasons) = MatchingNotificationService.CalculateSellerLeadScore(lead, property, ward, tin.GiaRaoVnd, area);
                    leadsById[lead.MaLead] = BuildSellerLeadDto(lead, null, string.Join(", ", reasons), lead.NgayQuet, score);
                }
            }

            var areaParts = new[] { ward?.TenPhuongXa, district?.TenQuanHuyen, province?.TenTinh }
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToArray();

            const int pageSize = 8;
            var allLeads = leadsById.Values
                .OrderByDescending(l => l.NgayTao ?? DateTime.MinValue)
                .ThenByDescending(l => l.DoPhuHopPhanTram)
                .ToList();
            var tongNhuCau = allLeads.Count;
            var tongCoLink = allLeads.Count(l => !string.IsNullOrWhiteSpace(l.UrlNguon));
            var filteredLeads = chiCoLink
                ? allLeads.Where(l => !string.IsNullOrWhiteSpace(l.UrlNguon)).ToList()
                : allLeads;
            var pagination = new PaginationViewModel(page, pageSize, filteredLeads.Count)
            {
                ExtraQuery = new Dictionary<string, string>
                {
                    ["chiCoLink"] = chiCoLink ? "true" : "false"
                }
            };
            var pagedLeads = filteredLeads
                .Skip((pagination.CurrentPage - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            var vm = new SellerDemandListViewModel
            {
                MaTin = tin.MaTin,
                TieuDeTin = tin.TieuDe ?? $"Tin đăng #{tin.MaTin}",
                LoaiGiaoDich = tin.LoaiGiaoDich ?? "BAN",
                GiaRaoVnd = tin.GiaRaoVnd,
                TenLoaiBds = property?.MaLoaiBdsNavigation?.TenLoaiBds,
                TenKhuVuc = areaParts.Length > 0 ? string.Join(", ", areaParts) : property?.DiaChiMoTa,
                TrangThaiTin = tin.TrangThai,
                ReceiveDemandNotifications = tin.ReceiveDemandNotifications,
                ClosedAtUtc = tin.ClosedAtUtc,
                ChiCoLink = chiCoLink,
                TongNhuCau = tongNhuCau,
                TongCoLink = tongCoLink,
                Pagination = pagination,
                Leads = pagedLeads
            };

            return View(vm);
        }

        // POST: /TinDang/TimNguoiMuaMxh/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TimNguoiMuaMxh(
            long id,
            [FromServices] IMultiSourcePlaywrightCrawler crawler,
            CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs.AsNoTracking().FirstOrDefaultAsync(t => t.MaTin == id, ct);
            if (tin == null) return NotFound();
            var isAdmin = User.IsInRole("Admin");
            if (tin.MaNguoiDang != currentUserId && !isAdmin)
                return StatusCode(StatusCodes.Status403Forbidden);

            var nowUtc = DateTime.UtcNow;
            if (!isAdmin && _demandSearchCooldown.TryGetValue(id, out var lastRunUtc) && (nowUtc - lastRunUtc) < TimeSpan.FromMinutes(3))
            {
                var remainingSec = Math.Max(1, (int)Math.Ceiling((TimeSpan.FromMinutes(3) - (nowUtc - lastRunUtc)).TotalSeconds));
                TempData["InfoMessage"] = $"Tin #{id} vừa được quét tìm người mua trên MXH. Vui lòng thử lại sau khoảng {remainingSec} giây.";
                return RedirectToAction(nameof(NhuCau), new { id });
            }

            _demandSearchCooldown[id] = nowUtc;
            var report = await crawler.CrawlDemandForListingAsync(id, ["facebook", "tiktok"], 15, ct);
            var details = string.Join(" | ", report.Sources.Select(s =>
                $"{s.SourceName}: {s.Status} (tìm {s.Discovered}, mới {s.Inserted}, duyệt {s.AutoApproved}" +
                (string.IsNullOrWhiteSpace(s.Message) ? ")" : $" — {s.Message})")));

            TempData["SuccessMessage"] =
                $"Quét MXH với từ khóa \"{report.Keyword}\": tìm {report.TotalDiscovered}, mới {report.TotalInserted}, " +
                $"tự duyệt nhu cầu mua {report.TotalAutoApproved}, ghép mới {report.TotalMatched}. {details}";
            return RedirectToAction(nameof(NhuCau), new { id });
        }

        private static SellerDemandLeadItemDto BuildSellerLeadDto(
            LeadKhachHangNhuCau lead,
            long? matchResultId,
            string? matchReasons,
            DateTime? timestamp,
            double scorePercent)
        {
            var rawUrl = lead.MaDuLieuNavigation?.Urltin ?? lead.LinkProfileMxh;
            CrawlSuggestionService.TryNormalizeHttpUrl(rawUrl, out var validUrl, out _);

            string budgetLabel;
            if (lead.NganSachMinVnd.HasValue && lead.NganSachMaxVnd.HasValue)
            {
                budgetLabel = lead.NganSachMinVnd.Value == lead.NganSachMaxVnd.Value
                    ? RealEstateTextExtractor.FormatVndReadable(lead.NganSachMinVnd.Value)
                    : $"{RealEstateTextExtractor.FormatVndReadable(lead.NganSachMinVnd.Value)} – {RealEstateTextExtractor.FormatVndReadable(lead.NganSachMaxVnd.Value)}";
            }
            else if (lead.NganSachMaxVnd.HasValue)
            {
                budgetLabel = $"Tối đa {RealEstateTextExtractor.FormatVndReadable(lead.NganSachMaxVnd.Value)}";
            }
            else if (lead.NganSachMinVnd.HasValue)
            {
                budgetLabel = $"Từ {RealEstateTextExtractor.FormatVndReadable(lead.NganSachMinVnd.Value)}";
            }
            else
            {
                budgetLabel = "Thỏa thuận";
            }

            string? areaLabel = (lead.DienTichMin, lead.DienTichMax) switch
            {
                (not null, not null) => $"{lead.DienTichMin:0.##} – {lead.DienTichMax:0.##} m²",
                (not null, null) => $"≥ {lead.DienTichMin:0.##} m²",
                (null, not null) => $"≤ {lead.DienTichMax:0.##} m²",
                _ => null
            };

            // Enforce AllowContactShare in Controller before passing to Razor
            var displayName = lead.AllowContactShare
                ? (string.IsNullOrWhiteSpace(lead.TenKhachHang) ? "Khách hàng tìm mua" : lead.TenKhachHang.Trim())
                : "Người mua ẩn thông tin liên hệ";
            var displayPhone = lead.AllowContactShare && !string.IsNullOrWhiteSpace(lead.SoDienThoai)
                ? lead.SoDienThoai.Trim()
                : null;

            return new SellerDemandLeadItemDto
            {
                MaLead = lead.MaLead,
                MatchResultId = matchResultId,
                TenKhachHangHienThi = displayName,
                SoDienThoaiHienThi = displayPhone,
                AllowContactShare = lead.AllowContactShare,
                NguonHienThi = string.IsNullOrWhiteSpace(lead.NguonMxh) ? "Nhu cầu đã duyệt" : lead.NguonMxh.Trim(),
                UrlNguon = validUrl,
                NoiDungNhuCau = lead.NoiDungNhuCau,
                NganSachHienThi = budgetLabel,
                DienTichHienThi = areaLabel,
                LyDoKhop = matchReasons,
                DoPhuHopPhanTram = scorePercent,
                NgayTao = timestamp
            };
        }

        // POST: /TinDang/DatLichHen
        [HttpPost]
        public async Task<IActionResult> DatLichHen([FromBody] DatLichHenInputModel model)
        {
            if (!ModelState.IsValid)
                return Json(new { success = false, message = "Dữ liệu không hợp lệ. Vui lòng kiểm tra lại!" });

            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim) || !long.TryParse(userIdClaim, out var currentUserId) || currentUserId <= 0)
            {
                return Json(new { success = false, requireLogin = true, message = "Vui lòng đăng nhập để đặt lịch hẹn xem nhà." });
            }

            var tinDang = await _context.TinDangs
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaPhuongXaNavigation)
                        .ThenInclude(p => p!.MaQuanHuyenNavigation)
                            .ThenInclude(q => q!.MaTinhNavigation)
                .FirstOrDefaultAsync(t => t.MaTin == model.MaTin);

            if (tinDang == null)
            {
                return Json(new { success = false, message = "Không tìm thấy thông tin bất động sản." });
            }

            DateTime thoiGian = model.NgayHen;
            if (!string.IsNullOrEmpty(model.GioHen) && TimeSpan.TryParse(model.GioHen, out var timeSpan))
            {
                thoiGian = thoiGian.Date.Add(timeSpan);
            }

            if (thoiGian < DateTime.Now)
            {
                return Json(new { success = false, message = "Thời gian hẹn phải lớn hơn thời điểm hiện tại!" });
            }

            // Địa điểm gặp: ưu tiên địa điểm nhập vào, nếu trống thì lấy địa chỉ đầy đủ của BĐS
            var bds = tinDang.MaBdsNavigation;
            string diaChiBds = bds != null
                ? string.Join(", ", new[] { bds.DiaChiMoTa, bds.MaPhuongXaNavigation?.TenPhuongXa, bds.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.TenQuanHuyen, bds.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh }.Where(s => !string.IsNullOrWhiteSpace(s)))
                : $"BĐS #{tinDang.MaTin}";

            string diaDiemGap = !string.IsNullOrWhiteSpace(model.DiaDiem) ? model.DiaDiem.Trim() : diaChiBds;

            // 1. Tự động tạo 1 bản ghi YeuCauTuVan (TrangThai = 'CHO_XU_LY')
            var user = await _context.NguoiDungs.FindAsync(currentUserId);
            var yeuCau = new YeuCauTuVan
            {
                MaNguoiGui = currentUserId,
                TieuDe = $"Khách hẹn xem BĐS #{tinDang.MaTin}: {tinDang.TieuDe}",
                NoiDung = $"Khách hàng {user?.HoTen ?? "Khách"} đặt lịch hẹn xem nhà thực tế lúc {thoiGian:dd/MM/yyyy HH:mm} tại '{diaDiemGap}'. Ghi chú: {(string.IsNullOrWhiteSpace(model.GhiChu) ? "Không có" : model.GhiChu)}",
                MucDoUuTien = 2,
                TrangThai = "CHO_XU_LY",
                NgayTao = DateTime.Now
            };

            _context.YeuCauTuVans.Add(yeuCau);
            await _context.SaveChangesAsync(); // Lưu để lấy MaYeuCau

            // 2. Tự động tạo 1 bản ghi LichHen gắn với MaYeuCau vừa tạo
            var lichHen = new LichHen
            {
                MaYeuCau = yeuCau.MaYeuCau,
                MaTin = model.MaTin,
                MaNguoiTao = currentUserId,
                ThoiGianHen = thoiGian,
                DiaDiem = diaDiemGap,
                GhiChu = model.GhiChu,
                TrangThai = "CHO_XAC_NHAN"
            };

            _context.LichHens.Add(lichHen);
            await _context.SaveChangesAsync();

            return Json(new
            {
                success = true,
                message = "Đặt lịch hẹn xem nhà thành công! Yêu cầu của bạn đã được chuyển đến bộ phận Tư vấn viên để sắp xếp và liên hệ xác nhận."
            });
        }

        // POST: /TinDang/GuiYeuCauTuVan
        [HttpPost]
        public async Task<IActionResult> GuiYeuCauTuVan([FromBody] GuiYeuCauTuVanInputModel model)
        {
            if (!ModelState.IsValid)
                return Json(new { success = false, message = "Vui lòng nhập đầy đủ thông tin." });

            var yeuCau = new YeuCauTuVan
            {
                NoiDung = $"[Yêu cầu tư vấn tin #{model.MaTin} - Họ tên: {model.HoTen} - SĐT: {model.SoDienThoai}]: {model.NoiDung}",
                NgayTao = DateTime.Now,
                TrangThai = "MOI"
            };

            _context.YeuCauTuVans.Add(yeuCau);
            await _context.SaveChangesAsync();

            return Json(new { success = true, message = "Gửi yêu cầu tư vấn thành công!" });
        }

        // POST: /TinDang/BaoCaoViPham
        [HttpPost]
        public async Task<IActionResult> BaoCaoViPham([FromBody] BaoCaoViPhamInputModel model)
        {
            if (!ModelState.IsValid)
                return Json(new { success = false, message = "Vui lòng chọn lý do báo cáo." });

            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            long? currentUserId = long.TryParse(userIdClaim, out var parsedId) ? parsedId : (long?)null;

            var baoCao = new BaoCaoTinDang
            {
                MaTin = model.MaTin,
                MaNguoiBaoCao = currentUserId,
                LyDo = model.LyDo,
                MoTa = model.MoTa,
                NgayBaoCao = DateTime.Now,
                TrangThai = "PENDING"
            };

            _context.BaoCaoTinDangs.Add(baoCao);
            await _context.SaveChangesAsync();

            return Json(new { success = true, message = "Gửi báo cáo vi phạm thành công!" });
        }
    }
}