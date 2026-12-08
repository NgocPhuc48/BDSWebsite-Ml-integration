import io
import os
import re
import time
import docx
from docx.shared import Pt, Cm, Inches, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_ALIGN_VERTICAL
from docx.oxml import OxmlElement, parse_xml
from docx.oxml.ns import qn, nsdecls
from PIL import Image

TEMPLATE_PATH = r"d:\File\QLHS\BaoCao\Mau-do-an-CNPM.docx"
CHAPTERS_DIR = r"d:\File\QLHS\BaoCao\report_workspace\chapters"
OUTPUT_DOCX = r"d:\File\QLHS\BaoCao\report_workspace\output\BaoCao_Nhom06_DenSprint4.docx"
OUTPUT_PDF = r"d:\File\QLHS\BaoCao\report_workspace\output\BaoCao_Nhom06_DenSprint4.pdf"

os.makedirs(os.path.dirname(OUTPUT_DOCX), exist_ok=True)


def set_run_font(run, font_name="Times New Roman", size_pt=14, bold=None, italic=None, color=None):
    run.font.name = font_name
    run.font.size = Pt(size_pt)
    rPr = run._r.get_or_add_rPr()
    rFonts = rPr.find(qn("w:rFonts"))
    if rFonts is None:
        rFonts = OxmlElement("w:rFonts")
        rPr.insert(0, rFonts)
    rFonts.set(qn("w:ascii"), font_name)
    rFonts.set(qn("w:hAnsi"), font_name)
    rFonts.set(qn("w:cs"), font_name)
    rFonts.set(qn("w:eastAsia"), font_name)
    if bold is not None:
        run.bold = bold
    if italic is not None:
        run.italic = italic
    if color is not None:
        run.font.color.rgb = color


def disable_contextual_spacing(p):
    pPr = p._p.get_or_add_pPr()
    cs = pPr.find(qn("w:contextualSpacing"))
    if cs is None:
        cs = OxmlElement("w:contextualSpacing")
        pPr.append(cs)
    cs.set(qn("w:val"), "0")


def configure_styles(doc):
    # Giữ nguyên thông số style 'Normal' gốc để bảo toàn tuyệt đối trang bìa mẫu;
    # chỉ đảm bảo font Times New Roman cho Normal, còn các đoạn nội dung mới được định dạng qua format_normal_para().
    s_norm = doc.styles["Normal"]
    s_norm.font.name = "Times New Roman"

    for lvl, size, bold, italic, align, pb, sb, sa in [
        ("Heading 1", 16, True, False, WD_ALIGN_PARAGRAPH.CENTER, True, 0, 12),
        ("Heading 2", 14, True, False, WD_ALIGN_PARAGRAPH.LEFT, False, 10, 4),
        ("Heading 3", 14, True, True, WD_ALIGN_PARAGRAPH.LEFT, False, 8, 4),
        ("Heading 4", 14, False, True, WD_ALIGN_PARAGRAPH.LEFT, False, 6, 3),
    ]:
        st = doc.styles[lvl]
        st.font.name = "Times New Roman"
        st.font.size = Pt(size)
        st.font.bold = bold
        st.font.italic = italic
        st.font.color.rgb = RGBColor(0, 0, 0)
        p = st.paragraph_format
        p.alignment = align
        p.left_indent = Cm(0)
        p.right_indent = Cm(0)
        p.first_line_indent = Cm(0)
        p.space_before = Pt(sb)
        p.space_after = Pt(sa)
        p.line_spacing = 1.3
        p.keep_with_next = True
        p.page_break_before = pb


def add_field_runs(p, instr_text, placeholder_text="", bold=False, size_pt=13):
    r_begin = p.add_run()
    set_run_font(r_begin, size_pt=size_pt, bold=bold)
    fld1 = OxmlElement("w:fldChar")
    fld1.set(qn("w:fldCharType"), "begin")
    r_begin._r.append(fld1)

    r_instr = p.add_run()
    set_run_font(r_instr, size_pt=size_pt, bold=bold)
    it = OxmlElement("w:instrText")
    it.set(qn("xml:space"), "preserve")
    it.text = instr_text
    r_instr._r.append(it)

    r_sep = p.add_run()
    set_run_font(r_sep, size_pt=size_pt, bold=bold)
    fld2 = OxmlElement("w:fldChar")
    fld2.set(qn("w:fldCharType"), "separate")
    r_sep._r.append(fld2)

    r_val = p.add_run(placeholder_text)
    set_run_font(r_val, size_pt=size_pt, bold=bold)

    r_end = p.add_run()
    set_run_font(r_end, size_pt=size_pt, bold=bold)
    fld3 = OxmlElement("w:fldChar")
    fld3.set(qn("w:fldCharType"), "end")
    r_end._r.append(fld3)


def add_formatted_runs(p, text, base_size=14, base_bold=False, base_italic=False, font_name="Times New Roman"):
    """Parse inline **bold**, *italic*, ***bold-italic***, `code` cleanly."""
    token_re = re.compile(r"(\*\*\*[^*]+\*\*\*|\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`)")
    pos = 0
    for m in token_re.finditer(text):
        if m.start() > pos:
            r = p.add_run(text[pos:m.start()])
            set_run_font(r, font_name=font_name, size_pt=base_size, bold=base_bold, italic=base_italic)
        tok = m.group(0)
        if tok.startswith("***") and tok.endswith("***"):
            r = p.add_run(tok[3:-3])
            set_run_font(r, font_name=font_name, size_pt=base_size, bold=True, italic=True)
        elif tok.startswith("**") and tok.endswith("**"):
            r = p.add_run(tok[2:-2])
            set_run_font(r, font_name=font_name, size_pt=base_size, bold=True, italic=base_italic)
        elif tok.startswith("*") and tok.endswith("*"):
            r = p.add_run(tok[1:-1])
            set_run_font(r, font_name=font_name, size_pt=base_size, bold=base_bold, italic=True)
        elif tok.startswith("`") and tok.endswith("`"):
            r = p.add_run(tok[1:-1])
            set_run_font(r, font_name=font_name, size_pt=base_size, bold=base_bold, italic=base_italic)
        pos = m.end()
    if pos < len(text):
        r = p.add_run(text[pos:])
        set_run_font(r, font_name=font_name, size_pt=base_size, bold=base_bold, italic=base_italic)


def format_normal_para(p, align=WD_ALIGN_PARAGRAPH.JUSTIFY, first_line=1.0, sb=6, sa=6, line_sp=1.5):
    p.style = p._parent.styles["Normal"] if hasattr(p._parent, "styles") else p.style
    pf = p.paragraph_format
    pf.alignment = align
    pf.left_indent = Cm(0)
    pf.right_indent = Cm(0)
    pf.first_line_indent = Cm(first_line)
    pf.space_before = Pt(sb)
    pf.space_after = Pt(sa)
    pf.line_spacing = line_sp
    disable_contextual_spacing(p)


def add_caption_para(doc, kind, chapter_num, num_in_chapter, title_text, is_first_in_chapter):
    """
    Tạo Caption bằng Word SEQ field chuẩn:
    'Hình 2.1. Tiêu đề...' hoặc 'Bảng 2.1. Tiêu đề...'
    """
    p = doc.add_paragraph()
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.CENTER
    pf.left_indent = Cm(0)
    pf.right_indent = Cm(0)
    pf.first_line_indent = Cm(0)
    pf.space_before = Pt(4)
    pf.space_after = Pt(8)
    pf.line_spacing = 1.15
    disable_contextual_spacing(p)

    r_prefix = p.add_run(f"{kind} {chapter_num}.")
    set_run_font(r_prefix, size_pt=13, bold=True)

    seq_instr = f"SEQ {kind} \\r 1 \\* ARABIC" if is_first_in_chapter else f"SEQ {kind} \\* ARABIC"
    add_field_runs(p, seq_instr, str(num_in_chapter), bold=True, size_pt=13)

    r_dot = p.add_run(". ")
    set_run_font(r_dot, size_pt=13, bold=True)

    r_title = p.add_run(title_text)
    set_run_font(r_title, size_pt=13, bold=False)
    return p


def set_cell_shading(cell, hex_color):
    tcPr = cell._tc.get_or_add_tcPr()
    shd = parse_xml(f'<w:shd {nsdecls("w")} w:fill="{hex_color}"/>')
    tcPr.append(shd)


def set_cell_margins(cell, top=80, bottom=80, left=110, right=110):
    tcPr = cell._tc.get_or_add_tcPr()
    tcMar = OxmlElement("w:tcMar")
    for m, val in [("top", top), ("bottom", bottom), ("left", left), ("right", right)]:
        node = OxmlElement(f"w:{m}")
        node.set(qn("w:w"), str(val))
        node.set(qn("w:type"), "dxa")
        tcMar.append(node)
    tcPr.append(tcMar)


def set_table_borders(tbl, color="000000", sz="4"):
    tblPr = tbl._tbl.tblPr
    borders = parse_xml(
        f'<w:tblBorders {nsdecls("w")}>'
        f'<w:top w:val="single" w:sz="{sz}" w:space="0" w:color="{color}"/>'
        f'<w:left w:val="single" w:sz="{sz}" w:space="0" w:color="{color}"/>'
        f'<w:bottom w:val="single" w:sz="{sz}" w:space="0" w:color="{color}"/>'
        f'<w:right w:val="single" w:sz="{sz}" w:space="0" w:color="{color}"/>'
        f'<w:insideH w:val="single" w:sz="{sz}" w:space="0" w:color="{color}"/>'
        f'<w:insideV w:val="single" w:sz="{sz}" w:space="0" w:color="{color}"/>'
        f'</w:tblBorders>'
    )
    tblPr.append(borders)


def set_row_cant_split(row):
    trPr = row._tr.get_or_add_trPr()
    trPr.append(OxmlElement("w:cantSplit"))


def set_row_header(row):
    trPr = row._tr.get_or_add_trPr()
    trPr.append(OxmlElement("w:tblHeader"))


def get_col_widths_cm(headers):
    n = len(headers)
    h0 = headers[0].strip()
    if n == 2 and h0 == "Mục đích":
        return [3.3, 12.6]
    if n == 3 and h0 == "STT":
        return [1.3, 4.5, 10.1]
    if n == 3 and h0 == "Sprint":
        return [3.6, 4.6, 7.7]
    if n == 6 and h0 == "Mục đích kiểm thử":
        return [2.7, 2.0, 2.3, 4.7, 2.2, 2.0]
    if n == 7 and h0 == "STT":
        return [0.9, 3.2, 2.8, 2.0, 1.8, 2.2, 3.0]
    if n == 6 and h0 == "STT":
        return [1.0, 2.4, 3.8, 2.6, 2.8, 3.3]
    if n == 7 and "Mã học sinh" in headers[1]:
        return [0.9, 2.2, 3.4, 2.3, 1.8, 2.3, 3.0]
    if n == 9:
        return [0.9, 2.1, 3.0, 1.6, 1.6, 1.6, 1.7, 1.7, 1.7]
    # fallback equal widths summing to 15.9 cm
    return [round(15.9 / n, 2)] * n


def build_table(doc, caption_text, headers, rows_data, chapter_num, table_counter):
    is_process_table = (len(headers) == 2 and headers[0].strip() == "Mục đích")
    is_test_table = (len(headers) == 6 and headers[0].strip() == "Mục đích kiểm thử")

    all_rows = [headers] + rows_data if is_process_table else [headers] + rows_data
    tbl = doc.add_table(rows=len(all_rows), cols=len(headers))
    tbl.alignment = WD_TABLE_ALIGNMENT.CENTER
    tbl.autofit = False
    tblPr = tbl._tbl.tblPr
    tblLayout = parse_xml(f'<w:tblLayout {nsdecls("w")} w:type="fixed"/>')
    tblPr.append(tblLayout)
    set_table_borders(tbl)

    widths_cm = get_col_widths_cm(headers)
    for r_idx, row in enumerate(tbl.rows):
        set_row_cant_split(row)
        is_hdr = (r_idx == 0 and not is_process_table)
        if is_hdr:
            set_row_header(row)

        raw_vals = all_rows[r_idx]
        # Check sub-banner row in Bảng 1.5 (e.g. ['**1. GIAO DIỆN QUẢN TRỊ VIÊN**', '', ''])
        is_banner = (not is_process_table and r_idx > 0 and len(raw_vals) == 3 and raw_vals[1].strip() == "" and raw_vals[2].strip() == "")
        if is_banner:
            merged_cell = row.cells[0].merge(row.cells[2])
            merged_cell.width = Cm(sum(widths_cm))
            set_cell_shading(merged_cell, "D9E1F2")
            set_cell_margins(merged_cell, 80, 80, 100, 100)
            merged_cell.vertical_alignment = WD_ALIGN_VERTICAL.CENTER
            p = merged_cell.paragraphs[0]
            p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
            p.paragraph_format.first_line_indent = Cm(0)
            p.paragraph_format.space_before = Pt(2)
            p.paragraph_format.space_after = Pt(2)
            p.paragraph_format.line_spacing = 1.15
            disable_contextual_spacing(p)
            add_formatted_runs(p, raw_vals[0].strip(), base_size=10, base_bold=True)
            continue

        for c_idx, cell in enumerate(row.cells):
            cell.width = Cm(widths_cm[c_idx])
            set_cell_margins(cell, 70, 70, 90, 90)
            cell.vertical_alignment = WD_ALIGN_VERTICAL.CENTER
            val = raw_vals[c_idx].strip() if c_idx < len(raw_vals) else ""

            if is_hdr:
                set_cell_shading(cell, "FBE5D6")
            else:
                set_cell_shading(cell, "FFFFFF")

            p = cell.paragraphs[0]
            p.paragraph_format.first_line_indent = Cm(0)
            p.paragraph_format.left_indent = Cm(0)
            p.paragraph_format.right_indent = Cm(0)
            p.paragraph_format.space_before = Pt(2)
            p.paragraph_format.space_after = Pt(2)
            p.paragraph_format.line_spacing = 1.15
            disable_contextual_spacing(p)

            if is_hdr:
                p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
                add_formatted_runs(p, val, base_size=10, base_bold=True)
            elif is_process_table and c_idx == 0:
                p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
                add_formatted_runs(p, val, base_size=10, base_bold=True)
            else:
                # Center STT / short ID / status columns
                if headers[c_idx].strip() in ("STT", "Giới tính", "Trạng thái", "Kết quả", "Sĩ số") and len(val) <= 18:
                    p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
                else:
                    p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
                # Split <br> lines cleanly
                lines = [ln.strip() for ln in val.split("<br>")]
                for l_i, ln in enumerate(lines):
                    lp = p if l_i == 0 else cell.add_paragraph()
                    if l_i > 0:
                        lp.paragraph_format.first_line_indent = Cm(0)
                        lp.paragraph_format.space_before = Pt(2)
                        lp.paragraph_format.space_after = Pt(2)
                        lp.paragraph_format.line_spacing = 1.15
                        lp.paragraph_format.alignment = p.paragraph_format.alignment
                        disable_contextual_spacing(lp)
                    add_formatted_runs(lp, ln, base_size=10, base_bold=False)

        # Keep last row with caption below
        if r_idx == len(all_rows) - 1:
            for c in row.cells:
                for cp in c.paragraphs:
                    cp.paragraph_format.keep_with_next = True

    # Merge vertical cells in Test Tables (col 0 and col 1)
    if is_test_table and len(all_rows) > 2:
        for col_i in (0, 1):
            start_r = 1
            while start_r < len(all_rows):
                cur_val = all_rows[start_r][col_i].strip()
                end_r = start_r
                while end_r + 1 < len(all_rows) and all_rows[end_r + 1][col_i].strip() == cur_val:
                    end_r += 1
                if end_r > start_r and cur_val != "":
                    c_top = tbl.cell(start_r, col_i)
                    c_bot = tbl.cell(end_r, col_i)
                    c_top.merge(c_bot)
                    # Clear duplicate text paragraphs created by merge
                    for extra_p in c_top.paragraphs[1:]:
                        extra_p._element.getparent().remove(extra_p._element)
                    c_top.vertical_alignment = WD_ALIGN_VERTICAL.CENTER
                    c_top.paragraphs[0].paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
                    for r_run in c_top.paragraphs[0].runs:
                        r_run.bold = True
                start_r = end_r + 1

    # Caption below table: extract title after "Bảng x.y. "
    m = re.match(r"^Bảng\s+\d+\.\d+\.\s*(.+)$", caption_text.strip())
    title = m.group(1) if m else caption_text.strip()
    is_first = (table_counter == 1)
    cap_p = add_caption_para(doc, "Bảng", chapter_num, table_counter, title, is_first)
    return tbl, cap_p


def build_code_box(doc, code_lines):
    tbl = doc.add_table(rows=1, cols=1)
    tbl.alignment = WD_TABLE_ALIGNMENT.CENTER
    tbl.autofit = False
    set_table_borders(tbl, color="BFBFBF", sz="4")
    cell = tbl.cell(0, 0)
    cell.width = Cm(15.9)
    set_cell_shading(cell, "F8F9FA")
    set_cell_margins(cell, 100, 100, 130, 130)
    for idx, line in enumerate(code_lines):
        p = cell.paragraphs[0] if idx == 0 else cell.add_paragraph()
        p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
        p.paragraph_format.first_line_indent = Cm(0)
        p.paragraph_format.left_indent = Cm(0)
        p.paragraph_format.space_before = Pt(0)
        p.paragraph_format.space_after = Pt(1)
        p.paragraph_format.line_spacing = 1.05
        disable_contextual_spacing(p)
        r = p.add_run(line)
        set_run_font(r, font_name="Consolas", size_pt=9.0)
    # Small spacing after code box
    sp = doc.add_paragraph()
    format_normal_para(sp, first_line=0, sb=0, sa=4, line_sp=1.0)
    return [tbl._tbl, sp._p]


def build_image_and_caption(doc, img_path, caption_text, chapter_num, fig_counter):
    with Image.open(img_path) as im:
        w_px, h_px = im.size
    ratio = h_px / float(w_px)
    target_w = 15.2
    target_h = target_w * ratio
    max_h = 18.5
    if target_h > max_h:
        target_h = max_h
        target_w = target_h / ratio

    p_img = doc.add_paragraph()
    pf = p_img.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.CENTER
    pf.left_indent = Cm(0)
    pf.right_indent = Cm(0)
    pf.first_line_indent = Cm(0)
    pf.space_before = Pt(6)
    pf.space_after = Pt(2)
    pf.line_spacing = 1.0
    pf.keep_with_next = True
    disable_contextual_spacing(p_img)

    run = p_img.add_run()
    run.add_picture(img_path, width=Cm(target_w))

    m = re.match(r"^Hình\s+\d+\.\d+\.\s*(.+)$", caption_text.strip())
    title = m.group(1) if m else caption_text.strip()
    is_first = (fig_counter == 1)
    cap_p = add_caption_para(doc, "Hình", chapter_num, fig_counter, title, is_first)
    return [p_img._p, cap_p._p]


def render_markdown_to_elements(doc, md_text, chapter_num=0):
    """Parse markdown and return list of created OOXML elements (removed from end of body so caller can insert anywhere)."""
    lines = md_text.splitlines()
    created_els = []
    fig_counter = 0
    table_counter = 0

    def detach(el):
        el.getparent().remove(el)
        created_els.append(el)

    i = 0
    n = len(lines)
    while i < n:
        ln = lines[i]
        stripped = ln.strip()

        if not stripped:
            i += 1
            continue

        # Code block
        if stripped.startswith("```"):
            code_lines = []
            i += 1
            while i < n and not lines[i].strip().startswith("```"):
                code_lines.append(lines[i])
                i += 1
            i += 1
            for el in build_code_box(doc, code_lines):
                detach(el)
            continue

        # Image marker: [IMAGE: path | caption]
        if stripped.startswith("[IMAGE:") and stripped.endswith("]"):
            inner = stripped[len("[IMAGE:"):-1]
            img_path, cap = [x.strip() for x in inner.split("|", 1)]
            fig_counter += 1
            for el in build_image_and_caption(doc, img_path, cap, chapter_num, fig_counter):
                detach(el)
            i += 1
            continue

        # Table marker: [TABLE: caption] followed by markdown pipe table
        if stripped.startswith("[TABLE:") and stripped.endswith("]"):
            cap = stripped[len("[TABLE:"):-1].strip()
            i += 1
            while i < n and not lines[i].strip():
                i += 1
            tbl_lines = []
            while i < n and lines[i].strip().startswith("|"):
                tbl_lines.append(lines[i].strip())
                i += 1
            if len(tbl_lines) >= 2:
                def split_row(row_s):
                    parts = row_s.strip("|").split("|")
                    return [p.strip() for p in parts]
                headers = split_row(tbl_lines[0])
                rows_data = [split_row(r) for r in tbl_lines[2:]]
                table_counter += 1
                tbl, cap_p = build_table(doc, cap, headers, rows_data, chapter_num, table_counter)
                detach(tbl._tbl)
                detach(cap_p._p)
            continue

        # Blockquote note (> ...)
        if stripped.startswith(">"):
            note_txt = stripped.lstrip(">").strip()
            p = doc.add_paragraph()
            format_normal_para(p, align=WD_ALIGN_PARAGRAPH.JUSTIFY, first_line=1.0)
            add_formatted_runs(p, note_txt, base_size=14, base_italic=True)
            detach(p._p)
            i += 1
            continue

        # Headings (# .. ####)
        hm = re.match(r"^(#{1,4})\s+(.+)$", stripped)
        if hm:
            lvl = len(hm.group(1))
            title = hm.group(2).strip().rstrip(".:;")
            style_name = f"Heading {lvl}"
            p = doc.add_paragraph(style=style_name)
            p.paragraph_format.first_line_indent = Cm(0)
            p.paragraph_format.left_indent = Cm(0)
            p.paragraph_format.keep_with_next = True
            disable_contextual_spacing(p)
            if lvl == 1:
                p.paragraph_format.page_break_before = True
                p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
                r = p.add_run(title.upper())
                set_run_font(r, size_pt=16, bold=True, italic=False)
            elif lvl == 2:
                p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
                r = p.add_run(title)
                set_run_font(r, size_pt=14, bold=True, italic=False)
            elif lvl == 3:
                p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
                r = p.add_run(title)
                set_run_font(r, size_pt=14, bold=True, italic=True)
            else:
                p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
                r = p.add_run(title)
                set_run_font(r, size_pt=14, bold=False, italic=True)
            detach(p._p)
            i += 1
            continue

        # Normal / bullet / numbered paragraph
        p = doc.add_paragraph()
        format_normal_para(p, align=WD_ALIGN_PARAGRAPH.JUSTIFY, first_line=1.0)
        add_formatted_runs(p, stripped, base_size=14)
        detach(p._p)
        i += 1

    return created_els


def replace_with_toc_field(p, instr, placeholder="Nhấn F9 hoặc cập nhật trường để hiển thị danh mục."):
    p.clear()
    p.style = p._parent.styles["Normal"] if hasattr(p._parent, "styles") else p.style
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.LEFT
    pf.first_line_indent = Cm(0)
    pf.left_indent = Cm(0)
    pf.space_before = Pt(4)
    pf.space_after = Pt(4)
    add_field_runs(p, instr, placeholder, bold=False, size_pt=13)


def main():
    with open(TEMPLATE_PATH, "rb") as f:
        doc = docx.Document(io.BytesIO(f.read()))

    configure_styles(doc)
    body = doc.element.body

    # Locate structural anchors in Mau-do-an-CNPM.docx
    def find_p_idx(prefix):
        for idx, el in enumerate(body):
            if el.tag.endswith("}p"):
                txt = "".join(t.text for t in el.findall(".//" + qn("w:t")) if t.text).strip()
                if txt.startswith(prefix):
                    return idx
        raise RuntimeError(f"Không tìm thấy đoạn '{prefix}' trong file mẫu.")

    idx_modau = find_p_idx("MỞ ĐẦU")
    idx_loicamon = find_p_idx("LỜI CẢM ƠN")
    idx_dm_hinh = find_p_idx("DANH MỤC CÁC HÌNH")
    idx_dm_bang = find_p_idx("DANH MỤC CÁC BẢNG")
    idx_mucluc = find_p_idx("MỤC LỤC")
    idx_ch1_old = find_p_idx("CHƯƠNG 1.")

    # Find section break paragraph right before MỤC LỤC
    idx_sect_break = idx_mucluc - 1

    # Ensure front-matter Heading 1 paragraphs have clean Heading 1 formatting (centered, page_break_before)
    for idx in (idx_modau, idx_loicamon, idx_dm_hinh, idx_dm_bang):
        p = docx.text.paragraph.Paragraph(body[idx], doc)
        p.paragraph_format.page_break_before = True
        p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.paragraph_format.first_line_indent = Cm(0)
        for r in p.runs:
            set_run_font(r, size_pt=16, bold=True)

    # MỤC LỤC starts section 1 on new page (after section break, don't force extra break)
    p_ml = docx.text.paragraph.Paragraph(body[idx_mucluc], doc)
    p_ml.paragraph_format.page_break_before = False
    p_ml.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p_ml.paragraph_format.first_line_indent = Cm(0)
    for r in p_ml.runs:
        set_run_font(r, size_pt=16, bold=True)

    # Fix section break paragraph [idx_sect_break]: make Normal style so no blank TOC item!
    p_sb = docx.text.paragraph.Paragraph(body[idx_sect_break], doc)
    p_sb.style = doc.styles["Normal"]
    p_sb.paragraph_format.first_line_indent = Cm(0)
    p_sb.paragraph_format.space_before = Pt(0)
    p_sb.paragraph_format.space_after = Pt(0)

    # Format LỜI CẢM ƠN placeholder line cleanly
    p_camon_note = docx.text.paragraph.Paragraph(body[idx_loicamon + 1], doc)
    format_normal_para(p_camon_note, align=WD_ALIGN_PARAGRAPH.CENTER, first_line=0)
    for r in p_camon_note.runs:
        set_run_font(r, size_pt=14, italic=True)

    # 1. Insert MỞ ĐẦU content right after idx_modau (replacing empty paras before idx_loicamon)
    with open(os.path.join(CHAPTERS_DIR, "introduction.md"), "r", encoding="utf-8") as f:
        intro_els = render_markdown_to_elements(doc, f.read(), chapter_num=0)

    # Remove empty paragraphs between idx_modau and idx_loicamon
    for el in list(body[idx_modau + 1 : idx_loicamon]):
        body.remove(el)
    anchor = body[find_p_idx("LỜI CẢM ƠN")]
    for el in intro_els:
        anchor.addprevious(el)

    # 2. Replace empty lines under DANH MỤC CÁC HÌNH with TOF field for "Hình"
    idx_dm_hinh = find_p_idx("DANH MỤC CÁC HÌNH")
    idx_dm_bang = find_p_idx("DANH MỤC CÁC BẢNG")
    for el in list(body[idx_dm_hinh + 2 : idx_dm_bang]):
        body.remove(el)
    p_tof_hinh = docx.text.paragraph.Paragraph(body[idx_dm_hinh + 1], doc)
    replace_with_toc_field(p_tof_hinh, ' TOC \\h \\z \\c "Hình" ', "Danh mục hình sẽ tự động cập nhật.")

    # 3. Replace empty lines under DANH MỤC CÁC BẢNG with TOF field for "Bảng"
    idx_dm_bang = find_p_idx("DANH MỤC CÁC BẢNG")
    idx_mucluc = find_p_idx("MỤC LỤC")
    idx_sect_break = idx_mucluc - 1
    for el in list(body[idx_dm_bang + 2 : idx_sect_break]):
        body.remove(el)
    p_tof_bang = docx.text.paragraph.Paragraph(body[idx_dm_bang + 1], doc)
    replace_with_toc_field(p_tof_bang, ' TOC \\h \\z \\c "Bảng" ', "Danh mục bảng sẽ tự động cập nhật.")

    # 4. Replace old TOC cache under MỤC LỤC with clean TOC field
    idx_mucluc = find_p_idx("MỤC LỤC")
    idx_ch1_old = find_p_idx("CHƯƠNG 1.")
    for el in list(body[idx_mucluc + 2 : idx_ch1_old]):
        body.remove(el)
    p_toc = docx.text.paragraph.Paragraph(body[idx_mucluc + 1], doc)
    replace_with_toc_field(p_toc, ' TOC \\o "1-2" \\h \\z \\u ', "Mục lục sẽ tự động cập nhật.")

    # 5. Remove ALL old sample content from CHƯƠNG 1. to right before final <w:sectPr>
    idx_ch1_old = find_p_idx("CHƯƠNG 1.")
    final_sect = body[-1]
    for el in list(body[idx_ch1_old:-1]):
        body.remove(el)

    # 6. Render Chapters 1, 2, 3 and References and insert before final <w:sectPr>
    for fname, ch_num in [("chapter_01.md", 1), ("chapter_02.md", 2), ("chapter_03.md", 3), ("references.md", 4)]:
        with open(os.path.join(CHAPTERS_DIR, fname), "r", encoding="utf-8") as f:
            els = render_markdown_to_elements(doc, f.read(), chapter_num=ch_num)
        for el in els:
            final_sect.addprevious(el)

    doc.save(OUTPUT_DOCX)
    print(f"Saved initial DOCX: {OUTPUT_DOCX}")

    # 7. Word COM Automation: Update all Fields, TOC, TOF, Repaginate, Save & Export PDF
    word = None
    try:
        import win32com.client
        word = win32com.client.DispatchEx("Word.Application")
        word.Visible = False
        word.DisplayAlerts = 0
        wdoc = word.Documents.Open(os.path.abspath(OUTPUT_DOCX))
        for _ in range(2):
            wdoc.Fields.Update()
            for toc in wdoc.TablesOfContents:
                toc.Update()
            for tof in wdoc.TablesOfFigures:
                tof.Update()
            for sec in wdoc.Sections:
                for hdr in sec.Headers:
                    hdr.Range.Fields.Update()
                for ftr in sec.Footers:
                    ftr.Range.Fields.Update()
            wdoc.Repaginate()
        total_pages = wdoc.ComputeStatistics(2)  # wdStatisticPages = 2
        wdoc.Save()
        wdoc.ExportAsFixedFormat(
            OutputFileName=os.path.abspath(OUTPUT_PDF),
            ExportFormat=17,  # wdExportFormatPDF
            OpenAfterExport=False,
            OptimizeFor=0,
        )
        wdoc.Close(False)
        print(f"Word COM update & PDF export OK! Total pages: {total_pages}, PDF: {OUTPUT_PDF}")
    except Exception as ex:
        print(f"Word COM warning: {ex}")
    finally:
        if word is not None:
            try:
                word.Quit(0)
            except Exception:
                pass


if __name__ == "__main__":
    main()
