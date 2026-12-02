from __future__ import annotations

from dataclasses import dataclass, field
from typing import Any


@dataclass
class CrawledPost:
    post_id: str
    author_name: str
    post_url: str
    content: str
    posted_time: str | None
    extracted_phones: list[str] = field(default_factory=list)
    # Các trường mở rộng hỗ trợ phân loại Lead BĐS cho hệ thống NhaTot
    post_intent: str = "GENERAL"
    extracted_prices: list[str] = field(default_factory=list)
    extracted_areas: list[str] = field(default_factory=list)
    matched_keyword: str | None = None

    def to_dict(self, include_enriched: bool = False) -> dict[str, Any]:
        """Chuyển đổi sang dictionary đúng chuẩn JSON yêu cầu."""
        base_data: dict[str, Any] = {
            "post_id": self.post_id,
            "author_name": self.author_name,
            "post_url": self.post_url,
            "content": self.content,
            "posted_time": self.posted_time,
            "extracted_phones": self.extracted_phones,
        }
        if include_enriched:
            base_data.update(
                {
                    "post_intent": self.post_intent,
                    "extracted_prices": self.extracted_prices,
                    "extracted_areas": self.extracted_areas,
                    "matched_keyword": self.matched_keyword,
                }
            )
        return base_data
