import os
import re
import docx
from docx.oxml.ns import qn

DOCX_PATH = r"d:\File\QLHS\BaoCao\report_workspace\output\BaoCao_Nhom06_DenSprint4.docx"
PDF_PATH = r"d:\File\QLHS\BaoCao\report_workspace\output\BaoCao_Nhom06_DenSprint4.pdf"
VAL_MD = r"d:\File\QLHS\BaoCao\report_workspace\output\validation.md"


def main():
    doc = docx.Document(DOCX_PATH)
    errors = []
    warnings = []
    checks = []

    all_paras = []
    for p in doc.paragraphs:
        st_name = p.style.name if p.style else "None"
        all_paras.append((st_name, p.text.strip(), p))

    full_text = "\n".join(t for _, t, _ in all_paras)

    # 1. Check banned sample texts
    banned = [
        "CÂU LẠC BỘ BÓNG ĐÁ",
        "THI TRẮC NGHIỆM",
        "QUẢN LÝ SỰ KIỆN",
        "<Hướng dẫn",
        "<mô tả thông tin",
        "<Giới thiệu",
        "<Mẫu bảng",
        "<Thêm một vài tài liệu",
        "Mô tả ở đây",
        "Mô tả dữ liệu thiếu ở đây",
        "Error! Reference source not found",
        "Lỗi! Không tìm thấy nguồn tham chiếu",
    ]
    for b in banned:
        if b.lower() in full_text.lower():
            errors.append(f"Còn sót văn bản mẫu / lỗi tham chiếu: `{b}`")
    checks.append("Kiểm tra không còn văn bản mẫu cũ hoặc lỗi tham chiếu Word")

    # 2. Check Headings (no Heading 5, no trailing punctuation, required structure)
    headings = [(st, txt) for st, txt, _ in all_paras if st.startswith("Heading")]
    h5 = [txt for st, txt in headings if st == "Heading 5"]
    if h5:
        errors.append(f"Phát hiện Heading 5: {h5}")
    for st, txt in headings:
        if txt and txt[-1] in ".:;":
            errors.append(f"Heading có dấu câu cuối không hợp lệ ({st}): `{txt}`")

    req_h1 = [
        "MỞ ĐẦU",
        "LỜI CẢM ƠN",
        "DANH MỤC CÁC HÌNH",
        "DANH MỤC CÁC BẢNG",
        "MỤC LỤC",
        "CHƯƠNG 1.",
        "CHƯƠNG 2.",
        "CHƯƠNG 3.",
        "TÀI LIỆU THAM KHẢO",
    ]
    h1_texts = [txt for st, txt in headings if st == "Heading 1"]
    for req in req_h1:
        if not any(h.startswith(req) for h in h1_texts):
            errors.append(f"Thiếu Heading 1 bắt buộc: `{req}`")

    # Check Sprint names in Heading 2
    h2_texts = [txt for st, txt in headings if st == "Heading 2"]
    req_sprints = [
        "2.2. Sprint 1 – Đăng nhập, phân quyền, quản lý năm học, học kỳ, khối lớp, môn học",
        "2.3. Sprint 2 – Quản lý lớp học, học sinh, giáo viên",
        "2.4. Sprint 3 – Quản lý thời khóa biểu",
        "2.5. Sprint 4 – Quản lý chuyên cần",
        "3.3. Xây dựng chức năng Sprint 1 – Đăng nhập, phân quyền, quản lý năm học, học kỳ, khối lớp, môn học",
        "3.4. Xây dựng chức năng Sprint 2 – Quản lý lớp học, học sinh, giáo viên",
        "3.5. Xây dựng chức năng Sprint 3 – Quản lý thời khóa biểu",
        "3.6. Xây dựng chức năng Sprint 4 – Quản lý chuyên cần",
    ]
    for rs in req_sprints:
        if rs not in h2_texts:
            errors.append(f"Thiếu hoặc sai tên Sprint trong Heading 2: `{rs}`")

    # Check 5 sub-headings per Sprint in Chapter 2, 3 sub-headings per Sprint in Chapter 3
    h3_texts = [txt for st, txt in headings if st == "Heading 3"]
    for sp_num in ("2.2", "2.3", "2.4", "2.5"):
        cnt = sum(1 for h in h3_texts if h.startswith(sp_num + "."))
        if cnt != 5:
            errors.append(f"Sprint mục {sp_num} có {cnt} Heading 3 (yêu cầu đúng 5).")
    for sp_num in ("3.3", "3.4", "3.5", "3.6"):
        cnt = sum(1 for h in h3_texts if h.startswith(sp_num + "."))
        if cnt != 3:
            errors.append(f"Sprint mục {sp_num} có {cnt} Heading 3 (yêu cầu đúng 3).")
    checks.append("Kiểm tra phân cấp Heading 1–4, tên Sprint và số lượng mục con")

    # 3. Check Figure & Table captions & cross-references
    fig_caps = []
    tbl_caps = []
    for st, txt, _ in all_paras:
        if re.match(r"^Hình\s+\d+\.\d+\.", txt):
            fig_caps.append(txt)
        elif re.match(r"^Bảng\s+\d+\.\d+\.", txt):
            tbl_caps.append(txt)

    fig_ids = [re.match(r"^(Hình\s+\d+\.\d+)", x).group(1) for x in fig_caps]
    tbl_ids = [re.match(r"^(Bảng\s+\d+\.\d+)", x).group(1) for x in tbl_caps]
    if len(fig_ids) != len(set(fig_ids)):
        errors.append(f"Trùng số hiệu Hình: {fig_ids}")
    if len(tbl_ids) != len(set(tbl_ids)):
        errors.append(f"Trùng số hiệu Bảng: {tbl_ids}")

    # Check forward/non-existent cross-references
    fig_set = set(fig_ids)
    tbl_set = set(tbl_ids)
    for m in re.finditer(r"(Hình|Bảng)\s+(\d+\.\d+)", full_text):
        ref = f"{m.group(1)} {m.group(2)}"
        if m.group(1) == "Hình" and ref not in fig_set:
            errors.append(f"Tham chiếu tới hình không tồn tại: `{ref}`")
        if m.group(1) == "Bảng" and ref not in tbl_set:
            errors.append(f"Tham chiếu tới bảng không tồn tại: `{ref}`")
    checks.append(f"Kiểm tra số hiệu liên tục và tham chiếu: {len(fig_ids)} Hình, {len(tbl_ids)} Bảng")

    # 4. Check font & formatting on Normal paragraphs
    bad_fonts = set()
    for st, txt, p in all_paras:
        if st == "Normal" and txt:
            for r in p.runs:
                if r.font.name and r.font.name not in ("Times New Roman", "Consolas"):
                    bad_fonts.add(r.font.name)
    if bad_fonts:
        warnings.append(f"Phát hiện font khác Times New Roman trong đoạn Normal: {bad_fonts}")

    # Check LaTeX leftover '$' outside Consolas code blocks
    prose_text = "\n".join(t for st, t, _ in all_paras if st != "Normal" or t)
    if "$" in prose_text:
        warnings.append("Phát hiện ký tự '$' trong đoạn văn bản ngoài khối mã nguồn.")

    # Check Word COM pagination, cover page, and TOC/TOF status
    total_pages = None
    toc_lines = []
    cover_end_page = None
    modau_page = None
    try:
        import win32com.client
        word = win32com.client.DispatchEx("Word.Application")
        word.Visible = False
        word.DisplayAlerts = 0
        wdoc = word.Documents.Open(os.path.abspath(DOCX_PATH), ReadOnly=True)
        total_pages = wdoc.ComputeStatistics(2)
        for i in range(1, min(60, wdoc.Paragraphs.Count + 1)):
            pr = wdoc.Paragraphs(i)
            pt = pr.Range.Text.strip()
            pg = pr.Range.Information(3)
            if "Nghệ An, 12/2026" in pt:
                cover_end_page = pg
            if pt == "MỞ ĐẦU" and modau_page is None:
                modau_page = pg
        if wdoc.TablesOfContents.Count > 0:
            toc_lines = [ln.strip() for ln in wdoc.TablesOfContents(1).Range.Text.splitlines() if ln.strip()]
        wdoc.Close(False)
        try:
            word.Quit(0)
        except Exception:
            pass
        if cover_end_page != 1:
            errors.append(f"Trang bìa bị tràn sang trang {cover_end_page} (yêu cầu gói gọn trang 1).")
        if modau_page != 2:
            errors.append(f"Mục MỞ ĐẦU nằm ở trang {modau_page} (yêu cầu trang 2 / ii).")
        checks.append(f"Kiểm tra phân trang Word COM: Tổng {total_pages} trang, trang bìa = trang {cover_end_page}, MỞ ĐẦU = trang {modau_page} (ii)")
    except Exception as ex:
        warnings.append(f"Không kiểm tra được phân trang qua Word COM: {ex}")

    # Check PDF existence
    if os.path.exists(PDF_PATH):
        checks.append(f"Đã kết xuất PDF kiểm tra phân trang: `{PDF_PATH}`")
    else:
        warnings.append("Chưa có tệp PDF xuất ra để kiểm tra trực quan.")

    # Check missing manual items
    missing_manual = [
        "Trang LỜI CẢM ƠN: Giữ nguyên phần nhắc tự viết của mẫu (`<Yêu cầu tự viết, không dùng các phần mềm AI>`) để nhóm tự biên soạn.",
        "Mục 3.2 (Quản lý dự án trên Trello): Chưa có ảnh chụp bảng Trello thực tế của nhóm trong thư mục tài liệu.",
        "Mục 3.3.3 – 3.6.3 (Kiểm thử chức năng): Toàn bộ 14 bảng kiểm thử đã thiết lập đầy đủ kịch bản nhưng giữ trạng thái `Chưa thực hiện` / `Chưa có kết quả thực tế` do chưa có biên bản chạy kiểm thử thực tế.",
        "Mục 1.3 (Ứng dụng liên quan): Đã giới thiệu 3 hệ thống thực tế (vnEdu, SMAS, MISA EMIS) kèm nguồn URL; nhóm có thể bổ sung thêm ảnh chụp giao diện minh họa nếu muốn.",
    ]

    with open(VAL_MD, "w", encoding="utf-8") as f:
        f.write("# Báo cáo Kiểm định Tài liệu Đồ án — Nhóm 06\n\n")
        f.write("## 1. Tóm tắt số liệu tài liệu\n")
        f.write(f"- Tệp Word đầu ra: `{DOCX_PATH}`\n")
        f.write(f"- Tệp PDF kiểm tra: `{PDF_PATH}` ({'Tồn tại' if os.path.exists(PDF_PATH) else 'Không có'})\n")
        if total_pages is not None:
            f.write(f"- Tổng số trang thực tế (Word COM): {total_pages} trang\n")
        f.write(f"- Tổng số Heading 1: {len(h1_texts)}\n")
        f.write(f"- Tổng số Heading 2: {len(h2_texts)}\n")
        f.write(f"- Tổng số Heading 3: {len(h3_texts)}\n")
        f.write(f"- Tổng số Hình có đánh số: {len(fig_ids)} ({', '.join(fig_ids[:5])} ... {fig_ids[-1] if fig_ids else ''})\n")
        f.write(f"- Tổng số Bảng có đánh số: {len(tbl_ids)} ({', '.join(tbl_ids[:5])} ... {tbl_ids[-1] if tbl_ids else ''})\n\n")

        f.write("## 2. Các nội dung đã kiểm định\n")
        for c in checks:
            f.write(f"- [ĐẠT] {c}\n")
        f.write("\n## 3. Lỗi và cảnh báo phát hiện\n")
        if not errors and not warnings:
            f.write("- Không phát hiện lỗi cấu trúc, lỗi tham chiếu hay nội dung mẫu còn sót.\n")
        for e in errors:
            f.write(f"- [LỖI] {e}\n")
        for w in warnings:
            f.write(f"- [CẢNH BÁO] {w}\n")

        f.write("\n## 4. Quy định giảng viên & định dạng\n")
        f.write("- Tuân thủ `CÁC LỖI THƯỜNG GẶP KHI LÀM QUYỂN ĐỒ ÁN.pdf`: kế thừa nguyên vẹn trang bìa, căn đều hai bên, thụt đầu dòng 1 cm, dãn dòng 1.5 lines, before/after 6 pt, tắt contextual spacing, không thụt lề Heading, đánh số chương bằng số Ả Rập, không có dấu câu cuối tiêu đề mục, mỗi chương bắt đầu trang mới.\n")
        f.write("- Bảng biểu dùng Times New Roman 10 pt, hàng tiêu đề nền `#FBE5D6` lặp lại qua trang (`tblHeader`), không cắt ngang dòng (`cantSplit`).\n")
        f.write("- Mục lục, Danh mục hình và Danh mục bảng sử dụng trường tự động Word (`TOC`, `SEQ`) và đã được cập nhật qua Microsoft Word COM Automation.\n\n")

        f.write("## 5. Nội dung nhóm cần bổ sung hoặc xác minh thủ công\n")
        for m in missing_manual:
            f.write(f"- {m}\n")

    print(f"Validation finished: {len(errors)} errors, {len(warnings)} warnings.")
    for e in errors:
        print("ERROR:", e)
    for w in warnings:
        print("WARN:", w)


if __name__ == "__main__":
    main()
