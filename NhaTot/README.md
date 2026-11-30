# Nhà Tốt — Website Bất Động Sản Tích Hợp ML & Crawler Tự Vận Hành

Ứng dụng ASP.NET Core MVC (.NET 8) phục vụ đăng tin, tìm kiếm bất động sản tại **Nghệ An & Hà Tĩnh**, theo dõi **Bẫy giá**, thu thập dữ liệu công khai bằng **Crawler C# (`HttpClient`)**, nạp bài tìm mua MXH, ghép hai chiều và gửi thông báo qua **SMTP**.

## Công nghệ sử dụng

- **.NET 8**, ASP.NET Core MVC / Razor Views, Entity Framework Core (SQL Server & MySQL `Pomelo.EntityFrameworkCore.MySql`).
- **Bootstrap 5**, Chart.js, Leaflet, Google Maps Geocoding API (kèm fallback OpenStreetMap Nominatim).
- **Crawler C# tự vận hành**: `CrawlScheduleWorker` + `IPublicWebCrawlerService` (`HttpClient`) quét theo lịch và theo yêu cầu từ các nguồn web công khai được phép cấu hình trong `NguonDuLieu`, có `CrawlJobs` (cooldown 15 phút) và nhật ký `CrawlRuns`.
- **Ghép hai chiều & SMTP Outbox**: `MatchResults` + `EmailOutbox` ghi trong cùng giao dịch với khóa chống trùng và worker gửi email qua SMTP cấu hình từ biến môi trường / `dotnet user-secrets`.
- **ML Pipeline**: hồi quy Ridge (`RidgeLogPrice-v1`) viết thuần C#.

## Chạy nhanh ứng dụng

```powershell
dotnet restore NhaTot.sln
dotnet build NhaTot.sln --no-restore
dotnet run --project NhaTot.Web/NhaTot.Web.csproj
```

- Truy cập `http://localhost:5000` → đăng nhập Admin → **SocialBot** → **Quét ngay** (`/Admin/SocialBot/ToolCaoDuLieu`) hoặc **Lịch thu thập** (`/Admin/SocialBot/LichCao`).
- Khi khởi động, `SocialBotSchemaInitializer` tự động đồng bộ schema tương thích cả SQL Server và MySQL (`CrawlRuns`, `CrawlJobs`, `MatchResults`, `EmailOutbox`, `GoiDichVuNguoiDung`, `GiaRaoVND`, các cột mở rộng) và 5 danh mục chuẩn `LoaiBDS` (`Đất nền`, `Nhà`, `Căn hộ`, `Chung cư`, `Biệt thự`).

## Kiểm thử

```powershell
dotnet run --project tests/ExtractionChecks
dotnet run --project tests/ValuationChecks
dotnet run --project tests/BayGiaBindingChecks
dotnet run --project tests/SocialBotViewChecks
dotnet run --project tests/SetupChecks
```

Để kiểm thử khởi tạo & nâng cấp trên DB thử nghiệm riêng (không dùng DB production):

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=localhost;Database=NhaTot_Test;Trusted_Connection=True;TrustServerCertificate=True;"
dotnet run --project tests/SetupChecks -- --database
```
