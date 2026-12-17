# -*- coding: utf-8 -*-
"""
Generates clean, modern browser-framed hero UI screenshots (zero clutter boxes!)
and a bold, large-type 4-layer architecture diagram for the redesigned 18-slide NhaTot.vn deck.
"""
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import matplotlib.patches as patches

ARTIFACT_DIR = r"C:\Users\Phongk5\.gemini\antigravity\brain\1efa3bbc-8f15-4664-9272-95eabaf0f644"
OUT_DIR = r"d:\Projects\BDSWebsite-Ml-integration-website\BDSWebsite-Ml-integration-toolsinside\BDSWebsite-Ml-integration-toolsinside\NhaTot\Baocao\slide_assets"
os.makedirs(OUT_DIR, exist_ok=True)

plt.rcParams["font.sans-serif"] = ["Segoe UI", "Arial", "Tahoma"]
plt.rcParams["axes.unicode_minus"] = False


def get_font(size: int, bold: bool = False):
    path = r"C:\Windows\Fonts\segoeuib.ttf" if bold else r"C:\Windows\Fonts\segoeui.ttf"
    if os.path.exists(path):
        return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def copy_editorial_illustrations():
    mapping = {
        "ext_01_editorial_proptech_1797440884227.jpg": "ext_01_editorial_proptech.png",
        "ext_02_editorial_broker_matching_1797440903302.jpg": "ext_02_editorial_broker_matching.png",
    }
    for src_name, dst_name in mapping.items():
        src = os.path.join(ARTIFACT_DIR, src_name)
        dst = os.path.join(OUT_DIR, dst_name)
        im = Image.open(src).convert("RGB")
        im.save(dst, "PNG", optimize=True)


def make_browser_mockup(im: Image.Image, url_label: str, dst_name: str):
    """
    Wraps a tightly cropped UI screenshot in a clean modern browser window frame
    with a subtle top bar, 3 window dots, centered URL pill, and soft drop shadow on white.
    """
    w, h = im.size
    bar_h = max(36, int(w * 0.032))
    win_w = w
    win_h = h + bar_h

    # Window image
    win = Image.new("RGB", (win_w, win_h), "#FFFFFF")
    draw_w = ImageDraw.Draw(win)
    # Top browser chrome bar
    draw_w.rectangle([0, 0, win_w, bar_h], fill="#F1F5F9")
    draw_w.line([(0, bar_h), (win_w, bar_h)], fill="#E2E8F0", width=2)

    # 3 subtle window dots
    dot_r = max(5, int(bar_h * 0.15))
    dot_y = bar_h // 2
    dot_colors = ["#CBD5E1", "#CBD5E1", "#CBD5E1"]
    for idx, dc in enumerate(dot_colors):
        dx = int(bar_h * 0.55) + idx * int(dot_r * 3.0)
        draw_w.ellipse([dx - dot_r, dot_y - dot_r, dx + dot_r, dot_y + dot_r], fill=dc)

    # URL pill
    pill_w = min(int(win_w * 0.44), 460)
    pill_h = int(bar_h * 0.62)
    px1 = (win_w - pill_w) // 2
    py1 = (bar_h - pill_h) // 2
    draw_w.rounded_rectangle([px1, py1, px1 + pill_w, py1 + pill_h], radius=6, fill="#FFFFFF", outline="#E2E8F0", width=1)
    url_font = get_font(max(13, int(pill_h * 0.58)), bold=False)
    bb = draw_w.textbbox((0, 0), url_label, font=url_font)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    draw_w.text((px1 + (pill_w - tw) / 2, py1 + (pill_h - th) / 2 - 2), url_label, fill="#64748B", font=url_font)

    win.paste(im, (0, bar_h))

    # Draw 2px crisp window border
    draw_w.rectangle([0, 0, win_w - 1, win_h - 1], outline="#CBD5E1", width=2)

    # Add subtle soft drop shadow on transparent RGBA canvas (blends cleanly on white OR tinted cards!)
    pad = 22
    shadow = Image.new("RGBA", (win_w + pad * 2, win_h + pad * 2), (255, 255, 255, 0))
    s_draw = ImageDraw.Draw(shadow)
    s_draw.rectangle([pad + 3, pad + 6, pad + win_w + 3, pad + win_h + 6], fill=(15, 23, 42, 32))
    shadow = shadow.filter(ImageFilter.GaussianBlur(radius=10))
    shadow.paste(win.convert("RGBA"), (pad, pad))

    dst = os.path.join(OUT_DIR, dst_name)
    shadow.save(dst, "PNG", optimize=True)
    print(f"Mockup {dst_name} -> {shadow.size}")


def crop_and_wrap(src_name: str, dst_name: str, url_label: str, crop_norm):
    src = os.path.join(ARTIFACT_DIR, src_name)
    im = Image.open(src).convert("RGB")
    w, h = im.size
    x1, y1, x2, y2 = crop_norm
    cropped = im.crop((int(x1 * w), int(y1 * h), int(x2 * w), int(y2 * h)))
    make_browser_mockup(cropped, url_label, dst_name)


def build_dinhgia_hero():
    """Side-by-side wide hero view of /DinhGia so it fills 65% of the slide with large readable UI."""
    src = os.path.join(ARTIFACT_DIR, "dg_01_dinhgia_forecast_clean.png")
    im = Image.open(src).convert("RGB")
    w, h = im.size
    # Top header + form
    top = im.crop((int(0.12 * w), int(0.032 * h), int(0.88 * w), int(0.283 * h)))
    # Result price + forecast table
    res_cards = im.crop((int(0.15 * w), int(0.320 * h), int(0.85 * w), int(0.405 * h)))
    res_table = im.crop((int(0.15 * w), int(0.518 * h), int(0.85 * w), int(0.652 * h)))

    # Stack res_cards + res_table on right, place next to top on left -> wide 16:10 hero!
    col_w = top.width
    rc_h = int(res_cards.height * (col_w / res_cards.width))
    rt_h = int(res_table.height * (col_w / res_table.width))
    rc_r = res_cards.resize((col_w, rc_h), Image.Resampling.LANCZOS)
    rt_r = res_table.resize((col_w, rt_h), Image.Resampling.LANCZOS)

    right_col_h = rc_h + 14 + rt_h
    right_col = Image.new("RGB", (col_w, right_col_h), "#FFFFFF")
    right_col.paste(rc_r, (0, 0))
    right_col.paste(rt_r, (0, rc_h + 14))

    # Match heights cleanly
    target_h = max(top.height, right_col_h)
    wide = Image.new("RGB", (col_w * 2 + 24, target_h + 24), "#F8FAFC")
    wide.paste(top, (8, (target_h + 24 - top.height) // 2))
    wide.paste(right_col, (col_w + 16, (target_h + 24 - right_col_h) // 2))
    make_browser_mockup(wide, "nhatot.vn/DinhGia — RidgeLogPrice-v1", "hero_dinhgia.png")


def build_all_mockups():
    # Slide 05: Live Crawler 4 sources
    crop_and_wrap("sr_01_tab4_live_crawl_inputs.png", "hero_crawler.png", "nhatot.vn/SaleRadar — Playwright Live Crawler", (0.04, 0.09, 0.96, 0.96))
    # Slide 06: Chrome Extension MV3
    crop_and_wrap("sr_06_admin_separated_extension.png", "hero_extension.png", "nhatot.vn/SaleRadar/Extension — Manifest V3", (0.19, 0.09, 0.81, 0.71))
    # Slide 07: DinhGia AI wide hero
    build_dinhgia_hero()
    # Slide 08: BayGia Buyer >= 80%
    crop_and_wrap("bg_02_chitiet_matches.png", "hero_baygia.png", "nhatot.vn/BayGia/ChiTiet/16 — Khớp >= 80%", (0.045, 0.135, 0.955, 0.99))
    # Slide 09: Seller Find Buyer
    crop_and_wrap("sbd_04_live_crawl_results_matched.png", "hero_seller_buyers.png", "nhatot.vn/TinDang/TimNguoiMua/2233", (0.045, 0.088, 0.955, 0.555))
    # Slide 10: Saler Competitor Comment Buyers
    crop_and_wrap("sr_03_tab2_facebook_channel_buyers.png", "hero_saler_comments.png", "nhatot.vn/SaleRadar — Khách hỏi mua kênh đối thủ", (0.04, 0.09, 0.96, 0.81))
    # Slide 11: Saler Clean Unlocked 2-Way Outreach
    crop_and_wrap("fa_05_broker_saleradar_unlocked_clean.png", "hero_saler_pitch.png", "nhatot.vn/SaleRadar — Kịch bản chào 2 đầu", (0.10, 0.032, 0.90, 0.76))
    # Slide 12: Consultant + SMTP Outbox
    crop_and_wrap("fa_04_consultant_channel_verified.png", "hero_consultant.png", "nhatot.vn/Consultant/LichHen", (0.188, 0.08, 0.988, 0.88))
    crop_and_wrap("adm_03_email_delivery_5flows.png", "hero_smtp.png", "nhatot.vn/Admin/EmailDelivery — 5 luồng Outbox", (0.215, 0.31, 0.985, 0.87))
    # Slide 13: Full Admin Dashboard + 20-module sidebar hero
    crop_and_wrap("fa_06_admin_dashboard_full_revenue.png", "hero_admin_full.png", "nhatot.vn/Admin/Dashboard — 20 phân hệ điều hành", (0.005, 0.005, 0.992, 0.96))
    # Slide 14: Admin 3-stream revenue cards
    crop_and_wrap("fa_06_admin_dashboard_full_revenue.png", "hero_revenue.png", "nhatot.vn/Admin/Dashboard — Doanh thu dịch vụ", (0.215, 0.18, 0.985, 0.44))


def build_clean_architecture_diagram():
    """Bold, spacious, large-font 4-stage horizontal architecture diagram on pure white."""
    fig, ax = plt.subplots(figsize=(12.0, 4.4), dpi=300)
    ax.set_xlim(0, 12.0)
    ax.set_ylim(0, 4.4)
    ax.axis("off")
    fig.patch.set_facecolor("#FFFFFF")

    stages = [
        ("01. THU THẬP", "#1E3A8A", "#EFF6FF", [
            "Playwright C# (4 nguồn)",
            "Luôn lọc Mới nhất",
            "Dán URL nhóm địa phương",
            "Chrome Extension MV3",
        ]),
        ("02. LÀM SẠCH", "#0F766E", "#F0FDFA", [
            "Khử trùng 3 mã Hash",
            "Tách Bán, Thuê, Giá m²",
            "Ánh xạ 2 Tỉnh, 221 Xã",
            "Cô lập 2.205 mẫu train ML",
        ]),
        ("03. CỤM AI C#", "#B45309", "#FFFBEB", [
            "NLP L2 (Bán, Mua, Nhiễu)",
            "Định giá Ridge (R² = 71,7%)",
            "GBT chặn ngáo giá > 200%",
            "Ghép kèo 3 tầng khu vực",
        ]),
        ("04. ỨNG DỤNG", "#0F172A", "#F1F5F9", [
            "ASP.NET Core 8 (6 tác nhân)",
            "Bản đồ MapLibre GIS 3D",
            "Ví điểm và Hạn mức kép",
            "SQL RCSI và 5 luồng SMTP",
        ]),
    ]

    w = 2.68
    gap = 0.34
    x0 = 0.12
    for idx, (title, c_main, c_bg, bullets) in enumerate(stages):
        x = x0 + idx * (w + gap)
        box = patches.FancyBboxPatch(
            (x, 0.20), w, 4.00,
            boxstyle="round,pad=0.04,rounding_size=0.14",
            linewidth=1.5, edgecolor=c_main, facecolor=c_bg
        )
        ax.add_patch(box)

        hdr = patches.FancyBboxPatch(
            (x, 3.52), w, 0.68,
            boxstyle="round,pad=0.04,rounding_size=0.12",
            linewidth=0, facecolor=c_main
        )
        ax.add_patch(hdr)
        ax.text(x + w / 2, 3.86, title, color="white", fontsize=12.5, fontweight="bold", ha="center", va="center")

        for b_idx, b_txt in enumerate(bullets):
            by = 2.88 - b_idx * 0.74
            pill = patches.FancyBboxPatch(
                (x + 0.14, by - 0.24), w - 0.28, 0.54,
                boxstyle="round,pad=0.02,rounding_size=0.08",
                linewidth=0.8, edgecolor="#CBD5E1", facecolor="#FFFFFF"
            )
            ax.add_patch(pill)
            ax.text(x + w / 2, by + 0.03, b_txt, color="#0F172A", fontsize=10.8, fontweight="bold", ha="center", va="center")

        if idx < 3:
            ax.annotate(
                "", xy=(x + w + gap - 0.03, 2.20), xytext=(x + w + 0.05, 2.20),
                arrowprops=dict(arrowstyle="-|>,head_width=0.35,head_length=0.32", lw=2.4, color="#475569")
            )

    plt.tight_layout(pad=0.05)
    dst = os.path.join(OUT_DIR, "hero_architecture.png")
    plt.savefig(dst, dpi=300, facecolor="#FFFFFF")
    plt.close(fig)
    print(f"Saved {dst}")


if __name__ == "__main__":
    copy_editorial_illustrations()
    build_all_mockups()
    build_clean_architecture_diagram()
    print("CLEAN V2 HERO ASSETS GENERATED.")
