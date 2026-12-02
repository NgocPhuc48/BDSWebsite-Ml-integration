from __future__ import annotations

import re

# Ký tự ẩn zero-width thường bị chèn vào bài đăng Facebook để lách bộ lọc
ZERO_WIDTH_REGEX = re.compile(r"[\u200b-\u200f\u202a-\u202e\ufeff]")

# Bắt SĐT Việt Nam có phân cách bởi khoảng trắng, dấu chấm, gạch ngang, dấu sao
RAW_PHONE_REGEX = re.compile(
    r"(?<!\d)(?:\+?84|0)(?:[\s.\-_*]{0,2}\d){8,9}(?!\d)"
)

# Đầu số hợp lệ tại Việt Nam: Di động (03, 05, 07, 08, 09 - 10 số) & Cố định (02 - 10 hoặc 11 số)
VALID_VN_PHONE_REGEX = re.compile(r"^(?:0[35789]\d{8}|02\d{8,9})$")

# Bắt mức giá phổ biến trong tin đăng BĐS (VD: 2.5 tỷ, 2ty4, 850 triệu, 15 tr/m2)
PRICE_REGEX = re.compile(
    r"\b\d+(?:[.,]\d+)?\s*(?:tỷ|ty|tỉ|triệu|tr(?:/m2)?)\s*\d*\b",
    re.IGNORECASE,
)

# Bắt diện tích phổ biến (VD: 120m2, 150 m², 5x20m)
AREA_REGEX = re.compile(
    r"\b(?:\d+(?:[.,]\d+)?\s*(?:m2|m²)|\d+(?:[.,]\d+)?\s*[xX*]\s*\d+(?:[.,]\d+)?\s*m?)\b",
    re.IGNORECASE,
)

SPAM_KEYWORDS = (
    "vay tín chấp",
    "giải ngân trong ngày",
    "hỗ trợ nợ xấu",
    "bán sim số đẹp",
    "tuyển cộng tác viên tại nhà",
    "việc nhẹ lương cao",
    "nhận làm bằng",
)

REAL_ESTATE_HINT_KEYWORDS = (
    "bán đất",
    "bán nhà",
    "chính chủ",
    "mặt tiền",
    "sổ đỏ",
    "sổ hồng",
    "thổ cư",
    "m2",
    "m²",
    "chung cư",
    "cần mua",
    "cho thuê",
    "phường",
    "lô góc",
    "đường thông",
)


def clean_post_text(raw_text: str) -> str:
    """Loại bỏ ký tự ẩn zero-width và gom gọn dòng trống thừa."""
    if not raw_text:
        return ""
    cleaned = ZERO_WIDTH_REGEX.sub("", raw_text)
    cleaned = re.sub(r"\r\n?", "\n", cleaned)
    cleaned = re.sub(r"\n{3,}", "\n\n", cleaned)
    return cleaned.strip()


def normalize_phone_number(raw_phone: str) -> str | None:
    """Làm sạch ký tự phân cách và chuẩn hóa mã vùng +84 về đầu 0."""
    candidate = raw_phone.strip()
    if candidate.startswith(("O", "o")):
        candidate = "0" + candidate[1:]

    digits_only = re.sub(r"\D", "", candidate)
    if digits_only.startswith("84") and len(digits_only) in (11, 12):
        digits_only = "0" + digits_only[2:]

    if VALID_VN_PHONE_REGEX.match(digits_only):
        return digits_only
    return None


def extract_phone_numbers(content: str) -> list[str]:
    """Trích xuất danh sách SĐT hợp lệ không trùng lặp từ văn bản."""
    if not content:
        return []

    cleaned_text = clean_post_text(content)
    # Chuyển đổi kiểu viết lách 'O912...', 'O356 111 222' về đầu số '0...'
    preprocessed = re.sub(r"\b[Oo](?=[235789]\d[\s.\-_*]?\d)", "0", cleaned_text)

    phones: list[str] = []
    for raw_match in RAW_PHONE_REGEX.findall(preprocessed):
        normalized = normalize_phone_number(raw_match)
        if normalized and normalized not in phones:
            phones.append(normalized)

    return phones


def extract_prices(content: str) -> list[str]:
    """Trích xuất các cụm thông tin mức giá trong bài viết BĐS."""
    if not content:
        return []
    found: list[str] = []
    for match in PRICE_REGEX.findall(content):
        item = re.sub(r"\s+", " ", match.strip())
        if item.lower() not in {x.lower() for x in found}:
            found.append(item)
    return found


def extract_areas(content: str) -> list[str]:
    """Trích xuất các cụm thông tin diện tích đất/nhà trong bài viết."""
    if not content:
        return []
    found: list[str] = []
    for match in AREA_REGEX.findall(content):
        item = re.sub(r"\s+", " ", match.strip())
        if item.lower() not in {x.lower() for x in found}:
            found.append(item)
    return found


def detect_post_intent(content: str) -> str:
    """Phân loại mục đích tin đăng: SELL (Bán), BUY (Cần mua - Lead), RENT (Thuê)."""
    lowered = content.lower()
    if any(kw in lowered for kw in ("cần mua", "tìm mua", "tài chính tầm", "cần tìm đất", "cần tìm nhà")):
        return "BUY"
    if any(kw in lowered for kw in ("cho thuê", "cần thuê", "thuê mặt bằng", "phòng trọ")):
        return "RENT"
    if any(kw in lowered for kw in ("bán đất", "bán nhà", "chính chủ bán", "cần bán", "ra nhanh", "cắt lỗ")):
        return "SELL"
    return "GENERAL"


def is_irrelevant_spam(content: str) -> bool:
    """Kiểm tra nhanh bài viết có phải rác quảng cáo phi BĐS hay không."""
    lowered = content.lower()
    has_spam_phrase = any(phrase in lowered for phrase in SPAM_KEYWORDS)
    if not has_spam_phrase:
        return False
    # Giữ lại nếu bài đăng thực sự có nhiều từ khóa đặc trưng của BĐS
    re_score = sum(1 for hint in REAL_ESTATE_HINT_KEYWORDS if hint in lowered)
    return re_score < 2
