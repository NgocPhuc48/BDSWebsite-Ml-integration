# Nhà Tốt · Kế hoạch từ nguồn tin đến hộp thư người mua và người bán

**Đích nghiệm thu ngày 04/12/2026.** Khi người dùng đã đóng trình duyệt, một tin bán phù hợp tạo email cho người mua đang bật Bẫy giá. Một bài tìm mua phù hợp tạo email cho chủ tin đang bán đã bật nhận nhu cầu mua. Hai email dẫn tới kết quả thuộc đúng tài khoản. Địa bàn đợt này là Nghệ An và Hà Tĩnh. Kênh gửi là email qua SMTP của nhóm.

## 1. Chuẩn bị và thay Apify

- TV1 ghi nhận trạng thái hiện tại của solution, đặc biệt phần thay đổi chưa commit ở `Program.cs`, Bẫy giá, gói dịch vụ và khởi tạo schema. Dùng DB thử riêng, lấy SQL Server làm môi trường nghiệm thu. Giữ tương thích khởi động với hai provider EF Core đang hỗ trợ.
- Rà dịch vụ, controller, view, JavaScript, cấu hình, test, solution và hướng dẫn chạy đang gọi Apify hoặc yêu cầu token. Chuyển các script SQL dùng chung từ `ToolCaoData/sql` về web và cập nhật EmbeddedResource trước khi gỡ dự án Blazor chuyên gọi Apify. Thay worker cũ và trang kết nối token bằng màn hình nguồn, lịch, **Quét ngay** và nhật ký. Cập nhật hướng dẫn và schema gốc ở thư mục cha của solution nếu workspace cho phép.
- Khi nâng cấp DB, giữ bài đã thu, URL gốc và lịch sử duyệt. Cho lịch dùng nhà cung cấp cũ về trạng thái ngừng. Tránh gửi mail hàng loạt từ dữ liệu lịch sử khi cài đặt. Đặt tên mới bằng tiếng Anh, dùng PascalCase cho kiểu và phương thức C#, camelCase cho biến và tham số. Giữ ánh xạ schema cũ khi đổi tên trong code.

## 2. Thu thập và duyệt

- TV2 xác minh một nguồn cho phép đọc định kỳ tại `www.nhatot.com` hoặc `batdongsan.com.vn`. Ghi lại trang danh mục/sitemap/feed thật, một URL tin thuộc địa bàn và căn cứ sử dụng. Hai tên miền là ứng viên. Nếu cả hai chưa dùng được, báo quản lý để chốt nguồn web được phép, đồng thời tiếp tục kiểm thử trên nguồn HTTP cục bộ.
- Worker C# dùng HttpClient trực tiếp với nguồn cấu hình, mặc định kiểm tra mỗi 5 phút trong giới hạn nguồn cho phép. Giới hạn vào tên miền nguồn đã duyệt cả khi chuyển hướng. Phát hiện URL mới từ danh mục, RSS hoặc sitemap, lấy JSON-LD hoặc trường HTML hiển thị. Khi nguồn yêu cầu đăng nhập/CAPTCHA, dừng lượt và ghi lý do. Với giới hạn tần suất, dùng thời gian chờ nguồn yêu cầu. Ghi số tin phát hiện, nhập, trùng, lỗi. HTTP 200 nhưng trang chi tiết thiếu nội dung phải hiện lỗi bóc tách.
- TV3 chuẩn hóa mã nguồn, mã tin hoặc URL chuẩn, tiêu đề, nội dung, thời điểm và dữ liệu giá/địa bàn. Upsert theo nguồn và mã tin ổn định hoặc URL chuẩn. Cùng bài đổi giá thì cập nhật, lưu dấu thay đổi và xét lại duyệt trước khi dùng nội dung mới. Chống trùng trong DB cả khi bấm quét cùng lúc với worker.
- Bài Facebook/TikTok do tác giả hoặc quản trị viên có quyền chia sẻ nhập qua biểu mẫu gồm nội dung và URL bài gốc. Lưu riêng lựa chọn của người mua về việc chia sẻ thông tin liên hệ. Hiển thị rõ xuất xứ bài do người dùng chia sẻ trong nhật ký.
- Tái sử dụng `RealEstateTextExtractor`, `CrawlExtractionService` và quy trình SocialBot. Phân biệt tin chào bán (OFFER) và bài tìm mua (DEMAND), bán và cho thuê, giá tổng, khoảng ngân sách, giá/m² và giá/tháng. Tra địa bàn theo danh mục trong DB. Cập nhật điều kiện duyệt và gợi ý đang giới hạn Facebook. Bài mơ hồ chờ duyệt. DEMAND có thể thiếu diện tích nếu tác giả không yêu cầu. Không dùng AI trả phí cho luồng lọc này.

## 3. Ghép hai chiều và gửi

| Người nhận | Khi nào xét ghép | Điều kiện và đích đến |
|---|---|---|
| Người mua | Mục tiêu Bẫy giá vừa kích hoạt hoặc tin bán vừa được duyệt | Mục tiêu còn hiệu lực, đúng loại BĐS, địa bàn và ngân sách. Dùng điểm tương đồng để xếp hạng sau khi kiểm tra điều kiện bắt buộc. Email ghi giá, lý do khớp và link kết quả trong mục tiêu. |
| Chủ tin bán | Tin bán được duyệt và bật nhận nhu cầu, hoặc DEMAND vừa được duyệt | Giá bán nằm trong ngân sách người mua, đúng loại và địa bàn, thỏa diện tích nếu có. Email gửi đến chủ của chính tin đó, kèm lý do khớp và link đến danh sách nhu cầu của tin. |

- TV4 nối các sự kiện trên với xử lý nền. Dùng lại mô hình mục tiêu, tin đăng và dữ liệu đã duyệt. Rà truy vấn cũ ở `BayGiaController` có thể trộn lead vào tin rao và bỏ qua bản ghi có JSON gốc. Bỏ số điện thoại điền sẵn và link trang chủ thay thế URL bài. Trang chủ tin bán kiểm tra quyền sở hữu ở máy chủ. Email chủ tin chỉ dẫn về kết quả, chi tiết liên hệ được hiển thị trên web theo lựa chọn chia sẻ.
- TV5 và TV6 nối hai luồng vào UI thật, gồm bật/tắt nhận email, danh sách kết quả và hủy mục tiêu hoặc đóng tin. Mặc định tài khoản cũ cần chủ động bật gửi. Tái sử dụng chính sách gói và ví đang áp dụng cho tạo mục tiêu.
- TV7 ghi kết quả ghép và yêu cầu gửi email trong cùng giao dịch. Đặt khóa duy nhất theo loại người nhận, tài khoản, mục tiêu hoặc tin bán, tin nguồn hoặc nhu cầu, và kênh. Worker có cơ chế nhận việc độc quyền, ghi Message-ID ổn định và kiểm tra quyền nhận ngay trước khi gửi. Thử lại có giới hạn với lỗi tạm thời đã xác định. Nếu SMTP có thể đã nhận thư nhưng worker mất kết nối trước xác nhận, lưu trạng thái cần đối soát, tránh gửi lại mù. Dùng biến môi trường hoặc user secrets cho máy chủ SMTP, cổng, TLS, người gửi và thông tin đăng nhập.
- Ghi giờ nhận nguồn, duyệt, tạo kết quả, SMTP chấp nhận và thời điểm thấy thư trong hộp thư nghiệm thu. Mục tiêu tối đa 10 phút từ thời điểm muộn hơn giữa việc hai phía đủ điều kiện và bật nhận, đến lúc nhận thư. Ghi riêng thời gian chờ nguồn và chờ duyệt.

## 4. Kiểm thử và bàn giao trong cùng phiên

Chạy từ thư mục chứa `NhaTot.sln`. Sau khi điều chỉnh các test cũ phụ thuộc Apify, chạy tối thiểu các lệnh sau cùng với bộ kiểm thử mới cho worker, ghép và giao thư.

```powershell
dotnet build NhaTot.sln
dotnet run --project tests/SetupChecks
dotnet run --project tests/ExtractionChecks
dotnet run --project tests/SocialBotViewChecks
dotnet run --project tests/BayGiaBindingChecks
```

| Ca | Điều kiện đạt |
|---|---|
| DB mới và nâng cấp | Khởi động được khi không có token. Khởi tạo lặp lại an toàn. Bài cũ và kết quả duyệt vẫn đọc được. Dấu vết mạng khi crawl chỉ tới nguồn đã cấu hình. |
| Người mua | Tạo mục tiêu bằng form, bật nhận thư rồi đóng trình duyệt. Worker phát hiện tin thật, quản trị viên duyệt, hộp thư người mua nhận đúng kết quả trong 10 phút. Kiểm tra cả thứ tự ngược khi tin đã có rồi mới tạo mục tiêu. |
| Người bán | Chủ tin bật nhận nhu cầu. Nhập bài tìm mua thật có URL gốc và duyệt. Hộp thư chủ tin nhận đúng kết quả trong 10 phút. Tài khoản khác không mở được trang kết quả qua URL đó. Kiểm tra thêm thứ tự nhu cầu có trước tin bán. |
| Lọc sai và hủy | Tin vượt ngân sách, sai loại/địa bàn, bài chưa duyệt, mục tiêu hủy, tin bán đóng hoặc người nhận tắt email đều không tạo lần gửi thành công. Bài thiếu điện thoại vẫn hiển thị trung thực. |
| Quét lặp và lỗi gửi | Quét hai lần, chạy lịch cùng nút quét và khởi động lại khi có việc chờ. Mỗi kết quả chỉ tạo một yêu cầu gửi. Kiểm tra riêng lỗi SMTP tạm thời và kết quả gửi chưa xác định. |

**Mốc cho nhóm 7 người.** TV1 chốt staging và tích hợp, TV2 xác minh nguồn trước trưa 30/11, TV3 bàn giao parser và biểu mẫu bài MXH ngày 01/12. TV4 bàn giao worker, TV5 luồng người mua, TV6 luồng chủ tin ngày 02/12. TV7 kiểm tra SMTP từ 30/11, chạy cả hai ca thật ngày 03/12 để nghiệm thu ngày 04/12. Trong một lần gọi Antigravity, thực hiện liên tục các phần việc đã đủ điều kiện. Các mốc ngày dùng cho báo cáo của nhóm.

Đầu mỗi buổi trưởng nhóm báo nhân sự, số ca nghiệm thu đã đạt trên tổng số ca, bằng chứng, điểm đang vướng và ngày dự kiến xong. Thành viên tự commit phần thay đổi trong ngày. Bàn giao tách rõ kết quả kiểm thử cục bộ, lần chạy staging và bằng chứng giao nhận thực tế cho từng vai trò.
