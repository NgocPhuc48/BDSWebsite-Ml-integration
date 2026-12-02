# Nhà Tốt — Website Bất Động Sản Tích Hợp ML & SocialBot (Playwright)

Ứng dụng ASP.NET Core MVC (.NET 8) phục vụ đăng tin, tìm kiếm bất động sản tại **Nghệ An & Hà Tĩnh**, theo dõi **Bẫy giá**, tích hợp trực tiếp **Tool Cào Dữ Liệu Facebook & TikTok (Playwright chạy ngầm)** và định giá BĐS bằng Machine Learning.

## Công nghệ sử dụng

- **.NET 8**, ASP.NET Core MVC / Razor Views, Entity Framework Core (MySQL `Pomelo.EntityFrameworkCore.MySql`).
- **Bootstrap 5**, Chart.js, Leaflet, Google Maps Geocoding API (kèm fallback OpenStreetMap Nominatim).
- **Microsoft Playwright (.NET)** tích hợp trong Admin SocialBot (chạy ẩn headless, không cần đăng nhập):
  - **Tool Cào Facebook (`/Admin/SocialBot/ToolCaoDuLieu`)**: tự tìm & quét các Group BĐS công khai qua SSR + `/api/graphql`, hỗ trợ cấu hình **Số bài / lần** và **Số nhóm** (`0 = KGH`).
  - **Tool Cào TikTok (`/Admin/SocialBot/ToolCaoTikTok`)**: đọc caption + lời thoại video (ASR WebVTT) + chữ trên khung hình để bóc tách 6 cột BĐS (`0 = KGH`).
- **ML Pipeline**: hồi quy Ridge (`RidgeLogPrice-v1`) viết thuần C#.
- **`ToolCaoTikTok/`**: bản console độc lập 1 file của Tool Cào TikTok (xem [ToolCaoTikTok/README.md](ToolCaoTikTok/README.md)).

## Chạy nhanh ứng dụng (Windows)

```powershell
dotnet restore NhaTot.sln
dotnet build NhaTot.sln --no-restore
dotnet run --project NhaTot.Web/NhaTot.Web.csproj
```

- Tài khoản Admin mặc định (tự tạo khi database `nhatot` mới/trống): **`admin@nhatot.vn`** / **`123456`**.
- Khi khởi động, `SocialBotSchemaInitializer` tự động tạo bảng (nếu chưa có), đồng bộ các cột `GiaRaoVND`, `GiaMinVND`, `GiaMaxVND` trong bảng `DuLieuThuThap` và 5 danh mục chuẩn `LoaiBDS` (`Đất nền`, `Nhà`, `Căn hộ`, `Chung cư`, `Biệt thự`).

## Kiểm thử

```powershell
dotnet run --project tests/ExtractionChecks
dotnet run --project tests/ValuationChecks
dotnet run --project tests/BayGiaBindingChecks
dotnet run --project tests/SocialBotViewChecks
dotnet run --project tests/SetupChecks
```
