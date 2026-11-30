---
name: nhatot-crawl-notify
description: Triển khai trọn luồng Nhà Tốt trong một phiên Antigravity, từ thay Apify bằng crawler C# tự vận hành đến ghép tin và gửi email cho người mua lẫn chủ tin bán.
---

# Thực hiện từ crawl đến giao email

Khi được gọi để triển khai, đọc [kế hoạch và ca nghiệm thu](references/PLAN.md), mở workspace chứa `NhaTot.sln` và thực hiện các mốc theo thứ tự phụ thuộc. Một lần gọi skill bao gồm sửa code, tích hợp, chạy kiểm thử, sửa lỗi có thể phục hồi và báo kết quả. Các mốc TV1–TV7 là trách nhiệm bàn giao cho nhóm, một agent có thể thực hiện tuần tự.

1. Đọc `git status`, diff của các tệp sắp sửa và các entrypoint được nêu trong kế hoạch. Tích hợp trên phần việc đang có ở Bẫy giá, gói dịch vụ và schema. Ghi nhận kết quả build ban đầu để phân biệt lỗi cũ với hồi quy.
2. Kiểm tra sớm các phụ thuộc ngoài gồm nguồn cho phép crawl, DB thử nghiệm, SMTP và hai hộp thư nghiệm thu do nhóm chỉ định. Lấy cấu hình từ môi trường hoặc user secrets. Khi thiếu một phụ thuộc, hoàn tất phần code và các kiểm thử độc lập trước, rồi báo chính xác bước live còn thiếu. Khi chạy lại skill, đọc trạng thái hiện có và tiếp tục từ bước chưa đạt.
3. Thực hiện cả hai chiều giao nhận trong kế hoạch. Nối thao tác **Quét ngay** và lịch tự động vào cùng worker. Giữ bước duyệt nội dung trong nghiệp vụ. Dùng ca email người mua và email chủ tin bán làm tiêu chuẩn xuyên suốt.
4. Chạy các kiểm thử bằng entrypoint thực của dự án. Với nguồn HTTP thử và SMTP cục bộ, đánh dấu kết quả là kiểm thử tích hợp. Chỉ ghi **đã nghiệm thu thực tế** khi đã đối chiếu URL nguồn và có bằng chứng nhận thư ở đúng hai hộp thư nghiệm thu. Trong phiên triển khai chỉ gửi thư thật đến các hộp thư thử đã được chỉ định. Khi vận hành, worker gửi cho tài khoản đã bật nhận email phù hợp.
5. Bàn giao một bảng gồm ca kiểm thử, kết quả, mã lượt quét, mã ghép, mã thư và thời gian đã đo. Che địa chỉ cá nhân, thông tin liên hệ và bí mật cấu hình. Nếu bị chặn, nêu dữ kiện còn cần và thao tác chạy tiếp. Không đánh dấu hoàn thành chỉ vì build thành công.
