from __future__ import annotations

from contextlib import closing, contextmanager
import json
import sqlite3
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Iterator

from .models import CrawledPost


class PostCacheStorage:
    """Lưu trữ lịch sử các bài viết đã thu thập bằng SQLite để chống trùng lặp khi chạy định kỳ."""

    def __init__(self, db_path: Path) -> None:
        self.db_path = db_path
        self.db_path.parent.mkdir(parents=True, exist_ok=True)
        self._initialize_schema()

    @contextmanager
    def _connect(self) -> Iterator[sqlite3.Connection]:
        """Đảm bảo đóng kết nối file SQLite ngay sau khi xong truy vấn (tránh khóa file trên Windows)."""
        with closing(sqlite3.connect(str(self.db_path), timeout=15.0)) as conn:
            conn.execute("PRAGMA journal_mode=WAL;")
            yield conn

    def _initialize_schema(self) -> None:
        with self._connect() as conn:
            conn.execute(
                """
                CREATE TABLE IF NOT EXISTS crawled_posts (
                    post_id TEXT PRIMARY KEY,
                    author_name TEXT NOT NULL,
                    post_url TEXT NOT NULL,
                    content TEXT NOT NULL,
                    posted_time TEXT,
                    extracted_phones_json TEXT NOT NULL,
                    post_intent TEXT,
                    extracted_prices_json TEXT,
                    extracted_areas_json TEXT,
                    matched_keyword TEXT,
                    crawled_at TEXT NOT NULL
                )
                """
            )
            conn.commit()

    def is_post_cached(self, post_id: str) -> bool:
        """Kiểm tra post_id đã tồn tại trong cơ sở dữ liệu lịch sử hay chưa."""
        with self._connect() as conn:
            row = conn.execute(
                "SELECT 1 FROM crawled_posts WHERE post_id = ? LIMIT 1",
                (post_id,),
            ).fetchone()
            return row is not None

    def save_posts(self, posts: list[CrawledPost]) -> int:
        """Lưu danh sách bài viết mới vào SQLite, trả về số lượng bản ghi thêm mới thực tế."""
        if not posts:
            return 0

        now_iso = datetime.now(timezone.utc).isoformat()
        inserted_count = 0

        with self._connect() as conn:
            for post in posts:
                cursor = conn.execute(
                    """
                    INSERT OR IGNORE INTO crawled_posts (
                        post_id, author_name, post_url, content, posted_time,
                        extracted_phones_json, post_intent, extracted_prices_json,
                        extracted_areas_json, matched_keyword, crawled_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    (
                        post.post_id,
                        post.author_name,
                        post.post_url,
                        post.content,
                        post.posted_time,
                        json.dumps(post.extracted_phones, ensure_ascii=False),
                        post.post_intent,
                        json.dumps(post.extracted_prices, ensure_ascii=False),
                        json.dumps(post.extracted_areas, ensure_ascii=False),
                        post.matched_keyword,
                        now_iso,
                    ),
                )
                inserted_count += cursor.rowcount
            conn.commit()

        return inserted_count

    def export_recent_posts(self, limit: int = 100, include_enriched: bool = False) -> list[dict[str, Any]]:
        """Truy xuất các bài viết mới nhất từ kho lưu trữ cục bộ."""
        with self._connect() as conn:
            conn.row_factory = sqlite3.Row
            rows = conn.execute(
                "SELECT * FROM crawled_posts ORDER BY crawled_at DESC LIMIT ?",
                (limit,),
            ).fetchall()

        results: list[dict[str, Any]] = []
        for row in rows:
            item: dict[str, Any] = {
                "post_id": row["post_id"],
                "author_name": row["author_name"],
                "post_url": row["post_url"],
                "content": row["content"],
                "posted_time": row["posted_time"],
                "extracted_phones": json.loads(row["extracted_phones_json"] or "[]"),
            }
            if include_enriched:
                item.update(
                    {
                        "post_intent": row["post_intent"],
                        "extracted_prices": json.loads(row["extracted_prices_json"] or "[]"),
                        "extracted_areas": json.loads(row["extracted_areas_json"] or "[]"),
                        "matched_keyword": row["matched_keyword"],
                    }
                )
            results.append(item)
        return results
