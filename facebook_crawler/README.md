# Facebook Real Estate Keyword Crawler (`facebook_crawler`)

Module Python độc lập dùng để thu thập bài đăng Bất Động Sản trên Facebook theo danh sách từ khóa một cách chủ động (chạy từ CLI hoặc nhúng vào Background Worker).

## Các tối ưu kỹ thuật đã tích hợp
1. **Bắt gói tin GraphQL + SSR Hydration (`src/graphql_parser.py`)**: Bóc tách dữ liệu gốc từ cả `<script type="application/json">` lúc mới mở trang và luồng XHR `/api/graphql/` khi cuộn trang — lấy trọn vẹn nội dung mà không cần bấm *"Xem thêm"*, đồng thời làm sạch các tham số tracking (`__cft__`, `__tn__`) khỏi `post_url`.
2. **Chặn tài nguyên nặng (`block_heavy_resources`)**: Tự động chặn tải ảnh, video, font chữ trong lúc crawl, giảm **60–80% băng thông & RAM**, tăng tốc độ cuộn trang.
3. **Bộ nhớ đệm chống trùng lặp bằng SQLite (`src/storage.py`)**: Lưu lịch sử `post_id` vào `./data/crawler_cache.db` (chế độ WAL) để các chu kỳ chạy ngầm tiếp theo tự động bỏ qua bài cũ.
4. **Bộ lọc & Phân loại BĐS thông minh (`src/text_extractor.py`)**:
   - Lọc bỏ ký tự ẩn zero-width và quảng cáo rác phi BĐS (vay tín chấp, sim số đẹp...).
   - Bóc tách SĐT Việt Nam kể cả khi viết lách (`0912.345.678`, `+84 987-654-321`, `O912 345 678`).
   - Hỗ trợ cờ `--enrich` để trích xuất thêm `post_intent` (`SELL` / `BUY` / `RENT`), `extracted_prices`, `extracted_areas` phục vụ bảng `DuLieuThuThap` và `LeadKhachHangNhuCau`.
5. **Bảo vệ tài khoản (`_is_session_healthy`)**: Dùng lại Browser Profile cố định, lọc kết quả theo *Bài viết mới nhất (`rp_chrono_sort`)*, cuộn chuột ngẫu nhiên và tự động ngắt ngay nếu phát hiện `/login` hoặc `/checkpoint`.

---

## Cài đặt

> **Lưu ý trên máy của bạn:** Lệnh `python` mặc định trong PATH đang trỏ vào `C:\msys64\ucrt64\bin\python.exe` (không có `pip` và không hỗ trợ wheel Windows của Playwright). Hãy dùng **`py -3.13`** hoặc môi trường ảo **`.venv`** đã được cấu hình sẵn trong thư mục này:

```powershell
cd "c:\Users\Fujiwara Mori\Downloads\NhaTot\facebook_crawler"
py -3.13 -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
.\.venv\Scripts\playwright install chromium
```

---

## Cách sử dụng

### Bước 1: Khởi tạo phiên đăng nhập (chỉ cần làm 1 lần)
Cách 1 — Đăng nhập trực tiếp lưu vào Browser Profile (`./data/fb_browser_profile`):
```powershell
.\.venv\Scripts\python main.py --login
```
*(Đăng nhập trên cửa sổ Chromium mở ra, chờ vào News Feed rồi nhấn `ENTER` tại terminal).*

Cách 2 — Nạp qua file Cookie rời:
Sao chép `fb_cookies.example.json` thành `fb_cookies.json` và dán JSON xuất từ tiện ích **Cookie-Editor**.

### Bước 2: Chạy thu thập bài viết theo từ khóa
```powershell
# Chạy ngầm (headless) với từ khóa truyền trực tiếp
.\.venv\Scripts\python main.py --keywords "bán đất TP Vinh 2 tỷ" "cần mua nhà Nghệ An" --max-posts 20

# Chạy kèm chế độ mở rộng dữ liệu BĐS (giá, diện tích, phân loại MUA/BÁN)
.\.venv\Scripts\python main.py --keywords "bán đất Trường Vinh" --max-posts 20 --enrich

# Mở giao diện trình duyệt để quan sát trực tiếp quá trình chạy
.\.venv\Scripts\python main.py --keywords "bán đất Cửa Lò" --max-posts 10 --headed
```

### Bước 3: Chạy kiểm thử nội bộ (Unit Smoke Tests)
```powershell
.\.venv\Scripts\python tests_smoke.py -v
```
