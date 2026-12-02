from __future__ import annotations

from dataclasses import dataclass, field
from pathlib import Path

BASE_DIR = Path(__file__).resolve().parent.parent


@dataclass
class CrawlerConfig:
    # Thư mục lưu trữ Browser Profile cố định (giữ Cookie, LocalStorage, IndexedDB)
    user_data_dir: Path = field(default_factory=lambda: BASE_DIR / "data" / "fb_browser_profile")
    # File JSON chứa cookies rời (tùy chọn nếu xuất từ Cookie-Editor / J2Team)
    cookie_file_path: Path = field(default_factory=lambda: BASE_DIR / "fb_cookies.json")
    # Cơ sở dữ liệu SQLite lưu lịch sử post_id để chống trùng lặp qua nhiều lần chạy ngầm
    sqlite_db_path: Path = field(default_factory=lambda: BASE_DIR / "data" / "crawler_cache.db")
    # Ưu tiên dùng trình duyệt Chrome thật trên máy ('chrome') để giảm dấu vết tự động hóa, tự lùi về 'chromium' nếu chưa cài Chrome
    browser_channel: str | None = "chrome"
    # Chạy ẩn trình duyệt khi tích hợp vào backend worker
    headless: bool = True
    # Chặn tải ảnh, video, font chữ để giảm 60-80% RAM/băng thông và tăng tốc cuộn trang
    block_heavy_resources: bool = True
    # Ưu tiên lọc bài viết mới nhất (Recent Posts) thay vì bài cũ nhiều tương tác
    sort_by_recent: bool = True
    # Bỏ qua các bài viết đã từng thu thập trong SQLite ở những lần chạy trước
    skip_cached_posts: bool = True
    # Tự động lọc bỏ quảng cáo rác không liên quan BĐS (vay nóng, bán sim, tuyển dụng...)
    filter_irrelevant_spam: bool = True
    # Đính kèm thêm trường phân tích BĐS mở rộng (intent, giá, diện tích) vào JSON đầu ra
    include_enriched_fields: bool = False
    # Thời gian nghỉ ngẫu nhiên giữa mỗi nhịp cuộn trang (giây)
    min_scroll_delay: float = 2.2
    max_scroll_delay: float = 5.0
    # Thời gian nghỉ ngẫu nhiên khi chuyển sang từ khóa tiếp theo (giây)
    min_keyword_delay: float = 5.0
    max_keyword_delay: float = 10.0
    # Số lần cuộn liên tiếp không xuất hiện bài mới trước khi kết thúc từ khóa hiện tại
    max_idle_scrolls: int = 5
    # Thời gian chờ tải trang tối đa (mili-giây)
    navigation_timeout_ms: int = 45_000
    viewport_width: int = 1366
    viewport_height: int = 768
    user_agent: str = (
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) "
        "AppleWebKit/537.36 (KHTML, like Gecko) "
        "Chrome/131.0.0.0 Safari/537.36"
    )
