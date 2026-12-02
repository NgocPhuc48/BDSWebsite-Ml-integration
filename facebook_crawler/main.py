from __future__ import annotations

import argparse
import asyncio
import json
import logging
from datetime import datetime
from pathlib import Path

from src import CrawlerConfig, FacebookKeywordCrawler

DEFAULT_KEYWORDS = [
    "bán đất TP Vinh 2 tỷ",
    "cần mua nhà Nghệ An",
    "chính chủ bán đất Trường Vinh",
]


def parse_cli_arguments() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Module thu thập bài đăng BĐS trên Facebook theo từ khóa"
    )
    parser.add_argument(
        "--login",
        action="store_true",
        help="Mở cửa sổ trình duyệt để đăng nhập Facebook lần đầu và lưu Browser Profile",
    )
    parser.add_argument(
        "--keywords",
        nargs="+",
        help="Danh sách từ khóa tìm kiếm (VD: --keywords 'bán đất TP Vinh 2 tỷ' 'cần mua nhà Nghệ An')",
    )
    parser.add_argument(
        "--keywords-file",
        type=str,
        help="Đường dẫn file .txt chứa danh sách từ khóa (mỗi dòng 1 từ khóa)",
    )
    parser.add_argument(
        "--max-posts",
        type=int,
        default=15,
        help="Số lượng bài viết tối đa cần lấy cho mỗi từ khóa (mặc định: 15)",
    )
    parser.add_argument(
        "--output",
        type=str,
        default="",
        help="Đường dẫn file JSON xuất kết quả (mặc định lưu vào thư mục output/)",
    )
    parser.add_argument(
        "--headed",
        action="store_true",
        help="Hiển thị cửa sổ trình duyệt trong lúc crawl để quan sát trực quan",
    )
    parser.add_argument(
        "--show-images",
        action="store_true",
        help="Tắt chế độ chặn ảnh/video (mặc định chặn để tăng tốc và tiết kiệm RAM)",
    )
    parser.add_argument(
        "--ignore-cache",
        action="store_true",
        help="Thu thập lại cả những bài viết đã từng lưu trong SQLite ở lần chạy trước",
    )
    parser.add_argument(
        "--enrich",
        action="store_true",
        help="Bổ sung thêm trường phân tích BĐS (post_intent, extracted_prices, extracted_areas) vào JSON",
    )
    return parser.parse_args()


def load_keywords(args: argparse.Namespace) -> list[str]:
    """Đọc danh sách từ khóa từ tham số dòng lệnh, file text hoặc dùng danh sách mẫu."""
    keywords: list[str] = []
    if args.keywords:
        keywords.extend(args.keywords)

    if args.keywords_file:
        kw_path = Path(args.keywords_file)
        if kw_path.exists():
            lines = kw_path.read_text(encoding="utf-8").splitlines()
            keywords.extend(line.strip() for line in lines if line.strip() and not line.startswith("#"))

    return keywords if keywords else DEFAULT_KEYWORDS


async def main() -> None:
    logging.basicConfig(
        level=logging.INFO,
        format="%(asctime)s [%(levelname)s] %(message)s",
    )
    args = parse_cli_arguments()

    config = CrawlerConfig(
        headless=not args.headed,
        block_heavy_resources=not args.show_images,
        skip_cached_posts=not args.ignore_cache,
        include_enriched_fields=args.enrich,
    )
    crawler = FacebookKeywordCrawler(config)

    if args.login:
        await crawler.interactive_login()
        return

    keywords = load_keywords(args)
    results = await crawler.crawl_by_keywords(
        keywords=keywords,
        max_posts_per_keyword=args.max_posts,
    )

    if args.output:
        output_path = Path(args.output)
    else:
        timestamp = datetime.now().strftime("%Y%m%d_%H%M%S")
        output_path = Path(__file__).resolve().parent / "output" / f"fb_posts_{timestamp}.json"

    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(
        json.dumps(results, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    logging.info("Đã xuất %d bài viết ra file: %s", len(results), output_path)


if __name__ == "__main__":
    asyncio.run(main())
