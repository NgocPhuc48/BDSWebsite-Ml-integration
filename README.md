# Nhà Tốt — Website Bất Động Sản Tích Hợp ML & Crawler Tự Vận Hành

Ứng dụng ASP.NET Core MVC (.NET 8) phục vụ đăng tin, tìm kiếm bất động sản tại **Nghệ An & Hà Tĩnh**, theo dõi **Bẫy giá**, thu thập dữ liệu công khai bằng **Crawler C# (`HttpClient`)**, nạp bài tìm mua MXH, ghép tin hai chiều và gửi email thông báo qua **SMTP**. Mã nguồn chính nằm trong thư mục `NhaTot/`.

## Công nghệ sử dụng

- **.NET 8**, ASP.NET Core MVC / Razor Views, Entity Framework Core (SQL Server & MySQL `Pomelo.EntityFrameworkCore.MySql`).
- **Bootstrap 5**, Chart.js, Leaflet, Google Maps Geocoding API (kèm fallback OpenStreetMap Nominatim).
- **Crawler C# tự vận hành**: worker nền (`CrawlScheduleWorker`) chạy hoàn toàn không phụ thuộc Apify hay token ngoài, đọc các nguồn web công khai được phép trong `NguonDuLieu` (kiểm soát tên miền, giới hạn tần suất, chống trùng theo nguồn/URL chuẩn).
- **Ghép hai chiều & Giao email**: ghép tin cho người mua (Bẫy giá, kiểm tra DB trước khi xếp lịch quét với cooldown 15 phút) và chủ tin bán (nhu cầu `DEMAND` MXH đã duyệt), lưu giao dịch `MatchResults` + `EmailOutbox` và gửi qua SMTP (`Smtp` env/user-secrets).
- **ML Pipeline**: hồi quy Ridge (`RidgeLogPrice-v1`) viết thuần C#, huấn luyện và đánh giá trực tiếp trong ứng dụng.

## Chức năng chính

| Phân hệ | Mô tả chức năng |
| --- | --- |
| **Người dùng & Gói dịch vụ** | Đăng ký/đăng nhập, đăng và quản lý tin BĐS, lưu tin yêu thích, ví điểm, gói dịch vụ (`GoiDichVuNguoiDung`), đặt lịch hẹn tư vấn |
| **Bẫy giá** | Đặt mục tiêu săn BĐS theo khu vực (Nghệ An / Hà Tĩnh), loại BĐS (`Đất nền`, `Nhà`, `Căn hộ`, `Chung cư`, `Biệt thự`), ngân sách và diện tích; tìm trong toàn bộ dữ liệu đã duyệt trước khi xếp hàng đợi quét nền; nhận thông báo email khi bật opt-in |
| **Định giá AI** | Ước tính giá rao từ mô hình ML đạt chuẩn hoặc từ tập tin so sánh cùng khu vực |
| **SocialBot & Crawler C#** | Quản lý nguồn công khai (`NguonDuLieu`), **Quét ngay** (`/Admin/SocialBot/ToolCaoDuLieu`), **Lịch thu thập** (`/Admin/SocialBot/LichCao`), nhật ký lượt quét `CrawlRuns` / `CrawlJobs` và nạp bài tìm mua MXH |
| **Tiền xử lý & Kiểm duyệt** | Bóc tách địa bàn Nghệ An/Hà Tĩnh, SĐT, diện tích, khoảng giá (`GiaMinVND`/`GiaMaxVND`) tách biệt với giá cụ thể (`GiaRaoVND`), giữ bước duyệt Admin trước khi ghép tin |
| **MLOps** | Huấn luyện, quản lý phiên bản mô hình, đánh giá MAE / RMSE / R² / MAPE và tự động kích hoạt khi đạt ngưỡng |

## Hướng dẫn cài đặt & chạy ứng dụng

### 1. Chuẩn bị cơ sở dữ liệu & cấu hình SMTP

- Cài đặt **.NET 8 SDK** và **SQL Server** (hoặc **MySQL 8.0+**; xem lược đồ đầy đủ tại `CSDL.txt` ở thư mục gốc repo).
- Cấu hình chuỗi kết nối trong `NhaTot/NhaTot.Web/appsettings.json` (hoặc biến môi trường `ConnectionStrings__DefaultConnection`).
- Cấu hình SMTP qua biến môi trường hoặc `dotnet user-secrets` (`Smtp:Host`, `Smtp:Port`, `Smtp:UseTls`, `Smtp:UseStartTls`, `Smtp:Username`, `Smtp:Password`, `Smtp:FromAddress`, `Smtp:FromName`). Ứng dụng vẫn khởi động bình thường khi chưa cấu hình SMTP.
- *(Tùy chọn)* Điền khóa Google Maps vào `"GoogleMaps": { "ApiKey": "..." }` trong `appsettings.json` để tra cứu tỉnh từ địa chỉ (nếu để trống hệ thống tự dùng OpenStreetMap Nominatim).

### 2. Build và chạy Website

Mở terminal tại thư mục `NhaTot/`:

```powershell
dotnet restore NhaTot.sln
dotnet build NhaTot.sln --no-restore
dotnet run --project NhaTot.Web/NhaTot.Web.csproj
```

- Địa chỉ mặc định: `http://localhost:5000` (hoặc `https://localhost:7153`).
- Khi khởi động, `SocialBotSchemaInitializer` tự động đồng bộ các bảng/cột mới (`CrawlRuns`, `CrawlJobs`, `MatchResults`, `EmailOutbox`, `GoiDichVuNguoiDung`, `GiaRaoVND`, `LichCaoDuLieu`, chuẩn hóa 5 danh mục `LoaiBDS`) trên cả SQL Server và MySQL, đồng thời đưa lịch Apify cũ (nếu có) về trạng thái `DISABLED_LEGACY`.

## Quy trình thu thập & kiểm duyệt

1. Vào **Admin → SocialBot** (`/Admin/SocialBot`), cấu hình các nguồn web công khai được phép (`ACTIVE`).
2. Dùng **Quét ngay** (`/Admin/SocialBot/ToolCaoDuLieu`) hoặc bật **Lịch thu thập** (`/Admin/SocialBot/LichCao`) để crawler C# thu thập và chống trùng vào `DuLieuThuThap`.
3. Vào **Dữ liệu đã thu thập** (`/Admin/SocialBot/DuLieu`) để kiểm duyệt bài trước khi kích hoạt ghép tin và thông báo email cho người mua / chủ tin bán.

Chi tiết mô hình định giá: [Kế hoạch mô hình Định giá](NhaTot/NhaTot.Web/VALUATION_PLAN.md).

## Chạy bộ kiểm thử

Từ thư mục `NhaTot/`:

```powershell
dotnet run --project tests/ExtractionChecks
dotnet run --project tests/ValuationChecks
dotnet run --project tests/BayGiaBindingChecks
dotnet run --project tests/SocialBotViewChecks
dotnet run --project tests/SetupChecks
```

Kiểm thử nâng cấp schema trên DB thử nghiệm riêng:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=localhost;Database=NhaTot_Test;Trusted_Connection=True;TrustServerCertificate=True;"
dotnet run --project tests/SetupChecks -- --database
```

## Cấu trúc thư mục

```text
CSDL.txt                Lược đồ cơ sở dữ liệu & dữ liệu khởi tạo chuẩn (Nghệ An & Hà Tĩnh)
NhaTot/
├── NhaTot.Domain/      Entities (DuLieuThuThap, CrawlRun, CrawlJob, MatchResult, EmailOutbox...) và NhaTotDbContext
├── NhaTot.Web/         Ứng dụng MVC chính, Areas/Admin/SocialBot, Sql/, Services Crawler/Matching/Email/ML
├── tests/              Các project kiểm tra bóc tách, định giá, binding, view và schema
└── NhaTot.sln          Solution .NET 8
```
