from __future__ import annotations

import asyncio
import base64
import json
import logging
import random
from typing import TYPE_CHECKING, Any
from urllib.parse import parse_qsl, quote, urlencode, urlsplit, urlunsplit

if TYPE_CHECKING:
    from playwright.async_api import BrowserContext, Page, Response, Route

from .config import CrawlerConfig
from .graphql_parser import clean_facebook_url, parse_graphql_response_text
from .models import CrawledPost
from .storage import PostCacheStorage
from .text_extractor import (
    clean_post_text,
    detect_post_intent,
    extract_areas,
    extract_phone_numbers,
    extract_prices,
    is_irrelevant_spam,
)

logger = logging.getLogger(__name__)

BLOCKED_RESOURCE_TYPES = {"image", "media", "font"}


def build_facebook_newest_filter_param() -> str:
    """Tạo chuỗi query filters ép Facebook trả về bài viết mới nhất theo thời gian thực."""
    combined_filter = {
        "rp_chrono_sort:0": json.dumps({"name": "chronosort", "args": ""}),
        "recent_posts:0": json.dumps({"name": "recent_posts", "args": ""}),
    }
    encoded_filter = base64.b64encode(
        json.dumps(combined_filter, separators=(",", ":")).encode("utf-8")
    ).decode("utf-8")
    return quote(encoded_filter)


def build_facebook_search_url(keyword: str, sort_by_recent: bool = True) -> str:
    """Tạo đường dẫn tìm kiếm bài đăng Facebook luôn kèm bộ lọc bài viết mới nhất (rp_chrono_sort + recent_posts)."""
    del sort_by_recent  # Mọi chế độ đều bắt buộc lọc bài viết mới nhất
    encoded_keyword = quote(keyword.strip())
    base_url = f"https://www.facebook.com/search/posts?q={encoded_keyword}"
    return f"{base_url}&filters={build_facebook_newest_filter_param()}"


def ensure_newest_facebook_url(url: str) -> str:
    """Chuẩn hóa mọi URL Facebook (nhóm, tìm kiếm nhóm, tìm kiếm toàn cục) sang chế độ mới nhất."""
    trimmed = (url or "").strip()
    if not trimmed:
        return ""
    parsed = urlsplit(trimmed)
    host = (parsed.hostname or "").lower()
    if "facebook.com" not in host:
        return trimmed

    path = parsed.path or ""
    lowered_path = path.lower()
    lowered_all = trimmed.lower()
    if any(p in lowered_path for p in ("/posts/", "/permalink/", "/videos/", "/reel/", "/photo")) or any(
        k in lowered_all for k in ("story_fbid", "pfbid")
    ):
        return trimmed

    is_search_top = lowered_path in ("/search/top", "/search/top/")
    is_search_posts = lowered_path in ("/search/posts", "/search/posts/")
    is_group = "/groups/" in lowered_path
    is_group_search = is_group and (lowered_path.endswith("/search") or lowered_path.endswith("/search/"))

    if not (is_search_top or is_search_posts or is_group):
        return trimmed

    new_path = "/search/posts" if is_search_top else path
    if is_search_top or is_search_posts or is_group_search:
        raw_pairs = [(k, v) for k, v in parse_qsl(parsed.query, keep_blank_values=True) if k.lower() != "filters"]
        query_parts = [f"{quote(k)}={quote(v)}" for k, v in raw_pairs]
        query_parts.append(f"filters={build_facebook_newest_filter_param()}")
        new_query = "&".join(query_parts)
    else:
        pairs = [(k, v) for k, v in parse_qsl(parsed.query, keep_blank_values=True) if k.lower() != "sorting_setting"]
        pairs.append(("sorting_setting", "CHRONOLOGICAL"))
        new_query = urlencode(pairs)

    return urlunsplit((parsed.scheme, parsed.netloc, new_path, new_query, ""))


def normalize_playwright_cookies(raw_cookies: list[dict[str, Any]]) -> list[dict[str, Any]]:
    """Chuẩn hóa định dạng cookie xuất từ tiện ích trình duyệt (Cookie-Editor, J2Team) sang chuẩn Playwright."""
    same_site_map = {
        "no_restriction": "None",
        "unspecified": "Lax",
        "lax": "Lax",
        "strict": "Strict",
        "none": "None",
    }
    normalized: list[dict[str, Any]] = []

    for cookie in raw_cookies:
        if not isinstance(cookie, dict) or "name" not in cookie or "value" not in cookie:
            continue

        item: dict[str, Any] = {
            "name": str(cookie["name"]),
            "value": str(cookie["value"]),
            "domain": str(cookie.get("domain", ".facebook.com")),
            "path": str(cookie.get("path", "/")),
            "secure": bool(cookie.get("secure", True)),
            "httpOnly": bool(cookie.get("httpOnly", False)),
        }
        raw_same_site = str(cookie.get("sameSite", "Lax")).lower()
        item["sameSite"] = same_site_map.get(raw_same_site, "Lax")

        expires = cookie.get("expires") or cookie.get("expirationDate")
        if isinstance(expires, (int, float)) and expires > 0:
            item["expires"] = float(expires)

        normalized.append(item)

    return normalized


class FacebookKeywordCrawler:
    """Trình thu thập bài viết Facebook chủ động theo từ khóa với cơ chế bắt gói tin GraphQL & tối ưu tài nguyên."""

    def __init__(self, config: CrawlerConfig, storage: PostCacheStorage | None = None) -> None:
        self.config = config
        self.storage = storage or PostCacheStorage(config.sqlite_db_path)

    async def _create_persistent_context(
        self, playwright_instance: Any, is_login_mode: bool = False
    ) -> BrowserContext:
        """Khởi tạo Persistent Browser Context giữ nguyên trạng thái phiên giữa các lần chạy."""
        self.config.user_data_dir.mkdir(parents=True, exist_ok=True)
        run_headless = False if is_login_mode else self.config.headless
        launch_kwargs: dict[str, Any] = {
            "user_data_dir": str(self.config.user_data_dir),
            "headless": run_headless,
            "viewport": {
                "width": self.config.viewport_width,
                "height": self.config.viewport_height,
            },
            "user_agent": self.config.user_agent,
            "locale": "vi-VN",
            "timezone_id": "Asia/Ho_Chi_Minh",
            "args": [
                "--disable-blink-features=AutomationControlled",
                "--disable-notifications",
                "--no-sandbox",
            ],
        }

        if self.config.browser_channel:
            try:
                context = await playwright_instance.chromium.launch_persistent_context(
                    channel=self.config.browser_channel,
                    **launch_kwargs,
                )
            except Exception:
                logger.info("Không tìm thấy kênh '%s', chuyển sang dùng Chromium mặc định.", self.config.browser_channel)
                context = await playwright_instance.chromium.launch_persistent_context(**launch_kwargs)
        else:
            context = await playwright_instance.chromium.launch_persistent_context(**launch_kwargs)

        # Ẩn cờ navigator.webdriver cơ bản của trình duyệt tự động
        await context.add_init_script(
            "Object.defineProperty(navigator, 'webdriver', {get: () => undefined});"
        )

        # Tự động nạp thêm cookie từ file rời nếu người dùng cung cấp fb_cookies.json
        if self.config.cookie_file_path.exists():
            try:
                raw_json = json.loads(self.config.cookie_file_path.read_text(encoding="utf-8"))
                cookie_items = raw_json.get("cookies", raw_json) if isinstance(raw_json, dict) else raw_json
                if isinstance(cookie_items, list):
                    valid_cookies = normalize_playwright_cookies(cookie_items)
                    if valid_cookies:
                        await context.add_cookies(valid_cookies)
                        logger.info("Đã nạp %d cookies từ '%s'", len(valid_cookies), self.config.cookie_file_path)
            except Exception as exc:
                logger.warning("Không thể nạp file cookie '%s': %s", self.config.cookie_file_path, exc)

        # Tối ưu tốc độ & RAM: Chặn tải ảnh, video, font chữ khi chạy crawl (không chặn lúc login thủ công)
        if self.config.block_heavy_resources and not is_login_mode:
            async def block_media_handler(route: Route) -> None:
                if route.request.resource_type in BLOCKED_RESOURCE_TYPES:
                    await route.abort()
                else:
                    await route.continue_()

            await context.route("**/*", block_media_handler)

        return context

    async def interactive_login(self) -> None:
        """Mở cửa sổ trình duyệt để người dùng đăng nhập thủ công 1 lần và lưu vào Browser Profile."""
        from playwright.async_api import async_playwright

        async with async_playwright() as pw:
            context = await self._create_persistent_context(pw, is_login_mode=True)
            page = context.pages[0] if context.pages else await context.new_page()
            await page.goto("https://www.facebook.com/", wait_until="domcontentloaded")

            print("\n" + "=" * 62)
            print(" HƯỚNG DẪN ĐĂNG NHẬP LƯU PHIÊN (CHỈ CẦN LÀM 1 LẦN)")
            print(" 1. Đăng nhập tài khoản Facebook trên cửa sổ trình duyệt vừa mở.")
            print(" 2. Đợi trang chủ News Feed hiển thị hoàn tất.")
            print(" 3. Quay lại cửa sổ dòng lệnh này và nhấn phím ENTER để lưu Profile.")
            print("=" * 62 + "\n")
            await asyncio.to_thread(input)

            cookies = await context.cookies("https://www.facebook.com")
            has_user = any(c.get("name") == "c_user" for c in cookies)
            await context.close()

            if has_user:
                logger.info("Đăng nhập thành công! Đã lưu Profile tại: %s", self.config.user_data_dir)
            else:
                logger.warning("Chưa phát hiện cookie 'c_user'. Hãy chắc chắn bạn đã đăng nhập hoàn tất.")

    async def _is_session_healthy(self, page: Page) -> bool:
        """Kiểm tra phiên còn sống hay đã bị đẩy ra trang login/checkpoint."""
        lowered_url = page.url.lower()
        if any(bad_path in lowered_url for bad_path in ("/checkpoint/", "/login/", "login.php", "/recover/")):
            logger.error(
                "Phát hiện yêu cầu đăng nhập lại hoặc Checkpoint tại URL: %s. Tạm dừng ngay để bảo vệ tài khoản!",
                page.url,
            )
            return False

        cookies = await page.context.cookies("https://www.facebook.com")
        if not any(c.get("name") == "c_user" for c in cookies):
            logger.error(
                "Phiên chưa có cookie 'c_user'. Vui lòng chạy 'python main.py --login' hoặc đặt file fb_cookies.json."
            )
            return False

        return True

    def _should_accept_post(
        self, post: CrawledPost, collected_map: dict[str, CrawledPost], max_posts: int
    ) -> bool:
        """Kiểm tra điều kiện lọc trùng lặp, bộ nhớ đệm SQLite và bộ lọc quảng cáo rác."""
        if len(collected_map) >= max_posts or post.post_id in collected_map:
            return False
        if self.config.skip_cached_posts and self.storage.is_post_cached(post.post_id):
            return False
        if self.config.filter_irrelevant_spam and is_irrelevant_spam(post.content):
            logger.debug("Đã lọc bỏ bài spam phi BĐS: %s", post.post_id)
            return False
        return True

    async def _simulate_human_scroll(self, page: Page) -> None:
        """Giả lập thao tác lăn chuột từng quãng không đều giống người dùng đọc tin."""
        wheel_bursts = random.randint(2, 4)
        for _ in range(wheel_bursts):
            step_px = random.randint(360, 720)
            await page.mouse.wheel(0, step_px)
            await asyncio.sleep(random.uniform(0.25, 0.75))

        # Xác suất 20% cuộn ngược nhẹ lên để mô phỏng hành vi đọc lướt lại
        if random.random() < 0.20:
            await page.mouse.wheel(0, -random.randint(90, 200))

        await asyncio.sleep(
            random.uniform(self.config.min_scroll_delay, self.config.max_scroll_delay)
        )

    async def _extract_initial_ssr_posts(self, page: Page, keyword: str) -> list[CrawledPost]:
        """Đọc các bài viết đầu tiên được nhúng trực tiếp trong thẻ <script type="application/json"> khi tải trang."""
        script_blocks: list[str] = await page.eval_on_selector_all(
            'script[type="application/json"]',
            "els => els.map(el => el.textContent || '')",
        )
        found_posts: list[CrawledPost] = []
        for block in script_blocks:
            if "comet_sections" in block or '"Story"' in block:
                found_posts.extend(parse_graphql_response_text(block, matched_keyword=keyword))
        return found_posts

    async def _extract_dom_fallback_posts(self, page: Page, keyword: str) -> list[CrawledPost]:
        """Phương án dự phòng đọc trực tiếp từ các khối div[role='article'] nếu luồng GraphQL thay đổi."""
        raw_cards = await page.eval_on_selector_all(
            'div[role="article"]',
            """cards => cards.map(card => {
                const anchors = Array.from(card.querySelectorAll('a[href*="/posts/"], a[href*="story_fbid="], a[href*="/permalink/"]'));
                const heading = card.querySelector('h2, h3, h4, strong');
                return {
                    text: card.innerText || '',
                    href: anchors.length > 0 ? anchors[0].href : '',
                    author: heading ? heading.innerText.trim() : 'Unknown'
                };
            })""",
        )
        fallback_list: list[CrawledPost] = []
        for idx, card in enumerate(raw_cards):
            cleaned_content = clean_post_text(card.get("text") or "")
            clean_url = clean_facebook_url(card.get("href"))
            if len(cleaned_content) < 20 or not clean_url:
                continue
            post_id = clean_url.rstrip("/").split("/")[-1].replace("permalink.php", "") or f"dom_{idx}"
            fallback_list.append(
                CrawledPost(
                    post_id=post_id,
                    author_name=card.get("author") or "Unknown",
                    post_url=clean_url,
                    content=cleaned_content,
                    posted_time=None,
                    extracted_phones=extract_phone_numbers(cleaned_content),
                    post_intent=detect_post_intent(cleaned_content),
                    extracted_prices=extract_prices(cleaned_content),
                    extracted_areas=extract_areas(cleaned_content),
                    matched_keyword=keyword,
                )
            )
        return fallback_list

    async def _try_enable_newest_ui(self, page: Page) -> None:
        """Cố gắng bật bộ lọc bài viết mới nhất trên giao diện Facebook nếu đang hiển thị công tắc/menu."""
        try:
            toggled = await page.evaluate(
                """() => {
                    const pattern = /recent\\s*posts|bài\\s*viết\\s*gần\\s*đây|mới\\s*nhất/i;
                    const switches = Array.from(document.querySelectorAll('[role="switch"], input[role="switch"], input[type="checkbox"]'));
                    for (const sw of switches) {
                        const aria = (sw.getAttribute('aria-label') || '') + ' ' + (sw.closest('[role="listitem"], label, div')?.innerText || '');
                        if (!pattern.test(aria)) continue;
                        const checked = sw.getAttribute('aria-checked') === 'true' || sw.checked === true;
                        if (!checked) {
                            sw.click();
                            return true;
                        }
                        return false;
                    }
                    return false;
                }"""
            )
            if toggled:
                await asyncio.sleep(2.0)

            opened = await page.evaluate(
                """() => {
                    const triggerPattern = /^(phù hợp nhất|hoạt động gần đây|bài viết nổi bật|most relevant|recent activity|top posts)$/i;
                    const nodes = Array.from(document.querySelectorAll('div[role="button"], span[role="button"], a[role="button"]'));
                    for (const el of nodes) {
                        const txt = (el.innerText || '').trim().split('\\n')[0].trim();
                        if (triggerPattern.test(txt)) {
                            el.click();
                            return true;
                        }
                    }
                    return false;
                }"""
            )
            if opened:
                await asyncio.sleep(0.8)
                picked = await page.evaluate(
                    """() => {
                        const newestPattern = /(bài viết mới|mới nhất|new posts|most recent)/i;
                        const options = Array.from(document.querySelectorAll('div[role="menuitem"], div[role="menuitemradio"], span'));
                        for (const opt of options) {
                            const txt = (opt.innerText || '').trim();
                            if (txt.length > 0 && txt.length <= 40 && newestPattern.test(txt)) {
                                opt.click();
                                return true;
                            }
                        }
                        return false;
                    }"""
                )
                if picked:
                    await asyncio.sleep(1.5)
        except Exception as exc:
            logger.debug("Bỏ qua bật UI lọc mới nhất trên trang hiện tại: %s", exc)

    async def crawl_single_keyword(
        self, page: Page, keyword: str, max_posts: int
    ) -> list[CrawledPost]:
        """Thực hiện tìm kiếm và thu thập dữ liệu bài viết cho một từ khóa."""
        collected: dict[str, CrawledPost] = {}
        pending_tasks: set[asyncio.Task[None]] = set()

        async def process_graphql_response(response: Response) -> None:
            try:
                body_text = await response.text()
                posts = parse_graphql_response_text(body_text, matched_keyword=keyword)
                for post in posts:
                    if self._should_accept_post(post, collected, max_posts):
                        collected[post.post_id] = post
            except Exception as exc:
                logger.debug("Bỏ qua gói phản hồi GraphQL không đọc được: %s", exc)

        def on_response(response: Response) -> None:
            if "/api/graphql/" in response.url and response.request.method == "POST":
                task = asyncio.create_task(process_graphql_response(response))
                pending_tasks.add(task)
                task.add_done_callback(pending_tasks.discard)

        page.on("response", on_response)

        try:
            target_url = ensure_newest_facebook_url(build_facebook_search_url(keyword, sort_by_recent=True))
            logger.info("Bắt đầu tìm kiếm từ khóa (lọc mới nhất): '%s'", keyword)

            await page.goto(
                target_url,
                wait_until="domcontentloaded",
                timeout=self.config.navigation_timeout_ms,
            )
            await asyncio.sleep(random.uniform(2.8, 4.5))

            if not await self._is_session_healthy(page):
                return []

            await self._try_enable_newest_ui(page)

            # 1. Thu thập ngay loạt bài viết đầu tiên nằm sẵn trong SSR JSON
            for post in await self._extract_initial_ssr_posts(page, keyword):
                if self._should_accept_post(post, collected, max_posts):
                    collected[post.post_id] = post

            logger.info("Từ khóa '%s': Thu được %d bài từ lượt tải trang đầu tiên", keyword, len(collected))

            # 2. Cuộn trang tự nhiên để lấy thêm các gói /api/graphql/
            idle_scrolls = 0
            while len(collected) < max_posts and idle_scrolls < self.config.max_idle_scrolls:
                before_scroll_count = len(collected)
                await self._simulate_human_scroll(page)

                if pending_tasks:
                    await asyncio.gather(*list(pending_tasks), return_exceptions=True)

                if not await self._is_session_healthy(page):
                    break

                if len(collected) == before_scroll_count:
                    idle_scrolls += 1
                    logger.debug(
                        "Không có bài mới sau nhịp cuộn (%d/%d)",
                        idle_scrolls,
                        self.config.max_idle_scrolls,
                    )
                else:
                    idle_scrolls = 0
                    logger.info("Từ khóa '%s': Đã lấy %d/%d bài mới", keyword, len(collected), max_posts)

            # 3. Nếu GraphQL không trả về bài nào, thử phương án dự phòng từ DOM
            if not collected:
                for post in await self._extract_dom_fallback_posts(page, keyword):
                    if self._should_accept_post(post, collected, max_posts):
                        collected[post.post_id] = post

        finally:
            page.remove_listener("response", on_response)
            if pending_tasks:
                await asyncio.gather(*list(pending_tasks), return_exceptions=True)

        sorted_posts = sorted(
            collected.values(),
            key=lambda p: p.posted_time or "",
            reverse=True,
        )
        final_posts = sorted_posts[:max_posts]
        saved_count = self.storage.save_posts(final_posts)
        logger.info("Hoàn tất từ khóa '%s': %d bài thu được (%d bài lưu mới vào SQLite)", keyword, len(final_posts), saved_count)
        return final_posts

    async def crawl_by_keywords(
        self, keywords: list[str], max_posts_per_keyword: int = 20
    ) -> list[dict[str, Any]]:
        """Thu thập tuần tự qua danh sách từ khóa và trả về danh sách dictionary chuẩn JSON."""
        clean_keywords = [kw.strip() for kw in keywords if kw and kw.strip()]
        if not clean_keywords:
            return []

        merged_posts: dict[str, CrawledPost] = {}
        from playwright.async_api import async_playwright

        async with async_playwright() as pw:
            context = await self._create_persistent_context(pw, is_login_mode=False)
            page = context.pages[0] if context.pages else await context.new_page()

            try:
                for idx, keyword in enumerate(clean_keywords):
                    posts = await self.crawl_single_keyword(
                        page=page,
                        keyword=keyword,
                        max_posts=max_posts_per_keyword,
                    )
                    for post in posts:
                        merged_posts.setdefault(post.post_id, post)

                    # Nếu gặp checkpoint/logout giữa chừng thì dừng toàn bộ chu kỳ ngay
                    if not await self._is_session_healthy(page):
                        break

                    if idx < len(clean_keywords) - 1:
                        wait_seconds = random.uniform(
                            self.config.min_keyword_delay, self.config.max_keyword_delay
                        )
                        logger.info("Nghỉ %.1f giây trước khi tìm từ khóa kế tiếp...", wait_seconds)
                        await asyncio.sleep(wait_seconds)
            finally:
                await context.close()

        ordered_merged = sorted(
            merged_posts.values(),
            key=lambda p: p.posted_time or "",
            reverse=True,
        )
        return [
            post.to_dict(include_enriched=self.config.include_enriched_fields)
            for post in ordered_merged
        ]
