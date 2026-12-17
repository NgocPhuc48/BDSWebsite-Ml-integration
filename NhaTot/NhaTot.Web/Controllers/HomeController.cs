using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services;

namespace NhaTot.Web.Controllers;

public class HomeController : Controller
{
    private readonly NhaTotDbContext _context;

    public HomeController(NhaTotDbContext context)
    {
        _context = context;
    }

    // GET: / (Trang chủ & Tìm kiếm)
    public async Task<IActionResult> Index([FromQuery] SearchFilterModel filter, int page = 1)
    {
        var allActiveTypes = await _context.LoaiBds.AsNoTracking().Where(l => l.TrangThai == true).ToListAsync();
        var canonicalTypes = BayGiaRecommendationEngine.SelectCanonicalPropertyTypes(
            allActiveTypes,
            l => l.MaLoaiBds,
            l => l.TenLoaiBds);

        int[] equivTypeIds = Array.Empty<int>();
        if (filter.MaLoaiBds.HasValue && filter.MaLoaiBds > 0)
        {
            equivTypeIds = BayGiaRecommendationEngine.ResolveEquivalentTypeIds(
                allActiveTypes,
                filter.MaLoaiBds,
                null,
                l => l.MaLoaiBds,
                l => l.TenLoaiBds);
            var matchedCanonical = canonicalTypes.FirstOrDefault(c => equivTypeIds.Contains(c.MaLoaiBds));
            if (matchedCanonical != null)
            {
                filter.MaLoaiBds = matchedCanonical.MaLoaiBds;
            }
        }

        var viewModel = new HomeViewModel
        {
            Filter = filter,
            DanhSachLoaiBds = canonicalTypes,
            DanhSachTinhThanh = await _context.TinhThanhs.AsNoTracking().Where(t => t.TrangThai == true).ToListAsync()
        };

        // Truy vấn gốc tin đã được duyệt (projection trực tiếp tránh Include thừa)
        var query = _context.TinDangs
            .AsNoTracking()
            .Where(t => t.TrangThai == "APPROVED" && t.ClosedAtUtc == null)
            .AsQueryable();

        // --- ÁP DỤNG CÁC BỘ LỌC ĐA TIÊU CHÍ ---
        if (!string.IsNullOrEmpty(filter.LoaiGiaoDich))
            query = query.Where(t => t.LoaiGiaoDich == filter.LoaiGiaoDich);

        if (equivTypeIds.Length > 0)
        {
            query = query.Where(t => t.MaBdsNavigation != null);
            query = BayGiaRecommendationEngine.WhereTypeIdIn(query, t => t.MaBdsNavigation!.MaLoaiBds, equivTypeIds);
        }

        if (filter.MaPhuongXa.HasValue && filter.MaPhuongXa > 0)
            query = query.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.MaPhuongXa == filter.MaPhuongXa);
        else if (filter.MaTinh.HasValue && filter.MaTinh > 0)
            query = query.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinh == filter.MaTinh);
        else if (filter.MaQuanHuyen.HasValue && filter.MaQuanHuyen > 0)
            query = query.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyen == filter.MaQuanHuyen);

        if (filter.GiaTu.HasValue) query = query.Where(t => t.GiaRaoVnd >= filter.GiaTu);
        if (filter.GiaDen.HasValue) query = query.Where(t => t.GiaRaoVnd <= filter.GiaDen);

        if (filter.DienTichTu.HasValue) query = query.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.DienTichDat >= filter.DienTichTu);
        if (filter.DienTichDen.HasValue) query = query.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.DienTichDat <= filter.DienTichDen);

        if (!string.IsNullOrEmpty(filter.Huong))
            query = query.Where(t => t.MaBdsNavigation != null && t.MaBdsNavigation.Huong == filter.Huong);

        if (!string.IsNullOrWhiteSpace(filter.TuKhoa))
        {
            string kw = filter.TuKhoa.Trim().ToLower();
            query = query.Where(t => t.TieuDe!.ToLower().Contains(kw) || (t.MoTa != null && t.MoTa.ToLower().Contains(kw)));
        }

        const int pageSize = 12;
        var totalItems = await query.CountAsync();
        page = PaginationViewModel.NormalizePage(page, pageSize, totalItems);
        ViewBag.Pagination = new PaginationViewModel(page, pageSize, totalItems);
        if (User.IsInRole("Admin"))
        {
            ViewBag.PendingCrawlCount = await _context.DuLieuThuThaps
                .AsNoTracking()
                .CountAsync(d => d.TrangThaiXuLy == "NEW" || d.TrangThaiXuLy == "EXTRACTED" || d.TrangThaiXuLy == "NEEDS_REVIEW");
        }

        // Lấy danh sách kết quả theo trang
        viewModel.TinMoiNhat = await query
            .OrderByDescending(t => t.NgayDang)
            .ThenByDescending(t => t.MaTin)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TinDangItemDto
            {
                MaTin = t.MaTin,
                TieuDe = t.TieuDe ?? "Không có tiêu đề",
                GiaRaoVnd = t.GiaRaoVnd,
                LoaiGiaoDich = t.LoaiGiaoDich ?? "BAN",
                TenLoaiBds = t.MaBdsNavigation!.MaLoaiBdsNavigation!.TenLoaiBds ?? "BĐS",
                DienTichDat = t.MaBdsNavigation.DienTichDat ?? t.MaBdsNavigation.DienTichSuDung,
                DiaChiHienThi = (t.MaBdsNavigation.MaPhuongXaNavigation != null)
                    ? $"{t.MaBdsNavigation.MaPhuongXaNavigation.TenPhuongXa}, {t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation!.TenQuanHuyen}"
                    : t.MaBdsNavigation.DiaChiMoTa ?? "",
                ViDo = t.MaBdsNavigation.ViDo,
                KinhDo = t.MaBdsNavigation.KinhDo,
                HinhAnh = t.DanhSachAnhDatDai,
                AnhDaiDien = t.DanhSachAnhDatDai,
                NgayDang = t.NgayDang
            }).ToListAsync();

        viewModel.TinNoiBat = viewModel.TinMoiNhat.Take(4).ToList();

        var savedTinIds = new HashSet<long>();
        var uidClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (User.Identity?.IsAuthenticated == true && long.TryParse(uidClaim, out var currentUserId) && currentUserId > 0)
        {
            var savedList = await _context.YeuThiches
                .AsNoTracking()
                .Where(y => y.MaNguoiDung == currentUserId && y.MaTin.HasValue)
                .Select(y => y.MaTin!.Value)
                .ToListAsync();
            savedTinIds = savedList.ToHashSet();
        }
        ViewBag.SavedTinIds = savedTinIds;

        return View(viewModel);
    }

    // --- AJAX APIs DÀNH CHO BẬC THANG ĐỊA CHÍNH ---
    [HttpGet]
    public async Task<IActionResult> GetQuanHuyen(int maTinh)
    {
        var list = await _context.QuanHuyens
            .Where(q => q.MaTinh == maTinh && q.TrangThai == true)
            .Select(q => new { q.MaQuanHuyen, q.TenQuanHuyen })
            .ToListAsync();
        return Json(list);
    }

    [HttpGet]
    public async Task<IActionResult> GetPhuongXa(int? maQuanHuyen, int? maTinh)
    {
        var query = _context.PhuongXas.Where(p => p.TrangThai == true);

        if (maTinh.HasValue && maTinh > 0)
        {
            query = query.Where(p => p.MaQuanHuyenNavigation != null && p.MaQuanHuyenNavigation.MaTinh == maTinh);
        }
        else if (maQuanHuyen.HasValue && maQuanHuyen > 0)
        {
            query = query.Where(p => p.MaQuanHuyen == maQuanHuyen);
        }

        var list = await query
            .OrderBy(p => p.TenPhuongXa)
            .Select(p => new { p.MaPhuongXa, p.TenPhuongXa })
            .ToListAsync();
        return Json(list);
    }

    // --- AJAX API BẢN ĐỒ GIS ---
    [HttpGet]
    public async Task<IActionResult> GetMapLocations(
        decimal? minLat, decimal? maxLat, decimal? minLng, decimal? maxLng,
        int? maLoaiBds, string? loaiGiaoDich, decimal? giaTu, decimal? giaDen,
        int? maTinh, int? maQuanHuyen, int? maPhuongXa, string? tuKhoa)
    {
        // 1. Lấy tất cả tin đã duyệt (APPROVED) cùng điều kiện với danh sách tin
        var query = _context.TinDangs
            .Include(t => t.MaBdsNavigation)
                .ThenInclude(b => b!.MaPhuongXaNavigation)
                    .ThenInclude(p => p!.MaQuanHuyenNavigation)
            .Where(t => t.TrangThai == "APPROVED" && t.ClosedAtUtc == null && t.MaBdsNavigation != null)
            .AsQueryable();

        if (!string.IsNullOrEmpty(loaiGiaoDich)) query = query.Where(t => t.LoaiGiaoDich == loaiGiaoDich);
        if (maLoaiBds.HasValue && maLoaiBds > 0)
        {
            var allActiveTypes = await _context.LoaiBds.AsNoTracking()
                .Where(l => l.TrangThai == true)
                .Select(l => new { l.MaLoaiBds, l.TenLoaiBds })
                .ToListAsync();
            var equivIds = BayGiaRecommendationEngine.ResolveEquivalentTypeIds(
                allActiveTypes,
                maLoaiBds,
                null,
                l => l.MaLoaiBds,
                l => l.TenLoaiBds);
            if (equivIds.Length > 0)
            {
                query = BayGiaRecommendationEngine.WhereTypeIdIn(query, t => t.MaBdsNavigation!.MaLoaiBds, equivIds);
            }
        }
        if (giaTu.HasValue) query = query.Where(t => t.GiaRaoVnd >= giaTu);
        if (giaDen.HasValue) query = query.Where(t => t.GiaRaoVnd <= giaDen);

        if (maPhuongXa.HasValue && maPhuongXa > 0)
        {
            query = query.Where(t => t.MaBdsNavigation!.MaPhuongXa == maPhuongXa);
        }
        else if (maTinh.HasValue && maTinh > 0)
        {
            query = query.Where(t => t.MaBdsNavigation!.MaPhuongXaNavigation != null &&
                                     t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation != null &&
                                     t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyenNavigation.MaTinh == maTinh);
        }
        else if (maQuanHuyen.HasValue && maQuanHuyen > 0)
        {
            query = query.Where(t => t.MaBdsNavigation!.MaPhuongXaNavigation != null && t.MaBdsNavigation.MaPhuongXaNavigation.MaQuanHuyen == maQuanHuyen);
        }

        if (!string.IsNullOrWhiteSpace(tuKhoa))
        {
            string kw = tuKhoa.Trim().ToLower();
            query = query.Where(t => t.TieuDe!.ToLower().Contains(kw) || (t.MoTa != null && t.MoTa.ToLower().Contains(kw)));
        }

        var tinList = await query
            .OrderByDescending(t => t.NgayDang)
            .ThenByDescending(t => t.MaTin)
            .Take(100)
            .ToListAsync();

        // 2. Tọa độ mặc định trung tâm (TP Vinh, Nghệ An)
        const decimal baseDefaultLat = 18.6738m;
        const decimal baseDefaultLng = 105.6925m;

        // Bảng tọa độ trung tâm tham chiếu cho các Huyện/Thị xã ở Nghệ An & Hà Tĩnh
        var quanHuyenCoords = new Dictionary<string, (decimal Lat, decimal Lng)>(StringComparer.OrdinalIgnoreCase)
        {
            { "Thành phố Vinh", (18.6738m, 105.6925m) },
            { "Vinh", (18.6738m, 105.6925m) },
            { "Cửa Lò", (18.8012m, 105.7130m) },
            { "Thái Hòa", (19.3241m, 105.4389m) },
            { "Hoàng Mai", (19.2483m, 105.7061m) },
            { "Nghi Lộc", (18.7833m, 105.5833m) },
            { "Diễn Châu", (18.9833m, 105.5833m) },
            { "Hưng Nguyên", (18.6833m, 105.6167m) },
            { "Nam Đàn", (18.7000m, 105.4667m) },
            { "Đô Lương", (18.8986m, 105.3114m) },
            { "Quỳnh Lưu", (19.1667m, 105.6333m) },
            { "Yên Thành", (19.0167m, 105.4500m) },
            { "Thanh Chương", (18.7667m, 105.2333m) },
            { "Nghĩa Đàn", (19.3500m, 105.4500m) },
            { "TP Hà Tĩnh", (18.3428m, 105.9057m) },
            { "Thành phố Hà Tĩnh", (18.3428m, 105.9057m) },
            { "Kỳ Anh", (18.0833m, 106.2833m) },
            { "Nghi Xuân", (18.6333m, 105.7667m) },
            { "Hồng Lĩnh", (18.5333m, 105.7000m) },
            { "Thạch Hà", (18.3500m, 105.8500m) },
            { "Cẩm Xuyên", (18.2500m, 106.0000m) },
            { "Can Lộc", (18.4500m, 105.7667m) },
            { "Đức Thọ", (18.5333m, 105.5833m) }
        };

        var pins = new List<MapLocationDto>();
        var clusterSlotCount = new Dictionary<string, int>(StringComparer.Ordinal);
        const double goldenAngleRad = 2.399963229728653; // ~137.508° — phân bổ đều xoắn ốc, không bao giờ trùng góc

        foreach (var t in tinList)
        {
            var bds = t.MaBdsNavigation;
            if (bds == null) continue;

            decimal viDo;
            decimal kinhDo;

            // Kiểm tra tọa độ có hợp lệ không (> 0 và nằm trong vùng Việt Nam)
            if (bds.ViDo.HasValue && bds.ViDo.Value > 8m && bds.ViDo.Value < 24m &&
                bds.KinhDo.HasValue && bds.KinhDo.Value > 100m && bds.KinhDo.Value < 112m)
            {
                viDo = bds.ViDo.Value;
                kinhDo = bds.KinhDo.Value;
            }
            else
            {
                // Tự động gán tọa độ theo Quận/Huyện hoặc địa chỉ mô tả nếu chưa có tọa độ chính xác
                string locationHint = string.Join(" ", new[]
                {
                    bds.DiaChiMoTa,
                    bds.MaPhuongXaNavigation?.TenPhuongXa,
                    bds.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.TenQuanHuyen
                }.Where(s => !string.IsNullOrWhiteSpace(s)));

                decimal centerLat = baseDefaultLat;
                decimal centerLng = baseDefaultLng;

                if (!string.IsNullOrEmpty(locationHint))
                {
                    foreach (var kvp in quanHuyenCoords)
                    {
                        if (locationHint.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            centerLat = kvp.Value.Lat;
                            centerLng = kvp.Value.Lng;
                            break;
                        }
                    }
                }

                // Phân bổ theo xoắn ốc góc vàng (Golden Angle) để 100% ghim tách rời, không bị xếp chồng lên nhau
                var bucketKey = $"{centerLat:F4},{centerLng:F4}";
                var slot = clusterSlotCount.TryGetValue(bucketKey, out var cur) ? cur : 0;
                clusterSlotCount[bucketKey] = slot + 1;

                double angle = slot * goldenAngleRad;
                double radius = 0.0028 * Math.Sqrt(slot + 1);

                viDo = Math.Round(centerLat + (decimal)(radius * Math.Cos(angle)), 6);
                kinhDo = Math.Round(centerLng + (decimal)(radius * Math.Sin(angle)), 6);
            }

            // Nếu người dùng đang pan/zoom bản đồ và truyền bounds, lọc theo bounds
            if (minLat.HasValue && maxLat.HasValue && minLng.HasValue && maxLng.HasValue)
            {
                if (viDo < minLat.Value || viDo > maxLat.Value || kinhDo < minLng.Value || kinhDo > maxLng.Value)
                {
                    continue;
                }
            }

            string diaChi = bds.DiaChiMoTa ?? "";
            if (string.IsNullOrWhiteSpace(diaChi) && bds.MaPhuongXaNavigation != null)
            {
                diaChi = $"{bds.MaPhuongXaNavigation.TenPhuongXa}, {bds.MaPhuongXaNavigation.MaQuanHuyenNavigation?.TenQuanHuyen}";
            }

            pins.Add(new MapLocationDto
            {
                MaTin = t.MaTin,
                TieuDe = t.TieuDe ?? "BĐS",
                GiaRaoVnd = t.GiaRaoVnd,
                DienTichDat = bds.DienTichDat,
                ViDo = viDo,
                KinhDo = kinhDo,
                DiaChi = diaChi
            });
        }

        return Json(pins);
    }

    [HttpPost]
    public async Task<IActionResult> ToggleYeuThich(long maTin)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(userIdClaim, out var userId))
        {
            return Json(new { success = false, message = "Vui lòng đăng nhập để lưu tin yêu thích!" });
        }

        var existing = await _context.YeuThiches
            .FirstOrDefaultAsync(y => y.MaTin == maTin && y.MaNguoiDung == userId);

        if (existing != null)
        {
            _context.YeuThiches.Remove(existing);
            await _context.SaveChangesAsync();
            return Json(new { success = true, isSaved = false, message = "Đã bỏ lưu tin khỏi danh sách yêu thích!" });
        }
        else
        {
            var yt = new YeuThich
            {
                MaTin = maTin,
                MaNguoiDung = userId,
                NgayLuu = DateTime.Now
            };
            _context.YeuThiches.Add(yt);
            await _context.SaveChangesAsync();
            return Json(new { success = true, isSaved = true, message = "Đã lưu tin vào danh sách yêu thích!" });
        }
    }
}