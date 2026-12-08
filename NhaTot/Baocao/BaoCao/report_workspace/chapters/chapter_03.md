# CHƯƠNG 3. XÂY DỰNG HỆ THỐNG QUẢN LÝ HỌC SINH TIỂU HỌC

Chương 3 trình bày quá trình hiện thực hóa các thiết kế ở Chương 2 thành sản phẩm phần mềm hoàn chỉnh đến hết **Sprint 4**. Nội dung chương bao gồm: giới thiệu môi trường phát triển, công nghệ và giao diện thực tế được lựa chọn; cách thức tổ chức quản lý tiến độ dự án theo Sprint; phần cài đặt mã nguồn C# trọng tâm, ảnh chụp giao diện sản phẩm thực tế và bảng kịch bản kiểm thử cho từng phân hệ từ Sprint 1 đến Sprint 4.

## 3.1. Môi trường phát triển

### 3.1.1. Công nghệ và công cụ

Trong quá trình xây dựng hệ thống quản lý học sinh tiểu học, nhóm chúng em sử dụng các công nghệ và công cụ sau:

- **Ngôn ngữ C# và nền tảng ASP.NET Core 8.0 MVC**: Dùng để xây dựng ứng dụng web theo kiến trúc Model – View – Controller kết hợp phân tách vùng nghiệp vụ (`Areas`) cho Quản trị viên và Giáo viên.
- **Entity Framework Core 8.0**: Làm tầng ánh xạ đối tượng – quan hệ (`QlhsContext`) phục vụ truy vấn và cập nhật dữ liệu an toàn qua giao dịch.
- **Microsoft SQL Server**: Hệ quản trị cơ sở dữ liệu lưu trữ toàn bộ 21 bảng dữ liệu và cung cấp cơ chế khóa ứng dụng `sp_getapplock` chống xung đột đồng thời.
- **Google OR-Tools (CP-SAT, phiên bản 9.15.6755)**: Thư viện tối ưu hóa tổ hợp và lập trình ràng buộc dùng để giải bài toán xếp thời khóa biểu tự động.
- **Bootstrap 5 và Bootstrap Icons**: Thư viện giao diện đáp ứng (responsive) hỗ trợ dựng bố cục bảng biểu, hộp thoại nhập liệu (Modal) và biểu tượng trực quan.
- **Visual Studio / Visual Studio Code**: Trình biên soạn mã nguồn, gỡ lỗi và biên dịch dự án .NET 8.0.
- **Git và GitHub**: Công cụ quản lý phiên bản và đồng bộ mã nguồn giữa các thành viên.
- **Trello và Figma**: Công cụ lập kế hoạch, theo dõi tiến độ từng Sprint và phác thảo ý tưởng giao diện.

### 3.1.2. Lựa chọn giao diện cho bài toán

Thay vì sử dụng nguyên mẫu giao diện mẫu có sẵn bên ngoài, mã nguồn thực tế của hệ thống sử dụng khung giao diện **Bootstrap 5** kết hợp **Bootstrap Icons** được nhóm tùy biến thành hệ thống bố cục thống nhất gồm thanh đầu trang (`topbar`), thanh thực đơn bên trái (`sidebar-wrapper`) có thể thu gọn và vùng nội dung chính (`content-wrapper`). Hệ thống tách biệt ba không gian giao diện phù hợp với từng nhóm người dùng: giao diện quản trị (`_LayoutAdmin.cshtml`, tông xanh đậm – đỏ), giao diện nghiệp vụ giáo viên (`_LayoutGiaoVien.cshtml`, tông xanh lá) và cổng phụ huynh (`_LayoutPhuHuynh.cshtml`, tông xanh dương). **Hình 3.1** và **Hình 3.2** minh họa giao diện tổng quan thực tế của phân hệ Quản trị viên và Cổng thông tin chung.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_admin_dashboard.png | Hình 3.1. Giao diện tổng quan phân hệ Quản trị viên]

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_home_portal.png | Hình 3.2. Giao diện cổng thông tin chung hệ thống QLHS]

## 3.2. Quản lý dự án trên Trello

Trong suốt quá trình thực hiện đề tài, nhóm sử dụng **Trello** để tổ chức bảng công việc theo mô hình phát triển lặp theo từng Sprint. Bảng dự án gồm cột danh sách công việc chung (Product Backlog) và các danh sách tương ứng với từng Sprint từ Sprint 1 đến Sprint 6, trong đó mỗi thẻ công việc mô tả rõ tên nhiệm vụ, thành viên phụ trách, thời hạn hoàn thành và nhãn trạng thái tiến độ (cần làm, đang thực hiện, đã hoàn thành).

> **[Ghi chú bổ sung thủ công]**: Hiện chưa có tệp ảnh chụp bảng Trello thực tế của nhóm trong thư mục tài liệu báo cáo; nhóm cần tự chèn ảnh chụp màn hình bảng Trello thực tế tại vị trí này trước khi nộp quyển đồ án.

## 3.3. Xây dựng chức năng Sprint 1 – Đăng nhập, phân quyền, quản lý năm học, học kỳ, khối lớp, môn học

### 3.3.1. Xây dựng sản phẩm

#### 3.3.1.1. Xây dựng chức năng đăng nhập và phân quyền

Chức năng xác thực được cài đặt tại `AccountController` (`Controllers/AccountController.cs`) kết hợp cấu hình `CookieAuthenticationDefaults` trong `Program.cs`. Khi người dùng gửi biểu mẫu đăng nhập, phương thức `Login` kiểm tra tính hợp lệ dữ liệu, đối chiếu tài khoản trong `TaiKhoans`, chặn tài khoản có trạng thái `"bi_khoa"` hoặc `"0"`, bổ sung `FullName` từ bảng `GiaoViens`/`PhuHuynhs` vào danh sách `Claims` và điều hướng về đúng Area theo `VaiTro`. Đồng thời `TaiKhoanController` (`Areas/Admin/Controllers/TaiKhoanController.cs`) bảo vệ dữ liệu khi xóa bằng cách chặn tự xóa tài khoản đang đăng nhập và kiểm tra năm ràng buộc liên kết.

```csharp
// Trích Controllers/AccountController.cs - Xác thực và cấp Cookie theo vai trò
var taiKhoan = await _context.TaiKhoans
    .FirstOrDefaultAsync(u => u.TenDangNhap == model.TenDangNhap && u.MatKhauHash == model.MatKhau);
if (taiKhoan == null)
{
    ModelState.AddModelError("", "Tên đăng nhập hoặc mật khẩu không chính xác.");
    return View(model);
}
if (taiKhoan.TrangThai == "bi_khoa" || taiKhoan.TrangThai == "0")
{
    ModelState.AddModelError("", "Tài khoản của bạn đã bị khóa. Vui lòng liên hệ Admin.");
    return View(model);
}
var claims = new List<Claim>
{
    new Claim(ClaimTypes.NameIdentifier, taiKhoan.Id.ToString()),
    new Claim(ClaimTypes.Name, taiKhoan.TenDangNhap),
    new Claim(ClaimTypes.Role, taiKhoan.VaiTro ?? "phu_huynh")
};
await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
    new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)), authProperties);
return taiKhoan.VaiTro switch
{
    "admin" => RedirectToAction("Index", "Home", new { area = "Admin" }),
    "giao_vien" => RedirectToAction("Index", "Home", new { area = "GiaoVien" }),
    _ => RedirectToAction("Index", "PhuHuynh")
};
```

#### 3.3.1.2. Xây dựng chức năng quản lý năm học

Chức năng quản lý năm học được cài đặt trong `NamHocController` (`Areas/Admin/Controllers/NamHocController.cs`). Điểm nổi bật là khi thêm mới hoặc cập nhật năm học trong `Transaction`, hệ thống kiểm tra trùng lặp cặp `(TenNamHoc, HocKyHienTai)` rồi gọi phương thức `EnsureHocKyAndKhungTietAsync` để tự động khởi tạo bản ghi `HocKy` và 35 `KhungTietHoc` chuẩn phục vụ xếp thời khóa biểu ở Sprint 3.

```csharp
// Trích Areas/Admin/Controllers/NamHocController.cs - Thêm năm học và sinh học kỳ, khung tiết
bool exists = await _context.NamHocs.AnyAsync(n =>
    n.TenNamHoc != null && n.TenNamHoc.ToLower() == TenNamHoc.ToLower() && n.HocKyHienTai == HocKyHienTai);
if (exists)
    return Json(new { success = false, message = $"Năm học '{TenNamHoc}' - Học kỳ {HocKyHienTai} đã tồn tại trong hệ thống!" });

using var trans = await _context.Database.BeginTransactionAsync();
var namHoc = new NamHoc { TenNamHoc = TenNamHoc, HocKyHienTai = HocKyHienTai, DangMoKhoa = DangMoKhoa };
_context.NamHocs.Add(namHoc);
await _context.SaveChangesAsync();
await EnsureHocKyAndKhungTietAsync(namHoc);
await trans.CommitAsync();
```

#### 3.3.1.3. Xây dựng chức năng quản lý học kỳ

Chức năng quản lý học kỳ sử dụng chung phương thức `EnsureHocKyAndKhungTietAsync` trong `NamHocController`. Hệ thống trích xuất năm bắt đầu từ `TenNamHoc` bằng biểu thức chính quy, tự động gán khoảng ngày `05/09 – 15/01` cho Học kỳ 1 và `16/01 – 31/05` cho Học kỳ 2, đồng thời tạo đủ 35 khung tiết từ Thứ Hai đến Thứ Sáu (buổi sáng 4 tiết từ 07:30 đến 10:35, buổi chiều 3 tiết từ 14:00 đến 16:10). Khi xóa năm học, nếu học kỳ chưa phát sinh thời khóa biểu, phân công hoặc cấu hình môn khối, hệ thống dọn sạch khung tiết và học kỳ rỗng trước khi xóa.

#### 3.3.1.4. Xây dựng chức năng quản lý khối lớp

Chức năng quản lý khối lớp được cài đặt tại `KhoiLopController` (`Areas/Admin/Controllers/KhoiLopController.cs`). Phương thức `Create` và `Edit` áp dụng hai điều kiện kiểm tra: miền giá trị hợp lệ của bậc tiểu học (`SoKhoi` từ `1` đến `5`) và kiểm tra không trùng lặp số khối. Phương thức `Delete` chặn xóa nếu khối lớp đã có lớp học (`LopHocs`) hoặc cấu hình môn khối (`CauHinhMonKhois`).

```csharp
// Trích Areas/Admin/Controllers/KhoiLopController.cs - Kiểm tra miền giá trị và trùng khối
if (SoKhoi < 1 || SoKhoi > 5)
    return Json(new { success = false, message = "Khối lớp tiểu học chỉ chấp nhận giá trị từ Khối 1 đến Khối 5!" });

bool exists = await _context.KhoiLops.AnyAsync(k => k.SoKhoi == SoKhoi);
if (exists)
    return Json(new { success = false, message = $"Khối {SoKhoi} đã tồn tại trong hệ thống!" });
```

#### 3.3.1.5. Xây dựng chức năng quản lý môn học

Chức năng quản lý môn học được cài đặt tại `MonHocController` (`Areas/Admin/Controllers/MonHocController.cs`). Hệ thống kiểm tra tên môn không rỗng, không trùng tên (không phân biệt hoa thường), xác thực `HinhThucDanhGia` chỉ nhận `"diem_nhan_xet"` hoặc `"chi_nhan_xet"` theo Thông tư 27, và chặn xóa nếu môn học đã được tham chiếu trong `CauHinhMonKhois`, `PhanCongGiangDays`, `DanhGiaMonHocs` hoặc `ThoiKhoaBieus`.

```csharp
// Trích Areas/Admin/Controllers/MonHocController.cs - Kiểm tra hình thức đánh giá và ràng buộc xóa
if (HinhThucDanhGia != "diem_nhan_xet" && HinhThucDanhGia != "chi_nhan_xet")
    return Json(new { success = false, message = "Hình thức đánh giá không hợp lệ!" });

if (await _context.CauHinhMonKhois.AnyAsync(c => c.MonHocId == id) ||
    await _context.PhanCongGiangDays.AnyAsync(p => p.MonHocId == id) ||
    await _context.DanhGiaMonHocs.AnyAsync(d => d.MonHocId == id) ||
    await _context.ThoiKhoaBieus.AnyAsync(t => t.MonHocId == id))
    return Json(new { success = false, message = "Ràng buộc dữ liệu: Không thể xóa môn học đang được sử dụng!" });
```

### 3.3.2. Giao diện chức năng

#### 3.3.2.1. Giao diện đăng nhập và phân quyền

**Hình 3.3** và **Hình 3.4** lần lượt thể hiện giao diện màn hình đăng nhập thực tế (`/Account/Login`) và giao diện quản lý tài khoản, phân quyền (`/Admin/TaiKhoan`) sau khi hoàn thiện.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s1_login.png | Hình 3.3. Giao diện đăng nhập hệ thống thực tế]

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s1_taikhoan.png | Hình 3.4. Giao diện quản lý tài khoản và phân quyền thực tế]

#### 3.3.2.2. Giao diện quản lý năm học

**Hình 3.5** minh họa giao diện quản lý năm học thực tế (`/Admin/NamHoc`) hiển thị danh sách năm học kèm học kỳ hiện tại, trạng thái khóa/mở khóa và các nút sửa, xóa.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s1_namhoc.png | Hình 3.5. Giao diện quản lý năm học thực tế]

#### 3.3.2.3. Giao diện quản lý học kỳ

Giao diện quản lý học kỳ được tích hợp trực tiếp trên màn hình quản lý năm học như **Hình 3.5**, thể hiện qua cột Học kỳ và hộp chọn Học kỳ 1/Học kỳ 2 khi thêm mới hoặc chỉnh sửa cấu hình năm học.

#### 3.3.2.4. Giao diện quản lý khối lớp

**Hình 3.6** thể hiện giao diện quản lý khối lớp thực tế (`/Admin/KhoiLop`) gồm mã khối, tên khối từ Khối 1 đến Khối 5 và số lượng lớp trực thuộc.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s1_khoilop.png | Hình 3.6. Giao diện quản lý khối lớp thực tế]

#### 3.3.2.5. Giao diện quản lý môn học

**Hình 3.7** thể hiện giao diện quản lý môn học thực tế (`/Admin/MonHoc`) hiển thị danh sách môn học và huy hiệu phân loại hình thức đánh giá theo Thông tư 27.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s1_monhoc.png | Hình 3.7. Giao diện quản lý môn học thực tế]

### 3.3.3. Kiểm thử chức năng

Các bảng dưới đây trình bày kịch bản kiểm thử cho từng phân hệ của Sprint 1. Do nhóm chưa thực hiện chạy và ghi nhận biên bản kiểm thử chính thức đầy đủ trên toàn bộ ca kiểm thử, cột kết quả và trạng thái ghi nhận là `Chưa có kết quả thực tế` và `Chưa thực hiện`.

#### 3.3.3.1. Kiểm thử chức năng đăng nhập và phân quyền

[TABLE: Bảng 3.1. Kiểm thử chức năng đăng nhập và phân quyền]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng đăng nhập và phân quyền | Giao diện | Hiển thị biểu mẫu và nút bấm | Kiểm tra bố cục, nhãn, ô nhập tên đăng nhập/mật khẩu và nút **ĐĂNG NHẬP** trên `/Account/Login` và bảng tài khoản `/Admin/TaiKhoan`. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng đăng nhập và phân quyền | Dữ liệu nhập vào | Đăng nhập hợp lệ | Nhập đúng tên đăng nhập, mật khẩu tài khoản `hoat_dong` -> kỳ vọng cấp Cookie và điều hướng đúng phân hệ theo `vai_tro`. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng đăng nhập và phân quyền | Dữ liệu nhập vào | Dữ liệu thiếu hoặc sai | Bỏ trống mật khẩu hoặc nhập sai mật khẩu -> kỳ vọng báo lỗi và không cấp Cookie. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng đăng nhập và phân quyền | Dữ liệu nhập vào | Tài khoản bị khóa / trùng tên ĐN | Đăng nhập tài khoản `bi_khoa` hoặc thêm tài khoản trùng `TenDangNhap` -> kỳ vọng hệ thống từ chối và thông báo rõ lý do. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng đăng nhập và phân quyền | Chức năng con | Phân quyền & tự xóa tài khoản | Tài khoản `giao_vien` truy cập `/Admin/TaiKhoan` bị chuyển về `AccessDenied`; Admin tự xóa tài khoản đang đăng nhập bị chặn. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.3.3.2. Kiểm thử chức năng quản lý năm học

[TABLE: Bảng 3.2. Kiểm thử chức năng quản lý năm học]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng quản lý năm học | Giao diện | Bảng danh sách và hộp thoại | Kiểm tra hiển thị các cột ID, Tên Năm Học, Học Kỳ, Trạng Thái Khóa và hộp thoại thêm/sửa. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý năm học | Dữ liệu nhập vào | Dữ liệu hợp lệ | Nhập tên năm học mới (ví dụ `2027 - 2028`), Học kỳ 1 -> kỳ vọng lưu thành công và sinh đủ 35 khung tiết chuẩn. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý năm học | Dữ liệu nhập vào | Dữ liệu thiếu hoặc trùng lặp | Để trống `TenNamHoc` hoặc nhập trùng `(TenNamHoc, HocKyHienTai)` -> kỳ vọng trả về JSON báo lỗi. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý năm học | Chức năng con | Xóa năm học có ràng buộc | Nhấn xóa năm học đã có `LopHoc` hoặc `BanTkb` -> kỳ vọng hệ thống chặn xóa và giữ nguyên dữ liệu. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.3.3.3. Kiểm thử chức năng quản lý học kỳ

[TABLE: Bảng 3.3. Kiểm thử chức năng quản lý học kỳ]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng quản lý học kỳ | Giao diện | Hiển thị học kỳ | Kiểm tra hiển thị badge Học kỳ 1 / Học kỳ 2 trên bảng và tùy chọn trong hộp thoại năm học. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý học kỳ | Chức năng con | Khởi tạo học kỳ và 35 khung tiết | Tạo năm học mới với Học kỳ 1 và cập nhật sang Học kỳ 2 -> kỳ vọng bảng `hoc_ky` và `khung_tiet_hoc` được sinh đủ mốc ngày và 35 tiết. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.3.3.4. Kiểm thử chức năng quản lý khối lớp

[TABLE: Bảng 3.4. Kiểm thử chức năng quản lý khối lớp]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng quản lý khối lớp | Giao diện | Hiển thị bảng khối lớp | Kiểm tra hiển thị ID, Tên Khối, Số Lượng Lớp Trực Thuộc và nút Sửa/Xóa. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý khối lớp | Dữ liệu nhập vào | Dữ liệu sai miền giá trị / trùng | Nhập `SoKhoi = 0` hoặc `6`, hoặc nhập khối đã tồn tại -> kỳ vọng báo lỗi chỉ chấp nhận từ Khối 1 đến Khối 5. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý khối lớp | Chức năng con | Sửa và xóa khối lớp | Xóa khối đã có lớp học bị chặn; xóa khối trống thành công. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.3.3.5. Kiểm thử chức năng quản lý môn học

[TABLE: Bảng 3.5. Kiểm thử chức năng quản lý môn học]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng quản lý môn học | Giao diện | Hiển thị danh mục môn học | Kiểm tra cột Tên Môn Học, Hình Thức Đánh Giá và các nút Thêm/Sửa/Xóa. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý môn học | Dữ liệu nhập vào | Thiếu, sai hoặc trùng tên môn | Bỏ trống tên môn, chọn `HinhThucDanhGia` ngoài danh mục hoặc nhập trùng tên môn -> kỳ vọng từ chối lưu. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý môn học | Chức năng con | Xóa môn học có ràng buộc | Xóa môn đang có trong `PhanCongGiangDay` hoặc `ThoiKhoaBieu` -> kỳ vọng hệ thống chặn xóa và hiển thị thông báo ràng buộc. | Chưa có kết quả thực tế | Chưa thực hiện |

## 3.4. Xây dựng chức năng Sprint 2 – Quản lý lớp học, học sinh, giáo viên

### 3.4.1. Xây dựng sản phẩm

#### 3.4.1.1. Xây dựng chức năng quản lý lớp học

Chức năng quản lý lớp học được cài đặt tại `LopHocController` (`Areas/Admin/Controllers/LopHocController.cs`). Điểm nổi bật là việc sử dụng dịch vụ khóa ứng dụng `IAppLockService` (`Services/AppLockService.cs`) trong giao dịch CSDL theo khóa `LopHoc_{NamHocId}_{TenLop.ToUpper()}` nhằm ngăn chặn xung đột khi nhiều người dùng tạo hoặc đổi tên trùng một lớp học cùng lúc. Giao diện cho phép lọc theo năm học, khối lớp và đếm chính xác sĩ số học sinh đang học chưa xóa mềm.

```csharp
// Trích Areas/Admin/Controllers/LopHocController.cs - Khóa đồng thời và kiểm tra trùng tên lớp
using var trans = await _context.Database.BeginTransactionAsync();
bool locked = await _appLockService.AcquireLockAsync(trans, $"LopHoc_{NamHocId}_{TenLop.ToUpper()}", 5);
if (!locked)
    return Json(new { success = false, message = "Hệ thống đang xử lý tạo lớp tương tự, vui lòng thử lại!" });

bool exists = await _context.LopHocs.AnyAsync(l =>
    l.NamHocId == NamHocId && l.TenLop != null && l.TenLop.ToLower() == TenLop.ToLower());
if (exists)
    return Json(new { success = false, message = $"Tên lớp '{TenLop}' đã tồn tại trong năm học này!" });
```

#### 3.4.1.2. Xây dựng chức năng quản lý học sinh

Chức năng quản lý học sinh được cài đặt tại `HocSinhController` (`Areas/Admin/Controllers/HocSinhController.cs`), hỗ trợ bộ lọc kết hợp 5 tiêu chí (Năm học, Khối lớp, Lớp học, Trạng thái học, Từ khóa tìm kiếm). Khi thêm mới hoặc cập nhật, `MaHocSinh` được chuẩn hóa viết hoa và kiểm tra tính duy nhất trong tập học sinh đang hiệu lực (`NgayXoaMem == null`). Thao tác xóa sử dụng cơ chế xóa mềm (`NgayXoaMem = DateTime.Now`) để không làm mất lịch sử điểm danh và đánh giá.

```csharp
// Trích Areas/Admin/Controllers/HocSinhController.cs - Chuẩn hóa mã học sinh và xóa mềm
MaHocSinh = MaHocSinh.Trim().ToUpper();
bool exists = await _context.HocSinhs.AnyAsync(h => h.MaHocSinh == MaHocSinh && h.NgayXoaMem == null);
if (exists)
    return Json(new { success = false, message = $"Mã học sinh '{MaHocSinh}' đã tồn tại!" });

// Xóa mềm tại action Delete:
hocSinh.NgayXoaMem = DateTime.Now;
_context.HocSinhs.Update(hocSinh);
await _context.SaveChangesAsync();
```

#### 3.4.1.3. Xây dựng chức năng quản lý giáo viên

Chức năng quản lý giáo viên được cài đặt tại `GiaoVienController` (`Areas/Admin/Controllers/GiaoVienController.cs`) sử dụng `GiaoVienViewModel`. Khi tạo mới giáo viên, hệ thống mở giao dịch CSDL để thực hiện đồng thời ba bước: tạo tài khoản `TaiKhoan` (`vai_tro = "giao_vien"`, mật khẩu mặc định `"123456"`), tạo hồ sơ `GiaoVien` và lưu danh sách môn chuyên môn vào `GiaoVienMonHoc`. Khi xóa, hệ thống kiểm tra chặn xóa nếu giáo viên đang chủ nhiệm, có phân công, có thời khóa biểu hoặc đã chốt điểm danh; đồng thời cung cấp action `ResetPassword` khôi phục mật khẩu về `"123456"`.

```csharp
// Trích Areas/Admin/Controllers/GiaoVienController.cs - Tạo tài khoản, hồ sơ GV và chuyên môn trong Transaction
using var transaction = await _context.Database.BeginTransactionAsync();
var taiKhoan = new TaiKhoan
{
    TenDangNhap = model.TenDangNhap, MatKhauHash = "123456",
    Email = model.Email?.Trim(), SoDienThoai = model.SoDienThoai?.Trim(),
    VaiTro = "giao_vien", TrangThai = "hoat_dong", NgayTao = DateTime.Now
};
_context.TaiKhoans.Add(taiKhoan);
await _context.SaveChangesAsync();

var giaoVien = new QLHS.Models.GiaoVien { HoTen = model.HoTen, Cccd = model.Cccd, TaiKhoanId = taiKhoan.Id };
_context.GiaoViens.Add(giaoVien);
await _context.SaveChangesAsync();
```

### 3.4.2. Giao diện chức năng

#### 3.4.2.1. Giao diện quản lý lớp học

**Hình 3.8** trình bày giao diện quản lý lớp học thực tế (`/Admin/LopHoc`) kèm bộ lọc Năm học, Khối lớp và bảng danh sách hiển thị giáo viên chủ nhiệm cùng sĩ số lớp.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s2_lophoc.png | Hình 3.8. Giao diện quản lý lớp học thực tế]

#### 3.4.2.2. Giao diện quản lý học sinh

**Hình 3.9** trình bày giao diện quản lý hồ sơ học sinh thực tế (`/Admin/HocSinh`) với đầy đủ bộ lọc theo Năm học, Khối lớp, Lớp học, Trạng thái học và tìm kiếm theo mã/tên.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s2_hocsinh.png | Hình 3.9. Giao diện quản lý hồ sơ học sinh thực tế]

#### 3.4.2.3. Giao diện quản lý giáo viên

**Hình 3.10** trình bày giao diện quản lý hồ sơ giáo viên thực tế (`/Admin/GiaoVien`), hiển thị danh sách chuyên môn theo thẻ, lớp chủ nhiệm, thông tin liên hệ và nút Reset mật khẩu trực tiếp.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s2_giaovien.png | Hình 3.10. Giao diện quản lý hồ sơ giáo viên thực tế]

### 3.4.3. Kiểm thử chức năng

#### 3.4.3.1. Kiểm thử chức năng quản lý lớp học

[TABLE: Bảng 3.6. Kiểm thử chức năng quản lý lớp học]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng quản lý lớp học | Giao diện | Bộ lọc và bảng lớp học | Kiểm tra bộ lọc Năm học/Khối lớp, hiển thị tên lớp, GVCN, sĩ số và nút Sửa/Xóa. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý lớp học | Dữ liệu nhập vào | Dữ liệu hợp lệ và trùng tên lớp | Thêm lớp mới hợp lệ lưu thành công; thêm lớp trùng tên trong cùng năm học bị từ chối. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý lớp học | Chức năng con | Phân công GVCN và ràng buộc xóa | Cập nhật GVCN cho lớp thành công; xóa lớp còn học sinh, phân công, TKB hoặc điểm danh bị chặn. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.4.3.2. Kiểm thử chức năng quản lý học sinh

[TABLE: Bảng 3.7. Kiểm thử chức năng quản lý học sinh]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng quản lý học sinh | Giao diện | Bộ lọc và danh sách học sinh | Kiểm tra 5 bộ lọc (Năm học, Khối, Lớp, Trạng thái, Tìm kiếm) và các cột hồ sơ học sinh. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý học sinh | Dữ liệu nhập vào | Thiếu hoặc trùng mã học sinh | Để trống Mã HS/Họ tên hoặc nhập trùng `MaHocSinh` chưa xóa mềm -> kỳ vọng từ chối và báo lỗi. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý học sinh | Chức năng con | Phân lớp, chuyển lớp và xóa mềm | Chuyển học sinh sang lớp mới cập nhật đúng sĩ số lớp; xóa mềm ẩn khỏi danh sách nhưng giữ bản ghi CSDL. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.4.3.3. Kiểm thử chức năng quản lý giáo viên

[TABLE: Bảng 3.8. Kiểm thử chức năng quản lý giáo viên]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng quản lý giáo viên | Giao diện | Bảng hồ sơ giáo viên | Kiểm tra cột CCCD, Tên đăng nhập, Chuyên môn, Lớp chủ nhiệm và nút Reset mật khẩu. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý giáo viên | Dữ liệu nhập vào | Trùng tên đăng nhập / CCCD | Nhập trùng `TenDangNhap` hoặc `Cccd` -> kỳ vọng rollback giao dịch và thông báo trùng. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng quản lý giáo viên | Chức năng con | Tạo đồng bộ, Reset MK và Xóa | Tạo mới sinh đủ `TaiKhoan` (`123456`), `GiaoVien` và `GiaoVienMonHoc`; Reset MK khôi phục `123456`; chặn xóa GV đang chủ nhiệm/giảng dạy. | Chưa có kết quả thực tế | Chưa thực hiện |

## 3.5. Xây dựng chức năng Sprint 3 – Quản lý thời khóa biểu

### 3.5.1. Xây dựng sản phẩm

#### 3.5.1.1. Xây dựng chức năng quản lý phân công giảng dạy

Phân hệ phân công giảng dạy được cài đặt tại `PhanCongController` (`Areas/Admin/Controllers/PhanCongController.cs`). Bộ điều khiển tải bản đồ chuyên môn giáo viên (`ChuyenMonJson`), cung cấp API `GetSoTietChuan` tra cứu định mức tiết từ `CauHinhMonKhoi` và gợi ý giáo viên chủ nhiệm, đồng thời kiểm tra `soTietTuan` trong phạm vi `1..15`, chặn trùng cặp `(HocKyId, LopHocId, MonHocId)` và chặn xóa phân công đã có tiết trong `ThoiKhoaBieu`.

```csharp
// Trích Areas/Admin/Controllers/PhanCongController.cs - Kiểm tra hợp lệ và tránh trùng phân công
if (soTietTuan < 1 || soTietTuan > 15)
    return Json(new { success = false, message = "Số tiết/tuần phải từ 1 đến 15!" });

bool exists = await _context.PhanCongGiangDays.AnyAsync(p =>
    p.HocKyId == hocKyId && p.LopHocId == lopHocId && p.MonHocId == monHocId);
if (exists)
    return Json(new { success = false, message = "Lớp và môn học này đã có phân công trong học kỳ! Vui lòng sửa phân công hiện có." });
```

#### 3.5.1.2. Xây dựng bộ giải xếp thời khóa biểu CP-SAT và chốt đầu vào

Toàn bộ logic kiểm tra tiền điều kiện (`ValidatePreConditionsAsync`), đóng băng bản chụp đầu vào (`ChotDauVaoAsync`) và giải xếp lịch tự động (`SolveBanTkbAsync`) được cài đặt trong `TimetableSolverService` (`Services/TimetableSolverService.cs`) sử dụng `Google.OrTools.Sat`. Trước khi giải, bộ giải đọc dữ liệu từ `DauVaoDaChotJson`, tạo biến quyết định `BoolVar` `x[(pcId, slotId)]`, thiết lập 10 nhóm ràng buộc cứng (khóa Chào cờ/Sinh hoạt lớp, đủ số tiết phân công, chống trùng lớp/giáo viên theo khung tiết và giờ thực giao nhau, giờ bận bắt buộc, lịch lớp ngoài nhóm, ô cấm nghỉ của lớp, min/max tiết ngày của môn, tải ngày và ngày nghỉ cố định của giáo viên, và tiết khóa thủ công), gán hàm mục tiêu tối thiểu hóa tổng điểm phạt mềm (`10` điểm cho giờ bận nguyện vọng, `5` điểm cho ô muốn tránh) và giải trong giới hạn `max_time_in_seconds`.

```csharp
// Trích Services/TimetableSolverService.cs - Chạy bộ giải CP-SAT và xử lý trạng thái nghiệm
CpSolver solver = new CpSolver();
double seconds = maxTimeInSeconds ?? 30;
solver.StringParameters = $"max_time_in_seconds: {seconds.ToString("0.0", CultureInfo.InvariantCulture)}";
CpSolverStatus status = solver.Solve(model);

if (status != CpSolverStatus.Optimal && status != CpSolverStatus.Feasible)
{
    banTkb.TrangThai = "XEP_THAT_BAI";
    string lyDo = status == CpSolverStatus.Infeasible
        ? "Bộ giải chứng minh bài toán VÔ NGHIỆM (Xung đột giữa phân công, giới hạn tiết/ngày của môn, khung giờ khóa Chào cờ/Sinh hoạt hoặc giờ bận bắt buộc của giáo viên)."
        : $"Chưa tìm được lịch hợp lệ trong thời gian quy định ({maxTimeInSeconds}s).";
    banTkb.BaoCaoXepLich = $"[XẾP THẤT BÀI - {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC] {lyDo}";
    await _context.SaveChangesAsync();
    await trans.CommitAsync();
    return (false, banTkb.BaoCaoXepLich, 0);
}
```

#### 3.5.1.3. Xây dựng chức năng tinh chỉnh nháp, xác nhận giáo viên, công bố và tra cứu

Sau khi sinh lịch nháp (`LICH_NHAP`), Quản trị viên có thể kéo thả tinh chỉnh ô tiết qua `UpdateDraftSlotAsync` (chặn di chuyển Chào cờ/Sinh hoạt lớp và kiểm tra xung đột hai chiều khi hoán đổi hai tiết) hoặc nhấn **Giải lại phần còn lại** (`ReSolveRemainingDraftAsync`). Tiếp theo, `ThoiKhoaBieuController.GuiGvXacNhan` tạo danh sách `BanTkbXacNhanGv` để giáo viên phản hồi tại `Areas/GiaoVien/Controllers/ThoiKhoaBieuController.cs`; khi duyệt (`DuyetBanTkb`), hệ thống chặn nếu còn giáo viên yêu cầu `CAN_DIEU_CHINH` hoặc còn môn thiếu tiết; cuối cùng `CongBoBanTkbAsync` thu hẹp hiệu lực bản cũ và công bố bản mới (`DA_CONG_BO`) để giáo viên và phụ huynh (`PhuHuynhController.ThoiKhoaBieu`) tra cứu.

```csharp
// Trích Areas/Admin/Controllers/ThoiKhoaBieuController.cs - Kiểm tra trước khi duyệt bản TKB
var gvYeuCauSua = banTkb.BanTkbXacNhanGvs.Where(x => x.TrangThai == "CAN_DIEU_CHINH").ToList();
if (gvYeuCauSua.Any())
{
    var dsTen = string.Join(", ", gvYeuCauSua.Take(3).Select(x => x.GiaoVien?.HoTen));
    return Json(new { success = false, message = $"KHÔNG THỂ DUYỆT: Có {gvYeuCauSua.Count} giáo viên đang yêu cầu sửa đổi bản nháp ({dsTen})..." });
}
```

### 3.5.2. Giao diện chức năng

#### 3.5.2.1. Giao diện quản lý phân công giảng dạy

**Hình 3.11** minh họa giao diện quản lý phân công giảng dạy thực tế (`/Admin/PhanCong`) với 4 thẻ thống kê tổng quan, bộ lọc đa tiêu chí và danh sách phân công theo lớp và môn học.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s3_phancong.png | Hình 3.11. Giao diện quản lý phân công giảng dạy thực tế]

#### 3.5.2.2. Giao diện lập và điều chỉnh thời khóa biểu của Quản trị viên

**Hình 3.12** minh họa giao diện lập thời khóa biểu tự động thực tế (`/Admin/ThoiKhoaBieu`) hiển thị dải nút quy trình 7 bước, nhật ký kết quả bộ giải (`Optimal`, điểm phạt, tổng số tiết) và bảng theo dõi trạng thái xác nhận của từng giáo viên.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s3_tkb_admin.png | Hình 3.12. Giao diện lập và quản lý thời khóa biểu tự động thực tế]

#### 3.5.2.3. Giao diện tra cứu thời khóa biểu của Giáo viên và Phụ huynh

**Hình 3.13** và **Hình 3.14** lần lượt minh họa giao diện xem thời khóa biểu giảng dạy thực tế của Giáo viên (`/GiaoVien/ThoiKhoaBieu`) và giao diện tra cứu lịch học chính thức của Phụ huynh (`/PhuHuynh/ThoiKhoaBieu`).

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s3_tkb_gv.png | Hình 3.13. Giao diện thời khóa biểu giảng dạy của Giáo viên thực tế]

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s3_tkb_ph.png | Hình 3.14. Giao diện tra cứu thời khóa biểu của Phụ huynh thực tế]

### 3.5.3. Kiểm thử chức năng

#### 3.5.3.1. Kiểm thử chức năng phân công giảng dạy

[TABLE: Bảng 3.9. Kiểm thử chức năng phân công giảng dạy]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng phân công giảng dạy | Giao diện | Thẻ KPI và bảng phân công | Kiểm tra 4 thẻ KPI tổng hợp, bộ lọc Học kỳ/Lớp/GV/Môn và hộp thoại thêm phân công tự gợi ý số tiết chuẩn. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng phân công giảng dạy | Dữ liệu nhập vào | Số tiết ngoài phạm vi / trùng | Nhập `soTietTuan = 0` hoặc `16`, `TuNgay > DenNgay`, hoặc phân công trùng `(HocKy, Lop, Mon)` -> kỳ vọng báo lỗi. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng phân công giảng dạy | Chức năng con | Xóa phân công đã xếp TKB | Xóa phân công đã có trong `ThoiKhoaBieu` -> kỳ vọng bị chặn và hướng dẫn dùng chức năng Sửa. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.5.3.2. Kiểm thử chức năng chốt đầu vào và xếp thời khóa biểu tự động

[TABLE: Bảng 3.10. Kiểm thử chức năng chốt đầu vào và xếp thời khóa biểu tự động]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng chốt đầu vào và xếp thời khóa biểu tự động | Giao diện | Thanh công cụ quy trình TKB | Kiểm tra trạng thái bật/tắt các nút Cấu hình, Kiểm tra, Chốt đầu vào, Chạy xếp OR-Tools tương ứng từng trạng thái `BanTkb`. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng chốt đầu vào và xếp thời khóa biểu tự động | Dữ liệu nhập vào | Thiếu đầu vào hoặc ô cấm sai | Thiếu GVCN, thiếu phân công theo cấu hình khối, hoặc đặt tiết đầu Thứ Hai/cuối Thứ Sáu làm ô cấm -> kỳ vọng `ValidatePreConditionsAsync` trả về `IsValid = false`. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng chốt đầu vào và xếp thời khóa biểu tự động | Chức năng con | Trường hợp có nghiệm (`Optimal`/`Feasible`) | Chạy xếp lịch với đầu vào hợp lệ -> kỳ vọng chuyển sang `LICH_NHAP`, đủ số tiết, đúng giờ Chào cờ/SHL, không trùng GV/Lớp. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng chốt đầu vào và xếp thời khóa biểu tự động | Chức năng con | Trường hợp vô nghiệm (`Infeasible`) | Thiết lập giờ bận bắt buộc hoặc giới hạn `MaxTietNgay` xung đột với tổng số tiết -> kỳ vọng chuyển sang `XEP_THAT_BAI` kèm thông báo chứng minh vô nghiệm. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.5.3.3. Kiểm thử chức năng tinh chỉnh nháp, xác nhận, công bố và tra cứu TKB

[TABLE: Bảng 3.11. Kiểm thử chức năng tinh chỉnh nháp, xác nhận, công bố và tra cứu TKB]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng tinh chỉnh nháp, xác nhận, công bố và tra cứu TKB | Giao diện | Lưới thời khóa biểu và bảng xác nhận | Kiểm tra hiển thị lưới Thứ 2–6, chế độ xem Theo Lớp/Theo Giáo viên và bảng trạng thái xác nhận giáo viên. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng tinh chỉnh nháp, xác nhận, công bố và tra cứu TKB | Chức năng con | Kéo thả xung đột & khóa tiết cố định | Kéo tiết vào ô Chào cờ/SHL hoặc hoán đổi gây trùng lịch GV ở ô nguồn/đích -> kỳ vọng bị chặn và báo rõ xung đột. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng tinh chỉnh nháp, xác nhận, công bố và tra cứu TKB | Chức năng con | Duyệt, công bố và phân quyền tra cứu | Duyệt khi còn GV `CAN_DIEU_CHINH` bị chặn; công bố thành công chuyển `DA_CONG_BO`; Phụ huynh chỉ xem được lịch `DA_CONG_BO` của con mình. | Chưa có kết quả thực tế | Chưa thực hiện |

## 3.6. Xây dựng chức năng Sprint 4 – Quản lý chuyên cần

### 3.6.1. Xây dựng sản phẩm

#### 3.6.1.1. Xây dựng chức năng điểm danh đầu buổi của giáo viên chủ nhiệm

Nghiệp vụ điểm danh cho giáo viên được cài đặt tại `Areas/GiaoVien/Controllers/DiemDanhController.cs` (và hỗ trợ thao tác nhanh tại `Areas/GiaoVien/Controllers/HomeController.cs`). Mọi yêu cầu ghi dữ liệu (`CapNhat`, `DiemDanhCaLop`, `XoaBanGhi`) đều kiểm tra ngày điểm danh không vượt quá ngày hiện tại, chuẩn hóa trạng thái qua `NormalizeStatus` (`co_mat`, `nghi_co_phep`, `nghi_khong_phep`), xác minh giáo viên đúng là chủ nhiệm lớp qua `LaGiaoVienChuNhiemAsync` và dùng `AppLockService` khóa giao dịch để tránh trùng bản ghi.

```csharp
// Trích Areas/GiaoVien/Controllers/DiemDanhController.cs - Kiểm tra quyền GVCN, ngày tương lai và khóa đồng thời
if (ngayDiemDanh > DateOnly.FromDateTime(DateTime.Now))
    return Json(new { success = false, message = "Không được phép điểm danh cho ngày trong tương lai!" });
var normalized = NormalizeStatus(trangThai);
if (normalized == null)
    return Json(new { success = false, message = "Trạng thái điểm danh không hợp lệ!" });
if (!await LaGiaoVienChuNhiemAsync(gv.Id, lopHocId))
    return Json(new { success = false, message = "Chỉ Giáo viên chủ nhiệm của lớp mới có quyền điểm danh đầu buổi!" });

using var trans = await _context.Database.BeginTransactionAsync();
bool locked = await _appLockService.AcquireLockAsync(trans, $"DiemDanh_{hocSinhId}_{ngayDiemDanh:yyyyMMdd}", 5);
if (!locked) return Json(new { success = false, message = "Bản ghi đang được xử lý bởi người khác!" });
```

#### 3.6.1.2. Xây dựng chức năng giám sát, thống kê và xuất báo cáo của quản trị viên

Phân hệ giám sát chuyên cần dành cho Quản trị viên được cài đặt tại `Areas/Admin/Controllers/ChuyenCanController.cs` sử dụng `ChuyenCanIndexViewModel`. Quản trị viên không chỉnh sửa trực tiếp bản ghi điểm danh mà tổng hợp theo ngày, theo khoảng thời gian (`TuNgay` – `DenNgay`), xem lịch sử tối đa 300 bản ghi gần nhất và xuất tệp CSV (`ExportCsv`) với mã hóa UTF-8 BOM.

```csharp
// Trích Areas/Admin/Controllers/ChuyenCanController.cs - Tính toán thống kê và xuất CSV UTF-8 BOM
int coMat = recs.Count(x => NormalizeStatus(x.TrangThai) == "co_mat");
int coPhep = recs.Count(x => NormalizeStatus(x.TrangThai) == "nghi_co_phep");
int khongPhep = recs.Count(x => NormalizeStatus(x.TrangThai) == "nghi_khong_phep");
int tong = coMat + coPhep + khongPhep;
double tiLe = tong > 0 ? Math.Round((double)coMat / tong * 100, 1) : 0;
var utf8Bom = new UTF8Encoding(true);
return File(utf8Bom.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"BaoCaoChuyenCan_{fromDate:yyyyMMdd}_{toDate:yyyyMMdd}.csv");
```

#### 3.6.1.3. Xây dựng chức năng theo dõi chuyên cần và xin nghỉ học của phụ huynh

Chức năng chuyên cần của phụ huynh được cài đặt tại hai action `DiemDanh` và `XinNghiHoc` trong `Controllers/PhuHuynhController.cs`. Phụ huynh chỉ truy vấn được dữ liệu của các học sinh liên kết trong `PhuHuynhHocSinhs`. Khi gửi đơn xin nghỉ, hệ thống kiểm tra lý do không rỗng, ngày nghỉ `targetDate >= today` và chặn ghi đè nếu học sinh đã được giáo viên điểm danh `"co_mat"` trong ngày đó.

```csharp
// Trích Controllers/PhuHuynhController.cs - Kiểm tra quyền phụ huynh và lưu đơn xin nghỉ
if (targetDate < today)
    return Json(new { success = false, message = "Không thể gửi đơn xin nghỉ cho ngày đã qua!" });
if (diemDanhExist != null && diemDanhExist.TrangThai == "co_mat")
    return Json(new { success = false, message = $"Ngày {targetDate:dd/MM/yyyy} học sinh đã được giáo viên điểm danh Có mặt!" });
// Lưu hoặc cập nhật với TrangThai = "nghi_co_phep", GiaoVienChotId = null
```

### 3.6.2. Giao diện chức năng

#### 3.6.2.1. Giao diện điểm danh đầu buổi của giáo viên chủ nhiệm

**Hình 3.15** thể hiện giao diện điểm danh thực tế của giáo viên chủ nhiệm (`/GiaoVien/DiemDanh`) gồm thanh chọn lớp, chọn ngày, hai nút điểm danh nhanh cả lớp, 4 thẻ thống kê ngày và bảng danh sách học sinh với các nút chọn trạng thái trực tiếp.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s4_diemdanh_gv.png | Hình 3.15. Giao diện điểm danh đầu buổi của giáo viên chủ nhiệm thực tế]

#### 3.6.2.2. Giao diện giám sát và thống kê chuyên cần của quản trị viên

**Hình 3.16** thể hiện giao diện giám sát chuyên cần thực tế của Quản trị viên (`/Admin/ChuyenCan`) với các thẻ chỉ số tổng hợp theo ngày, 3 tab chuyển đổi chế độ xem và nút xuất báo cáo CSV.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s4_chuyencan_admin.png | Hình 3.16. Giao diện giám sát và thống kê chuyên cần của Quản trị viên thực tế]

#### 3.6.2.3. Giao diện theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh

**Hình 3.17** thể hiện giao diện theo dõi chuyên cần thực tế của Phụ huynh (`/PhuHuynh/DiemDanh`) hiển thị bộ lọc học sinh/tháng/năm, các thẻ tổng hợp số buổi, bảng lịch sử điểm danh và nút **Gửi Đơn Xin Nghỉ Học**.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\screenshots\scr_s4_diemdanh_ph.png | Hình 3.17. Giao diện theo dõi chuyên cần và gửi đơn xin nghỉ của Phụ huynh thực tế]

### 3.6.3. Kiểm thử chức năng

#### 3.6.3.1. Kiểm thử chức năng điểm danh chuyên cần của giáo viên chủ nhiệm

[TABLE: Bảng 3.12. Kiểm thử chức năng điểm danh chuyên cần của giáo viên chủ nhiệm]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng điểm danh chuyên cần của giáo viên chủ nhiệm | Giao diện | Thẻ thống kê và nút trạng thái | Kiểm tra hiển thị 4 thẻ số liệu, tab Sổ điểm danh/Thống kê và các nút Có mặt/Có phép/Không phép/Hủy. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng điểm danh chuyên cần của giáo viên chủ nhiệm | Dữ liệu nhập vào | Ngày tương lai hoặc trạng thái sai | Chọn ngày lớn hơn ngày hiện tại hoặc truyền trạng thái ngoài 3 giá trị chuẩn -> kỳ vọng từ chối và thông báo lỗi. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng điểm danh chuyên cần của giáo viên chủ nhiệm | Chức năng con | Sai phạm vi lớp & khóa trùng lặp | Giáo viên bộ môn (không phải GVCN) gửi yêu cầu điểm danh bị chặn; hai yêu cầu đồng thời trên cùng học sinh và ngày chỉ tạo 1 bản ghi duy nhất. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.6.3.2. Kiểm thử chức năng giám sát và xuất báo cáo chuyên cần của quản trị viên

[TABLE: Bảng 3.13. Kiểm thử chức năng giám sát và xuất báo cáo chuyên cần của quản trị viên]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng giám sát và xuất báo cáo chuyên cần của quản trị viên | Giao diện | Ba tab giám sát và bộ lọc | Kiểm tra chuyển đổi giữa tab Theo ngày, Thống kê, Lịch sử và cập nhật bộ lọc Năm học/Khối/Lớp. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng giám sát và xuất báo cáo chuyên cần của quản trị viên | Dữ liệu nhập vào | Khoảng ngày đảo ngược | Nhập `TuNgay > DenNgay` -> kỳ vọng hệ thống tự động hoán đổi hợp lệ và thống kê chính xác. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng giám sát và xuất báo cáo chuyên cần của quản trị viên | Chức năng con | Xuất báo cáo CSV UTF-8 BOM | Nhấn xuất CSV theo bộ lọc -> kỳ vọng tải về đúng tệp `BaoCaoChuyenCan_*.csv` không lỗi font tiếng Việt khi mở bằng Excel. | Chưa có kết quả thực tế | Chưa thực hiện |

#### 3.6.3.3. Kiểm thử chức năng theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh

[TABLE: Bảng 3.14. Kiểm thử chức năng theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh]
| Mục đích kiểm thử | Nhóm kiểm thử | Tiêu đề | Nội dung | Kết quả | Trạng thái |
| --- | --- | --- | --- | --- | --- |
| Kiểm thử chức năng theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh | Giao diện | Thẻ thống kê và hộp thoại xin nghỉ | Kiểm tra hiển thị bộ chọn con, tháng/năm, 3 thẻ thống kê và hộp thoại Gửi đơn xin nghỉ học. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh | Dữ liệu nhập vào | Thiếu lý do / ngày quá khứ | Gửi đơn bỏ trống lý do hoặc chọn ngày trong quá khứ -> kỳ vọng bị từ chối và giữ nguyên dữ liệu. | Chưa có kết quả thực tế | Chưa thực hiện |
| Kiểm thử chức năng theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh | Chức năng con | Đơn hợp lệ, chặn đè `co_mat` và trái quyền | Đơn hợp lệ lưu `nghi_co_phep` với `GiaoVienChotId = null`; gửi cho ngày đã `co_mat` bị chặn; truy cập `studentId` không phải con mình trả về `Forbid`. | Chưa có kết quả thực tế | Chưa thực hiện |
