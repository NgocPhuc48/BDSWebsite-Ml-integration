import os
import textwrap
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import matplotlib.patches as patches
from matplotlib.patches import Ellipse, FancyBboxPatch

OUT_DIR = r"d:\File\QLHS\BaoCao\report_workspace\images\mau_style"
os.makedirs(OUT_DIR, exist_ok=True)

# Font Times New Roman giống hệt Hình 2.1, 2.2, 2.3 của Mau-CNPM.pdf
plt.rcParams["font.family"] = "serif"
plt.rcParams["font.serif"] = ["Times New Roman", "DejaVu Serif"]
plt.rcParams["axes.unicode_minus"] = False


def draw_stick_actor(ax, x, y, label, scale=1.0, fontsize=11.0):
    """Vẽ tác nhân hình người que nét đen mảnh giống Hình 2.1 và 2.2 Mau-CNPM.pdf."""
    r = 0.21 * scale
    head = patches.Circle((x, y + 0.48 * scale), r, fill=True, facecolor="white", edgecolor="#222222", linewidth=1.1, zorder=5)
    ax.add_patch(head)
    ax.plot([x, x], [y + 0.27 * scale, y - 0.16 * scale], color="#222222", linewidth=1.1, zorder=5)
    ax.plot([x - 0.28 * scale, x + 0.28 * scale], [y + 0.14 * scale, y + 0.14 * scale], color="#222222", linewidth=1.1, zorder=5)
    ax.plot([x, x - 0.22 * scale], [y - 0.16 * scale, y - 0.56 * scale], color="#222222", linewidth=1.1, zorder=5)
    ax.plot([x, x + 0.22 * scale], [y - 0.16 * scale, y - 0.56 * scale], color="#222222", linewidth=1.1, zorder=5)
    ax.text(x, y - 0.72 * scale, label, ha="center", va="top", fontsize=fontsize, color="#111111", zorder=6)


def draw_uc_mau(filename, actors, main_ucs, sub_ucs, actor_links, uc_links, figsize=(10.2, 4.8)):
    """
    Vẽ Biểu đồ ca sử dụng đúng mẫu Hình 2.1 (trang 13) của Mau-CNPM.pdf:
    - Khung chữ nhật viền xanh dương mảnh (#5B9BD5), nền trắng
    - Tác nhân người que nét đen mảnh
    - Mũi tên đen mảnh từ tác nhân tới ca sử dụng chính
    - Elip nền trắng viền đen mảnh, chữ Times New Roman
    - Đường nối thẳng từ ca sử dụng chính tới các ca sử dụng con
    """
    fig, ax = plt.subplots(figsize=figsize, dpi=300)
    ax.set_xlim(0, 12)
    ax.set_ylim(0, 5.8)
    ax.axis("off")
    fig.patch.set_facecolor("white")
    ax.set_facecolor("white")

    outer = patches.Rectangle((0.15, 0.15), 11.7, 5.5, fill=True, facecolor="white", edgecolor="#5B9BD5", linewidth=1.2, zorder=1)
    ax.add_patch(outer)

    actor_pos = {}
    for aid, lbl, x, y in actors:
        draw_stick_actor(ax, x, y, lbl, scale=0.82, fontsize=11.0)
        actor_pos[aid] = (x, y)

    uc_pos = {}
    for uid, lbl, x, y, w, h in main_ucs + sub_ucs:
        ell = Ellipse((x, y), w, h, facecolor="white", edgecolor="#333333", linewidth=1.0, zorder=4)
        ax.add_patch(ell)
        wrapped = "\n".join(textwrap.wrap(lbl, width=22)) if "\n" not in lbl else lbl
        ax.text(x, y, wrapped, ha="center", va="center", fontsize=10.5, color="#111111", zorder=5)
        uc_pos[uid] = (x, y, w, h)

    for aid, uid in actor_links:
        ax_x, ax_y = actor_pos[aid]
        ux, uy, uw, uh = uc_pos[uid]
        if ux > ax_x:
            p1 = (ax_x + 0.38, ax_y)
            p2 = (ux - uw / 2 - 0.05, uy)
        else:
            p1 = (ax_x - 0.38, ax_y)
            p2 = (ux + uw / 2 + 0.05, uy)
        ax.annotate(
            "", xy=p2, xytext=p1,
            arrowprops=dict(arrowstyle="->", color="#222222", lw=1.05, mutation_scale=13),
            zorder=3
        )

    for src, dst in uc_links:
        sx, sy, sw, sh = uc_pos[src]
        dx, dy, dw, dh = uc_pos[dst]
        ax.plot([sx, dx], [sy, dy], color="#222222", linewidth=1.0, zorder=2)

    plt.tight_layout(pad=0.1)
    out = os.path.join(OUT_DIR, filename)
    plt.savefig(out, dpi=300, bbox_inches="tight", facecolor="white")
    plt.close(fig)
    print(f"Saved {out}")


def draw_seq_mau(filename, actor_label, objects, messages, figsize=(10.5, 6.2)):
    """
    Vẽ Biểu đồ tuần tự đúng mẫu Hình 2.2 (trang 16) của Mau-CNPM.pdf.
    """
    n_rows = len(messages)
    row_h = 0.50
    top_y = max(6.4, 2.0 + n_rows * row_h)
    fig_h = max(5.4, top_y * 0.78)

    fig, ax = plt.subplots(figsize=(figsize[0], fig_h), dpi=300)
    ax.set_xlim(0, 12.6)
    ax.set_ylim(0, top_y + 0.45)
    ax.axis("off")
    fig.patch.set_facecolor("white")
    ax.set_facecolor("white")

    ax.add_patch(patches.Rectangle((0.12, 0.12), 12.36, top_y + 0.22, fill=True, facecolor="white", edgecolor="#5B9BD5", linewidth=1.2, zorder=1))

    header_y = top_y - 0.42
    bottom_y = 0.35
    xs = {}

    actor_id, ax_x = objects[0][0], objects[0][2]
    xs[actor_id] = ax_x
    draw_stick_actor(ax, ax_x, header_y + 0.04, actor_label, scale=0.60, fontsize=10.0)
    ax.plot([ax_x, ax_x], [header_y - 0.56, bottom_y], linestyle="--", color="#333333", linewidth=0.95, zorder=2)

    for oid, olabel, ox in objects[1:]:
        xs[oid] = ox
        bw, bh = 2.05, 0.42
        rect = patches.Rectangle((ox - bw / 2, header_y - bh / 2), bw, bh,
                                 facecolor="#6EA8DC", edgecolor="#222222", linewidth=0.95, zorder=4)
        ax.add_patch(rect)
        ax.text(ox, header_y, olabel, ha="center", va="center", fontsize=10.2, color="#111111", zorder=5)
        ax.plot([ox, ox], [header_y - bh / 2, bottom_y], linestyle="--", color="#333333", linewidth=0.95, zorder=2)

    cur_y = header_y - 0.85
    spans = {o[0]: [] for o in objects}

    for msg in messages:
        f_id, t_id, text, is_ret = msg["from"], msg["to"], msg["text"], msg.get("ret", False)
        fx, tx = xs[f_id], xs[t_id]
        ls = "--" if is_ret else "-"
        if f_id == t_id:
            lw, lh = 0.55, 0.26
            ax.plot([fx + 0.08, fx + lw, fx + lw], [cur_y, cur_y, cur_y - lh], color="#222222", lw=1.0, zorder=4)
            ax.annotate("", xy=(fx + 0.08, cur_y - lh), xytext=(fx + lw, cur_y - lh),
                        arrowprops=dict(arrowstyle="->", color="#222222", lw=1.0, mutation_scale=12), zorder=4)
            ax.text(fx + lw + 0.08, cur_y - lh / 2, text, ha="left", va="center", fontsize=9.8, color="#111111", zorder=5)
            spans[t_id].append((cur_y + 0.06, cur_y - lh - 0.08))
            cur_y -= (row_h + 0.08)
        else:
            dx = 0.08 if tx > fx else -0.08
            ax.annotate(
                "", xy=(tx - dx, cur_y), xytext=(fx + dx, cur_y),
                arrowprops=dict(arrowstyle="->", linestyle=ls, color="#222222", lw=1.0, mutation_scale=12),
                zorder=4
            )
            mx = (fx + tx) / 2
            ax.text(mx, cur_y + 0.08, text, ha="center", va="bottom", fontsize=9.8, color="#111111",
                    bbox=dict(boxstyle="square,pad=0.02", fc="white", ec="none"), zorder=5)
            spans[t_id].append((cur_y + 0.06, cur_y - 0.24))
            spans[f_id].append((cur_y + 0.06, cur_y - 0.14))
            cur_y -= row_h

    for oid, _, ox in objects:
        if oid == actor_id:
            if spans[oid]:
                s_top = max(s[0] for s in spans[oid])
                s_bot = min(s[1] for s in spans[oid])
                ax.add_patch(patches.Rectangle((ox - 0.06, s_bot), 0.12, s_top - s_bot,
                                               facecolor="#9DC3E6", edgecolor="#222222", linewidth=0.8, zorder=3))
            continue
        if not spans[oid]:
            continue
        sorted_s = sorted(spans[oid], key=lambda s: -s[0])
        merged = []
        for s_top, s_bot in sorted_s:
            if not merged or s_top < merged[-1][1] - 0.30:
                merged.append([s_top, s_bot])
            else:
                merged[-1][1] = min(merged[-1][1], s_bot)
        for s_top, s_bot in merged:
            ax.add_patch(patches.Rectangle((ox - 0.07, s_bot), 0.14, s_top - s_bot,
                                           facecolor="#9DC3E6", edgecolor="#222222", linewidth=0.8, zorder=3))

    plt.tight_layout(pad=0.1)
    out = os.path.join(OUT_DIR, filename)
    plt.savefig(out, dpi=300, bbox_inches="tight", facecolor="white")
    plt.close(fig)
    print(f"Saved {out}")


def draw_wireframe_login_mau(filename):
    """Vẽ giao diện mẫu Đăng nhập wireframe trắng viền đen đồng bộ Hình 2.3 Mau-CNPM.pdf."""
    fig, ax = plt.subplots(figsize=(9.2, 5.2), dpi=300)
    ax.set_xlim(0, 10)
    ax.set_ylim(0, 5.8)
    ax.axis("off")
    fig.patch.set_facecolor("white")

    ax.add_patch(patches.Rectangle((0.15, 0.15), 9.7, 5.5, fill=True, facecolor="white", edgecolor="#5B9BD5", linewidth=1.2, zorder=1))
    ax.add_patch(patches.Rectangle((2.5, 0.65), 5.0, 4.5, fill=True, facecolor="white", edgecolor="#333333", linewidth=1.0, zorder=2))
    ax.text(5.0, 4.72, "ĐĂNG NHẬP HỆ THỐNG QLHS", ha="center", va="center", fontsize=12.5, fontweight="bold", color="#111111", zorder=3)
    ax.text(5.0, 4.35, "Hệ thống Quản lý Học sinh Tiểu học", ha="center", va="center", fontsize=10.2, color="#444444", zorder=3)

    ax.text(2.9, 3.82, "Tên đăng nhập", ha="left", va="center", fontsize=10.5, color="#111111", zorder=3)
    ax.add_patch(patches.Rectangle((2.9, 3.25), 4.2, 0.40, facecolor="white", edgecolor="#333333", linewidth=0.9, zorder=3))
    ax.text(3.05, 3.45, "Nhập tên đăng nhập...", ha="left", va="center", fontsize=9.8, color="#777777", zorder=4)

    ax.text(2.9, 2.86, "Mật khẩu", ha="left", va="center", fontsize=10.5, color="#111111", zorder=3)
    ax.add_patch(patches.Rectangle((2.9, 2.29), 4.2, 0.40, facecolor="white", edgecolor="#333333", linewidth=0.9, zorder=3))
    ax.text(3.05, 2.49, "Nhập mật khẩu...", ha="left", va="center", fontsize=9.8, color="#777777", zorder=4)

    ax.add_patch(patches.Rectangle((2.9, 1.82), 0.22, 0.22, facecolor="white", edgecolor="#333333", linewidth=0.9, zorder=3))
    ax.text(3.25, 1.93, "Ghi nhớ đăng nhập", ha="left", va="center", fontsize=10.0, color="#111111", zorder=3)

    ax.add_patch(FancyBboxPatch((2.9, 1.05), 4.2, 0.46, boxstyle="round,pad=0.02,rounding_size=0.06",
                                facecolor="#198754", edgecolor="none", zorder=3))
    ax.text(5.0, 1.28, "Đăng nhập", ha="center", va="center", fontsize=11.0, fontweight="bold", color="white", zorder=4)

    plt.tight_layout(pad=0.1)
    out = os.path.join(OUT_DIR, filename)
    plt.savefig(out, dpi=300, bbox_inches="tight", facecolor="white")
    plt.close(fig)
    print(f"Saved {out}")


def draw_wireframe_list_mau(filename, title, add_label, col_headers, col_ratios):
    """
    Vẽ giao diện mẫu quản lý danh sách đúng hệt Hình 2.3 (trang 17) của Mau-CNPM.pdf.
    """
    fig, ax = plt.subplots(figsize=(10.5, 5.5), dpi=300)
    ax.set_xlim(0, 12)
    ax.set_ylim(0, 6.2)
    ax.axis("off")
    fig.patch.set_facecolor("white")

    ax.add_patch(patches.Rectangle((0.15, 0.15), 11.7, 5.9, fill=True, facecolor="white", edgecolor="#5B9BD5", linewidth=1.2, zorder=1))

    ax.add_patch(patches.Rectangle((8.5, 5.25), 3.15, 0.62, facecolor="white", edgecolor="#333333", linewidth=0.95, zorder=2))
    ax.text(10.075, 5.56, "Ảnh và tên đăng nhập", ha="center", va="center", fontsize=10.5, color="#111111", zorder=3)

    ax.add_patch(patches.Rectangle((0.35, 0.35), 2.35, 4.72, facecolor="white", edgecolor="#333333", linewidth=0.95, zorder=2))
    ax.text(1.525, 3.65, "Danh sách\nthanh thực\nđơn", ha="center", va="center", fontsize=11.5, color="#111111", zorder=3)

    cx, cy, cw, ch = 2.95, 0.35, 8.70, 4.72
    ax.add_patch(patches.Rectangle((cx, cy), cw, ch, facecolor="white", edgecolor="#333333", linewidth=0.95, zorder=2))

    ax.text(cx + 0.35, cy + ch - 0.42, title, ha="left", va="center", fontsize=12.5, fontweight="bold", color="#111111", zorder=3)

    btn_w = max(2.2, len(add_label) * 0.115 + 0.45)
    ax.add_patch(FancyBboxPatch((cx + 0.35, cy + ch - 1.12), btn_w, 0.44, boxstyle="round,pad=0.02,rounding_size=0.06",
                                facecolor="#198754", edgecolor="none", zorder=3))
    ax.text(cx + 0.35 + btn_w / 2, cy + ch - 0.90, f"+ {add_label}", ha="center", va="center", fontsize=10.5, fontweight="bold", color="white", zorder=4)

    tx0 = cx + 0.35
    tw = cw - 0.70
    tot = sum(col_ratios)
    cws = [tw * r / tot for r in col_ratios]

    hdr_h = 0.52
    row_h = 0.72
    table_top = cy + ch - 1.40

    x = tx0
    for h_txt, w in zip(col_headers, cws):
        ax.add_patch(patches.Rectangle((x, table_top - hdr_h), w, hdr_h, facecolor="white", edgecolor="#333333", linewidth=0.9, zorder=3))
        ax.text(x + w / 2, table_top - hdr_h / 2, h_txt, ha="center", va="center", fontsize=10.5, color="#111111", zorder=4)
        x += w

    ry = table_top - hdr_h
    for r_i in range(3):
        ry -= row_h
        x = tx0
        for c_i, w in enumerate(cws):
            ax.add_patch(patches.Rectangle((x, ry), w, row_h, facecolor="white", edgecolor="#333333", linewidth=0.9, zorder=3))
            if r_i == 0 and c_i == len(cws) - 1:
                bw = 0.44
                bh = 0.38
                gap = 0.10
                total_bw = bw * 3 + gap * 2
                bx0 = x + (w - total_bw) / 2
                by0 = ry + (row_h - bh) / 2
                for k, (lbl, col) in enumerate([("Sửa", "#3B82F6"), ("Xóa", "#DC3545"), ("Mở", "#198754")]):
                    bx = bx0 + k * (bw + gap)
                    ax.add_patch(FancyBboxPatch((bx, by0), bw, bh, boxstyle="round,pad=0.01,rounding_size=0.06",
                                                facecolor=col, edgecolor="none", zorder=4))
                    ax.text(bx + bw / 2, by0 + bh / 2, lbl, ha="center", va="center", fontsize=8.0, fontweight="bold", color="white", zorder=5)
            x += w

    plt.tight_layout(pad=0.1)
    out = os.path.join(OUT_DIR, filename)
    plt.savefig(out, dpi=300, bbox_inches="tight", facecolor="white")
    plt.close(fig)
    print(f"Saved {out}")


def main():
    # 1. Hình 2.1 - Biểu đồ ca sử dụng đăng nhập và phân quyền
    draw_uc_mau(
        "h2_01_uc_auth.png",
        actors=[
            ("admin", "Quản trị viên", 1.35, 4.35),
            ("gv", "Giáo viên", 1.35, 2.75),
            ("ph", "Phụ huynh", 1.35, 1.15),
        ],
        main_ucs=[
            ("login", "Đăng nhập /\nĐăng xuất", 4.75, 2.45, 2.65, 1.05),
            ("qltk", "Quản lý tài khoản\nvà phân quyền", 4.75, 4.45, 2.95, 1.05),
        ],
        sub_ucs=[
            ("add", "Thêm mới tài khoản", 9.3, 4.95, 2.95, 0.85),
            ("edit", "Chỉnh sửa tài khoản", 9.3, 3.85, 2.95, 0.85),
            ("del", "Khóa / Xóa tài khoản", 9.3, 2.75, 2.95, 0.85),
        ],
        actor_links=[
            ("admin", "qltk"), ("admin", "login"),
            ("gv", "login"), ("ph", "login"),
        ],
        uc_links=[
            ("qltk", "add"), ("qltk", "edit"), ("qltk", "del"),
        ]
    )

    # 2. Hình 2.2 - Biểu đồ ca sử dụng quản lý năm học
    draw_uc_mau(
        "h2_02_uc_namhoc.png",
        actors=[("admin", "Quản trị viên", 1.45, 2.95)],
        main_ucs=[("ql", "Quản lý năm học", 4.75, 2.95, 2.75, 0.95)],
        sub_ucs=[
            ("s1", "Thêm mới năm học", 9.15, 4.85, 3.05, 0.82),
            ("s2", "Chỉnh sửa năm học", 9.15, 3.60, 3.05, 0.82),
            ("s3", "Xóa năm học", 9.15, 2.35, 3.05, 0.82),
            ("s4", "Khởi tạo học kỳ và\n35 khung tiết", 9.15, 1.05, 3.25, 0.95),
        ],
        actor_links=[("admin", "ql")],
        uc_links=[("ql", "s1"), ("ql", "s2"), ("ql", "s3"), ("ql", "s4")]
    )

    # 3. Hình 2.3 - Biểu đồ tuần tự đăng nhập và phân quyền
    draw_seq_mau(
        "h2_03_seq_login.png",
        "Người dùng",
        [("u", "Người dùng", 1.1), ("ui", ":Giao diện", 3.9), ("sys", ":Hệ thống", 7.4), ("db", ":Cơ sở dữ liệu", 10.9)],
        [
            {"from": "u", "to": "ui", "text": "1. Nhập tên đăng nhập, mật khẩu và gửi yêu cầu"},
            {"from": "ui", "to": "sys", "text": "2. Gửi thông tin xác thực (/Account/Login)"},
            {"from": "sys", "to": "db", "text": "3. Kiểm tra tài khoản trong bảng tai_khoan"},
            {"from": "db", "to": "sys", "text": "[Hợp lệ và hoạt động]", "ret": True},
            {"from": "sys", "to": "db", "text": "4. Lấy họ tên từ giao_vien / phu_huynh"},
            {"from": "db", "to": "sys", "text": "[Trả về hồ sơ]", "ret": True},
            {"from": "sys", "to": "ui", "text": "5a. Cấp Cookie 8h và điều hướng theo vai trò", "ret": True},
            {"from": "ui", "to": "ui", "text": "6a. Hiển thị trang làm việc tương ứng"},
            {"from": "sys", "to": "ui", "text": "5b. [Sai thông tin / Bị khóa] Trả về lỗi", "ret": True},
            {"from": "ui", "to": "u", "text": "6b. Hiển thị thông báo lỗi đăng nhập", "ret": True},
        ]
    )

    # 4. Hình 2.4 - Giao diện mẫu đăng nhập hệ thống
    draw_wireframe_login_mau("h2_04_mock_login.png")

    # 5. Hình 2.5 - Giao diện mẫu quản lý tài khoản và phân quyền (đúng hệt Hình 2.3 Mau-CNPM.pdf)
    draw_wireframe_list_mau(
        "h2_05_mock_taikhoan.png",
        title="Danh sách tài khoản",
        add_label="Thêm tài khoản",
        col_headers=["STT", "Tên đăng nhập", "Vai trò", "Trạng thái", "Chức năng"],
        col_ratios=[0.7, 2.0, 1.4, 1.5, 2.1]
    )

    # 6. Hình 2.6 - Biểu đồ ca sử dụng quản lý lớp học
    draw_uc_mau(
        "h2_06_uc_lophoc.png",
        actors=[("admin", "Quản trị viên", 1.45, 2.95)],
        main_ucs=[("ql", "Quản lý lớp học", 4.75, 2.95, 2.75, 0.95)],
        sub_ucs=[
            ("s1", "Lọc và xem danh sách lớp", 9.15, 4.80, 3.25, 0.85),
            ("s2", "Thêm mới lớp học", 9.15, 3.55, 3.05, 0.85),
            ("s3", "Sửa lớp và gán GVCN", 9.15, 2.30, 3.05, 0.85),
            ("s4", "Xóa lớp học", 9.15, 1.05, 3.05, 0.85),
        ],
        actor_links=[("admin", "ql")],
        uc_links=[("ql", "s1"), ("ql", "s2"), ("ql", "s3"), ("ql", "s4")]
    )

    # 7. Hình 2.7 - Biểu đồ ca sử dụng quản lý học sinh
    draw_uc_mau(
        "h2_07_uc_hocsinh.png",
        actors=[("admin", "Quản trị viên", 1.45, 2.95)],
        main_ucs=[("ql", "Quản lý học sinh", 4.75, 2.95, 2.75, 0.95)],
        sub_ucs=[
            ("s1", "Tìm kiếm và lọc học sinh", 9.15, 4.80, 3.25, 0.85),
            ("s2", "Thêm mới và phân lớp", 9.15, 3.55, 3.05, 0.85),
            ("s3", "Cập nhật và chuyển lớp", 9.15, 2.30, 3.05, 0.85),
            ("s4", "Xóa mềm hồ sơ học sinh", 9.15, 1.05, 3.25, 0.85),
        ],
        actor_links=[("admin", "ql")],
        uc_links=[("ql", "s1"), ("ql", "s2"), ("ql", "s3"), ("ql", "s4")]
    )

    # 8. Hình 2.8 - Biểu đồ ca sử dụng quản lý giáo viên
    draw_uc_mau(
        "h2_08_uc_giaovien.png",
        actors=[("admin", "Quản trị viên", 1.45, 2.95)],
        main_ucs=[("ql", "Quản lý giáo viên", 4.75, 2.95, 2.75, 0.95)],
        sub_ucs=[
            ("s1", "Thêm GV và cấp tài khoản", 9.15, 4.80, 3.25, 0.85),
            ("s2", "Sửa hồ sơ và chuyên môn", 9.15, 3.55, 3.25, 0.85),
            ("s3", "Đặt lại mật khẩu mặc định", 9.15, 2.30, 3.25, 0.85),
            ("s4", "Xóa giáo viên và tài khoản", 9.15, 1.05, 3.25, 0.85),
        ],
        actor_links=[("admin", "ql")],
        uc_links=[("ql", "s1"), ("ql", "s2"), ("ql", "s3"), ("ql", "s4")]
    )

    # 9. Hình 2.9 - Biểu đồ ca sử dụng quản lý thời khóa biểu
    draw_uc_mau(
        "h2_09_uc_tkb.png",
        actors=[
            ("admin", "Quản trị viên", 1.25, 4.05),
            ("gv", "Giáo viên", 1.25, 1.50),
            ("ph", "Phụ huynh", 10.75, 1.08),
        ],
        main_ucs=[
            ("ql", "Quản lý thời\nkhóa biểu", 4.25, 4.05, 2.45, 1.05),
            ("gv_x", "Xem và phản hồi\nbản TKB nháp", 4.55, 2.05, 2.75, 0.88),
            ("xem", "Tra cứu TKB\nchính thức", 6.80, 0.96, 2.55, 0.84),
        ],
        sub_ucs=[
            ("s1", "Phân công giảng dạy", 8.65, 5.15, 3.15, 0.70),
            ("s2", "Cấu hình và chốt đầu vào", 8.65, 4.35, 3.15, 0.70),
            ("s3", "Xếp TKB tự động CP-SAT", 8.65, 3.55, 3.15, 0.70),
            ("s4", "Tinh chỉnh, duyệt, công bố", 8.65, 2.75, 3.15, 0.70),
        ],
        actor_links=[
            ("admin", "ql"),
            ("gv", "gv_x"), ("gv", "xem"),
            ("ph", "xem"),
        ],
        uc_links=[("ql", "s1"), ("ql", "s2"), ("ql", "s3"), ("ql", "s4")]
    )

    # 10. Hình 2.10 - Biểu đồ tuần tự chốt đầu vào và xếp thời khóa biểu tự động
    draw_seq_mau(
        "h2_10_seq_tkb.png",
        "Quản trị viên",
        [("adm", "Quản trị viên", 1.0), ("ui", ":Giao diện", 3.5), ("sys", ":Hệ thống", 6.2), ("sat", ":Bộ giải CP-SAT", 8.9), ("db", ":Cơ sở dữ liệu", 11.4)],
        [
            {"from": "adm", "to": "ui", "text": "1. Yêu cầu chốt đầu vào đợt xếp"},
            {"from": "ui", "to": "sys", "text": "2. Kiểm tra điều kiện & tạo bản chụp"},
            {"from": "sys", "to": "db", "text": "3. Lưu dau_vao_da_chot_json (DA_XAC_NHAN)"},
            {"from": "db", "to": "sys", "text": "[Thành công]", "ret": True},
            {"from": "adm", "to": "ui", "text": "4. Chọn Xếp thời khóa biểu tự động"},
            {"from": "ui", "to": "sys", "text": "5. Đọc bản chụp, đặt DANG_XEP"},
            {"from": "sys", "to": "sat", "text": "6. Nạp 10 ràng buộc cứng + hàm phạt & Solve()"},
            {"from": "sat", "to": "sys", "text": "[Optimal / Feasible]", "ret": True},
            {"from": "sys", "to": "db", "text": "7a. Lưu chi tiết TKB & đặt LICH_NHAP"},
            {"from": "sys", "to": "ui", "text": "8a. [Thành công] Hiển thị lịch nháp", "ret": True},
            {"from": "sat", "to": "sys", "text": "[Infeasible / Hết thời gian]", "ret": True},
            {"from": "sys", "to": "db", "text": "7b. Ghi báo cáo lỗi & đặt XEP_THAT_BAI"},
            {"from": "sys", "to": "ui", "text": "8b. [Thất bại] Thông báo nguyên nhân", "ret": True},
        ]
    )

    # 11. Hình 2.11 - Biểu đồ ca sử dụng quản lý chuyên cần
    draw_uc_mau(
        "h2_11_uc_chuyencan.png",
        actors=[
            ("gv", "Giáo viên", 1.25, 4.15),
            ("admin", "Quản trị viên", 1.25, 1.75),
            ("ph", "Phụ huynh", 10.75, 1.75),
        ],
        main_ucs=[
            ("qlgv", "Quản lý chuyên\ncần lớp", 4.35, 4.15, 2.55, 1.05),
            ("gs", "Giám sát, thống kê\nvà xuất CSV", 4.75, 1.95, 3.05, 0.95),
            ("phx", "Xem chuyên cần và\ngửi đơn xin nghỉ", 7.85, 1.25, 2.95, 0.95),
        ],
        sub_ucs=[
            ("s1", "Điểm danh đầu buổi / cả lớp", 8.75, 4.95, 3.35, 0.80),
            ("s2", "Hủy bản ghi điểm danh", 8.75, 3.95, 3.15, 0.80),
            ("s3", "Xem thống kê chuyên cần lớp", 8.75, 2.95, 3.35, 0.80),
        ],
        actor_links=[
            ("gv", "qlgv"),
            ("admin", "gs"),
            ("ph", "phx"),
        ],
        uc_links=[("qlgv", "s1"), ("qlgv", "s2"), ("qlgv", "s3")]
    )


if __name__ == "__main__":
    main()
