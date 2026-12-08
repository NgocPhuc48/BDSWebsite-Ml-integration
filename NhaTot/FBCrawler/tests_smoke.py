from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from src.crawler import build_facebook_search_url, ensure_newest_facebook_url, normalize_playwright_cookies
from src.graphql_parser import parse_graphql_response_text
from src.storage import PostCacheStorage
from src.text_extractor import (
    detect_post_intent,
    extract_areas,
    extract_phone_numbers,
    extract_prices,
    is_irrelevant_spam,
)


class CrawlerUnitSmokeTests(unittest.TestCase):
    def test_phone_extraction_variants(self) -> None:
        sample_text = (
            "Chính chủ bán đất Phường Trường Vinh, giá 2.500.000.000 VNĐ. "
            "LH ngay: 0912.345.678 hoặc +84 987-654-321, số phụ O356 111 222."
        )
        phones = extract_phone_numbers(sample_text)
        self.assertEqual(phones, ["0912345678", "0987654321", "0356111222"])

    def test_price_area_and_intent_detection(self) -> None:
        sell_text = "Cần bán gấp lô đất 125m2 (5x25m) mặt tiền đường 12m giá 2,45 tỷ có thương lượng"
        self.assertEqual(detect_post_intent(sell_text), "SELL")
        self.assertTrue(any("2,45 tỷ" in p for p in extract_prices(sell_text)))
        self.assertEqual(len(extract_areas(sell_text)), 2)

        buy_text = "Tài chính tầm 1.8 tỷ cần mua đất khu vực Vinh Hưng hoặc Vinh Phú"
        self.assertEqual(detect_post_intent(buy_text), "BUY")

        spam_text = "Hỗ trợ vay tín chấp giải ngân trong ngày thủ tục CMND"
        self.assertTrue(is_irrelevant_spam(spam_text))

    def test_graphql_ndjson_parsing(self) -> None:
        mock_story_line = "for (;;);" + json.dumps(
            {
                "data": {
                    "serpResponse": {
                        "results": {
                            "edges": [
                                {
                                    "node": {
                                        "__typename": "Story",
                                        "post_id": "998877665544",
                                        "wwwURL": "https://www.facebook.com/groups/bdsnghean/posts/998877665544/?__cft__[0]=abc&__tn__=R",
                                        "comet_sections": {
                                            "content": {
                                                "story": {
                                                    "message": {
                                                        "text": "Chính chủ bán nhà 2 tầng Thành Vinh 110m2 giá 3.2 tỷ LH 0905.123.456"
                                                    }
                                                }
                                            },
                                            "context_layout": {
                                                "story": {
                                                    "actors": [{"name": "Trần Văn Minh"}],
                                                    "creation_time": 1764220000,
                                                }
                                            },
                                        },
                                    }
                                }
                            ]
                        }
                    }
                }
            }
        )
        posts = parse_graphql_response_text(mock_story_line, matched_keyword="bán nhà Thành Vinh")
        self.assertEqual(len(posts), 1)
        post = posts[0]
        self.assertEqual(post.post_id, "998877665544")
        self.assertEqual(post.author_name, "Trần Văn Minh")
        self.assertEqual(post.post_url, "https://www.facebook.com/groups/bdsnghean/posts/998877665544/")
        self.assertEqual(post.extracted_phones, ["0905123456"])
        self.assertEqual(post.post_intent, "SELL")

    def test_sqlite_deduplication_cache(self) -> None:
        with tempfile.TemporaryDirectory() as tmp_dir:
            db_file = Path(tmp_dir) / "test_cache.db"
            storage = PostCacheStorage(db_file)
            posts = parse_graphql_response_text(
                json.dumps(
                    {
                        "__typename": "Story",
                        "post_id": "1234567890",
                        "actors": [{"name": "User A"}],
                        "message": {"text": "Bán đất Cửa Lò diện tích 150m2 LH 0911222333"},
                        "creation_time": 1764220000,
                    }
                )
            )
            self.assertFalse(storage.is_post_cached("1234567890"))
            inserted_first = storage.save_posts(posts)
            inserted_second = storage.save_posts(posts)
            self.assertEqual(inserted_first, 1)
            self.assertEqual(inserted_second, 0)
            self.assertTrue(storage.is_post_cached("1234567890"))

    def test_cookie_and_url_helpers(self) -> None:
        url = build_facebook_search_url("bán đất TP Vinh", sort_by_recent=True)
        self.assertIn("filters=", url)
        url_forced = build_facebook_search_url("bán đất TP Vinh", sort_by_recent=False)
        self.assertIn("filters=", url_forced)
        self.assertEqual(url, url_forced)

        self.assertIn(
            "sorting_setting=CHRONOLOGICAL",
            ensure_newest_facebook_url("https://www.facebook.com/groups/bdsnghean?sorting_setting=TOP_POSTS"),
        )
        self.assertIn(
            "filters=",
            ensure_newest_facebook_url("https://www.facebook.com/groups/bdsnghean/search/?q=dat"),
        )
        top_rewritten = ensure_newest_facebook_url("https://www.facebook.com/search/top?q=dat")
        self.assertIn("/search/posts", top_rewritten)
        self.assertIn("filters=", top_rewritten)

        cookies = normalize_playwright_cookies(
            [{"name": "c_user", "value": "10001", "sameSite": "no_restriction", "expirationDate": 1800000000}]
        )
        self.assertEqual(cookies[0]["sameSite"], "None")
        self.assertEqual(cookies[0]["expires"], 1800000000.0)


if __name__ == "__main__":
    unittest.main()
