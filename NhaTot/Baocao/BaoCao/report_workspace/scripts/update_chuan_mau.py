import io
import os
import re
import shutil
import copy
import docx
from docx.shared import Pt, Cm
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement, parse_xml
from docx.oxml.ns import qn, nsdecls
from PIL import Image

TARGET_DOCX = r"d:\File\QLHS\BaoCao\BaoCao_Nhom06_DenSprint4_ChuanMau.docx"
BACKUP_DOCX = r"d:\File\QLHS\BaoCao\report_workspace\output\BaoCao_Nhom06_DenSprint4_ChuanMau.bak.docx"
OUT_PDF = r"d:\File\QLHS\BaoCao\report_workspace\output\BaoCao_Nhom06_DenSprint4_ChuanMau.pdf"
MAU_IMG_DIR = r"d:\File\QLHS\BaoCao\report_workspace\images\mau_style"

os.makedirs(os.path.dirname(BACKUP_DOCX), exist_ok=True)


def set_run_font(run, size_pt=13, bold=False, italic=False):
    run.font.name = "Times New Roman"
    run.font.size = Pt(size_pt)
    run.bold = bold
    run.italic = italic
    rPr = run._r.get_or_add_rPr()
    rFonts = rPr.find(qn("w:rFonts"))
    if rFonts is None:
        rFonts = OxmlElement("w:rFonts")
        rPr.insert(0, rFonts)
    rFonts.set(qn("w:ascii"), "Times New Roman")
    rFonts.set(qn("w:hAnsi"), "Times New Roman")
    rFonts.set(qn("w:cs"), "Times New Roman")
    rFonts.set(qn("w:eastAsia"), "Times New Roman")


def replace_para_image(doc, p, img_path, max_w_cm=15.0, max_h_cm=18.5):
    with Image.open(img_path) as im:
        w_px, h_px = im.size
    ratio = h_px / float(w_px)
    w_cm = max_w_cm
    h_cm = w_cm * ratio
    if h_cm > max_h_cm:
        h_cm = max_h_cm
        w_cm = h_cm / ratio
    p.clear()
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.CENTER
    pf.left_indent = Cm(0)
    pf.right_indent = Cm(0)
    pf.first_line_indent = Cm(0)
    pf.space_before = Pt(6)
    pf.space_after = Pt(2)
    pf.keep_with_next = True
    r = p.add_run()
    r.add_picture(img_path, width=Cm(w_cm))


def format_caption_para(p, label_part, title_part):
    p.clear()
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.CENTER
    pf.left_indent = Cm(0)
    pf.right_indent = Cm(0)
    pf.first_line_indent = Cm(0)
    pf.space_before = Pt(4)
    pf.space_after = Pt(8)
    pf.line_spacing = 1.15
    pPr = p._p.get_or_add_pPr()
    cs = pPr.find(qn("w:contextualSpacing"))
    if cs is None:
        cs = OxmlElement("w:contextualSpacing")
        pPr.append(cs)
    cs.set(qn("w:val"), "0")

    r1 = p.add_run(label_part)
    set_run_font(r1, size_pt=13, bold=True, italic=False)
    r2 = p.add_run(" " + title_part.lstrip())
    set_run_font(r2, size_pt=13, bold=False, italic=False)


def replace_text_preserving_first_run_style(p, new_text):
    rPr_copy = copy.deepcopy(p.runs[0]._r.find(qn("w:rPr"))) if p.runs else None
    p.clear()
    r = p.add_run(new_text)
    if rPr_copy is not None:
        old_rPr = r._r.find(qn("w:rPr"))
        if old_rPr is not None:
            r._r.remove(old_rPr)
        r._r.insert(0, rPr_copy)


def to_roman_lower(n):
    vals = [(1000, "m"), (900, "cm"), (500, "d"), (400, "cd"), (100, "c"), (90, "xc"),
            (50, "l"), (40, "xl"), (10, "x"), (9, "ix"), (5, "v"), (4, "iv"), (1, "i")]
    res = ""
    for v, sym in vals:
        while n >= v:
            res += sym
            n -= v
    return res


def format_list_entry_para(doc, p, label_text, page_str, is_bold=False):
    p.clear()
    p.style = doc.styles["Normal"]
    pPr = p._p.get_or_add_pPr()
    # Clean tabs and add right dot-leader tab at 8788 twips (~15.5 cm)
    for old_tabs in pPr.findall(qn("w:tabs")):
        pPr.remove(old_tabs)
    tabs = parse_xml(f'<w:tabs {nsdecls("w")}><w:tab w:val="right" w:leader="dot" w:pos="8788"/></w:tabs>')
    pPr.append(tabs)
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.LEFT
    pf.left_indent = Cm(0)
    pf.right_indent = Cm(0)
    pf.first_line_indent = Cm(0)
    pf.space_before = Pt(1)
    pf.space_after = Pt(2)
    pf.line_spacing = 1.15
    cs = pPr.find(qn("w:contextualSpacing"))
    if cs is None:
        cs = OxmlElement("w:contextualSpacing")
        pPr.append(cs)
    cs.set(qn("w:val"), "0")

    r1 = p.add_run(f"{label_text}\t{page_str}")
    set_run_font(r1, size_pt=13, bold=is_bold, italic=False)


def step1_update_images_and_refs():
    if not os.path.exists(BACKUP_DOCX):
        with open(TARGET_DOCX, "rb") as f:
            raw = f.read()
        with open(BACKUP_DOCX, "wb") as bf:
            bf.write(raw)
    else:
        with open(BACKUP_DOCX, "rb") as bf:
            raw = bf.read()

    doc = docx.Document(io.BytesIO(raw))

    def find_para_by_prefix(prefix):
        for p in doc.paragraphs:
            if p.text.strip().startswith(prefix):
                return p
        return None

    def find_para_with_target(media_name):
        for p in doc.paragraphs:
            for b in p._p.findall(".//" + qn("a:blip")):
                rid = b.get(qn("r:embed"))
                if rid in doc.part.rels and doc.part.rels[rid].target_ref == media_name:
                    return p
        return None

    # 1. Thay 10 ảnh Chương 2 cũ bằng ảnh đúng mẫu Mau-CNPM.pdf
    media_map = {
        "media/image2.png": "h2_01_uc_auth.png",
        "media/image3.png": "h2_02_uc_namhoc.png",
        "media/image4.png": "h2_03_seq_login.png",
        "media/image5.png": "h2_04_mock_login.png",
        "media/image6.png": "h2_06_uc_lophoc.png",
        "media/image7.png": "h2_07_uc_hocsinh.png",
        "media/image8.png": "h2_08_uc_giaovien.png",
        "media/image9.png": "h2_09_uc_tkb.png",
        "media/image10.png": "h2_10_seq_tkb.png",
        "media/image11.png": "h2_11_uc_chuyencan.png",
    }
    for m_ref, new_file in media_map.items():
        p = find_para_with_target(m_ref)
        if p is None:
            raise RuntimeError(f"Không tìm thấy ảnh {m_ref}")
        replace_para_image(doc, p, os.path.join(MAU_IMG_DIR, new_file), max_w_cm=15.0)

    # 2. Chèn Hình 2.5 (wireframe quản lý tài khoản theo Hình 2.3 Mau-CNPM.pdf) tại mục 2.2.5.2
    p_2252_desc = find_para_by_prefix("Giao diện quản lý tài khoản và phân quyền sử dụng bố cục quản trị chuẩn")
    if p_2252_desc is not None:
        # Cập nhật câu dẫn chiếu có Hình 2.5
        txt_2252 = p_2252_desc.text.strip()
        if "Hình 2.5" not in txt_2252:
            txt_2252 = txt_2252.replace(
                "Giao diện quản lý tài khoản và phân quyền sử dụng bố cục quản trị chuẩn",
                "Giao diện quản lý tài khoản và phân quyền (Hình 2.5, bản thiết kế minh họa) sử dụng bố cục quản trị chuẩn"
            )
            replace_text_preserving_first_run_style(p_2252_desc, txt_2252)

        # Kiểm tra nếu chưa chèn Hình 2.5
        if find_para_by_prefix("Hình 2.5. Giao diện mẫu danh sách quản lý tài khoản") is None:
            p_cap = p_2252_desc._parent.add_paragraph()
            p_img = p_2252_desc._parent.add_paragraph()
            p_2252_desc._p.addnext(p_cap._p)
            p_2252_desc._p.addnext(p_img._p)
            replace_para_image(doc, p_img, os.path.join(MAU_IMG_DIR, "h2_05_mock_taikhoan.png"), max_w_cm=15.0)
            format_caption_para(p_cap, "Hình 2.5.", "Giao diện mẫu danh sách quản lý tài khoản và phân quyền")

    # 3. Sửa các câu dẫn chiếu ở Chương 2 cho khớp số hình mới (Hình 2.1 -> Hình 2.11)
    for p in doc.paragraphs:
        t = p.text.strip()
        if t.startswith("Thiết kế giao diện quản lý năm học kế thừa tương tự bố cục bảng quản trị chuẩn ở mục 2.2.5.2"):
            if "Hình 2.5" not in t:
                replace_text_preserving_first_run_style(
                    p, t.replace("mục 2.2.5.2", "mục 2.2.5.2 (Hình 2.5)")
                )
        elif t.startswith("Các Hình 2.5, Hình 2.6 và Hình 2.7 lần lượt mô tả"):
            replace_text_preserving_first_run_style(
                p, t.replace("Hình 2.5, Hình 2.6 và Hình 2.7", "Hình 2.6, Hình 2.7 và Hình 2.8")
            )
        elif t.startswith("Hình 2.8 mô tả biểu đồ ca sử dụng tổng thể cho phân hệ quản lý thời khóa biểu"):
            replace_text_preserving_first_run_style(p, t.replace("Hình 2.8", "Hình 2.9"))
        elif t.startswith("Hình 2.6 minh họa luồng tương tác tuần tự giữa Quản trị viên"):
            replace_text_preserving_first_run_style(p, t.replace("Hình 2.6", "Hình 2.10"))
        elif t.startswith("Biểu đồ tuần tự tinh chỉnh nháp, xác nhận giáo viên và công bố thời khóa biểu"):
            replace_text_preserving_first_run_style(p, t.replace("Hình 2.6", "Hình 2.10"))
        elif t.startswith("Hình 2.10 mô tả biểu đồ ca sử dụng phân hệ quản lý chuyên cần"):
            replace_text_preserving_first_run_style(p, t.replace("Hình 2.10", "Hình 2.11"))

    # 4. Đánh lại toàn bộ Caption Hình ở Chương 2 (bắt đầu từ sau CHƯƠNG 2.)
    in_ch2 = False
    in_ch3 = False
    ch2_fig = 0
    for p in doc.paragraphs:
        st = p.style.name if p.style else ""
        t = p.text.strip()
        if st == "Heading 1" and t.startswith("CHƯƠNG 2."):
            in_ch2 = True
            in_ch3 = False
            continue
        if st == "Heading 1" and t.startswith("CHƯƠNG 3."):
            in_ch2 = False
            in_ch3 = True
            continue
        if in_ch2 and re.match(r"^Hình\s+2\.\d+\.", t):
            ch2_fig += 1
            title = re.sub(r"^Hình\s+2\.\d+\.\s*", "", t)
            format_caption_para(p, f"Hình 2.{ch2_fig}.", title)

    # 5. Thêm Caption cho ảnh Trello tại mục 3.2 (media/image13.png) và đánh lại Hình Chương 3 (Hình 3.1 -> Hình 3.5)
    p_trello_img = find_para_with_target("media/image13.png")
    if p_trello_img is not None:
        p_trello_img.paragraph_format.keep_with_next = True
        next_el = p_trello_img._p.getnext()
        next_txt = "".join(x.text for x in next_el.findall(".//" + qn("w:t")) if x.text).strip() if next_el is not None else ""
        if not re.match(r"^Hình\s+3\.\d+\.", next_txt):
            p_tcap = p_trello_img._parent.add_paragraph()
            p_trello_img._p.addnext(p_tcap._p)
            format_caption_para(p_tcap, "Hình 3.2.", "Công cụ quản lý công việc Trello")

    # Cập nhật đoạn dẫn ở mục 3.2 để có nhắc Hình 3.2 và sửa dẫn chiếu Hình 3.3, 3.4, 3.5 ở Chương 3
    for p in doc.paragraphs:
        t = p.text.strip()
        if t.startswith("Nhóm sử dụng công cụ Trello để tổ chức và theo dõi tiến độ dự án"):
            if "Hình 3.2" not in t:
                replace_text_preserving_first_run_style(
                    p, t + " Bảng quản lý tiến độ công việc trên Trello của nhóm được minh họa tại Hình 3.2."
                )
        elif t.startswith("Giao diện quản lý tài khoản và phân quyền thực tế (/Admin/TaiKhoan) được minh họa ở Hình 3.2"):
            replace_text_preserving_first_run_style(p, t.replace("Hình 3.2", "Hình 3.3"))
        elif t.startswith("Hình 3.3 minh họa giao diện lập thời khóa biểu tự động thực tế"):
            replace_text_preserving_first_run_style(p, t.replace("Hình 3.3", "Hình 3.4"))
        elif t.startswith("Hình 3.4 thể hiện giao diện điểm danh thực tế của giáo viên chủ nhiệm"):
            replace_text_preserving_first_run_style(p, t.replace("Hình 3.4", "Hình 3.5"))

    # Đánh lại số toàn bộ Caption Hình ở Chương 3 (Hình 3.1 -> Hình 3.5)
    in_ch3 = False
    ch3_fig = 0
    for p in doc.paragraphs:
        st = p.style.name if p.style else ""
        t = p.text.strip()
        if st == "Heading 1" and t.startswith("CHƯƠNG 3."):
            in_ch3 = True
            continue
        if st == "Heading 1" and t in ("KẾT LUẬN", "TÀI LIỆU THAM KHẢO"):
            in_ch3 = False
            continue
        if in_ch3 and re.match(r"^Hình\s+3\.\d+\.", t):
            ch3_fig += 1
            title = re.sub(r"^Hình\s+3\.\d+\.\s*", "", t)
            format_caption_para(p, f"Hình 3.{ch3_fig}.", title)

    doc.save(TARGET_DOCX)
    print(f"Step 1 OK: Ch2 figs={ch2_fig}, Ch3 figs={ch3_fig}. Saved {TARGET_DOCX}")


def measure_pages_via_word():
    """Dùng Microsoft Word COM đo số trang thực tế (La Mã Section 0, Ả Rập Section 1) cho mọi Heading, Hình, Bảng."""
    import win32com.client
    word = win32com.client.DispatchEx("Word.Application")
    word.Visible = False
    word.DisplayAlerts = 0
    wdoc = word.Documents.Open(os.path.abspath(TARGET_DOCX), ReadOnly=True)
    wdoc.Fields.Update()
    for sec in wdoc.Sections:
        for hdr in sec.Headers:
            hdr.Range.Fields.Update()
        for ftr in sec.Footers:
            ftr.Range.Fields.Update()
    wdoc.Repaginate()

    total_pages = wdoc.ComputeStatistics(2)
    toc_items = []
    fig_items = []
    tbl_items = []
    cover_end_page = None
    modau_page = None

    # Paragraph index 1-based in Word COM
    for i in range(1, wdoc.Paragraphs.Count + 1):
        pr = wdoc.Paragraphs(i)
        st_name = pr.Style.NameLocal
        txt = pr.Range.Text.rstrip("\r\x07\n ").strip()
        if not txt:
            continue
        sec_idx = pr.Range.Sections(1).Index  # 1 = Cover+Roman, 2 = Arabic
        adj_pg = pr.Range.Information(1)      # wdActiveEndAdjustedPageNumber
        abs_pg = pr.Range.Information(3)      # wdActiveEndPageNumber

        if "Nghệ An, 12/2026" in txt:
            cover_end_page = abs_pg

        if sec_idx == 1:
            pg_str = to_roman_lower(adj_pg)
        else:
            pg_str = str(adj_pg)

        # Skip old static list entries inside DANH MỤC / MỤC LỤC (they are before CHƯƠNG 1 and are Normal style)
        if st_name in ("Heading 1", "Heading 2"):
            toc_items.append((st_name, txt, pg_str, abs_pg))
            if txt == "MỞ ĐẦU" and modau_page is None:
                modau_page = abs_pg
        elif re.match(r"^Hình\s+\d+\.\d+\.", txt) and "\t" not in txt:
            fig_items.append((txt, pg_str, abs_pg))
        elif re.match(r"^Bảng\s+\d+\.\d+\.", txt) and "\t" not in txt:
            tbl_items.append((txt, pg_str, abs_pg))

    wdoc.Close(False)
    try:
        word.Quit(0)
    except Exception:
        pass
    return total_pages, cover_end_page, modau_page, toc_items, fig_items, tbl_items


def rewrite_front_matter_lists(toc_items, fig_items, tbl_items):
    with open(TARGET_DOCX, "rb") as f:
        doc = docx.Document(io.BytesIO(f.read()))

    def replace_list_block(start_h1, end_h1, items, is_toc=False):
        idx_start = None
        idx_end = None
        for idx, p in enumerate(doc.paragraphs):
            t = p.text.strip()
            st = p.style.name if p.style else ""
            if st == "Heading 1" and t == start_h1 and idx_start is None:
                idx_start = idx
            elif idx_start is not None and st == "Heading 1" and t.startswith(end_h1):
                idx_end = idx
                break
        if idx_start is None or idx_end is None:
            raise RuntimeError(f"Không tìm thấy ranh giới {start_h1} -> {end_h1}")

        # Giữ lại XML element <w:p> chứa <w:sectPr> (ngay trước MỤC LỤC)
        paras = doc.paragraphs
        preserved_sect_el = None
        for idx in range(idx_start + 1, idx_end):
            p = paras[idx]
            if p._p.find(".//" + qn("w:sectPr")) is not None:
                preserved_sect_el = p._p

        # Xóa các đoạn giữa idx_start và idx_end (trừ preserved_sect_el)
        to_remove = []
        for idx in range(idx_start + 1, idx_end):
            p = paras[idx]
            if p._p is preserved_sect_el:
                # Chỉ xóa các run text bên trong, giữ nguyên pPr/sectPr
                for child in list(p._p):
                    if not child.tag.endswith("}pPr"):
                        p._p.remove(child)
                p.style = doc.styles["Normal"]
                p.paragraph_format.space_before = Pt(0)
                p.paragraph_format.space_after = Pt(0)
                p.paragraph_format.first_line_indent = Cm(0)
            else:
                to_remove.append(p._p)
        for el in to_remove:
            el.getparent().remove(el)

        anchor_el = preserved_sect_el if preserved_sect_el is not None else find_h1(doc, end_h1)._p
        for entry in items:
            new_p = doc.add_paragraph()
            new_p._p.getparent().remove(new_p._p)
            anchor_el.addprevious(new_p._p)
            if is_toc:
                st_name, label, pg_str, _ = entry
                format_list_entry_para(doc, new_p, label, pg_str, is_bold=(st_name == "Heading 1"))
            else:
                label, pg_str, _ = entry
                format_list_entry_para(doc, new_p, label, pg_str, is_bold=False)

    def find_h1(d, prefix):
        for p in d.paragraphs:
            if p.style and p.style.name == "Heading 1" and p.text.strip().startswith(prefix):
                return p
        raise RuntimeError(f"Không thấy Heading 1 {prefix}")

    replace_list_block("DANH MỤC CÁC HÌNH", "DANH MỤC CÁC BẢNG", fig_items, is_toc=False)
    replace_list_block("DANH MỤC CÁC BẢNG", "MỤC LỤC", tbl_items, is_toc=False)
    replace_list_block("MỤC LỤC", "CHƯƠNG 1.", toc_items, is_toc=True)

    assert len(doc.sections) == 2, f"Mất section break! sections={len(doc.sections)}"
    doc.save(TARGET_DOCX)


def final_save_and_export_pdf():
    import win32com.client
    word = win32com.client.DispatchEx("Word.Application")
    word.Visible = False
    word.DisplayAlerts = 0
    wdoc = word.Documents.Open(os.path.abspath(TARGET_DOCX))
    wdoc.Fields.Update()
    for sec in wdoc.Sections:
        for hdr in sec.Headers:
            hdr.Range.Fields.Update()
        for ftr in sec.Footers:
            ftr.Range.Fields.Update()
    wdoc.Repaginate()
    total_pages = wdoc.ComputeStatistics(2)
    wdoc.Save()
    wdoc.ExportAsFixedFormat(
        OutputFileName=os.path.abspath(OUT_PDF),
        ExportFormat=17,
        OpenAfterExport=False,
        OptimizeFor=0,
    )
    wdoc.Close(False)
    try:
        word.Quit(0)
    except Exception:
        pass
    return total_pages


def main():
    step1_update_images_and_refs()

    # Chạy 2 vòng đo & ghi danh mục để số trang hội tụ chính xác 100%
    for round_idx in (1, 2):
        total_p, cov_p, md_p, toc_items, fig_items, tbl_items = measure_pages_via_word()
        print(f"[Round {round_idx}] Total={total_p}, Cover={cov_p}, MoDau={md_p}, TOC={len(toc_items)}, Figs={len(fig_items)}, Tbls={len(tbl_items)}")
        rewrite_front_matter_lists(toc_items, fig_items, tbl_items)

    # Kiểm tra lại lần cuối xem còn lệch trang không sau vòng 2
    total_p, cov_p, md_p, toc_items, fig_items, tbl_items = measure_pages_via_word()
    rewrite_front_matter_lists(toc_items, fig_items, tbl_items)
    final_pages = final_save_and_export_pdf()

    print("=== FINAL VERIFIED LISTS ===")
    print(f"Total pages: {final_pages}, Cover page={cov_p}, MỞ ĐẦU page={md_p}")
    print("--- DANH MỤC CÁC HÌNH ---")
    for lbl, pg, abs_p in fig_items:
        print(f"  {lbl} -> {pg} (abs {abs_p})")
    print("--- DANH MỤC CÁC BẢNG ---")
    for lbl, pg, abs_p in tbl_items:
        print(f"  {lbl} -> {pg} (abs {abs_p})")
    print("--- MỤC LỤC ---")
    for st, lbl, pg, abs_p in toc_items:
        print(f"  [{st}] {lbl} -> {pg} (abs {abs_p})")


if __name__ == "__main__":
    main()
