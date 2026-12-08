# Phân tích Hệ thống Quản lý Học sinh Tiểu học (QLHS)

## 1. Thông tin chung & Kiến trúc thực tế
- **Tên dự án**: QLHS (`d:\File\QLHS\QLHS\QLHS.csproj`)
- **Nền tảng**: .NET 8.0 (`net8.0`), ASP.NET Core MVC (Razor Views + Controllers + Areas).
- **ORM & CSDL**: Entity Framework Core 8.0 (`Microsoft.EntityFrameworkCore.SqlServer`) kết nối SQL Server (`QLHS`).
- **Thư viện tối ưu hóa lịch**: `Google.OrTools` phiên bản `9.15.6755` (sử dụng bộ giải lập trình ràng buộc **CP-SAT** `CpModel` / `CpSolver` trong `Services/TimetableSolverService.cs`). Không sử dụng thuật toán AI hay học máy.
- **Xác thực & Phân quyền**: Cookie Authentication (`CookieAuthenticationDefaults.AuthenticationScheme`, thời hạn 8 giờ, `LoginPath = "/Account/Login"`, `AccessDeniedPath = "/Account/AccessDenied"`), phân quyền theo `[Authorize(Roles = ...)]` qua `ClaimTypes.Role`.
- **Xử lý đồng thời**: `AppLockService` gọi stored procedure `sp_getapplock` (Exclusive lock theo transaction SQL Server) tại `LopHocController`, `TimetableSolverService`, `GiaoVien/DiemDanhController`, `GiaoVien/HomeController`.
- **Giao diện người dùng (UI)**: Bootstrap 5 + Bootstrap Icons 1.11.3 kết hợp bố cục sidebar/topbar tùy biến riêng cho từng nhóm người dùng (`Views/Shared/_Layout.cshtml`, `Areas/Admin/Views/Shared/_LayoutAdmin.cshtml`, `Areas/GiaoVien/Views/Shared/_LayoutGiaoVien.cshtml`, `Views/Shared/_LayoutPhuHuynh.cshtml`). Không sử dụng mẫu NiceAdmin hay Stocker.
- **Tổ chức mã nguồn theo Areas**:
  - Gốc (`/`): `AccountController`, `HomeController`, `PhuHuynhController`, `AdminController`, `GiaoVienController`.
  - `Areas/Admin/`: `HomeController`, `TaiKhoanController`, `NamHocController`, `KhoiLopController`, `MonHocController`, `LopHocController`, `HocSinhController`, `GiaoVienController`, `PhanCongController`, `ThoiKhoaBieuController`, `ChuyenCanController`.
  - `Areas/GiaoVien/`: `HomeController`, `ThoiKhoaBieuController`, `PhanCongController`, `LopChuNhiemController`, `DiemDanhController`, `DanhGiaMonHocController`.

## 2. Tác nhân hệ thống (Nhất quán Chương 1 – 2 – 3)
1. **Quản trị viên (`vai_tro = "admin"`)**:
   - Quản lý tài khoản và phân quyền (`Admin/TaiKhoan`).
   - Quản lý năm học, học kỳ và khởi tạo khung tiết (`Admin/NamHoc`).
   - Quản lý khối lớp 1–5 (`Admin/KhoiLop`), danh mục môn học theo Thông tư 27 (`Admin/MonHoc`).
   - Quản lý lớp học, phân công GVCN (`Admin/LopHoc`), hồ sơ học sinh và xóa mềm (`Admin/HocSinh`), hồ sơ giáo viên kèm tạo/đặt lại tài khoản & chuyên môn (`Admin/GiaoVien`).
   - Quản lý phân công giảng dạy (`Admin/PhanCong`), lập cấu hình đợt xếp, chốt đầu vào, chạy bộ giải CP-SAT, tinh chỉnh nháp, gửi xác nhận giáo viên, duyệt và công bố thời khóa biểu (`Admin/ThoiKhoaBieu`).
   - Giám sát, thống kê chuyên cần theo ngày/khoảng thời gian và xuất báo cáo CSV (`Admin/ChuyenCan`). (Không trực tiếp điểm danh thay GVCN).
2. **Giáo viên (`vai_tro = "giao_vien"`)**:
   - Bao gồm hai vai trò nghiệp vụ thực tế: **Giáo viên chủ nhiệm (GVCN)** và **Giáo viên bộ môn**.
   - Xem tổng quan lớp chủ nhiệm, lớp giảng dạy, phân công giảng dạy (`GiaoVien/Home`, `GiaoVien/LopChuNhiem`, `GiaoVien/PhanCong`).
   - Xem bản TKB nháp được gửi lấy ý kiến và phản hồi (`DA_XAC_NHAN` / `CAN_DIEU_CHINH`), xem TKB giảng dạy chính thức (`GiaoVien/ThoiKhoaBieu`).
   - **Điểm danh chuyên cần đầu buổi** (`GiaoVien/DiemDanh`, `GiaoVien/Home/DiemDanhHocSinh`): chỉ GVCN của lớp mới được quyền cập nhật, điểm danh cả lớp hoặc hủy bản ghi; GV bộ môn xem được danh sách lớp mình dạy.
   - Đánh giá môn học (`GiaoVien/DanhGiaMonHoc` — thuộc phạm vi Sprint 5, ngoài phạm vi chi tiết báo cáo hiện tại).
3. **Phụ huynh (`vai_tro = "phu_huynh"`)**:
   - Học sinh tiểu học không có tài khoản đăng nhập riêng; phụ huynh là tác nhân đại diện theo dõi con em qua liên kết `phu_huynh_hoc_sinh`.
   - Xem hồ sơ con, giáo viên chủ nhiệm (`PhuHuynh/Index`).
   - Tra cứu thời khóa biểu chính thức (`DA_CONG_BO`) của lớp con đang theo học (`PhuHuynh/ThoiKhoaBieu`).
   - Theo dõi chuyên cần theo tháng/năm và gửi đơn xin nghỉ học cho ngày hiện tại hoặc tương lai (`PhuHuynh/DiemDanh`, `PhuHuynh/XinNghiHoc`).
   - Xem bảng điểm môn học và năng lực/phẩm chất (`PhuHuynh/BangDiem`, `PhuHuynh/NangLucPhamChat` — thuộc phạm vi Sprint 5–6).

## 3. Ánh xạ chức năng & CSDL theo Sprint
- **Sprint 1 – Đăng nhập, phân quyền, quản lý năm học, học kỳ, khối lớp, môn học** (28/10/2026 – 03/11/2026):
  - Mã nguồn: `Controllers/AccountController.cs`, `Areas/Admin/Controllers/TaiKhoanController.cs`, `NamHocController.cs`, `KhoiLopController.cs`, `MonHocController.cs`.
  - Bảng CSDL: `tai_khoan`, `nam_hoc`, `hoc_ky`, `khoi_lop`, `mon_hoc`, `cau_hinh_mon_khoi`.
  - Điểm nghiệp vụ đặc thù:
    - `AccountController.Login` kiểm tra `TenDangNhap` + `MatKhauHash`, chặn tài khoản `bi_khoa` hoặc `0`, cấp Claims (`NameIdentifier`, `Name`, `Role`, `FullName`) qua Cookie 8 giờ và điều hướng theo vai trò.
    - `TaiKhoanController` chặn tự xóa tài khoản đang đăng nhập và chặn xóa nếu đã liên kết `GiaoVien`, `PhuHuynh`, `BanTkb` hoặc `PhanCongGiangDay`.
    - `NamHocController`: khi thêm/sửa `NamHoc`, phương thức `EnsureHocKyAndKhungTietAsync` trong Transaction tự động khởi tạo bản ghi `hoc_ky` (nếu chưa có) và 35 `khung_tiet_hoc` chuẩn (Thứ 2–6; Sáng 4 tiết 07:30–10:35; Chiều 3 tiết 14:00–16:10).
    - `KhoiLopController`: giới hạn `SoKhoi` từ 1 đến 5, chặn trùng và chặn xóa nếu đã có `LopHoc` hoặc `CauHinhMonKhoi`.
    - `MonHocController`: kiểm tra `HinhThucDanhGia` chỉ nhận `diem_nhan_xet` hoặc `chi_nhan_xet` (theo Thông tư 27), chặn xóa nếu có `CauHinhMonKhoi`, `PhanCongGiangDay`, `DanhGiaMonHoc`, `ThoiKhoaBieu`.
- **Sprint 2 – Quản lý lớp học, học sinh, giáo viên** (04/11/2026 – 13/11/2026):
  - Mã nguồn: `Areas/Admin/Controllers/LopHocController.cs`, `HocSinhController.cs`, `GiaoVienController.cs`.
  - Bảng CSDL: `lop_hoc`, `hoc_sinh`, `giao_vien`, `giao_vien_mon_hoc`, `phu_huynh`, `phu_huynh_hoc_sinh`.
  - Điểm nghiệp vụ đặc thù:
    - `LopHocController`: dùng `AppLockService` (`LopHoc_{NamHocId}_{TenLop}`) trong Transaction để chống tạo/sửa trùng tên lớp trong cùng năm học; gán GVCN (`GiaoVienChuNhiemId`); chặn xóa nếu còn học sinh chưa xóa mềm, có TKB, phân công, điểm danh hoặc đánh giá.
    - `HocSinhController`: lọc theo năm học, khối, lớp, trạng thái học, tìm kiếm theo mã/tên; chuẩn hóa `MaHocSinh` viết hoa, kiểm tra trùng trong tập chưa xóa mềm; xóa mềm bằng `NgayXoaMem = DateTime.Now` thay vì xóa vật lý.
    - `GiaoVienController`: tạo mới giao viên trong Transaction tự động tạo kèm `TaiKhoan` (`vai_tro = "giao_vien"`, mật khẩu mặc định `"123456"`, `trang_thai = "hoat_dong"`) và đồng bộ danh sách môn chuyên môn vào `giao_vien_mon_hoc`; hỗ trợ đặt lại mật khẩu (`ResetPassword` -> `"123456"`).
- **Sprint 3 – Quản lý thời khóa biểu** (14/11/2026 – 20/11/2026):
  - Mã nguồn: `Areas/Admin/Controllers/PhanCongController.cs`, `Areas/Admin/Controllers/ThoiKhoaBieuController.cs`, `Services/ITimetableSolverService.cs`, `Services/TimetableSolverService.cs`, `Areas/GiaoVien/Controllers/PhanCongController.cs`, `Areas/GiaoVien/Controllers/ThoiKhoaBieuController.cs`, `Controllers/PhuHuynhController.cs` (`ThoiKhoaBieu`).
  - Bảng CSDL: `phan_cong_giang_day`, `khung_tiet_hoc`, `gio_ban_giao_vien`, `ban_tkb`, `ban_tkb_xac_nhan_gv`, `thoi_khoa_bieu`.
  - Quy trình & Thuật toán CP-SAT:
    1. Phân công giảng dạy (`PhanCongController`): mỗi cặp `(HocKyId, LopHocId, MonHocId)` tối đa 1 phân công, `so_tiet_tuan` trong khoảng 1..15, tự gợi ý `so_tiet` từ `CauHinhMonKhoi` và GVCN.
    2. Tạo `BanTkb` (`NHAP_DAU_VAO`), cấu hình `CauHinhDotXepModel` (`dieu_kien_json`), kiểm tra điều kiện trước khi chốt (`ValidatePreConditionsAsync`), chốt đầu vào tạo bản chụp bất biến `DauVaoTkbSnapshot` (`dau_vao_da_chot_json`, chuyển `DA_XAC_NHAN`).
    3. Bộ giải `SolveBanTkbAsync` dùng biến Boolean `x[(pcId, slotId)]` với 10 nhóm ràng buộc cứng (khóa Chào cờ T2T1 & Sinh hoạt lớp T6 tiết cuối; đủ `SoTietTuan`; không trùng lớp/trùng giờ thực; không trùng GV/trùng giờ thực & GVCN không dạy lớp khác giờ Sinh hoạt; giờ bận bắt buộc; tránh trùng lịch đã công bố của lớp ngoài nhóm; ô cấm nghỉ của lớp; min/max tiết/ngày & ngày bắt buộc học; max tiết/ngày & ngày nghỉ cố định của GV; tiết khóa thủ công `LockedSlots`) và hàm mục tiêu giảm thiểu điểm phạt mềm (`10` điểm cho giờ bận nguyện vọng, `5` điểm cho ô lớp muốn tránh).
    4. Phân biệt kết quả: `Optimal`/`Feasible` -> lưu `LICH_NHAP`; `Infeasible` -> `XEP_THAT_BAI` (vô nghiệm); hết thời gian `maxTimeInSeconds` (mặc định 30s) -> `XEP_THAT_BAI` (chưa tìm được nghiệm trong giới hạn thời gian).
    5. Tinh chỉnh nháp (`UpdateDraftSlotAsync` kiểm tra xung đột 2 chiều khi đổi chỗ & cấm kéo Chào cờ/Sinh hoạt; `ReSolveRemainingDraftAsync` khóa tiết đã xếp và giải lại phần còn lại), gửi GV xác nhận (`GuiGvXacNhan` -> `CHO_GV_XAC_NHAN`), BGH duyệt (`DuyetBanTkb` -> `DA_DUYET`, chặn nếu còn GV `CAN_DIEU_CHINH` hoặc thiếu tiết), và công bố (`CongBoBanTkbAsync` -> `DA_CONG_BO`, tự động cắt `DenNgay` hoặc `NGUNG_AP_DUNG` với bản cũ cùng phạm vi).
- **Sprint 4 – Quản lý chuyên cần** (21/11/2026 – 24/11/2026):
  - Mã nguồn: `Areas/GiaoVien/Controllers/DiemDanhController.cs`, `Areas/GiaoVien/Controllers/HomeController.cs` (`DiemDanhHocSinh`), `Areas/Admin/Controllers/ChuyenCanController.cs`, `Controllers/PhuHuynhController.cs` (`DiemDanh`, `XinNghiHoc`).
  - Bảng CSDL: `diem_danh`.
  - Nghiệp vụ thực tế:
    - Đơn vị điểm danh theo **ngày** (`ngay_diem_danh`).
    - 3 trạng thái chuẩn hóa: `co_mat`, `nghi_co_phep`, `nghi_khong_phep` (hàm `NormalizeStatus` tương thích ngược `co_phep` / `khong_phep`).
    - Chỉ GVCN của lớp mới được điểm danh từng học sinh (`CapNhat`), điểm danh cả lớp (`DiemDanhCaLop`), hoặc hủy bản ghi (`XoaBanGhi`); chặn điểm danh ngày tương lai (`ngayDiemDanh > today`); dùng `AppLockService` chống trùng ghi nhận đồng thời.
    - Cảnh báo chuyên cần tại bảng thống kê GV & Admin: `SoBuoiKhongPhep >= 2 || (SoBuoiCoPhep + SoBuoiKhongPhep) >= 4`.
    - Quản trị viên (`Admin/ChuyenCan`): chỉ giám sát (không điểm danh thay GVCN), gồm 3 tab (`theo-ngay`, `thong-ke`, `lich-su`) và xuất file CSV (`ExportCsv` UTF-8 BOM). Đây là thống kê chuyên cần thuộc Sprint 4, tách biệt với phân hệ Thống kê tổng hợp toàn trường ngoài Sprint 4.
    - Phụ huynh (`PhuHuynh/DiemDanh`, `XinNghiHoc`): xem lịch sử chuyên cần theo tháng/năm và gửi đơn xin nghỉ cho ngày hiện tại/tương lai (`ngayNghi >= today`), tự động tạo/cập nhật bản ghi `diem_danh` với `trang_thai = "nghi_co_phep"` và `giao_vien_chot_id = null` (chặn nếu đã được điểm danh `co_mat`).

## 4. Các nội dung chưa có giao diện quản trị hoặc ngoài phạm vi
- Bảng `cau_hinh_mon_khoi` đã có trong CSDL và được bộ giải/hiển thị sử dụng nhưng chưa có Controller CRUD riêng trong `Areas/Admin`.
- Bảng `phu_huynh` và `phu_huynh_hoc_sinh` đã có trong CSDL và được `PhuHuynhController` sử dụng nhưng chưa có Controller CRUD riêng trong `Areas/Admin`.
- Chưa có Controller CRUD riêng cho `hoc_ky`, `khung_tiet_hoc` (được khởi tạo tự động trong `NamHocController`), và `gio_ban_giao_vien` (được đọc bởi `ThoiKhoaBieuController` và `TimetableSolverService`).
- Chưa có thư mục Unit Test / Integration Test trong solution; ảnh chụp sản phẩm thực tế, ảnh Trello và ảnh giao diện ứng dụng tham khảo chưa có sẵn trong `d:\File\QLHS\BaoCao`.
