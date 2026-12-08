# CHƯƠNG 1. MÔ TẢ BÀI TOÁN QUẢN LÝ HỌC SINH TIỂU HỌC

Công tác quản lý học sinh tại trường tiểu học bao gồm nhiều nghiệp vụ liên kết chặt chẽ từ khâu thiết lập niên khóa, tổ chức lớp học, phân công giảng dạy cho đến theo dõi chuyên cần và đánh giá kết quả học tập của từng học sinh. Chương 1 tập trung mô tả bối cảnh chung của bài toán quản lý học sinh tiểu học theo phương pháp truyền thống khi chưa có hệ thống phần mềm hỗ trợ, phân tích chi tiết quy trình nghiệp vụ thủ công qua từng nhóm thông tin, đồng thời giới thiệu một số ứng dụng quản lý giáo dục hiện có trên thị trường. Từ cơ sở đó, chương này xác định đầy đủ các yêu cầu chức năng và yêu cầu phi chức năng làm tiền đề cho giai đoạn phân tích và thiết kế hệ thống ở Chương 2.

## 1.1. Mô tả tổng quan bài toán

Tại các trường tiểu học, công tác quản lý học vụ và theo dõi quá trình học tập của học sinh diễn ra liên tục trong suốt năm học với số lượng hồ sơ lớn và nhiều bên liên quan cùng phối hợp. Khi chưa có hệ thống phần mềm chuyên biệt, phần lớn công việc từ quản lý danh mục năm học, học kỳ, khối lớp, môn học đến lập danh sách lớp, hồ sơ học sinh, phân công giáo viên, xếp thời khóa biểu và điểm danh hằng ngày đều được thực hiện thủ công thông qua sổ sách giấy, biểu mẫu in sẵn hoặc các tệp bảng tính Excel lưu trữ cục bộ trên từng máy tính cá nhân.

Phương thức quản lý thủ công đòi hỏi bộ phận giáo vụ và giáo viên phải ghi chép, sao chép lại cùng một thông tin ở nhiều loại sổ khác nhau như sổ đăng bộ, sổ chủ nhiệm, bảng phân công giảng dạy và sổ theo dõi chuyên cần. Khi có sự thay đổi về sĩ số, chuyển lớp, điều chỉnh giáo viên chủ nhiệm hoặc thay đổi lịch dạy, người phụ trách phải dò tìm và cập nhật thủ công trên nhiều tài liệu riêng lẻ, dễ dẫn đến tình trạng dữ liệu không đồng nhất, sai lệch hoặc thất lạc.

Bên cạnh đó, việc lập thời khóa biểu thủ công cho nhiều lớp học với các ràng buộc về số tiết quy định theo từng khối, thời gian bận của giáo viên và tránh trùng lịch giảng dạy thường tốn nhiều công sức và dễ phát sinh xung đột. Công tác tổng hợp chuyên cần cuối tháng, cuối kỳ từ sổ giấy của từng lớp cũng mất nhiều thời gian thống kê, khó phát hiện kịp thời các trường hợp học sinh nghỉ học nhiều buổi để phối hợp với gia đình. Những hạn chế này đặt ra nhu cầu cấp thiết phải xây dựng một hệ thống quản lý tập trung, thống nhất và tự động hóa các nghiệp vụ trọng tâm cho nhà trường.

## 1.2. Tìm hiểu bài toán quản lý học sinh tiểu học

Các nội dung dưới đây trình bày quy trình nghiệp vụ quản lý học sinh tiểu học dưới dạng mô tả nghiệp vụ tham khảo theo phương thức thủ công (sổ sách giấy và bảng tính Excel) trước khi áp dụng hệ thống phần mềm mới.

### 1.2.1. Mô tả thông tin người dùng

Trong môi trường quản lý truyền thống của nhà trường, các đối tượng tham gia vào quy trình xử lý và tra cứu thông tin bao gồm cán bộ quản lý/giáo vụ (quản trị viên), giáo viên (giáo viên chủ nhiệm và giáo viên bộ môn) và phụ huynh học sinh. Mỗi nhóm người dùng có trách nhiệm và phạm vi tiếp cận hồ sơ khác nhau nhằm bảo đảm trật tự quản lý và tính bảo mật thông tin học sinh.

- Thông tin cần quản lý: Họ và tên, chức vụ hoặc vai trò công tác (ban giám hiệu, giáo vụ, giáo viên chủ nhiệm, giáo viên bộ môn, phụ huynh), số điện thoại liên hệ, địa chỉ thư điện tử, đơn vị lớp phụ trách hoặc thông tin học sinh liên kết.
- Bộ phận phụ trách: Bộ phận hành chính – giáo vụ chịu trách nhiệm lập danh sách nhân sự, lưu trữ thông tin liên hệ của giáo viên và sổ liên lạc phụ huynh đầu mỗi năm học.
- Cách thu thập và lưu trữ: Thông tin được thu thập từ hồ sơ viên chức và phiếu thông tin học sinh do gia đình nộp đầu năm, sau đó tổng hợp vào sổ danh bạ hoặc tệp Excel quản lý nhân sự và liên lạc của nhà trường.
- Cách kiểm tra, đối chiếu và cập nhật: Khi có giáo viên mới chuyển đến, nghỉ công tác hoặc phụ huynh thay đổi số điện thoại liên hệ, giáo viên chủ nhiệm ghi nhận và báo lại bộ phận giáo vụ để chỉnh sửa trên bảng danh sách chung.
- Cách tổng hợp và khó khăn: Việc lưu trữ phân tán trên nhiều tệp danh bạ khiến việc kiểm soát ai được phép xem hoặc chỉnh sửa hồ sơ lớp nào gặp nhiều trở ngại, dễ lộ thông tin liên hệ hoặc phát sinh nhầm lẫn khi gửi thông báo cho phụ huynh.

[TABLE: Bảng 1.1. Biểu mẫu tham khảo danh sách thông tin người dùng và phạm vi phụ trách]
| STT | Họ và tên | Vai trò công tác | Số điện thoại | Thư điện tử | Phạm vi phụ trách |
| --- | --- | --- | --- | --- | --- |
| 1 | Nguyễn Văn A | Giáo vụ / Quản trị | 0912xxxxxx | giaovu@truong.edu.vn | Toàn trường |
| 2 | Trần Thị B | Giáo viên chủ nhiệm | 0987xxxxxx | tranb@truong.edu.vn | Lớp 1A |
| 3 | Lê Văn C | Phụ huynh học sinh | 0905xxxxxx | lec@gmail.com | Học sinh Lê Minh D |

### 1.2.2. Mô tả thông tin năm học

Thông tin năm học đóng vai trò mốc thời gian gốc để tổ chức toàn bộ hồ sơ lớp học, phân công giảng dạy và kết quả học tập theo từng niên khóa.

- Thông tin cần quản lý: Tên năm học (ví dụ 2026 - 2027), học kỳ hiện hành trong năm và trạng thái đang áp dụng hay đã kết thúc (đóng sổ).
- Bộ phận phụ trách: Ban giám hiệu và bộ phận giáo vụ xác lập kế hoạch năm học trước khi khai giảng.
- Cách thu thập, lưu trữ và cập nhật: Dựa trên khung kế hoạch thời gian năm học của Sở/Phòng Giáo dục và Đào tạo, bộ phận giáo vụ ghi nhận các niên khóa vào sổ kế hoạch năm học và các thư mục lưu trữ trên máy tính theo cấu trúc tương tự như Bảng 1.1, trong đó thay thế các cột thông tin nhân sự bằng tên năm học, học kỳ hiện tại và tình trạng mở hoặc khóa lưu trữ.
- Khó khăn thủ công: Khi chuyển sang năm học mới, việc tách biệt thư mục hồ sơ năm cũ và năm mới bằng tay dễ dẫn đến nhầm lẫn phiên bản tệp hoặc chỉnh sửa nhầm dữ liệu của niên khóa đã kết thúc.

### 1.2.3. Mô tả thông tin học kỳ

Mỗi năm học tiểu học được chia thành hai học kỳ (Học kỳ I và Học kỳ II) để phân bổ kế hoạch dạy học và các đợt đánh giá định kỳ.

- Thông tin cần quản lý: Năm học trực thuộc, số thứ tự học kỳ (1 hoặc 2), ngày bắt đầu và ngày kết thúc của từng học kỳ.
- Bộ phận phụ trách: Bộ phận chuyên môn và giáo vụ thiết lập mốc thời gian học kỳ theo khung kế hoạch năm học.
- Cách thu thập, lưu trữ, đối chiếu: Thông tin ngày bắt đầu và kết thúc học kỳ được ghi trong quyết định kế hoạch năm học và sổ theo dõi chuyên môn, dùng làm căn cứ xác định phạm vi hiệu lực của phân công giảng dạy và thời khóa biểu.
- Khó khăn thủ công: Nếu có điều chỉnh lịch nghỉ lễ hoặc kéo dài học kỳ, bộ phận giáo vụ phải thông báo thủ công và rà soát lại toàn bộ lịch dạy đang áp dụng trên giấy.

### 1.2.4. Mô tả thông tin khối lớp

Bậc tiểu học gồm năm khối lớp từ Khối 1 đến Khối 5, làm cơ sở phân chia chương trình môn học và biên chế lớp học.

- Thông tin cần quản lý: Số khối (từ 1 đến 5), danh sách các lớp trực thuộc và số tiết quy định theo từng môn học của khối.
- Bộ phận phụ trách: Bộ phận chuyên môn và giáo vụ.
- Cách thu thập, lưu trữ và cập nhật: Danh mục khối lớp và định mức tiết chuẩn theo khối được tổng hợp từ chương trình giáo dục phổ thông vào bảng kế hoạch chuyên môn bằng Excel.
- Khó khăn thủ công: Việc tra cứu đối chiếu thủ công xem mỗi khối có bao nhiêu lớp và định mức từng môn là bao nhiêu tiết dễ sai sót khi tổng hợp số liệu toàn trường.

### 1.2.5. Mô tả thông tin môn học

Môn học là đơn vị kiến thức cốt lõi trong chương trình tiểu học, gắn liền với quy định đánh giá theo Thông tư 27/2020/TT-BGDĐT.

- Thông tin cần quản lý: Tên môn học (Toán, Tiếng Việt, Đạo đức, Ngoại ngữ, Tin học, Giáo dục thể chất, Hoạt động trải nghiệm, ...), hình thức đánh giá (môn học đánh giá bằng điểm số kết hợp nhận xét hoặc môn học chỉ đánh giá bằng nhận xét) và số tiết học theo khối.
- Bộ phận phụ trách: Bộ phận chuyên môn nhà trường.
- Cách lưu trữ và đối chiếu: Danh mục môn học được ghi chép trong kế hoạch giáo dục nhà trường và sử dụng thống nhất khi lập bảng phân công giảng dạy, thời khóa biểu và bảng tổng hợp đánh giá.
- Khó khăn thủ công: Khi tạo biểu mẫu điểm hoặc kiểm tra phân công bằng Excel, giáo vụ phải tự phân loại lại môn nào có bài kiểm tra định kỳ bằng điểm số và môn nào chỉ ghi nhận mức độ hoàn thành, rất dễ nhầm lẫn.

### 1.2.6. Mô tả thông tin lớp học

Lớp học là đơn vị tổ chức học tập trực tiếp của học sinh theo từng khối và năm học, gắn với trách nhiệm quản lý của một giáo viên chủ nhiệm.

- Thông tin cần quản lý: Tên lớp (ví dụ 1A, 1B, 2A, ...), khối lớp, năm học, giáo viên chủ nhiệm phụ trách và sĩ số học sinh thực tế.
- Bộ phận phụ trách: Ban giám hiệu phân công giáo viên chủ nhiệm; bộ phận giáo vụ lập danh sách lớp đầu năm.
- Cách thu thập, lưu trữ và cập nhật: Danh sách lớp được lập vào sổ chủ nhiệm và tệp Excel quản lý lớp học. Khi có điều chỉnh giáo viên chủ nhiệm hoặc tiếp nhận học sinh chuyển đến, bộ phận giáo vụ phải gạch xóa hoặc sửa trực tiếp trên sổ lớp và thông báo cho các giáo viên liên quan.
- Khó khăn thủ công: Nếu không kiểm tra kỹ khi lập nhiều tệp danh sách riêng lẻ, có thể xảy ra tình trạng trùng tên lớp trong cùng một năm học hoặc chưa cập nhật kịp thời khi thay đổi giáo viên chủ nhiệm.

[TABLE: Bảng 1.2. Biểu mẫu tham khảo danh sách lớp học]
| STT | Tên lớp | Khối lớp | Năm học | Giáo viên chủ nhiệm | Sĩ số |
| --- | --- | --- | --- | --- | --- |
| 1 | 1A | Khối 1 | 2026 - 2027 | Nguyễn Thị Lan | 32 |
| 2 | 1B | Khối 1 | 2026 - 2027 | Trần Văn Hùng | 31 |
| 3 | 2A | Khối 2 | 2026 - 2027 | Lê Thị Mai | 34 |

### 1.2.7. Mô tả thông tin học sinh

Hồ sơ học sinh là dữ liệu trung tâm của nhà trường, phục vụ công tác xếp lớp, theo dõi chuyên cần, đánh giá học tập và liên lạc với phụ huynh.

- Thông tin cần quản lý: Mã học sinh, họ và tên, ngày sinh, giới tính, lớp học hiện tại, trạng thái học tập (đang học, chuyển trường, nghỉ học) và thông tin phụ huynh liên kết.
- Bộ phận phụ trách: Bộ phận giáo vụ phối hợp với giáo viên chủ nhiệm các lớp.
- Cách thu thập, lưu trữ và cập nhật: Đầu năm học hoặc khi tiếp nhận học sinh tuyển sinh đầu cấp, phụ huynh nộp hồ sơ giấy; giáo vụ cấp mã học sinh và nhập vào sổ đăng bộ cùng bảng Excel danh sách học sinh theo lớp. Khi học sinh chuyển lớp hoặc nghỉ học, giáo vụ phải cập nhật trạng thái và ghi chú ngày chuyển để giữ lại lịch sử phục vụ tra cứu về sau.
- Khó khăn thủ công: Tìm kiếm một học sinh theo mã hoặc họ tên trên hàng chục trang tính Excel của các lớp khác nhau mất nhiều thời gian; việc xóa nhầm dòng dữ liệu học sinh đã nghỉ học có thể làm mất dấu vết điểm danh và đánh giá trước đó.

[TABLE: Bảng 1.3. Biểu mẫu tham khảo hồ sơ học sinh]
| STT | Mã học sinh | Họ và tên | Ngày sinh | Giới tính | Lớp hiện tại | Trạng thái học |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | HS26001 | Nguyễn An Bình | 15/05/2020 | Nam | 1A | Đang học |
| 2 | HS26002 | Trần Bảo Ngọc | 20/08/2020 | Nữ | 1A | Đang học |
| 3 | HS26003 | Lê Minh Khôi | 03/11/2019 | Nam | 2A | Đang học |

### 1.2.8. Mô tả thông tin giáo viên

Quản lý thông tin giáo viên giúp nhà trường nắm rõ đội ngũ giảng dạy, năng lực chuyên môn và phân công công tác chủ nhiệm, giảng dạy hợp lý.

- Thông tin cần quản lý: Họ và tên giáo viên, số căn cước công dân (CCCD), số điện thoại, thư điện tử, các môn học đảm nhiệm theo chuyên môn và lớp đang chủ nhiệm (nếu có).
- Bộ phận phụ trách: Bộ phận tổ chức – hành chính và chuyên môn nhà trường.
- Cách thu thập, lưu trữ và cập nhật: Thông tin được lưu trữ trong hồ sơ nhân sự và bảng Excel danh sách cán bộ giáo viên theo cấu trúc tương tự như Bảng 1.3, thay thế mã học sinh, ngày sinh và trạng thái học bằng số CCCD, thông tin liên hệ và danh sách môn chuyên môn phụ trách.
- Khó khăn thủ công: Khi phân công giảng dạy cho nhiều lớp, bộ phận chuyên môn phải tra cứu thủ công xem giáo viên nào có chuyên môn phù hợp với từng môn (đặc biệt các môn chuyên biệt như Tiếng Anh, Tin học, Âm nhạc, Mỹ thuật, Giáo dục thể chất) và đang chủ nhiệm lớp nào để tránh quá tải.

### 1.2.9. Mô tả công tác lập thời khóa biểu

Lập thời khóa biểu là một trong những công việc phức tạp nhất ở trường tiểu học vì phải bảo đảm đúng số tiết chuẩn của từng môn theo học kỳ, tuân thủ khung giờ học sáng – chiều và không để xảy ra chồng chéo lịch dạy của giáo viên.

- Thông tin cần quản lý: Bảng phân công giảng dạy (giáo viên, lớp, môn, số tiết/tuần, thời gian hiệu lực), khung tiết học các ngày từ thứ Hai đến thứ Sáu (buổi sáng và buổi chiều), các tiết cố định toàn trường (Chào cờ đầu tuần, Sinh hoạt lớp cuối tuần), lịch bận cá nhân của giáo viên và các bản dự thảo thời khóa biểu qua từng lần điều chỉnh.
- Bộ phận phụ trách: Ban giám hiệu và tổ chuyên môn phụ trách xếp thời khóa biểu; giáo viên kiểm tra lịch dạy dự kiến; phụ huynh theo dõi lịch học chính thức của con.
- Cách thực hiện thủ công: Người xếp lịch thường sử dụng bảng Excel lớn hoặc thẻ từ trên bảng vật lý để xếp từng tiết cho từng lớp. Sau khi xếp xong bản nháp, bản lịch được gửi qua nhóm trao đổi hoặc dán tại văn phòng để giáo viên kiểm tra xem có bị trùng giờ dạy giữa hai lớp, trùng giờ bận hay vượt quá số tiết quy định trong ngày hay không. Nếu có phản hồi cần sửa, người xếp lịch phải dời nhiều ô liên hoàn và dò lại toàn bộ bảng để bảo đảm không phát sinh xung đột mới.
- Khó khăn thủ công: Dễ xảy ra lỗi trùng tiết giáo viên dạy cùng lúc ở hai lớp, sai định mức tiết/tuần của môn học, mất rất nhiều thời gian khi chỉ thay đổi một phân công giảng dạy hoặc cập nhật giờ bận của giáo viên, đồng thời khó lưu vết các phiên bản thời khóa biểu qua nhiều giai đoạn áp dụng trong học kỳ.

### 1.2.10. Mô tả công tác quản lý chuyên cần

Theo dõi chuyên cần hằng ngày giúp giáo viên chủ nhiệm và nhà trường nắm bắt tình hình đi học của học sinh, kịp thời phát hiện học sinh vắng mặt không lý do.

- Thông tin cần quản lý: Ngày điểm danh, lớp học, danh sách học sinh của lớp, trạng thái chuyên cần trong ngày (có mặt, nghỉ có phép, nghỉ không phép), lý do hoặc ghi chú xin nghỉ từ phụ huynh và người ghi nhận.
- Bộ phận phụ trách: Giáo viên chủ nhiệm trực tiếp điểm danh đầu buổi học hằng ngày; ban giám hiệu/giáo vụ giám sát tình hình chuyên cần toàn trường; phụ huynh thông báo xin phép khi con nghỉ học.
- Cách thu thập, lưu trữ và tổng hợp: Mỗi sáng, giáo viên chủ nhiệm điểm danh vào sổ đầu bài hoặc sổ điểm danh giấy của lớp (theo mẫu như Bảng 1.4). Phụ huynh xin nghỉ cho con thông qua tin nhắn hoặc gọi điện trực tiếp cho giáo viên. Cuối tháng, giáo viên chủ nhiệm tự cộng số buổi có mặt, có phép, không phép của từng em rồi nộp báo cáo tổng hợp về cho bộ phận giáo vụ ghép thành báo cáo toàn trường.
- Khó khăn thủ công: Dễ thất lạc tin nhắn xin phép của phụ huynh; giáo viên phải mất thời gian cộng tay cuối tháng; ban giám hiệu khó nắm bắt tức thời tình trạng lớp nào chưa điểm danh trong ngày hoặc học sinh nào nghỉ không phép nhiều buổi liên tiếp.

[TABLE: Bảng 1.4. Biểu mẫu tham khảo sổ theo dõi chuyên cần theo ngày]
| STT | Mã học sinh | Họ và tên | Ngày 21/11 | Ngày 22/11 | Ngày 23/11 | Tổng có mặt | Tổng nghỉ có phép | Tổng không phép |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | HS26001 | Nguyễn An Bình | Có mặt | Có mặt | Có mặt | 3 | 0 | 0 |
| 2 | HS26002 | Trần Bảo Ngọc | Có mặt | Có phép | Có mặt | 2 | 1 | 0 |
| 3 | HS26003 | Lê Minh Khôi | Có mặt | Không phép | Có mặt | 2 | 0 | 1 |

### 1.2.11. Mô tả công tác quản lý điểm

Công tác quản lý điểm và đánh giá môn học tại trường tiểu học thực hiện theo quy định của Thông tư 27/2020/TT-BGDĐT, kết hợp giữa đánh giá thường xuyên bằng nhận xét và đánh giá định kỳ bằng điểm số đối với các môn có bài kiểm tra định kỳ.

- Thông tin cần quản lý: Học sinh, lớp học, môn học, học kỳ, điểm kiểm tra giữa kỳ (nếu môn và khối có quy định), điểm kiểm tra cuối kỳ, mức đạt được (Hoàn thành tốt, Hoàn thành, Chưa hoàn thành) và lời nhận xét của giáo viên.
- Bộ phận phụ trách: Giáo viên trực tiếp giảng dạy môn học nhập kết quả; giáo viên chủ nhiệm và ban giám hiệu theo dõi tiến độ hoàn thành trước khi khóa sổ.
- Cách thực hiện thủ công: Giáo viên ghi chép điểm và nhận xét vào sổ theo dõi đánh giá học sinh hoặc tệp Excel riêng của từng môn, sau đó chuyển cho giáo viên chủ nhiệm tổng hợp vào học bạ cuối kỳ.
- Khó khăn thủ công: Dễ nhập nhầm cột điểm hoặc sai quy định làm tròn, khó kiểm soát việc khóa sổ sau thời hạn quy định và tốn công sao chép lại kết quả để gửi thông báo cho từng phụ huynh.

### 1.2.12. Mô tả công tác tổng kết điểm

Vào cuối học kỳ và cuối năm học, giáo viên chủ nhiệm thực hiện đánh giá tổng hợp về năng lực, phẩm chất và kết quả rèn luyện để xác định kết quả cuối năm cũng như đề xuất khen thưởng cho học sinh.

- Thông tin cần quản lý: Mức đánh giá ba năng lực chung (Tự chủ và tự học, Giao tiếp và hợp tác, Giải quyết vấn đề và sáng tạo), năm phẩm chất chủ yếu (Yêu nước, Nhân ái, Chăm chỉ, Trung thực, Trách nhiệm), kết quả xếp loại cuối năm (Hoàn thành xuất sắc, Hoàn thành tốt, Hoàn thành, Chưa hoàn thành) và gợi ý khen thưởng.
- Bộ phận phụ trách: Giáo viên chủ nhiệm chủ trì phối hợp với các giáo viên bộ môn trình ban giám hiệu xét duyệt.
- Khó khăn thủ công: Tổng hợp thủ công từ nhiều bảng đánh giá môn học và nhận xét riêng lẻ dễ dẫn đến sai sót khi xét điều kiện hoàn thành hoặc đề xuất khen thưởng cuối năm.

### 1.2.13. Mô tả công tác thống kê

Công tác thống kê phục vụ nhu cầu báo cáo định kỳ của nhà trường về quy mô học sinh, tỷ lệ chuyên cần, chất lượng giáo dục giữa năm và cuối năm học.

- Thông tin cần quản lý: Số lượng học sinh theo từng khối/lớp, số lượng giáo viên, tỷ lệ chuyên cần theo lớp và học sinh, thống kê kết quả đánh giá môn học, xếp loại năng lực – phẩm chất và khen thưởng.
- Bộ phận phụ trách: Ban giám hiệu và bộ phận giáo vụ tổng hợp số liệu từ các sổ báo cáo của giáo viên chủ nhiệm.
- Khó khăn thủ công: Khi cần số liệu nhanh theo từng khoảng thời gian hoặc theo từng khối lớp, bộ phận giáo vụ phải thu thập và cộng dồn thủ công từ nhiều bảng tính khác nhau, tốn nhiều thời gian và dễ sai lệch số liệu.

## 1.3. Một số ứng dụng liên quan đến đề tài

Trước khi thiết kế hệ thống mới, nhóm chúng em đã tìm hiểu một số phần mềm và nền tảng quản lý trường học đang được sử dụng phổ biến tại Việt Nam để tham khảo cách tổ chức nghiệp vụ và giao diện sử dụng:

- **Hệ sinh thái giáo dục thông minh vnEdu (VNPT)**: Là nền tảng quản lý giáo dục trực tuyến do Tập đoàn Bưu chính Viễn thông Việt Nam phát triển, cung cấp các phân hệ quản lý hồ sơ học sinh, sổ điểm điện tử theo Thông tư 27, điểm danh chuyên cần, thời khóa biểu và cổng thông tin kết nối phụ huynh. Hệ thống cho thấy ưu điểm ở việc phân tách rõ không gian làm việc của nhà trường, giáo viên và sổ liên lạc phụ huynh (nguồn: https://vnedu.vn).
- **Hệ thống quản lý nhà trường SMAS (Viettel)**: Là giải pháp phần mềm quản lý nhà trường của Tập đoàn Viettel, hỗ trợ quản lý danh mục năm học, học kỳ, lớp học, hồ sơ giáo viên, học sinh, xếp lịch giảng dạy và theo dõi chuyên cần hằng ngày. Điểm đáng tham khảo từ SMAS là cách bố trí bộ lọc dữ liệu theo niên khóa, khối lớp và lớp học ngay đầu mỗi trang danh sách để thao tác tra cứu nhanh chóng (nguồn: https://smas.edu.vn).
- **Phần mềm quản lý trường học MISA EMIS**: Là nền tảng quản trị trường học của Công ty Cổ phần MISA, tích hợp quản lý học sinh, giảng dạy, thời khóa biểu, điểm danh và xuất báo cáo thống kê phục vụ công tác báo cáo giáo dục. Giao diện dạng bảng kết hợp thanh điều hướng bên trái và thẻ thống kê tổng quan là kinh nghiệm thiết thực cho việc thiết kế giao diện quản trị (nguồn: https://amis.misa.vn/emis).

Thông qua việc tham khảo các nền tảng trên, nhóm chúng em định hướng xây dựng một hệ thống gọn nhẹ, phù hợp đặc thù trường tiểu học, tập trung vào tính chặt chẽ của dữ liệu liên thông, tự động hóa xếp thời khóa biểu theo ràng buộc và hỗ trợ theo dõi chuyên cần thuận tiện cho cả giáo viên, quản trị viên và phụ huynh.

## 1.4. Các yêu cầu của hệ thống mới

### 1.4.1. Yêu cầu chức năng

Hệ thống mới được thiết kế phục vụ ba nhóm tác nhân chính là **Quản trị viên**, **Giáo viên** (gồm giáo viên chủ nhiệm và giáo viên bộ môn) và **Phụ huynh** (học sinh tiểu học không có tài khoản đăng nhập riêng mà được phụ huynh theo dõi thông qua liên kết hồ sơ). Bảng 1.5 trình bày danh sách yêu cầu chức năng của hệ thống, phân biệt rõ các chức năng thuộc phạm vi triển khai đến hết Sprint 4 và các chức năng dự kiến hoàn thiện ở các Sprint tiếp theo.

[TABLE: Bảng 1.5. Yêu cầu chức năng của hệ thống quản lý học sinh tiểu học]
| STT | Nội dung yêu cầu | Mô tả |
| --- | --- | --- |
| **1. GIAO DIỆN QUẢN TRỊ VIÊN** | | |
| 1.1 | Đăng nhập và đăng xuất (Sprint 1) | Cho phép quản trị viên đăng nhập vào phân hệ quản trị bằng tài khoản được cấp quyền và đăng xuất an toàn khỏi phiên làm việc. |
| 1.2 | Quản lý tài khoản và phân quyền (Sprint 1) | Xem danh sách, thêm mới, chỉnh sửa thông tin, khóa/mở khóa, phân vai trò (`admin`, `giao_vien`, `phu_huynh`) và xóa tài khoản khi không vướng ràng buộc liên kết. |
| 1.3 | Quản lý năm học và học kỳ (Sprint 1) | Xem danh sách, thêm mới, chỉnh sửa, khóa/mở khóa và xóa năm học; tự động khởi tạo bản ghi học kỳ và 35 khung tiết chuẩn (Thứ 2–6, Sáng 4 tiết, Chiều 3 tiết) khi tạo hoặc cập nhật năm học. |
| 1.4 | Quản lý khối lớp (Sprint 1) | Xem, thêm mới, chỉnh sửa và xóa danh mục khối lớp bậc tiểu học (từ Khối 1 đến Khối 5), kiểm tra trùng và ràng buộc dữ liệu liên kết. |
| 1.5 | Quản lý môn học (Sprint 1) | Xem, thêm mới, chỉnh sửa và xóa danh mục môn học kèm hình thức đánh giá theo Thông tư 27 (`diem_nhan_xet` hoặc `chi_nhan_xet`). |
| 1.6 | Quản lý lớp học (Sprint 2) | Xem, lọc theo năm học và khối lớp, thêm mới, chỉnh sửa thông tin lớp học, phân công giáo viên chủ nhiệm và xóa lớp khi không có dữ liệu ràng buộc. |
| 1.7 | Quản lý học sinh (Sprint 2) | Xem, tìm kiếm theo mã/tên, lọc theo năm học, khối, lớp và trạng thái học; thêm mới, chỉnh sửa, phân lớp và xóa mềm hồ sơ học sinh. |
| 1.8 | Quản lý giáo viên (Sprint 2) | Xem, tìm kiếm theo tên/CCCD/liên hệ/chuyên môn; thêm mới giáo viên kèm tạo tự động tài khoản đăng nhập và chuyên môn giảng dạy; cập nhật hồ sơ, đặt lại mật khẩu về mặc định và xóa giáo viên khi không còn ràng buộc. |
| 1.9 | Quản lý phân công giảng dạy (Sprint 3) | Xem tổng quan và lọc phân công theo học kỳ, lớp, giáo viên, môn học; thêm mới, chỉnh sửa và xóa phân công giảng dạy kèm số tiết/tuần và thời gian hiệu lực. |
| 1.10 | Lập, xếp tự động và công bố thời khóa biểu (Sprint 3) | Tạo phiên bản TKB theo học kỳ, thiết lập cấu hình đợt xếp, kiểm tra điều kiện đầu vào, chốt bản chụp bất biến, chạy bộ giải xếp TKB tự động, tinh chỉnh kéo thả tiết nháp, gửi giáo viên xác nhận, duyệt và công bố TKB chính thức. |
| 1.11 | Giám sát và thống kê chuyên cần (Sprint 4) | Theo dõi tình hình điểm danh theo ngày của toàn trường và từng lớp, xem thống kê chuyên cần theo khoảng thời gian, tra cứu lịch sử điểm danh và xuất báo cáo định dạng CSV. |
| 1.12 | Quản lý điểm, tổng kết điểm và thống kê tổng hợp (Dự kiến Sprint 5–6) | Theo dõi tiến độ nhập điểm, khóa sổ đánh giá định kỳ, tổng hợp kết quả cuối năm và thống kê tổng hợp toàn trường ở các giai đoạn tiếp theo. |
| **2. GIAO DIỆN GIÁO VIÊN** | | |
| 2.1 | Đăng nhập và xem tổng quan nghiệp vụ (Sprint 1–2) | Đăng nhập bằng tài khoản giáo viên; xem danh sách lớp chủ nhiệm, lớp giảng dạy, danh sách học sinh phụ trách và danh sách phân công giảng dạy của bản thân. |
| 2.2 | Xem và phản hồi thời khóa biểu (Sprint 3) | Xem các bản TKB nháp được gửi lấy ý kiến để xác nhận đồng ý hoặc gửi yêu cầu điều chỉnh; tra cứu TKB giảng dạy chính thức đã công bố. |
| 2.3 | Điểm danh và thống kê chuyên cần lớp (Sprint 4) | Giáo viên chủ nhiệm thực hiện điểm danh từng học sinh, điểm danh nhanh cả lớp hoặc hủy bản ghi điểm danh theo ngày (chặn ngày tương lai); xem thống kê tỷ lệ chuyên cần và cảnh báo vắng học của lớp. |
| 2.4 | Nhập đánh giá môn học và tổng kết (Dự kiến Sprint 5–6) | Nhập điểm giữa kỳ, cuối kỳ, mức đánh giá và nhận xét môn học theo Thông tư 27, chốt sổ đánh giá và tổng kết cuối năm ở các Sprint sau. |
| **3. GIAO DIỆN PHỤ HUYNH** | | |
| 3.1 | Đăng nhập và xem hồ sơ con (Sprint 1–2) | Đăng nhập bằng tài khoản phụ huynh; xem thông tin các con được liên kết gồm lớp học hiện tại, năm học và giáo viên chủ nhiệm. |
| 3.2 | Xem thời khóa biểu của con (Sprint 3) | Tra cứu bảng thời khóa biểu chính thức đã được công bố của lớp con đang theo học. |
| 3.3 | Theo dõi chuyên cần và gửi đơn xin nghỉ (Sprint 4) | Xem thống kê và lịch sử điểm danh của con theo từng tháng/năm; gửi đơn xin nghỉ học cho ngày hiện tại hoặc tương lai tới giáo viên chủ nhiệm. |
| 3.4 | Xem bảng điểm và đánh giá tổng hợp (Dự kiến Sprint 5–6) | Tra cứu bảng điểm môn học, nhận xét và đánh giá năng lực – phẩm chất theo Thông tư 27 ở các Sprint tiếp theo. |

### 1.4.2. Yêu cầu phi chức năng

Ngoài các yêu cầu về nghiệp vụ, hệ thống cần hướng tới đáp ứng các yêu cầu phi chức năng sau đây để bảo đảm khả năng vận hành ổn định trong môi trường thực tế:

- **Tính dễ sử dụng**: Giao diện web hiển thị rõ ràng bằng tiếng Việt có dấu, bố cục nhất quán với thanh điều hướng bên trái và bảng dữ liệu trực quan, hỗ trợ thao tác lọc và tìm kiếm nhanh cho cán bộ giáo vụ, giáo viên và phụ huynh.
- **Bảo mật và phân quyền chặt chẽ**: Áp dụng cơ chế xác thực dựa trên phiên đăng nhập (Cookie) có thời hạn, kiểm tra trạng thái khóa tài khoản khi đăng nhập và kiểm tra đúng vai trò tại từng bộ điều khiển nghiệp vụ (chỉ quản trị viên truy cập vùng quản trị, chỉ giáo viên chủ nhiệm của lớp mới được điểm danh, phụ huynh chỉ xem được dữ liệu của con mình).
- **Tính toàn vẹn dữ liệu và kiểm soát đồng thời**: Kiểm tra trùng lặp mã học sinh, tên lớp trong cùng năm học, tên đăng nhập, ràng buộc khóa ngoại trước khi xóa và sử dụng khóa giao dịch để tránh xung đột khi nhiều người dùng thao tác đồng thời trên cùng bản ghi lớp học, thời khóa biểu hoặc điểm danh.
- **Hiệu năng và tính ổn định**: Bộ giải xếp thời khóa biểu cần thiết lập giới hạn thời gian xử lý hợp lý, tách bạch rõ trường hợp tìm được nghiệm tối ưu/khả thi với trường hợp bài toán vô nghiệm hoặc hết thời gian giải để không làm treo hệ thống.
- **Khả năng bảo trì và mở rộng**: Mã nguồn tổ chức theo kiến trúc phân tách rõ vùng chức năng (`Areas`), mô hình dữ liệu (`Models`), dịch vụ nghiệp vụ (`Services`) và giao diện (`Views`), thuận lợi cho việc bổ sung các phân hệ Sprint 5, Sprint 6 và thống kê tổng hợp về sau.
- **Bảo vệ dữ liệu cá nhân**: Không hiển thị công khai thông tin nhạy cảm của học sinh, giáo viên và phụ huynh ra ngoài phạm vi tài khoản được cấp quyền; không lưu trữ hoặc công khai thông tin mật khẩu, dữ liệu thật ngoài phạm vi cần thiết cho vận hành.
