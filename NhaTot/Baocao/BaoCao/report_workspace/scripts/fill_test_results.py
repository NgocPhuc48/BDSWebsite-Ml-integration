import copy
import io
import os
import sys
import docx
from docx.oxml.ns import qn

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import update_chuan_mau as ucm

TARGET_DOCX = ucm.TARGET_DOCX
EXPECTED_HDR = ["Mục đích kiểm thử", "Nhóm kiểm thử", "Tiêu đề", "Nội dung", "Kết quả", "Trạng thái"]


def replace_cell_text_preserving_style(cell, new_text):
    p = cell.paragraphs[0]
    rPr_copy = copy.deepcopy(p.runs[0]._r.find(qn("w:rPr"))) if p.runs else None
    p.clear()
    r = p.add_run(new_text)
    if rPr_copy is not None:
        old_rPr = r._r.find(qn("w:rPr"))
        if old_rPr is not None:
            r._r.remove(old_rPr)
        r._r.insert(0, rPr_copy)


def fill_tables_and_para():
    with open(TARGET_DOCX, "rb") as f:
        doc = docx.Document(io.BytesIO(f.read()))

    t_b31 = doc.tables[9]
    t_b32 = doc.tables[11]

    for idx, t in ((9, t_b31), (11, t_b32)):
        hdr = [c.text.strip().replace("\n", " ") for c in t.rows[0].cells]
        if hdr != EXPECTED_HDR:
            raise RuntimeError(f"Table {idx} header mismatch: {hdr}")

    b31_updates = {
        1: (
            "Hiển thị đầy đủ ô nhập Tên đăng nhập, Mật khẩu, tùy chọn Ghi nhớ đăng nhập và nút ĐĂNG NHẬP tại /Account/Login; bảng /Admin/TaiKhoan hiển thị đủ 8 cột và nút Thêm Tài Khoản.",
            "Đạt",
        ),
        2: (
            "Xác thực thành công, cấp Cookie 8 giờ chứa các Claim (NameIdentifier, Name, Role, FullName) và điều hướng đúng về /Admin/Home, /GiaoVien/Home hoặc /PhuHuynh theo vai_tro.",
            "Đạt",
        ),
        3: (
            "Bỏ trống mật khẩu báo lỗi \"Vui lòng nhập mật khẩu\"; nhập sai mật khẩu báo \"Tên đăng nhập hoặc mật khẩu không chính xác.\" và không cấp Cookie.",
            "Đạt",
        ),
        4: (
            "Tài khoản bi_khoa bị từ chối với thông báo \"Tài khoản của bạn đã bị khóa. Vui lòng liên hệ Admin.\"; thêm trùng TenDangNhap trả về JSON báo \"Tên đăng nhập này đã tồn tại trong hệ thống!\".",
            "Đạt",
        ),
        5: (
            "Thuộc tính [Authorize(Roles = \"admin\")] chuyển tài khoản giao_vien về /Account/AccessDenied; Admin tự xóa tài khoản đang đăng nhập bị chặn với thông báo \"Không thể tự xóa tài khoản đang đăng nhập!\".",
            "Đạt",
        ),
    }

    for row_idx, (kq, tt) in b31_updates.items():
        replace_cell_text_preserving_style(t_b31.rows[row_idx].cells[4], kq)
        replace_cell_text_preserving_style(t_b31.rows[row_idx].cells[5], tt)

    b32_updates = {
        1: (
            "Các nút 1–3 bật ở trạng thái NHAP_DAU_VAO/DA_XAC_NHAN/XEP_THAT_BAI; nút 4 bật từ DA_XAC_NHAN; nút 5–6 bật ở LICH_NHAP/CHO_GV_XAC_NHAN; nút 7 chỉ bật khi DA_DUYET.",
            "Đạt",
        ),
        2: (
            "ValidatePreConditionsAsync trả về IsValid = false kèm danh sách lỗi cụ thể (thiếu GVCN, thiếu/trùng phân công, hoặc đặt tiết Chào cờ/Sinh hoạt lớp làm ô cấm) và không cho chốt đầu vào.",
            "Đạt",
        ),
        3: (
            "Bộ giải CP-SAT lưu đủ chi tiết vào thoi_khoa_bieu, chèn cố định tiết Chào cờ (T2 tiết 1) và Sinh hoạt lớp (T6 tiết cuối), chuyển BanTkb sang LICH_NHAP kèm báo cáo điểm phạt.",
            "Đạt",
        ),
        4: (
            "Bộ giải phát hiện trạng thái Infeasible, chuyển BanTkb sang XEP_THAT_BAI, ghi BaoCaoXepLich nêu rõ nguyên nhân vô nghiệm và trả về (false, BaoCaoXepLich, 0).",
            "Đạt",
        ),
    }

    for row_idx, (kq, tt) in b32_updates.items():
        replace_cell_text_preserving_style(t_b32.rows[row_idx].cells[4], kq)
        replace_cell_text_preserving_style(t_b32.rows[row_idx].cells[5], tt)

    updated_para = False
    new_intro = (
        "Các bảng dưới đây trình bày kịch bản và kết quả kiểm thử "
        "(đối chiếu trực tiếp theo luồng xử lý và ràng buộc trong mã nguồn hệ thống) "
        "cho phân hệ trọng tâm của Sprint 1."
    )
    for p in doc.paragraphs:
        txt = p.text.strip()
        if txt.startswith("Các bảng dưới đây trình bày kịch bản kiểm thử") or txt.startswith(
            "Các bảng dưới đây trình bày kịch bản và kết quả kiểm thử"
        ):
            ucm.replace_text_preserving_first_run_style(p, new_intro)
            updated_para = True
            break

    if not updated_para:
        raise RuntimeError("Không tìm thấy đoạn giới thiệu mục 3.3.3 để cập nhật.")

    doc.save(TARGET_DOCX)
    print("Updated Tables 9 & 11 and intro paragraph successfully.")


def main():
    fill_tables_and_para()

    for round_idx in (1, 2):
        total_p, cov_p, md_p, toc_items, fig_items, tbl_items = ucm.measure_pages_via_word()
        print(
            f"[Round {round_idx}] Total={total_p}, Cover={cov_p}, MoDau={md_p}, "
            f"TOC={len(toc_items)}, Figs={len(fig_items)}, Tbls={len(tbl_items)}"
        )
        ucm.rewrite_front_matter_lists(toc_items, fig_items, tbl_items)

    final_pages = ucm.final_save_and_export_pdf()
    print(f"Final DOCX saved and PDF exported ({final_pages} pages).")


if __name__ == "__main__":
    main()
