using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;

namespace NhaTot.Web.Controllers
{
    [Authorize]
    public class BayGiaController : Controller
    {
        private readonly NhaTotDbContext _context;
        private readonly NhaTot.Web.Services.CrawlSuggestionService _suggestions;
        private readonly NhaTot.Web.Services.SubscriptionService _subscription;
        private readonly NhaTot.Web.Services.Contracts.IMatchingNotificationService _matching;
        private const decimal TIEN_COC_BAY_GIA = 100000m; // 100.000 đ tạm giữ cọc cho mỗi mục tiêu theo dõi bẫy giá

        public BayGiaController(
            NhaTotDbContext context,
            NhaTot.Web.Services.CrawlSuggestionService suggestions,
            NhaTot.Web.Services.SubscriptionService subscription,
            NhaTot.Web.Services.Contracts.IMatchingNotificationService matching)
        {
            _context = context;
            _suggestions = suggestions;
            _subscription = subscription;
            _matching = matching;
        }

        private long GetCurrentUserId()
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return long.TryParse(claim, out var id) ? id : 0;
        }

        // GET: /BayGia
        public async Task<IActionResult> Index(
            long? targetId = null,
            int? prefillLoaiBds = null,
            int? prefillTinh = null,
            int? prefillQuan = null,
            int? prefillPhuong = null,
            decimal? prefillMaxGia = null,
            decimal? prefillDienTich = null)
        {
            long userId = GetCurrentUserId();

            // Lấy thông tin ví hoặc tạo mới nếu chưa có
            var vi = await LayHoacTaoViAsync(userId);
            decimal soDu = vi.SoDuDiem ?? 0;
            ViewBag.PlanStatus = await _subscription.GetUserPlanStatusAsync(userId);

            // Load danh sách danh mục hỗ trợ cascade chọn (gom nhóm Loại BĐS chuẩn để tránh trùng tên gây nhầm)
            var tinhThanhs = await _context.TinhThanhs.Where(t => t.TrangThai == true).ToListAsync();
            var tinhMap = tinhThanhs.ToDictionary(t => t.MaTinh, t => t.TenTinh ?? "");
            ViewBag.DanhSachTinhThanh = tinhThanhs;
            var rawLoaiBds = await _context.LoaiBds.Where(l => l.TrangThai == true).ToListAsync();
            var canonicalLoaiBds = NhaTot.Web.Services.BayGiaRecommendationEngine.SelectCanonicalPropertyTypes(
                rawLoaiBds,
                l => l.MaLoaiBds,
                l => l.TenLoaiBds);
            ViewBag.DanhSachLoaiBds = canonicalLoaiBds;

            // Lấy danh sách mục tiêu bẫy giá của người dùng
            var mucTieus = await _context.MucTieuTheoDoiGias
                .Include(m => m.MaQuanHuyenNavigation)
                .Include(m => m.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
                .Include(m => m.MaLoaiBdsNavigation)
                .Where(m => m.MaNguoiDung == userId)
                .OrderByDescending(m => m.NgayTao)
                .ToListAsync();

            var userTargetIds = mucTieus.Select(m => m.MaMucTieu).ToList();
            var activeCrawlJobs = await _context.CrawlJobs.AsNoTracking()
                .Where(j => j.Status == "PENDING" || j.Status == "RUNNING")
                .Select(j => new { j.TargetId, j.CooldownKey })
                .ToListAsync();
            var activeCrawlTargetIds = activeCrawlJobs
                .Where(j => j.TargetId.HasValue && userTargetIds.Contains(j.TargetId.Value))
                .Select(j => j.TargetId!.Value)
                .ToHashSet();
            var activeCrawlKeys = activeCrawlJobs
                .Where(j => !string.IsNullOrWhiteSpace(j.CooldownKey))
                .Select(j => j.CooldownKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Lấy các NhuCauTimKiem của user
            var nhuCaus = await _context.NhuCauTimKiems
                .Where(n => n.MaNguoiDung == userId)
                .OrderByDescending(n => n.NgayTao)
                .ToListAsync();

            var formTao = new TaoMucTieuBayGiaViewModel();
            bool hasPrefill = prefillLoaiBds.HasValue || prefillMaxGia.HasValue || prefillPhuong.HasValue || prefillQuan.HasValue || prefillTinh.HasValue;
            if (hasPrefill)
            {
                if (prefillLoaiBds is > 0)
                {
                    var requestedRow = rawLoaiBds.FirstOrDefault(x => x.MaLoaiBds == prefillLoaiBds.Value);
                    var reqGroup = NhaTot.Web.Services.BayGiaRecommendationEngine.NormalizeTypeGroup(requestedRow?.TenLoaiBds);
                    var canonicalMatch = !string.IsNullOrEmpty(reqGroup)
                        ? canonicalLoaiBds.FirstOrDefault(x => NhaTot.Web.Services.BayGiaRecommendationEngine.NormalizeTypeGroup(x.TenLoaiBds) == reqGroup)
                        : null;
                    formTao.MaLoaiBds = canonicalMatch?.MaLoaiBds ?? prefillLoaiBds.Value;
                }
                if (prefillTinh is > 0) formTao.MaTinh = prefillTinh.Value;
                if (prefillQuan is > 0) formTao.MaQuanHuyen = prefillQuan.Value;
                if (prefillPhuong is > 0) formTao.MaPhuongXa = prefillPhuong.Value;
                if (prefillMaxGia is > 0) formTao.NganSachMaxVnd = Math.Round(prefillMaxGia.Value);
                if (prefillDienTich is > 0) formTao.DienTichMin = Math.Round(prefillDienTich.Value, 1);
                ViewBag.ForceOpenCreateForm = true;
                ViewBag.PrefillQuan = prefillQuan;
                ViewBag.PrefillPhuong = prefillPhuong;
            }

            var viewModel = new BayGiaIndexViewModel
            {
                SoDuViHienTai = soDu,
                FormTao = formTao,
                MucTieuDangXemId = targetId,
                DanhSachMucTieu = new List<MucTieuTheoDoiChiTietDto>()
            };

            bool coThayDoiCsDl = false;
            var now = DateTime.Now;

            foreach (var m in mucTieus)
            {
                // Tìm NhuCauTimKiem tương ứng theo MaLoaiBds, MaPhuongXa và xấp xỉ thời gian tạo
                var nc = nhuCaus
                    .Where(n => n.MaLoaiBds == m.MaLoaiBds && 
                                (n.MaPhuongXa == m.MaPhuongXa || (!n.MaPhuongXa.HasValue && !m.MaPhuongXa.HasValue)))
                    .OrderBy(n => Math.Abs(((n.NgayTao ?? m.NgayTao ?? now) - (m.NgayTao ?? now)).TotalSeconds))
                    .FirstOrDefault();

                decimal? minGia = nc?.NganSachMinVnd;
                decimal maxGia = m.GiaMongMuonVnd ?? nc?.NganSachMaxVnd ?? 0;

                // Parse tiêu chí chi tiết từ TieuChiThem
                var tieuChiDetail = new TieuChiBayGiaDetailDto();
                var moTaList = new List<string>();

                if (nc?.DienTichMin.HasValue == true)
                {
                    tieuChiDetail.DienTichMin = nc.DienTichMin;
                    moTaList.Add($"Diện tích ≥ {nc.DienTichMin:N0} m²");
                }

                if (nc != null && !string.IsNullOrEmpty(nc.TieuChiThem))
                {
                    try
                    {
                        var parsed = JsonSerializer.Deserialize<TieuChiBayGiaDetailDto>(nc.TieuChiThem, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (parsed != null)
                        {
                            tieuChiDetail = parsed;
                            if (tieuChiDetail.DienTichMin.HasValue && !moTaList.Any(x => x.Contains("Diện tích")))
                            {
                                moTaList.Add($"Diện tích ≥ {tieuChiDetail.DienTichMin:N0} m²");
                            }
                            if (!string.IsNullOrEmpty(tieuChiDetail.Huong))
                            {
                                moTaList.Add($"Hướng: {tieuChiDetail.Huong}");
                            }
                            if (!string.IsNullOrEmpty(tieuChiDetail.PhapLy))
                            {
                                moTaList.Add($"Pháp lý: {tieuChiDetail.PhapLy}");
                            }
                            // Đất
                            if (!string.IsNullOrEmpty(tieuChiDetail.LoaiDat))
                            {
                                moTaList.Add($"Loại đất: {tieuChiDetail.LoaiDat}");
                            }
                            if (tieuChiDetail.MatTienMinM.HasValue)
                            {
                                moTaList.Add($"Mặt tiền ≥ {tieuChiDetail.MatTienMinM:N1} m");
                            }
                            if (tieuChiDetail.ChieuSauMinM.HasValue)
                            {
                                moTaList.Add($"Chiều sâu ≥ {tieuChiDetail.ChieuSauMinM:N1} m");
                            }
                            if (!string.IsNullOrEmpty(tieuChiDetail.LoaiDuong))
                            {
                                moTaList.Add($"Loại đường: {tieuChiDetail.LoaiDuong}");
                            }
                            if (tieuChiDetail.DoRongDuongMinM.HasValue)
                            {
                                moTaList.Add($"Đường rộng ≥ {tieuChiDetail.DoRongDuongMinM:N1} m");
                            }
                            if (!string.IsNullOrEmpty(tieuChiDetail.HinhDangDat))
                            {
                                moTaList.Add($"Hình dáng: {tieuChiDetail.HinhDangDat}");
                            }
                            // Nhà
                            if (tieuChiDetail.SoTangMin.HasValue)
                            {
                                moTaList.Add($"Số tầng ≥ {tieuChiDetail.SoTangMin}");
                            }
                            if (tieuChiDetail.SoPhongNgu.HasValue)
                            {
                                moTaList.Add($"Số phòng ngủ ≥ {tieuChiDetail.SoPhongNgu}");
                            }
                            if (tieuChiDetail.SoWcMin.HasValue)
                            {
                                moTaList.Add($"Số WC ≥ {tieuChiDetail.SoWcMin}");
                            }
                            if (tieuChiDetail.NamXayDungMin.HasValue)
                            {
                                moTaList.Add($"Năm XD từ {tieuChiDetail.NamXayDungMin}");
                            }
                            if (!string.IsNullOrEmpty(tieuChiDetail.TinhTrangNha))
                            {
                                moTaList.Add($"Tình trạng: {tieuChiDetail.TinhTrangNha}");
                            }
                            if (!string.IsNullOrEmpty(tieuChiDetail.NoiThat))
                            {
                                moTaList.Add($"Nội thất: {tieuChiDetail.NoiThat}");
                            }
                            if (!string.IsNullOrEmpty(tieuChiDetail.GhiChu))
                            {
                                moTaList.Add($"Ghi chú: {tieuChiDetail.GhiChu}");
                            }
                        }
                    }
                    catch { }
                }

                var resolvedProvinceId = m.MaTinh
                    ?? m.MaQuanHuyenNavigation?.MaTinh
                    ?? m.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;

                string loaiGiaoDich = m.LoaiGiaoDich ?? "BAN";
                var danhSachKhop = await TimKiemKetQuaKhopAsync(resolvedProvinceId, m.MaQuanHuyen, m.MaPhuongXa, m.MaLoaiBds, loaiGiaoDich, minGia, maxGia, tieuChiDetail);

                var demand = new NhaTot.Web.Services.BayGiaDemandProfile(
                    TransactionType: loaiGiaoDich,
                    PropertyTypeId: m.MaLoaiBds ?? 0,
                    PropertyTypeName: m.MaLoaiBdsNavigation?.TenLoaiBds,
                    ProvinceId: resolvedProvinceId,
                    DistrictId: m.MaQuanHuyen,
                    WardId: m.MaPhuongXa,
                    MinPrice: minGia,
                    MaxPrice: maxGia > 0 ? maxGia : null,
                    MinArea: tieuChiDetail.DienTichMin,
                    Direction: tieuChiDetail.Huong,
                    LegalStatus: tieuChiDetail.PhapLy,
                    MinBedrooms: tieuChiDetail.SoPhongNgu,
                    MinFrontageM: tieuChiDetail.MatTienMinM);

                var goiY = await _suggestions.FindRecommendedAsync(
                    demand,
                    danhSachKhop.Where(x => x.NguonTin == "TinDang").Select(x => x.Id).ToArray());

                bool daHetHan = m.NgayHetHan.HasValue && now >= m.NgayHetHan.Value;
                string trangThaiHienTai = m.TrangThai ?? "DANG_THEO_DOI";
                string? thongBaoHoanTien = null;

                // XỬ LÝ CƠ CHẾ HOÀN TIỀN / KHỚP LỆNH KHI QUÁ HẠN 1 THÁNG
                if (trangThaiHienTai == "DANG_THEO_DOI" || trangThaiHienTai == "ACTIVE")
                {
                    if (daHetHan)
                    {
                        if (danhSachKhop.Count == 0)
                        {
                            // Sau 1 tháng mà danh sách tin khớp vẫn trống (0 tin) -> Hoàn lại TienCocDiem vào ViTaiKhoan
                            decimal soDiemHoan = m.TienCocDiem ?? TIEN_COC_BAY_GIA;
                            vi.SoDuDiem = (vi.SoDuDiem ?? 0) + soDiemHoan;
                            vi.NgayCapNhat = now;

                            var gdHoan = new LichSuGiaoDich
                            {
                                MaVi = vi.MaVi,
                                LoaiGiaoDich = "HOAN_COC",
                                SoDiem = soDiemHoan,
                                SoDuSauGiaoDich = vi.SoDuDiem,
                                MoTa = $"Hoàn tiền cọc mục tiêu Bẫy Giá #{m.MaMucTieu} do sau 1 tháng không có tin phù hợp (+{soDiemHoan:N0} đ)",
                                NgayTao = now
                            };
                            _context.LichSuGiaoDiches.Add(gdHoan);

                            m.TrangThai = "DA_HOAN_TIEN";
                            trangThaiHienTai = "DA_HOAN_TIEN";
                            thongBaoHoanTien = $"Đã hoàn {soDiemHoan:N0} đ cọc vào ví vì không tìm thấy tin phù hợp trong 1 tháng.";
                            coThayDoiCsDl = true;
                        }
                        else
                        {
                            // Đã có tin khớp -> Chuyển sang 'DA_KHOP_LENH' và không hoàn tiền cọc
                            m.TrangThai = "DA_KHOP_LENH";
                            trangThaiHienTai = "DA_KHOP_LENH";
                            coThayDoiCsDl = true;
                        }
                    }
                    else if (danhSachKhop.Count > 0)
                    {
                        // Đang trong thời hạn và có tin khớp
                        trangThaiHienTai = "DANG_THEO_DOI";
                    }
                }

                var cooldownKey = string.Join(
                    ":",
                    resolvedProvinceId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*",
                    m.MaPhuongXa?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*",
                    m.MaLoaiBds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*",
                    loaiGiaoDich.Trim().ToUpperInvariant());

                var itemDto = new MucTieuTheoDoiChiTietDto
                {
                    MaMucTieu = m.MaMucTieu,
                    TenTinh = resolvedProvinceId.HasValue && tinhMap.TryGetValue(resolvedProvinceId.Value, out var tenT) ? tenT : null,
                    TenQuanHuyen = m.MaQuanHuyenNavigation?.TenQuanHuyen,
                    TenPhuongXa = m.MaPhuongXaNavigation?.TenPhuongXa,
                    TenLoaiBds = m.MaLoaiBdsNavigation?.TenLoaiBds,
                    LoaiGiaoDich = loaiGiaoDich,
                    NganSachMinVnd = minGia,
                    NganSachMaxVnd = maxGia,
                    SoPhongNgu = tieuChiDetail.SoPhongNgu,
                    PhiDaTruDiem = m.TienCocDiem,
                    TrangThai = trangThaiHienTai,
                    EmailNotificationsEnabled = m.EmailNotificationsEnabled,
                    HasActiveCrawlJob = activeCrawlTargetIds.Contains(m.MaMucTieu) || (danhSachKhop.Count == 0 && activeCrawlKeys.Contains(cooldownKey)),
                    NgayTao = m.NgayTao,
                    NgayHetHan = m.NgayHetHan,
                    DaHetHan = daHetHan,
                    ThongBaoHoanTien = thongBaoHoanTien,
                    TieuChiChiTiet = tieuChiDetail,
                    DanhSachMoTaTieuChi = moTaList,
                    DanhSachKhop = danhSachKhop,
                    GoiYTuongDong = goiY
                        .OrderByDescending(x => x.NgayDang ?? DateTime.MinValue)
                        .ThenByDescending(x => x.DoTuongDongPhanTram ?? 0)
                        .ToList()
                };

                viewModel.DanhSachMucTieu.Add(itemDto);
            }

            if (coThayDoiCsDl)
            {
                await _context.SaveChangesAsync();
                viewModel.SoDuViHienTai = vi.SoDuDiem ?? 0;
            }

            return View(viewModel);
        }

        // GET: /BayGia/ChiTiet/5
        [HttpGet]
        public async Task<IActionResult> ChiTiet(long id)
        {
            var query = HttpContext?.Request?.Query;
            var tab = query != null && query.TryGetValue("tab", out var tabVal) ? tabVal.ToString() : null;
            var tinPage = query != null && query.TryGetValue("tinPage", out var tinPageVal) && int.TryParse(tinPageVal.ToString(), out var parsedTinPage)
                ? parsedTinPage
                : 1;
            var mxhPage = query != null && query.TryGetValue("mxhPage", out var mxhPageVal) && int.TryParse(mxhPageVal.ToString(), out var parsedMxhPage)
                ? parsedMxhPage
                : 1;
            var chiCoLink = query != null && query.TryGetValue("chiCoLink", out var linkVal) && bool.TryParse(linkVal.ToString(), out var parsedChiCoLink)
                && parsedChiCoLink;
            var showNoise = query != null && query.TryGetValue("showNoise", out var noiseVal) && bool.TryParse(noiseVal.ToString(), out var parsedShowNoise)
                && parsedShowNoise;

            long userId = GetCurrentUserId();
            var m = await _context.MucTieuTheoDoiGias
                .Include(x => x.MaQuanHuyenNavigation)
                .Include(x => x.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
                .Include(x => x.MaLoaiBdsNavigation)
                .FirstOrDefaultAsync(x => x.MaMucTieu == id && (x.MaNguoiDung == userId || User.IsInRole("Admin")));

            if (m == null) return NotFound();

            var vi = await LayHoacTaoViAsync(m.MaNguoiDung ?? userId);
            ViewBag.PlanStatus = await _subscription.GetUserPlanStatusAsync(userId);
            var tinhMap = await _context.TinhThanhs.AsNoTracking()
                .ToDictionaryAsync(t => t.MaTinh, t => t.TenTinh ?? "");

            var targetCreated = m.NgayTao ?? DateTime.Now;
            var ncCandidates = await _context.NhuCauTimKiems
                .AsNoTracking()
                .Where(n => n.MaNguoiDung == m.MaNguoiDung && n.MaLoaiBds == m.MaLoaiBds &&
                            (n.MaPhuongXa == m.MaPhuongXa || (!n.MaPhuongXa.HasValue && !m.MaPhuongXa.HasValue)))
                .ToListAsync();
            var nc = ncCandidates
                .OrderBy(n => Math.Abs(((n.NgayTao ?? targetCreated) - targetCreated).TotalSeconds))
                .FirstOrDefault();

            decimal? minGia = nc?.NganSachMinVnd;
            decimal maxGia = m.GiaMongMuonVnd ?? nc?.NganSachMaxVnd ?? 0;
            var tieuChiDetail = new TieuChiBayGiaDetailDto();
            var moTaList = new List<string>();

            if (nc?.DienTichMin.HasValue == true)
            {
                tieuChiDetail.DienTichMin = nc.DienTichMin;
                moTaList.Add($"Diện tích ≥ {nc.DienTichMin:N0} m²");
            }
            if (nc != null && !string.IsNullOrEmpty(nc.TieuChiThem))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<TieuChiBayGiaDetailDto>(nc.TieuChiThem, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (parsed != null)
                    {
                        tieuChiDetail = parsed;
                        if (tieuChiDetail.DienTichMin.HasValue && !moTaList.Any(x => x.Contains("Diện tích")))
                            moTaList.Add($"Diện tích ≥ {tieuChiDetail.DienTichMin:N0} m²");
                        if (!string.IsNullOrEmpty(tieuChiDetail.Huong)) moTaList.Add($"Hướng: {tieuChiDetail.Huong}");
                        if (!string.IsNullOrEmpty(tieuChiDetail.PhapLy)) moTaList.Add($"Pháp lý: {tieuChiDetail.PhapLy}");
                        if (!string.IsNullOrEmpty(tieuChiDetail.LoaiDat)) moTaList.Add($"Loại đất: {tieuChiDetail.LoaiDat}");
                        if (tieuChiDetail.MatTienMinM.HasValue) moTaList.Add($"Mặt tiền ≥ {tieuChiDetail.MatTienMinM:N1} m");
                        if (tieuChiDetail.ChieuSauMinM.HasValue) moTaList.Add($"Chiều sâu ≥ {tieuChiDetail.ChieuSauMinM:N1} m");
                        if (!string.IsNullOrEmpty(tieuChiDetail.LoaiDuong)) moTaList.Add($"Loại đường: {tieuChiDetail.LoaiDuong}");
                        if (tieuChiDetail.DoRongDuongMinM.HasValue) moTaList.Add($"Đường rộng ≥ {tieuChiDetail.DoRongDuongMinM:N1} m");
                        if (!string.IsNullOrEmpty(tieuChiDetail.HinhDangDat)) moTaList.Add($"Hình dáng: {tieuChiDetail.HinhDangDat}");
                        if (tieuChiDetail.SoTangMin.HasValue) moTaList.Add($"Số tầng ≥ {tieuChiDetail.SoTangMin}");
                        if (tieuChiDetail.SoPhongNgu.HasValue) moTaList.Add($"Số phòng ngủ ≥ {tieuChiDetail.SoPhongNgu}");
                        if (tieuChiDetail.SoWcMin.HasValue) moTaList.Add($"Số WC ≥ {tieuChiDetail.SoWcMin}");
                        if (tieuChiDetail.NamXayDungMin.HasValue) moTaList.Add($"Năm XD từ {tieuChiDetail.NamXayDungMin}");
                        if (!string.IsNullOrEmpty(tieuChiDetail.TinhTrangNha)) moTaList.Add($"Tình trạng: {tieuChiDetail.TinhTrangNha}");
                        if (!string.IsNullOrEmpty(tieuChiDetail.NoiThat)) moTaList.Add($"Nội thất: {tieuChiDetail.NoiThat}");
                        if (!string.IsNullOrEmpty(tieuChiDetail.GhiChu)) moTaList.Add($"Ghi chú: {tieuChiDetail.GhiChu}");
                    }
                }
                catch { }
            }

            string loaiGiaoDich = m.LoaiGiaoDich ?? "BAN";
            var resolvedProvinceId = m.MaTinh
                ?? m.MaQuanHuyenNavigation?.MaTinh
                ?? m.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;

            var demand = new NhaTot.Web.Services.BayGiaDemandProfile(
                TransactionType: loaiGiaoDich,
                PropertyTypeId: m.MaLoaiBds ?? 0,
                PropertyTypeName: m.MaLoaiBdsNavigation?.TenLoaiBds,
                ProvinceId: resolvedProvinceId,
                DistrictId: m.MaQuanHuyen,
                WardId: m.MaPhuongXa,
                MinPrice: minGia,
                MaxPrice: maxGia > 0 ? maxGia : null,
                MinArea: tieuChiDetail.DienTichMin,
                Direction: tieuChiDetail.Huong,
                LegalStatus: tieuChiDetail.PhapLy,
                MinBedrooms: tieuChiDetail.SoPhongNgu,
                MinFrontageM: tieuChiDetail.MatTienMinM);

            var (tinDangList, fbList) = await _suggestions.FindRecommendedBySourceAsync(demand, maxPerSource: int.MaxValue);
            var noiseFbList = await _suggestions.FindCrawledNoiseForDemandAsync(demand, fbList.Select(x => x.Id).ToArray());
            var cooldownKey = string.Join(
                ":",
                resolvedProvinceId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*",
                m.MaPhuongXa?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*",
                m.MaLoaiBds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*",
                loaiGiaoDich.Trim().ToUpperInvariant());
            var hasActiveCrawlJob = await _context.CrawlJobs.AsNoTracking()
                .AnyAsync(j => (j.TargetId == m.MaMucTieu || j.CooldownKey == cooldownKey)
                    && (j.Status == "PENDING" || j.Status == "RUNNING"));

            var dto = new MucTieuTheoDoiChiTietDto
            {
                MaMucTieu = m.MaMucTieu,
                TenTinh = resolvedProvinceId.HasValue && tinhMap.TryGetValue(resolvedProvinceId.Value, out var tenT) ? tenT : null,
                TenQuanHuyen = m.MaQuanHuyenNavigation?.TenQuanHuyen,
                TenPhuongXa = m.MaPhuongXaNavigation?.TenPhuongXa,
                TenLoaiBds = m.MaLoaiBdsNavigation?.TenLoaiBds,
                LoaiGiaoDich = loaiGiaoDich,
                NganSachMinVnd = minGia,
                NganSachMaxVnd = maxGia,
                SoPhongNgu = tieuChiDetail.SoPhongNgu,
                PhiDaTruDiem = m.TienCocDiem,
                TrangThai = m.TrangThai ?? "DANG_THEO_DOI",
                EmailNotificationsEnabled = m.EmailNotificationsEnabled,
                HasActiveCrawlJob = hasActiveCrawlJob,
                NgayTao = m.NgayTao,
                NgayHetHan = m.NgayHetHan,
                DaHetHan = m.NgayHetHan.HasValue && DateTime.Now >= m.NgayHetHan.Value,
                TieuChiChiTiet = tieuChiDetail,
                DanhSachMoTaTieuChi = moTaList
            };

            const int pageSize = 9;
            var activeTab = string.Equals(tab, "mxh", StringComparison.OrdinalIgnoreCase) ? "mxh" : "tindang";
            var tongTinDang = tinDangList.Count;
            var tongTinMxh = fbList.Count;
            var tongTinNhieu = noiseFbList.Count;
            var tongTinMxhCoLink = fbList.Count(x => !string.IsNullOrWhiteSpace(x.UrlTinGoc));
            var baseFbPool = showNoise
                ? fbList.Concat(noiseFbList).OrderByDescending(x => x.NgayDang ?? DateTime.MinValue).ToList()
                : fbList;
            var filteredFb = chiCoLink
                ? baseFbPool.Where(x => !string.IsNullOrWhiteSpace(x.UrlTinGoc)).ToList()
                : baseFbPool;

            var tinDangPagination = new PaginationViewModel(tinPage, pageSize, tinDangList.Count)
            {
                PageParamName = "tinPage",
                ExtraQuery = new Dictionary<string, string>
                {
                    ["tab"] = "tindang",
                    ["showNoise"] = showNoise ? "true" : "false"
                }
            };
            var tinMxhPagination = new PaginationViewModel(mxhPage, pageSize, filteredFb.Count)
            {
                PageParamName = "mxhPage",
                ExtraQuery = new Dictionary<string, string>
                {
                    ["tab"] = "mxh",
                    ["chiCoLink"] = chiCoLink ? "true" : "false",
                    ["showNoise"] = showNoise ? "true" : "false"
                }
            };

            var pagedTinDang = tinDangList
                .Skip((tinDangPagination.CurrentPage - 1) * pageSize)
                .Take(pageSize)
                .ToList();
            var pagedFb = filteredFb
                .Skip((tinMxhPagination.CurrentPage - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return View(new BayGiaChiTietViewModel
            {
                MucTieu = dto,
                TinDangTuongDong = pagedTinDang,
                TinFacebookTuongDong = pagedFb,
                NguongTuongDongPhanTram = NhaTot.Web.Services.BayGiaRecommendationEngine.DefaultMinSimilarityPercent,
                SoDuViHienTai = vi.SoDuDiem ?? 0,
                ActiveTab = activeTab,
                ChiCoLink = chiCoLink,
                ShowNoise = showNoise,
                TongTinDang = tongTinDang,
                TongTinMxh = tongTinMxh,
                TongTinNhieu = tongTinNhieu,
                TongTinMxhCoLink = tongTinMxhCoLink,
                TinDangPagination = tinDangPagination,
                TinMxhPagination = tinMxhPagination
            });
        }

        // POST: /BayGia/TaoMucTieu
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TaoMucTieu([Bind(Prefix = "FormTao")] TaoMucTieuBayGiaViewModel model)
        {
            long userId = GetCurrentUserId();

            if (!ModelState.IsValid)
            {
                var errorList = ModelState
                    .Where(x => x.Value?.Errors.Count > 0)
                    .Select(x => $"{x.Key}: {string.Join(", ", x.Value!.Errors.Select(e => e.ErrorMessage))}")
                    .ToList();
                string errorDetail = string.Join("; ", errorList);

                TempData["ErrorMessage"] = $"Vui lòng kiểm tra lại thông tin: {errorDetail}";
                return RedirectToAction("Index");
            }

            if (userId <= 0) return Forbid();
            if (model.NganSachMinVnd < 0 || model.NganSachMinVnd > model.NganSachMaxVnd
                || model.LoaiGiaoDich is not ("BAN" or "CHO_THUE"))
            {
                TempData["ErrorMessage"] = "Khoảng giá hoặc loại giao dịch không hợp lệ.";
                return RedirectToAction(nameof(Index));
            }
            if (!await _context.LoaiBds.AnyAsync(x => x.MaLoaiBds == model.MaLoaiBds && x.TrangThai == true)
                || !await _context.TinhThanhs.AnyAsync(x => x.MaTinh == model.MaTinh && x.TrangThai == true)
                || (model.MaQuanHuyen.HasValue && !await _context.QuanHuyens.AnyAsync(x => x.MaQuanHuyen == model.MaQuanHuyen && x.MaTinh == model.MaTinh && x.TrangThai == true))
                || (model.MaPhuongXa.HasValue && !await _context.PhuongXas.AnyAsync(x => x.MaPhuongXa == model.MaPhuongXa && x.TrangThai == true
                    && x.MaQuanHuyenNavigation != null && x.MaQuanHuyenNavigation.MaTinh == model.MaTinh
                    && (!model.MaQuanHuyen.HasValue || x.MaQuanHuyen == model.MaQuanHuyen))))
            {
                TempData["ErrorMessage"] = "Vui lòng chọn loại BĐS và địa phương hợp lệ, cùng tỉnh/huyện.";
                return RedirectToAction(nameof(Index));
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            var plan = await _subscription.GetUserPlanStatusAsync(userId);
            if (plan.ActiveBayGiaCount >= plan.MaxActiveBayGia)
            {
                TempData["ErrorMessage"] = $"Gói {plan.PlanName} cho phép chạy song song tối đa {plan.MaxActiveBayGia} mục tiêu Bẫy giá (đang chạy {plan.ActiveBayGiaCount}). Nâng cấp gói Pro để chạy song song tối đa {NhaTot.Web.Services.SubscriptionService.ProMaxActiveBayGia} mục tiêu.";
                return RedirectToAction("Index", "GoiDichVu");
            }

            // 1. Kiểm tra số dư ví tài khoản
            var vi = await LayHoacTaoViAsync(userId);
            if ((vi.SoDuDiem ?? 0) < TIEN_COC_BAY_GIA)
            {
                TempData["ErrorMessage"] = $"Số dư ví của bạn không đủ ({vi.SoDuDiem ?? 0:N0} đ). Tiền cọc kích hoạt bẫy giá là {TIEN_COC_BAY_GIA:N0} đ. Vui lòng nạp thêm tiền vào ví!";
                return RedirectToAction("QuanLyVi", "NguoiDung");
            }

            // 2. Trừ điểm ví tài khoản & ghi lịch sử giao dịch (TRU_DIEM)
            vi.SoDuDiem -= TIEN_COC_BAY_GIA;
            vi.NgayCapNhat = DateTime.Now;

            var lichSuGd = new LichSuGiaoDich
            {
                MaVi = vi.MaVi,
                LoaiGiaoDich = "TRU_DIEM",
                SoDiem = TIEN_COC_BAY_GIA,
                SoDuSauGiaoDich = vi.SoDuDiem,
                MoTa = $"Tạm giữ tiền cọc kích hoạt Bẫy Giá mục tiêu theo dõi thị trường BĐS (-{TIEN_COC_BAY_GIA:N0} đ)",
                NgayTao = DateTime.Now
            };
            _context.LichSuGiaoDiches.Add(lichSuGd);

            // 3. Nếu chưa có MaQuanHuyen nhưng có MaPhuongXa, tự suy luận MaQuanHuyen
            int? maQuanHuyen = model.MaQuanHuyen;
            if (!maQuanHuyen.HasValue && model.MaPhuongXa.HasValue)
            {
                var px = await _context.PhuongXas.FindAsync(model.MaPhuongXa.Value);
                maQuanHuyen = px?.MaQuanHuyen;
            }

            // 4. Lưu mục tiêu vào bảng MucTieuTheoDoiGia
            var ngayTao = DateTime.Now;
            var mucTieu = new MucTieuTheoDoiGia
            {
                MaNguoiDung = userId,
                MaTinh = model.MaTinh,
                MaQuanHuyen = maQuanHuyen,
                MaPhuongXa = model.MaPhuongXa,
                MaLoaiBds = model.MaLoaiBds,
                LoaiGiaoDich = model.LoaiGiaoDich ?? "BAN",
                GiaMongMuonVnd = model.NganSachMaxVnd,
                TienCocDiem = TIEN_COC_BAY_GIA,
                EmailNotificationsEnabled = model.EmailNotificationsEnabled,
                TrangThai = "DANG_THEO_DOI",
                NgayTao = ngayTao,
                NgayHetHan = ngayTao.AddMonths(1) // Theo dõi trong 1 tháng
            };
            _context.MucTieuTheoDoiGias.Add(mucTieu);

            // 5. Gom toàn bộ tiêu chí người dùng nhập thành DTO để serialize vào JSON
            var validSourceSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "FACEBOOK", "NHATOT", "BATDONGSAN", "TIKTOK" };
            var cleanedSources = (model.SelectedSources ?? new List<string>())
                .Select(s => (s ?? string.Empty).Trim().ToUpperInvariant())
                .Where(s => validSourceSet.Contains(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var cleanedFbLines = (model.CustomFacebookUrls ?? string.Empty)
                .Split(['\r', '\n', ';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    && uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();

            var tieuChiObj = new TieuChiBayGiaDetailDto
            {
                DienTichMin = model.DienTichMin,
                Huong = model.Huong,
                PhapLy = model.PhapLy,
                LoaiDat = model.LoaiDat,
                MatTienMinM = model.MatTienMinM,
                ChieuSauMinM = model.ChieuSauMinM,
                LoaiDuong = model.LoaiDuong,
                DoRongDuongMinM = model.DoRongDuongMinM,
                HinhDangDat = model.HinhDangDat,
                SoTangMin = model.SoTangMin,
                SoPhongNgu = model.SoPhongNgu,
                SoWcMin = model.SoWcMin,
                NamXayDungMin = model.NamXayDungMin,
                TinhTrangNha = model.TinhTrangNha,
                NoiThat = model.NoiThat,
                GhiChu = model.GhiChuTieuChi,
                SelectedSources = cleanedSources.Count > 0 ? cleanedSources : null,
                CustomFacebookUrls = cleanedFbLines.Count > 0 ? string.Join("\n", cleanedFbLines) : null
            };

            var jsonTieuChi = JsonSerializer.Serialize(tieuChiObj);

            // Lưu đồng bộ chi tiết vào NhuCauTimKiem
            var nhuCau = new NhuCauTimKiem
            {
                MaNguoiDung = userId,
                MaLoaiBds = model.MaLoaiBds,
                MaPhuongXa = model.MaPhuongXa,
                LoaiGiaoDich = model.LoaiGiaoDich ?? "BAN",
                NganSachMinVnd = model.NganSachMinVnd,
                NganSachMaxVnd = model.NganSachMaxVnd,
                DienTichMin = model.DienTichMin,
                MucDich = "Theo dõi bẫy giá tự động",
                TieuChiThem = jsonTieuChi,
                NgayTao = ngayTao
            };
            _context.NhuCauTimKiems.Add(nhuCau);

            await _context.SaveChangesAsync();
            if (model.EmailNotificationsEnabled)
            {
                var account = await _context.NguoiDungs.FindAsync(userId);
                if (account != null) account.EmailNotificationsEnabled = true;
                await _context.SaveChangesAsync();
            }
            await transaction.CommitAsync();

            var evaluation = await _matching.EvaluateNewBuyerTargetAsync(mucTieu.MaMucTieu, HttpContext.RequestAborted);

            if (evaluation.CrawlQueued)
            {
                TempData["CrawlQueued"] = true;
            }
            TempData["SuccessMessage"] = $"Kích hoạt Bẫy Giá thành công! Đã tạm giữ cọc {TIEN_COC_BAY_GIA:N0} đ từ ví. Thời hạn theo dõi: 1 tháng. {evaluation.UserStatusMessage}";
            return RedirectToAction("Index", new { targetId = mucTieu.MaMucTieu });
        }

        // POST: /BayGia/ToggleEmail/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleEmail(long id, bool? enabled, bool? emailNotificationsEnabled)
        {
            long userId = GetCurrentUserId();
            if (userId <= 0) return Challenge();

            var target = await _context.MucTieuTheoDoiGias.FirstOrDefaultAsync(m => m.MaMucTieu == id);
            if (target == null) return NotFound();
            if (target.MaNguoiDung != userId) return StatusCode(Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden);

            bool next = enabled ?? emailNotificationsEnabled ?? !target.EmailNotificationsEnabled;
            target.EmailNotificationsEnabled = next;

            if (next)
            {
                var account = await _context.NguoiDungs.FindAsync(userId);
                if (account != null) account.EmailNotificationsEnabled = true;
            }

            await _context.SaveChangesAsync();
            if (next)
            {
                await _matching.EvaluateNewBuyerTargetAsync(id, HttpContext.RequestAborted);
            }
            TempData["SuccessMessage"] = next
                ? "Đã bật nhận email thông báo khi có tin phù hợp mới cho mục tiêu này."
                : "Đã tắt nhận email thông báo cho mục tiêu này.";
            return RedirectToAction(nameof(ChiTiet), new { id });
        }

        // POST: /BayGia/QuetNguonNgoai/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> QuetNguonNgoai(
            long id,
            [FromServices] NhaTot.Web.Services.Contracts.ICrawlJobQueueService crawlQueue,
            [FromServices] NhaTot.Web.Services.Contracts.IMultiSourcePlaywrightCrawler multiCrawler,
            string[]? selectedSources = null,
            string? customFacebookUrls = null,
            int? maxItems = null,
            CancellationToken ct = default)
        {
            long userId = GetCurrentUserId();
            if (userId <= 0) return Challenge();

            var target = await _context.MucTieuTheoDoiGias
                .AsNoTracking()
                .Include(m => m.MaLoaiBdsNavigation)
                .Include(m => m.MaQuanHuyenNavigation)
                    .ThenInclude(q => q!.MaTinhNavigation)
                .Include(m => m.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
                        .ThenInclude(q => q!.MaTinhNavigation)
                .FirstOrDefaultAsync(m => m.MaMucTieu == id, ct);

            if (target == null) return NotFound();
            if (target.MaNguoiDung != userId && !User.IsInRole("Admin"))
                return StatusCode(Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden);

            if (target.TrangThai is not ("DANG_THEO_DOI" or "ACTIVE"))
            {
                TempData["ErrorMessage"] = "Mục tiêu này không còn hoạt động.";
                return RedirectToAction(nameof(ChiTiet), new { id });
            }

            var provinceId = target.MaTinh
                ?? target.MaQuanHuyenNavigation?.MaTinh
                ?? target.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh;

            var cleanSources = (selectedSources ?? Array.Empty<string>())
                .Select(s => s.Trim().ToLowerInvariant())
                .Where(s => s is "nhatot" or "batdongsan" or "facebook" or "tiktok")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var parsedFbUrls = (customFacebookUrls ?? string.Empty)
                .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToArray();

            var isCustomScan = (cleanSources.Length > 0 && cleanSources.Length < 4)
                || parsedFbUrls.Length > 0
                || (maxItems.HasValue && maxItems.Value > 0);

            if (isCustomScan)
            {
                if (!User.IsInRole("Admin"))
                {
                    var quota = await _subscription.CheckRadarQuotaAsync(userId);
                    if (!quota.Allowed)
                    {
                        TempData["ErrorMessage"] = quota.BlockReason ?? "Bạn đã chạm trần lượt quét tháng này.";
                        return RedirectToAction(nameof(ChiTiet), new { id });
                    }
                }

                string? provinceName = target.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh
                    ?? target.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh;
                if (string.IsNullOrWhiteSpace(provinceName) && target.MaTinh.HasValue)
                {
                    provinceName = await _context.TinhThanhs.AsNoTracking()
                        .Where(t => t.MaTinh == target.MaTinh.Value)
                        .Select(t => t.TenTinh)
                        .FirstOrDefaultAsync(ct);
                }
                provinceName = (provinceName ?? "Nghệ An")
                    .Replace("Tỉnh ", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("Thành phố ", "", StringComparison.OrdinalIgnoreCase)
                    .Trim();

                var areaPart = target.MaPhuongXaNavigation?.TenPhuongXa
                    ?? target.MaQuanHuyenNavigation?.TenQuanHuyen
                    ?? provinceName;
                var typeName = target.MaLoaiBdsNavigation?.TenLoaiBds ?? "bất động sản";
                var txLabel = string.Equals(target.LoaiGiaoDich, "CHO_THUE", StringComparison.OrdinalIgnoreCase) ? "cho thuê" : "bán";
                var keyword = $"{txLabel} {typeName} {areaPart}".Trim();
                var sourcesToRun = cleanSources.Length > 0 ? cleanSources : ["facebook"];
                var itemsLimit = Math.Clamp(maxItems ?? 20, 10, 50);

                var report = await multiCrawler.RunAsync(new NhaTot.Web.Services.Contracts.MultiSourceCrawlRequest(
                    Keyword: keyword,
                    Province: provinceName,
                    TransactionType: string.IsNullOrWhiteSpace(target.LoaiGiaoDich) ? "BAN" : target.LoaiGiaoDich,
                    PropertyTypeId: target.MaLoaiBds,
                    Sources: sourcesToRun,
                    MaxItemsPerSource: itemsLimit,
                    AutoApproveClean: true,
                    CustomFacebookUrls: parsedFbUrls.Length > 0 ? parsedFbUrls : null), ct);

                _context.SaleRadarScanLogs.Add(new SaleRadarScanLog
                {
                    OwnerUserId = userId,
                    TriggerType = "BAYGIA_CUSTOM",
                    Status = "COMPLETED",
                    PostsScanned = report.TotalDiscovered,
                    CommentsDiscovered = 0,
                    LeadsInserted = report.TotalInserted,
                    DuplicateCount = report.Sources.Sum(s => s.Duplicate),
                    FilteredOutCount = report.TotalFilteredOut,
                    Summary = $"Bẫy Giá #{id}: {string.Join(", ", sourcesToRun)} — Mới {report.TotalInserted}, Lọc nhiễu {report.TotalFilteredOut}",
                    CreatedAtUtc = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(ct);
                await _matching.EvaluateNewBuyerTargetAsync(id, ct);

                var dupTotal = report.Sources.Sum(s => s.Duplicate);
                TempData["SuccessMessage"] =
                    $"Quét tùy chọn hoàn tất ({string.Join(", ", sourcesToRun)}): Phát hiện {report.TotalDiscovered} = Mới {report.TotalInserted} + Trùng {dupTotal} + Lọc nhiễu {report.TotalFilteredOut}. Tự duyệt: {report.TotalAutoApproved}, Khớp: {report.TotalMatched}.";
                return RedirectToAction(nameof(ChiTiet), new { id });
            }

            var res = await crawlQueue.EnqueueOnDemandAsync(
                provinceId,
                target.MaPhuongXa,
                target.MaLoaiBds,
                string.IsNullOrWhiteSpace(target.LoaiGiaoDich) ? "BAN" : target.LoaiGiaoDich,
                userId,
                target.MaMucTieu,
                ct);

            TempData["SuccessMessage"] = res.ReusedExisting
                ? "Khu vực và loại BĐS này đang được tự động quét (hoặc vừa quét xong trong 15 phút gần đây). Hệ thống sẽ tự động ghép và gửi email khi có tin mới."
                : "Đã đưa yêu cầu quét 4 nền tảng (NhaTot, Batdongsan, TikTok, Facebook) vào hàng đợi nền. Tin phù hợp sẽ tự động hiển thị tại đây và gửi email thông báo nếu bạn bật nhận email.";

            return RedirectToAction(nameof(ChiTiet), new { id });
        }

        // POST: /BayGia/HuyMucTieu/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> HuyMucTieu(long id)
        {
            long userId = GetCurrentUserId();
            if (userId <= 0) return Challenge();

            var target = await _context.MucTieuTheoDoiGias.FirstOrDefaultAsync(m => m.MaMucTieu == id);
            if (target == null) return NotFound();
            if (target.MaNguoiDung != userId) return StatusCode(Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden);

            target.TrangThai = "CLOSED";
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "Đã dừng theo dõi mục tiêu bẫy giá này.";

            return RedirectToAction("Index");
        }

        // --- HÀM THUẬT TOÁN TỰ ĐỘNG TÌM KIẾM VÀ GHÉP KẾT QUẢ KHỚP MỤC TIÊU ---
        private async Task<List<KetQuaKhopItemDto>> TimKiemKetQuaKhopAsync(
            int? maTinh, int? maQuanHuyen, int? maPhuongXa, int? maLoaiBds, string? loaiGiaoDich,
            decimal? minGia, decimal? maxGia, TieuChiBayGiaDetailDto tieuChi)
        {
            var ketQuaList = new List<KetQuaKhopItemDto>();
            var now = DateTime.Now;

            if (!maxGia.HasValue || maxGia.Value <= 0 || (minGia.HasValue && minGia.Value > maxGia.Value))
            {
                return ketQuaList;
            }

            // 1. Tìm trong TinDang trên hệ thống NhaTot (chỉ tin đang mở, còn hạn, ngân sách chặt)
            var tinDangQuery = _context.TinDangs
                .AsNoTracking()
                .AsSplitQuery()
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaLoaiBdsNavigation)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.MaPhuongXaNavigation)
                        .ThenInclude(p => p!.MaQuanHuyenNavigation)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietNhas)
                .Include(t => t.MaBdsNavigation)
                    .ThenInclude(b => b!.ChiTietDats)
                .Include(t => t.MaNguoiDangNavigation)
                .Where(t => t.TrangThai == "APPROVED"
                    && t.ClosedAtUtc == null
                    && (!t.NgayHetHan.HasValue || t.NgayHetHan > now));

            // Khớp Loại giao dịch (BAN hoặc CHO_THUE)
            if (!string.IsNullOrEmpty(loaiGiaoDich))
            {
                tinDangQuery = tinDangQuery.Where(t => t.LoaiGiaoDich == loaiGiaoDich);
            }

            // Khớp Loại BĐS theo nhóm tương đương (VD: Đất nền <-> Đất nền / Đất thổ cư)
            if (maLoaiBds.HasValue && maLoaiBds > 0)
            {
                var equivTypeIds = await _suggestions.ResolveEquivalentTypeIdsAsync(maLoaiBds);
                if (equivTypeIds.Length > 0)
                {
                    tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null);
                    tinDangQuery = NhaTot.Web.Services.BayGiaRecommendationEngine.WhereTypeIdIn(
                        tinDangQuery, t => t.MaBdsNavigation!.MaLoaiBds, equivTypeIds);
                }
            }

            // Khớp Khu vực (Phường / Quận / Tỉnh)
            if (maPhuongXa.HasValue && maPhuongXa > 0)
            {
                tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.MaPhuongXa == maPhuongXa);
            }
            else if (maQuanHuyen.HasValue && maQuanHuyen > 0)
            {
                tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyen == maQuanHuyen);
            }
            else if (maTinh.HasValue && maTinh > 0)
            {
                tinDangQuery = tinDangQuery.Where(t => t.MaBdsNavigation != null
                    && t.MaBdsNavigation.MaPhuongXaNavigation != null
                    && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation != null
                    && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinh == maTinh);
            }

            // Khớp Giá chặt: 0 < GiaRaoVND <= NganSachMaxVnd (và >= NganSachMinVnd nếu có)
            tinDangQuery = tinDangQuery.Where(t =>
                t.GiaRaoVnd.HasValue
                && t.GiaRaoVnd.Value > 0
                && t.GiaRaoVnd.Value <= maxGia.Value
                && (!minGia.HasValue || t.GiaRaoVnd.Value >= minGia.Value));

            var tinDangs = await tinDangQuery
                .OrderByDescending(t => t.NgayDang)
                .ToListAsync();

            foreach (var t in tinDangs)
            {
                var bds = t.MaBdsNavigation;
                var chiTietNha = bds?.ChiTietNhas?.FirstOrDefault();
                var chiTietDat = bds?.ChiTietDats?.FirstOrDefault();

                // Lọc theo Diện tích tối thiểu (nếu có yêu cầu)
                if (tieuChi.DienTichMin.HasValue && tieuChi.DienTichMin.Value > 0)
                {
                    decimal? dienTich = bds?.DienTichDat ?? bds?.DienTichSuDung;
                    if (!dienTich.HasValue || dienTich.Value < tieuChi.DienTichMin.Value)
                    {
                        continue;
                    }
                }

                // Lọc theo Hướng (nếu có yêu cầu)
                if (!string.IsNullOrEmpty(tieuChi.Huong) && !string.IsNullOrEmpty(bds?.Huong))
                {
                    if (!bds.Huong.Contains(tieuChi.Huong, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                // Lọc theo Tiêu chí Nhà ở (Số phòng ngủ, số tầng, số WC)
                if (tieuChi.SoPhongNgu.HasValue && tieuChi.SoPhongNgu.Value > 0)
                {
                    if (chiTietNha != null && chiTietNha.SoPhongNgu.HasValue && chiTietNha.SoPhongNgu.Value < tieuChi.SoPhongNgu.Value)
                    {
                        continue;
                    }
                }

                // Lọc theo Tiêu chí Đất (Mặt tiền tối thiểu)
                if (tieuChi.MatTienMinM.HasValue && tieuChi.MatTienMinM.Value > 0)
                {
                    if (chiTietDat != null && chiTietDat.MatTienM.HasValue && chiTietDat.MatTienM.Value < tieuChi.MatTienMinM.Value)
                    {
                        continue;
                    }
                }

                // Xử lý chuỗi giá hiển thị
                string giaHienThi;
                if (!t.GiaRaoVnd.HasValue || t.GiaRaoVnd.Value <= 0)
                {
                    giaHienThi = "Giá: Liên hệ";
                }
                else if (t.GiaRaoVnd.Value >= 1000000000m)
                {
                    giaHienThi = $"{t.GiaRaoVnd.Value / 1000000000m:0.##} tỷ";
                }
                else if (t.GiaRaoVnd.Value >= 1000000m)
                {
                    giaHienThi = $"{t.GiaRaoVnd.Value / 1000000m:0.##} triệu";
                }
                else
                {
                    giaHienThi = $"{t.GiaRaoVnd.Value:N0} đ";
                }

                string? hinhAnh = t.DanhSachAnhDatDai?.Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

                ketQuaList.Add(new KetQuaKhopItemDto
                {
                    NguonTin = "TinDang",
                    Id = t.MaTin,
                    LoaiGiaoDich = string.IsNullOrWhiteSpace(t.LoaiGiaoDich) ? "BAN" : t.LoaiGiaoDich,
                    TieuDe = t.TieuDe ?? "Bất động sản chính chủ",
                    GiaRaoVnd = t.GiaRaoVnd,
                    GiaHienThi = giaHienThi,
                    TenKhuVuc = bds?.MaPhuongXaNavigation?.TenPhuongXa ?? bds?.DiaChiMoTa,
                    TenLoaiBds = bds?.MaLoaiBdsNavigation?.TenLoaiBds,
                    DienTich = bds?.DienTichDat ?? bds?.DienTichSuDung,
                    Huong = bds?.Huong,
                    SoPhongNgu = chiTietNha?.SoPhongNgu,
                    MatTienM = chiTietDat?.MatTienM,
                    HinhAnh = hinhAnh,
                    SoDienThoai = t.MaNguoiDangNavigation?.SoDienThoai,
                    TenLienHe = t.MaNguoiDangNavigation?.HoTen ?? "Người bán NhaTot",
                    UrlTinGoc = $"/TinDang/ChiTiet/{t.MaTin}",
                    CoLinkMxh = false,
                    NgayDang = t.NgayDang
                });
            }

            return ketQuaList;
        }

        private async Task<ViTaiKhoan> LayHoacTaoViAsync(long userId)
        {
            var vi = await _context.ViTaiKhoans.FirstOrDefaultAsync(v => v.MaNguoiDung == userId);
            if (vi == null)
            {
                vi = new ViTaiKhoan
                {
                    MaNguoiDung = userId,
                    SoDuDiem = 0,
                    TrangThai = "ACTIVE",
                    NgayTao = DateTime.Now,
                    NgayCapNhat = DateTime.Now
                };
                _context.ViTaiKhoans.Add(vi);
                await _context.SaveChangesAsync();
            }
            return vi;
        }
    }
}
