# Tool Cào Dữ Liệu TikTok BĐS (Bản Tách Riêng Độc Lập)

Bản đóng gói độc lập toàn bộ **Tool Cào TikTok** trong 1 file duy nhất (`Program.cs`), không phụ thuộc `NhaTot.Web` hay Database để chạy.

## Tính năng
- Chạy ngầm trình duyệt bằng **C# Playwright (`--headless=new`)**, không cần đăng nhập hay API bên thứ 3.
- Đọc trực tiếp **lời thoại tiếng Việt trong video (ASR WebVTT)**, chữ dán khung hình (`stickersOnItem`), chữ trên ảnh bìa / khung hình `.mp4` (OpenCV + Windows OCR) và giải mã SĐT chủ kênh.
- Đối chiếu giá **Tiêu đề vs. Nội dung trong video** (khớp thì giữ nguyên, tiêu đề thiếu giá thì lấy giá đọc từ trong video).
- Làm sạch địa chỉ chuẩn (`Số nhà/Ngõ/Lối/Xóm`, `Đường/Quốc lộ`, `Phường/Xã`, `Huyện/TP`), loại bỏ câu thoại thừa.
- Hỗ trợ **Mục tiêu `0` = Quét không giới hạn** nhờ tự động phân nhánh theo từng phường/xã/huyện của **Nghệ An** hoặc **Hà Tĩnh**.
- Xuất trực tiếp kết quả ra file **CSV (Excel)** hoặc **JSON**.

## Cách chạy
```powershell
dotnet run --project ToolCaoTikTok.csproj
```
Mở trình duyệt tại: **http://localhost:5090**
