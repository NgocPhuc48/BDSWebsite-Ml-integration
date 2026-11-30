"""Tìm bài Facebook bằng Chrome hoặc Edge, chấm điểm và ghi mọi bài đọc được vào CSV.

    python tim_kiem_fb_console.py
    python tim_kiem_fb_console.py --interactive --keyword "nhà phố" --max-posts 40
    python tim_kiem_fb_console.py --browser edge
    python tim_kiem_fb_console.py --test

Mặc định dùng Chrome. Mỗi trình duyệt dùng một hồ sơ riêng cho crawler và lưu phiên đăng nhập.
Chọn hồ sơ khác bằng --user-data-dir và --profile-directory.
Driver tương ứng có thể nằm trong PATH, cache Selenium hoặc được chỉ định bằng --driver.
"""

import argparse
import csv
import json
import os
import re
import shutil
import subprocess
import time
import unicodedata
from contextlib import contextmanager, suppress
from datetime import datetime
from pathlib import Path
from typing import Any, Dict, List, Optional, Set
from urllib.error import HTTPError
from urllib.parse import quote_plus
from urllib.request import ProxyHandler, Request, build_opener


CSV_COLUMNS = [
    "DoTuongThich",
    "NguonMXH",
    "LoaiBai",
    "LoaiGiaoDich",
    "TieuDe",
    "KhuVuc",
    "GiaGocText",
    "GiaRaoVND",
    "DienTich",
    "URLTin",
    "ChoPhepChiaSeLienHe",
    "TenKhachHang",
    "SoDienThoai",
    "LinkProfileMXH",
    "NgayQuet",
    "NoiDung",
]


def bo_dau(text: Optional[str]) -> str:
    s = unicodedata.normalize("NFD", str(text or ""))
    s = "".join(c for c in s if unicodedata.category(c) != "Mn")
    return s.replace("đ", "d").replace("Đ", "d").lower().strip()


def _parse_float_input(prompt_text: str) -> Optional[float]:
    raw = input(prompt_text).strip().replace(",", ".")
    if not raw:
        return None
    try:
        return float(raw)
    except ValueError:
        print("  -> Gia tri khong hop le, bo qua.")
        return None


def tao_url_tim_kiem_fb(tieu_chi: Dict[str, Any]) -> str:
    loai_bai = tieu_chi.get("loaiBai", "ALL")
    gd = tieu_chi.get("loaiGiaoDich", "BAN")
    prefix = ""
    if gd == "ALL":
        prefix = ""
    elif loai_bai == "DEMAND":
        prefix = "cần mua" if gd == "BAN" else "cần thuê"
    elif loai_bai == "OFFER":
        prefix = "bán" if gd == "BAN" else "cho thuê"

    parts = [prefix, tieu_chi.get("keyword", ""), tieu_chi.get("khuVuc", "")]
    query = " ".join(p.strip() for p in parts if p and p.strip())
    return f"https://www.facebook.com/search/posts/?q={quote_plus(query)}"


def nhap_tieu_chi_console(keyword_mac_dinh: str = "") -> Dict[str, Any]:
    print("\nTìm bài viết bất động sản trên Facebook")
    loai_c = input("Loại bài [1. Cần bán/cho thuê, 2. Cần mua/thuê, 3. Cả hai] (Enter = 3): ").strip()
    loai_bai = "OFFER" if loai_c == "1" else ("DEMAND" if loai_c == "2" else "ALL")

    gd_c = input("Giao dịch [1. Mua bán, 2. Cho thuê, 3. Cả hai] (Enter = 1): ").strip()
    loai_gd = "THUE" if gd_c == "2" else ("ALL" if gd_c == "3" else "BAN")

    goi_y = f"Enter = {keyword_mac_dinh}" if keyword_mac_dinh else "ví dụ nhà phố, đất nền"
    keyword = input(f"Từ khóa ({goi_y}): ").strip() or keyword_mac_dinh
    khu_vuc = input("Khu vực (ví dụ Trường Thi, TP Vinh, Nghệ An): ").strip()
    gia_min = _parse_float_input("Giá từ (tỷ đồng, Enter để bỏ qua): ")
    gia_max = _parse_float_input("Giá đến (tỷ đồng, Enter để bỏ qua): ")
    dt_min = _parse_float_input("Diện tích từ (m², Enter để bỏ qua): ")
    dt_max = _parse_float_input("Diện tích đến (m², Enter để bỏ qua): ")
    nguong_raw = _parse_float_input("Ngưỡng tương thích (%, Enter = 60): ")
    nguong = nguong_raw if nguong_raw is not None else 60.0

    tieu_chi = {
        "loaiBai": loai_bai,
        "loaiGiaoDich": loai_gd,
        "keyword": keyword,
        "khuVuc": khu_vuc,
        "giaMinTy": gia_min,
        "giaMaxTy": gia_max,
        "dtMin": dt_min,
        "dtMax": dt_max,
        "nguong": nguong,
    }
    tieu_chi["fbSearchUrl"] = tao_url_tim_kiem_fb(tieu_chi)
    return tieu_chi


def _diem_khoang_giao(item_min: Optional[float], item_max: Optional[float], u_min: Optional[float], u_max: Optional[float], bien_do: float = 0.20) -> Optional[float]:
    if item_min is None and item_max is None:
        return None
    if u_min is None and u_max is None:
        return 1.0
    lo = item_min if item_min is not None else item_max
    hi = item_max if item_max is not None else item_min
    min_req = u_min if u_min is not None else 0.0
    max_req = u_max if u_max is not None else 1e18

    if hi >= min_req and lo <= max_req:
        return 1.0
    if hi < min_req and min_req > 0:
        return max(0.0, 1.0 - ((min_req - hi) / min_req) / bien_do)
    if lo > max_req and max_req > 0:
        return max(0.0, 1.0 - ((lo - max_req) / max_req) / bien_do)
    return 0.0


def cham_diem_tat_ca(items: List[Dict[str, Any]], tieu_chi: Dict[str, Any]) -> List[Dict[str, Any]]:
    loai_req = tieu_chi.get("loaiBai", "ALL")
    gd_req = tieu_chi.get("loaiGiaoDich", "ALL")
    kw_tokens = [t for t in bo_dau(tieu_chi.get("keyword", "")).split() if len(t) >= 2]
    kv_parts = [bo_dau(p) for p in str(tieu_chi.get("khuVuc", "")).split(",") if p.strip()]
    g_min = tieu_chi["giaMinTy"] * 1e9 if tieu_chi.get("giaMinTy") is not None else None
    g_max = tieu_chi["giaMaxTy"] * 1e9 if tieu_chi.get("giaMaxTy") is not None else None
    dt_min = tieu_chi.get("dtMin")
    dt_max = tieu_chi.get("dtMax")
    nguong = float(tieu_chi.get("nguong", 60.0))

    scored: List[Dict[str, Any]] = []
    for it in items:
        if ((loai_req != "ALL" and it.get("LoaiBai") and it["LoaiBai"] != loai_req)
                or (gd_req != "ALL" and it.get("LoaiGiaoDich") and it["LoaiGiaoDich"] != gd_req)):
            scored.append(dict(it, DoTuongThich=0.0, PhuHop=False))
            continue

        full_text = bo_dau(f"{it.get('TieuDe', '')} {it.get('NoiDung', '')} {it.get('KhuVuc', '')}")
        tong_w = 0.0
        tong_d = 0.0

        # 1. Khu vuc (35%)
        if kv_parts:
            if kv_parts[0] in full_text:
                s_kv = 1.0
            elif len(kv_parts) > 1 and kv_parts[1] in full_text:
                s_kv = 0.7
            elif len(kv_parts) > 2 and kv_parts[2] in full_text:
                s_kv = 0.4
            else:
                s_kv = 0.0
            tong_d += s_kv * 35.0
            tong_w += 35.0

        # 2. Tu khoa (25%)
        if kw_tokens:
            s_kw = sum(1 for t in kw_tokens if t in full_text) / len(kw_tokens)
            tong_d += s_kw * 25.0
            tong_w += 25.0

        # 3. Gia (25% - ho tro giao khoang cho gia an 2.xxx ty)
        if g_min is not None or g_max is not None:
            s_gia = _diem_khoang_giao(
                it.get("GiaMinVND") if it.get("GiaMinVND") is not None else it.get("GiaRaoVND"),
                it.get("GiaMaxVND") if it.get("GiaMaxVND") is not None else it.get("GiaRaoVND"),
                g_min,
                g_max,
                bien_do=0.20,
            )
            if s_gia is not None:
                tong_d += s_gia * 25.0
                tong_w += 25.0

        # 4. Dien tich (15%)
        if dt_min is not None or dt_max is not None:
            s_dt = _diem_khoang_giao(it.get("DienTich"), it.get("DienTich"), dt_min, dt_max, bien_do=0.25)
            tong_d += (s_dt or 0.0) * 15.0
            tong_w += 15.0

        if tong_w:
            score = round((tong_d / tong_w) * 100.0, 2)
        else:
            score = 0.0 if g_min is not None or g_max is not None else 100.0
        scored.append(dict(it, DoTuongThich=score, PhuHop=score >= nguong))

    return scored


def in_ket_qua_console(items: List[Dict[str, Any]], gioi_han: int = 10, tong_phu_hop: Optional[int] = None) -> None:
    ds = items[:gioi_han]
    print("\n" + "=" * 82)
    print(f"KET QUA PHU HOP TU FACEBOOK: {len(items) if tong_phu_hop is None else tong_phu_hop} bai (HIEN THI TOP {len(ds)}):")
    print("=" * 82)
    if not ds:
        print("Khong co bai nao dat nguong tuong thich. Hay thu giam nguong % hoac luot them bai tren FB.")
    for i, it in enumerate(ds, 1):
        tieu_de = (it.get("TieuDe") or "").strip()[:92]
        gia = it.get("GiaGocText") or "Chưa rõ"
        dt = f"{it['DienTich']} m2" if it.get("DienTich") else "Chưa rõ"
        kv = it.get("KhuVuc") or "Chưa rõ"
        print(f"{i:>2}. [{it.get('DoTuongThich', 0):>5.1f}% | {it.get('LoaiBai', 'OFFER')} | {it.get('LoaiGiaoDich', 'BAN')}] {tieu_de}")
        print(f"    Gia: {gia} | DT: {dt} | Khu vuc: {kv}")
        print(f"    URL: {it.get('URLTin', '')}")
    print("=" * 82 + "\n")


def luu_csv_chong_trung(items: List[Dict[str, Any]], csv_path: str) -> int:
    seen_urls: Set[str] = set()
    exists = os.path.exists(csv_path) and os.path.getsize(csv_path) > 0
    if exists:
        with open(csv_path, "r", encoding="utf-8-sig", newline="") as f:
            for row in csv.DictReader(f):
                if row.get("URLTin"):
                    seen_urls.add(row["URLTin"])

    added = 0
    with open(csv_path, "a", encoding="utf-8-sig", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=CSV_COLUMNS)
        if not exists:
            writer.writeheader()
        for it in items:
            url = (it.get("URLTin") or "").strip()
            if url and url in seen_urls:
                continue
            if url:
                seen_urls.add(url)
            writer.writerow({col: it.get(col, "") for col in CSV_COLUMNS})
            added += 1
    return added


GIA_BAI_VIET = re.compile(
    r"(?<![\w.,])(?:(?:(?:từ|tu)[ \t]+)?(?P<start>[0-9]{1,12}(?:[.,][0-9]{1,9})?)"
    r"[ \t]*(?P<start_unit>tỷ|tỉ|ty|ti|triệu|trieu|tr)?[ \t]*(?:[-–—~]|đến|den)[ \t]*)?"
    r"(?P<whole>[0-9]{1,12})(?:[.,](?=[0-9x])(?P<decimal>[0-9]{0,9})(?P<mask>x+)?|(?P<suffix>x+))?"
    r"[ \t]*(?:(?P<billion>tỷ|tỉ|ty|ti)\b(?:[ \t]+(?P<millions>[0-9]{1,3})[ \t]*(?:triệu|trieu|tr)\b)?"
    r"|(?:triệu|trieu|tr)\b)"
    r"(?P<per_sqm>[ \t]*/[ \t]*(?:m²|m2)\b)?", re.I
)
GIA_LIEN_HE = re.compile(
    r"\b(?:gia(?:\s+(?:ca|ban|thue|rao))?\s*[:=-]?\s*(?:(?:vui long|xin)\s+)?"
    r"(?:lien he|lh|inbox|ib|pm|goi dien)|(?:lien he|inbox|ib|lh|pm)\s+(?:(?:them|de|biet|hoi|bao|nhan|xin|lay|chi tiet)\s+)*gia"
    r"|gia\s+(?:theo\s+)?yeu cau)\b"
)


def tien_xu_ly_gia(text: str, sqm: Optional[float]) -> Dict[str, Any]:
    text = unicodedata.normalize("NFC", text)
    plain = bo_dau(text)
    if GIA_LIEN_HE.search(plain):
        label = "Giá liên hệ"
    elif re.search(r"\bthoa thuan\b", plain):
        label = "Thỏa thuận"
    else:
        label = "Chưa rõ"
    price_withheld = label == "Giá liên hệ" or re.search(
        r"\bgia\s*[:=-]?\s*(?:chua|khong|ko|k)\s+(?:ro|cong khai|tiet lo|xac dinh)\b", plain
    )
    unknown = {"GiaGocText": label, "GiaMinVND": None, "GiaMaxVND": None, "GiaRaoVND": None}
    prices = []
    quoted = []
    for amount in GIA_BAI_VIET.finditer(text):
        prefix = bo_dau(text[max(0, amount.start() - 80):amount.start()])
        suffix = bo_dau(text[amount.end():amount.end() + 40])
        if re.search(r"\b(?:coc|hoa hong|phi|giam|tiet kiem|noi that|vay|tra truoc)\s*[:=-]?$", prefix):
            continue
        if re.match(r"(?:tien coc|hoa hong|tien phi)\b", suffix):
            continue
        if amount["billion"] and re.match(r"(?:\d\b|ruoi\b|x+\b)", suffix):
            continue
        # A range endpoint or an approximate quote cannot stand alone as an exact price.
        if re.search(r"(?:\b(?:khoang|tam|hon|tren|duoi|gan|tu|den)|(?:\d|ty|ti|trieu|tr)\s*[-–—~])$", prefix):
            continue
        if re.match(r"\s*(?:[-–—~]|đến|den)\s*\d", text[amount.end():], re.I):
            continue
        prices.append(amount)
        if re.search(r"\b(?:gia(?:\s+(?:ban|thue|rao|chot))?|ban|cho thue)\s*[:=]?$", prefix):
            quoted.append(amount)
    candidates = quoted or prices
    if len(candidates) != 1 or (price_withheld and not quoted and not candidates[0]["mask"]):
        return unknown

    amount = candidates[0]
    unit = 10**9 if amount["billion"] else 10**6
    decimal = amount["decimal"] or ""
    scale = 10 ** len(decimal)
    base = int(amount["whole"]) * unit + int(decimal or "0") * unit / scale + int(amount["millions"] or 0) * 10**6
    masked = bool(amount["mask"] or amount["suffix"])
    if not base and not masked:
        return unknown
    multiplier = sqm if amount["per_sqm"] else 1
    low = high = None
    if multiplier is not None:
        low = round(base * multiplier)
        # Bounds are inclusive and expressed in whole VND.
        high = round((base + unit / scale) * multiplier) - 1 if masked else low
        if amount["start"]:
            start_unit = unit
            if amount["start_unit"]:
                start_unit = 10**9 if bo_dau(amount["start_unit"]) in ("ty", "ti") else 10**6
            low = round(float(amount["start"].replace(",", ".")) * start_unit * multiplier)
            if low > high:
                return unknown
    return {"GiaGocText": amount[0], "GiaMinVND": low, "GiaMaxVND": high,
            "GiaRaoVND": low if low == high else None}


def bai_tu_facebook(url: str, text: str, criteria: Dict[str, Any]) -> Dict[str, Any]:
    plain = bo_dau(text)
    demand = re.search(r"\b(?:can|tim|muon)\s+(?:mua|thue)\b", plain)
    rent = re.search(r"\b(?:cho|can|tim|muon)\s+thue\b|/thang\b", plain)
    # Keep accents here so Vietnamese "bạn" doesn't become a sale listing.
    sale = re.search(r"\b(?:bán|ban nha|ban dat|mua)\b", text.lower())
    area = re.search(r"(\d+(?:[.,]\d+)?)\s*(?:m²|m2|met vuong)\b", plain)
    sqm = float(area[1].replace(",", ".")) if area else None
    locations = [part.strip() for part in criteria.get("khuVuc", "").split(",") if part.strip()]
    return {
        "NguonMXH": "Facebook", "URLTin": url, "NoiDung": text,
        "TieuDe": text.splitlines()[0][:160], "NgayQuet": datetime.now().isoformat(timespec="seconds"),
        "LoaiBai": "DEMAND" if demand else ("OFFER" if sale or rent else ""),
        "LoaiGiaoDich": "THUE" if rent else ("BAN" if sale else ""),
        "KhuVuc": ", ".join(part for part in locations if bo_dau(part) in plain),
        "DienTich": sqm, **tien_xu_ly_gia(text, sqm),
    }


def tim_trong_cache(component: str, executable: str, build: str = "") -> Optional[str]:
    cache = Path.home() / ".cache/selenium" / component
    candidates = [p for p in cache.glob(f"*/*/{executable}") if re.fullmatch(r"\d+(?:\.\d+)+", p.parent.name)]
    if build:
        candidates = [p for p in candidates if p.parent.name.startswith(build + ".")]
    if not candidates:
        return None
    return str(max(candidates, key=lambda p: tuple(map(int, p.parent.name.split(".")))))


def tim_trinh_duyet(browser: str) -> Path:
    edge = browser == "edge"
    name = "msedge.exe" if edge else "chrome.exe"
    if os.name == "nt":
        subdir = "Microsoft/Edge/Application" if edge else "Google/Chrome/Application"
        for var in ("ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA"):
            root = os.environ.get(var)
            if root and (path := Path(root) / subdir / name).is_file():
                return path
    else:
        name = "msedge" if edge else "chrome"
    found = shutil.which(name) or shutil.which("microsoft-edge" if edge else "google-chrome")
    found = found or tim_trong_cache(browser, name)
    if not found:
        raise FileNotFoundError(f"Không tìm thấy {browser}. Kiểm tra cài đặt hoặc chọn --browser khác.")
    return Path(found)


@contextmanager
def phien_trinh_duyet(args):
    binary = tim_trinh_duyet(args.browser)
    edge = args.browser == "edge"
    driver_name = "msedgedriver" if edge else "chromedriver"
    executable = driver_name + (".exe" if os.name == "nt" else "")
    # Installed Windows browsers keep version directories beside the executable.
    versions = [p.name for p in binary.parent.iterdir() if p.is_dir() and re.fullmatch(r"\d+\.\d+\.\d+\.\d+", p.name)]
    if re.fullmatch(r"\d+\.\d+\.\d+\.\d+", binary.parent.name):
        versions.append(binary.parent.name)
    version = max(versions, key=lambda v: tuple(map(int, v.split("."))), default="")
    build = version.rpartition(".")[0]
    driver = args.driver or tim_trong_cache(driver_name, executable, build) or shutil.which(executable)
    if not driver:
        raise FileNotFoundError(f"Cần {executable} tương thích với {args.browser} {version}. Chọn đường dẫn bằng --driver.")
    app_data = Path(os.environ.get("LOCALAPPDATA") or Path.home() / ".local/share")
    profile_root = args.user_data_dir or app_data / "NhaTot" / "Facebook" / args.browser
    flags = ["--user-data-dir=" + str(profile_root.expanduser().resolve()), "--remote-debugging-pipe",
             "--disable-extensions", "--disable-background-mode", "--autoplay-policy=user-gesture-required"]
    if args.profile_directory:
        flags.append("--profile-directory=" + args.profile_directory)
    if args.headless:
        flags.append("--headless=new")
    options = "ms:edgeOptions" if edge else "goog:chromeOptions"
    caps = {"browserName": "MicrosoftEdge" if edge else "chrome", options: {"binary": str(binary), "args": flags},
            "pageLoadStrategy": "eager", "timeouts": {"pageLoad": 60000}}
    opener = build_opener(ProxyHandler({}))
    with subprocess.Popen([driver, "--port=0"], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          text=True, errors="replace", creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)) as proc:
        session_path = ""
        try:
            for line in proc.stdout:
                port = re.search(r"started successfully on port (\d+)", line)
                if port:
                    break
            else:
                raise RuntimeError("WebDriver khong khoi dong duoc.")
            endpoint = "http://127.0.0.1:" + port[1]

            def command(method, path, payload=None):
                body = json.dumps(payload).encode() if payload is not None else None
                request = Request(endpoint + session_path + path, data=body, method=method,
                                  headers={"Content-Type": "application/json"})
                try:
                    with opener.open(request, timeout=75) as response:
                        return json.load(response)["value"]
                except HTTPError as exc:
                    message = json.load(exc)["value"]["message"].splitlines()[0]
                    raise RuntimeError(message) from exc

            try:
                session = command("POST", "/session", {"capabilities": {"alwaysMatch": caps}})
            except (RuntimeError, OSError) as exc:
                raise RuntimeError(
                    f"Khong mo duoc profile {args.browser} ({exc}). Dong cua so dang dung profile cua crawler. "
                    "Kiem tra phien ban WebDriver, hoac dung --user-data-dir voi thu muc rieng."
                ) from exc
            session_path = "/session/" + session["sessionId"]
            yield command
        finally:
            if session_path:
                with suppress(OSError, RuntimeError):
                    command("DELETE", "")
            proc.terminate()


DOC_BAI_JS = r"""
function postLink(link) {
  const url = new URL(link.href);
  if (!["www.facebook.com", "m.facebook.com", "facebook.com"].includes(url.hostname)) return "";
  const path = url.pathname.replace(/\/$/, "");
  const group = /^\/groups\/([\w.-]+)\/(?:permalink|posts)\/([\w-]+)$/.exec(path);
  if (group) return `https://www.facebook.com/groups/${group[1]}/posts/${group[2]}`;
  const groupPage = /^\/groups\/([\w.-]+)$/.exec(path);
  const postId = url.searchParams.get("multi_permalinks");
  if (groupPage && /^\d+$/.test(postId || "")) {
    return "https://www.facebook.com/groups/" + groupPage[1] + "/posts/" + postId;
  }
  if (/^\/[\w.-]+\/posts\/[\w-]+$/.test(path)) return "https://www.facebook.com" + path;
  if (["/story.php", "/permalink.php"].includes(path)) {
    const post = url.searchParams.get("story_fbid");
    const owner = url.searchParams.get("id");
    if (/^[\w-]+$/.test(post || "") && /^\d+$/.test(owner || "")) {
      return `https://www.facebook.com/permalink.php?story_fbid=${post}&id=${owner}`;
    }
  }
  return "";
}

function readPosts(seen, limit) {
  const rows = [];
  const messageSelector = '[data-ad-preview="message"], [data-ad-comet-preview="message"]';
  const cards = '[role="article"], [aria-posinset], [data-pagelet^="FeedUnit_"]';
  const links = 'a[href*="/posts/"], a[href*="/permalink/"], a[href*="multi_permalinks="], a[href*="story_fbid="]';
  for (const anchor of document.querySelectorAll(links)) {
    if (anchor.closest(messageSelector)) continue;
    const url = postLink(anchor);
    if (!url || seen.has(url)) continue;
    let card = anchor.closest(cards);
    if (!card) {
      // Some search layouts mark the message, but omit the article role.
      for (let el = anchor.parentElement; el && !el.matches('body, main, [role="main"], [role="feed"]'); el = el.parentElement) {
        if (el.querySelector(messageSelector)) {
          if (el.querySelectorAll(messageSelector).length === 1 &&
              [...el.querySelectorAll("a[href]")].every(a => !postLink(a) || postLink(a) === url)) card = el;
          break;
        }
      }
    }
    if (!card || !card.getClientRects().length) continue;
    const msg = card.querySelector(messageSelector);
    const text = (msg || card).innerText.trim().slice(0, 12000);
    if (!text) continue;
    seen.add(url);
    rows.push({url, text});
    if (seen.size >= limit) break;
  }
  return rows;
}
const login = !!document.querySelector('input[name="pass"]') ||
  /^\/(login|checkpoint|two_step_verification)(\/|\.php|$)/.test(location.pathname);
if (login) return {login: true};
if (location.pathname.replace(/\/$/, "") !== "/search/posts") return {left: true};
const rows = readPosts(new Set(arguments[0]), arguments[1]);
return {rows, y: window.scrollY};
"""


def crawl_facebook(criteria: Dict[str, Any], args: argparse.Namespace) -> None:
    seen: Set[str] = set()
    top_matches: List[Dict[str, Any]] = []
    matched_count = 0
    saved = 0
    with phien_trinh_duyet(args) as command:
        url = criteria["fbSearchUrl"]
        command("POST", "/url", {"url": url})
        idle = 0
        previous_y = None
        prompted = False
        try:
            for _ in range(100):
                page = command("POST", "/execute/sync", {"script": DOC_BAI_JS, "args": [list(seen), args.max_posts]})
                if page.get("login"):
                    if args.headless:
                        raise RuntimeError("Chạy lại không có --headless để đăng nhập Facebook trong hồ sơ crawler.")
                    if prompted:
                        raise RuntimeError("Facebook van yeu cau dang nhap. Kiem tra profile da chon.")
                    input("Hay hoan tat dang nhap trong trinh duyet, sau do nhan Enter tai day: ")
                    prompted = True
                    command("POST", "/url", {"url": url})
                    continue
                if page.get("left"):
                    raise RuntimeError("Trinh duyet da roi trang tim kiem bai viet.")
                rows = page["rows"]
                if rows:
                    batch = [bai_tu_facebook(row["url"], row["text"], criteria) for row in rows]
                    scored = cham_diem_tat_ca(batch, criteria)
                    saved += luu_csv_chong_trung(scored, args.csv)
                    matched = [item for item in scored if item["PhuHop"]]
                    matched_count += len(matched)
                    top_matches.extend(matched)
                    top_matches.sort(key=lambda item: item["DoTuongThich"], reverse=True)
                    del top_matches[args.limit:]
                    seen.update(row["url"] for row in rows)
                    print(f"Đã đọc {len(seen)} bài, {matched_count} bài phù hợp, ghi mới {saved} bài.", flush=True)
                idle = idle + 1 if not rows and page["y"] == previous_y else 0
                if len(seen) >= args.max_posts or idle >= 5:
                    break
                previous_y = page["y"]
                command("POST", "/execute/sync", {"script": "window.scrollBy(0, Math.max(400, innerHeight * 0.85));", "args": []})
                time.sleep(1.6)
        finally:
            in_ket_qua_console(top_matches, gioi_han=args.limit, tong_phu_hop=matched_count)
            print(f"Da luu moi {saved} bai vao {args.csv}." if saved else "Khong co bai moi duoc ghi vao CSV.")


def run_offline_test() -> None:
    tc = {
        "loaiBai": "DEMAND",
        "loaiGiaoDich": "BAN",
        "keyword": "nhà phố ô tô",
        "khuVuc": "Trường Thi, TP Vinh, Nghệ An",
        "giaMinTy": 2.0,
        "giaMaxTy": 3.0,
        "dtMin": 80.0,
        "dtMax": 120.0,
        "nguong": 80.0,
    }
    tc["fbSearchUrl"] = tao_url_tim_kiem_fb(tc)
    sample = [
        {
            "NguonMXH": "Facebook",
            "LoaiBai": "DEMAND",
            "LoaiGiaoDich": "BAN",
            "TieuDe": "Tài chính 2.xxx tỷ cần mua nhà phố đường ô tô phường Trường Thi TP Vinh",
            "NoiDung": "Gia đình cần mua nhà phố 95m2 ở lâu dài, đường ô tô tránh",
            "KhuVuc": "Trường Thi, TP Vinh, Nghệ An",
            "GiaGocText": "2.xxx tỷ",
            "GiaMinVND": 2e9,
            "GiaMaxVND": 3e9 - 1,
            "GiaRaoVND": None,
            "DienTich": 95,
            "URLTin": "https://www.facebook.com/groups/bdsnghean/posts/8888",
        },
        {
            "NguonMXH": "Facebook",
            "LoaiBai": "OFFER",
            "LoaiGiaoDich": "BAN",
            "TieuDe": "Bán nhà phố Trường Thi 2.6 tỷ",
            "NoiDung": "Nhà bán",
            "KhuVuc": "Trường Thi, TP Vinh, Nghệ An",
            "GiaGocText": "2.6 tỷ",
            "GiaRaoVND": 2.6e9,
            "DienTich": 95,
            "URLTin": "https://www.facebook.com/groups/bdsnghean/posts/9999",
        },
    ]
    scored = cham_diem_tat_ca(sample, tc)
    assert len(scored) == 2 and scored[1]["DoTuongThich"] == 0 and not scored[1]["PhuHop"]
    matched = [item for item in scored if item["PhuHop"]]
    assert len(matched) == 1 and matched[0]["LoaiBai"] == "DEMAND" and matched[0]["DoTuongThich"] == 100.0
    raw = "Cần mua nhà phố ô tô 95m² tại Trường Thi, TP Vinh, giá 2.xxx tỷ."
    post = bai_tu_facebook(sample[0]["URLTin"], raw, tc)
    assert (post["GiaMinVND"], post["GiaMaxVND"], post["DienTich"]) == (2e9, 3e9 - 1, 95)
    assert post["GiaRaoVND"] is None
    assert cham_diem_tat_ca([post], tc)[0]["DoTuongThich"] == 100
    for raw_price, label, low, high, exact in [
        ("Giá 2.x tỷ", "2.x tỷ", 2e9, 3e9 - 1, None),
        ("Bán 2,5X TỶ", "2,5X TỶ", 2.5e9, 2.6e9 - 1, None),
        ("Giá liên hệ thêm, cọc 50 triệu", "Giá liên hệ", None, None, None),
        ("Inbox để biết giá", "Giá liên hệ", None, None, None),
        ("Giá thỏa thuận", "Thỏa thuận", None, None, None),
        ("Giá ko rõ ràng, DT 95m²", "Chưa rõ", None, None, None),
        ("Giá chưa công khai, thu nhập 20 triệu", "Chưa rõ", None, None, None),
        ("Giá 2 tỷ - 3 tỷ", "2 tỷ - 3 tỷ", 2e9, 3e9, None),
        ("Giá từ 900 triệu đến 1,2 tỷ", "từ 900 triệu đến 1,2 tỷ", 900e6, 1.2e9, None),
        ("Giá 2,65 tỷ, liên hệ xem nhà", "2,65 tỷ", 2.65e9, 2.65e9, 2.65e9),
        ("Giá 2 tỷ 500 triệu", "2 tỷ 500 triệu", 2.5e9, 2.5e9, 2.5e9),
        ("Giá 25 triệu/m²", "25 triệu/m²", 2.375e9, 2.375e9, 2.375e9),
    ]:
        record = tien_xu_ly_gia(raw_price, 95)
        assert (record["GiaGocText"], record["GiaMinVND"], record["GiaMaxVND"], record["GiaRaoVND"]) == (
            label, low, high, exact
        ), raw_price
    assert not cham_diem_tat_ca([tien_xu_ly_gia("giá liên hệ thêm", None)], {"giaMinTy": 2})[0]["PhuHop"]
    print("[PASS] Giá ẩn, giá liên hệ, thỏa thuận, giá chưa rõ và giá niêm yết.")
    print("[PASS] Bai doc tu Facebook duoc tach gia, dien tich va cham diem.")
    print("[PASS] URL tim kiem FB:", tc["fbSearchUrl"])
    in_ket_qua_console(matched, gioi_han=10)
    print("[PASS] Loc DEMAND + khu vuc + gia 2.xxx ty dat 100%.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Tìm bài Facebook, chấm điểm và lưu CSV. Chạy không có tham số để nhập tiêu chí trên console.")
    parser.add_argument("--browser", choices=("chrome", "edge"), default="chrome", help="Trình duyệt quét (mặc định Chrome)")
    parser.add_argument("--headless", action="store_true", help="Chạy ẩn sau khi đã đăng nhập trong hồ sơ crawler")
    parser.add_argument("--keyword", help="Tim nhanh theo tu khoa, bo qua cac cau hoi loc BDS")
    parser.add_argument("--interactive", action="store_true", help="Nhập đầy đủ tiêu chí trên console, kể cả khi đã truyền --keyword")
    parser.add_argument("--max-posts", type=int, default=50, help="So bai toi da doc")
    parser.add_argument("--profile-directory", help='Thu muc profile trong User Data, vi du "Profile 1"')
    parser.add_argument("--user-data-dir", type=Path, help="Thu muc User Data cua trinh duyet")
    parser.add_argument("--driver", help="Duong dan den ChromeDriver hoac Edge WebDriver")
    parser.add_argument("--limit", type=int, default=10, help="So bai hien len console (mac dinh 10)")
    parser.add_argument("--csv", default=f"fb_tim_kiem_{datetime.now().strftime('%Y%m%d')}.csv")
    parser.add_argument("--test", action="store_true", help="Chay tu kiem thu offline")
    args = parser.parse_args()

    if args.test:
        run_offline_test()
    else:
        if args.max_posts < 1 or args.limit < 1:
            parser.error("--max-posts va --limit phai duong")
        if args.keyword is None or args.interactive:
            tieu_chi = nhap_tieu_chi_console((args.keyword or "").strip())
        else:
            if not args.keyword.strip():
                parser.error("--keyword can co noi dung")
            tieu_chi = {"keyword": args.keyword.strip(), "loaiBai": "ALL", "loaiGiaoDich": "ALL"}
            tieu_chi["fbSearchUrl"] = tao_url_tim_kiem_fb(tieu_chi)
        print("\nURL tim kiem Facebook tuong ung:")
        print(" ", tieu_chi["fbSearchUrl"])
        try:
            crawl_facebook(tieu_chi, args)
        except (RuntimeError, OSError, EOFError) as exc:
            parser.exit(1, f"{exc}\n")
        except KeyboardInterrupt:
            parser.exit(130, "Da dung quet.\n")
