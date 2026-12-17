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

            long? viewerUserId = TryGetCurrentUserId(out var parsedViewerId) ? parsedViewerId : null;
            var vaiTroClaim = User.FindFirst("VaiTro")?.Value;
            bool isPrivilegedStaff = User.IsInRole("Admin")
                || User.IsInRole("Consultant")
                || vaiTroClaim is "3" or "4";
            if (!UserNotificationHelper.CanViewListingDetail(
                    tinDang.TrangThai,
                    tinDang.ClosedAtUtc,
                    tinDang.MaNguoiDang,
                    viewerUserId,
                    isPrivilegedStaff))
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

            var lichSuGia = await _context.LichSuGiaTins
                .AsNoTracking()
                .Where(x => x.MaTin == id)
                .OrderByDescending(x => x.ThoiDiem)
                .ThenByDescending(x => x.MaLichSu)
                .Take(10)
                .ToListAsync();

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
                LichSuGia = lichSuGia,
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
        public async Task<IActionResult> ToggleReceiveDemand(long id, bool? enabled, string? returnUrl = null, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs.FirstOrDefaultAsync(t => t.MaTin == id, ct);
            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId && !User.IsInRole("Admin")) return StatusCode(StatusCodes.Status403Forbidden);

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
            if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);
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

        // POST: /TinDang/ReopenListing/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReopenListing(long id, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs.FirstOrDefaultAsync(t => t.MaTin == id, ct);
            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId && !User.IsInRole("Admin"))
                return StatusCode(StatusCodes.Status403Forbidden);

            tin.ClosedAtUtc = null;
            if (tin.TrangThai == "REJECTED")
            {
                tin.TrangThai = "PENDING";
                tin.LyDoTuChoi = null;
            }
            await _context.SaveChangesAsync(ct);

            TempData["SuccessMessage"] = $"Đã mở lại tin đăng #{tin.MaTin}.";
            return RedirectToAction("QuanLyTin", "NguoiDung");
        }

        // POST: /TinDang/CapNhatGia/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CapNhatGia(long id, decimal giaMoiVnd, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            if (giaMoiVnd <= 0 || giaMoiVnd > 9_999_999_999_999m)
            {
                TempData["ErrorMessage"] = "Giá mới phải lớn hơn 0 và hợp lệ.";
                return RedirectToAction("QuanLyTin", "NguoiDung");
            }

            var tin = await _context.TinDangs.FirstOrDefaultAsync(t => t.MaTin == id, ct);
            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId && !User.IsInRole("Admin"))
                return StatusCode(StatusCodes.Status403Forbidden);

            var oldPrice = tin.GiaRaoVnd;
            var cleanNew = Math.Round(giaMoiVnd, 0);
            if (oldPrice == cleanNew)
            {
                TempData["SuccessMessage"] = "Giá rao không thay đổi.";
                return RedirectToAction("QuanLyTin", "NguoiDung");
            }

            tin.GiaRaoVnd = cleanNew;
            _context.LichSuGiaTins.Add(new LichSuGiaTin
            {
                MaTin = tin.MaTin,
                GiaCuVnd = oldPrice,
                GiaMoiVnd = cleanNew,
                ThoiDiem = DateTime.Now,
                NguoiThayDoi = currentUserId
            });
            await _context.SaveChangesAsync(ct);

            if (tin.TrangThai == "APPROVED" && tin.ClosedAtUtc == null)
            {
                try
                {
                    await _matching.OnListingApprovedOrOptedInAsync(tin.MaTin, ct);
                }
                catch { }
            }

            TempData["SuccessMessage"] = $"Đã cập nhật giá tin #{tin.MaTin} thành {RealEstateTextExtractor.FormatVndReadable(cleanNew)} và ghi nhận lịch sử biến động giá.";
            return RedirectToAction("QuanLyTin", "NguoiDung");
        }

        private static List<string> SplitExistingImagePaths(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                try
                {
                    var parsed = System.Text.Json.JsonSerializer.Deserialize<List<string>>(trimmed);
                    if (parsed != null)
                        return parsed.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }
                catch { }
            }
            return trimmed
                .Trim('[', ']')
                .Split(new[] { ',', ';', '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.Trim('"', '\'', ' '))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // GET: /TinDang/ChinhSua/5
        [HttpGet]
        [Authorize]
        public async Task<IActionResult> ChinhSua(long id, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaPhuongXaNavigation)
                        .ThenInclude(p => p!.MaQuanHuyenNavigation)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietDats)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietNhas)
                .FirstOrDefaultAsync(t => t.MaTin == id, ct);

            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId && !User.IsInRole("Admin"))
                return StatusCode(StatusCodes.Status403Forbidden);

            var bds = tin.MaBdsNavigation;
            var dat = bds?.ChiTietDats.FirstOrDefault();
            var nha = bds?.ChiTietNhas.FirstOrDefault();

            ViewBag.DanhSachLoaiBds = await _context.LoaiBds.AsNoTracking().Where(l => l.TrangThai == true).ToListAsync(ct);
            ViewBag.DanhSachTinhThanh = await _context.TinhThanhs.AsNoTracking().Where(t => t.TrangThai == true).ToListAsync(ct);

            var vm = new ChinhSuaTinViewModel
            {
                MaTin = tin.MaTin,
                TrangThaiHienTai = tin.TrangThai,
                LyDoTuChoi = tin.LyDoTuChoi,
                AnhHienTai = SplitExistingImagePaths(tin.DanhSachAnhDatDai),
                GiuAnhCu = true,
                TieuDe = tin.TieuDe ?? string.Empty,
                MoTa = tin.MoTa ?? string.Empty,
                GiaRaoVnd = tin.GiaRaoVnd ?? 0m,
                LoaiGiaoDich = string.IsNullOrWhiteSpace(tin.LoaiGiaoDich) ? "BAN" : tin.LoaiGiaoDich,
                TienCocVnd = tin.TienCocVnd,
                KyHanThanhToanThang = tin.KyHanThanhToanThang,
                ThoiHanHopDongMinThang = tin.ThoiHanHopDongMinThang,
                ReceiveDemandNotifications = tin.ReceiveDemandNotifications,
                MaLoaiBds = bds?.MaLoaiBds ?? 1,
                MaPhuongXa = bds?.MaPhuongXa ?? 1,
                MaQuanHuyen = bds?.MaPhuongXaNavigation?.MaQuanHuyen,
                MaTinh = bds?.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh ?? 1,
                DiaChiMoTa = bds?.DiaChiMoTa,
                TenDuAn = bds?.TenDuAn,
                DienTichDatM2 = bds?.DienTichDat ?? 50m,
                DienTichSuDungM2 = bds?.DienTichSuDung,
                Huong = bds?.Huong,
                PhapLy = bds?.PhapLy,
                MoTaDacDiem = bds?.MoTaDacDiem,
                ViDo = bds?.ViDo,
                KinhDo = bds?.KinhDo,
                LoaiDat = dat?.LoaiDat,
                MatTienM = dat?.MatTienM,
                ChieuSauM = dat?.ChieuSauM,
                LoaiDuong = dat?.LoaiDuong,
                DoRongDuongM = dat?.DoRongDuongM,
                HinhDang = dat?.HinhDang,
                SoTang = nha?.SoTang,
                SoPhongNgu = nha?.SoPhongNgu,
                SoWc = nha?.SoWc,
                NamXayDung = nha?.NamXayDung,
                TinhTrangNha = nha?.TinhTrangNha,
                NoiThat = nha?.NoiThat
            };

            return View(vm);
        }

        // POST: /TinDang/ChinhSua/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChinhSua(long id, ChinhSuaTinViewModel model, CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var tin = await _context.TinDangs
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietDats)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietNhas)
                .FirstOrDefaultAsync(t => t.MaTin == id, ct);

            if (tin == null) return NotFound();
            if (tin.MaNguoiDang != currentUserId && !User.IsInRole("Admin"))
                return StatusCode(StatusCodes.Status403Forbidden);

            model.MaTin = id;
            model.TrangThaiHienTai = tin.TrangThai;
            model.LyDoTuChoi = tin.LyDoTuChoi;
            model.AnhHienTai = SplitExistingImagePaths(tin.DanhSachAnhDatDai);

            if (!ModelState.IsValid)
            {
                ViewBag.DanhSachLoaiBds = await _context.LoaiBds.AsNoTracking().Where(l => l.TrangThai == true).ToListAsync(ct);
                ViewBag.DanhSachTinhThanh = await _context.TinhThanhs.AsNoTracking().Where(t => t.TrangThai == true).ToListAsync(ct);
                return View(model);
            }

            var oldPrice = tin.GiaRaoVnd;
            var newPrice = Math.Round(model.GiaRaoVnd, 0);

            // Upload thêm ảnh mới nếu có
            var finalImages = model.GiuAnhCu ? new List<string>(model.AnhHienTai) : new List<string>();
            if (model.HinhAnhFiles != null && model.HinhAnhFiles.Count > 0)
            {
                string uploadsFolder = Path.Combine(_webHostEnvironment.WebRootPath, "uploads", "tindang");
                if (!Directory.Exists(uploadsFolder))
                    Directory.CreateDirectory(uploadsFolder);

                foreach (var file in model.HinhAnhFiles)
                {
                    if (file.Length <= 0) continue;
                    string uniqueFileName = Guid.NewGuid().ToString() + "_" + Path.GetFileName(file.FileName);
                    string filePath = Path.Combine(uploadsFolder, uniqueFileName);
                    using (var fs = new FileStream(filePath, FileMode.Create))
                    {
                        await file.CopyToAsync(fs, ct);
                    }
                    finalImages.Add("/uploads/tindang/" + uniqueFileName);
                }
            }

            var bds = tin.MaBdsNavigation;
            if (bds != null)
            {
                bds.MaLoaiBds = model.MaLoaiBds;
                if (model.MaPhuongXa > 0) bds.MaPhuongXa = model.MaPhuongXa;
                bds.DiaChiMoTa = model.DiaChiMoTa;
                bds.TenDuAn = model.TenDuAn;
                bds.DienTichDat = model.DienTichDatM2;
                bds.DienTichSuDung = model.DienTichSuDungM2;
                bds.Huong = model.Huong;
                bds.PhapLy = model.PhapLy;
                bds.MoTaDacDiem = model.MoTaDacDiem;

                var dat = bds.ChiTietDats.FirstOrDefault();
                bool hasDat = !string.IsNullOrWhiteSpace(model.LoaiDat) || model.MatTienM.HasValue || model.ChieuSauM.HasValue
                    || !string.IsNullOrWhiteSpace(model.LoaiDuong) || model.DoRongDuongM.HasValue || !string.IsNullOrWhiteSpace(model.HinhDang);
                if (hasDat)
                {
                    if (dat == null)
                    {
                        dat = new ChiTietDat { MaBds = bds.MaBds };
                        _context.ChiTietDats.Add(dat);
                    }
                    dat.LoaiDat = model.LoaiDat;
                    dat.MatTienM = model.MatTienM;
                    dat.ChieuSauM = model.ChieuSauM;
                    dat.LoaiDuong = model.LoaiDuong;
                    dat.DoRongDuongM = model.DoRongDuongM;
                    dat.HinhDang = model.HinhDang;
                }

                var nha = bds.ChiTietNhas.FirstOrDefault();
                bool hasNha = model.SoTang.HasValue || model.SoPhongNgu.HasValue || model.SoWc.HasValue
                    || model.NamXayDung.HasValue || !string.IsNullOrWhiteSpace(model.TinhTrangNha) || !string.IsNullOrWhiteSpace(model.NoiThat);
                if (hasNha)
                {
                    if (nha == null)
                    {
                        nha = new ChiTietNha { MaBds = bds.MaBds };
                        _context.ChiTietNhas.Add(nha);
                    }
                    nha.SoTang = model.SoTang;
                    nha.SoPhongNgu = model.SoPhongNgu;
                    nha.SoWc = model.SoWc;
                    nha.NamXayDung = model.NamXayDung;
                    nha.TinhTrangNha = model.TinhTrangNha;
                    nha.NoiThat = model.NoiThat;
                }
            }

            tin.TieuDe = model.TieuDe.Trim();
            tin.MoTa = model.MoTa.Trim();
            tin.LoaiGiaoDich = string.IsNullOrWhiteSpace(model.LoaiGiaoDich) ? "BAN" : model.LoaiGiaoDich;
            tin.GiaRaoVnd = newPrice;
            tin.TienCocVnd = model.TienCocVnd;
            tin.KyHanThanhToanThang = model.KyHanThanhToanThang;
            tin.ThoiHanHopDongMinThang = model.ThoiHanHopDongMinThang;
            tin.ReceiveDemandNotifications = model.ReceiveDemandNotifications;
            if (finalImages.Count > 0 || !model.GiuAnhCu)
            {
                tin.DanhSachAnhDatDai = finalImages.Count > 0 ? string.Join(",", finalImages) : null;
            }

            if (oldPrice != newPrice && newPrice > 0)
            {
                _context.LichSuGiaTins.Add(new LichSuGiaTin
                {
                    MaTin = tin.MaTin,
                    GiaCuVnd = oldPrice,
                    GiaMoiVnd = newPrice,
                    ThoiDiem = DateTime.Now,
                    NguoiThayDoi = currentUserId
                });
            }

            if (!User.IsInRole("Admin") || tin.TrangThai == "REJECTED")
            {
                tin.TrangThai = "PENDING";
                tin.LyDoTuChoi = null;
                tin.ClosedAtUtc = null;
            }

            await _context.SaveChangesAsync(ct);

            TempData["SuccessMessage"] = tin.TrangThai == "PENDING"
                ? $"Đã cập nhật tin đăng #{tin.MaTin} và gửi kiểm duyệt lại!"
                : $"Đã cập nhật tin đăng #{tin.MaTin} thành công!";
            return RedirectToAction("QuanLyTin", "NguoiDung");
        }

        // GET: /TinDang/NhuCau/5
        [HttpGet]
        [Authorize]
        public async Task<IActionResult> NhuCau(
            long id,
            int page = 1,
            bool chiCoLink = false,
            bool onlyContactable = false,
            bool showNoise = false,
            int tier = 0,
            [FromServices] SellerBuyerDiscoveryService buyerDiscovery = default!,
            [FromServices] SubscriptionService subscription = default!,
            CancellationToken ct = default)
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
            var isAdmin = User.IsInRole("Admin");
            if (tin.MaNguoiDang != currentUserId && !isAdmin)
                return StatusCode(StatusCodes.Status403Forbidden);

            var property = tin.MaBdsNavigation;
            var ward = property?.MaPhuongXaNavigation;
            var district = ward?.MaQuanHuyenNavigation;
            var province = district?.MaTinhNavigation;
            var areaParts = new[] { ward?.TenPhuongXa, district?.TenQuanHuyen, province?.TenTinh }
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToArray();

            var plan = await subscription.GetUserPlanStatusAsync(currentUserId);
            var isProFreeUnlock = isAdmin || plan.IsPro;
            var canUnlock = SellerBuyerDiscoveryService.CanListingUseBuyerDiscovery(tin, out var blockReason);
            var isUnlocked = tin.BuyerSearchUnlockedAtUtc.HasValue;
            var unlockFee = isProFreeUnlock ? 0m : await buyerDiscovery.GetUnlockFeePointsAsync(ct);
            var walletBalance = await _context.ViTaiKhoans
                .AsNoTracking()
                .Where(v => v.MaNguoiDung == currentUserId)
                .Select(v => v.SoDuDiem ?? 0m)
                .FirstOrDefaultAsync(ct);

            var baseUrl = $"{Request.Scheme}://{Request.Host}";
            var allCandidates = await buyerDiscovery.FindMatchingBuyersForListingAsync(
                tin,
                isUnlocked,
                baseUrl,
                ct,
                includeNoiseCandidates: isUnlocked);
            var cleanLeads = allCandidates.Where(l => !l.IsNoise).ToList();
            var tongBaiNhieu = allCandidates.Count(l => l.IsNoise);
            var activePool = showNoise ? allCandidates : cleanLeads;

            var tongNhuCau = cleanLeads.Count;
            var tongCoLink = cleanLeads.Count(l => !string.IsNullOrWhiteSpace(l.UrlNguon) || l.IsLockedPreview);
            var tongCoLienHe = cleanLeads.Count(l => !string.IsNullOrWhiteSpace(l.SoDienThoaiHienThi) || l.CanSendPlatformInvite);
            var tongTang1 = cleanLeads.Count(l => l.LocationTier == 1);
            var tongTang2 = cleanLeads.Count(l => l.LocationTier == 2);
            var tongTang3 = cleanLeads.Count(l => l.LocationTier == 3);

            var selectedTier = tier is 1 or 2 or 3 ? tier : 0;
            IEnumerable<SellerDemandLeadItemDto> filteredQuery = activePool;
            if (selectedTier > 0)
                filteredQuery = filteredQuery.Where(l => l.LocationTier == selectedTier);
            if (onlyContactable)
                filteredQuery = filteredQuery.Where(l => !string.IsNullOrWhiteSpace(l.SoDienThoaiHienThi) || l.CanSendPlatformInvite);
            if (chiCoLink)
                filteredQuery = filteredQuery.Where(l => !string.IsNullOrWhiteSpace(l.UrlNguon));

            var filteredLeads = filteredQuery.ToList();
            const int pageSize = 8;
            var pagination = new PaginationViewModel(page, pageSize, isUnlocked ? filteredLeads.Count : 0)
            {
                ExtraQuery = new Dictionary<string, string>
                {
                    ["chiCoLink"] = chiCoLink ? "true" : "false",
                    ["onlyContactable"] = onlyContactable ? "true" : "false",
                    ["showNoise"] = showNoise ? "true" : "false",
                    ["tier"] = selectedTier.ToString()
                }
            };

            var pagedLeads = isUnlocked
                ? filteredLeads.Skip((pagination.CurrentPage - 1) * pageSize).Take(pageSize).ToList()
                : new List<SellerDemandLeadItemDto>();

            var previewLeads = !isUnlocked
                ? cleanLeads.Take(2).ToList()
                : new List<SellerDemandLeadItemDto>();

            var suggestedKeyword = SellerBuyerDiscoveryService.BuildSuggestedBuyerKeyword(tin);
            var activeKeyword = suggestedKeyword;
            var activeCustomUrls = string.Empty;
            string[] activeSources = ["FACEBOOK"];
            SellerManualScanSummaryDto? lastScanSummary = null;

            if (TempData["LastManualBuyerScanJson"] is string scanJson && !string.IsNullOrWhiteSpace(scanJson))
            {
                try
                {
                    lastScanSummary = System.Text.Json.JsonSerializer.Deserialize<SellerManualScanSummaryDto>(scanJson);
                }
                catch { }
            }

            if (TempData["LastManualBuyerKeyword"] is string savedKw && !string.IsNullOrWhiteSpace(savedKw))
                activeKeyword = savedKw;
            if (TempData["LastManualBuyerCustomUrls"] is string savedUrls)
                activeCustomUrls = savedUrls;
            if (TempData["LastManualBuyerSources"] is string savedSrc && !string.IsNullOrWhiteSpace(savedSrc))
                activeSources = savedSrc.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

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
                IsUnlocked = isUnlocked,
                UnlockedAtUtc = tin.BuyerSearchUnlockedAtUtc,
                IsProFreeUnlock = isProFreeUnlock,
                CanUnlockListing = canUnlock,
                UnlockBlockReason = blockReason,
                UnlockFeePoints = unlockFee,
                WalletBalancePoints = walletBalance,
                ScansUsedToday = SellerBuyerDiscoveryService.GetEffectiveScansToday(tin),
                DailyScanLimit = SellerBuyerDiscoveryService.DailyManualScanLimit,
                LastScannedAtUtc = tin.BuyerSearchLastScannedAtUtc,
                SuggestedKeyword = suggestedKeyword,
                ActiveKeyword = activeKeyword,
                ActiveCustomFacebookUrls = activeCustomUrls,
                ActiveSources = activeSources,
                LastScanSummary = lastScanSummary,
                ChiCoLink = chiCoLink,
                OnlyContactable = onlyContactable,
                ShowNoise = showNoise,
                SelectedTier = selectedTier,
                TongNhuCau = tongNhuCau,
                TongBaiNhieu = tongBaiNhieu,
                TongCoLink = isUnlocked ? cleanLeads.Count(l => !string.IsNullOrWhiteSpace(l.UrlNguon)) : tongCoLink,
                TongCoLienHe = tongCoLienHe,
                TongTang1 = tongTang1,
                TongTang2 = tongTang2,
                TongTang3 = tongTang3,
                Pagination = pagination,
                PreviewLeads = previewLeads,
                Leads = pagedLeads
            };

            return View(vm);
        }

        // POST: /TinDang/MoKhoaTimNguoiMua/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoKhoaTimNguoiMua(
            long id,
            [FromServices] SellerBuyerDiscoveryService buyerDiscovery,
            CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var res = await buyerDiscovery.UnlockForListingAsync(currentUserId, User.IsInRole("Admin"), id, ct);
            if (!res.Success)
            {
                TempData["ErrorMessage"] = res.Message;
            }
            else if (res.AlreadyUnlocked)
            {
                TempData["InfoMessage"] = res.Message;
            }
            else
            {
                TempData["SuccessMessage"] = res.Message;
            }

            return RedirectToAction(nameof(NhuCau), new { id });
        }

        // POST: /TinDang/TimNguoiMuaMxh/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TimNguoiMuaMxh(
            long id,
            string? keyword = null,
            string[]? sources = null,
            string? customFacebookUrls = null,
            [FromServices] SellerBuyerDiscoveryService buyerDiscovery = default!,
            CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            TempData["LastManualBuyerKeyword"] = (keyword ?? string.Empty).Trim();
            TempData["LastManualBuyerCustomUrls"] = (customFacebookUrls ?? string.Empty).Trim();
            TempData["LastManualBuyerSources"] = sources is { Length: > 0 } ? string.Join(",", sources) : "FACEBOOK";

            var res = await buyerDiscovery.RunManualBuyerCrawlAsync(
                currentUserId,
                User.IsInRole("Admin"),
                id,
                keyword,
                sources,
                customFacebookUrls,
                ct);

            if (!res.Success)
            {
                if (res.ErrorCode is "COOLDOWN" or "DAILY_LIMIT_REACHED")
                    TempData["InfoMessage"] = res.Message;
                else
                    TempData["ErrorMessage"] = res.Message;

                return RedirectToAction(nameof(NhuCau), new { id });
            }

            if (res.Summary != null)
            {
                TempData["LastManualBuyerScanJson"] = System.Text.Json.JsonSerializer.Serialize(res.Summary);
            }
            TempData["SuccessMessage"] = res.Message;
            return RedirectToAction(nameof(NhuCau), new { id });
        }

        // POST: /TinDang/MoiKhachBayGiaXemTin/5
        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoiKhachBayGiaXemTin(
            long id,
            long targetId,
            [FromServices] SellerBuyerDiscoveryService buyerDiscovery,
            CancellationToken ct = default)
        {
            if (!TryGetCurrentUserId(out var currentUserId))
                return Challenge();

            var res = await buyerDiscovery.SendListingInviteToBayGiaBuyerAsync(
                currentUserId,
                User.IsInRole("Admin"),
                id,
                targetId,
                ct);

            if (!res.Success)
                TempData["ErrorMessage"] = res.Message;
            else if (res.AlreadySent)
                TempData["InfoMessage"] = res.Message;
            else
                TempData["SuccessMessage"] = res.Message;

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
        public async Task<IActionResult> DatLichHen(
            [FromBody] DatLichHenInputModel model,
            [FromServices] NhaTot.Web.Services.Email.ITransactionalEmailService? transactionalEmail = null)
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

            if (tinDang.MaNguoiDang.HasValue && tinDang.MaNguoiDang.Value == currentUserId)
            {
                return Json(new { success = false, message = "Bạn đang là chủ sở hữu tin đăng này nên không cần đặt lịch hẹn xem nhà." });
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

            if (tinDang.MaNguoiDang.HasValue && tinDang.MaNguoiDang.Value != currentUserId)
            {
                _context.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = tinDang.MaNguoiDang.Value,
                    TieuDe = $"Khách hẹn xem BĐS #{tinDang.MaTin}",
                    NoiDung = $"{user?.HoTen ?? "Khách hàng"} ({user?.SoDienThoai ?? "Chưa cập nhật SĐT"}) vừa đặt lịch xem tin \"{tinDang.TieuDe}\" lúc {thoiGian:HH:mm dd/MM/yyyy} tại '{diaDiemGap}'.",
                    LoaiThongBao = "LICH_HEN",
                    DaDoc = false,
                    NgayTao = DateTime.Now
                });
            }

            await _context.SaveChangesAsync();

            if (transactionalEmail != null && tinDang.MaNguoiDang.HasValue && tinDang.MaNguoiDang.Value != currentUserId)
            {
                var ownerUser = await _context.NguoiDungs.AsNoTracking().FirstOrDefaultAsync(u => u.MaNguoiDung == tinDang.MaNguoiDang.Value);
                if (ownerUser != null && ownerUser.EmailNotificationsEnabled && !string.IsNullOrWhiteSpace(ownerUser.Email))
                {
                    var baseUrl = $"{Request.Scheme}://{Request.Host}";
                    var partnerText = $"{user?.HoTen ?? "Khách hàng"} ({user?.SoDienThoai ?? "--"})";
                    var html = NhaTot.Web.Services.Email.TransactionalEmailService.BuildAppointmentEmailHtml(
                        ownerUser.HoTen,
                        $"Bạn vừa có lịch hẹn xem bất động sản mới (#{lichHen.MaLichHen}).",
                        tinDang.TieuDe,
                        tinDang.MaTin,
                        thoiGian,
                        diaDiemGap,
                        partnerText,
                        model.GhiChu,
                        baseUrl,
                        "HOSTED");
                    _ = await transactionalEmail.SendImmediateEmailAsync(
                        ownerUser.Email,
                        ownerUser.HoTen,
                        $"[Nhà Tốt] Khách hẹn xem BĐS #{tinDang.MaTin}: {tinDang.TieuDe}",
                        html,
                        allowWhenGlobalOptOut: false,
                        userEmailNotificationsEnabled: ownerUser.EmailNotificationsEnabled);
                }
            }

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

            long? currentUserId = TryGetCurrentUserId(out var uid) ? uid : null;
            var cleanName = string.IsNullOrWhiteSpace(model.HoTen) ? "Khách hàng" : model.HoTen.Trim();
            var cleanPhone = string.IsNullOrWhiteSpace(model.SoDienThoai) ? string.Empty : model.SoDienThoai.Trim();
            var cleanNote = string.IsNullOrWhiteSpace(model.NoiDung) ? "Nhờ chuyên viên liên hệ tư vấn chi tiết." : model.NoiDung.Trim();

            var yeuCau = new YeuCauTuVan
            {
                MaNguoiGui = currentUserId,
                TieuDe = $"Tư vấn tin #{model.MaTin} — {cleanName}",
                NoiDung = $"[Yêu cầu tư vấn tin #{model.MaTin} - Họ tên: {cleanName} - SĐT: {cleanPhone}]: {cleanNote}",
                MucDoUuTien = 2,
                NgayTao = DateTime.Now,
                TrangThai = "CHO_XU_LY"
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