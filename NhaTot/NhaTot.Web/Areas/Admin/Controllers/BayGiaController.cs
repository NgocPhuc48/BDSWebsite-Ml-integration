using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Areas.Admin.Models;
using NhaTot.Web.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Roles = "Admin")]
    public class BayGiaController : Controller
    {
        private readonly NhaTotDbContext _context;

        public BayGiaController(NhaTotDbContext context)
        {
            _context = context;
        }

        // GET: /Admin/BayGia
        public async Task<IActionResult> Index(string? trangThai = null)
        {
            var query = _context.MucTieuTheoDoiGias
                .Include(m => m.MaNguoiDungNavigation)
                .Include(m => m.MaLoaiBdsNavigation)
                .Include(m => m.MaQuanHuyenNavigation)
                .Include(m => m.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
                .AsQueryable();

            if (!string.IsNullOrEmpty(trangThai) && trangThai != "ALL")
            {
                query = query.Where(m => m.TrangThai == trangThai);
            }

            var mucTieus = await query
                .OrderByDescending(m => m.NgayTao)
                .ToListAsync();

            var now = DateTime.Now;

            // Load ví của tất cả người dùng liên quan
            var userIds = mucTieus.Where(m => m.MaNguoiDung.HasValue).Select(m => m.MaNguoiDung!.Value).Distinct().ToList();
            var viList = await _context.ViTaiKhoans.Where(v => v.MaNguoiDung.HasValue && userIds.Contains(v.MaNguoiDung.Value)).ToListAsync();

            var items = new List<AdminMucTieuItemDto>();
            foreach (var m in mucTieus)
            {
                var vi = viList.FirstOrDefault(v => v.MaNguoiDung == m.MaNguoiDung);

                // Khu vực hiển thị
                string kv = "Nghệ An";
                if (m.MaPhuongXaNavigation != null)
                {
                    kv = $"{m.MaPhuongXaNavigation.TenPhuongXa}, {m.MaQuanHuyenNavigation?.TenQuanHuyen}";
                }
                else if (m.MaQuanHuyenNavigation != null)
                {
                    kv = m.MaQuanHuyenNavigation.TenQuanHuyen ?? "Nghệ An";
                }

                // Đếm số lượng tin khớp hiện có
                var resolvedProvinceId = m.MaTinh
                    ?? m.MaQuanHuyenNavigation?.MaTinh
                    ?? m.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;
                int soTinKhop = await DemSoTinKhopAsync(resolvedProvinceId, m.MaQuanHuyen, m.MaPhuongXa, m.MaLoaiBds, m.LoaiGiaoDich, m.GiaMongMuonVnd);

                items.Add(new AdminMucTieuItemDto
                {
                    MaMucTieu = m.MaMucTieu,
                    MaNguoiDung = m.MaNguoiDung,
                    TenNguoiDung = m.MaNguoiDungNavigation?.HoTen ?? "Người dùng #" + m.MaNguoiDung,
                    SoDienThoai = m.MaNguoiDungNavigation?.SoDienThoai ?? "---",
                    Email = m.MaNguoiDungNavigation?.Email ?? "---",
                    SoDuViHienTai = vi?.SoDuDiem ?? 0,
                    TenKhuVuc = kv,
                    TenLoaiBds = m.MaLoaiBdsNavigation?.TenLoaiBds ?? "Bất động sản",
                    LoaiGiaoDich = m.LoaiGiaoDich ?? "BAN",
                    GiaMongMuonVnd = m.GiaMongMuonVnd,
                    TienCocDiem = m.TienCocDiem ?? 100000,
                    TrangThai = m.TrangThai ?? "DANG_THEO_DOI",
                    NgayTao = m.NgayTao,
                    NgayHetHan = m.NgayHetHan,
                    DaQuaHan = m.NgayHetHan.HasValue && now >= m.NgayHetHan.Value,
                    SoTinKhop = soTinKhop
                });
            }

            // Thống kê nhanh toàn hệ thống
            var allTargets = await _context.MucTieuTheoDoiGias.ToListAsync();

            var viewModel = new AdminBayGiaViewModel
            {
                FilterTrangThai = trangThai ?? "ALL",
                TongMucTieuDangChay = allTargets.Count(m => m.TrangThai == "DANG_THEO_DOI" || m.TrangThai == "ACTIVE"),
                TongDiemTamGiuCoc = allTargets.Where(m => m.TrangThai == "DANG_THEO_DOI" || m.TrangThai == "ACTIVE").Sum(m => m.TienCocDiem ?? 100000),
                TongMucTieuDaKhop = allTargets.Count(m => m.TrangThai == "DA_KHOP_LENH"),
                TongMucTieuDaHoanTien = allTargets.Count(m => m.TrangThai == "DA_HOAN_TIEN"),
                DanhSachMucTieu = items
            };

            return View(viewModel);
        }

        // POST: /Admin/BayGia/ChayDoiSoatVaHoanCoc
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChayDoiSoatVaHoanCoc()
        {
            var now = DateTime.Now;

            // Tìm các mục tiêu đang theo dõi mà đã quá NgayHetHan
            var targetsQuaHan = await _context.MucTieuTheoDoiGias
                .Include(m => m.MaQuanHuyenNavigation)
                .Include(m => m.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
                .Where(m => (m.TrangThai == "DANG_THEO_DOI" || m.TrangThai == "ACTIVE") && m.NgayHetHan.HasValue && m.NgayHetHan.Value <= now)
                .ToListAsync();

            if (!targetsQuaHan.Any())
            {
                TempData["InfoMessage"] = "Hiện tại không có mục tiêu nào quá hạn cần hoàn cọc hoặc khớp lệnh.";
                return RedirectToAction("Index");
            }

            int soMucTieuHoanCoc = 0;
            decimal tongDiemHoan = 0;
            int soMucTieuKhopLenh = 0;

            foreach (var m in targetsQuaHan)
            {
                var resolvedProvinceId = m.MaTinh
                    ?? m.MaQuanHuyenNavigation?.MaTinh
                    ?? m.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;
                int soTinKhop = await DemSoTinKhopAsync(resolvedProvinceId, m.MaQuanHuyen, m.MaPhuongXa, m.MaLoaiBds, m.LoaiGiaoDich, m.GiaMongMuonVnd);

                if (soTinKhop == 0)
                {
                    // Hoàn lại tiền cọc cho người dùng
                    if (m.MaNguoiDung.HasValue)
                    {
                        var vi = await _context.ViTaiKhoans.FirstOrDefaultAsync(v => v.MaNguoiDung == m.MaNguoiDung.Value);
                        if (vi == null)
                        {
                            vi = new ViTaiKhoan
                            {
                                MaNguoiDung = m.MaNguoiDung.Value,
                                SoDuDiem = 0,
                                TrangThai = "ACTIVE",
                                NgayTao = now,
                                NgayCapNhat = now
                            };
                            _context.ViTaiKhoans.Add(vi);
                        }

                        decimal diemHoan = m.TienCocDiem ?? 100000m;
                        vi.SoDuDiem = (vi.SoDuDiem ?? 0) + diemHoan;
                        vi.NgayCapNhat = now;

                        var gdHoan = new LichSuGiaoDich
                        {
                            MaVi = vi.MaVi,
                            LoaiGiaoDich = "HOAN_COC",
                            SoDiem = diemHoan,
                            SoDuSauGiaoDich = vi.SoDuDiem,
                            MoTa = $"Admin chạy đối soát: Hoàn tiền cọc mục tiêu Bẫy Giá #{m.MaMucTieu} do quá hạn 1 tháng không có tin khớp (+{diemHoan:N0} đ)",
                            NgayTao = now
                        };
                        _context.LichSuGiaoDiches.Add(gdHoan);

                        tongDiemHoan += diemHoan;
                        soMucTieuHoanCoc++;
                    }

                    m.TrangThai = "DA_HOAN_TIEN";
                }
                else
                {
                    // Đã có tin khớp lệnh -> Không hoàn tiền
                    m.TrangThai = "DA_KHOP_LENH";
                    soMucTieuKhopLenh++;
                }
            }

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Chạy đối soát thành công! Đã hoàn cọc cho {soMucTieuHoanCoc} mục tiêu (tổng hoàn {tongDiemHoan:N0} điểm) và xác nhận khớp lệnh cho {soMucTieuKhopLenh} mục tiêu.";
            return RedirectToAction("Index");
        }

        // Đếm số lượng tin khớp nguồn cung (TinDang đã duyệt + DuLieuThuThap OFFER đã duyệt)
        private async Task<int> DemSoTinKhopAsync(int? maTinh, int? maQuanHuyen, int? maPhuongXa, int? maLoaiBds, string? loaiGiaoDich, decimal? maxGia)
        {
            var now = DateTime.Now;
            decimal? nguongGia = maxGia.HasValue && maxGia.Value > 0 ? maxGia.Value : null;

            int[] equivTypeIds = Array.Empty<int>();
            if (maLoaiBds.HasValue && maLoaiBds > 0)
            {
                var allTypes = await _context.LoaiBds.AsNoTracking()
                    .Where(l => l.TrangThai == true)
                    .Select(l => new { l.MaLoaiBds, l.TenLoaiBds })
                    .ToListAsync();
                equivTypeIds = BayGiaRecommendationEngine.ResolveEquivalentTypeIds(
                    allTypes, maLoaiBds, null, x => x.MaLoaiBds, x => x.TenLoaiBds);
            }

            // 1. TinDang đã duyệt, chưa đóng, còn hạn
            var tinDangQuery = _context.TinDangs
                .AsNoTracking()
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaPhuongXaNavigation)
                        .ThenInclude(p => p!.MaQuanHuyenNavigation)
                .Where(t => t.TrangThai == "APPROVED"
                    && t.ClosedAtUtc == null
                    && (!t.NgayHetHan.HasValue || t.NgayHetHan > now));

            if (!string.IsNullOrEmpty(loaiGiaoDich))
                tinDangQuery = tinDangQuery.Where(t => t.LoaiGiaoDich == loaiGiaoDich);

            if (equivTypeIds.Length > 0)
            {
                tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null);
                tinDangQuery = BayGiaRecommendationEngine.WhereTypeIdIn(tinDangQuery, t => t.MaBdsNavigation!.MaLoaiBds, equivTypeIds);
            }

            if (maPhuongXa.HasValue && maPhuongXa > 0)
                tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.MaPhuongXa == maPhuongXa);
            else if (maQuanHuyen.HasValue && maQuanHuyen > 0)
                tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyen == maQuanHuyen);
            else if (maTinh.HasValue && maTinh > 0)
                tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null
                    && t.MaBdsNavigation.MaPhuongXaNavigation != null
                    && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation != null
                    && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinh == maTinh);

            if (nguongGia.HasValue)
            {
                tinDangQuery = tinDangQuery.Where(t => t.GiaRaoVnd.HasValue && t.GiaRaoVnd.Value > 0 && t.GiaRaoVnd <= nguongGia.Value);
            }

            int countTinDang = await tinDangQuery.CountAsync();

            // 2. DuLieuThuThap OFFER đã duyệt (bao gồm cả bản ghi có DuLieuGocJson != null)
            string? provinceName = maTinh is > 0
                ? await _context.TinhThanhs.AsNoTracking().Where(t => t.MaTinh == maTinh).Select(t => t.TenTinh).FirstOrDefaultAsync()
                : null;

            var crawlQuery = from post in _context.DuLieuThuThaps.AsNoTracking()
                             join w in _context.PhuongXas on post.MaPhuongXaDaDuyet equals w.MaPhuongXa into wardGroup
                             from ward in wardGroup.DefaultIfEmpty()
                             where post.TrangThaiXuLy == "APPROVED" && post.LoaiNoiDungDaDuyet == "OFFER"
                                 && (post.MaNguonNavigation == null || post.MaNguonNavigation.TenNguon == null || !post.MaNguonNavigation.TenNguon.Contains("HuggingFace"))
                             select new
                             {
                                 post.GiaRaoVnd,
                                 post.GiaMinVnd,
                                 post.GiaMaxVnd,
                                 post.DienTich,
                                 post.MaLoaiBdsDaDuyet,
                                 post.LoaiGiaoDichDaDuyet,
                                 post.MaPhuongXaDaDuyet,
                                 post.TinhNguon,
                                 DistrictId = ward != null ? ward.MaQuanHuyen : (int?)null,
                                 ProvinceId = ward != null && ward.MaQuanHuyenNavigation != null ? ward.MaQuanHuyenNavigation.MaTinh : (int?)null
                             };

            if (!string.IsNullOrEmpty(loaiGiaoDich))
                crawlQuery = crawlQuery.Where(x => x.LoaiGiaoDichDaDuyet == loaiGiaoDich);

            if (equivTypeIds.Length > 0)
                crawlQuery = BayGiaRecommendationEngine.WhereTypeIdIn(crawlQuery, x => x.MaLoaiBdsDaDuyet, equivTypeIds);

            if (maPhuongXa.HasValue && maPhuongXa > 0)
                crawlQuery = crawlQuery.Where(x => x.MaPhuongXaDaDuyet == maPhuongXa);
            else if (maQuanHuyen.HasValue && maQuanHuyen > 0)
                crawlQuery = crawlQuery.Where(x => x.DistrictId == maQuanHuyen);
            else if (maTinh.HasValue && maTinh > 0)
                crawlQuery = crawlQuery.Where(x => x.ProvinceId == maTinh || (x.MaPhuongXaDaDuyet == null && x.TinhNguon != null));

            var crawlRows = await crawlQuery.ToListAsync();
            int countCrawl = crawlRows.Count(x =>
            {
                if (maPhuongXa is null or <= 0 && maQuanHuyen is null or <= 0 && maTinh is > 0 && x.ProvinceId == null
                    && !NhaTot.Web.Services.CrawlSuggestionService.ProvinceMatches(provinceName, x.TinhNguon))
                {
                    return false;
                }

                var parsed = NhaTot.Web.Services.RealEstateTextExtractor.TryParseGiaRaoVnd(x.GiaRaoVnd);
                var effMin = parsed ?? x.GiaMinVnd;
                var effMax = parsed ?? x.GiaMaxVnd;
                return NhaTot.Web.Services.CrawlSuggestionPolicy.FitsRange(effMin, effMax, x.DienTich, null, nguongGia, null);
            });

            return countTinDang + countCrawl;
        }

        // POST: /Admin/BayGia/TimKiem4NenTang/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TimKiem4NenTang(
            long id,
            [FromServices] IMultiSourcePlaywrightCrawler multiCrawler,
            CancellationToken ct = default)
        {
            var m = await _context.MucTieuTheoDoiGias
                .Include(x => x.MaLoaiBdsNavigation)
                .Include(x => x.MaQuanHuyenNavigation)
                    .ThenInclude(q => q!.MaTinhNavigation)
                .Include(x => x.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
                        .ThenInclude(q => q!.MaTinhNavigation)
                .FirstOrDefaultAsync(x => x.MaMucTieu == id, ct);

            if (m == null) return NotFound();

            var resolvedProvinceId = m.MaTinh
                ?? m.MaQuanHuyenNavigation?.MaTinh
                ?? m.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;

            string? provinceName = resolvedProvinceId.HasValue
                ? await _context.TinhThanhs.AsNoTracking()
                    .Where(t => t.MaTinh == resolvedProvinceId.Value)
                    .Select(t => t.TenTinh)
                    .FirstOrDefaultAsync(ct)
                : null;
            provinceName = string.IsNullOrWhiteSpace(provinceName) ? "Nghệ An" : provinceName;

            var tx = string.IsNullOrWhiteSpace(m.LoaiGiaoDich) ? "BAN" : m.LoaiGiaoDich.Trim().ToUpperInvariant();
            var typeName = m.MaLoaiBdsNavigation?.TenLoaiBds;
            var areaPart = m.MaPhuongXaNavigation?.TenPhuongXa ?? m.MaQuanHuyenNavigation?.TenQuanHuyen;

            var keyword = NhaTot.Web.Services.Crawler.MultiSourcePlaywrightCrawler.BuildCompactSearchKeyword(
                tx, typeName, areaPart, provinceName);

            var report = await multiCrawler.RunAsync(new MultiSourceCrawlRequest(
                Keyword: keyword,
                Province: provinceName,
                TransactionType: tx,
                PropertyTypeId: m.MaLoaiBds,
                Sources: ["nhatot", "batdongsan", "tiktok", "facebook"],
                MaxItemsPerSource: 15,
                AutoApproveClean: true), ct);

            TempData["MultiCrawlReportJson"] = JsonSerializer.Serialize(report);
            TempData["SuccessMessage"] = $"Đã hoàn tất quét 4 nền tảng cho mục tiêu #{id}: thu mới {report.TotalInserted} tin, tự duyệt {report.TotalAutoApproved} tin, khớp thêm {report.TotalMatched} kết quả.";
            return RedirectToAction(nameof(ChiTiet), new { id });
        }

        // GET: /Admin/BayGia/ChiTiet/5
        [HttpGet]
        public async Task<IActionResult> ChiTiet(
            long id,
            [FromServices] CrawlSuggestionService suggestions,
            CancellationToken ct = default)
        {
            var m = await _context.MucTieuTheoDoiGias
                .Include(x => x.MaNguoiDungNavigation)
                .Include(x => x.MaLoaiBdsNavigation)
                .Include(x => x.MaQuanHuyenNavigation)
                    .ThenInclude(q => q!.MaTinhNavigation)
                .Include(x => x.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
                        .ThenInclude(q => q!.MaTinhNavigation)
                .FirstOrDefaultAsync(x => x.MaMucTieu == id, ct);

            if (m == null) return NotFound();

            var vi = m.MaNguoiDung.HasValue
                ? await _context.ViTaiKhoans.AsNoTracking().FirstOrDefaultAsync(v => v.MaNguoiDung == m.MaNguoiDung.Value, ct)
                : null;

            var resolvedProvinceId = m.MaTinh
                ?? m.MaQuanHuyenNavigation?.MaTinh
                ?? m.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;

            var targetCreated = m.NgayTao ?? DateTime.Now;
            var ncCandidates = await _context.NhuCauTimKiems.AsNoTracking()
                .Where(n => n.MaNguoiDung == m.MaNguoiDung
                    && n.MaLoaiBds == m.MaLoaiBds
                    && (n.MaPhuongXa == m.MaPhuongXa || (!n.MaPhuongXa.HasValue && !m.MaPhuongXa.HasValue)))
                .ToListAsync(ct);
            var nc = ncCandidates
                .OrderBy(n => Math.Abs(((n.NgayTao ?? targetCreated) - targetCreated).TotalSeconds))
                .FirstOrDefault();

            var tieuChi = new TieuChiBayGiaDetailDto();
            var moTaList = new List<string>();
            if (nc?.DienTichMin.HasValue == true)
            {
                tieuChi.DienTichMin = nc.DienTichMin;
                moTaList.Add($"Diện tích ≥ {nc.DienTichMin:N0} m²");
            }
            if (!string.IsNullOrWhiteSpace(nc?.TieuChiThem))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<TieuChiBayGiaDetailDto>(nc.TieuChiThem, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (parsed != null)
                    {
                        tieuChi = parsed;
                        if (tieuChi.DienTichMin.HasValue && !moTaList.Any(x => x.Contains("Diện tích")))
                            moTaList.Add($"Diện tích ≥ {tieuChi.DienTichMin:N0} m²");
                        if (!string.IsNullOrEmpty(tieuChi.Huong)) moTaList.Add($"Hướng: {tieuChi.Huong}");
                        if (!string.IsNullOrEmpty(tieuChi.PhapLy)) moTaList.Add($"Pháp lý: {tieuChi.PhapLy}");
                        if (tieuChi.SoPhongNgu.HasValue) moTaList.Add($"Phòng ngủ ≥ {tieuChi.SoPhongNgu}");
                        if (tieuChi.MatTienMinM.HasValue) moTaList.Add($"Mặt tiền ≥ {tieuChi.MatTienMinM:N1} m");
                    }
                }
                catch { }
            }

            var demand = new BayGiaDemandProfile(
                TransactionType: m.LoaiGiaoDich ?? "BAN",
                PropertyTypeId: m.MaLoaiBds ?? 0,
                PropertyTypeName: m.MaLoaiBdsNavigation?.TenLoaiBds,
                ProvinceId: resolvedProvinceId,
                DistrictId: m.MaQuanHuyen,
                WardId: m.MaPhuongXa,
                MinPrice: nc?.NganSachMinVnd,
                MaxPrice: m.GiaMongMuonVnd > 0 ? m.GiaMongMuonVnd : nc?.NganSachMaxVnd,
                MinArea: tieuChi.DienTichMin,
                Direction: tieuChi.Huong,
                LegalStatus: tieuChi.PhapLy,
                MinBedrooms: tieuChi.SoPhongNgu,
                MinFrontageM: tieuChi.MatTienMinM);

            var (tinDangList, nguonNgoaiList) = await suggestions.FindRecommendedBySourceAsync(demand);

            var recentCrawled = await _context.DuLieuThuThaps.AsNoTracking()
                .Include(d => d.MaNguonNavigation)
                .Where(d => d.MaNguonNavigation != null
                    && (d.MaNguonNavigation.SourceType == "PLAYWRIGHT_WEB" || d.MaNguonNavigation.SourceType == "PLAYWRIGHT_SOCIAL"))
                .OrderByDescending(d => d.NgayThuThap)
                .Take(30)
                .ToListAsync(ct);

            MultiSourceCrawlReport? crawlReport = null;
            if (TempData["MultiCrawlReportJson"] is string reportJson && !string.IsNullOrWhiteSpace(reportJson))
            {
                try
                {
                    crawlReport = JsonSerializer.Deserialize<MultiSourceCrawlReport>(reportJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch { }
            }

            string kv = m.MaPhuongXaNavigation != null
                ? $"{m.MaPhuongXaNavigation.TenPhuongXa}, {m.MaQuanHuyenNavigation?.TenQuanHuyen}"
                : (m.MaQuanHuyenNavigation?.TenQuanHuyen ?? "Nghệ An");

            var dto = new AdminMucTieuItemDto
            {
                MaMucTieu = m.MaMucTieu,
                MaNguoiDung = m.MaNguoiDung,
                TenNguoiDung = m.MaNguoiDungNavigation?.HoTen ?? "Người dùng #" + m.MaNguoiDung,
                SoDienThoai = m.MaNguoiDungNavigation?.SoDienThoai ?? "---",
                Email = m.MaNguoiDungNavigation?.Email ?? "---",
                SoDuViHienTai = vi?.SoDuDiem ?? 0,
                TenKhuVuc = kv,
                TenLoaiBds = m.MaLoaiBdsNavigation?.TenLoaiBds ?? "Bất động sản",
                LoaiGiaoDich = m.LoaiGiaoDich ?? "BAN",
                GiaMongMuonVnd = m.GiaMongMuonVnd,
                TienCocDiem = m.TienCocDiem ?? 100000,
                TrangThai = m.TrangThai ?? "DANG_THEO_DOI",
                NgayTao = m.NgayTao,
                NgayHetHan = m.NgayHetHan,
                DaQuaHan = m.NgayHetHan.HasValue && DateTime.Now >= m.NgayHetHan.Value,
                SoTinKhop = tinDangList.Count + nguonNgoaiList.Count
            };

            return View(new AdminBayGiaChiTietViewModel
            {
                MucTieu = dto,
                DanhSachMoTaTieuChi = moTaList,
                CrawlReport = crawlReport,
                TinDangTuongDong = tinDangList,
                TinNguonNgoaiTuongDong = nguonNgoaiList,
                DuLieuMoiThuThap = recentCrawled,
                NguongTuongDongPhanTram = (int)BayGiaRecommendationEngine.DefaultMinSimilarityPercent
            });
        }
    }
}
