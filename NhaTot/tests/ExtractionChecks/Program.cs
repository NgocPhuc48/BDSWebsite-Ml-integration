using NhaTot.Web.Services;

var provinces = new[] { "Nghệ An", "Hà Tĩnh" };
var wards = new[]
{
    new WardCandidate("Hưng Bình", "Nghệ An"),
    new WardCandidate("Hưng Bình", "Hà Tĩnh"),
    new WardCandidate("Trường Thi", "Nghệ An"),
    new WardCandidate("Vinh Phú", "Nghệ An")
};
var cases = new (string Text, decimal? ExactPrice, decimal? PriceMin, decimal? PriceMax, decimal? Area, string? Type, string? Province, string? Ward)[]
{
    ("Bán nhà phường Hưng Bình, Nghệ An. Diện tích 100m² giá 2,5 tỷ.", 2500000000m, null, null, 100m, "Nhà", "Nghệ An", "Hưng Bình"),
    ("Bán đất 1.000 m2 giá 1.500 triệu", 1500000000m, null, null, 1000m, "Đất nền", null, null),
    ("Chung cư 65,5 m2 giá 1.8 tỷ", 1800000000m, null, null, 65.5m, "Chung cư", null, null),
    ("Bán đất 100m2 giá 1 tỷ 7xx", null, 1701000000m, 1799000000m, 100m, "Đất nền", null, null),
    ("Bán nhà 90m2 giá 4 tỷ xxx", null, 4001000000m, 4999000000m, 90m, "Nhà", null, null),
    ("Bán đất 120m2 giá 8xx triệu", null, 801000000m, 899000000m, 120m, "Đất nền", null, null),
    ("Bán đất 100m2 giá 25 triệu/m2", null, null, null, 100m, "Đất nền", null, null),
    ("Cho thuê nhà 80 m2 giá 5 triệu/tháng", 5000000m, null, null, 80m, "Nhà", null, null),
    ("Bán nhà 80 m2 giá 5 triệu mỗi tháng", null, null, null, 80m, "Nhà", null, null),
    ("[Mô tả]: Nhà 3 tầng P. Trường Thi, bám Đ. Ngô Sỹ Liên #tpvinh\n[Lời thoại video]: nhà BA tầng tổng diện tích 115m² mức giá đang chào bán là loánh quanh 7 phẩy X tỷ còn thương lượng", null, 7001000000m, 7999000000m, 115m, "Nhà", "Nghệ An", "Trường Thi"),
    ("[Mô tả]: Lô đất đẹp Nghi Lộc Nghệ An\n[Lời thoại video]: diện tích 140m² giá chỉ tỷ rưỡi thôi anh chị nhá", 1500000000m, null, null, 140m, "Đất nền", "Nghệ An", null),
    ("[Mô tả]: Đất đẹp Đô Lương Nghệ An\n[Lời thoại video]: lô đất 160m² giá chỉ tám trăm rưỡi triệu", 850000000m, null, null, 160m, "Đất nền", "Nghệ An", null),
    ("[Mô tả]: Căn nhà đẹp Vinh Tân #tpvinh\n[Khung hình video]: Nhà 2 tầng S 118m2 Giá 3 phẩy năm tỷ", 3500000000m, null, null, 118m, "Nhà", "Nghệ An", null),
    ("[Mô tả]: Nhà trung tâm TP Vinh. Chỉ có 6xxx tỷ\n[Lời thoại video]: căn nhà 3 tầng diện tích 110m² giá chào bán là 6 tỷ 500 triệu", null, 6001000000m, 6999000000m, 110m, "Nhà", "Nghệ An", null),
    ("[Mô tả]: 500m2 QL15A Nhân Sơn Đô Lương Nghệ An có thể tách 3 lô giá chỉ 3ty3\n[Lời thoại video]: 500m² này mà giá chỉ có là BA tỷ BA thôi còn mua lẻ 150m² thì mỗi lô một tỷ tư", 3300000000m, null, null, 500m, "Đất nền", "Nghệ An", null),
    ("[Mô tả]: Giảm sâu hơn 2T cho khách ưng mặt đường kinh doanh Lý Tự Trọng #bdsvinh\n[Lời thoại video]: giảm sâu hơn 2 tỷ căn nhà 2 tầng diện tích là hơn 100m²", null, null, null, 100m, "Nhà", "Nghệ An", null),
    // Bài có địa chỉ ở Thị trấn Đức Thọ (Hà Tĩnh) dù dính hashtag #bdsnghean vẫn phải nhận diện đúng Tỉnh = Hà Tĩnh
    ("nhà đường yên trung vị trí trung tâm thị trấn đức thọ cách quảng trường 100m 2 mặt tiền 2 tầng có thang máy #bdsnghean #bdshatinh", null, null, null, null, "Nhà", "Hà Tĩnh", null),
};
foreach (var c in cases)
{
    var r = RealEstateTextExtractor.Extract(c.Text, provinces, wards);
    if (r != new ExtractedProperty(c.ExactPrice, c.PriceMin, c.PriceMax, c.Area, c.Type, c.Province, c.Ward))
        throw new Exception($"Failed: {c.Text}\nExpected: {new ExtractedProperty(c.ExactPrice, c.PriceMin, c.PriceMax, c.Area, c.Type, c.Province, c.Ward)}\nActual:   {r}");
}

// Kiểm tra chuẩn hóa & ghép địa chỉ từ Tiêu đề + Nội dung trong Video (loại bỏ hoàn toàn câu thoại nhiễu)
var addressCases = new (string Input, string Expected)[]
{
    // 1. Tiêu đề bị thiếu Phường & TP -> tự đọc thêm Phường Hưng Dũng, TP Vinh từ lời thoại trong video
    ("[Mô tả]: 213m2 có sẵn nhà 2 tầng bám Đ. Đinh Lễ, có thể vừa ở vừa kinh doanh, gần chợ!\n[Lời thoại video]: nhà 2 tầng phương hướng Dũng với diện tích 213m² vị trí trung tâm nhất của phường Hưng Dũng",
     "Đường Đinh Lễ, Phường Hưng Dũng, TP Vinh"),

    // 2. Tiêu đề có từ thừa ("bám", "gần Quảng Trường, Công Viên") -> lọc sạch chỉ giữ đúng Đường, Phường, TP
    ("[Mô tả]: Nhà 3 tầng P. Trường Thi, bám Đ. Ngô Sỹ Liên, gần Quảng Trường, Công Viên #tpvinh\n[Lời thoại video]: nhà 2 tầng phường thường thi bám mặt đường Ngô sĩ liên",
     "Đường Ngô Sỹ Liên, Phường Trường Thi, TP Vinh"),

    // 3. Tiêu đề để trống hoàn toàn -> đọc địa chỉ từ lời thoại trong video và lọc bỏ từ cảm thán "ạ"
    ("[Lời thoại video]: hôm nay em có một căn nhà lô đất đẹp cần bán ạ vị trí là xóm BA xã quy hợp Nghệ An ạ diện tích là 302m²",
     "Xóm 3, Xã Quỳ Hợp, Nghệ An"),

    // 4. Lời thoại dài không dấu câu ("chỉ có gần 50m thôi mọi người nhá...") -> cắt sạch câu thoại nhiễu, chỉ giữ tên đường & TP
    ("[Mô tả]: Nhà 3 tầng - Khu dân cư cán bộ, dân trí cao\n[Lời thoại video]: cách đường quốc lộ một đường Thăng Long chỉ có gần 50m thôi mọi người nhá và cung đường này thì rộng rất là đẹp thành phố Vinh",
     "Đường Thăng Long, TP Vinh"),

    // 5. Tiêu đề chỉ ghi chung chung "Vị trí đẹp, gần chợ Đội Cung" nhưng trong video đọc rõ đường & phường
    ("[Mô tả]: Vị trí đẹp, gần chợ Đội Cung, trường học, khu liên hiệp thể thao…\n[Lời thoại video]: căn nhà nằm trên đường Nguyễn Thái Học thuộc phường Đội Cung thành phố Vinh",
     "Đường Nguyễn Thái Học, Phường Đội Cung, TP Vinh"),

    // 6. Không nhầm tên Đường Hà Huy Tập thành Phường Hà Huy Tập khi đã có Phường Vinh Phú
    ("[Mô tả]: Phường Vinh Phú, lối 2 Đường Hà Huy Tập, gần trường học",
     "Lối 2 Đường Hà Huy Tập, Phường Vinh Phú, TP Vinh"),

    // 7. Chuẩn hóa viết hoa tên xã/huyện viết thường trên TikTok
    ("[Mô tả]: 500m2 hai mặt tiền bám quốc lộ 15A tại nhân sơn đô lương nghệ an giá chỉ 3ty3",
     "Quốc lộ 15A, Xã Nhân Sơn, Đô Lương, Nghệ An")
};

foreach (var (input, expected) in addressCases)
{
    var actual = RealEstateTextExtractor.ExtractAddress(input);
    if (actual != expected)
        throw new Exception($"Address test failed!\nInput:    {input}\nExpected: {expected}\nActual:   {actual}");
}

Console.WriteLine($"Passed {cases.Length} extraction cases + {addressCases.Length} clean Title+Video address checks.");
