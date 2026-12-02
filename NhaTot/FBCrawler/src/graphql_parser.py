from __future__ import annotations

import base64
import json
import re
from datetime import datetime, timedelta, timezone
from typing import Any, Iterator
from urllib.parse import parse_qsl, urlencode, urlsplit, urlunsplit

from .models import CrawledPost
from .text_extractor import (
    clean_post_text,
    detect_post_intent,
    extract_areas,
    extract_phone_numbers,
    extract_prices,
)

VN_TIMEZONE = timezone(timedelta(hours=7))

POST_ID_URL_REGEX = re.compile(
    r"(?:/posts/|/permalink/|story_fbid=|multi_permalinks=|/videos/)(pfbid[A-Za-z0-9]+|\d{8,})"
)
PFBID_INLINE_REGEX = re.compile(r"(pfbid[A-Za-z0-9]{15,})")
ESSENTIAL_QUERY_KEYS = {"story_fbid", "id", "fbid", "multi_permalinks"}


def clean_facebook_url(raw_url: str | None) -> str | None:
    """Loại bỏ các tham số tracking dài dòng (__cft__, __tn__, mibextid) khỏi URL bài đăng."""
    if not raw_url or not isinstance(raw_url, str) or "facebook.com" not in raw_url:
        return None
    try:
        parts = urlsplit(raw_url.strip())
        kept_params = [
            (k, v) for k, v in parse_qsl(parts.query) if k in ESSENTIAL_QUERY_KEYS
        ]
        clean_query = urlencode(kept_params)
        return urlunsplit((parts.scheme or "https", parts.netloc, parts.path, clean_query, ""))
    except Exception:
        return raw_url.strip()


def decode_relay_post_id(encoded_id: str) -> str | None:
    """Giải mã Relay ID dạng Base64 (VD: UzpfSTEwMDA... -> post_id số thực tế)."""
    try:
        padded = encoded_id + "=" * (-len(encoded_id) % 4)
        decoded = base64.b64decode(padded).decode("utf-8", errors="ignore")
        pfbid_match = PFBID_INLINE_REGEX.search(decoded)
        if pfbid_match:
            return pfbid_match.group(1)
        numeric_parts = re.findall(r"\d{8,}", decoded)
        if numeric_parts:
            return numeric_parts[-1]
    except Exception:
        pass
    return None


def find_all_texts_by_key_pair(
    data: Any, parent_key: str, child_key: str, max_depth: int = 10
) -> list[str]:
    """Thu thập mọi chuỗi khớp cặp khóa cha-con (VD: message -> text) bao gồm cả bài share đính kèm."""
    results: list[str] = []
    if max_depth < 0 or not isinstance(data, (dict, list)):
        return results

    if isinstance(data, dict):
        parent_val = data.get(parent_key)
        if isinstance(parent_val, dict):
            child_val = parent_val.get(child_key)
            if isinstance(child_val, str) and child_val.strip():
                results.append(child_val.strip())

        for value in data.values():
            for text in find_all_texts_by_key_pair(value, parent_key, child_key, max_depth - 1):
                if text not in results:
                    results.append(text)

    elif isinstance(data, list):
        for item in data:
            for text in find_all_texts_by_key_pair(item, parent_key, child_key, max_depth - 1):
                if text not in results:
                    results.append(text)

    return results


def find_first_key_value(data: Any, target_key: str, max_depth: int = 9) -> Any:
    """Tìm giá trị đầu tiên của khóa bất kỳ trong cây con có giới hạn độ sâu."""
    if max_depth < 0 or not isinstance(data, (dict, list)):
        return None

    if isinstance(data, dict):
        if target_key in data and data[target_key] is not None:
            return data[target_key]
        for value in data.values():
            found = find_first_key_value(value, target_key, max_depth - 1)
            if found is not None:
                return found
    elif isinstance(data, list):
        for item in data:
            found = find_first_key_value(item, target_key, max_depth - 1)
            if found is not None:
                return found

    return None


def extract_post_from_story_node(
    story_node: dict[str, Any], matched_keyword: str | None = None
) -> CrawledPost | None:
    """Chuyển đổi một node Story từ JSON của Facebook sang đối tượng CrawledPost chuẩn."""
    # 1. Lấy nội dung chính + nội dung bài đính kèm (nếu là bài share lại vào hội nhóm BĐS)
    text_segments = find_all_texts_by_key_pair(story_node, "message", "text", max_depth=10)
    if not text_segments:
        return None

    combined_content = clean_post_text("\n\n".join(text_segments))
    if len(combined_content) < 12:
        return None

    # 2. Lấy tên tác giả đăng bài
    author_name = None
    actors = find_first_key_value(story_node, "actors", max_depth=8)
    if isinstance(actors, list) and actors and isinstance(actors[0], dict):
        author_name = actors[0].get("name")
    if not author_name:
        owning_profile = find_first_key_value(story_node, "owning_profile", max_depth=7)
        if isinstance(owning_profile, dict):
            author_name = owning_profile.get("name")

    # 3. Lấy thời gian đăng (chuyển sang múi giờ Việt Nam UTC+7 chuẩn ISO 8601)
    creation_ts = (
        find_first_key_value(story_node, "creation_time", max_depth=9)
        or find_first_key_value(story_node, "publish_time", max_depth=9)
    )
    posted_time: str | None = None
    if isinstance(creation_ts, (int, float)) and creation_ts > 1_000_000_000:
        posted_time = datetime.fromtimestamp(creation_ts, tz=VN_TIMEZONE).isoformat()

    # 4. Lấy URL bài viết
    raw_url = (
        story_node.get("wwwURL")
        or find_first_key_value(story_node, "wwwURL", max_depth=7)
        or find_first_key_value(story_node, "permalink_url", max_depth=7)
        or story_node.get("url")
    )
    if not raw_url:
        # Duyệt nhánh metadata của comet_sections để lấy link permalink của bài
        metadata_list = find_first_key_value(story_node, "metadata", max_depth=8)
        if isinstance(metadata_list, list):
            for meta_item in metadata_list:
                if isinstance(meta_item, dict):
                    candidate = find_first_key_value(meta_item, "url", max_depth=4)
                    if isinstance(candidate, str) and "facebook.com" in candidate:
                        raw_url = candidate
                        break

    clean_url = clean_facebook_url(raw_url)

    # 5. Xác định post_id duy nhất
    post_id = str(
        story_node.get("post_id")
        or find_first_key_value(story_node, "post_id", max_depth=5)
        or find_first_key_value(story_node, "top_level_post_id", max_depth=6)
        or ""
    ).strip()

    if not post_id and clean_url:
        url_match = POST_ID_URL_REGEX.search(clean_url)
        if url_match:
            post_id = url_match.group(1)

    if not post_id and isinstance(story_node.get("id"), str):
        post_id = decode_relay_post_id(story_node["id"]) or ""

    if not post_id:
        return None

    if not clean_url:
        clean_url = f"https://www.facebook.com/{post_id}"

    return CrawledPost(
        post_id=post_id,
        author_name=str(author_name or "Unknown").strip(),
        post_url=clean_url,
        content=combined_content,
        posted_time=posted_time,
        extracted_phones=extract_phone_numbers(combined_content),
        post_intent=detect_post_intent(combined_content),
        extracted_prices=extract_prices(combined_content),
        extracted_areas=extract_areas(combined_content),
        matched_keyword=matched_keyword,
    )


def walk_story_objects(node: Any, matched_keyword: str | None = None) -> Iterator[CrawledPost]:
    """Duyệt đệ quy cấu trúc JSON để tìm tất cả các node bài viết Story."""
    if isinstance(node, dict):
        is_story_candidate = (
            node.get("__typename") == "Story"
            or ("comet_sections" in node and isinstance(node["comet_sections"], dict))
        )
        if is_story_candidate:
            parsed_post = extract_post_from_story_node(node, matched_keyword=matched_keyword)
            if parsed_post is not None:
                yield parsed_post
                return

        for value in node.values():
            yield from walk_story_objects(value, matched_keyword=matched_keyword)

    elif isinstance(node, list):
        for item in node:
            yield from walk_story_objects(item, matched_keyword=matched_keyword)


def parse_graphql_response_text(
    raw_body: str, matched_keyword: str | None = None
) -> list[CrawledPost]:
    """
    Phân tích chuỗi phản hồi NDJSON từ /api/graphql/ hoặc thẻ <script type="application/json">.
    Tự động xử lý tiền tố bảo mật 'for (;;);' và khử trùng lặp trong cùng gói tin.
    """
    posts: list[CrawledPost] = []
    seen_ids: set[str] = set()

    for line in raw_body.splitlines():
        stripped = line.strip()
        if not stripped:
            continue
        if stripped.startswith("for (;;);"):
            stripped = stripped[len("for (;;);"):].strip()

        try:
            json_obj = json.loads(stripped)
        except json.JSONDecodeError:
            continue

        for post in walk_story_objects(json_obj, matched_keyword=matched_keyword):
            if post.post_id not in seen_ids:
                seen_ids.add(post.post_id)
                posts.append(post)

    return posts
