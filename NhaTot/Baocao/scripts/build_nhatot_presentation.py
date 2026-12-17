# -*- coding: utf-8 -*-
"""
Final Polished PowerPoint Deck: Baocao/Slide_BaoCao_DuAn_NhaTot.pptx (19 Slides, 16:9)
- Unified bold full-width Title Header (31pt Bold title + 13.5pt uppercase eyebrow + subtle top band)
- Consistent 3-part structure on EVERY feature slide: Ý tưởng · Công nghệ · Kỹ thuật
- Automated punctuation audit: zero stray ASCII arrows (->), zero double dots (..), zero redundant dots/symbols
- Huge browser-framed real UI screenshots (60%+ width) with zero overlapping text
"""
import os
import re
from PIL import Image
from pptx import Presentation
from pptx.util import Inches, Pt
from pptx.dml.color import RGBColor
from pptx.enum.text import PP_ALIGN, MSO_ANCHOR
from pptx.enum.shapes import MSO_SHAPE

BASE_DIR = r"d:\Projects\BDSWebsite-Ml-integration-website\BDSWebsite-Ml-integration-toolsinside\BDSWebsite-Ml-integration-toolsinside\NhaTot\Baocao"
ASSET_DIR = os.path.join(BASE_DIR, "slide_assets")
OUT_PPTX_MAIN = os.path.join(BASE_DIR, "Slide_BaoCao_DuAn_NhaTot.pptx")
OUT_PPTX_FINAL = os.path.join(BASE_DIR, "Slide_BaoCao_DuAn_NhaTot_Final.pptx")

FONT = "Segoe UI"
TOTAL_SLIDES = 19

# Clean Editorial Palette
C_WHITE = RGBColor(0xFF, 0xFF, 0xFF)
C_HDR_BAND = RGBColor(0xF8, 0xFA, 0xFC)     # Subtle full-width header strip
C_HDR_LINE = RGBColor(0xE2, 0xE8, 0xF0)
C_SOFT_CARD = RGBColor(0xF4, 0xF6, 0xF9)
C_SOFT_TEAL = RGBColor(0xF0, 0xFD, 0xFA)
C_SOFT_BLUE = RGBColor(0xEF, 0xF6, 0xFF)
C_SOFT_AMBER = RGBColor(0xFF, 0xFB, 0xEB)

C_DARK = RGBColor(0x0F, 0x17, 0x2A)
C_DARK_HDR = RGBColor(0x16, 0x20, 0x33)
C_DARK_CARD = RGBColor(0x1E, 0x29, 0x3B)
C_BODY = RGBColor(0x33, 0x41, 0x55)
C_MUTED = RGBColor(0x64, 0x74, 0x8B)
C_PAGE = RGBColor(0x94, 0xA3, 0xB8)

C_NAVY = RGBColor(0x1E, 0x3A, 0x8A)
C_TEAL = RGBColor(0x0F, 0x76, 0x6E)
C_TEAL_LIGHT = RGBColor(0x2D, 0xD4, 0xBF)
C_AMBER = RGBColor(0xB4, 0x53, 0x09)
C_AMBER_LIGHT = RGBColor(0xF5, 0x9E, 0x0B)
C_RED = RGBColor(0xB9, 0x1C, 0x1C)

ALL_TEXT_AUDIT = []


def audit_record(text: str, slide_num: int):
    if text:
        ALL_TEXT_AUDIT.append((slide_num, text))


def set_bg(slide, color: RGBColor):
    fill = slide.background.fill
    fill.solid()
    fill.fore_color.rgb = color


def add_box(slide, x, y, w, h, fill_rgb=C_SOFT_CARD, border_rgb=None, border_pt=0, rounded=True):
    st = MSO_SHAPE.ROUNDED_RECTANGLE if rounded else MSO_SHAPE.RECTANGLE
    shp = slide.shapes.add_shape(st, Inches(x), Inches(y), Inches(w), Inches(h))
    shp.shadow.inherit = False
    if rounded:
        try:
            shp.adjustments[0] = 0.04
        except Exception:
            pass
    if fill_rgb is None:
        shp.fill.background()
    else:
        shp.fill.solid()
        shp.fill.fore_color.rgb = fill_rgb
    if border_rgb is None or border_pt <= 0:
        shp.line.fill.background()
    else:
        shp.line.color.rgb = border_rgb
        shp.line.width = Pt(border_pt)
    return shp


def add_text(slide, x, y, w, h, text, size=17, bold=False, color=C_DARK, align=PP_ALIGN.LEFT, valign=MSO_ANCHOR.TOP, line_spacing=1.22, slide_num=0):
    audit_record(text, slide_num)
    tb = slide.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
    tf = tb.text_frame
    tf.word_wrap = True
    tf.vertical_anchor = valign
    tf.margin_left = tf.margin_right = Inches(0.02)
    tf.margin_top = tf.margin_bottom = Inches(0.02)
    for idx, line in enumerate(text.split("\n")):
        p = tf.paragraphs[0] if idx == 0 else tf.add_paragraph()
        p.alignment = align
        p.line_spacing = line_spacing
        p.space_after = Pt(2)
        r = p.add_run()
        r.text = line
        r.font.name = FONT
        r.font.size = Pt(size)
        r.font.bold = bold
        r.font.color.rgb = color
    return tb


def add_bullets(slide, x, y, w, h, items, size=16.5, lead_color=C_DARK, body_color=C_BODY, space_after=13, line_spacing=1.25, slide_num=0):
    tb = slide.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
    tf = tb.text_frame
    tf.word_wrap = True
    tf.margin_left = tf.margin_right = Inches(0.02)
    tf.margin_top = tf.margin_bottom = Inches(0.02)
    for idx, (lead, body) in enumerate(items):
        audit_record(f"{lead}{body}", slide_num)
        p = tf.paragraphs[0] if idx == 0 else tf.add_paragraph()
        p.line_spacing = line_spacing
        p.space_after = Pt(space_after)
        if lead:
            r1 = p.add_run()
            r1.text = lead
            r1.font.name = FONT
            r1.font.size = Pt(size)
            r1.font.bold = True
            r1.font.color.rgb = lead_color
        if body:
            r2 = p.add_run()
            r2.text = body
            r2.font.name = FONT
            r2.font.size = Pt(size)
            r2.font.bold = False
            r2.font.color.rgb = body_color
    return tb


def add_pic(slide, filename, x, y, max_w, max_h):
    path = os.path.join(ASSET_DIR, filename)
    with Image.open(path) as im:
        iw, ih = im.size
    aspect = iw / ih
    if aspect > (max_w / max_h):
        w = max_w
        h = max_w / aspect
    else:
        h = max_h
        w = max_h * aspect
    px = x + (max_w - w) / 2.0
    py = y + (max_h - h) / 2.0
    return slide.shapes.add_picture(path, Inches(px), Inches(py), width=Inches(w), height=Inches(h))


def add_page_num(slide, num: int, dark=False):
    col = RGBColor(0x94, 0xA3, 0xB8) if dark else C_PAGE
    add_text(slide, 11.4, 7.02, 1.3, 0.32, f"{num:02d} / {TOTAL_SLIDES:02d}", size=11.5, bold=True, color=col, align=PP_ALIGN.RIGHT, slide_num=num)


def add_title_bar(slide, eyebrow: str, title: str, num: int, dark=False, accent=C_TEAL):
    """
    Prominent, full-width presenter Title Bar (height 1.48"):
    - Subtle tinted full-width band + left accent bar
    - 13.5pt uppercase eyebrow
    - 31pt Bold single-line title across full 12" width (never cramped!)
    """
    set_bg(slide, C_DARK if dark else C_WHITE)
    band_col = C_DARK_HDR if dark else C_HDR_BAND
    line_col = RGBColor(0x33, 0x41, 0x55) if dark else C_HDR_LINE
    accent_col = C_TEAL_LIGHT if dark else accent

    add_box(slide, 0.0, 0.0, 13.333, 1.46, fill_rgb=band_col, rounded=False)
    add_box(slide, 0.0, 0.0, 0.14, 1.46, fill_rgb=accent_col, rounded=False)
    add_box(slide, 0.0, 1.46, 13.333, 0.02, fill_rgb=line_col, rounded=False)

    add_text(slide, 0.65, 0.24, 12.0, 0.32, eyebrow.upper(), size=13.5, bold=True, color=accent_col, slide_num=num)
    add_text(slide, 0.65, 0.62, 12.0, 0.72, title, size=31.0, bold=True, color=C_WHITE if dark else C_DARK, valign=MSO_ANCHOR.MIDDLE, slide_num=num)
    add_page_num(slide, num, dark=dark)


def feature_ite_slide(prs, eyebrow, title, idea_txt, tech_txt, eng_txt, img_file, num, metric=None, accent=C_TEAL, notes=""):
    """
    Unified Feature Slide with:
    - Full-width prominent 31pt Title Bar
    - Left 36% (0.65" .. 5.10"): Optional compact metric card + 3 distinct blocks: Ý tưởng, Công nghệ, Kỹ thuật
    - Right 60% (5.30" .. 12.75"): Massive browser-framed real product UI screenshot
    """
    s = prs.slides.add_slide(prs.slide_layouts[6])
    add_title_bar(s, eyebrow, title, num, dark=False, accent=accent)

    y = 1.66
    if metric:
        big_val, sub_val = metric
        bg_m = C_SOFT_TEAL if accent == C_TEAL else C_SOFT_BLUE
        add_box(s, 0.65, y, 4.42, 0.82, fill_rgb=bg_m)
        add_text(s, 0.84, y + 0.04, 4.06, 0.42, big_val, size=23.5, bold=True, color=accent, slide_num=num)
        add_text(s, 0.84, y + 0.46, 4.06, 0.30, sub_val, size=12.4, bold=True, color=C_MUTED, slide_num=num)
        y += 0.94

    pillars = [
        ("Ý TƯỞNG", idea_txt, C_NAVY, C_SOFT_BLUE),
        ("CÔNG NGHỆ", tech_txt, C_TEAL, C_SOFT_TEAL),
        ("KỸ THUẬT", eng_txt, C_AMBER, C_SOFT_AMBER),
    ]
    avail_h = 6.94 - y
    gap = 0.13 if metric else 0.16
    card_h = (avail_h - gap * 2) / 3.0

    for label, content, col, bg in pillars:
        add_box(s, 0.65, y, 4.42, card_h, fill_rgb=bg)
        add_box(s, 0.65, y, 0.08, card_h, fill_rgb=col, rounded=False)
        add_text(s, 0.86, y + 0.08, 4.08, 0.28, label, size=12.2, bold=True, color=col, slide_num=num)
        add_text(
            s, 0.86, y + 0.36, 4.08, card_h - 0.42, content,
            size=13.8 if metric else 15.6, color=C_DARK,
            line_spacing=1.16 if metric else 1.22, slide_num=num
        )
        y += card_h + gap

    add_pic(s, img_file, 5.26, 1.66, 7.50, 5.28)
    if notes:
        s.notes_slide.notes_text_frame.text = notes
    return s


def style_clean_table(table, widths, headers, rows, font_size=15.5, header_bg=C_DARK, highlight_col=None, slide_num=0):
    for i, w in enumerate(widths):
        table.columns[i].width = Inches(w)
    for c_idx, h_txt in enumerate(headers):
        audit_record(h_txt, slide_num)
        cell = table.cell(0, c_idx)
        cell.fill.solid()
        cell.fill.fore_color.rgb = header_bg
        cell.vertical_anchor = MSO_ANCHOR.MIDDLE
        cell.margin_left = cell.margin_right = Inches(0.14)
        cell.margin_top = cell.margin_bottom = Inches(0.10)
        p = cell.text_frame.paragraphs[0]
        p.text = h_txt
        p.font.name = FONT
        p.font.size = Pt(font_size)
        p.font.bold = True
        p.font.color.rgb = C_WHITE

    for r_idx, r_vals in enumerate(rows):
        bg = C_WHITE if r_idx % 2 == 0 else C_SOFT_CARD
        for c_idx, val in enumerate(r_vals):
            audit_record(val, slide_num)
            cell = table.cell(r_idx + 1, c_idx)
            cell.fill.solid()
            cell.fill.fore_color.rgb = bg
            cell.vertical_anchor = MSO_ANCHOR.MIDDLE
            cell.margin_left = cell.margin_right = Inches(0.14)
            cell.margin_top = cell.margin_bottom = Inches(0.08)
            p = cell.text_frame.paragraphs[0]
            p.text = val
            p.font.name = FONT
            p.font.size = Pt(font_size)
            is_hi = (highlight_col is not None and c_idx == highlight_col)
            p.font.bold = (c_idx == 0) or is_hi
            if is_hi:
                p.font.color.rgb = C_TEAL if ("100%" in val or "Miễn phí" in val) else C_NAVY
            else:
                p.font.color.rgb = C_DARK if c_idx == 0 else C_BODY


def build():
    prs = Presentation()
    prs.slide_width = Inches(13.333)
    prs.slide_height = Inches(7.500)
    blank = prs.slide_layouts[6]

    # =========================================================================
    # SLIDE 01: COVER (DARK HERO)
    # =========================================================================
    s1 = prs.slides.add_slide(blank)
    set_bg(s1, C_DARK)
    add_box(s1, 0.0, 0.0, 0.16, 7.5, fill_rgb=C_TEAL_LIGHT, rounded=False)

    add_text(s1, 0.78, 0.68, 6.8, 0.36, "ĐẠI HỌC VINH - KHOA CNTT  |  THỰC TẬP TẠI CÔNG TY SUDO", size=13.5, bold=True, color=C_TEAL_LIGHT, slide_num=1)
    add_text(s1, 0.78, 1.25, 6.7, 1.05, "NhaTot.vn", size=50, bold=True, color=C_WHITE, slide_num=1)
    add_text(
        s1, 0.78, 2.35, 6.6, 1.50,
        "Nền tảng Bất động sản Thu thập Đa nguồn,\nĐịnh giá AI & Ghép nối Cung – Cầu 2 Chiều",
        size=23, bold=True, color=RGBColor(0xE2, 0xE8, 0xF0), line_spacing=1.28, slide_num=1
    )
    add_box(s1, 0.78, 4.10, 1.2, 0.06, fill_rgb=C_AMBER_LIGHT, rounded=False)

    add_bullets(s1, 0.78, 4.48, 6.75, 2.25, [
        ("Thực hiện: ", "Nguyễn Quang Phong và Nhóm dự án (64K - KHMT)"),
        ("Đơn vị hướng dẫn: ", "Công ty Sudo (Bộ phận Phát triển phần mềm)"),
        ("Công nghệ cốt lõi: ", ".NET 8, Playwright C#, Extension MV3, GIS 3D"),
    ], size=16.5, lead_color=C_TEAL_LIGHT, body_color=RGBColor(0xCB, 0xD5, 0xE1), space_after=12, slide_num=1)

    add_pic(s1, "ext_01_editorial_proptech.png", 7.62, 1.05, 5.10, 5.20)
    s1.notes_slide.notes_text_frame.text = "Slide 01: Giới thiệu đề tài NhaTot.vn phát triển tại Công ty Sudo, bao quát đủ 4 phần theo yêu cầu anh hướng dẫn: Tính năng (Ý tưởng - Công nghệ - Kỹ thuật), Mức độ hoàn thiện, Điểm chưa hoàn thiện và Live Demo."

    # =========================================================================
    # SLIDE 02: 4 REAL-WORLD PAIN POINTS
    # =========================================================================
    s2 = prs.slides.add_slide(blank)
    add_title_bar(s2, "01 - Bối cảnh thực tế", "4 bài toán thực tế từ thị trường & anh hướng dẫn", 2)

    pains = [
        ("01. Tin rao phân mảnh và nhiễu", C_NAVY, C_SOFT_BLUE,
         "Rải rác trên 4 nền tảng, trùng lặp cao, lẫn quảng cáo rác và dễ nhầm 25 triệu thuê tháng với giá bán m²"),
        ("02. Loạn giá và dễ hụt kèo tốt", C_AMBER, C_SOFT_AMBER,
         "Người mua sợ tin ngáo giá, khó tự đối chiếu mặt bằng xã/phường; lô đất giá hợp lý vừa đăng đã trôi mất"),
        ("03. Bỏ sót khách ở trang đối thủ", C_TEAL, C_SOFT_TEAL,
         "Khách mua thật ít khi tự tìm đến mà thường để lại bình luận hỏi giá ngay dưới bài đăng của sàn đối thủ"),
        ("04. Khó thu hoa hồng hậu kiểm", C_RED, C_SOFT_CARD,
         "Biết địa chỉ và SĐT là hai bên tự giao dịch ngoài đời nên nền tảng phải che thông tin và thu phí trả trước"),
    ]
    for idx, (p_head, p_col, p_bg, p_txt) in enumerate(pains):
        col, row = idx % 2, idx // 2
        px = 0.65 + col * 6.15
        py = 1.82 + row * 2.50
        add_box(s2, px, py, 5.88, 2.22, fill_rgb=p_bg)
        add_text(s2, px + 0.30, py + 0.24, 5.30, 0.45, p_head, size=20.5, bold=True, color=p_col, slide_num=2)
        add_text(s2, px + 0.30, py + 0.78, 5.30, 1.25, p_txt, size=17.0, color=C_BODY, line_spacing=1.28, slide_num=2)
    s2.notes_slide.notes_text_frame.text = "Slide 02: 4 bài toán gốc đặt nền tảng cho toàn bộ kiến trúc và tính năng của NhaTot.vn."

    # =========================================================================
    # SLIDE 03: DATA SCALE & 6 ACTORS
    # =========================================================================
    s3 = prs.slides.add_slide(blank)
    add_title_bar(s3, "02 - Phạm vi vận hành", "Quy mô dữ liệu Nghệ An – Hà Tĩnh & 6 tác nhân", 3)

    stats = [
        ("221 Xã", "2 Tỉnh, 32 Huyện", C_NAVY),
        ("2.211 Tin", "Đang mở công khai", C_TEAL),
        ("4 Nguồn", "Cào chế độ Mới nhất", C_AMBER),
        ("3 Mô hình", "AI và NLP thuần C#", C_NAVY),
    ]
    for idx, (big, sub, col) in enumerate(stats):
        sx = 0.65 + idx * 3.08
        add_box(s3, sx, 1.78, 2.84, 1.50, fill_rgb=C_SOFT_CARD)
        add_text(s3, sx + 0.22, 1.90, 2.42, 0.66, big, size=32, bold=True, color=col, slide_num=3)
        add_text(s3, sx + 0.22, 2.64, 2.42, 0.42, sub, size=15.5, bold=True, color=C_MUTED, slide_num=3)

    actors = [
        ("1. Khách vãng lai", "Lọc BĐS chuẩn hóa, Bản đồ GIS 3D và gửi yêu cầu tư vấn"),
        ("2. Người mua", "Định giá AI 6 tháng, lưu tin và đặt cọc Bẫy Giá từ 80%"),
        ("3. Chủ tin bán", "Đăng tin, xem lịch sử giá và mở 30k quét khách Facebook"),
        ("4. Môi giới (Saler)", "Quét comment đối thủ, đối soát ngược, khớp 3 tầng, xuất CSV"),
        ("5. Tư vấn viên", "Nhận phân công trên /Consultant và chốt lịch dẫn khách"),
        ("6. Quản trị viên", "20 phân hệ /Admin: Duyệt GBT, SocialBot 3 tầng, MLOps và Ví"),
    ]
    for idx, (a_name, a_role) in enumerate(actors):
        col, row = idx % 3, idx // 3
        ax = 0.65 + col * 4.10
        ay = 3.62 + row * 1.62
        add_box(s3, ax, ay, 3.86, 1.38, fill_rgb=C_SOFT_BLUE if idx == 3 else C_SOFT_CARD)
        add_text(s3, ax + 0.22, ay + 0.14, 3.44, 0.40, a_name, size=18.5, bold=True, color=C_DARK, slide_num=3)
        add_text(s3, ax + 0.22, ay + 0.56, 3.44, 0.72, a_role, size=15.2, color=C_BODY, line_spacing=1.22, slide_num=3)
    s3.notes_slide.notes_text_frame.text = "Slide 03: Phạm vi hệ thống gồm 31 Controller (9 Người dùng, 2 Tư vấn viên, 20 Admin) chạy trên dữ liệu địa chính thật 2 tỉnh Nghệ An - Hà Tĩnh."

    # =========================================================================
    # SLIDE 04: 4-LAYER ARCHITECTURE
    # =========================================================================
    s4 = prs.slides.add_slide(blank)
    add_title_bar(s4, "03 - Kiến trúc kỹ thuật", "Chuỗi xử lý 4 tầng tự chủ 100% trên .NET 8", 4)
    add_pic(s4, "hero_architecture.png", 0.65, 1.68, 12.03, 4.35)
    add_text(
        s4, 0.65, 6.22, 12.03, 0.50,
        "Không lệ thuộc Apify  |  Không cần Python ML Server rời (dưới 50 ms)  |  Bật SQL RCSI chống khóa bảng",
        size=16.5, bold=True, color=C_TEAL, align=PP_ALIGN.CENTER, slide_num=4
    )
    s4.notes_slide.notes_text_frame.text = "Slide 04: Toàn bộ pipeline từ thu thập đa nguồn, chuẩn hóa tiếng Việt, 3 mô hình AI/NLP đến Web MVC và SMTP Outbox nằm gọn trong một tiến trình .NET 8."

    # =========================================================================
    # SLIDE 05: FEATURE 1A - 4-PLATFORM LIVE CRAWLER (Ý TƯỞNG / CÔNG NGHỆ / KỸ THUẬT)
    # =========================================================================
    feature_ite_slide(
        prs,
        eyebrow="04 - Tính năng 01: Thu thập đa nguồn",
        title="Quét 4 nền tảng chế độ Mới nhất & Đúng nhóm",
        idea_txt="Thu thập tin mới nhất đúng hội nhóm Nghệ An, chấm dứt lệ thuộc dịch vụ thuê ngoài Apify",
        tech_txt="Playwright C# nội bộ trên .NET 8, hàng đợi nền ICrawlJobQueueService và 4 nguồn thực",
        eng_txt="Ép lọc Recent Posts, giãn nhịp ngẫu nhiên, khử trùng 3 lớp Hash và đếm rõ Mới, Trùng, Nhiễu",
        img_file="hero_crawler.png",
        num=5,
        accent=C_NAVY,
        notes="Slide 05: Giải quyết góp ý tuần 1 của anh hướng dẫn: tích chọn riêng Facebook, dán thẳng URL hội nhóm Nghệ An, cuộn sâu 20/50/100 bài mới nhất và hiển thị minh bạch Phát hiện = Mới + Trùng + Nhiễu."
    )

    # =========================================================================
    # SLIDE 06: FEATURE 1B - EXTENSION MV3 & VIETNAMESE NLP (Ý TƯỞNG / CÔNG NGHỆ / KỸ THUẬT)
    # =========================================================================
    s6 = prs.slides.add_slide(blank)
    add_title_bar(s6, "05 - Tính năng 02: Chống khóa nick & Làm sạch NLP", "Chrome Extension MV3 & Phân loại rác 3 nhãn", 6)

    # Left card: Extension MV3
    add_box(s6, 0.65, 1.72, 5.88, 5.20, fill_rgb=C_SOFT_CARD)
    add_text(s6, 0.90, 1.88, 5.38, 0.42, "Chrome Extension Manifest V3", size=20.5, bold=True, color=C_NAVY, slide_num=6)
    add_bullets(s6, 0.90, 2.36, 5.38, 1.25, [
        ("Ý tưởng: ", "Giảm checkpoint khi quét Facebook bằng cookie"),
        ("Công nghệ: ", "Tiện ích Chrome MV3 và API Key đẩy dữ liệu"),
        ("Kỹ thuật: ", "Đọc trực tiếp DOM trên Chrome thật của Saler"),
    ], size=13.8, lead_color=C_NAVY, space_after=5, line_spacing=1.15, slide_num=6)
    add_pic(s6, "hero_extension.png", 0.90, 3.74, 5.38, 3.04)

    # Right card: Vietnamese NLP & ML Isolation
    add_box(s6, 6.80, 1.72, 5.88, 5.20, fill_rgb=C_SOFT_TEAL)
    add_text(s6, 7.06, 1.88, 5.38, 0.42, "Chuẩn hóa Tiếng Việt & NLP 3 nhãn", size=20.5, bold=True, color=C_TEAL, slide_num=6)
    add_bullets(s6, 7.06, 2.48, 5.38, 4.25, [
        ("Ý tưởng: ", "Lọc sạch quảng cáo rác và tránh nhầm giá thuê tháng với giá bán m² trước khi ghép tin"),
        ("Công nghệ: ", "Mô hình Hồi quy Logistic đa lớp chuẩn hóa L2 và bộ chuẩn hóa tiếng Việt thuần C#"),
        ("Kỹ thuật: ", "Trích xuất 7 nhóm đặc trưng tách 3 nhãn Bán, Mua, Nhiễu; ánh xạ 221 xã và cô lập cứng 2.205 mẫu HuggingFace khỏi trang người dùng"),
    ], size=16.0, lead_color=C_TEAL, space_after=18, line_spacing=1.28, slide_num=6)
    s6.notes_slide.notes_text_frame.text = "Slide 06: Trình bày rõ ý tưởng, công nghệ và kỹ thuật của 2 chốt chặn đầu vào: Chrome Extension MV3 giảm checkpoint và tầng chuẩn hóa NLP Logistic L2 3 nhãn."

    # =========================================================================
    # SLIDE 07: FEATURE 2 - AI VALUATION & ANTI-GOUGING
    # =========================================================================
    feature_ite_slide(
        prs,
        eyebrow="06 - Tính năng 03: Định giá AI & Kiểm duyệt",
        title="Định giá AI Ridge & Chặn tin ngáo giá bằng GBT",
        metric=("R² = 71,7%", "RidgeLogPrice-v1, 1.317 mẫu, MAE 1,67 tỷ"),
        idea_txt="Giúp người mua nắm mặt bằng giá xã/phường và cảnh báo Admin các tin đăng thổi giá",
        tech_txt="Ridge Regression (RidgeLogPrice-v1) và Gradient Boosted Trees (GBT) cài đặt thuần C#",
        eng_txt="Hồi quy trên log(Giá/m²), cổng MLOps tự chặn model kém và GBT gắn cờ tin vượt 200% mặt bằng",
        img_file="hero_dinhgia.png",
        num=7,
        accent=C_TEAL,
        notes="Slide 07: Cụm 2 mô hình giá chạy ngay trong tiến trình .NET dưới 50ms: RidgeLogPrice-v1 dự báo 6 tháng và GBT kiểm duyệt tin ngáo giá > 200%."
    )

    # =========================================================================
    # SLIDE 08: FEATURE 3A - BUYER BAY GIA
    # =========================================================================
    feature_ite_slide(
        prs,
        eyebrow="07 - Tính năng 04: Chiều Người mua (/BayGia)",
        title="Bẫy Giá săn tin thật tương đồng từ 80%",
        metric=("Cọc 100.000 đ", "Tự động hoàn cọc 100% sau 30 ngày"),
        idea_txt="Tự động canh lô đất giá tốt thay người mua và lọc nhu cầu ảo bằng cơ chế đặt cọc",
        tech_txt="BayGiaRecommendationEngine, Ví điểm giao dịch và bộ quét Playwright theo nhóm chỉ định",
        eng_txt="Chấm điểm đa trường đạt từ 80% trên tin thật, cho dán link nhóm FB và hoàn cọc tự động khi hết hạn",
        img_file="hero_baygia.png",
        num=8,
        accent=C_NAVY,
        notes="Slide 08: Người mua đặt cọc 100k tạo mục tiêu Bẫy Giá, nhận tin đăng sàn và tin cào thật khớp >= 80%, tự hoàn cọc sau 30 ngày nếu không có tin phù hợp."
    )

    # =========================================================================
    # SLIDE 09: FEATURE 3B - SELLER PROACTIVE BUYER SEARCH
    # =========================================================================
    feature_ite_slide(
        prs,
        eyebrow="08 - Tính năng 05: Chiều Chủ tin bán (/TinDang)",
        title="Chủ đất trả phí & Tự bấm quét người mua",
        metric=("30.000 đ / tin", "5 lượt quét mỗi ngày, Gói Pro miễn phí"),
        idea_txt="Chủ tin chủ động săn người mua mới nhất trên MXH thay vì đăng bài rồi ngồi chờ khách gọi",
        tech_txt="SellerBuyerDiscoveryService, Facebook Playwright và cơ chế mở khóa trọn đời qua Ví điểm",
        eng_txt="Xem trước ẩn SĐT, mở khóa một lần, giãn cách quét 120 giây và mời 2 chiều khách Bẫy Giá",
        img_file="hero_seller_buyers.png",
        num=9,
        accent=C_TEAL,
        notes="Slide 09: Chủ tin xem trước số khách khớp, trả 30.000 đ (hoặc 0 đ với gói Pro) để tự bấm quét tối đa 5 lượt/ngày trên nhóm Facebook Nghệ An và bấm Mời xem tin tới khách Bẫy Giá."
    )

    # =========================================================================
    # SLIDE 10: FEATURE 4A - SALER COMPETITOR COMMENT RADAR
    # =========================================================================
    feature_ite_slide(
        prs,
        eyebrow="09 - Tính năng 06: Bàn việc Saler (/SaleRadar)",
        title="Săn khách tiềm năng dưới bình luận đối thủ",
        idea_txt="Tiếp cận sớm khách đang bình luận hỏi mua trên Fanpage và hội nhóm đối thủ cùng khu vực",
        tech_txt="FacebookCommentScannerService, lịch nền SaleRadarSchedulerWorker và giao diện CRM 4 Tab",
        eng_txt="Quét định kỳ 30–60 phút, chấm điểm ý định IntentScore, loại chủ bài/sale spam và gộp bình luận trùng",
        img_file="hero_saler_comments.png",
        num=10,
        accent=C_TEAL,
        notes="Slide 10: Giải trực tiếp bài toán săn khách đối thủ anh hướng dẫn đặt ra, kèm xuất CSV và chuyển thẳng sang đối soát lô bán."
    )

    # =========================================================================
    # SLIDE 11: FEATURE 4B - 3-TIER MATCHING & BLIND 2-WAY OUTREACH
    # =========================================================================
    feature_ite_slide(
        prs,
        eyebrow="10 - Tính năng 07: Ghép kèo & Chống cắt cầu",
        title="Ghép kèo 3 tầng địa giới & Chào 2 đầu che số nhà",
        metric=("20.000 đ / kèo", "Mở SĐT, Zalo và bộ kịch bản chào 2 đầu"),
        idea_txt="Nối đúng Chủ đất với Khách mua nhưng vẫn bảo vệ vị thế môi giới trước nguy cơ bị cắt cầu",
        tech_txt="SalerDealMatcher, SaleDealUnlockService và tham chiếu mặt bằng giá từ RidgeLogPrice-v1",
        eng_txt="Ưu tiên 3 tầng Xã → Huyện → Tỉnh, biên giá -25% đến +20% (loại trên +25%), tự ẩn số nhà và SĐT chủ",
        img_file="hero_saler_pitch.png",
        num=11,
        accent=C_NAVY,
        notes="Slide 11: Thuật toán SalerDealMatcher xét địa giới 3 tầng trước rồi mới xét biên độ giá; kịch bản chào khách tự động ẩn số nhà/SĐT chủ đất kèm phân tích chênh lệch giá AI."
    )

    # =========================================================================
    # SLIDE 12: FEATURE 5 - GIS 3D, CONSULTANT & 5 GMAIL OUTBOX FLOWS
    # =========================================================================
    s12 = prs.slides.add_slide(blank)
    add_title_bar(s12, "11 - Tính năng 08: Thực địa & Giao nhận thư", "Bản đồ GIS 3D, Tư vấn viên & 5 luồng Gmail Outbox", 12)

    add_box(s12, 0.65, 1.72, 5.88, 5.20, fill_rgb=C_SOFT_CARD)
    add_text(s12, 0.90, 1.88, 5.38, 0.42, "Bản đồ GIS 3D & Kênh Tư vấn viên", size=20.0, bold=True, color=C_TEAL, slide_num=12)
    add_bullets(s12, 0.90, 2.36, 5.38, 1.25, [
        ("Ý tưởng: ", "Trực quan hóa vị trí BĐS và dẫn xem thực địa"),
        ("Công nghệ: ", "MapLibre GL 3D/Vệ tinh và phân vùng /Consultant"),
        ("Kỹ thuật: ", "Gom cụm Golden-Angle và chốt lịch hẹn khép kín"),
    ], size=13.8, lead_color=C_TEAL, space_after=5, line_spacing=1.15, slide_num=12)
    add_pic(s12, "hero_consultant.png", 0.90, 3.74, 5.38, 3.04)

    add_box(s12, 6.80, 1.72, 5.88, 5.20, fill_rgb=C_SOFT_CARD)
    add_text(s12, 7.06, 1.88, 5.38, 0.42, "5 luồng Gmail SMTP chống gửi trùng", size=20.0, bold=True, color=C_AMBER, slide_num=12)
    add_bullets(s12, 7.06, 2.36, 5.38, 1.25, [
        ("Ý tưởng: ", "Gửi thư Bẫy Giá, Chủ tin, Saler, OTP không trùng"),
        ("Công nghệ: ", "Hàng đợi EmailOutbox và Gmail SMTP cấu hình nóng"),
        ("Kỹ thuật: ", "Khóa IdempotencyKey, giới hạn gửi và đối soát lỗi"),
    ], size=13.8, lead_color=C_AMBER, space_after=5, line_spacing=1.15, slide_num=12)
    add_pic(s12, "hero_smtp.png", 7.06, 3.74, 5.38, 3.04)
    s12.notes_slide.notes_text_frame.text = "Slide 12: Trình bày đồng bộ Ý tưởng - Công nghệ - Kỹ thuật cho bản đồ GIS 3D, Kênh Tư vấn viên dẫn khách và 5 luồng Gmail Outbox."

    # =========================================================================
    # SLIDE 13: ADMIN CONTROL CENTER (20 CONTROLLERS)
    # =========================================================================
    feature_ite_slide(
        prs,
        eyebrow="12 - Tính năng 09: Trung tâm Quản trị (/Admin)",
        title="Quản trị 20 phân hệ: Kiểm duyệt, SocialBot & MLOps",
        idea_txt="Tập trung kiểm duyệt tin, xử lý bài cào thiếu trường, huấn luyện AI và đối soát tiền vào một cổng",
        tech_txt="ASP.NET Core Area /Admin (20 Controller), GBT kiểm duyệt và SQL Server bật chế độ RCSI",
        eng_txt="Quy trình duyệt SocialBot 3 tầng, phân trang 2 pha cột văn bản lớn và truy vấn thống kê dưới 5 ms",
        img_file="hero_admin_full.png",
        num=13,
        accent=C_NAVY,
        notes="Slide 13: Toàn cảnh cổng Quản trị viên (20/31 Controller) tích hợp GBT duyệt ngáo giá, xử lý báo cáo tin vi phạm, SocialBot 3 tầng, MLOps và quản lý Ví điểm."
    )

    # =========================================================================
    # SLIDE 14: MONETIZATION MODEL
    # =========================================================================
    s14 = prs.slides.add_slide(blank)
    add_title_bar(s14, "13 - Mô hình thu phí (/GoiDichVu & /NguoiDung/ViDiem)", "Thu phí trả trước theo giá trị, không chờ khách tự khai", 14)

    t14 = s14.shapes.add_table(5, 3, Inches(0.65), Inches(1.80), Inches(7.40), Inches(3.65))
    style_clean_table(
        t14.table,
        [2.70, 2.20, 2.50],
        ["Hạng mục", "Gói Free (0 đ)", "Gói Pro (100k / tháng)"],
        [
            ["Hạn mức quét / tháng", "10 lượt / 50 khách", "100 lượt / 1.000 khách*"],
            ["Kênh, Bẫy Giá, AI", "1 kênh, 1 Bẫy, 1 AI", "5 kênh, 10 Bẫy, 40 AI"],
            ["Mở Kèo Match (Saler)", "20.000 đ / kèo", "20.000 đ / kèo"],
            ["Tìm người mua (Chủ tin)", "30.000 đ / tin", "Miễn phí (0 đ)"],
        ],
        font_size=15.5,
        highlight_col=2,
        slide_num=14
    )
    add_text(s14, 0.65, 5.64, 7.40, 0.85, "*Quy tắc hạn mức kép: Chạm 100 lượt quét hoặc 1.000 hồ sơ khách trước đều tự dừng trước", size=15.5, bold=True, color=C_AMBER, slide_num=14)

    add_box(s14, 8.35, 1.80, 4.33, 4.82, fill_rgb=C_SOFT_BLUE)
    add_text(s14, 8.60, 1.98, 3.85, 0.44, "Vì sao thu phí trả trước?", size=20.5, bold=True, color=C_NAVY, slide_num=14)
    add_bullets(s14, 8.60, 2.52, 3.85, 2.20, [
        ("Chống thất thoát: ", "Giao dịch BĐS ký ngoài đời nên không thể dựa vào tự khai online"),
        ("Đủ 3 nguồn thu: ", "Gộp doanh thu Gói Pro, Mở Kèo Match và Mở Tìm người mua"),
    ], size=15.5, space_after=12, slide_num=14)
    add_pic(s14, "hero_revenue.png", 8.52, 4.88, 3.98, 1.50)
    s14.notes_slide.notes_text_frame.text = "Slide 14: Đồng bộ 100% hằng số từ SubscriptionService.cs (Free 1 AI / Pro 40 AI, 100 lượt quét / 1.000 khách) và SaleDealUnlockService / SellerBuyerDiscoveryService (20k / 30k cấu hình động)."

    # =========================================================================
    # SLIDE 15: COMPLETION LEVEL ACHIEVED
    # =========================================================================
    s15 = prs.slides.add_slide(blank)
    add_title_bar(s15, "14 - Đánh giá mức độ hoàn thiện", "Toàn bộ 31 Controller vận hành trên dữ liệu thật", 15)

    t15 = s15.shapes.add_table(7, 3, Inches(0.65), Inches(1.78), Inches(12.03), Inches(4.95))
    style_clean_table(
        t15.table,
        [4.05, 6.08, 1.90],
        ["Phân hệ chức năng", "Kết quả thực tế đã kiểm chứng", "Hoàn thiện"],
        [
            ["1. Cào 4 nguồn và Extension MV3", "Luôn lọc Mới nhất, chọn nguồn, dán URL nhóm địa phương", "100%"],
            ["2. Chuẩn hóa Tiếng Việt và NLP L2", "Tách Bán/Thuê/m², 3 nhãn Bán-Mua-Nhiễu, cô lập tập ML", "100%"],
            ["3. Định giá Ridge AI và GBT duyệt tin", "R² đạt 71,7% có cổng MLOps, cảnh báo ngáo giá trên 200%", "95%"],
            ["4. Bẫy Giá và Chủ đất tìm người mua", "Khớp từ 80% tin thật, tự hoàn cọc 30 ngày, 5 lượt quét/ngày", "100%"],
            ["5. Bàn việc Saler và Comment đối thủ", "4 Tab gọn, đối soát ngược, khớp 3 tầng, chào 2 đầu, xuất CSV", "100%"],
            ["6. Ví VietQR, Tư vấn, Admin và SMTP", "Dual-Quota 40 AI, OTP bảo mật, Outbox 0 trùng, SQL dưới 5 ms", "95%"],
        ],
        font_size=15.8,
        highlight_col=2,
        slide_num=15
    )
    s15.notes_slide.notes_text_frame.text = "Slide 15: Tổng hợp kết quả hoàn thiện đạt được trên cả 6 tác nhân, đã xử lý triệt để 11 lỗi liên tác nhân và đạt 100% PASS kiểm thử E2E trên trình duyệt thật."

    # =========================================================================
    # SLIDE 16: UNFINISHED PARTS & REAL LIMITATIONS
    # =========================================================================
    s16 = prs.slides.add_slide(blank)
    add_title_bar(s16, "15 - Những điểm chưa hoàn thiện", "5 giới hạn thực tế khi đưa hệ thống vào vận hành lớn", 16, accent=C_AMBER)

    limits = [
        ("01. Rủi ro checkpoint Facebook", "Quét Playwright đơn máy chưa có Proxy Pool xoay vòng; nhóm kín chưa join không lấy được bài", C_RED),
        ("02. Sai số Định giá AI vùng ven", "Xã ít mẫu sai số còn rộng; mô hình chưa có biến độ rộng ngõ và khoảng cách GIS tới đường lớn", C_AMBER),
        ("03. Bài đăng để giá trong ảnh", "Chưa tích hợp OCR đọc chữ trên ảnh sổ đỏ, bảng giá hoặc tiếng lóng không kèm con số cụ thể", C_NAVY),
        ("04. Duyệt ví bán tự động", "VietQR mới duyệt qua Admin (chưa nối Webhook 24/7) và không hậu kiểm được công chứng ngoài đời", C_AMBER),
        ("05. Thiếu đẩy tin Zalo / Mobile", "Mới thông báo qua Web và Gmail SMTP, chưa có đẩy tin tức thời cho Saler đang đi thị trường", C_TEAL),
    ]
    for idx, (l_head, l_txt, l_col) in enumerate(limits):
        ly = 1.74 + idx * 1.02
        add_box(s16, 0.65, ly, 12.03, 0.86, fill_rgb=C_SOFT_CARD)
        add_box(s16, 0.65, ly, 0.10, 0.86, fill_rgb=l_col, rounded=False)
        add_text(s16, 0.94, ly + 0.14, 3.85, 0.56, l_head, size=17.5, bold=True, color=l_col, valign=MSO_ANCHOR.MIDDLE, slide_num=16)
        add_text(s16, 4.86, ly + 0.12, 7.65, 0.62, l_txt, size=16.0, color=C_BODY, valign=MSO_ANCHOR.MIDDLE, slide_num=16)
    s16.notes_slide.notes_text_frame.text = "Slide 16: Phân tích thẳng thắn 5 giới hạn thực tế khi mở rộng vận hành thương mại."

    # =========================================================================
    # SLIDE 17: 3-STAGE UPGRADE ROADMAP
    # =========================================================================
    s17 = prs.slides.add_slide(blank)
    add_title_bar(s17, "16 - Hướng khắc phục", "Lộ trình 3 chặng giải quyết các giới hạn trên", 17)

    cols = [
        ("Chặng 1: Thu thập & Ví", C_NAVY, C_SOFT_BLUE, [
            ("Extension đội Sale: ", "Gom dữ liệu từ trình duyệt nhân viên đã join sẵn nhóm địa phương"),
            ("Pool Cookie và Proxy: ", "Xoay vòng tài khoản phụ cho luồng cào ngầm ban đêm"),
            ("Webhook SePay / Casso: ", "Tự động cộng Ví điểm VietQR trong 5 giây 24/7"),
        ]),
        ("Chặng 2: Chiều sâu AI", C_TEAL, C_SOFT_TEAL, [
            ("Khoảng cách GIS: ", "Tính khoảng cách tới quốc lộ, trường, chợ từ OpenStreetMap"),
            ("Biến mặt tiền và ngõ: ", "Đưa độ rộng đường trước nhà và pháp lý vào Ridge v2"),
            ("OCR có chọn lọc: ", "Đọc chữ trên ảnh đối với bài BĐS khuyết giá hoặc diện tích"),
        ]),
        ("Chặng 3: Mở rộng Sàn", C_AMBER, C_SOFT_AMBER, [
            ("Zalo ZNS / Telegram: ", "Bắn cảnh báo tức thời ngay khi có bình luận hỏi mua mới"),
            ("Gói Team cho Sàn: ", "Trưởng nhóm chia hạn mức quét và phân giỏ khách cho sale"),
            ("Mở rộng Bắc Trung Bộ: ", "Nhân rộng bộ địa chính sang Thanh Hóa và Quảng Bình"),
        ]),
    ]
    for idx, (c_title, c_col, c_bg, c_items) in enumerate(cols):
        cx = 0.65 + idx * 4.10
        add_box(s17, cx, 1.80, 3.84, 4.95, fill_rgb=c_bg)
        add_text(s17, cx + 0.25, 2.02, 3.34, 0.48, c_title, size=20.5, bold=True, color=c_col, slide_num=17)
        add_bullets(s17, cx + 0.25, 2.66, 3.34, 3.85, c_items, size=16.0, space_after=16, line_spacing=1.26, slide_num=17)
    s17.notes_slide.notes_text_frame.text = "Slide 17: Phương án kỹ thuật đối ứng 1-1 cho 5 điểm chưa hoàn thiện ở Slide 16."

    # =========================================================================
    # SLIDE 18: LIVE PRODUCT DEMO FLOW (DARK STAGE)
    # =========================================================================
    s18 = prs.slides.add_slide(blank)
    add_title_bar(s18, "17 - Trọng tâm báo cáo: Live Demo", "Kịch bản Live Demo trực tiếp 4 chặng (5 – 7 phút)", 18, dark=True)

    demos = [
        ("CHẶNG 01", "Khách & AI", "/ và /DinhGia", C_TEAL_LIGHT, [
            "Lọc BĐS trên Bản đồ GIS 3D",
            "Định giá AI lô đất Vinh và dự báo 6 tháng",
            "Gửi yêu cầu tư vấn từ trang tin đăng",
        ]),
        ("CHẶNG 02", "Mua & Bán", "/BayGia và /TinDang", C_AMBER_LIGHT, [
            "Xem Bẫy Giá khớp từ 80% dữ liệu thật",
            "Chủ đất mở 30k và tự bấm quét khách FB",
            "Bấm mời 2 chiều nhà đầu tư Bẫy Giá",
        ]),
        ("CHẶNG 03", "Bàn việc Saler", "/SaleRadar và /GoiDichVu", C_TEAL_LIGHT, [
            "Chọn Facebook và nhóm Nghệ An quét Mới nhất",
            "Xem khách hỏi mua bóc từ comment đối thủ",
            "Mở Kèo Match 20k và lời chào che số nhà",
        ]),
        ("CHẶNG 04", "Tư vấn & Admin", "/Consultant và /Admin", C_AMBER_LIGHT, [
            "Tư vấn viên chốt lịch hẹn dẫn xem đất",
            "Admin duyệt tin GBT trên 200% và SocialBot",
            "Đối soát Ví VietQR, MLOps và 5 luồng SMTP",
        ]),
    ]
    for idx, (d_step, d_name, d_url, d_col, d_lines) in enumerate(demos):
        dx = 0.65 + idx * 3.06
        add_box(s18, dx, 1.80, 2.86, 4.92, fill_rgb=C_DARK_CARD)
        add_text(s18, dx + 0.22, 1.98, 2.42, 0.32, d_step, size=13.5, bold=True, color=d_col, slide_num=18)
        add_text(s18, dx + 0.22, 2.34, 2.42, 0.44, d_name, size=20.0, bold=True, color=C_WHITE, slide_num=18)
        add_text(s18, dx + 0.22, 2.82, 2.42, 0.34, d_url, size=13.2, bold=True, color=RGBColor(0x94, 0xA3, 0xB8), slide_num=18)
        items = [("• ", ln) for ln in d_lines]
        add_bullets(s18, dx + 0.22, 3.34, 2.42, 3.15, items, size=15.5, lead_color=d_col, body_color=RGBColor(0xE2, 0xE8, 0xF0), space_after=14, slide_num=18)
    s18.notes_slide.notes_text_frame.text = "Slide 18: Lộ trình 4 chặng bấm demo trực tiếp với đường dẫn chính xác 100% theo Controller thực tế."

    # =========================================================================
    # SLIDE 19: CLOSING & DEMO HANDOFF
    # =========================================================================
    s19 = prs.slides.add_slide(blank)
    set_bg(s19, C_DARK)
    add_box(s19, 0.0, 0.0, 0.16, 7.5, fill_rgb=C_TEAL_LIGHT, rounded=False)

    add_text(s19, 0.85, 0.90, 11.5, 0.38, "TỔNG KẾT & DEMO TRỰC TIẾP  |  CÔNG TY SUDO", size=13.5, bold=True, color=C_TEAL_LIGHT, slide_num=19)
    add_text(s19, 0.85, 1.44, 11.5, 0.85, "Cảm ơn Công ty Sudo & Anh hướng dẫn", size=38, bold=True, color=C_WHITE, slide_num=19)

    add_bullets(s19, 0.85, 2.68, 11.4, 2.60, [
        ("01. Dữ liệu thật đúng đích: ", "Cào 4 nguồn Mới nhất, dán thẳng link nhóm Nghệ An, cô lập 100% tập train ML"),
        ("02. Đúng nghiệp vụ săn khách: ", "Bóc khách hỏi mua dưới comment đối thủ, khớp 3 tầng địa giới, chào 2 đầu che số nhà"),
        ("03. Thu phí trả trước khả thi: ", "Hạn mức kép 100 quét / 1.000 khách và mở khóa kèo qua Ví điểm, không chờ tự khai"),
    ], size=18.2, lead_color=C_TEAL_LIGHT, body_color=RGBColor(0xE2, 0xE8, 0xF0), space_after=18, slide_num=19)

    add_box(s19, 0.85, 5.82, 11.63, 0.92, fill_rgb=C_TEAL)
    add_text(s19, 0.85, 5.82, 11.63, 0.92, "Xin phép chuyển sang trình duyệt để bắt đầu Live Demo sản phẩm", size=20.5, bold=True, color=C_WHITE, align=PP_ALIGN.CENTER, valign=MSO_ANCHOR.MIDDLE, slide_num=19)
    add_page_num(s19, 19, dark=True)
    s19.notes_slide.notes_text_frame.text = "Slide 19: Tổng kết 3 giá trị cốt lõi và chuyển sang màn hình trình duyệt demo trực tiếp."

    # Automated Punctuation & Typo Audit
    bad_patterns = [
        (r"->", "ASCII arrow ->"),
        (r"\.\.", "Double dot .."),
        (r"  {2,}", "Excess spaces"),
        (r"[,\.;:]{2,}", "Double punctuation"),
        (r"\s+[,.;:?!]", "Space before punctuation"),
        (r"·", "Middle dot spam"),
    ]
    issues = []
    for snum, txt in ALL_TEXT_AUDIT:
        for pat, desc in bad_patterns:
            if re.search(pat, txt):
                issues.append(f"Slide {snum:02d} [{desc}]: {txt}")
    if issues:
        print("PUNCTUATION AUDIT WARNINGS:")
        for i in issues:
            print("  -", i)
    else:
        print("PUNCTUATION AUDIT: 0 ISSUES FOUND ACROSS ALL 19 SLIDES.")

    # Save master & backup cleanly
    saved_paths = []
    for target in (OUT_PPTX_MAIN, OUT_PPTX_FINAL):
        try:
            prs.save(target)
            saved_paths.append(target)
            print(f"SAVED: {target} ({len(prs.slides)} slides)")
        except PermissionError:
            print(f"LOCKED (open in viewer): {target}")
    if not saved_paths:
        raise RuntimeError("Could not save any PPTX file!")


if __name__ == "__main__":
    build()
