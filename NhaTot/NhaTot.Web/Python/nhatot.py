"""
Tool cao gop 2 nguon: www.nhatot.com + batdongsan.com.vn (Python + Selenium, toc do thap).
Ho tro 2 che do dung cho do an NhaTot:
  1) --mode demand (Luong 1 - Tim theo nhu cau/tu khoa):
     Dung URL tim kiem theo tu khoa + khoang gia, quet nhanh 1-2 trang, cham diem >= 80%.
  2) --mode ml (Luong 2 - Cao hang loat huan luyen mo hinh dinh gia AI):
     Quet chi tiet 2 tang va tu dong loc sach gia ao/thoa thuan/gia an (2.xxx ty).

Cach chay tren may Windows:
  # Luong 1 (tim theo nhu cau):
  python crawl_gop_nhatot_bds.py --mode demand --tinh nghe-an --keyword "Truong Thi nha pho" --gia-min 2 --gia-max 3 --dt-min 80 --dt-max 120 --pages 1

  # Luong 2 (lay tap du lieu sach cho mo hinh dinh gia):
  python crawl_gop_nhatot_bds.py --mode ml --tinh nghe-an --pages 3 --max-items 30

  # Tu kiem thu offline:
  python crawl_gop_nhatot_bds.py --test
"""

import argparse
import hashlib
import json
import random
import re
import time
import unicodedata
from datetime import datetime
from typing import Any, Dict, List, Optional, Set, Tuple
from urllib.parse import quote_plus, urlencode, urljoin, urlparse

import pandas as pd
from bs4 import BeautifulSoup


ALLOWED_HOSTS_BY_SOURCE = {
    "nhatot": {"www.nhatot.com", "nhatot.com"},
    "bds": {"batdongsan.com.vn", "www.batdongsan.com.vn"},
}

UNIFIED_COLUMNS = [
    "Nguon",
    "MaTinNguon",
    "URLTin",
    "TieuDe",
    "LoaiGiaoDich",
    "LoaiBDSNguon",
    "TinhNguon",
    "QuanHuyenNguon",
    "PhuongXaNguon",
    "DiaChiMoTa",
    "GiaGocText",
    "GiaRaoVND",
    "DienTich",
    "MatTienM",
    "ChieuSauM",
    "SoTang",
    "SoPhongNgu",
    "SoWC",
    "Huong",
    "PhapLy",
    "NoiThat",
    "ViDo",
    "KinhDo",
    "MoTa",
    "DanhSachAnh",
    "HashNoiDung",
    "NgayThuThap",
    "TrangThaiXuLy",
    "DoTuongThich",
]


# ==========================================================
# 1. DUNG URL TIM KIEM THEO TU KHOA & KHOANG GIA (LUONG 1)
# ==========================================================
def build_search_urls(
    tinh: str = "nghe-an",
    loai_giao_dich: str = "BAN",
    keyword: str = "",
    gia_min_ty: Optional[float] = None,
    gia_max_ty: Optional[float] = None,
) -> Dict[str, str]:
    """Tao URL trang tim kiem cho nhatot.com, batdongsan.com.vn va link mo tay tren Facebook."""
    gd = (loai_giao_dich or "BAN").upper()
    kw = (keyword or "").strip()

    # 1. www.nhatot.com
    nt_slug = f"mua-ban-bat-dong-san-{tinh}" if gd == "BAN" else f"thue-bat-dong-san-{tinh}"
    nt_params: Dict[str, str] = {}
    if kw:
        nt_params["q"] = kw
    if gia_min_ty is not None or gia_max_ty is not None:
        lo = int((gia_min_ty or 0) * 1_000_000_000)
        hi = int(gia_max_ty * 1_000_000_000) if gia_max_ty is not None else "*"
        nt_params["price"] = f"{lo}-{hi}"
    nhatot_url = f"https://www.nhatot.com/{nt_slug}" + (f"?{urlencode(nt_params)}" if nt_params else "")

    # 2. batdongsan.com.vn
    bds_slug = f"nha-dat-ban-{tinh}" if gd == "BAN" else f"nha-dat-cho-thue-{tinh}"
    bds_params: Dict[str, str] = {}
    if kw:
        bds_params["k"] = kw
    bds_url = f"https://batdongsan.com.vn/{bds_slug}" + (f"?{urlencode(bds_params)}" if bds_params else "")

    # 3. Link tim kiem Facebook theo cung tu khoa
    tinh_text = "Nghệ An" if tinh == "nghe-an" else "Hà Tĩnh"
    fb_query = f"{'bán' if gd == 'BAN' else 'cho thuê'} {kw} {tinh_text}".strip()
    fb_search_url = f"https://www.facebook.com/search/posts/?q={quote_plus(fb_query)}"

    return {"nhatot": nhatot_url, "bds": bds_url, "fb_manual_url": fb_search_url}


# ==========================================================
# 2. TIEN ICH CHUNG (CHUAN HOA, GIA, DIEN TICH, CAPTCHA)
# ==========================================================
def bo_dau(text: Optional[str]) -> str:
    s = unicodedata.normalize("NFD", str(text or ""))
    s = "".join(c for c in s if unicodedata.category(c) != "Mn")
    return s.replace("đ", "d").replace("Đ", "d").lower().strip()


def parse_so_thuc(val: Any) -> Optional[float]:
    if val is None or val == "":
        return None
    if isinstance(val, (int, float)):
        return float(val)
    m = re.search(r"\d+(?:[.,]\d+)?", str(val))
    return float(m.group(0).replace(",", ".")) if m else None


def parse_so_nguyen(val: Any) -> Optional[int]:
    f = parse_so_thuc(val)
    return int(round(f)) if f is not None else None


def parse_dien_tich(text: str) -> Optional[float]:
    m = re.search(r"(\d+(?:[.,]\d+)?)\s*(?:m²|m2|met vuong)\b", bo_dau(text))
    return float(m.group(1).replace(",", ".")) if m else None


def parse_gia_text(text: str, dien_tich: Optional[float] = None) -> Tuple[str, Optional[float]]:
    s = bo_dau(text)
    m_m2 = re.search(r"(\d+(?:[.,]\d+)?)\s*(?:trieu|tr)\s*/\s*(?:m2|m²)", s)
    if m_m2:
        don_gia = float(m_m2.group(1).replace(",", ".")) * 1e6
        return m_m2.group(0).strip(), (round(don_gia * dien_tich, 0) if dien_tich else None)

    m_masked = re.search(r"(\d+)(?:[.,](\d*))?\s*x+\s*(?:ty|ti)\b", s)
    if m_masked:
        n = int(m_masked.group(1))
        dec = m_masked.group(2) or ""
        if not dec:
            return m_masked.group(0).strip(), (n + 0.5) * 1e9
        base = float(f"{n}.{dec}")
        step = 10 ** (-len(dec))
        return m_masked.group(0).strip(), (base + step / 2) * 1e9

    m_ty = re.search(r"(\d+(?:[.,]\d+)?)\s*(?:ty|ti)\b", s)
    if m_ty:
        return m_ty.group(0).strip(), float(m_ty.group(1).replace(",", ".")) * 1e9

    m_tr = re.search(r"(\d+(?:[.,]\d+)?)\s*(?:trieu|tr)\b", s)
    if m_tr:
        return m_tr.group(0).strip(), float(m_tr.group(1).replace(",", ".")) * 1e6

    if "thoa thuan" in s:
        return "Thỏa thuận", None
    return "Chưa rõ", None


def tao_hash_noi_dung(tieu_de: str, gia_vnd: Optional[float], dien_tich: Optional[float]) -> str:
    norm = f"{bo_dau(tieu_de)}|{gia_vnd or ''}|{dien_tich or ''}"
    return hashlib.sha256(norm.encode("utf-8")).hexdigest()


def kiem_tra_chan_hoac_captcha(html: str, title: str = "") -> Optional[str]:
    norm = bo_dau(f"{title} {html[:4500]}")
    if any(k in norm for k in ("just a moment", "verify you are human", "g-recaptcha", "captcha", "cf-challenge", "attention required")):
        return "STOPPED_CAPTCHA_OR_CLOUDFLARE"
    if 'type="password"' in html.lower() and ("dang nhap" in norm or "login" in norm):
        return "STOPPED_LOGIN_REQUIRED"
    return None


def tao_record_rong(nguon: str, tinh_mac_dinh: str, loai_giao_dich: str = "BAN") -> Dict[str, Any]:
    rec = {col: "" for col in UNIFIED_COLUMNS}
    rec.update(
        {
            "Nguon": nguon,
            "LoaiGiaoDich": loai_giao_dich,
            "TinhNguon": tinh_mac_dinh,
            "GiaRaoVND": None,
            "DienTich": None,
            "MatTienM": None,
            "ChieuSauM": None,
            "SoTang": None,
            "SoPhongNgu": None,
            "SoWC": None,
            "ViDo": None,
            "KinhDo": None,
            "DanhSachAnh": "[]",
            "NgayThuThap": datetime.now().isoformat(timespec="seconds"),
            "TrangThaiXuLy": "CHO_CHI_TIET",
            "DoTuongThich": None,
        }
    )
    return rec


# ==========================================================
# 3. PARSER NGUON 1: WWW.NHATOT.COM (__NEXT_DATA__)
# ==========================================================
def _doc_next_data(soup: BeautifulSoup) -> Optional[Dict[str, Any]]:
    tag = soup.find("script", id="__NEXT_DATA__")
    if not tag or not tag.string:
        return None
    try:
        return json.loads(tag.string)
    except json.JSONDecodeError:
        return None


def _tim_ads_nhatot(obj: Any) -> List[Dict[str, Any]]:
    if isinstance(obj, dict):
        if isinstance(obj.get("ads"), list) and obj["ads"] and isinstance(obj["ads"][0], dict):
            if "list_id" in obj["ads"][0] or "subject" in obj["ads"][0]:
                return obj["ads"]
        for v in obj.values():
            found = _tim_ads_nhatot(v)
            if found:
                return found
    elif isinstance(obj, list):
        for el in obj:
            found = _tim_ads_nhatot(el)
            if found:
                return found
    return []


def _tim_detail_nhatot(obj: Any) -> Tuple[Optional[Dict[str, Any]], List[Dict[str, Any]]]:
    if isinstance(obj, dict):
        if isinstance(obj.get("ad"), dict) and ("body" in obj["ad"] or "list_id" in obj["ad"]):
            return obj["ad"], (obj.get("parameters") if isinstance(obj.get("parameters"), list) else [])
        for v in obj.values():
            ad, params = _tim_detail_nhatot(v)
            if ad:
                return ad, params
    elif isinstance(obj, list):
        for el in obj:
            ad, params = _tim_detail_nhatot(el)
            if ad:
                return ad, params
    return None, []


def parse_nhatot_listing(soup: BeautifulSoup, tinh_mac_dinh: str, loai_giao_dich: str = "BAN") -> List[Dict[str, Any]]:
    payload = _doc_next_data(soup)
    records: List[Dict[str, Any]] = []
    if payload:
        for ad in _tim_ads_nhatot(payload):
            list_id = str(ad.get("list_id") or ad.get("ad_id") or "").strip()
            tieu_de = str(ad.get("subject") or "").strip()
            if not list_id or not tieu_de:
                continue
            rec = tao_record_rong("NHATOT", tinh_mac_dinh, loai_giao_dich)
            gia_so = parse_so_thuc(ad.get("price"))
            gia_goc = str(ad.get("price_string") or (f"{gia_so:,.0f} đ" if gia_so else "Thỏa thuận")).strip()
            dien_tich = parse_so_thuc(ad.get("size")) or parse_dien_tich(tieu_de)
            if gia_so is None:
                _, gia_so = parse_gia_text(gia_goc, dien_tich)

            rec.update(
                {
                    "MaTinNguon": list_id,
                    "URLTin": urljoin("https://www.nhatot.com/", str(ad.get("url") or f"{list_id}.htm")),
                    "TieuDe": tieu_de,
                    "LoaiBDSNguon": str(ad.get("category_name") or "").strip(),
                    "TinhNguon": str(ad.get("region_name") or tinh_mac_dinh).strip(),
                    "QuanHuyenNguon": str(ad.get("area_name") or "").strip(),
                    "PhuongXaNguon": str(ad.get("ward_name") or "").strip(),
                    "GiaGocText": gia_goc,
                    "GiaRaoVND": gia_so,
                    "DienTich": dien_tich,
                    "ViDo": parse_so_thuc(ad.get("latitude")),
                    "KinhDo": parse_so_thuc(ad.get("longitude")),
                    "MoTa": str(ad.get("body") or "").strip(),
                    "DanhSachAnh": json.dumps(ad.get("images") or [], ensure_ascii=False),
                    "HashNoiDung": tao_hash_noi_dung(tieu_de, gia_so, dien_tich),
                }
            )
            records.append(rec)
    return records


def enrich_nhatot_detail(rec: Dict[str, Any], soup: BeautifulSoup) -> Dict[str, Any]:
    out = dict(rec)
    payload = _doc_next_data(soup)
    if payload:
        ad, params = _tim_detail_nhatot(payload)
        if ad:
            pmap = {str(p.get("id", "")).lower(): str(p.get("value", "")).strip() for p in params if p.get("id")}
            out["MoTa"] = str(ad.get("body") or out["MoTa"]).strip()
            out["DiaChiMoTa"] = ", ".join(
                p for p in [str(ad.get("street_name") or "").strip(), out["PhuongXaNguon"], out["QuanHuyenNguon"], out["TinhNguon"]] if p
            )
            out["MatTienM"] = parse_so_thuc(ad.get("width") or pmap.get("width")) or out["MatTienM"]
            out["ChieuSauM"] = parse_so_thuc(ad.get("length") or pmap.get("length")) or out["ChieuSauM"]
            out["SoTang"] = parse_so_nguyen(ad.get("floors") or pmap.get("floors")) or out["SoTang"]
            out["SoPhongNgu"] = parse_so_nguyen(ad.get("rooms") or pmap.get("rooms")) or out["SoPhongNgu"]
            out["SoWC"] = parse_so_nguyen(ad.get("toilets") or pmap.get("toilets")) or out["SoWC"]
            out["Huong"] = pmap.get("direction") or pmap.get("balconydirection") or ""
            out["PhapLy"] = pmap.get("property_legal_document") or ""
            out["NoiThat"] = pmap.get("furnishing_sell") or pmap.get("furnishing_rent") or ""
            out["ViDo"] = parse_so_thuc(ad.get("latitude")) or out["ViDo"]
            out["KinhDo"] = parse_so_thuc(ad.get("longitude")) or out["KinhDo"]
            if ad.get("images"):
                out["DanhSachAnh"] = json.dumps(ad["images"], ensure_ascii=False)
            out["TrangThaiXuLy"] = "DA_BOC_CHI_TIET" if out["MoTa"] else "LOI_BOC_TACH"
            return out
    out["TrangThaiXuLy"] = "LOI_BOC_TACH"
    return out


# ==========================================================
# 4. PARSER NGUON 2: BATDONGSAN.COM.VN (LISTING + DETAIL)
# ==========================================================
def parse_bds_listing(soup: BeautifulSoup, tinh_mac_dinh: str, loai_giao_dich: str = "BAN") -> List[Dict[str, Any]]:
    cards = soup.select("div.js__card, div.re__card-full")
    if not cards:
        cards = [
            a.find_parent(["div", "article"])
            for a in soup.find_all("a", href=True)
            if ("/ban-" in a["href"] or "/cho-thue-" in a["href"]) and len(a.get_text(strip=True)) > 20
        ]
        cards = [c for c in cards if c is not None]

    records: List[Dict[str, Any]] = []
    seen_ids: Set[str] = set()

    for card in cards:
        link_el = card.select_one("a.js__product-link-for-product-id, a[href*='-pr']") or card.find("a", href=True)
        if not link_el or not link_el.get("href"):
            continue

        url_tin = urljoin("https://batdongsan.com.vn/", link_el["href"].split("?")[0])
        m_pr = re.search(r"-pr(\d+)", url_tin)
        ma_tin = card.get("prid") or (m_pr.group(1) if m_pr else hashlib.md5(url_tin.encode()).hexdigest()[:12])
        ma_tin = str(ma_tin).strip()
        if ma_tin in seen_ids:
            continue

        title_el = card.select_one(".js__card-title, .re__card-title, h3") or link_el
        tieu_de = title_el.get_text(" ", strip=True)
        if not tieu_de:
            continue

        area_el = card.select_one(".re__card-config-area, [class*='area']")
        price_el = card.select_one(".re__card-config-price, [class*='price']")
        loc_el = card.select_one(".re__card-location, [class*='location']")

        full_text = card.get_text(" ", strip=True)
        dien_tich = parse_dien_tich(area_el.get_text(" ", strip=True) if area_el else full_text)
        gia_goc, gia_vnd = parse_gia_text(price_el.get_text(" ", strip=True) if price_el else full_text, dien_tich)
        if gia_goc == "Chưa rõ" and dien_tich is None:
            continue

        raw_loc = (loc_el.get_text(" ", strip=True) if loc_el else "").replace("·", "").strip()
        parts = [p.strip() for p in raw_loc.split(",") if p.strip()]
        quan_huyen = parts[0] if len(parts) >= 2 else ""
        tinh = parts[-1] if parts else tinh_mac_dinh

        rec = tao_record_rong("BATDONGSAN", tinh_mac_dinh, loai_giao_dich)
        rec.update(
            {
                "MaTinNguon": ma_tin,
                "URLTin": url_tin,
                "TieuDe": tieu_de,
                "TinhNguon": tinh,
                "QuanHuyenNguon": quan_huyen,
                "DiaChiMoTa": raw_loc,
                "GiaGocText": gia_goc,
                "GiaRaoVND": gia_vnd,
                "DienTich": dien_tich,
                "HashNoiDung": tao_hash_noi_dung(tieu_de, gia_vnd, dien_tich),
            }
        )
        seen_ids.add(ma_tin)
        records.append(rec)

    return records


def enrich_bds_detail(rec: Dict[str, Any], soup: BeautifulSoup) -> Dict[str, Any]:
    out = dict(rec)
    desc_el = soup.select_one(".re__section-body.re__detail-content, .js__pr-description")
    out["MoTa"] = desc_el.get_text(" ", strip=True) if desc_el else ""

    addr_el = soup.select_one(".re__pr-short-description, .js__pr-address")
    if addr_el:
        out["DiaChiMoTa"] = addr_el.get_text(" ", strip=True)

    for item in soup.select(".re__pr-specs-content-item"):
        k_el = item.select_one(".re__pr-specs-content-item-title")
        v_el = item.select_one(".re__pr-specs-content-item-value")
        if not k_el or not v_el:
            continue
        k = bo_dau(k_el.get_text(" ", strip=True))
        v = v_el.get_text(" ", strip=True)
        if "phap ly" in k:
            out["PhapLy"] = v
        elif "huong nha" in k or "huong dat" in k:
            out["Huong"] = v
        elif "mat tien" in k:
            out["MatTienM"] = parse_so_thuc(v)
        elif "so tang" in k:
            out["SoTang"] = parse_so_nguyen(v)
        elif "phong ngu" in k:
            out["SoPhongNgu"] = parse_so_nguyen(v)
        elif "toilet" in k or "phong tam" in k or "ve sinh" in k:
            out["SoWC"] = parse_so_nguyen(v)
        elif "noi that" in k:
            out["NoiThat"] = v

    imgs = [img.get("src") or img.get("data-src") for img in soup.select(".re__media-thumb-item img, .re__pr-media-slide img")]
    imgs = [u for u in imgs if u and u.startswith("http")]
    if imgs:
        out["DanhSachAnh"] = json.dumps(imgs[:10], ensure_ascii=False)

    out["TrangThaiXuLy"] = "DA_BOC_CHI_TIET" if out["MoTa"] else "LOI_BOC_TACH"
    return out


# ==========================================================
# 5. CHAM DIEM TUONG THICH >= 80% (LUONG 1) & LAM SACH ML (LUONG 2)
# ==========================================================
def _diem_khoang(val: Optional[float], lo: Optional[float], hi: Optional[float], bien_do: float = 0.20) -> Optional[float]:
    if val is None or val <= 0:
        return None
    if lo is None and hi is None:
        return 1.0
    if lo is not None and val < lo:
        return max(0.0, 1.0 - ((lo - val) / lo) / bien_do) if lo > 0 else 0.0
    if hi is not None and val > hi:
        return max(0.0, 1.0 - ((val - hi) / hi) / bien_do) if hi > 0 else 0.0
    return 1.0


def cham_diem_va_loc_nhu_cau(
    df: pd.DataFrame,
    keyword: str = "",
    gia_min_ty: Optional[float] = None,
    gia_max_ty: Optional[float] = None,
    dt_min: Optional[float] = None,
    dt_max: Optional[float] = None,
    nguong: float = 80.0,
) -> pd.DataFrame:
    if df.empty:
        return df

    kw_tokens = [t for t in bo_dau(keyword).split() if len(t) >= 2]
    g_min = gia_min_ty * 1e9 if gia_min_ty is not None else None
    g_max = gia_max_ty * 1e9 if gia_max_ty is not None else None

    scores: List[float] = []
    for _, row in df.iterrows():
        full_text = bo_dau(
            f"{row.get('TieuDe', '')} {row.get('MoTa', '')} "
            f"{row.get('PhuongXaNguon', '')} {row.get('QuanHuyenNguon', '')} {row.get('DiaChiMoTa', '')}"
        )
        tong_w = 0.0
        tong_d = 0.0

        # 1. Tu khoa / vi tri / loai BDS (45%)
        if kw_tokens:
            s_kw = sum(1 for t in kw_tokens if t in full_text) / len(kw_tokens)
            tong_d += s_kw * 45.0
            tong_w += 45.0

        # 2. Ngan sach (35%)
        if g_min is not None or g_max is not None:
            s_gia = _diem_khoang(row.get("GiaRaoVND"), g_min, g_max, bien_do=0.20)
            if s_gia is not None:
                tong_d += s_gia * 35.0
                tong_w += 35.0

        # 3. Dien tich (20%)
        if dt_min is not None or dt_max is not None:
            s_dt = _diem_khoang(row.get("DienTich"), dt_min, dt_max, bien_do=0.25)
            tong_d += (s_dt or 0.0) * 20.0
            tong_w += 20.0

        pct = round((tong_d / tong_w) * 100.0, 2) if tong_w > 0 else 100.0
        scores.append(pct)

    out = df.copy()
    out["DoTuongThich"] = scores
    out = out[out["DoTuongThich"] >= nguong].sort_values("DoTuongThich", ascending=False).reset_index(drop=True)
    return out


def lam_sach_cho_mo_hinh_ml(df: pd.DataFrame) -> pd.DataFrame:
    """Luong 2: Giu lai cac tin co GiaRaoVND thuc va DienTich hop le de huan luyen AI dinh gia."""
    if df.empty:
        return df
    out = df.copy()
    # Loai gia an (2.xxx ty), thoa thuan, gia ao (< 100 trieu hoac > 200 ty) va dien tich loi
    mask_gia_sach = (
        out["GiaRaoVND"].notna()
        & (out["GiaRaoVND"] >= 100_000_000)
        & (out["GiaRaoVND"] <= 200_000_000_000)
        & (~out["GiaGocText"].astype(str).str.lower().str.contains("x|thỏa thuận|thoa thuan", regex=True))
    )
    mask_dt_sach = out["DienTich"].notna() & (out["DienTich"] >= 15) & (out["DienTich"] <= 10_000)
    return out[mask_gia_sach & mask_dt_sach].reset_index(drop=True)


# ==========================================================
# 6. DIEU PHOI CAO GOP 2 NGUON (TOC DO THAP + CHONG TRUNG)
# ==========================================================
def build_driver(headless: bool = False):
    from selenium import webdriver
    from selenium.webdriver.chrome.options import Options

    options = Options()
    if headless:
        options.add_argument("--headless=new")
    else:
        options.add_argument("--start-maximized")
    options.add_argument("--disable-blink-features=AutomationControlled")
    options.add_argument(
        "--user-agent=Mozilla/5.0 (Windows NT 10.0; Win64; x64) "
        "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36"
    )
    return webdriver.Chrome(options=options)


def scrape_one_source(
    driver,
    source_key: str,
    start_url: str,
    tinh_mac_dinh: str,
    loai_giao_dich: str = "BAN",
    max_pages: int = 2,
    max_items: int = 10,
    fetch_details: bool = True,
) -> List[Dict[str, Any]]:
    allowed = ALLOWED_HOSTS_BY_SOURCE[source_key]
    collected: List[Dict[str, Any]] = []
    seen_ids: Set[str] = set()

    for page in range(1, max_pages + 1):
        if page == 1:
            url = start_url
        elif source_key == "nhatot":
            sep = "&" if "?" in start_url else "?"
            url = f"{start_url}{sep}page={page}"
        else:
            parsed = urlparse(start_url)
            base_no_q = f"{parsed.scheme}://{parsed.netloc}{parsed.path}"
            url = f"{base_no_q}/p{page}" + (f"?{parsed.query}" if parsed.query else "")

        print(f"\n[{source_key.upper()} | Trang {page}/{max_pages}] {url}")
        driver.get(url)
        time.sleep(random.uniform(3.0, 5.0))

        if urlparse(driver.current_url).hostname not in allowed:
            print(f"-> Dung {source_key}: chuyen huong ra ngoai ({driver.current_url})")
            break

        stop_reason = kiem_tra_chan_hoac_captcha(driver.page_source, driver.title)
        if stop_reason:
            print(f"-> Dung {source_key} ngay lap tuc: {stop_reason}")
            break

        for pos in (900, 2000, 3200):
            driver.execute_script(f"window.scrollTo(0, {pos});")
            time.sleep(0.7)

        soup = BeautifulSoup(driver.page_source, "html.parser")
        items = (
            parse_nhatot_listing(soup, tinh_mac_dinh, loai_giao_dich)
            if source_key == "nhatot"
            else parse_bds_listing(soup, tinh_mac_dinh, loai_giao_dich)
        )
        print(f"-> Phat hien {len(items)} tin tren trang {page}")
        if not items:
            break

        for rec in items:
            if rec["MaTinNguon"] in seen_ids:
                continue
            seen_ids.add(rec["MaTinNguon"])
            collected.append(rec)
            if len(collected) >= max_items:
                break

        if len(collected) >= max_items:
            break
        if page < max_pages:
            wait_s = round(random.uniform(5.0, 9.0), 1)
            print(f"-> Nghi toc do thap {wait_s}s...")
            time.sleep(wait_s)

    if fetch_details and collected:
        print(f"[{source_key.upper()}] Bat dau lay chi tiet {len(collected)} tin...")
        for idx, rec in enumerate(collected, 1):
            if urlparse(rec["URLTin"]).hostname not in allowed:
                continue
            time.sleep(random.uniform(3.5, 6.5))
            driver.get(rec["URLTin"])
            time.sleep(random.uniform(2.0, 3.5))
            stop_reason = kiem_tra_chan_hoac_captcha(driver.page_source, driver.title)
            if stop_reason:
                print(f"-> Dung lay chi tiet {source_key}: {stop_reason}")
                break
            soup = BeautifulSoup(driver.page_source, "html.parser")
            collected[idx - 1] = (
                enrich_nhatot_detail(rec, soup)
                if source_key == "nhatot"
                else enrich_bds_detail(rec, soup)
            )
            print(f"   [{idx}/{len(collected)}] {collected[idx - 1]['TrangThaiXuLy']} | {rec['TieuDe'][:60]}")

    return collected


# ==========================================================
# 7. TU KIEM THU OFFLINE CA 2 LUONG (--test)
# ==========================================================
def run_offline_test() -> None:
    urls = build_search_urls("nghe-an", "BAN", "Trường Thi nhà phố", gia_min_ty=2.0, gia_max_ty=3.0)
    assert "q=Tr%C6%B0%E1%BB%9Dng+Thi+nh%C3%A0+ph%E1%BB%91" in urls["nhatot"]
    assert "price=2000000000-3000000000" in urls["nhatot"]
    assert "k=Tr%C6%B0%E1%BB%9Dng+Thi+nh%C3%A0+ph%E1%BB%91" in urls["bds"]

    sample_rows = [
        {**tao_record_rong("NHATOT", "Nghệ An"), "MaTinNguon": "1", "TieuDe": "Bán nhà phố Trường Thi TP Vinh", "GiaGocText": "2,65 tỷ", "GiaRaoVND": 2_650_000_000.0, "DienTich": 95.0, "HashNoiDung": "h1"},
        {**tao_record_rong("BATDONGSAN", "Nghệ An"), "MaTinNguon": "2", "TieuDe": "Bán nhà phố Trường Thi 2.xxx tỷ", "GiaGocText": "2.xxx tỷ", "GiaRaoVND": 2_500_000_000.0, "DienTich": 100.0, "HashNoiDung": "h2"},
        {**tao_record_rong("BATDONGSAN", "Nghệ An"), "MaTinNguon": "3", "TieuDe": "Bán đất ngoại thành", "GiaGocText": "900 triệu", "GiaRaoVND": 900_000_000.0, "DienTich": 200.0, "HashNoiDung": "h3"},
    ]
    df_raw = pd.DataFrame(sample_rows)[UNIFIED_COLUMNS]

    df_demand = cham_diem_va_loc_nhu_cau(df_raw, keyword="Trường Thi nhà phố", gia_min_ty=2.0, gia_max_ty=3.0, dt_min=80, dt_max=120, nguong=80.0)
    df_ml = lam_sach_cho_mo_hinh_ml(df_raw)

    assert len(df_demand) == 2
    assert len(df_ml) == 2 and "2.xxx tỷ" not in df_ml["GiaGocText"].values

    print("[PASS] URL tim kiem Luong 1:")
    print("  - NhaTot:", urls["nhatot"])
    print("  - BDS   :", urls["bds"])
    print("  - FB    :", urls["fb_manual_url"])
    print("[PASS] Loc Luong 1 (>= 80%):", len(df_demand), "tin | Loc sach ML Luong 2:", len(df_ml), "tin.")


def _parse_float_input(prompt_text: str) -> Optional[float]:
    raw = input(prompt_text).strip().replace(",", ".")
    if not raw:
        return None
    try:
        return float(raw)
    except ValueError:
        print("  -> Gia tri khong hop le, bo qua.")
        return None


def nhap_tu_console(args: argparse.Namespace) -> None:
    """Hoi nguoi dung nhap tu khoa va tieu chi truc tiep tren console."""
    print("\n=== TIM KIEM BDS THEO TU KHOA (NHATOT + BATDONGSAN.COM.VN) ===")
    args.keyword = input("Nhap tu khoa tim kiem (VD: Truong Thi nha pho): ").strip()

    tinh_choice = input("Chon tinh [1: Nghe An, 2: Ha Tinh] (Enter = Nghe An): ").strip()
    args.tinh = "ha-tinh" if tinh_choice == "2" else "nghe-an"

    gd_choice = input("Loai giao dich [1: Mua ban, 2: Cho thue] (Enter = Mua ban): ").strip()
    args.giao_dich = "THUE" if gd_choice == "2" else "BAN"

    args.gia_min = _parse_float_input("Gia tu (ty VND, Enter de bo qua): ")
    args.gia_max = _parse_float_input("Gia den (ty VND, Enter de bo qua): ")
    args.dt_min = _parse_float_input("Dien tich tu (m2, Enter de bo qua): ")
    args.dt_max = _parse_float_input("Dien tich den (m2, Enter de bo qua): ")

    detail_choice = input("Mo trang chi tiet tung tin? [y/N] (Enter = N, quet nhanh): ").strip().lower()
    args.no_details = detail_choice not in ("y", "yes", "co")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Cao gop nhatot.com + batdongsan.com.vn (2 luong: demand / ml)")
    parser.add_argument("--test", action="store_true", help="Chay tu kiem thu offline")
    parser.add_argument("--mode", choices=["demand", "ml"], default="demand", help="demand: tim theo tu khoa >=80%% | ml: cao hang loat sach cho dinh gia")
    parser.add_argument("--tinh", choices=["nghe-an", "ha-tinh"], default="nghe-an")
    parser.add_argument("--giao-dich", choices=["BAN", "THUE"], default="BAN")
    parser.add_argument("--sources", nargs="+", choices=["nhatot", "bds"], default=["nhatot", "bds"])
    parser.add_argument("--keyword", default="", help="Tu khoa tim kiem cho Luong 1 (VD: 'Truong Thi nha pho')")
    parser.add_argument("--gia-min", type=float, default=None, help="Ngan sach min (ty VND)")
    parser.add_argument("--gia-max", type=float, default=None, help="Ngan sach max (ty VND)")
    parser.add_argument("--dt-min", type=float, default=None, help="Dien tich min (m2)")
    parser.add_argument("--dt-max", type=float, default=None, help="Dien tich max (m2)")
    parser.add_argument("--nguong", type=float, default=80.0, help="Nguong tuong thich %% cho Luong 1")
    parser.add_argument("--pages", type=int, default=2, help="So trang moi nguon")
    parser.add_argument("--max-items", type=int, default=10, help="So tin toi da moi nguon")
    parser.add_argument("--no-details", action="store_true", help="Chi quet danh sach, khong mo trang chi tiet")
    parser.add_argument("--headless", action="store_true", help="Chay Chrome an")
    args = parser.parse_args()

    if args.test:
        run_offline_test()
    else:
        if args.mode == "demand" and not args.keyword:
            nhap_tu_console(args)
        tinh_label = "Nghệ An" if args.tinh == "nghe-an" else "Hà Tĩnh"
        urls = build_search_urls(
            tinh=args.tinh,
            loai_giao_dich=args.giao_dich,
            keyword=args.keyword if args.mode == "demand" else "",
            gia_min_ty=args.gia_min if args.mode == "demand" else None,
            gia_max_ty=args.gia_max if args.mode == "demand" else None,
        )
        if args.mode == "demand":
            print("Link tim kiem Facebook:")
            print(" ", urls["fb_manual_url"])

        driver = build_driver(headless=args.headless)
        all_rows: List[Dict[str, Any]] = []
        try:
            for src in args.sources:
                rows = scrape_one_source(
                    driver=driver,
                    source_key=src,
                    start_url=urls[src],
                    tinh_mac_dinh=tinh_label,
                    loai_giao_dich=args.giao_dich,
                    max_pages=args.pages,
                    max_items=args.max_items,
                    fetch_details=not args.no_details,
                )
                all_rows.extend(rows)
                time.sleep(random.uniform(3.0, 5.0))
        finally:
            driver.quit()

        df = pd.DataFrame(all_rows)[UNIFIED_COLUMNS] if all_rows else pd.DataFrame(columns=UNIFIED_COLUMNS)
        df = df.drop_duplicates(subset=["Nguon", "MaTinNguon"]).drop_duplicates(subset=["HashNoiDung"]).reset_index(drop=True)

        if args.mode == "demand":
            df = cham_diem_va_loc_nhu_cau(df, args.keyword, args.gia_min, args.gia_max, args.dt_min, args.dt_max, args.nguong)
        else:
            df = lam_sach_cho_mo_hinh_ml(df)

        if not df.empty:
            out_file = f"bds_{args.mode}_{args.tinh}_{datetime.now().strftime('%Y%m%d_%H%M')}.csv"
            df.to_csv(out_file, index=False, encoding="utf-8-sig")
            print(f"\n[{args.mode.upper()}] Luu thanh cong {len(df)} tin -> {out_file}")
            show_cols = ["Nguon", "MaTinNguon", "TieuDe", "GiaGocText", "GiaRaoVND", "DienTich", "DoTuongThich"]
            print(df[[c for c in show_cols if c in df.columns]].head(12).to_string(index=False))
        else:
            print("\nKhong co tin phu hop sau khi loc.")
