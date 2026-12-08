# CHƯƠNG 2. PHÂN TÍCH VÀ THIẾT KẾ HỆ THỐNG QUẢN LÝ HỌC SINH TIỂU HỌC

Chương 2 trình bày quá trình phân tích yêu cầu và thiết kế chi tiết cho hệ thống quản lý học sinh tiểu học theo mô hình phát triển lặp tăng trưởng dựa trên các Sprint. Nội dung chương bắt đầu từ việc phân tích tổng thể hệ thống và xác định các tác nhân sử dụng, sau đó đi sâu vào phân tích, thiết kế cơ sở dữ liệu, quy trình nghiệp vụ, biểu đồ ca sử dụng, biểu đồ tuần tự và bản phác thảo giao diện cho từng phân hệ từ **Sprint 1 đến Sprint 4**. Toàn bộ thiết kế được đối chiếu chặt chẽ với cấu trúc dữ liệu và luồng xử lý thực tế của mã nguồn hệ thống.

## 2.1. Phân tích yêu cầu và xác định các tác nhân

### 2.1.1. Phân tích yêu cầu hệ thống

Hệ thống quản lý học sinh tiểu học được xây dựng nhằm chuẩn hóa dữ liệu đào tạo, tự động hóa công tác xếp thời khóa biểu và hỗ trợ theo dõi chuyên cần theo thời gian thực giữa nhà trường, giáo viên và phụ huynh. Dựa trên kế hoạch triển khai thực tế của nhóm, các chức năng được chia thành các Sprint như trình bày tại **Bảng 2.1**. Trong đó, báo cáo hiện tại tập trung phân tích, thiết kế và xây dựng chi tiết từ **Sprint 1 đến Sprint 4**; các chức năng thuộc Sprint 5, Sprint 6 và phân hệ Thống kê tổng hợp nằm ngoài phạm vi triển khai chi tiết của báo cáo này.

[TABLE: Bảng 2.1. Phân chia chức năng hệ thống theo các Sprint]
| Sprint | Nội dung | Mục đích |
| --- | --- | --- |
| Sprint 1 (28/10/2026 – 03/11/2026) | Đăng nhập, phân quyền, quản lý năm học, học kỳ, khối lớp, môn học | Thiết lập cơ chế xác thực, phân quyền theo vai trò và các danh mục nền tảng gồm năm học, học kỳ, khung tiết chuẩn, khối lớp (1–5) và môn học theo Thông tư 27. |
| Sprint 2 (04/11/2026 – 13/11/2026) | Quản lý lớp học, học sinh, giáo viên | Tổ chức danh sách lớp học gắn với giáo viên chủ nhiệm, quản lý hồ sơ học sinh (phân lớp, xóa mềm) và hồ sơ giáo viên (tài khoản, chuyên môn giảng dạy). |
| Sprint 3 (14/11/2026 – 20/11/2026) | Quản lý thời khóa biểu | Quản lý phân công giảng dạy, thiết lập điều kiện xếp lịch, chốt bản chụp đầu vào, xếp thời khóa biểu tự động bằng bộ giải CP-SAT, tinh chỉnh nháp, lấy ý kiến giáo viên và công bố lịch chính thức. |
| Sprint 4 (21/11/2026 – 24/11/2026) | Quản lý chuyên cần | Hỗ trợ giáo viên chủ nhiệm điểm danh đầu buổi theo ngày, phụ huynh theo dõi chuyên cần và gửi đơn xin nghỉ học, quản trị viên giám sát, thống kê và xuất báo cáo CSV. |
| Sprint 5 (Ngoài phạm vi báo cáo hiện tại) | Quản lý điểm | Cho phép giáo viên bộ môn nhập điểm kiểm tra giữa kỳ, cuối kỳ, mức đánh giá và nhận xét môn học theo Thông tư 27. |
| Sprint 6 (Ngoài phạm vi báo cáo hiện tại) | Tổng kết điểm | Hỗ trợ giáo viên chủ nhiệm đánh giá năng lực, phẩm chất, xếp loại cuối năm và gợi ý khen thưởng. |
| Ngoài Sprint 1–4 | Thống kê tổng hợp | Tổng hợp số liệu báo cáo toàn trường về quy mô lớp học, chất lượng đánh giá định kỳ và tổng kết cuối năm. |

### 2.1.2. Xác định các tác nhân

Qua phân tích nghiệp vụ và cơ chế phân quyền thực tế trong hệ thống, nhóm chúng em xác định ba tác nhân chính thống nhất xuyên suốt các chương gồm: **Quản trị viên**, **Giáo viên** và **Phụ huynh**. Học sinh bậc tiểu học không được cấp tài khoản đăng nhập độc lập mà thông tin được quản lý tập trung và chia sẻ qua tài khoản của phụ huynh.

- **Quản trị viên (`admin`)**: Là cán bộ quản lý hoặc giáo vụ nhà trường có toàn quyền truy cập phân hệ quản trị (`/Admin/*`). Tác nhân này thực hiện quản lý tài khoản và phân quyền; thiết lập năm học, học kỳ, khối lớp, môn học; quản lý lớp học, học sinh, giáo viên; phân công giảng dạy; cấu hình, chốt đầu vào, chạy xếp lịch tự động, tinh chỉnh, duyệt và công bố thời khóa biểu; đồng thời giám sát tình hình chuyên cần toàn trường và xuất báo cáo CSV (không trực tiếp điểm danh thay giáo viên chủ nhiệm).
- **Giáo viên (`giao_vien`)**: Là người trực tiếp giảng dạy và chủ nhiệm lớp, truy cập phân hệ `/GiaoVien/*`. Tác nhân này gồm hai vai trò nghiệp vụ thực tế là giáo viên chủ nhiệm và giáo viên bộ môn: xem thông tin lớp chủ nhiệm, lớp giảng dạy và phân công giảng dạy; xem và phản hồi bản thời khóa biểu nháp, tra cứu thời khóa biểu chính thức; thực hiện điểm danh hằng ngày đối với lớp chủ nhiệm và theo dõi thống kê chuyên cần lớp.
- **Phụ huynh (`phu_huynh`)**: Là cha mẹ hoặc người giám hộ hợp pháp của học sinh được liên kết qua bảng `phu_huynh_hoc_sinh`, truy cập phân hệ `/PhuHuynh/*`. Tác nhân này có quyền xem hồ sơ học tập cơ bản của con em mình, tra cứu thời khóa biểu chính thức của lớp con đang theo học, theo dõi lịch sử chuyên cần theo tháng/năm và gửi đơn xin nghỉ học cho ngày hiện tại hoặc tương lai.

## 2.2. Sprint 1 – Đăng nhập, phân quyền, quản lý năm học, học kỳ, khối lớp, môn học

### 2.2.1. Giới thiệu Sprint 1

Sprint 1 được thực hiện theo kế hoạch từ ngày **28/10/2026 đến ngày 03/11/2026** với mục tiêu xây dựng tầng xác thực, phân quyền truy cập và quản lý các danh mục dữ liệu gốc làm nền tảng cho toàn bộ hệ thống. Các công việc chính trong Sprint 1 gồm: thiết kế và khởi tạo các bảng dữ liệu nền (`tai_khoan`, `nam_hoc`, `hoc_ky`, `khoi_lop`, `mon_hoc`, `cau_hinh_mon_khoi`), xây dựng chức năng đăng nhập/đăng xuất bằng Cookie Authentication, phân quyền điều hướng theo vai trò và hoàn thiện các chức năng quản lý năm học, học kỳ, khối lớp, môn học.

**Hình 2.1** mô tả biểu đồ ca sử dụng cho chức năng đăng nhập và phân quyền của cả ba tác nhân; **Hình 2.2** mô tả biểu đồ ca sử dụng quản lý năm học của tác nhân Quản trị viên.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\uc_s1_auth.png | Hình 2.1. Biểu đồ ca sử dụng đăng nhập và phân quyền]

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\uc_s1_namhoc.png | Hình 2.2. Biểu đồ ca sử dụng quản lý năm học]

- **Ca sử dụng quản lý học kỳ**: Tương tự như **Hình 2.2**, trong hệ thống thực tế, bản ghi học kỳ được gắn trực tiếp theo từng năm học và tự động khởi tạo cùng 35 khung tiết chuẩn thông qua thao tác thêm mới hoặc cập nhật năm học của Quản trị viên.
- **Ca sử dụng quản lý khối lớp**: Tương tự như **Hình 2.2** đối với các thao tác xem danh sách, thêm mới, chỉnh sửa và xóa danh mục, nhưng không bao gồm ca sử dụng phụ trợ tự động sinh học kỳ và khung tiết; thay vào đó hệ thống kiểm soát miền giá trị khối lớp từ 1 đến 5.
- **Ca sử dụng quản lý môn học**: Tương tự như **Hình 2.2** về bộ ca sử dụng quản trị danh mục (xem, thêm, sửa, xóa) dành cho Quản trị viên, khác biệt ở việc quản lý tên môn học và hình thức đánh giá theo Thông tư 27 (`diem_nhan_xet` hoặc `chi_nhan_xet`).

### 2.2.2. Thiết kế dữ liệu

#### 2.2.2.1. Bảng lưu trữ thông tin tài khoản

- *Mục đích*: Lưu trữ thông tin tài khoản đăng nhập, vai trò phân quyền và trạng thái hoạt động của người dùng trong hệ thống.
- *Tên bảng vật lý*: `tai_khoan`

[TABLE: Bảng 2.2. Thiết kế chi tiết bảng tai_khoan]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh tài khoản tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Tên đăng nhập hệ thống | `ten_dang_nhap` | `varchar(50)` | `NULL` | NULL | Ứng dụng kiểm tra không rỗng, không trùng |
| 3 | Chuỗi mật khẩu lưu trữ | `mat_khau_hash` | `varchar(255)` | `NULL` | NULL | Mật khẩu mặc định `123456` khi cấp mới cho GV |
| 4 | Địa chỉ thư điện tử | `email` | `varchar(100)` | `NULL` | NULL | Thông tin liên hệ |
| 5 | Số điện thoại liên hệ | `so_dien_thoai` | `varchar(20)` | `NULL` | NULL | Thông tin liên hệ |
| 6 | Vai trò phân quyền | `vai_tro` | `varchar(20)` | `NULL` | NULL | Giá trị: `admin`, `giao_vien`, `phu_huynh` |
| 7 | Trạng thái hoạt động | `trang_thai` | `varchar(20)` | `NULL` | NULL | `hoat_dong`, `bi_khoa` (hỗ trợ `1`/`0`) |
| 8 | Thời điểm khởi tạo tài khoản | `ngay_tao` | `datetime` | `NULL` | NULL | Gán `DateTime.Now` tại ứng dụng |

#### 2.2.2.2. Bảng lưu trữ thông tin năm học

- *Mục đích*: Lưu trữ danh mục niên khóa, học kỳ hiện hành và trạng thái mở khóa thao tác của năm học.
- *Tên bảng vật lý*: `nam_hoc`

[TABLE: Bảng 2.3. Thiết kế chi tiết bảng nam_hoc]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh năm học tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Tên năm học (ví dụ `2026 - 2027`) | `ten_nam_hoc` | `varchar(20)` | `NULL` | NULL | Ứng dụng kiểm tra không rỗng, không trùng theo cặp niên khóa và học kỳ |
| 3 | Học kỳ hiện tại | `hoc_ky_hien_tai` | `int` | `NULL` | NULL | Giá trị `1` hoặc `2` |
| 4 | Trạng thái đang mở khóa | `dang_mo_khoa` | `bit` | `NULL` | NULL | `1`: đang mở, `0`: đã khóa |

#### 2.2.2.3. Bảng lưu trữ thông tin học kỳ

- *Mục đích*: Lưu trữ thông tin chi tiết từng học kỳ thuộc năm học kèm ngày bắt đầu và ngày kết thúc làm mốc hiệu lực cho phân công giảng dạy và thời khóa biểu.
- *Tên bảng vật lý*: `hoc_ky`

[TABLE: Bảng 2.4. Thiết kế chi tiết bảng hoc_ky]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh học kỳ tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã năm học liên kết | `nam_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `nam_hoc(id)` |
| 3 | Số thứ tự học kỳ | `so_hoc_ky` | `tinyint` | `NULL` | NULL | `1`: Học kỳ I, `2`: Học kỳ II |
| 4 | Ngày bắt đầu học kỳ | `tu_ngay` | `date` | `NULL` | NULL | Mặc định 05/09 (HK1) hoặc 16/01 (HK2) khi tự sinh |
| 5 | Ngày kết thúc học kỳ | `den_ngay` | `date` | `NULL` | NULL | Mặc định 15/01 (HK1) hoặc 31/05 (HK2) khi tự sinh |

#### 2.2.2.4. Bảng lưu trữ thông tin khối lớp

- *Mục đích*: Lưu trữ danh mục các khối lớp bậc tiểu học từ Khối 1 đến Khối 5.
- *Tên bảng vật lý*: `khoi_lop`

[TABLE: Bảng 2.5. Thiết kế chi tiết bảng khoi_lop]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh khối lớp tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Số thứ tự khối lớp | `so_khoi` | `int` | `NULL` | NULL | Ứng dụng kiểm tra trong khoảng `1..5` và không trùng |

#### 2.2.2.5. Bảng lưu trữ thông tin môn học

- *Mục đích*: Lưu trữ danh mục các môn học giảng dạy ở bậc tiểu học và hình thức đánh giá theo Thông tư 27.
- *Tên bảng vật lý*: `mon_hoc`

[TABLE: Bảng 2.6. Thiết kế chi tiết bảng mon_hoc]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh môn học tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Tên môn học | `ten_mon` | `nvarchar(100)` | `NULL` | NULL | Ứng dụng kiểm tra không rỗng, không trùng |
| 3 | Hình thức đánh giá | `hinh_thuc_danh_gia` | `varchar(20)` | `NULL` | NULL | Chỉ nhận `diem_nhan_xet` hoặc `chi_nhan_xet` |

#### 2.2.2.6. Bảng cấu hình môn học theo khối

- *Mục đích*: Lưu trữ định mức số tiết chuẩn mỗi tuần và quy định kiểm tra giữa kỳ của từng môn học theo khối lớp và học kỳ.
- *Tên bảng vật lý*: `cau_hinh_mon_khoi`

[TABLE: Bảng 2.7. Thiết kế chi tiết bảng cau_hinh_mon_khoi]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh cấu hình tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã khối lớp áp dụng | `khoi_lop_id` | `int` | `NULL` | FK, NULL | Tham chiếu `khoi_lop(id)` |
| 3 | Mã môn học áp dụng | `mon_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `mon_hoc(id)` |
| 4 | Cờ có bài kiểm tra giữa kỳ | `co_kiem_tra_giua_ky` | `bit` | `NULL` | NULL | Phục vụ kiểm tra và hiển thị bảng điểm |
| 5 | Mã học kỳ áp dụng | `hoc_ky_id` | `int` | `NULL` | FK, NULL | Tham chiếu `hoc_ky(id)` |
| 6 | Số tiết chuẩn mỗi tuần | `so_tiet_tuan` | `smallint` | `NULL` | NULL | Dùng làm chuẩn gợi ý phân công và xếp TKB |

### 2.2.3. Quy trình quản lý

#### 2.2.3.1. Quy trình đăng nhập và phân quyền

Quy trình xác thực cho phép người dùng đăng nhập an toàn vào đúng không gian làm việc theo vai trò, đồng thời cho phép Quản trị viên quản lý danh sách tài khoản trên hệ thống.

***+ Đăng nhập và đăng xuất hệ thống***

[TABLE: Bảng 2.8. Quy trình đăng nhập hệ thống]
| Mục đích | Xác thực danh tính người dùng và điều hướng vào phân hệ đúng với vai trò được phân quyền |
| --- | --- |
| Các bước thực hiện | 1. Người dùng truy cập đường dẫn `/Account/Login` và nhập Tên đăng nhập cùng Mật khẩu (có thể chọn tùy chọn Ghi nhớ đăng nhập).<br>2. Hệ thống kiểm tra tính hợp lệ của biểu mẫu và truy vấn bảng `tai_khoan` theo tên đăng nhập và mật khẩu.<br>3. Nếu tài khoản không tồn tại, sai mật khẩu hoặc có trạng thái `bi_khoa` (`0`), hệ thống hiển thị thông báo lỗi và giữ nguyên trang đăng nhập.<br>4. Nếu hợp lệ, hệ thống truy xuất họ tên hiển thị từ bảng `giao_vien` hoặc `phu_huynh` (nếu có), tạo danh sách Claims gồm mã người dùng, tên đăng nhập, vai trò và cấp Cookie xác thực thời hạn 8 giờ.<br>5. Hệ thống điều hướng về trang đích theo vai trò: `/Admin/Home` (`admin`), `/GiaoVien/Home` (`giao_vien`) hoặc `/PhuHuynh` (`phu_huynh`). Khi nhấn Đăng xuất (`/Account/Logout`), hệ thống hủy Cookie và quay lại trang đăng nhập. |

***+ Thêm mới tài khoản người dùng***

[TABLE: Bảng 2.9. Quy trình thêm mới tài khoản người dùng]
| Mục đích | Tạo mới tài khoản đăng nhập và phân vai trò người dùng trong hệ thống |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên đăng nhập hệ thống và truy cập mục **Phân Quyền & Tài Khoản** (`/Admin/TaiKhoan`).<br>2. Nhấn nút **Thêm Tài Khoản Mới**, nhập tên đăng nhập, mật khẩu, email, số điện thoại, chọn vai trò (`admin`, `giao_vien`, `phu_huynh`) và trạng thái (`hoat_dong` hoặc `bi_khoa`).<br>3. Hệ thống kiểm tra tên đăng nhập và mật khẩu không rỗng, đồng thời kiểm tra tên đăng nhập chưa tồn tại trong bảng `tai_khoan`.<br>4. Nếu hợp lệ, hệ thống gán thời gian tạo `NgayTao`, lưu bản ghi vào CSDL và cập nhật lại danh sách tài khoản. |

***+ Sửa và xóa tài khoản người dùng***: Quy trình sửa và xóa tài khoản được thực hiện tương tự như **Bảng 2.9**, trong đó tại thao tác sửa cho phép giữ nguyên mật khẩu cũ nếu để trống ô mật khẩu mới; tại thao tác xóa hệ thống kiểm tra chặn tự xóa tài khoản đang đăng nhập và chặn xóa nếu tài khoản đang liên kết với `giao_vien`, `phu_huynh`, `ban_tkb` hoặc `phan_cong_giang_day`.

#### 2.2.3.2. Quy trình quản lý năm học

***+ Thêm mới năm học***

[TABLE: Bảng 2.10. Quy trình thêm mới năm học và khởi tạo học kỳ, khung tiết]
| Mục đích | Lưu trữ cấu hình năm học mới và tự động khởi tạo dữ liệu học kỳ cùng 35 khung tiết chuẩn |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên truy cập mục **Năm Học & Học Kỳ** (`/Admin/NamHoc`).<br>2. Nhấn nút **Thêm Cấu Hình Năm Học**, nhập Tên năm học (ví dụ `2026 - 2027`), chọn Học kỳ hiện tại (`1` hoặc `2`) và trạng thái mở khóa.<br>3. Hệ thống kiểm tra tên năm học không rỗng và chưa trùng cặp `(TenNamHoc, HocKyHienTai)`.<br>4. Trong giao dịch CSDL, hệ thống lưu bản ghi `nam_hoc`, đồng thời gọi `EnsureHocKyAndKhungTietAsync` để tự động tạo bản ghi `hoc_ky` và 35 bản ghi `khung_tiet_hoc` chuẩn (Thứ 2–6, Sáng 4 tiết, Chiều 3 tiết) nếu chưa tồn tại.<br>5. Hệ thống xác nhận giao dịch thành công và hiển thị danh sách năm học mới nhất. |

***+ Sửa và xóa thông tin năm học***: Thao tác sửa năm học thực hiện tương tự **Bảng 2.10**, kiểm tra trùng cặp `(TenNamHoc, HocKyHienTai)` với các bản ghi khác và bảo đảm học kỳ tương ứng có đủ 35 khung tiết chuẩn. Thao tác xóa năm học kiểm tra chặt chẽ ràng buộc dữ liệu: chặn xóa nếu đã có `lop_hoc`, `ban_tkb`, `phan_cong_giang_day`, `cau_hinh_mon_khoi` hoặc `gio_ban_giao_vien` liên kết; nếu chưa có dữ liệu ràng buộc, hệ thống tự động dọn sạch các khung tiết và học kỳ rỗng trước khi xóa bản ghi năm học.

#### 2.2.3.3. Quy trình quản lý học kỳ

***+ Khởi tạo và quản lý thông tin học kỳ***: Trong hệ thống hiện tại, học kỳ được quản lý gắn liền với cấu hình năm học; quy trình tạo và cập nhật học kỳ được thực hiện tương tự như **Bảng 2.10**, khác biệt ở chỗ hệ thống tự động phân tích năm bắt đầu từ `TenNamHoc` để sinh mốc ngày mặc định cho Học kỳ 1 (`05/09` đến `15/01` năm sau) hoặc Học kỳ 2 (`16/01` đến `31/05`).

#### 2.2.3.4. Quy trình quản lý khối lớp

***+ Thêm mới, sửa và xóa khối lớp***: Quy trình thêm mới, chỉnh sửa và xóa khối lớp tại `/Admin/KhoiLop` được thực hiện tương tự như **Bảng 2.10**, trong đó thay thế dữ liệu năm học bằng số khối (`SoKhoi`). Điểm khác biệt về điều kiện kiểm tra là hệ thống giới hạn miền giá trị khối lớp tiểu học từ `1` đến `5`, kiểm tra không trùng số khối và tại thao tác xóa sẽ chặn nếu khối lớp đã có `lop_hoc` hoặc `cau_hinh_mon_khoi` liên kết.

#### 2.2.3.5. Quy trình quản lý môn học

***+ Thêm mới, sửa và xóa môn học***: Quy trình thêm mới, chỉnh sửa và xóa môn học tại `/Admin/MonHoc` được thực hiện tương tự như **Bảng 2.10**, trong đó trường nhập liệu gồm tên môn học (`TenMon`) và hình thức đánh giá (`HinhThucDanhGia`). Điều kiện kiểm tra đặc thù là tên môn không được rỗng hoặc trùng lặp (không phân biệt chữ hoa/thường), hình thức đánh giá chỉ chấp nhận `diem_nhan_xet` hoặc `chi_nhan_xet` theo Thông tư 27, và không cho phép xóa môn học nếu đã phát sinh dữ liệu tại `cau_hinh_mon_khoi`, `phan_cong_giang_day`, `danh_gia_mon_hoc` hoặc `thoi_khoa_bieu`.

### 2.2.4. Thiết kế quy trình nghiệp vụ

#### 2.2.4.1. Thiết kế quy trình đăng nhập và phân quyền

Luồng xử lý đăng nhập bắt đầu khi người dùng gửi thông tin xác thực từ biểu mẫu tới `AccountController`. Bộ điều khiển đối chiếu dữ liệu với bảng `tai_khoan` qua `QlhsContext`, xử lý cả nhánh thất bại (sai thông tin hoặc tài khoản bị khóa) lẫn nhánh thành công (nạp Claims, ghi Cookie xác thực và điều hướng đúng Area theo `vai_tro`), như minh họa tại **Hình 2.3**.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\seq_s1_login.png | Hình 2.3. Biểu đồ tuần tự đăng nhập và phân quyền]

#### 2.2.4.2. Thiết kế quy trình quản lý năm học

Luồng xử lý quản lý năm học tại `NamHocController` thực hiện kiểm tra trùng dữ liệu trước khi mở giao dịch SQL Server để lưu bản ghi `nam_hoc` và đồng bộ tự động `hoc_ky` cùng 35 `khung_tiet_hoc` chuẩn, bảo đảm tính toàn vẹn nếu có lỗi phát sinh bằng cơ chế `RollbackAsync`, như thể hiện ở **Hình 2.4**.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\seq_s1_namhoc.png | Hình 2.4. Biểu đồ tuần tự quản lý năm học]

#### 2.2.4.3. Thiết kế quy trình quản lý học kỳ

Biểu đồ tuần tự quản lý học kỳ tương tự như **Hình 2.4**, trong đó bước xử lý phía sau khi lưu năm học thực hiện kiểm tra sự tồn tại của bản ghi `hoc_ky` theo `(NamHocId, SoHocKy)` và tự động khởi tạo ngày bắt đầu, ngày kết thúc cùng bộ khung tiết tương ứng.

#### 2.2.4.4. Thiết kế quy trình quản lý khối lớp

Biểu đồ tuần tự quản lý khối lớp tương tự như **Hình 2.4**. Các thông điệp gọi `NamHocController` và tự động sinh khung tiết được thay thế bằng thao tác gọi `KhoiLopController` kiểm tra miền giá trị `1..5`, kiểm tra trùng `SoKhoi` và kiểm tra ràng buộc `LopHoc`, `CauHinhMonKhoi` trước khi xóa.

#### 2.2.4.5. Thiết kế quy trình quản lý môn học

Biểu đồ tuần tự quản lý môn học tương tự như **Hình 2.4**, trong đó các thông điệp truy xuất và cập nhật dữ liệu được thay thế bằng thao tác trên `MonHocController` và thực thể `MonHoc`, bổ sung bước kiểm tra `HinhThucDanhGia` hợp lệ theo Thông tư 27 và kiểm tra ràng buộc trên bốn bảng liên quan trước khi xóa.

### 2.2.5. Thiết kế giao diện quản lý

#### 2.2.5.1. Thiết kế giao diện đăng nhập

Giao diện đăng nhập (**Hình 2.5**, bản thiết kế minh họa) được bố trí dạng thẻ căn giữa màn hình nền xám nhạt, gồm tiêu đề hệ thống, ô nhập tên đăng nhập, ô nhập mật khẩu, hộp kiểm ghi nhớ đăng nhập, vùng hiển thị thông báo lỗi xác thực và nút **ĐĂNG NHẬP**.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s1_login.png | Hình 2.5. Bản thiết kế giao diện đăng nhập hệ thống]

#### 2.2.5.2. Thiết kế giao diện phân quyền

Giao diện quản lý tài khoản và phân quyền (**Hình 2.6**, bản thiết kế minh họa) sử dụng bố cục chuẩn quản trị gồm thanh thực đơn bên trái, thanh thông tin tài khoản đăng nhập ở góc trên bên phải, nút **Thêm Tài Khoản Mới** và bảng danh sách tài khoản gồm các cột: ID, Tên đăng nhập, Email, Số điện thoại, Vai trò, Trạng thái, Ngày tạo và Thao tác (Sửa, Xóa). Các thao tác thêm và sửa sử dụng hộp thoại (Modal) nhập liệu trực tiếp.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s1_taikhoan.png | Hình 2.6. Bản thiết kế giao diện quản lý tài khoản và phân quyền]

#### 2.2.5.3. Thiết kế giao diện quản lý năm học

Giao diện quản lý năm học (**Hình 2.7**, bản thiết kế minh họa) kế thừa cùng bố cục thanh thực đơn và khu vực tài khoản như **Hình 2.6**, hiển thị nút **Thêm Cấu Hình Năm Học** và bảng dữ liệu gồm các cột: ID, Tên Năm Học, Học Kỳ, Trạng Thái Khóa và Thao tác (Sửa, Xóa).

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s1_namhoc.png | Hình 2.7. Bản thiết kế giao diện quản lý năm học]

#### 2.2.5.4. Thiết kế giao diện quản lý học kỳ

Giao diện quản lý học kỳ được tích hợp trực tiếp trên màn hình quản lý năm học như **Hình 2.7** thông qua cột **Học Kỳ** và danh sách chọn Học kỳ (Học kỳ 1 / Học kỳ 2) trong hộp thoại thêm mới và cập nhật cấu hình năm học.

#### 2.2.5.5. Thiết kế giao diện quản lý khối lớp

Giao diện quản lý khối lớp được thiết kế tương tự như **Hình 2.7**, thay thế nút thêm mới thành **Thêm Khối Lớp Mới** và các cột dữ liệu gồm: ID, Tên Khối (Khối 1 đến Khối 5), Số Lượng Lớp Trực Thuộc và Thao tác (Sửa, Xóa).

#### 2.2.5.6. Thiết kế giao diện quản lý môn học

Giao diện quản lý môn học được thiết kế tương tự như **Hình 2.7**, thay thế nút thêm mới thành **Thêm Môn Học Mới** và các cột dữ liệu gồm: ID, Tên Môn Học, Hình Thức Đánh Giá (Thông tư 27) và Thao tác (Sửa, Xóa).

## 2.3. Sprint 2 – Quản lý lớp học, học sinh, giáo viên

### 2.3.1. Giới thiệu Sprint 2

Sprint 2 được triển khai theo kế hoạch từ ngày **04/11/2026 đến ngày 13/11/2026**, tập trung xây dựng các phân hệ quản lý đối tượng trung tâm của nhà trường gồm lớp học, học sinh và giáo viên. Các nhiệm vụ trọng tâm bao gồm: tổ chức danh sách lớp học gắn với khối lớp, năm học và phân công giáo viên chủ nhiệm kèm khóa chống trùng tên lớp; quản lý hồ sơ học sinh, phân lớp, chuyển lớp và xóa mềm; quản lý hồ sơ giáo viên đồng bộ với cấp tài khoản đăng nhập, gán chuyên môn giảng dạy và đặt lại mật khẩu; đồng thời thiết lập các bảng liên kết phụ huynh – học sinh phục vụ cổng tra cứu của phụ huynh.

Các **Hình 2.8**, **Hình 2.9** và **Hình 2.10** lần lượt mô tả biểu đồ ca sử dụng cho ba phân hệ quản lý lớp học, quản lý học sinh và quản lý giáo viên dành cho Quản trị viên.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\uc_s2_lophoc.png | Hình 2.8. Biểu đồ ca sử dụng quản lý lớp học]

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\uc_s2_hocsinh.png | Hình 2.9. Biểu đồ ca sử dụng quản lý học sinh]

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\uc_s2_giaovien.png | Hình 2.10. Biểu đồ ca sử dụng quản lý giáo viên]

### 2.3.2. Thiết kế dữ liệu

#### 2.3.2.1. Bảng lưu trữ thông tin lớp học

- *Mục đích*: Lưu trữ thông tin lớp học theo khối lớp, năm học và giáo viên chủ nhiệm phụ trách.
- *Tên bảng vật lý*: `lop_hoc`

[TABLE: Bảng 2.11. Thiết kế chi tiết bảng lop_hoc]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh lớp học tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Tên lớp học (ví dụ `1A`, `5B`) | `ten_lop` | `varchar(20)` | `NULL` | NULL | Ứng dụng khóa đồng thời và kiểm tra không trùng trong cùng năm học |
| 3 | Mã khối lớp trực thuộc | `khoi_lop_id` | `int` | `NULL` | FK, NULL | Tham chiếu `khoi_lop(id)` |
| 4 | Mã năm học áp dụng | `nam_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `nam_hoc(id)` |
| 5 | Mã giáo viên chủ nhiệm | `giao_vien_chu_nhiem_id` | `int` | `NULL` | FK, NULL | Tham chiếu `giao_vien(id)` |

#### 2.3.2.2. Bảng lưu trữ thông tin học sinh

- *Mục đích*: Lưu trữ hồ sơ học sinh tiểu học, lớp học hiện tại đang theo học, trạng thái học tập và dấu vết xóa mềm.
- *Tên bảng vật lý*: `hoc_sinh`

[TABLE: Bảng 2.12. Thiết kế chi tiết bảng hoc_sinh]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh học sinh tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã học sinh | `ma_hoc_sinh` | `varchar(50)` | `NULL` | NULL | Chuẩn hóa viết hoa, kiểm tra không trùng khi chưa xóa mềm |
| 3 | Họ và tên học sinh | `ho_ten` | `nvarchar(100)` | `NULL` | NULL | Ứng dụng kiểm tra không rỗng |
| 4 | Ngày sinh | `ngay_sinh` | `date` | `NULL` | NULL | Ngày tháng năm sinh |
| 5 | Giới tính | `gioi_tinh` | `nvarchar(10)` | `NULL` | NULL | Mặc định `Nam` tại ứng dụng nếu bỏ trống |
| 6 | Trạng thái học tập | `trang_thai_hoc` | `varchar(20)` | `NULL` | NULL | Mặc định `dang_hoc` tại ứng dụng |
| 7 | Mã lớp học hiện tại | `lop_hoc_hien_tai_id` | `int` | `NULL` | FK, NULL | Tham chiếu `lop_hoc(id)` |
| 8 | Thời điểm xóa mềm | `ngay_xoa_mem` | `datetime` | `NULL` | NULL | `NULL`: hồ sơ đang hiệu lực |

#### 2.3.2.3. Bảng lưu trữ thông tin giáo viên

- *Mục đích*: Lưu trữ hồ sơ cá nhân giáo viên và liên kết tới tài khoản đăng nhập hệ thống.
- *Tên bảng vật lý*: `giao_vien`

[TABLE: Bảng 2.13. Thiết kế chi tiết bảng giao_vien]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh giáo viên tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã tài khoản liên kết | `tai_khoan_id` | `int` | `NULL` | FK, NULL | Tham chiếu `tai_khoan(id)` |
| 3 | Họ và tên giáo viên | `ho_ten` | `nvarchar(100)` | `NULL` | NULL | Ứng dụng kiểm tra không rỗng |
| 4 | Số Căn cước công dân | `cccd` | `varchar(20)` | `NULL` | NULL | Ứng dụng kiểm tra không trùng nếu có nhập |

#### 2.3.2.4. Bảng chuyên môn giáo viên và môn học

- *Mục đích*: Lưu trữ danh sách các môn học thuộc chuyên môn giảng dạy của từng giáo viên (quan hệ nhiều – nhiều), được khởi tạo bổ sung khi khởi động ứng dụng tại `Program.cs`.
- *Tên bảng vật lý*: `giao_vien_mon_hoc`

[TABLE: Bảng 2.14. Thiết kế chi tiết bảng giao_vien_mon_hoc]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã giáo viên | `giao_vien_id` | `int` | | PK, FK, NOT NULL | Tham chiếu `giao_vien(id)`, `ON DELETE CASCADE` |
| 2 | Mã môn học chuyên môn | `mon_hoc_id` | `int` | | PK, FK, NOT NULL | Tham chiếu `mon_hoc(id)`, `ON DELETE CASCADE` |

#### 2.3.2.5. Bảng lưu trữ thông tin phụ huynh

- *Mục đích*: Lưu trữ hồ sơ phụ huynh học sinh và liên kết tới tài khoản đăng nhập cổng phụ huynh.
- *Tên bảng vật lý*: `phu_huynh`

[TABLE: Bảng 2.15. Thiết kế chi tiết bảng phu_huynh]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh phụ huynh tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã tài khoản liên kết | `tai_khoan_id` | `int` | `NULL` | FK, NULL | Tham chiếu `tai_khoan(id)` |
| 3 | Họ và tên phụ huynh | `ho_ten` | `nvarchar(100)` | `NULL` | NULL | Hiển thị trên cổng phụ huynh |

#### 2.3.2.6. Bảng liên kết phụ huynh và học sinh

- *Mục đích*: Xác định mối quan hệ giữa phụ huynh và các học sinh là con em nhằm kiểm soát phạm vi dữ liệu được phép tra cứu.
- *Tên bảng vật lý*: `phu_huynh_hoc_sinh`

[TABLE: Bảng 2.16. Thiết kế chi tiết bảng phu_huynh_hoc_sinh]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh liên kết tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã phụ huynh | `phu_huynh_id` | `int` | `NULL` | FK, NULL | Tham chiếu `phu_huynh(id)` |
| 3 | Mã học sinh liên kết | `hoc_sinh_id` | `int` | `NULL` | FK, NULL | Tham chiếu `hoc_sinh(id)` |

### 2.3.3. Quy trình quản lý

#### 2.3.3.1. Quy trình quản lý lớp học

***+ Thêm mới lớp học và phân công giáo viên chủ nhiệm***

[TABLE: Bảng 2.17. Quy trình thêm mới lớp học và phân công giáo viên chủ nhiệm]
| Mục đích | Tạo mới lớp học thuộc khối và năm học xác định, đồng thời gán giáo viên chủ nhiệm |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên truy cập mục **Lớp Học & Phân Lớp** (`/Admin/LopHoc`), có thể lọc danh sách theo Năm học hoặc Khối lớp.<br>2. Nhấn **Thêm Lớp Học Mới**, nhập Tên lớp, chọn Năm học, Khối lớp và Giáo viên chủ nhiệm (tùy chọn).<br>3. Hệ thống kiểm tra tính tồn tại của Năm học, Khối lớp và Giáo viên chủ nhiệm được chọn.<br>4. Trong giao dịch CSDL, hệ thống gọi `AppLockService` xin khóa độc quyền theo khóa `LopHoc_{NamHocId}_{TenLop}` trong 5 giây để chống thao tác trùng đồng thời.<br>5. Hệ thống kiểm tra tên lớp chưa tồn tại trong cùng năm học; nếu hợp lệ thì lưu bản ghi `lop_hoc`, xác nhận giao dịch và tải lại danh sách kèm sĩ số học sinh đang học. |

***+ Sửa và xóa lớp học***: Thao tác cập nhật thông tin lớp học và thay đổi giáo viên chủ nhiệm thực hiện tương tự **Bảng 2.17**, kiểm tra trùng tên lớp với các lớp khác trong cùng năm học. Thao tác xóa lớp học kiểm tra chặt chẽ bốn nhóm ràng buộc: chặn xóa nếu lớp đang có học sinh chưa xóa mềm, đã có tiết trong `thoi_khoa_bieu`, đã có `phan_cong_giang_day`, đã có dữ liệu `diem_danh` hoặc đã có kết quả đánh giá.

#### 2.3.3.2. Quy trình quản lý học sinh

***+ Thêm mới, chỉnh sửa và phân lớp học sinh***: Quy trình thêm mới và cập nhật hồ sơ học sinh tại `/Admin/HocSinh` được thực hiện tương tự như **Bảng 2.17**, khác biệt ở dữ liệu đầu vào gồm mã học sinh (được chuẩn hóa viết hoa `ToUpper()`), họ tên, giới tính (mặc định `Nam`), ngày sinh, trạng thái học (mặc định `dang_hoc`) và lớp học hiện tại (`LopHocHienTaiId` dùng cho phân lớp và chuyển lớp). Hệ thống kiểm tra mã học sinh không được trùng trong tập các học sinh chưa bị xóa mềm (`NgayXoaMem == null`).

***+ Xóa mềm hồ sơ học sinh***

[TABLE: Bảng 2.18. Quy trình xóa mềm hồ sơ học sinh]
| Mục đích | Ẩn hồ sơ học sinh khỏi danh sách hoạt động mà vẫn bảo toàn dữ liệu lịch sử điểm danh và đánh giá liên quan |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên truy cập mục **Hồ Sơ Học Sinh** (`/Admin/HocSinh`), sử dụng bộ lọc theo Năm học, Khối, Lớp, Trạng thái hoặc ô tìm kiếm theo mã/tên để định vị học sinh.<br>2. Nhấn biểu tượng **Xóa** trên dòng học sinh tương ứng và xác nhận thao tác trên hộp thoại cảnh báo.<br>3. Hệ thống kiểm tra hồ sơ tồn tại và chưa bị xóa mềm trước đó, sau đó gán `NgayXoaMem = DateTime.Now` thay vì xóa vật lý khỏi bảng `hoc_sinh`.<br>4. Cập nhật bản ghi xuống CSDL và làm mới danh sách học sinh hiển thị. |

#### 2.3.3.3. Quy trình quản lý giáo viên

***+ Thêm mới giáo viên kèm cấp tài khoản và chuyên môn***

[TABLE: Bảng 2.19. Quy trình thêm mới giáo viên kèm cấp tài khoản và chuyên môn]
| Mục đích | Tạo hồ sơ giáo viên đồng thời khởi tạo tài khoản đăng nhập mặc định và lưu danh sách môn chuyên môn giảng dạy |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên truy cập mục **Giáo Viên & Phân Công** (`/Admin/GiaoVien`).<br>2. Nhấn **Thêm Giáo Viên & Cấp Tài Khoản Mới**, nhập họ tên, số CCCD, tên đăng nhập, số điện thoại, email và đánh dấu các môn học chuyên môn.<br>3. Hệ thống kiểm tra họ tên và tên đăng nhập không rỗng, kiểm tra trùng `TenDangNhap` trong bảng `tai_khoan` và kiểm tra trùng `Cccd` trong bảng `giao_vien` (nếu có nhập).<br>4. Trong giao dịch CSDL, hệ thống tạo bản ghi `tai_khoan` với `VaiTro = "giao_vien"`, `TrangThai = "hoat_dong"` và mật khẩu mặc định `"123456"`; tiếp theo tạo bản ghi `giao_vien` gắn với `TaiKhoanId` vừa sinh và thêm các bản ghi `giao_vien_mon_hoc` tương ứng.<br>5. Xác nhận giao dịch và thông báo tạo giáo viên thành công. |

***+ Sửa thông tin và xóa giáo viên***: Thao tác cập nhật hồ sơ giáo viên cho phép chỉnh sửa họ tên, CCCD, tên đăng nhập, thông tin liên hệ và đồng bộ lại danh sách chuyên môn trong `giao_vien_mon_hoc` (không thay đổi mật khẩu tại màn hình sửa). Thao tác xóa chặn xóa nếu giáo viên đang làm chủ nhiệm lớp, đã có phân công giảng dạy, đã có tiết thời khóa biểu hoặc đã thực hiện điểm danh; nếu không vướng ràng buộc thì xóa đồng thời hồ sơ `giao_vien` và `tai_khoan` liên kết trong một giao dịch.

***+ Đặt lại mật khẩu giáo viên***

[TABLE: Bảng 2.20. Quy trình đặt lại mật khẩu tài khoản giáo viên]
| Mục đích | Khôi phục mật khẩu đăng nhập của giáo viên về giá trị mặc định khi giáo viên quên mật khẩu |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên chọn nút **Đặt lại mật khẩu** trên dòng thông tin của giáo viên tại danh sách giáo viên.<br>2. Xác nhận yêu cầu trên hộp thoại hiển thị tên giáo viên và tên đăng nhập tương ứng.<br>3. Hệ thống kiểm tra sự tồn tại của giáo viên và tài khoản liên kết, gán lại `MatKhauHash = "123456"` và lưu thay đổi vào bảng `tai_khoan`. |

### 2.3.4. Thiết kế quy trình nghiệp vụ

#### 2.3.4.1. Thiết kế quy trình quản lý lớp học

Biểu đồ tuần tự quản lý lớp học tương tự như **Hình 2.4**, khác biệt ở việc `LopHocController` sử dụng dịch vụ `IAppLockService` xin khóa giao dịch theo tên lớp và năm học trước khi kiểm tra trùng và ghi dữ liệu vào bảng `lop_hoc`.

#### 2.3.4.2. Thiết kế quy trình quản lý học sinh

Biểu đồ tuần tự quản lý học sinh tương tự như **Hình 2.4**, trong đó `HocSinhController` tiếp nhận bộ lọc đa tiêu chí hoặc dữ liệu hồ sơ học sinh, kiểm tra trùng `MaHocSinh` trong tập `NgayXoaMem == null` và thực hiện cập nhật cờ `NgayXoaMem` khi xóa mềm.

#### 2.3.4.3. Thiết kế quy trình quản lý giáo viên

**Hình 2.11** mô tả luồng tuần tự đặc thù của nghiệp vụ thêm mới giáo viên tại `GiaoVienController`, thể hiện sự phối hợp đồng bộ ba bảng `tai_khoan`, `giao_vien` và `giao_vien_mon_hoc` trong cùng một giao dịch CSDL.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\seq_s2_giaovien.png | Hình 2.11. Biểu đồ tuần tự thêm mới giáo viên kèm tài khoản và chuyên môn]

### 2.3.5. Thiết kế giao diện quản lý

#### 2.3.5.1. Thiết kế giao diện quản lý lớp học

Giao diện quản lý lớp học (**Hình 2.12**, bản thiết kế minh họa) bổ sung khu vực bộ lọc theo Năm học và Khối lớp phía trên bảng danh sách, hiển thị các cột: ID, Tên Lớp, Khối, Năm Học, Giáo Viên Chủ Nhiệm, Sĩ Số và Thao tác.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s2_lophoc.png | Hình 2.12. Bản thiết kế giao diện quản lý lớp học]

#### 2.3.5.2. Thiết kế giao diện quản lý học sinh

Giao diện quản lý học sinh (**Hình 2.13**, bản thiết kế minh họa) trang bị thanh lọc nhiều điều kiện gồm Năm học, Khối lớp, Lớp học, Trạng thái học và ô tìm kiếm theo Mã/Tên học sinh, cùng bảng dữ liệu gồm: Mã HS, Họ Và Tên, Giới Tính, Ngày Sinh, Trạng Thái Học, Lớp Hiện Tại, Khối / Năm Học và Thao tác.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s2_hocsinh.png | Hình 2.13. Bản thiết kế giao diện quản lý hồ sơ học sinh]

#### 2.3.5.3. Thiết kế giao diện quản lý giáo viên

Giao diện quản lý giáo viên (**Hình 2.14**, bản thiết kế minh họa) bổ sung ô tìm kiếm đa trường (tên, CCCD, tên đăng nhập, số điện thoại, môn chuyên môn) và hiển thị các cột: STT, Họ Và Tên, Số CCCD, Tên Đăng Nhập, Mật Khẩu/Đặt lại mật khẩu, Thông Tin Liên Hệ, Chuyên Môn, Lớp Chủ Nhiệm và Thao tác.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s2_giaovien.png | Hình 2.14. Bản thiết kế giao diện quản lý hồ sơ giáo viên]

## 2.4. Sprint 3 – Quản lý thời khóa biểu

### 2.4.1. Giới thiệu Sprint 3

Sprint 3 được triển khai theo kế hoạch từ ngày **14/11/2026 đến ngày 20/11/2026**, giải quyết bài toán cốt lõi và có độ phức tạp cao nhất của hệ thống là quản lý phân công giảng dạy và xếp thời khóa biểu tự động cho trường tiểu học. Các công việc chính trong Sprint 3 bao gồm: xây dựng phân hệ phân công giảng dạy theo học kỳ, thiết lập cấu hình điều kiện đợt xếp (`CauHinhDotXepModel`), kiểm tra hợp lệ và chốt bản chụp đầu vào bất biến (`DauVaoTkbSnapshot`), cài đặt bộ giải lập trình ràng buộc bằng thư viện Google OR-Tools CP-SAT (`TimetableSolverService`), hỗ trợ tinh chỉnh lịch nháp bằng thao tác kéo thả hoặc xếp lại phần còn lại, triển khai quy trình gửi giáo viên xác nhận bản nháp trước khi duyệt và công bố chính thức, cũng như hỗ trợ giáo viên và phụ huynh tra cứu lịch học theo quyền hạn.

**Hình 2.15** mô tả biểu đồ ca sử dụng tổng thể cho phân hệ quản lý thời khóa biểu với sự tham gia của cả ba tác nhân: Quản trị viên, Giáo viên và Phụ huynh.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\uc_s3_tkb.png | Hình 2.15. Biểu đồ ca sử dụng quản lý thời khóa biểu]

### 2.4.2. Thiết kế dữ liệu

#### 2.4.2.1. Bảng phân công giảng dạy

- *Mục đích*: Lưu trữ thông tin phân công giáo viên dạy môn học cho từng lớp trong học kỳ kèm định mức số tiết/tuần và khoảng ngày hiệu lực.
- *Tên bảng vật lý*: `phan_cong_giang_day`

[TABLE: Bảng 2.21. Thiết kế chi tiết bảng phan_cong_giang_day]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh phân công tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã giáo viên giảng dạy | `giao_vien_id` | `int` | `NULL` | FK, NULL | Tham chiếu `giao_vien(id)` |
| 3 | Mã lớp học được phân công | `lop_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `lop_hoc(id)` |
| 4 | Mã môn học giảng dạy | `mon_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `mon_hoc(id)` |
| 5 | Mã học kỳ áp dụng | `hoc_ky_id` | `int` | `NULL` | FK, NULL | Tham chiếu `hoc_ky(id)` |
| 6 | Số tiết giảng dạy mỗi tuần | `so_tiet_tuan` | `smallint` | `NULL` | NULL | Ứng dụng giới hạn từ `1` đến `15` |
| 7 | Ngày bắt đầu hiệu lực | `tu_ngay` | `date` | `NULL` | NULL | Mặc định lấy từ học kỳ |
| 8 | Ngày kết thúc hiệu lực | `den_ngay` | `date` | `NULL` | NULL | Mặc định lấy từ học kỳ |
| 9 | Trạng thái xác nhận phân công | `trang_thai_xac_nhan` | `varchar(24)` | `NULL` | NULL | Ví dụ `DA_XAC_NHAN`, `CAN_DIEU_CHINH` |
| 10 | Mã tài khoản người phản hồi | `nguoi_phan_hoi_id` | `int` | `NULL` | FK, NULL | Tham chiếu `tai_khoan(id)` |
| 11 | Thời điểm phản hồi | `ngay_phan_hoi` | `datetime2(0)` | `NULL` | NULL | |
| 12 | Ý kiến phản hồi phân công | `y_kien` | `nvarchar(500)` | `NULL` | NULL | |

#### 2.4.2.2. Bảng khung tiết học

- *Mục đích*: Lưu trữ cấu trúc 35 khung tiết học chuẩn trong tuần của từng học kỳ (từ Thứ Hai đến Thứ Sáu, buổi sáng 4 tiết, buổi chiều 3 tiết) kèm khung giờ thực tế để kiểm tra chồng chéo thời gian.
- *Tên bảng vật lý*: `khung_tiet_hoc`

[TABLE: Bảng 2.22. Thiết kế chi tiết bảng khung_tiet_hoc]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh khung tiết tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã học kỳ | `hoc_ky_id` | `int` | `NULL` | FK, NULL | Tham chiếu `hoc_ky(id)` |
| 3 | Thứ trong tuần (`2..6`) | `thu_trong_tuan` | `tinyint` | `NULL` | NULL | `2`: Thứ Hai đến `6`: Thứ Sáu |
| 4 | Buổi học | `buoi_hoc` | `varchar(10)` | `NULL` | NULL | `SANG` hoặc `CHIEU` |
| 5 | Số thứ tự tiết trong buổi | `tiet_hoc` | `tinyint` | `NULL` | NULL | Sáng `1..4`, Chiều `1..3` |
| 6 | Giờ bắt đầu tiết học | `gio_bat_dau` | `time(0)` | `NULL` | NULL | Dùng kiểm tra giao nhau giờ thực |
| 7 | Giờ kết thúc tiết học | `gio_ket_thuc` | `time(0)` | `NULL` | NULL | Dùng kiểm tra giao nhau giờ thực |

#### 2.4.2.3. Bảng giờ bận giáo viên

- *Mục đích*: Lưu trữ các khung tiết bận của giáo viên (bắt buộc tránh hoặc nguyện vọng ưu tiên tránh) làm đầu vào cho bộ giải xếp lịch.
- *Tên bảng vật lý*: `gio_ban_giao_vien`

[TABLE: Bảng 2.23. Thiết kế chi tiết bảng gio_ban_giao_vien]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh giờ bận tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã giáo viên | `giao_vien_id` | `int` | `NULL` | FK, NULL | Tham chiếu `giao_vien(id)` |
| 3 | Mã khung tiết bận | `khung_tiet_id` | `int` | `NULL` | FK, NULL | Tham chiếu `khung_tiet_hoc(id)` |
| 4 | Cờ bắt buộc tránh | `bat_buoc` | `bit` | `NULL` | NULL | `1`: ràng buộc cứng, `0`: phạt mềm `10` điểm |
| 5 | Ghi chú lý do bận | `ghi_chu` | `nvarchar(300)` | `NULL` | NULL | |

#### 2.4.2.4. Bảng phiên bản thời khóa biểu

- *Mục đích*: Quản lý các phiên bản thời khóa biểu theo học kỳ, lưu trữ cấu hình điều kiện đợt xếp, bản chụp đầu vào bất biến, trạng thái quy trình, dấu vết chốt/duyệt/công bố và báo cáo kết quả xếp lịch.
- *Tên bảng vật lý*: `ban_tkb`

[TABLE: Bảng 2.24. Thiết kế chi tiết bảng ban_tkb]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh bản TKB tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã học kỳ | `hoc_ky_id` | `int` | `NULL` | FK, NULL | Tham chiếu `hoc_ky(id)` |
| 3 | Số thứ tự phiên bản | `so_phien_ban` | `int` | `NULL` | NULL | Tự tăng theo học kỳ |
| 4 | Ngày bắt đầu áp dụng | `tu_ngay` | `date` | `NULL` | NULL | |
| 5 | Ngày kết thúc áp dụng | `den_ngay` | `date` | `NULL` | NULL | |
| 6 | Trạng thái bản TKB | `trang_thai` | `varchar(24)` | `NULL` | NULL | `NHAP_DAU_VAO`, `DA_XAC_NHAN`, `DANG_XEP`, `XEP_THAT_BAI`, `LICH_NHAP`, `CHO_GV_XAC_NHAN`, `DA_DUYET`, `DA_CONG_BO`, `NGUNG_AP_DUNG` |
| 7 | Cấu hình đợt xếp (JSON) | `dieu_kien_json` | `nvarchar(max)` | `NULL` | NULL | Lưu `CauHinhDotXepModel` |
| 8 | Bản chụp đầu vào bất biến (JSON) | `dau_vao_da_chot_json` | `nvarchar(max)` | `NULL` | NULL | Lưu `DauVaoTkbSnapshot` |
| 9 | Mã tài khoản người chốt đầu vào | `nguoi_chot_id` | `int` | `NULL` | FK, NULL | Tham chiếu `tai_khoan(id)` |
| 10 | Thời điểm chốt đầu vào | `ngay_chot` | `datetime2(0)` | `NULL` | NULL | |
| 11 | Mã tài khoản người duyệt | `nguoi_duyet_id` | `int` | `NULL` | FK, NULL | Tham chiếu `tai_khoan(id)` |
| 12 | Thời điểm duyệt bản TKB | `ngay_duyet` | `datetime2(0)` | `NULL` | NULL | |
| 13 | Mã tài khoản người công bố | `nguoi_cong_bo_id` | `int` | `NULL` | FK, NULL | Tham chiếu `tai_khoan(id)` |
| 14 | Thời điểm công bố | `ngay_cong_bo` | `datetime2(0)` | `NULL` | NULL | |
| 15 | Báo cáo kết quả xếp lịch | `bao_cao_xep_lich` | `nvarchar(max)` | `NULL` | NULL | Ghi trạng thái bộ giải, điểm phạt hoặc lý do thất bại |

#### 2.4.2.5. Bảng xác nhận bản TKB của giáo viên

- *Mục đích*: Lưu trữ trạng thái phản hồi và ý kiến góp ý chỉnh sửa của từng giáo viên đối với bản TKB nháp trước khi duyệt, được đảm bảo tồn tại khi khởi động ứng dụng tại `Program.cs`.
- *Tên bảng vật lý*: `ban_tkb_xac_nhan_gv`

[TABLE: Bảng 2.25. Thiết kế chi tiết bảng ban_tkb_xac_nhan_gv]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã bản thời khóa biểu | `ban_tkb_id` | `int` | | PK, FK, NOT NULL | Tham chiếu `ban_tkb(id)`, `ON DELETE CASCADE` |
| 2 | Mã giáo viên phản hồi | `giao_vien_id` | `int` | | PK, FK, NOT NULL | Tham chiếu `giao_vien(id)`, `ON DELETE CASCADE` |
| 3 | Trạng thái xác nhận | `trang_thai` | `varchar(24)` | `'CHO_XAC_NHAN'` | NOT NULL | `CHO_XAC_NHAN`, `DA_XAC_NHAN`, `CAN_DIEU_CHINH` |
| 4 | Ý kiến hoặc đề nghị sửa | `y_kien` | `nvarchar(500)` | `NULL` | NULL | Bắt buộc nhập nếu `CAN_DIEU_CHINH` |
| 5 | Thời điểm giáo viên phản hồi | `ngay_phan_hoi` | `datetime2(0)` | `NULL` | NULL | |

#### 2.4.2.6. Bảng chi tiết thời khóa biểu

- *Mục đích*: Lưu trữ từng tiết học đã được xếp (gồm các tiết môn học và các tiết Chào cờ, Sinh hoạt lớp) thuộc một phiên bản TKB.
- *Tên bảng vật lý*: `thoi_khoa_bieu`

[TABLE: Bảng 2.26. Thiết kế chi tiết bảng thoi_khoa_bieu]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh tiết học tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã lớp học | `lop_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `lop_hoc(id)` |
| 3 | Mã môn học | `mon_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `mon_hoc(id)` |
| 4 | Mã giáo viên giảng dạy | `giao_vien_id` | `int` | `NULL` | FK, NULL | Tham chiếu `giao_vien(id)` |
| 5 | Mã phiên bản TKB | `ban_tkb_id` | `int` | `NULL` | FK, NULL | Tham chiếu `ban_tkb(id)` |
| 6 | Mã phân công giảng dạy | `phan_cong_id` | `int` | `NULL` | FK, NULL | Tham chiếu `phan_cong_giang_day(id)`; `NULL` với Chào cờ/Sinh hoạt lớp |
| 7 | Mã khung tiết học | `khung_tiet_id` | `int` | `NULL` | FK, NULL | Tham chiếu `khung_tiet_hoc(id)` |

### 2.4.3. Quy trình quản lý

#### 2.4.3.1. Quy trình phân công giảng dạy

***+ Thêm mới, sửa và xóa phân công giảng dạy***

[TABLE: Bảng 2.27. Quy trình quản lý phân công giảng dạy]
| Mục đích | Thiết lập phân công giáo viên phụ trách giảng dạy môn học cho lớp học theo học kỳ làm đầu vào cho bài toán xếp thời khóa biểu |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên truy cập mục **Phân Công Giảng Dạy** (`/Admin/PhanCong`), chọn Học kỳ và sử dụng các bộ lọc Lớp học, Giáo viên hoặc Môn học.<br>2. Nhấn **Thêm Phân Công Giảng Dạy**, chọn Lớp học và Môn học; hệ thống tự động gọi `GetSoTietChuan` để gợi ý số tiết chuẩn từ bảng `cau_hinh_mon_khoi` và gợi ý giáo viên chủ nhiệm của lớp.<br>3. Chọn Giáo viên phụ trách (hiển thị kèm chuyên môn từ `giao_vien_mon_hoc`), nhập số tiết/tuần (`1..15`) và khoảng ngày hiệu lực (`TuNgay <= DenNgay`).<br>4. Hệ thống kiểm tra chưa tồn tại phân công trùng cặp `(HocKyId, LopHocId, MonHocId)` và lưu bản ghi với `TrangThaiXacNhan = "DA_XAC_NHAN"`.<br>5. Khi chỉnh sửa, cho phép đổi giáo viên, số tiết/tuần hoặc ngày hiệu lực; khi xóa, hệ thống chặn xóa nếu phân công đã được sử dụng trong bảng `thoi_khoa_bieu`. |

#### 2.4.3.2. Quy trình thiết lập điều kiện, chốt đầu vào và xếp thời khóa biểu tự động

***+ Khởi tạo phiên bản, kiểm tra điều kiện, chốt đầu vào và chạy bộ giải CP-SAT***

[TABLE: Bảng 2.28. Quy trình thiết lập điều kiện, chốt đầu vào và xếp thời khóa biểu tự động]
| Mục đích | Kiểm chứng tính nhất quán dữ liệu đầu vào, đóng băng bản chụp bất biến và chạy bộ giải CP-SAT để sinh lịch nháp |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên truy cập mục **Lập Thời Khóa Biểu** (`/Admin/ThoiKhoaBieu`), nhấn **Tạo Bản TKB** để khởi tạo phiên bản mới theo học kỳ (`SoPhienBan` tự tăng, trạng thái `NHAP_DAU_VAO`).<br>2. Mở hộp thoại cấu hình đợt xếp để chọn danh sách lớp, giáo viên tham gia, buổi học áp dụng, định mức tiết tối thiểu/tối đa theo ngày và tuần, ngày bắt buộc học, giờ nghỉ cố định/ô cấm/ô tránh của lớp, quy tắc tính Chào cờ và Sinh hoạt lớp vào môn Hoạt động trải nghiệm, sau đó lưu vào `dieu_kien_json`.<br>3. Nhấn **Kiểm tra** (`ValidatePreCheck`) để hệ thống rà soát: sự đầy đủ của 35 khung tiết và không chồng giờ thực; sự tồn tại của tiết Chào cờ (tiết 1 sáng Thứ Hai) và Sinh hoạt lớp (tiết cuối Thứ Sáu); giáo viên chủ nhiệm từng lớp; tính đầy đủ phân công theo cấu hình khối; sức chứa ô khả dụng sau khi trừ ô cấm nghỉ; và cảnh báo quá tải số tiết của giáo viên (gồm cả lịch lớp ngoài nhóm đã công bố).<br>4. Nhấn **Chốt đầu vào** (`ChotDauVao`): hệ thống chạy lại kiểm tra hợp lệ, chụp toàn bộ khung tiết, phân công, giờ bận, cấu hình và lịch ngoài nhóm thành `DauVaoTkbSnapshot` lưu vào `dau_vao_da_chot_json`, chuyển trạng thái sang `DA_XAC_NHAN`.<br>5. Nhấn **Xếp TKB tự động** (`AutoSchedule`): hệ thống chuyển sang `DANG_XEP`, dựng mô hình `CpModel` và gọi `CpSolver` giải trong tối đa 30 giây. Nếu trạng thái là `Optimal` hoặc `Feasible`, lưu toàn bộ tiết môn học cùng 2 tiết cố định Chào cờ và Sinh hoạt lớp vào `thoi_khoa_bieu` và chuyển sang `LICH_NHAP`; nếu `Infeasible` hoặc hết thời gian, chuyển sang `XEP_THAT_BAI` và ghi chi tiết vào `bao_cao_xep_lich`. |

#### 2.4.3.3. Quy trình tinh chỉnh nháp, xác nhận giáo viên, duyệt và công bố thời khóa biểu

***+ Kéo thả tinh chỉnh, lấy ý kiến giáo viên, duyệt và công bố chính thức***

[TABLE: Bảng 2.29. Quy trình tinh chỉnh nháp, gửi xác nhận giáo viên, duyệt và công bố TKB]
| Mục đích | Cho phép điều chỉnh linh hoạt các tiết trên bản nháp, thu thập xác nhận từ giáo viên và công bố bản TKB chính thức không gây xung đột |
| --- | --- |
| Các bước thực hiện | 1. Ở trạng thái `LICH_NHAP` hoặc `CHO_GV_XAC_NHAN`, Quản trị viên có thể kéo thả tiết học giữa các ô trong lớp hoặc đưa ra danh sách Chưa xếp (`UpdateDraftSlot`), hoặc nhấn **Giải lại phần còn lại** (`ReSolveRemaining`) để khóa các tiết hiện có vào `LockedSlots` và để CP-SAT xếp các tiết còn thiếu.<br>2. Quản trị viên nhấn **Gửi GV XN** (`GuiGvXacNhan`): hệ thống tạo bản ghi `ban_tkb_xac_nhan_gv` (`CHO_XAC_NHAN`) cho toàn bộ giáo viên có tiết dạy trong bản nháp và chuyển trạng thái bản TKB sang `CHO_GV_XAC_NHAN`.<br>3. Giáo viên vào mục Thời khóa biểu chuyển sang chế độ bản nháp để phản hồi `DA_XAC_NHAN` hoặc `CAN_DIEU_CHINH` (bắt buộc nhập ý kiến). Với giáo viên quá hạn chưa phản hồi, Quản trị viên có thể dùng thao tác xác nhận thay.<br>4. Quản trị viên nhấn **Duyệt** (`DuyetBanTkb`): hệ thống chặn duyệt nếu còn giáo viên yêu cầu `CAN_DIEU_CHINH` hoặc có phân công bị thiếu tiết so với `DauVaoTkbSnapshot`; nếu đạt, cập nhật `TrangThai = DA_DUYET`.<br>5. Quản trị viên nhấn **Công bố** (`CongBo`): trong giao dịch có khóa `School_Publish_Tkb`, hệ thống tự động thu hẹp `DenNgay` hoặc chuyển `NGUNG_AP_DUNG` đối với các bản đã công bố trước đó bị giao thời gian cho các lớp trong phạm vi đợt này, rồi đặt bản hiện tại thành `DA_CONG_BO`. |

#### 2.4.3.4. Quy trình tra cứu thời khóa biểu theo quyền hạn

***+ Tra cứu thời khóa biểu giảng dạy và lịch học***

[TABLE: Bảng 2.30. Quy trình tra cứu thời khóa biểu của Giáo viên và Phụ huynh]
| Mục đích | Cho phép giáo viên xem lịch giảng dạy cá nhân và phụ huynh xem lịch học chính thức của con em |
| --- | --- |
| Các bước thực hiện | 1. Giáo viên truy cập `/GiaoVien/ThoiKhoaBieu` (mặc định hiển thị bản `DA_CONG_BO` đang hiệu lực, hoặc chuyển sang chế độ bản nháp khi có bản `CHO_GV_XAC_NHAN`). Hệ thống lọc các tiết theo `GiaoVienId` và trình bày dạng ma trận Thứ 2–6, Sáng/Chiều.<br>2. Phụ huynh truy cập `/PhuHuynh/ThoiKhoaBieu`, chọn học sinh cần xem trong danh sách các con liên kết (`PhuHuynhHocSinh`). Hệ thống kiểm tra quyền sở hữu phụ huynh – học sinh và chỉ truy vấn bản TKB ở trạng thái `DA_CONG_BO` đang có hiệu lực đối với lớp của học sinh đó. |

### 2.4.4. Thiết kế quy trình nghiệp vụ

#### 2.4.4.1. Thiết kế mô hình bài toán và ràng buộc xếp thời khóa biểu CP-SAT

Trong `TimetableSolverService`, bài toán xếp thời khóa biểu được mô hình hóa dưới dạng bài toán thỏa mãn và tối ưu ràng buộc (Constraint Programming) sử dụng bộ giải **CP-SAT** của thư viện `Google.OrTools.Sat` (không sử dụng mô hình trí tuệ nhân tạo hay học máy).

- **Biến quyết định**: Với mỗi phân công `pc` thuộc bản chụp đầu vào và mỗi khung tiết hợp lệ `s` thuộc các buổi có học, bộ giải tạo biến nhị phân `BoolVar` ký hiệu `x[pc, s] ∈ {0, 1}`, mang giá trị `1` nếu phân công `pc` được xếp vào khung tiết `s` và `0` nếu ngược lại.
- **Mười nhóm ràng buộc cứng (bắt buộc thỏa mãn)**:
  1. *Khóa tiết cố định*: Không xếp bất kỳ phân công môn học thông thường nào vào tiết đầu Thứ Hai (Chào cờ) và tiết cuối Thứ Sáu (Sinh hoạt lớp).
  2. *Đủ định mức tiết/tuần*: Tổng số tiết được xếp `∑ x[pc, s]` theo mọi khung tiết `s` phải bằng đúng `pc.SoTietTuan` (đã tự động trừ 1 hoặc 2 tiết nếu bật cờ tính Chào cờ / Sinh hoạt lớp vào môn Hoạt động trải nghiệm).
  3. *Không trùng tiết của lớp học*: Tại mỗi khung tiết (và giữa các cặp khung tiết bị giao nhau về giờ thực `overlappingSlots`), mỗi lớp chỉ học tối đa 1 tiết.
  4. *Không trùng tiết của giáo viên*: Tại mỗi khung tiết (và các cặp khung tiết giao giờ thực), mỗi giáo viên dạy tối đa 1 lớp; riêng tại tiết Sinh hoạt lớp, giáo viên đang làm GVCN của bất kỳ lớp nào trong nhóm không được xếp dạy lớp khác; tiết Chào cờ không tính trùng vì là hoạt động tập thể.
  5. *Giờ bận bắt buộc của giáo viên*: Mọi bản ghi `gio_ban_giao_vien` có `bat_buoc = true` ép `x[pc, s] = 0`.
  6. *Tránh trùng lịch ngoài nhóm đã công bố*: Đối với giáo viên có dạy các lớp khác ngoài đợt xếp tại các bản `DA_CONG_BO` giao thời gian áp dụng, mọi khung tiết trùng giờ thực đều bị khóa `x[pc, s] = 0`.
  7. *Ô cấm nghỉ của lớp*: Các ô đánh dấu `LaOCam = true` trong `ONghiLops` bị khóa `x[pc, s] = 0`.
  8. *Giới hạn tiết theo ngày của từng môn*: Tổng số tiết của một phân công trong cả ngày (cộng cả sáng và chiều) không vượt quá `MaxTietNgay`; nếu ngày đó thuộc `NgayBatBuocHoc` thì phải có ít nhất `max(1, MinTietNgay)` tiết; nếu không thuộc ngày bắt buộc và `MinTietNgay > 0`, hệ thống dùng biến phụ `hasLessonInDay` để bảo đảm ngày nào có xếp môn thì số tiết phải đạt tối thiểu `MinTietNgay`.
  9. *Giới hạn tải ngày và ngày nghỉ cố định của giáo viên*: Khóa toàn bộ khung tiết thuộc `NgayNghiCoDinh` và ràng buộc tổng tiết dạy trong một ngày của giáo viên ≤ `MaxTietNgay` (mặc định 7 tiết).
  10. *Tiết khóa thủ công (`LockedSlots`)*: Khi giải lại phần còn lại, các tiết đã xếp sẵn được cố định `x[pc, s] = 1`.
- **Ràng buộc mềm và hàm mục tiêu**: Bộ giải thiết lập biến phạt nguyên `IntVar` và gọi `model.Minimize(LinearExpr.Sum(softPenalties))` để tối thiểu hóa tổng điểm phạt gồm: **10 điểm** cho mỗi tiết rơi vào giờ bận nguyện vọng (`bat_buoc = false`) của giáo viên và **5 điểm** cho mỗi tiết rơi vào ô muốn tránh (`LaOCam = false`) của lớp học.
- **Xử lý trạng thái kết quả**: Hệ thống tách bạch rõ trường hợp thành công (`CpSolverStatus.Optimal` hoặc `CpSolverStatus.Feasible` chuyển sang `LICH_NHAP` kèm `PenaltyScore`) với hai trường hợp thất bại (`XEP_THAT_BAI`): *bài toán vô nghiệm* (`CpSolverStatus.Infeasible`, do xung đột giữa định mức tiết, giới hạn ngày, giờ bận bắt buộc hoặc ô khóa) và *hết thời gian giải* (`maxTimeInSeconds` mặc định 30 giây mà chưa tìm được nghiệm hợp lệ).

#### 2.4.4.2. Thiết kế quy trình chốt đầu vào và chạy bộ giải xếp lịch

**Hình 2.16** minh họa luồng tương tác tuần tự giữa Quản trị viên, `ThoiKhoaBieuController`, `TimetableSolverService`, bộ giải `CpSolver` và `QlhsContext` trong hai bước liên tiếp: chốt bản chụp đầu vào và chạy xếp lịch tự động.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\seq_s3_solve_tkb.png | Hình 2.16. Biểu đồ tuần tự chốt đầu vào và xếp thời khóa biểu tự động]

#### 2.4.4.3. Thiết kế quy trình tinh chỉnh nháp, xác nhận giáo viên và công bố

**Hình 2.17** minh họa luồng xử lý từ lúc tinh chỉnh kéo thả tiết nháp (có kiểm tra xung đột hai chiều khi hoán đổi hai ô và khóa hai ô Chào cờ, Sinh hoạt lớp), gửi bản nháp lấy ý kiến giáo viên, duyệt bản TKB cho tới thao tác công bố chính thức.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\seq_s3_confirm_publish_tkb.png | Hình 2.17. Biểu đồ tuần tự tinh chỉnh nháp, xác nhận giáo viên và công bố TKB]

### 2.4.5. Thiết kế giao diện quản lý

#### 2.4.5.1. Thiết kế giao diện quản lý phân công giảng dạy

Giao diện quản lý phân công giảng dạy được thiết kế tương tự như **Hình 2.13** về bố cục bộ lọc đầu trang (lọc theo Học kỳ, Lớp học, Giáo viên, Môn học), bổ sung 4 thẻ thống kê tổng quan phía trên bảng (Tổng phân công, Tổng số tiết/tuần, Số lớp đã phân công, Số giáo viên tham gia) và bảng dữ liệu gồm các cột: Lớp, Môn Học, Giáo Viên Phụ Trách, Số Tiết/Tuần, Hiệu Lực và Thao tác.

#### 2.4.5.2. Thiết kế giao diện lập và điều chỉnh thời khóa biểu

Giao diện lập thời khóa biểu (**Hình 2.18**, bản thiết kế minh họa) bố trí thanh công cụ quy trình theo đúng trình tự nghiệp vụ ở phía trên (Tạo Bản TKB, Cấu hình, Kiểm tra, Chốt đầu vào, Xếp TKB tự động, Gửi GV XN, Duyệt, Công bố), tiếp theo là thanh chọn phiên bản TKB và chế độ xem (Theo Lớp hoặc Theo Giáo viên), bên dưới là lưới thời khóa biểu Thứ 2 đến Thứ 6 chia hai buổi Sáng (4 tiết) và Chiều (3 tiết), đánh dấu khóa cố định tại tiết Chào cờ và Sinh hoạt lớp.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s3_tkb.png | Hình 2.18. Bản thiết kế giao diện lập và điều chỉnh thời khóa biểu]

## 2.5. Sprint 4 – Quản lý chuyên cần

### 2.5.1. Giới thiệu Sprint 4

Sprint 4 được thực hiện theo kế hoạch từ ngày **21/11/2026 đến ngày 24/11/2026**, hoàn thiện quy trình điểm danh, theo dõi chuyên cần hằng ngày và tổng hợp tình hình đi học của học sinh. Các công việc chính bao gồm: xây dựng chức năng điểm danh theo ngày dành riêng cho giáo viên chủ nhiệm (cập nhật từng học sinh, điểm danh cả lớp, hủy bản ghi điểm danh, xem thống kê cảnh báo chuyên cần của lớp); xây dựng màn hình giám sát, lọc 3 góc nhìn (theo ngày, thống kê khoảng thời gian, lịch sử) và xuất báo cáo CSV cho Quản trị viên; và hoàn thiện chức năng xem lịch sử chuyên cần kèm gửi đơn xin nghỉ học cho Phụ huynh.

**Hình 2.19** mô tả biểu đồ ca sử dụng phân hệ quản lý chuyên cần với sự phân quyền rõ ràng giữa Giáo viên, Quản trị viên và Phụ huynh.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\uc_s4_chuyencan.png | Hình 2.19. Biểu đồ ca sử dụng quản lý chuyên cần]

### 2.5.2. Thiết kế dữ liệu

#### 2.5.2.1. Bảng lưu trữ thông tin điểm danh

- *Mục đích*: Lưu trữ trạng thái chuyên cần theo ngày của từng học sinh trong lớp học và ghi nhận đơn xin nghỉ học do phụ huynh gửi.
- *Tên bảng vật lý*: `diem_danh`

[TABLE: Bảng 2.31. Thiết kế chi tiết bảng diem_danh]
| STT | Diễn giải | Tên trường | Kiểu | Mặc định | Ràng buộc | Ghi chú |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Mã định danh điểm danh tự tăng | `id` | `int` | `IDENTITY(1,1)` | PK, NOT NULL | Khóa chính |
| 2 | Mã học sinh | `hoc_sinh_id` | `int` | `NULL` | FK, NULL | Tham chiếu `hoc_sinh(id)` |
| 3 | Mã lớp học tại thời điểm ghi nhận | `lop_hoc_id` | `int` | `NULL` | FK, NULL | Tham chiếu `lop_hoc(id)` |
| 4 | Ngày điểm danh | `ngay_diem_danh` | `date` | `NULL` | NULL | Đơn vị điểm danh theo ngày |
| 5 | Trạng thái chuyên cần | `trang_thai` | `varchar(20)` | `NULL` | NULL | `co_mat`, `nghi_co_phep`, `nghi_khong_phep` (chuẩn hóa từ `co_phep`/`khong_phep`) |
| 6 | Mã giáo viên chủ nhiệm chốt sổ | `giao_vien_chot_id` | `int` | `NULL` | FK, NULL | Tham chiếu `giao_vien(id)`; `NULL` nếu là đơn xin nghỉ từ phụ huynh |
| 7 | Thời điểm cập nhật | `thoi_gian_cap_nhat` | `datetime` | `NULL` | NULL | Gán `DateTime.Now` khi lưu |

### 2.5.3. Quy trình quản lý

#### 2.5.3.1. Quy trình điểm danh đầu buổi và cập nhật chuyên cần của giáo viên chủ nhiệm

Trong hệ thống thực tế, đơn vị điểm danh là **theo ngày** (`ngay_diem_danh`), xác định danh sách học sinh từ bảng `hoc_sinh` có `LopHocHienTaiId == selectedLopId`, `TrangThaiHoc == "dang_hoc"` và `NgayXoaMem == null`. Quyền thao tác điểm danh (cập nhật, điểm danh cả lớp, hủy bản ghi) chỉ cấp cho **Giáo viên chủ nhiệm** của chính lớp đó; giáo viên bộ môn chỉ xem được lớp được phân công giảng dạy. Ba trạng thái chuyên cần chuẩn hóa là `co_mat`, `nghi_co_phep` và `nghi_khong_phep`.

***+ Điểm danh từng học sinh, điểm danh cả lớp và hủy bản ghi***

[TABLE: Bảng 2.32. Quy trình điểm danh đầu buổi của giáo viên chủ nhiệm]
| Mục đích | Ghi nhận và cập nhật trạng thái chuyên cần hằng ngày cho học sinh thuộc lớp chủ nhiệm |
| --- | --- |
| Các bước thực hiện | 1. Giáo viên đăng nhập và truy cập mục **Quản Lý Chuyên Cần** (`/GiaoVien/DiemDanh`), chọn lớp và ngày điểm danh (mặc định là ngày hiện tại).<br>2. Hệ thống kiểm tra danh sách lớp có quyền truy cập và xác định cờ `LaGvcn` (chỉ hiển thị các nút thao tác khi đúng là giáo viên chủ nhiệm của lớp).<br>3. Giáo viên nhấn chọn trạng thái **Có mặt**, **Có phép** hoặc **Không phép** cho từng học sinh (`CapNhat`), hoặc nhấn **Điểm danh cả lớp Có mặt** (`DiemDanhCaLop`, hỗ trợ chỉ điền học sinh chưa điểm danh hoặc ghi đè toàn lớp), hoặc nhấn **Hủy** (`XoaBanGhi`).<br>4. Hệ thống kiểm tra ngày điểm danh không lớn hơn ngày hiện tại, kiểm tra trạng thái hợp lệ và xác minh `LaGiaoVienChuNhiemAsync(gv.Id, lopHocId)`.<br>5. Sử dụng `AppLockService` xin khóa đồng thời trước khi thêm mới hoặc cập nhật bản ghi trong bảng `diem_danh` (tránh trùng bản ghi cùng học sinh và ngày), ghi nhận `GiaoVienChotId` và `ThoiGianCapNhat`, sau đó trả về kết quả cập nhật cho giao diện. |

#### 2.5.3.2. Quy trình giám sát, thống kê chuyên cần và xuất báo cáo của quản trị viên

Cần phân biệt rõ chức năng thống kê chuyên cần trong **Sprint 4** (tập trung vào số liệu điểm danh theo ngày, khoảng thời gian và từng học sinh) với phân hệ Thống kê tổng hợp toàn trường ngoài phạm vi Sprint 1–4. Ở phân hệ này, Quản trị viên chỉ giữ vai trò giám sát, thống kê và xuất báo cáo, không điểm danh thay giáo viên chủ nhiệm.

***+ Giám sát, lọc thống kê chuyên cần và xuất tệp CSV***

[TABLE: Bảng 2.33. Quy trình giám sát và xuất báo cáo chuyên cần của quản trị viên]
| Mục đích | Theo dõi tiến độ điểm danh toàn trường theo ngày, tổng hợp chuyên cần theo khoảng thời gian và xuất báo cáo CSV |
| --- | --- |
| Các bước thực hiện | 1. Quản trị viên truy cập mục **Quản Lý Chuyên Cần** (`/Admin/ChuyenCan`).<br>2. Lựa chọn bộ lọc Năm học, Khối lớp, Lớp học, Ngày điểm danh hoặc khoảng thời gian (`TuNgay` – `DenNgay`), Trạng thái hoặc từ khóa tìm kiếm Mã/Tên học sinh.<br>3. Chuyển đổi giữa ba tab dữ liệu: **Theo ngày** (tổng hợp sĩ số, tỷ lệ có mặt, số lớp hoàn tất điểm danh và danh sách chi tiết từng học sinh), **Thống kê** (tổng hợp số buổi có mặt, có phép, không phép và cảnh báo học sinh nghỉ nhiều), và **Lịch sử** (tối đa 300 bản ghi gần nhất).<br>4. Nhấn **Xuất báo cáo CSV** (`ExportCsv`) để tải tệp `BaoCaoChuyenCan_yyyyMMdd_yyyyMMdd.csv` mã hóa UTF-8 BOM phục vụ lưu trữ và báo cáo. |

#### 2.5.3.3. Quy trình theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh

***+ Tra cứu lịch sử chuyên cần và gửi đơn xin nghỉ học***

[TABLE: Bảng 2.34. Quy trình theo dõi chuyên cần và gửi đơn xin nghỉ của phụ huynh]
| Mục đích | Cho phép phụ huynh theo dõi tình hình đi học của con theo tháng/năm và gửi thông báo xin nghỉ học trực tuyến |
| --- | --- |
| Các bước thực hiện | 1. Phụ huynh truy cập mục **Chuyên Cần Điểm Danh** (`/PhuHuynh/DiemDanh`), chọn học sinh (nếu có nhiều con) và chọn Tháng/Năm cần xem.<br>2. Hệ thống kiểm tra quyền liên kết tại `phu_huynh_hoc_sinh`, hiển thị tổng số buổi Có mặt, Nghỉ có phép, Nghỉ không phép, tỷ lệ chuyên cần và bảng lịch sử chi tiết từng ngày.<br>3. Khi cần xin nghỉ cho con, phụ huynh nhấn **Gửi Đơn Xin Nghỉ Học**, chọn ngày nghỉ và nhập lý do (`XinNghiHoc`).<br>4. Hệ thống kiểm tra lý do không rỗng, ngày xin nghỉ không ở quá khứ (`targetDate >= today`) và học sinh chưa được điểm danh `co_mat` trong ngày đó.<br>5. Hệ thống lưu hoặc cập nhật bản ghi trong bảng `diem_danh` với `TrangThai = "nghi_co_phep"` và `GiaoVienChotId = null` để đánh dấu đơn do phụ huynh gửi giúp giáo viên chủ nhiệm nhận biết. |

### 2.5.4. Thiết kế quy trình nghiệp vụ

#### 2.5.4.1. Thiết kế quy trình điểm danh và kiểm soát trùng lặp dữ liệu

**Hình 2.20** mô tả biểu đồ tuần tự nghiệp vụ điểm danh của giáo viên chủ nhiệm tại `DiemDanhController`, làm nổi bật hai lớp kiểm soát quan trọng: kiểm tra điều kiện nghiệp vụ (không cho phép điểm danh ngày tương lai, chỉ GVCN của lớp mới có quyền chốt) và khóa đồng thời bằng `sp_getapplock` theo khóa `DiemDanh_{hocSinhId}_{ngay}` để bảo đảm mỗi học sinh trong một ngày chỉ tồn tại một bản ghi cập nhật nhất quán.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\uml\seq_s4_diemdanh.png | Hình 2.20. Biểu đồ tuần tự điểm danh chuyên cần của giáo viên chủ nhiệm]

#### 2.5.4.2. Thiết kế quy trình tổng hợp chuyên cần và xử lý đơn xin nghỉ

Ở luồng tổng hợp chuyên cần (`Admin/ChuyenCan` và tab Thống kê tại `GiaoVien/DiemDanh`), hệ thống chuẩn hóa mọi giá trị trạng thái thông qua hàm `NormalizeStatus` (ánh xạ `co_phep` về `nghi_co_phep`, `khong_phep` về `nghi_khong_phep`) rồi nhóm theo từng học sinh trong khoảng `TuNgay` – `DenNgay`. Tỷ lệ chuyên cần được tính theo công thức: `Tỉ lệ (%) = (Số buổi có mặt / Tổng buổi ghi nhận) × 100%` (làm tròn 1 chữ số thập phân) và tự động gắn cờ cảnh báo khi `SoBuoiKhongPhep >= 2` hoặc tổng số buổi nghỉ `(SoBuoiCoPhep + SoBuoiKhongPhep) >= 4`.

Ở luồng xử lý đơn xin nghỉ của phụ huynh (`PhuHuynhController.XinNghiHoc`), hệ thống xác minh mối quan hệ cha/mẹ – học sinh qua bảng `phu_huynh_hoc_sinh`, chặn đơn cho ngày đã qua (`targetDate < today`) và chặn ghi đè nếu giáo viên đã điểm danh `co_mat` trong ngày đó. Bản ghi xin nghỉ được lưu trực tiếp vào `diem_danh` với `giao_vien_chot_id = null` giúp giáo viên chủ nhiệm và quản trị viên phân biệt được trạng thái *"Phụ huynh gửi đơn"* với bản ghi đã được giáo viên chủ nhiệm xác nhận trực tiếp.

### 2.5.5. Thiết kế giao diện quản lý

#### 2.5.5.1. Thiết kế giao diện điểm danh dành cho giáo viên chủ nhiệm

Giao diện điểm danh dành cho giáo viên chủ nhiệm (**Hình 2.21**, bản thiết kế minh họa) bố trí thanh chọn lớp chủ nhiệm, chọn ngày và hai tab (**Điểm danh**, **Thống kê**), kèm các nút điểm danh nhanh cả lớp, 4 thẻ tóm tắt số lượng (Có mặt, Nghỉ có phép, Nghỉ không phép, Chưa điểm danh) và bảng danh sách học sinh với nhóm nút thao tác trực tiếp trên từng dòng.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s4_diemdanh_gv.png | Hình 2.21. Bản thiết kế giao diện điểm danh lớp học của giáo viên chủ nhiệm]

#### 2.5.5.2. Thiết kế giao diện giám sát và thống kê chuyên cần dành cho quản trị viên

Giao diện giám sát chuyên cần của Quản trị viên (**Hình 2.22**, bản thiết kế minh họa) gồm bộ lọc đa tiêu chí, nút **Xuất báo cáo CSV**, 5 thẻ chỉ số tổng quan toàn phạm vi lọc và 3 tab hiển thị dữ liệu (**Theo ngày**, **Thống kê**, **Lịch sử**) với bảng tổng hợp theo từng lớp gồm cột Lớp, GV Chủ Nhiệm, Sĩ Số, Có Mặt, Có Phép, Không Phép, Chưa ĐD, Tỉ Lệ và Trạng Thái Sổ.

[IMAGE: d:\File\QLHS\BaoCao\report_workspace\images\mockups\mock_s4_chuyencan_admin.png | Hình 2.22. Bản thiết kế giao diện giám sát và thống kê chuyên cần của quản trị viên]
