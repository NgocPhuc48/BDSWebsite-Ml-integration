# Nhà Tốt — Website Bất Động Sản Tích Hợp ML & SocialBot (Playwright)

Ứng dụng ASP.NET Core MVC (.NET 8) phục vụ đăng tin, tìm kiếm bất động sản tại **Nghệ An & Hà Tĩnh**, theo dõi **Bẫy giá**, tích hợp trực tiếp **Tool Cào Dữ Liệu Facebook & TikTok chạy ngầm bằng Playwright** (không cần đăng nhập) và định giá BĐS bằng Machine Learning. Mã nguồn chính nằm trong thư mục `NhaTot/`.

## Công nghệ sử dụng

- **.NET 8**, ASP.NET Core MVC / Razor Views, Entity Framework Core (MySQL `Pomelo.EntityFrameworkCore.MySql`).
- **Bootstrap 5**, Chart.js, Leaflet, Google Maps Geocoding API (kèm fallback OpenStreetMap Nominatim).
- **Microsoft Playwright (.NET)** tích hợp trực tiếp trong Admin SocialBot (chạy ẩn headless, không cần đăng nhập):
  - **Tool Cào Facebook (`FacebookPlaywrightService`)**: tự động tìm & quét các Group BĐS công khai theo khu vực và từ khóa, bắt trực tiếp dữ liệu SSR & `/api/graphql` để lấy trọn vẹn nội dung bài viết, hỗ trợ cấu hình **Số bài / lần** và **Số nhóm** (`0 = không giới hạn`).
  - **Tool Cào TikTok (`TikTokPlaywrightService`)**: bắt gói JSON tìm kiếm, tự động tải phụ đề giọng nói tiếng Việt (ASR WebVTT), đọc sticker/OCR khung hình video, đối chiếu giá giữa Tiêu đề và Nội dung video, hỗ trợ mở rộng truy vấn đa khu vực (`0 = không giới hạn`).
- **ML Pipeline**: hồi quy Ridge (`RidgeLogPrice-v1`) viết thuần C#, huấn luyện và đánh giá trực tiếp trong ứng dụng.
- **`NhaTot/ToolCaoTikTok`**: bản console độc lập 1 file của Tool Cào TikTok (tùy chọn).

## Chức năng chính

| Phân hệ | Mô tả chức năng |
| --- | --- |
| **Người dùng** | Đăng ký/đăng nhập, đăng và quản lý tin BĐS, lưu tin yêu thích, ví điểm, đặt lịch hẹn tư vấn |
| **Bẫy giá** | Đặt mục tiêu săn BĐS theo khu vực (Nghệ An / Hà Tĩnh), loại BĐS (`Đất nền`, `Nhà`, `Căn hộ`, `Chung cư`, `Biệt thự`), ngân sách và diện tích; gợi ý tin khớp từ cả tin nội bộ lẫn bài Facebook/TikTok đã duyệt |
| **Định giá AI** | Ước tính giá rao từ mô hình ML đạt chuẩn hoặc từ tập tin so sánh cùng khu vực |
| **Tool Cào Facebook** | Tích hợp tại `/Admin/SocialBot/ToolCaoDuLieu`: chọn khu vực (`Nghệ An` / `Hà Tĩnh`), số bài / lần (`0 = KGH`), số nhóm (`0 = KGH`), 6 nút từ khóa nhanh (`mua bán nhà`, `mua bán đất`, `mua bất động sản`, `thuê nhà`, `thuê đất`, `thuê bất động sản`), mặc định chỉ giữ bài bóc tách được Giá và lưu nóng sang CSDL |
| **Tool Cào TikTok** | Tích hợp tại `/Admin/SocialBot/ToolCaoTikTok`: tự động đọc caption + lời thoại video (ASR) + chữ trên khung hình để bóc tách 6 cột BĐS, mặc định chỉ giữ video bóc tách được Giá và lưu nóng sang CSDL |
| **Tiền xử lý & Kiểm duyệt** | Lọc bỏ tin rác/hình sự/lừa đảo/hỏi đáp, xóa icon/emoji rác, chuẩn hóa địa chỉ sạch (`Khối/Xóm`, `Đường/Quốc lộ`, `Phường/Xã`, `Huyện/TP`), giải mã SĐT bị che, quy đổi khoảng giá viết tắt (`1 tỷ 7xx` → `GiaMinVND = 1,701,000,000`, `GiaMaxVND = 1,799,000,000`) tách biệt với giá cụ thể (`GiaRaoVND`) |
| **MLOps** | Huấn luyện, quản lý phiên bản mô hình, đánh giá MAE / RMSE / R² / MAPE và tự động kích hoạt khi đạt ngưỡng |

---

## Hướng dẫn cài đặt & chạy ứng dụng

### Cách 1: Chạy trên máy cục bộ (Windows)

**1. Yêu cầu môi trường**
- **.NET 8 SDK** và **MySQL 8.0+** (đang chạy ở cổng `3306`, database `nhatot`).
- Đã cài **Google Chrome** hoặc **Microsoft Edge** (Playwright tự nhận diện để chạy ẩn).
- Kiểm tra chuỗi kết nối trong `NhaTot/NhaTot.Web/appsettings.json` (mặc định: `Server=localhost;Port=3306;Database=nhatot;User=root;Password=123456;`).

**2. Clone nhánh `toolsinweb`, build và chạy**
```powershell
git clone -b toolsinweb --single-branch https://github.com/NgocPhuc48/BDSWebsite-Ml-integration.git
cd BDSWebsite-Ml-integration\NhaTot
dotnet restore NhaTot.sln
dotnet build NhaTot.sln --no-restore
dotnet run --project NhaTot.Web/NhaTot.Web.csproj
```

- Khi khởi động trên database `nhatot` mới/trống, `SocialBotSchemaInitializer` sẽ **tự động tạo toàn bộ bảng**, 5 loại BĐS chuẩn, dữ liệu tỉnh/phường Nghệ An & Hà Tĩnh và tài khoản Admin mặc định (**`admin@nhatot.vn`** / **`123456`**).

---

### Cách 2: Chạy trực tiếp trên GitHub Codespaces

1. Mở repo trên GitHub → chọn nhánh **`toolsinweb`** → **Code → Codespaces → Create codespace on toolsinweb**.
2. Chạy lần lượt 3 lệnh sau trong Terminal (bash) của Codespaces:

**Bước 1 – Khởi động MySQL 8 bằng Docker:**
```bash
docker run -d --name nhatot-mysql -e MYSQL_ROOT_PASSWORD=123456 -e MYSQL_DATABASE=nhatot -p 3306:3306 mysql:8.0
```
*(Chờ ~10 giây cho MySQL sẵn sàng)*

**Bước 2 – Build dự án và cài Chromium cho Playwright:**
```bash
cd /workspaces/BDSWebsite-Ml-integration/NhaTot
dotnet build NhaTot.Web/NhaTot.Web.csproj
./NhaTot.Web/bin/Debug/net8.0/.playwright/node/linux-x64/node ./NhaTot.Web/bin/Debug/net8.0/.playwright/package/cli.js install chromium --with-deps
```

**Bước 3 – Khởi chạy website ở cổng `5078`:**
```bash
cd /workspaces/BDSWebsite-Ml-integration/NhaTot/NhaTot.Web
dotnet --roll-forward Major bin/Debug/net8.0/NhaTot.Web.dll --urls "http://0.0.0.0:5078"
```
- Mở tab **Cổng (Ports)** → cổng **`5078`** để mở web trên trình duyệt.
- Đăng nhập Admin: **`admin@nhatot.vn`** / **`123456`** → vào mục **SocialBot**.

---

## Quy trình sử dụng Tool Cào Facebook & TikTok

1. Đăng nhập tài khoản Admin → vào **SocialBot** (`/Admin/SocialBot`):
   - Bấm **Mở Tool Cào Facebook** (`/Admin/SocialBot/ToolCaoDuLieu`) hoặc **Mở Tool Cào TikTok** (`/Admin/SocialBot/ToolCaoTikTok`).
2. Chọn khu vực (**Nghệ An** / **Hà Tĩnh**), nhập số bài/video mục tiêu (`0` = không giới hạn), số nhóm (với Facebook), sau đó bấm 1 trong 6 nút từ khóa nhanh.
3. Các bài/video đạt chuẩn (khớp đúng tỉnh, đúng nhu cầu mua bán/cho thuê, đúng loại hình và có giá bóc tách) sẽ được **tự động lưu nóng** vào bảng `DuLieuThuThap` (và hỗ trợ xuất CSV).
4. Vào **Dữ liệu đã thu thập** (`/Admin/SocialBot/DuLieu`) để xem bảng 6 cột đã bóc tách, xóa hoặc bấm **Sửa / Kiểm duyệt** để duyệt đưa vào gợi ý **Bẫy giá**.

Chi tiết công cụ độc lập: [Hướng dẫn ToolCaoTikTok](NhaTot/ToolCaoTikTok/README.md) · [Kế hoạch mô hình Định giá](NhaTot/NhaTot.Web/VALUATION_PLAN.md).

## Chạy bộ kiểm thử

Từ thư mục `NhaTot/`:

```powershell
dotnet run --project tests/ExtractionChecks
dotnet run --project tests/ValuationChecks
dotnet run --project tests/BayGiaBindingChecks
dotnet run --project tests/SocialBotViewChecks
dotnet run --project tests/SetupChecks
```

## Cấu trúc thư mục

```text
CSDL.txt                Lược đồ cơ sở dữ liệu & dữ liệu khởi tạo chuẩn (Nghệ An & Hà Tĩnh)
NhaTot/
├── NhaTot.Domain/      Entities (DuLieuThuThap, LoaiBd, TinDang...) và NhaTotDbContext
├── NhaTot.Web/         Ứng dụng MVC chính, Areas/Admin/SocialBot, Services Playwright/ETL/ML
├── ToolCaoTikTok/      Bản console độc lập 1 file của Tool Cào TikTok (tùy chọn)
├── tests/              Các project kiểm tra bóc tách, định giá, binding, view và schema
└── NhaTot.sln          Solution .NET 8
```
