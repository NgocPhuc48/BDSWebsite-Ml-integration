import os
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
import matplotlib.patches as patches
from matplotlib.patches import FancyBboxPatch, Ellipse
import textwrap

OUT_UML = r"d:\File\QLHS\BaoCao\report_workspace\images\uml"
OUT_MOCK = r"d:\File\QLHS\BaoCao\report_workspace\images\mockups"
os.makedirs(OUT_UML, exist_ok=True)
os.makedirs(OUT_MOCK, exist_ok=True)

plt.rcParams['font.sans-serif'] = ['Arial', 'DejaVu Sans']
plt.rcParams['axes.unicode_minus'] = False


def draw_stick_figure(ax, x, y, label, scale=1.0, fontsize=9.5):
    """Vẽ tác nhân hình người que chuẩn UML."""
    r = 0.22 * scale
    head = patches.Circle((x, y + 0.52 * scale), r, fill=True, facecolor='#FFFFFF', edgecolor='#1F4E79', linewidth=1.6, zorder=5)
    ax.add_patch(head)
    # Body
    ax.plot([x, x], [y + 0.30 * scale, y - 0.18 * scale], color='#1F4E79', linewidth=1.6, zorder=5)
    # Arms
    ax.plot([x - 0.28 * scale, x + 0.28 * scale], [y + 0.14 * scale, y + 0.14 * scale], color='#1F4E79', linewidth=1.6, zorder=5)
    # Legs
    ax.plot([x, x - 0.22 * scale], [y - 0.18 * scale, y - 0.56 * scale], color='#1F4E79', linewidth=1.6, zorder=5)
    ax.plot([x, x + 0.22 * scale], [y - 0.18 * scale, y - 0.56 * scale], color='#1F4E79', linewidth=1.6, zorder=5)
    ax.text(x, y - 0.72 * scale, label, ha='center', va='top', fontsize=fontsize, fontweight='bold', color='#1A1A1A', zorder=6)


def draw_use_case_diagram(filename, system_title, actors, use_cases, associations, relations=None, figsize=(10.5, 6.2)):
    """
    actors: list of (id, label, x, y)
    use_cases: list of (id, label, x, y, w, h)
    associations: list of (actor_id, uc_id)
    relations: list of (src_uc_id, dst_uc_id, stereotype) e.g. '«include»', '«extend»'
    """
    fig, ax = plt.subplots(figsize=figsize, dpi=300)
    ax.set_xlim(0, 12)
    ax.set_ylim(0, 8)
    ax.axis('off')
    fig.patch.set_facecolor('white')
    ax.set_facecolor('white')

    # System boundary box
    box_x, box_y, box_w, box_h = 2.6, 0.45, 6.8, 7.1
    sys_box = FancyBboxPatch(
        (box_x, box_y), box_w, box_h,
        boxstyle="round,pad=0.04,rounding_size=0.12",
        facecolor='#F8FBFF', edgecolor='#2F5597', linewidth=1.8, zorder=1
    )
    ax.add_patch(sys_box)
    ax.text(box_x + box_w / 2, box_y + box_h - 0.28, system_title,
            ha='center', va='center', fontsize=10.5, fontweight='bold', color='#1F4E79', zorder=4)

    actor_pos = {}
    for aid, label, x, y in actors:
        draw_stick_figure(ax, x, y, label, scale=0.82, fontsize=9.2)
        actor_pos[aid] = (x, y)

    uc_pos = {}
    for uid, label, x, y, w, h in use_cases:
        ell = Ellipse((x, y), w, h, facecolor='#FFFFFF', edgecolor='#2F5597', linewidth=1.4, zorder=3)
        ax.add_patch(ell)
        wrapped = "\n".join(textwrap.wrap(label, width=22))
        ax.text(x, y, wrapped, ha='center', va='center', fontsize=8.8, color='#111111', zorder=4)
        uc_pos[uid] = (x, y, w, h)

    # Associations (solid line, no arrow per UML spec)
    for aid, uid in associations:
        ax_x, ax_y = actor_pos[aid]
        ux, uy, uw, uh = uc_pos[uid]
        start_x = ax_x + 0.32 if ux > ax_x else ax_x - 0.32
        end_x = ux - uw / 2 if ux > ax_x else ux + uw / 2
        ax.plot([start_x, end_x], [ax_y, uy], color='#3B5998', linewidth=1.25, zorder=2)

    # Include / Extend relations (dashed arrow)
    if relations:
        for src, dst, stereo in relations:
            sx, sy, sw, sh = uc_pos[src]
            dx, dy, dw, dh = uc_pos[dst]
            # Find edge points approximately
            vx, vy = dx - sx, dy - sy
            dist = (vx**2 + vy**2) ** 0.5 or 1.0
            p1 = (sx + vx * (sw * 0.45) / dist, sy + vy * (sh * 0.48) / dist)
            p2 = (dx - vx * (dw * 0.45) / dist, dy - vy * (dh * 0.48) / dist)
            ax.annotate(
                "", xy=p2, xytext=p1,
                arrowprops=dict(arrowstyle='->', linestyle='--', color='#44546A', lw=1.2, shrinkA=2, shrinkB=2),
                zorder=2
            )
            mx, my = (p1[0] + p2[0]) / 2, (p1[1] + p2[1]) / 2
            ax.text(mx, my + 0.14, stereo, ha='center', va='center', fontsize=8.0, style='italic',
                    color='#333333', bbox=dict(boxstyle='round,pad=0.1', fc='#F8FBFF', ec='none'), zorder=5)

    plt.tight_layout(pad=0.2)
    out_path = os.path.join(OUT_UML, filename)
    plt.savefig(out_path, dpi=300, bbox_inches='tight', facecolor='white')
    plt.close(fig)
    print(f"Saved {out_path}")


def draw_sequence_diagram(filename, actor_label, participants, steps, figsize=(11.5, 7.6)):
    """
    participants: list of (id, label, x) -> placed along top (actor at x_actor)
    steps: list of dicts:
      - {'type': 'msg', 'from': id, 'to': id, 'text': str, 'ret': False/True}
      - {'type': 'alt_start', 'label': str, 'y_pad': ...}
      - {'type': 'alt_else', 'label': str}
      - {'type': 'alt_end'}
    """
    n_msgs = sum(1 for s in steps if s['type'] == 'msg')
    row_h = 0.52
    top_y = max(7.5, 2.2 + n_msgs * row_h + 1.4)
    fig_h = max(6.0, top_y * 0.82)
    fig, ax = plt.subplots(figsize=(figsize[0], fig_h), dpi=300)
    ax.set_xlim(0, 14)
    ax.set_ylim(0, top_y + 0.6)
    ax.axis('off')
    fig.patch.set_facecolor('white')
    ax.set_facecolor('white')

    header_y = top_y - 0.4
    bottom_y = 0.45

    xs = {}
    # Draw participants
    for idx, (pid, label, x) in enumerate(participants):
        xs[pid] = x
        if idx == 0 and actor_label is not None:
            draw_stick_figure(ax, x, header_y, actor_label, scale=0.68, fontsize=8.8)
            life_top = header_y - 0.65
        else:
            bw, bh = 2.48, 0.58
            box = FancyBboxPatch(
                (x - bw / 2, header_y - bh / 2), bw, bh,
                boxstyle="round,pad=0.03,rounding_size=0.06",
                facecolor='#BDD7EE', edgecolor='#2F5597', linewidth=1.4, zorder=4
            )
            ax.add_patch(box)
            wrapped = "\n".join(textwrap.wrap(label, width=26))
            ax.text(x, header_y, wrapped, ha='center', va='center', fontsize=8.0, fontweight='bold', color='#111111', zorder=5)
            life_top = header_y - bh / 2
        # Lifeline
        ax.plot([x, x], [life_top, bottom_y], linestyle='--', color='#595959', linewidth=1.1, zorder=1)

    # Walk steps
    cur_y = header_y - 1.05
    alt_stack = []
    act_spans = {pid: [] for pid, _, _ in participants}

    for st in steps:
        t = st['type']
        if t == 'alt_start':
            alt_stack.append({'top': cur_y + 0.18, 'else_ys': [], 'label': st['label']})
            cur_y -= 0.34
        elif t == 'alt_else':
            if alt_stack:
                alt_stack[-1]['else_ys'].append((cur_y + 0.14, st['label']))
            cur_y -= 0.32
        elif t == 'alt_end':
            if alt_stack:
                blk = alt_stack.pop()
                bot = cur_y + 0.14
                x_left = 0.45
                x_right = 13.55
                rect = patches.Rectangle((x_left, bot), x_right - x_left, blk['top'] - bot,
                                         fill=False, edgecolor='#4472C4', linewidth=1.2, zorder=2)
                ax.add_patch(rect)
                # Pentagon tag
                tag_w = 0.72
                tag_h = 0.28
                tag = patches.Polygon([
                    (x_left, blk['top']),
                    (x_left + tag_w, blk['top']),
                    (x_left + tag_w, blk['top'] - tag_h * 0.65),
                    (x_left + tag_w - 0.12, blk['top'] - tag_h),
                    (x_left, blk['top'] - tag_h)
                ], closed=True, facecolor='#D9E1F2', edgecolor='#4472C4', linewidth=1.0, zorder=3)
                ax.add_patch(tag)
                ax.text(x_left + tag_w / 2 - 0.03, blk['top'] - tag_h / 2, 'alt', ha='center', va='center',
                        fontsize=8.0, fontweight='bold', color='#1F4E79', zorder=4)
                ax.text(x_left + tag_w + 0.12, blk['top'] - 0.15, f"[{blk['label']}]",
                        ha='left', va='center', fontsize=8.0, fontweight='bold', color='#1F4E79',
                        bbox=dict(boxstyle='square,pad=0.05', fc='white', ec='none'), zorder=4)
                for ey, elabel in blk['else_ys']:
                    ax.plot([x_left, x_right], [ey, ey], linestyle='--', color='#4472C4', linewidth=1.0, zorder=2)
                    ax.text(x_left + 0.18, ey - 0.16, f"[{elabel}]", ha='left', va='center', fontsize=8.0,
                            fontweight='bold', color='#595959',
                            bbox=dict(boxstyle='square,pad=0.05', fc='white', ec='none'), zorder=4)
                cur_y -= 0.24
        elif t == 'msg':
            fx = xs[st['from']]
            tx = xs[st['to']]
            is_ret = st.get('ret', False)
            ls = '--' if is_ret else '-'
            color = '#595959' if is_ret else '#1F4E79'
            if fx == tx:
                # Self-call
                loop_w = 0.55
                loop_h = 0.24
                ax.plot([fx + 0.08, fx + loop_w, fx + loop_w], [cur_y, cur_y, cur_y - loop_h], color=color, lw=1.2, zorder=4)
                ax.annotate("", xy=(fx + 0.08, cur_y - loop_h), xytext=(fx + loop_w, cur_y - loop_h),
                            arrowprops=dict(arrowstyle='->', color=color, lw=1.2), zorder=4)
                ax.text(fx + loop_w + 0.08, cur_y - loop_h / 2, st['text'], ha='left', va='center',
                        fontsize=8.0, color='#111111', bbox=dict(boxstyle='square,pad=0.04', fc='white', ec='none'), zorder=5)
                act_spans[st['to']].append((cur_y + 0.05, cur_y - loop_h - 0.08))
                cur_y -= (row_h + 0.08)
            else:
                dx = 0.09 if tx > fx else -0.09
                ax.annotate(
                    "", xy=(tx - dx, cur_y), xytext=(fx + dx, cur_y),
                    arrowprops=dict(arrowstyle='->', linestyle=ls, color=color, lw=1.25),
                    zorder=4
                )
                mx = (fx + tx) / 2
                ax.text(mx, cur_y + 0.11, st['text'], ha='center', va='bottom', fontsize=8.1,
                        color='#111111', bbox=dict(boxstyle='square,pad=0.04', fc='white', ec='none'), zorder=5)
                act_spans[st['to']].append((cur_y + 0.08, cur_y - 0.22))
                act_spans[st['from']].append((cur_y + 0.08, cur_y - 0.16))
                cur_y -= row_h

    # Draw merged activation bars on lifelines
    for pid, spans in act_spans.items():
        if not spans:
            continue
        # Merge overlapping spans
        sorted_s = sorted(spans, key=lambda s: -s[0])
        merged = []
        for s_top, s_bot in sorted_s:
            if not merged or s_top < merged[-1][1] - 0.35:
                merged.append([s_top, s_bot])
            else:
                merged[-1][1] = min(merged[-1][1], s_bot)
        px = xs[pid]
        for s_top, s_bot in merged:
            bar = patches.Rectangle((px - 0.08, s_bot), 0.16, s_top - s_bot,
                                    facecolor='#D9E1F2', edgecolor='#2F5597', linewidth=1.0, zorder=3)
            ax.add_patch(bar)

    plt.tight_layout(pad=0.2)
    out_path = os.path.join(OUT_UML, filename)
    plt.savefig(out_path, dpi=300, bbox_inches='tight', facecolor='white')
    plt.close(fig)
    print(f"Saved {out_path}")


def draw_admin_mockup(filename, page_title, active_menu, sidebar_items, add_btn_label,
                      columns, rows, filters=None, user_label="admin (Quản trị viên)",
                      role_title="BẢNG QUẢN TRỊ QLHS", extra_toolbar=None):
    """Vẽ bản thiết kế giao diện minh họa theo phong cách Hình 2.3 Mau-CNPM.pdf."""
    fig, ax = plt.subplots(figsize=(11.5, 6.4), dpi=300)
    ax.set_xlim(0, 12)
    ax.set_ylim(0, 7.2)
    ax.axis('off')
    fig.patch.set_facecolor('white')
    ax.set_facecolor('white')

    # Outer frame
    ax.add_patch(patches.Rectangle((0.15, 0.2), 11.7, 6.8, facecolor='#F8FAFC', edgecolor='#64748B', linewidth=1.5, zorder=1))

    # Topbar
    ax.add_patch(patches.Rectangle((0.15, 6.25), 11.7, 0.75, facecolor='#FFFFFF', edgecolor='#CBD5E1', linewidth=1.2, zorder=2))
    ax.text(0.4, 6.62, role_title, ha='left', va='center', fontsize=10.0, fontweight='bold', color='#1D4ED8', zorder=3)
    # User box top right
    ax.add_patch(FancyBboxPatch((8.7, 6.38), 2.95, 0.48, boxstyle="round,pad=0.02,rounding_size=0.08",
                                facecolor='#EFF6FF', edgecolor='#93C5FD', linewidth=1.0, zorder=3))
    ax.text(10.18, 6.62, user_label, ha='center', va='center', fontsize=8.5, fontweight='bold', color='#1E3A8A', zorder=4)

    # Sidebar
    ax.add_patch(patches.Rectangle((0.15, 0.2), 2.55, 6.05, facecolor='#1E293B', edgecolor='#334155', linewidth=1.0, zorder=2))
    sy = 5.9
    for item in sidebar_items:
        is_active = (item == active_menu)
        if is_active:
            ax.add_patch(FancyBboxPatch((0.28, sy - 0.20), 2.28, 0.40, boxstyle="round,pad=0.02,rounding_size=0.06",
                                        facecolor='#2563EB', edgecolor='none', zorder=3))
        ax.text(0.42, sy, item, ha='left', va='center', fontsize=8.3,
                fontweight='bold' if is_active else 'normal',
                color='#FFFFFF' if is_active else '#CBD5E1', zorder=4)
        sy -= 0.47

    # Main content card
    cx, cy, cw, ch = 2.9, 0.38, 8.75, 5.65
    ax.add_patch(FancyBboxPatch((cx, cy), cw, ch, boxstyle="round,pad=0.02,rounding_size=0.08",
                                facecolor='#FFFFFF', edgecolor='#CBD5E1', linewidth=1.2, zorder=2))

    # Page Title
    ax.text(cx + 0.25, cy + ch - 0.35, page_title, ha='left', va='center', fontsize=11.0, fontweight='bold', color='#1E40AF', zorder=3)

    # Action button(s)
    cur_top = cy + ch - 0.72
    if add_btn_label:
        btn_w = max(1.85, len(add_btn_label) * 0.105 + 0.4)
        ax.add_patch(FancyBboxPatch((cx + 0.25, cur_top - 0.22), btn_w, 0.38,
                                    boxstyle="round,pad=0.02,rounding_size=0.06",
                                    facecolor='#16A34A', edgecolor='none', zorder=3))
        ax.text(cx + 0.25 + btn_w / 2, cur_top - 0.03, f"+ {add_btn_label}", ha='center', va='center',
                fontsize=8.6, fontweight='bold', color='#FFFFFF', zorder=4)
    if extra_toolbar:
        tx = cx + 2.4
        for lbl, col in extra_toolbar:
            bw = max(1.3, len(lbl) * 0.095 + 0.3)
            ax.add_patch(FancyBboxPatch((tx, cur_top - 0.22), bw, 0.38,
                                        boxstyle="round,pad=0.02,rounding_size=0.06",
                                        facecolor=col, edgecolor='none', zorder=3))
            ax.text(tx + bw / 2, cur_top - 0.03, lbl, ha='center', va='center',
                    fontsize=8.0, fontweight='bold', color='#FFFFFF', zorder=4)
            tx += bw + 0.15

    # Filters row
    if filters:
        cur_top -= 0.54
        fx = cx + 0.25
        fw = (cw - 0.5 - 0.15 * (len(filters) - 1)) / len(filters)
        for f in filters:
            ax.add_patch(FancyBboxPatch((fx, cur_top - 0.18), fw, 0.34,
                                        boxstyle="round,pad=0.01,rounding_size=0.04",
                                        facecolor='#F1F5F9', edgecolor='#94A3B8', linewidth=0.9, zorder=3))
            ax.text(fx + 0.1, cur_top - 0.01, f, ha='left', va='center', fontsize=8.0, color='#475569', zorder=4)
            fx += fw + 0.15
        table_top = cur_top - 0.35
    else:
        table_top = cur_top - 0.42

    # Table
    tx0 = cx + 0.25
    tw = cw - 0.5
    total_ratio = sum(w for _, w in columns)
    col_widths = [tw * (w / total_ratio) for _, w in columns]
    hdr_h = 0.42
    row_h = 0.50

    # Header row
    x_pos = tx0
    for (cname, _), cwid in zip(columns, col_widths):
        ax.add_patch(patches.Rectangle((x_pos, table_top - hdr_h), cwid, hdr_h,
                                       facecolor='#E2E8F0', edgecolor='#94A3B8', linewidth=0.9, zorder=3))
        ax.text(x_pos + cwid / 2, table_top - hdr_h / 2, cname, ha='center', va='center',
                fontsize=8.2, fontweight='bold', color='#0F172A', zorder=4)
        x_pos += cwid

    # Data rows
    ry = table_top - hdr_h
    for r_idx, rdata in enumerate(rows):
        ry -= row_h
        if ry < cy + 0.15:
            break
        x_pos = tx0
        for c_idx, (val, cwid) in enumerate(zip(rdata, col_widths)):
            ax.add_patch(patches.Rectangle((x_pos, ry), cwid, row_h,
                                           facecolor='#FFFFFF' if r_idx % 2 == 0 else '#F8FAFC',
                                           edgecolor='#CBD5E1', linewidth=0.8, zorder=3))
            if val == '__ACTIONS__':
                # Draw Edit (amber) and Delete (red) icon buttons
                bx = x_pos + cwid / 2 - 0.34
                ax.add_patch(FancyBboxPatch((bx, ry + 0.11), 0.28, 0.28, boxstyle="round,pad=0.01,rounding_size=0.04",
                                            facecolor='#F59E0B', edgecolor='none', zorder=4))
                ax.text(bx + 0.14, ry + 0.25, "Sửa", ha='center', va='center', fontsize=6.8, fontweight='bold', color='white', zorder=5)
                ax.add_patch(FancyBboxPatch((bx + 0.36, ry + 0.11), 0.28, 0.28, boxstyle="round,pad=0.01,rounding_size=0.04",
                                            facecolor='#EF4444', edgecolor='none', zorder=4))
                ax.text(bx + 0.50, ry + 0.25, "Xóa", ha='center', va='center', fontsize=6.8, fontweight='bold', color='white', zorder=5)
            elif val == '__ACTIONS_GV__':
                bx = x_pos + cwid / 2 - 0.52
                for lbl, col, off in [("MK", "#6366F1", 0), ("Sửa", "#F59E0B", 0.36), ("Xóa", "#EF4444", 0.72)]:
                    ax.add_patch(FancyBboxPatch((bx + off, ry + 0.11), 0.31, 0.28, boxstyle="round,pad=0.01,rounding_size=0.04",
                                                facecolor=col, edgecolor='none', zorder=4))
                    ax.text(bx + off + 0.155, ry + 0.25, lbl, ha='center', va='center', fontsize=6.6, fontweight='bold', color='white', zorder=5)
            elif val == '__ATTEND_BTNS__':
                bx = x_pos + cwid / 2 - 0.65
                for lbl, col, off in [("Có mặt", "#16A34A", 0), ("Có phép", "#F59E0B", 0.45), ("K.Phép", "#EF4444", 0.90)]:
                    ax.add_patch(FancyBboxPatch((bx + off, ry + 0.11), 0.41, 0.28, boxstyle="round,pad=0.01,rounding_size=0.04",
                                                facecolor=col, edgecolor='none', zorder=4))
                    ax.text(bx + off + 0.205, ry + 0.25, lbl, ha='center', va='center', fontsize=6.2, fontweight='bold', color='white', zorder=5)
            else:
                ax.text(x_pos + cwid / 2, ry + row_h / 2, val, ha='center', va='center',
                        fontsize=7.9, color='#334155', zorder=4)
            x_pos += cwid

    ax.text(cx + cw - 0.15, cy + 0.08, "(Bản thiết kế giao diện minh họa)", ha='right', va='bottom',
            fontsize=7.3, style='italic', color='#64748B', zorder=5)

    plt.tight_layout(pad=0.15)
    out_path = os.path.join(OUT_MOCK, filename)
    plt.savefig(out_path, dpi=300, bbox_inches='tight', facecolor='white')
    plt.close(fig)
    print(f"Saved {out_path}")


def draw_login_mockup():
    fig, ax = plt.subplots(figsize=(8.5, 5.2), dpi=300)
    ax.set_xlim(0, 10)
    ax.set_ylim(0, 6.2)
    ax.axis('off')
    fig.patch.set_facecolor('white')

    ax.add_patch(patches.Rectangle((0.3, 0.25), 9.4, 5.7, facecolor='#F1F5F9', edgecolor='#64748B', linewidth=1.4, zorder=1))
    card = FancyBboxPatch((2.6, 0.75), 4.8, 4.7, boxstyle="round,pad=0.03,rounding_size=0.14",
                          facecolor='#FFFFFF', edgecolor='#CBD5E1', linewidth=1.4, zorder=2)
    ax.add_patch(card)
    ax.text(5.0, 4.95, "ĐĂNG NHẬP QLHS", ha='center', va='center', fontsize=13, fontweight='bold', color='#1D4ED8', zorder=3)
    ax.text(5.0, 4.55, "Hệ thống Quản lý Học sinh Tiểu học", ha='center', va='center', fontsize=9, color='#64748B', zorder=3)

    # Fields
    for lbl, ph, yy in [("Tên đăng nhập", "Nhập tên đăng nhập...", 3.75), ("Mật khẩu", "Nhập mật khẩu...", 2.75)]:
        ax.text(3.05, yy + 0.34, lbl, ha='left', va='center', fontsize=9, fontweight='bold', color='#1E293B', zorder=3)
        ax.add_patch(FancyBboxPatch((3.05, yy - 0.12), 3.9, 0.38, boxstyle="round,pad=0.01,rounding_size=0.05",
                                    facecolor='#F8FAFC', edgecolor='#94A3B8', linewidth=1.0, zorder=3))
        ax.text(3.2, yy + 0.07, ph, ha='left', va='center', fontsize=8.3, color='#94A3B8', zorder=4)

    # Checkbox
    ax.add_patch(patches.Rectangle((3.05, 2.08), 0.20, 0.20, facecolor='#FFFFFF', edgecolor='#64748B', linewidth=1.0, zorder=3))
    ax.text(3.35, 2.18, "Ghi nhớ đăng nhập", ha='left', va='center', fontsize=8.5, color='#334155', zorder=3)

    # Login button
    ax.add_patch(FancyBboxPatch((3.05, 1.32), 3.9, 0.48, boxstyle="round,pad=0.02,rounding_size=0.08",
                                facecolor='#2563EB', edgecolor='none', zorder=3))
    ax.text(5.0, 1.56, "ĐĂNG NHẬP", ha='center', va='center', fontsize=10, fontweight='bold', color='#FFFFFF', zorder=4)

    ax.text(7.2, 0.88, "(Bản thiết kế giao diện minh họa)", ha='right', va='bottom', fontsize=7.3, style='italic', color='#64748B', zorder=5)
    plt.tight_layout(pad=0.15)
    out_path = os.path.join(OUT_MOCK, "mock_s1_login.png")
    plt.savefig(out_path, dpi=300, bbox_inches='tight', facecolor='white')
    plt.close(fig)
    print(f"Saved {out_path}")


def draw_tkb_mockup():
    fig, ax = plt.subplots(figsize=(11.5, 6.6), dpi=300)
    ax.set_xlim(0, 12)
    ax.set_ylim(0, 7.4)
    ax.axis('off')
    fig.patch.set_facecolor('white')

    ax.add_patch(patches.Rectangle((0.15, 0.2), 11.7, 7.0, facecolor='#F8FAFC', edgecolor='#64748B', linewidth=1.5, zorder=1))
    ax.add_patch(patches.Rectangle((0.15, 6.45), 11.7, 0.75, facecolor='#FFFFFF', edgecolor='#CBD5E1', linewidth=1.2, zorder=2))
    ax.text(0.4, 6.82, "QUẢN LÝ TIỂU HỌC | Hệ thống Quản trị Nhà trường", ha='left', va='center', fontsize=9.8, fontweight='bold', color='#1D4ED8', zorder=3)
    ax.add_patch(FancyBboxPatch((8.8, 6.58), 2.85, 0.48, boxstyle="round,pad=0.02,rounding_size=0.08", facecolor='#EFF6FF', edgecolor='#93C5FD', zorder=3))
    ax.text(10.22, 6.82, "admin (Quản trị viên)", ha='center', va='center', fontsize=8.4, fontweight='bold', color='#1E3A8A', zorder=4)

    # Sidebar
    ax.add_patch(patches.Rectangle((0.15, 0.2), 2.45, 6.25, facecolor='#1E293B', edgecolor='#334155', zorder=2))
    menu = ["Dashboard Tổng Quan", "Phân Công Giảng Dạy", "Lập TKB (OR-Tools)", "Quản Lý Chuyên Cần", "Hồ Sơ Học Sinh", "Lớp Học & Phân Lớp", "Giáo Viên & Phân Công", "Năm Học & Học Kỳ", "Phân Quyền & Tài Khoản"]
    sy = 6.08
    for m in menu:
        act = (m == "Lập TKB (OR-Tools)")
        if act:
            ax.add_patch(FancyBboxPatch((0.25, sy - 0.19), 2.25, 0.38, boxstyle="round,pad=0.02,rounding_size=0.06", facecolor='#2563EB', edgecolor='none', zorder=3))
        ax.text(0.38, sy, m, ha='left', va='center', fontsize=8.0, fontweight='bold' if act else 'normal', color='white' if act else '#CBD5E1', zorder=4)
        sy -= 0.46

    # Content
    cx, cy, cw, ch = 2.78, 0.36, 8.9, 5.9
    ax.add_patch(FancyBboxPatch((cx, cy), cw, ch, boxstyle="round,pad=0.02,rounding_size=0.08", facecolor='#FFFFFF', edgecolor='#CBD5E1', linewidth=1.2, zorder=2))
    ax.text(cx + 0.22, cy + ch - 0.32, "LẬP & ĐIỀU CHỈNH THỜI KHÓA BIỂU (CP-SAT)", ha='left', va='center', fontsize=10.5, fontweight='bold', color='#1E40AF', zorder=3)

    # Toolbar buttons
    btns = [("Tạo Bản TKB", "#2563EB"), ("Cấu hình", "#0284C7"), ("Kiểm tra", "#0EA5E9"), ("Chốt đầu vào", "#475569"),
            ("Xếp TKB tự động", "#16A34A"), ("Gửi GV XN", "#0891B2"), ("Duyệt", "#D97706"), ("Công bố", "#DC2626")]
    bx = cx + 0.22
    by = cy + ch - 0.84
    for lbl, col in btns:
        bw = max(0.85, len(lbl) * 0.068 + 0.2)
        ax.add_patch(FancyBboxPatch((bx, by), bw, 0.33, boxstyle="round,pad=0.01,rounding_size=0.05", facecolor=col, edgecolor='none', zorder=3))
        ax.text(bx + bw / 2, by + 0.165, lbl, ha='center', va='center', fontsize=6.9, fontweight='bold', color='white', zorder=4)
        bx += bw + 0.08

    # Filter bar
    fy = by - 0.44
    for lbl, fx, fw in [("Bản TKB: Phiên bản #1 [LICH_NHAP]", cx + 0.22, 3.2), ("Chế độ: Theo Lớp", cx + 3.52, 2.1), ("Lớp: 1A", cx + 5.72, 1.5), ("Giải lại phần còn lại", cx + 7.32, 1.38)]:
        ax.add_patch(FancyBboxPatch((fx, fy), fw, 0.32, boxstyle="round,pad=0.01,rounding_size=0.04", facecolor='#F1F5F9', edgecolor='#94A3B8', zorder=3))
        ax.text(fx + fw / 2, fy + 0.16, lbl, ha='center', va='center', fontsize=7.3, color='#334155', zorder=4)

    # Grid table (Buổi, Tiết, Thứ 2..6)
    cols = [("Buổi", 0.7), ("Tiết", 0.55), ("Thứ 2", 1.44), ("Thứ 3", 1.44), ("Thứ 4", 1.44), ("Thứ 5", 1.44), ("Thứ 6", 1.44)]
    tx0 = cx + 0.22
    table_top = fy - 0.16
    hdr_h = 0.36
    row_h = 0.46
    x_pos = tx0
    for cname, cwid in cols:
        ax.add_patch(patches.Rectangle((x_pos, table_top - hdr_h), cwid, hdr_h, facecolor='#DBEAFE', edgecolor='#64748B', linewidth=0.8, zorder=3))
        ax.text(x_pos + cwid / 2, table_top - hdr_h / 2, cname, ha='center', va='center', fontsize=8.0, fontweight='bold', color='#1E3A8A', zorder=4)
        x_pos += cwid

    grid_rows = [
        ("Sáng", "Tiết 1", "Chào cờ\n[Khóa]", "Toán\n(GV A)", "Tiếng Việt\n(GV A)", "Toán\n(GV A)", "Tiếng Việt\n(GV A)"),
        ("Sáng", "Tiết 2", "Tiếng Việt\n(GV A)", "Tiếng Việt\n(GV A)", "Toán\n(GV A)", "Tiếng Anh\n(GV C)", "Toán\n(GV A)"),
        ("Sáng", "Tiết 3", "Toán\n(GV A)", "Đạo đức\n(GV A)", "Thể dục\n(GV B)", "Tiếng Việt\n(GV A)", "Âm nhạc\n(GV D)"),
        ("Sáng", "Tiết 4", "TNXH\n(GV A)", "Tin học\n(GV E)", "Mỹ thuật\n(GV F)", "TNXH\n(GV A)", "Thể dục\n(GV B)"),
        ("Chiều", "Tiết 1", "Tiếng Việt\n(GV A)", "Toán\n(GV A)", "Tiếng Anh\n(GV C)", "HĐTN\n(GV A)", "Đọc sách\n(GV A)"),
        ("Chiều", "Tiết 2", "Tự học\n(GV A)", "Rèn chữ\n(GV A)", "Toán\n(GV A)", "Tiếng Việt\n(GV A)", "Toán\n(GV A)"),
        ("Chiều", "Tiết 3", "...", "...", "...", "...", "Sinh hoạt lớp\n[Khóa]"),
    ]
    ry = table_top - hdr_h
    for r_idx, rdata in enumerate(grid_rows):
        ry -= row_h
        x_pos = tx0
        for c_idx, (val, (_, cwid)) in enumerate(zip(rdata, cols)):
            bg = '#FFFFFF'
            if "[Khóa]" in val:
                bg = '#FEF3C7'
            elif c_idx < 2:
                bg = '#F1F5F9'
            ax.add_patch(patches.Rectangle((x_pos, ry), cwid, row_h, facecolor=bg, edgecolor='#CBD5E1', linewidth=0.7, zorder=3))
            ax.text(x_pos + cwid / 2, ry + row_h / 2, val, ha='center', va='center', fontsize=6.7, color='#1E293B', zorder=4)
            x_pos += cwid

    ax.text(cx + cw - 0.15, cy + 0.06, "(Bản thiết kế giao diện minh họa)", ha='right', va='bottom', fontsize=7.2, style='italic', color='#64748B', zorder=5)
    plt.tight_layout(pad=0.15)
    out_path = os.path.join(OUT_MOCK, "mock_s3_tkb.png")
    plt.savefig(out_path, dpi=300, bbox_inches='tight', facecolor='white')
    plt.close(fig)
    print(f"Saved {out_path}")


def main():
    # ==========================================================
    # 1. BIỂU ĐỒ CA SỬ DỤNG (SPRINT 1 - 4)
    # ==========================================================
    draw_use_case_diagram(
        "uc_s1_auth.png",
        "HỆ THỐNG QLHS - ĐĂNG NHẬP & PHÂN QUYỀN",
        actors=[
            ("admin", "Quản trị viên", 1.3, 5.8),
            ("gv", "Giáo viên", 1.3, 3.8),
            ("ph", "Phụ huynh", 1.3, 1.8),
        ],
        use_cases=[
            ("login", "Đăng nhập hệ thống", 5.2, 5.8, 3.2, 0.9),
            ("logout", "Đăng xuất", 5.2, 4.4, 2.8, 0.8),
            ("qltk", "Quản lý tài khoản và phân quyền", 5.2, 2.8, 3.6, 0.95),
            ("addtk", "Thêm, sửa, khóa, xóa tài khoản", 7.8, 1.4, 3.0, 0.9),
        ],
        associations=[
            ("admin", "login"), ("admin", "logout"), ("admin", "qltk"),
            ("gv", "login"), ("gv", "logout"),
            ("ph", "login"), ("ph", "logout"),
        ],
        relations=[
            ("qltk", "addtk", "«include»"),
        ]
    )

    draw_use_case_diagram(
        "uc_s1_namhoc.png",
        "QUẢN LÝ NĂM HỌC VÀ KHỞI TẠO HỌC KỲ",
        actors=[("admin", "Quản trị viên", 1.3, 4.0)],
        use_cases=[
            ("ds", "Xem danh sách năm học", 5.2, 6.0, 3.3, 0.85),
            ("them", "Thêm mới năm học", 5.2, 4.7, 3.3, 0.85),
            ("sua", "Chỉnh sửa năm học", 5.2, 3.4, 3.3, 0.85),
            ("xoa", "Xóa năm học", 5.2, 2.1, 3.3, 0.85),
            ("auto", "Tự động tạo học kỳ và 35 khung tiết", 7.7, 5.3, 3.1, 0.95),
        ],
        associations=[("admin", "ds"), ("admin", "them"), ("admin", "sua"), ("admin", "xoa")],
        relations=[("them", "auto", "«include»")]
    )

    draw_use_case_diagram(
        "uc_s2_lophoc.png",
        "QUẢN LÝ LỚP HỌC VÀ CHỦ NHIỆM",
        actors=[("admin", "Quản trị viên", 1.3, 4.0)],
        use_cases=[
            ("ds", "Xem và lọc danh sách lớp học", 5.6, 6.0, 3.6, 0.85),
            ("them", "Thêm lớp học mới", 5.6, 4.6, 3.4, 0.85),
            ("sua", "Sửa thông tin lớp và phân công GVCN", 5.6, 3.2, 3.9, 0.9),
            ("xoa", "Xóa lớp học (kiểm tra ràng buộc)", 5.6, 1.8, 3.7, 0.85),
        ],
        associations=[("admin", "ds"), ("admin", "them"), ("admin", "sua"), ("admin", "xoa")]
    )

    draw_use_case_diagram(
        "uc_s2_hocsinh.png",
        "QUẢN LÝ HỒ SƠ HỌC SINH",
        actors=[("admin", "Quản trị viên", 1.3, 4.0)],
        use_cases=[
            ("ds", "Tìm kiếm và lọc danh sách học sinh", 5.6, 6.0, 3.8, 0.85),
            ("them", "Thêm học sinh mới và phân lớp", 5.6, 4.6, 3.7, 0.85),
            ("sua", "Cập nhật hồ sơ và chuyển lớp", 5.6, 3.2, 3.7, 0.85),
            ("xoa", "Xóa mềm hồ sơ học sinh", 5.6, 1.8, 3.4, 0.85),
        ],
        associations=[("admin", "ds"), ("admin", "them"), ("admin", "sua"), ("admin", "xoa")]
    )

    draw_use_case_diagram(
        "uc_s2_giaovien.png",
        "QUẢN LÝ HỒ SƠ GIÁO VIÊN",
        actors=[("admin", "Quản trị viên", 1.3, 4.0)],
        use_cases=[
            ("ds", "Tìm kiếm danh sách giáo viên", 5.2, 6.1, 3.4, 0.8),
            ("them", "Thêm giáo viên mới", 5.2, 4.9, 3.1, 0.8),
            ("sua", "Cập nhật hồ sơ và chuyên môn", 5.2, 3.7, 3.5, 0.8),
            ("reset", "Đặt lại mật khẩu về mặc định", 5.2, 2.5, 3.5, 0.8),
            ("xoa", "Xóa giáo viên và tài khoản liên kết", 5.2, 1.3, 3.6, 0.8),
            ("tk", "Cấp tài khoản đăng nhập mặc định", 7.8, 5.5, 3.0, 0.9),
        ],
        associations=[("admin", "ds"), ("admin", "them"), ("admin", "sua"), ("admin", "reset"), ("admin", "xoa")],
        relations=[("them", "tk", "«include»")]
    )

    draw_use_case_diagram(
        "uc_s3_tkb.png",
        "QUẢN LÝ THỜI KHÓA BIỂU",
        actors=[
            ("admin", "Quản trị viên", 1.25, 5.6),
            ("gv", "Giáo viên", 1.25, 2.3),
            ("ph", "Phụ huynh", 10.75, 2.3),
        ],
        use_cases=[
            ("pc", "Quản lý phân công giảng dạy", 5.6, 6.45, 3.5, 0.72),
            ("chot", "Cấu hình đợt và chốt đầu vào", 5.6, 5.45, 3.5, 0.72),
            ("xep", "Xếp thời khóa biểu tự động CP-SAT", 5.6, 4.45, 3.7, 0.72),
            ("sua", "Tinh chỉnh nháp và gửi GV xác nhận", 5.6, 3.45, 3.7, 0.72),
            ("cb", "Duyệt và công bố thời khóa biểu", 5.6, 2.45, 3.5, 0.72),
            ("gv_xn", "Xem và phản hồi bản TKB nháp", 4.2, 1.3, 2.8, 0.72),
            ("xem", "Tra cứu thời khóa biểu chính thức", 7.8, 1.3, 2.9, 0.72),
        ],
        associations=[
            ("admin", "pc"), ("admin", "chot"), ("admin", "xep"), ("admin", "sua"), ("admin", "cb"),
            ("gv", "gv_xn"), ("gv", "xem"),
            ("ph", "xem"),
        ]
    )

    draw_use_case_diagram(
        "uc_s4_chuyencan.png",
        "QUẢN LÝ CHUYÊN CẦN",
        actors=[
            ("gv", "Giáo viên", 1.25, 5.6),
            ("admin", "Quản trị viên", 1.25, 2.2),
            ("ph", "Phụ huynh", 10.75, 2.2),
        ],
        use_cases=[
            ("dd", "Điểm danh đầu buổi và cả lớp (GVCN)", 5.6, 6.2, 3.9, 0.78),
            ("huy", "Hủy bản ghi điểm danh (GVCN)", 5.6, 5.0, 3.5, 0.75),
            ("tkl", "Xem thống kê chuyên cần lớp", 5.6, 3.8, 3.5, 0.75),
            ("gs", "Giám sát chuyên cần và xuất CSV", 5.4, 2.4, 3.7, 0.78),
            ("xem_ph", "Xem lịch sử chuyên cần của con", 7.2, 1.2, 3.1, 0.75),
            ("xin_nghi", "Gửi đơn xin nghỉ học", 4.4, 1.2, 2.6, 0.75),
        ],
        associations=[
            ("gv", "dd"), ("gv", "huy"), ("gv", "tkl"),
            ("admin", "gs"),
            ("ph", "xem_ph"), ("ph", "xin_nghi"),
        ]
    )

    # ==========================================================
    # 2. BIỂU ĐỒ TUẦN TỰ (SPRINT 1 - 4)
    # ==========================================================
    draw_sequence_diagram(
        "seq_s1_login.png",
        "Người dùng",
        [("u", "Người dùng", 1.3), ("ui", ":Giao diện Login", 4.5), ("ctrl", ":AccountController", 8.2), ("db", ":QlhsContext / CSDL", 12.1)],
        [
            {'type': 'msg', 'from': 'u', 'to': 'ui', 'text': '1. Nhập TenDangNhap, MatKhau và nhấn Đăng nhập'},
            {'type': 'msg', 'from': 'ui', 'to': 'ctrl', 'text': '2. POST /Account/Login(model)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '3. Truy vấn TaiKhoan theo TenDangNhap & MatKhauHash'},
            {'type': 'msg', 'from': 'db', 'to': 'ctrl', 'text': '4. Trả về bản ghi TaiKhoan (hoặc null)', 'ret': True},
            {'type': 'alt_start', 'label': 'Tài khoản không tồn tại hoặc bị khóa'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '5a. Trả về ModelState error (sai thông tin / bị khóa)', 'ret': True},
            {'type': 'msg', 'from': 'ui', 'to': 'u', 'text': '6a. Hiển thị thông báo lỗi trên form đăng nhập', 'ret': True},
            {'type': 'alt_else', 'label': 'Tài khoản hợp lệ và đang hoạt động'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '5b. Truy vấn họ tên GiaoVien hoặc PhuHuynh theo TaiKhoanId'},
            {'type': 'msg', 'from': 'db', 'to': 'ctrl', 'text': '6b. Trả về FullName đưa vào Claims', 'ret': True},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ctrl', 'text': '7. HttpContext.SignInAsync (Cookie 8 giờ)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '8. Redirect theo vai_tro (Admin / GiaoVien / PhuHuynh)', 'ret': True},
            {'type': 'alt_end'}
        ]
    )

    draw_sequence_diagram(
        "seq_s1_namhoc.png",
        "Quản trị viên",
        [("adm", "Quản trị viên", 1.3), ("ui", ":Giao diện Năm học", 4.5), ("ctrl", ":NamHocController", 8.3), ("db", ":QlhsContext / CSDL", 12.1)],
        [
            {'type': 'msg', 'from': 'adm', 'to': 'ui', 'text': '1. Nhập TenNamHoc, HocKyHienTai, DangMoKhoa'},
            {'type': 'msg', 'from': 'ui', 'to': 'ctrl', 'text': '2. POST /Admin/NamHoc/Create(...)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '3. Kiểm tra trùng cặp (TenNamHoc, HocKyHienTai)'},
            {'type': 'msg', 'from': 'db', 'to': 'ctrl', 'text': '4. Kết quả kiểm tra tồn tại', 'ret': True},
            {'type': 'alt_start', 'label': 'Dữ liệu rỗng hoặc đã tồn tại'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '5a. JSON { success: false, message }', 'ret': True},
            {'type': 'alt_else', 'label': 'Hợp lệ'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '5b. BeginTransaction & Lưu bản ghi NamHoc'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '6. EnsureHocKyAndKhungTietAsync (tạo HocKy + 35 KhungTietHoc)'},
            {'type': 'msg', 'from': 'db', 'to': 'ctrl', 'text': '7. CommitTransaction thành công', 'ret': True},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '8. JSON { success: true } và tải lại danh sách', 'ret': True},
            {'type': 'alt_end'}
        ]
    )

    draw_sequence_diagram(
        "seq_s2_giaovien.png",
        "Quản trị viên",
        [("adm", "Quản trị viên", 1.3), ("ui", ":Giao diện Giáo viên", 4.5), ("ctrl", ":GiaoVienController", 8.3), ("db", ":QlhsContext / CSDL", 12.1)],
        [
            {'type': 'msg', 'from': 'adm', 'to': 'ui', 'text': '1. Nhập hồ sơ GV, tên đăng nhập, chọn các môn chuyên môn'},
            {'type': 'msg', 'from': 'ui', 'to': 'ctrl', 'text': '2. POST /Admin/GiaoVien/Create(GiaoVienViewModel)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '3. Kiểm tra trùng TenDangNhap và CCCD'},
            {'type': 'msg', 'from': 'db', 'to': 'ctrl', 'text': '4. Trả về kết quả kiểm tra trùng', 'ret': True},
            {'type': 'alt_start', 'label': 'Thiếu trường bắt buộc hoặc bị trùng'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '5a. JSON { success: false, message }', 'ret': True},
            {'type': 'alt_else', 'label': 'Hợp lệ'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '5b. BeginTransaction & Thêm TaiKhoan (vai_tro=giao_vien, MK=123456)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '6. Thêm GiaoVien liên kết TaiKhoanId & lưu GiaoVienMonHoc'},
            {'type': 'msg', 'from': 'db', 'to': 'ctrl', 'text': '7. CommitTransaction thành công', 'ret': True},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '8. JSON { success: true } cập nhật bảng giáo viên', 'ret': True},
            {'type': 'alt_end'}
        ]
    )

    draw_sequence_diagram(
        "seq_s3_solve_tkb.png",
        "Quản trị viên",
        [("adm", "Quản trị viên", 1.0), ("ctrl", ":ThoiKhoaBieuController", 3.9), ("svc", ":TimetableSolverService", 7.1), ("sat", ":CpSolver (OR-Tools)", 10.3), ("db", ":QlhsContext / CSDL", 12.9)],
        [
            {'type': 'msg', 'from': 'adm', 'to': 'ctrl', 'text': '1. Yêu cầu Chốt đầu vào (ChotDauVao)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'svc', 'text': '2. ChotDauVaoAsync(banTkbId, userId, config)'},
            {'type': 'msg', 'from': 'svc', 'to': 'svc', 'text': '3. ValidatePreConditionsAsync (kiểm tra tải, phân công, khung tiết)'},
            {'type': 'msg', 'from': 'svc', 'to': 'db', 'text': '4. Lưu DauVaoDaChotJson, TrangThai = DA_XAC_NHAN'},
            {'type': 'msg', 'from': 'adm', 'to': 'ctrl', 'text': '5. Nhấn Xếp TKB tự động (AutoSchedule)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'svc', 'text': '6. SolveBanTkbAsync(banTkbId, 30s)'},
            {'type': 'msg', 'from': 'svc', 'to': 'db', 'text': '7. Đọc Snapshot & đặt TrangThai = DANG_XEP'},
            {'type': 'msg', 'from': 'svc', 'to': 'sat', 'text': '8. Tạo CpModel (10 ràng buộc cứng + hàm phạt mềm) & Solve()'},
            {'type': 'msg', 'from': 'sat', 'to': 'svc', 'text': '9. Trả về CpSolverStatus & nghiệm (nếu có)', 'ret': True},
            {'type': 'alt_start', 'label': 'Optimal hoặc Feasible'},
            {'type': 'msg', 'from': 'svc', 'to': 'db', 'text': '10a. Lưu chi tiết tiết học + Chào cờ/SHL, TrangThai = LICH_NHAP'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'adm', 'text': '11a. Trả về thông báo thành công & PenaltyScore', 'ret': True},
            {'type': 'alt_else', 'label': 'Infeasible (vô nghiệm) hoặc hết thời gian'},
            {'type': 'msg', 'from': 'svc', 'to': 'db', 'text': '10b. Ghi BaoCaoXepLich, TrangThai = XEP_THAT_BAI'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'adm', 'text': '11b. Trả về lý do thất bại để điều chỉnh đầu vào', 'ret': True},
            {'type': 'alt_end'}
        ]
    )

    draw_sequence_diagram(
        "seq_s3_confirm_publish_tkb.png",
        "Quản trị viên",
        [("adm", "Quản trị viên", 1.1), ("gv", ":GiaoVien TKB", 4.0), ("ctrl", ":ThoiKhoaBieuController", 7.3), ("svc", ":TimetableSolverService", 10.4), ("db", ":QlhsContext / CSDL", 13.0)],
        [
            {'type': 'msg', 'from': 'adm', 'to': 'ctrl', 'text': '1. Tinh chỉnh kéo thả tiết (UpdateDraftSlot)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'svc', 'text': '2. Kiểm tra khóa T2T1/T6 cuối & xung đột GV 2 chiều'},
            {'type': 'msg', 'from': 'svc', 'to': 'db', 'text': '3. Cập nhật KhungTietId trong thoi_khoa_bieu'},
            {'type': 'msg', 'from': 'adm', 'to': 'ctrl', 'text': '4. Gửi bản nháp cho giáo viên (GuiGvXacNhan)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '5. Tạo BanTkbXacNhanGv, TrangThai = CHO_GV_XAC_NHAN'},
            {'type': 'msg', 'from': 'gv', 'to': 'db', 'text': '6. GV phản hồi (DA_XAC_NHAN hoặc CAN_DIEU_CHINH)'},
            {'type': 'msg', 'from': 'adm', 'to': 'ctrl', 'text': '7. Duyệt bản TKB (DuyetBanTkb)'},
            {'type': 'alt_start', 'label': 'Không có GV yêu cầu sửa & đủ tiết'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '8a. Cập nhật TrangThai = DA_DUYET'},
            {'type': 'msg', 'from': 'adm', 'to': 'ctrl', 'text': '9. Công bố thời khóa biểu (CongBo)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'svc', 'text': '10. CongBoBanTkbAsync (cập nhật hiệu lực bản cũ & đặt DA_CONG_BO)'},
            {'type': 'msg', 'from': 'svc', 'to': 'db', 'text': '11. Lưu TrangThai = DA_CONG_BO & NgayCongBo'},
            {'type': 'alt_else', 'label': 'Còn GV yêu cầu sửa hoặc thiếu tiết'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'adm', 'text': '8b. Từ chối duyệt và thông báo danh sách cần xử lý', 'ret': True},
            {'type': 'alt_end'}
        ]
    )

    draw_sequence_diagram(
        "seq_s4_diemdanh.png",
        "Giáo viên CN",
        [("gv", "Giáo viên CN", 1.1), ("ui", ":Giao diện Điểm danh", 4.1), ("ctrl", ":DiemDanhController", 7.3), ("lock", ":AppLockService", 10.3), ("db", ":QlhsContext / CSDL", 12.9)],
        [
            {'type': 'msg', 'from': 'gv', 'to': 'ui', 'text': '1. Chọn trạng thái điểm danh (Có mặt / Có phép / Không phép)'},
            {'type': 'msg', 'from': 'ui', 'to': 'ctrl', 'text': '2. POST /GiaoVien/DiemDanh/CapNhat(...)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ctrl', 'text': '3. Kiểm tra ngayDiemDanh <= today & chuẩn hóa trạng thái'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '4. LaGiaoVienChuNhiemAsync(gv.Id, lopHocId)'},
            {'type': 'alt_start', 'label': 'Ngày tương lai hoặc không phải GVCN lớp'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '5a. JSON { success: false, message từ chối }', 'ret': True},
            {'type': 'alt_else', 'label': 'Hợp lệ'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'lock', 'text': '5b. AcquireLockAsync("DiemDanh_{hsId}_{ngay}")'},
            {'type': 'msg', 'from': 'lock', 'to': 'db', 'text': '6. EXEC sp_getapplock (Exclusive, Transaction)'},
            {'type': 'msg', 'from': 'ctrl', 'to': 'db', 'text': '7. Thêm mới hoặc cập nhật DiemDanh (GiaoVienChotId, ThoiGianCapNhat)'},
            {'type': 'msg', 'from': 'db', 'to': 'ctrl', 'text': '8. SaveChanges & CommitTransaction', 'ret': True},
            {'type': 'msg', 'from': 'ctrl', 'to': 'ui', 'text': '9. JSON { success: true } cập nhật giao diện', 'ret': True},
            {'type': 'alt_end'}
        ]
    )

    # ==========================================================
    # 3. BẢN THIẾT KẾ GIAO DIỆN MINH HỌA (CHƯƠNG 2)
    # ==========================================================
    admin_sidebar = [
        "Dashboard Tổng Quan",
        "Phân Công Giảng Dạy",
        "Lập TKB (OR-Tools)",
        "Quản Lý Chuyên Cần",
        "Hồ Sơ Học Sinh",
        "Lớp Học & Phân Lớp",
        "Giáo Viên & Phân Công",
        "Danh Mục Môn Học",
        "Cấu Hình Khối Lớp",
        "Năm Học & Học Kỳ",
        "Phân Quyền & Tài Khoản"
    ]

    draw_login_mockup()

    draw_admin_mockup(
        "mock_s1_taikhoan.png",
        "QUẢN LÝ TÀI KHOẢN & PHÂN QUYỀN",
        "Phân Quyền & Tài Khoản",
        admin_sidebar,
        "Thêm Tài Khoản Mới",
        [("ID", 0.6), ("Tên đăng nhập", 1.8), ("Email", 2.0), ("Số điện thoại", 1.5), ("Vai trò", 1.3), ("Trạng thái", 1.3), ("Thao tác", 1.4)],
        [
            ["1", "admin", "admin@qlhs.edu.vn", "0912345678", "admin", "Hoạt động", "__ACTIONS__"],
            ["2", "gv_lan", "lan@qlhs.edu.vn", "0987654321", "giao_vien", "Hoạt động", "__ACTIONS__"],
            ["3", "ph_minh", "minh@gmail.com", "0905112233", "phu_huynh", "Hoạt động", "__ACTIONS__"],
            ["4", "gv_tuan", "tuan@qlhs.edu.vn", "0934567890", "giao_vien", "Bị khóa", "__ACTIONS__"],
        ]
    )

    draw_admin_mockup(
        "mock_s1_namhoc.png",
        "QUẢN LÝ NĂM HỌC & HỌC KỲ",
        "Năm Học & Học Kỳ",
        admin_sidebar,
        "Thêm Cấu Hình Năm Học",
        [("ID", 0.8), ("Tên Năm Học", 2.4), ("Học Kỳ Hiện Tại", 1.8), ("Trạng Thái Khóa", 2.0), ("Thao tác", 1.6)],
        [
            ["1", "2026 - 2027", "Học kỳ 1", "Đang mở khóa", "__ACTIONS__"],
            ["2", "2025 - 2026", "Học kỳ 2", "Đã khóa", "__ACTIONS__"],
            ["3", "2025 - 2026", "Học kỳ 1", "Đã khóa", "__ACTIONS__"],
        ]
    )

    draw_admin_mockup(
        "mock_s2_lophoc.png",
        "QUẢN LÝ LỚP HỌC & PHÂN LỚP",
        "Lớp Học & Phân Lớp",
        admin_sidebar,
        "Thêm Lớp Học Mới",
        [("ID", 0.6), ("Tên Lớp", 1.1), ("Khối", 1.1), ("Năm Học", 1.7), ("Giáo Viên Chủ Nhiệm", 2.5), ("Sĩ Số", 0.9), ("Thao tác", 1.5)],
        [
            ["1", "1A", "Khối 1", "2026 - 2027", "Nguyễn Thị Lan", "32", "__ACTIONS__"],
            ["2", "1B", "Khối 1", "2026 - 2027", "Trần Văn Hùng", "31", "__ACTIONS__"],
            ["3", "2A", "Khối 2", "2026 - 2027", "Lê Thị Mai", "34", "__ACTIONS__"],
            ["4", "5A", "Khối 5", "2026 - 2027", "Phạm Thu Hà", "30", "__ACTIONS__"],
        ],
        filters=["Lọc Năm học: Tất cả", "Lọc Khối lớp: Tất cả"]
    )

    draw_admin_mockup(
        "mock_s2_hocsinh.png",
        "QUẢN LÝ HỒ SƠ HỌC SINH",
        "Hồ Sơ Học Sinh",
        admin_sidebar,
        "Thêm Hồ Sơ Học Sinh Mới",
        [("Mã HS", 1.1), ("Họ Và Tên", 2.1), ("Giới Tính", 1.0), ("Ngày Sinh", 1.3), ("Trạng Thái", 1.3), ("Lớp", 0.9), ("Khối / Năm", 1.5), ("Thao tác", 1.4)],
        [
            ["HS001", "Nguyễn An Bình", "Nam", "15/05/2020", "Đang học", "1A", "Khối 1 / 26-27", "__ACTIONS__"],
            ["HS002", "Trần Bảo Ngọc", "Nữ", "20/08/2020", "Đang học", "1A", "Khối 1 / 26-27", "__ACTIONS__"],
            ["HS003", "Lê Minh Khôi", "Nam", "03/11/2019", "Đang học", "2A", "Khối 2 / 26-27", "__ACTIONS__"],
        ],
        filters=["Năm học", "Khối lớp", "Lớp học", "Trạng thái", "Tìm theo Mã/Tên..."]
    )

    draw_admin_mockup(
        "mock_s2_giaovien.png",
        "QUẢN LÝ HỒ SƠ GIÁO VIÊN",
        "Giáo Viên & Phân Công",
        admin_sidebar,
        "Thêm Giáo Viên & Cấp Tài Khoản",
        [("STT", 0.6), ("Họ Và Tên", 1.9), ("Số CCCD", 1.4), ("Tên ĐN", 1.2), ("Liên Hệ", 1.5), ("Chuyên Môn", 1.7), ("Lớp CN", 0.9), ("Thao tác", 1.8)],
        [
            ["1", "Nguyễn Thị Lan", "040192001234", "gv_lan", "0987654321", "Toán, Tiếng Việt", "1A", "__ACTIONS_GV__"],
            ["2", "Trần Văn Hùng", "040089005678", "gv_hung", "0912334455", "Thể dục, HĐTN", "1B", "__ACTIONS_GV__"],
            ["3", "Phạm Thu Hà", "040195009911", "gv_ha", "0977889900", "Tiếng Anh", "5A", "__ACTIONS_GV__"],
        ],
        filters=["Tìm kiếm theo Họ tên, CCCD, Tên đăng nhập, SĐT hoặc Môn chuyên môn..."]
    )

    draw_tkb_mockup()

    gv_sidebar = [
        "Tổng Quan Nghiệp Vụ",
        "Thời Khóa Biểu Giảng Dạy",
        "Phân Công Giảng Dạy",
        "Lớp Chủ Nhiệm",
        "Quản Lý Chuyên Cần",
        "Đánh Giá Môn Học"
    ]
    draw_admin_mockup(
        "mock_s4_diemdanh_gv.png",
        "ĐIỂM DANH CHUYÊN CẦN LỚP CHỦ NHIỆM",
        "Quản Lý Chuyên Cần",
        gv_sidebar,
        "",
        [("STT", 0.6), ("Mã HS", 1.1), ("Họ Và Tên", 2.2), ("Ngày Sinh / GT", 1.6), ("Trạng Thái", 1.4), ("Ghi Nhận", 1.6), ("Thao Tác Điểm Danh", 2.4)],
        [
            ["1", "HS001", "Nguyễn An Bình", "15/05/2020 (Nam)", "Có mặt", "GVCN Lan", "__ATTEND_BTNS__"],
            ["2", "HS002", "Trần Bảo Ngọc", "20/08/2020 (Nữ)", "Nghỉ có phép", "Đơn phụ huynh", "__ATTEND_BTNS__"],
            ["3", "HS004", "Hoàng Gia Huy", "12/01/2020 (Nam)", "Chưa điểm danh", "---", "__ATTEND_BTNS__"],
        ],
        filters=["Lớp chủ nhiệm: 1A", "Ngày: 24/11/2026", "Tab: Điểm danh / Thống kê"],
        user_label="gv_lan (Giáo viên)",
        role_title="SỔ TAY GIÁO VIÊN | Chuyên cần",
        extra_toolbar=[("Điểm danh cả lớp Có mặt (chưa ĐD)", "#16A34A"), ("Ghi đè cả lớp", "#059669")]
    )

    draw_admin_mockup(
        "mock_s4_chuyencan_admin.png",
        "GIÁM SÁT & THỐNG KÊ CHUYÊN CẦN TOÀN TRƯỜNG",
        "Quản Lý Chuyên Cần",
        admin_sidebar,
        "",
        [("Lớp", 0.9), ("GV Chủ Nhiệm", 2.0), ("Sĩ Số", 0.8), ("Có Mặt", 0.9), ("Có Phép", 0.9), ("K.Phép", 0.9), ("Chưa ĐD", 0.9), ("Tỉ Lệ", 1.0), ("Trạng Thái Sổ", 1.4)],
        [
            ["1A", "Nguyễn Thị Lan", "32", "30", "2", "0", "0", "93.8%", "Đã hoàn tất"],
            ["1B", "Trần Văn Hùng", "31", "29", "1", "1", "0", "93.5%", "Đã hoàn tất"],
            ["2A", "Lê Thị Mai", "34", "31", "0", "0", "3", "91.2%", "Đang điểm danh"],
        ],
        filters=["Năm học", "Khối lớp", "Lớp học", "Ngày / Khoảng ngày", "Tab: Theo ngày | Thống kê | Lịch sử"],
        extra_toolbar=[("Xuất báo cáo CSV", "#0284C7")]
    )


if __name__ == "__main__":
    main()
