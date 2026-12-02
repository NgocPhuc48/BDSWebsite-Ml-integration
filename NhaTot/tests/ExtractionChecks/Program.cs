using NhaTot.Web.Services;

var provinces = new[] { "Nghệ An", "Hà Tĩnh" };
var wards = new[]
{
    new WardCandidate("Hưng Bình", "Nghệ An"),
    new WardCandidate("Hưng Dũng", "Nghệ An"),
    new WardCandidate("Thành Sen", "Hà Tĩnh"),
    new WardCandidate("Hưng Bình", "Hà Tĩnh")
};

var cases = new (string Text, decimal? ExactPrice, decimal? PriceMin, decimal? PriceMax, decimal? Area, string? Type, string? Province, string? Ward)[]
{
    // Giá cụ thể -> ExactPrice có giá trị, PriceMin & PriceMax = null
    ("Bán nhà phường Hưng Bình, Nghệ An. Diện tích 100m² giá 2,5 tỷ.", 2500000000m, null, null, 100m, "Nhà", "Nghệ An", "Hưng Bình"),
    ("Bán đất 1.000 m2 giá 1.500 triệu", 1500000000m, null, null, 1000m, "Đất nền", null, null),
    ("Chung cư 65,5 m2 giá 1.8 tỷ", 1800000000m, null, null, 65.5m, "Chung cư", null, null),
    // Khoảng giá ước tính -> ExactPrice = null, PriceMin & PriceMax có giá trị
    ("Bán đất 100m2 giá 1 tỷ 7xx", null, 1701000000m, 1799000000m, 100m, "Đất nền", null, null),
    ("Bán nhà 90m2 giá 4 tỷ xxx", null, 4001000000m, 4999000000m, 90m, "Nhà", null, null),
    ("Bán đất 120m2 giá 8xx triệu", null, 801000000m, 899000000m, 120m, "Đất nền", null, null),
    // Không phải tổng giá bán -> cả hai đều null
    ("Bán đất 100m2 giá 25 triệu/m2", null, null, null, 100m, "Đất nền", null, null),
    // Bài cho thuê có giá thuê theo tháng -> lấy đúng giá thuê
    ("Cho thuê nhà 80 m2 giá 5 triệu/tháng", 5000000m, null, null, 80m, "Nhà", null, null),
    // Bài bán nhưng ghi trả góp mỗi tháng -> không coi là tổng giá bán
    ("Bán nhà 80 m2 giá 5 triệu mỗi tháng", null, null, null, 80m, "Nhà", null, null),
};

foreach (var c in cases)
{
    var r = RealEstateTextExtractor.Extract(c.Text, provinces, wards);
    if (r != new ExtractedProperty(c.ExactPrice, c.PriceMin, c.PriceMax, c.Area, c.Type, c.Province, c.Ward))
        throw new Exception($"Failed: {c.Text}\nActual: {r}");
}

var detailedCases = new (string Text, DetailedExtractedProperty Expected, bool ExpectedComplete)[]
{
    (
        "Cần tìm mua nhà TP Vinh Nghệ An tài chính 2.5 tỷ",
        new DetailedExtractedProperty(2_500_000_000m, null, null, null, "Nhà", "Nghệ An", null, "DEMAND", "BAN"),
        true
    ),
    (
        "Bán nhà phường Hưng Bình, Nghệ An. Diện tích 100m² giá 2,5 tỷ.",
        new DetailedExtractedProperty(2_500_000_000m, null, null, 100m, "Nhà", "Nghệ An", "Hưng Bình", "OFFER", "BAN"),
        true
    ),
    (
        "Cần thuê căn hộ TP Hà Tĩnh dưới 8 triệu/tháng",
        new DetailedExtractedProperty(8_000_000m, null, null, null, "Căn hộ", "Hà Tĩnh", null, "DEMAND", "CHO_THUE"),
        true
    ),
    (
        "Bán đất Vinh giá 25 triệu/m2, hỗ trợ thuê phòng 5 triệu/tháng",
        new DetailedExtractedProperty(null, null, null, null, "Đất nền", null, null, "OFFER", "BAN"),
        false
    ),
    (
        "Cần mua đất Hưng Dũng TP Vinh ngân sách 1 tỷ 7xx",
        new DetailedExtractedProperty(null, 1_701_000_000m, 1_799_000_000m, null, "Đất nền", "Nghệ An", "Hưng Dũng", "DEMAND", "BAN"),
        true
    ),
    (
        "can mua dat nen phuong hung binh, tp vinh, nghe an gia 2 ty",
        new DetailedExtractedProperty(2_000_000_000m, null, null, null, "Đất nền", "Nghệ An", "Hưng Bình", "DEMAND", "BAN"),
        true
    ),
    (
        "Bán nhà phường Hưng Bình, Nghệ An giá 2.5 tỷ",
        new DetailedExtractedProperty(2_500_000_000m, null, null, null, "Nhà", "Nghệ An", "Hưng Bình", "OFFER", "BAN"),
        false
    ),
    (
        "Quan tâm bất động sản khu vực miền Trung, inbox nhé",
        new DetailedExtractedProperty(null, null, null, null, null, null, null, null, null),
        false
    ),
    (
        "Trang chủ | Giới thiệu | Liên hệ | Tin tức thị trường Nghệ An | Bản quyền thuộc về công ty TNHH ABC",
        new DetailedExtractedProperty(null, null, null, null, null, "Nghệ An", null, null, null),
        false
    ),
    (
        "Văn bản hướng dẫn nội thất cơ bản của bản thân tác giả",
        new DetailedExtractedProperty(null, null, null, null, null, null, null, null, null),
        false
    ),
    (
        "Cho thuê căn hộ TP Hà Tĩnh dưới 8 triệu/tháng, nội thất cơ bản, bản quyền thuộc về ABC",
        new DetailedExtractedProperty(8_000_000m, null, null, null, "Căn hộ", "Hà Tĩnh", null, "OFFER", "CHO_THUE"),
        false
    )
};

foreach (var dc in detailedCases)
{
    var actual = RealEstateTextExtractor.ExtractDetailed(dc.Text, provinces, wards);
    if (actual != dc.Expected || actual.Complete != dc.ExpectedComplete)
        throw new Exception($"Detailed extraction failed: {dc.Text}\nExpected: {dc.Expected} (Complete={dc.ExpectedComplete})\nActual:   {actual} (Complete={actual.Complete})");
}

Console.WriteLine($"Passed {cases.Length} exact-vs-range and {detailedCases.Length} detailed OFFER/DEMAND/location extraction cases.");

// --- NLP 3-class classifier checks (OFFER / DEMAND / NOISE) ---
var nlpModel = RealEstateTextClassifierModel.TrainDefault();
var noiseCaseText = """
Nguyên Bộ trưởng đi mua pin.
Bác là vị lãnh đạo liêm khiết, chí công, vô tư.
Đang đi tình cờ gặp bác, năm nay đã 84 tuổi rồi mà vẫn tự đi 1 mình mua mấy cục pin, không cần chống gậy, không cần kính lão vẫn đếm được tiền nhoay nhoáy...
Nguyên Bộ trưởng bộ Thương mại- Trương Đình Tuyển. Người hùng đưa Việt Nam gia nhập WTO sau 11 năm đàm phán.
- Ông nổi tiếng với sự liêm khiết trong cuộc sống cũng như công việc, khi làm bí thư tỉnh Nghệ An, trong góc phòng làm việc của ông có cả bếp gas, xoong nồi, chén bát. Nhiều người thắc mắc sao ông không có người phục vụ à? Ông bảo: "Sao phải ai phục vụ, mình ăn được thì mình nấu được chứ." Và ông tự đạp xe ra chợ Vinh mua thức ăn về nấu, ăn cả ngày.
Ngày nghỉ cuối tuần không họp hành, ông lại nhảy tàu hoả về Hà Nội với vợ con. Bất chấp lãnh đạo tỉnh đề xuất phân cho ông 1 mảnh đất, hay cấp cho ông 1 chiếc xe con, hay chỉ là cái tủ lạnh...ông cũng đều từ chối, chỉ xin lấy hộ cái bình gas, hết bao tiền ông trả.
Thậm chí tết nhất khi ông đi vắng, cấp dưới đến nhà gửi lì xì qua vợ ông, về ông liền bảo vợ cho hết tiền lì xì vào cái hộp. Rồi đem tất mang nộp vào ngân sách, có khi phải 1,2 tỷ.
Vị chính khách cấp cao nổi tiếng đến độ bà con tiểu thương ở chợ Vinh thấy ông trên tivi, quen mặt rồi, lúc ông ra mua rau thịt, ông mặc cả: Có bán đắt không đấy?
Bà con thốt lên: "Làm Bí thư tỉnh uỷ mà phải tự đi chợ nấu ăn? Là bà con biết rồi, bà con thương lắm, tin tưởng lắm, yên tâm ko bán đắt mô"
- Nếu thấy hay, nhấn nút Share lan tỏa.
""";
var noisePred = nlpModel.Predict(null, noiseCaseText);
if (noisePred.Label != PostIntentLabel.Noise || noisePred.NoiseProb < 0.65)
    throw new Exception($"Expected NOISE >= 65% for 'Nguyen Bo truong' narrative, got {noisePred.Label} (Noise={noisePred.NoiseProb:P1}, Offer={noisePred.OfferProb:P1}, Demand={noisePred.DemandProb:P1})");

var offerPred = nlpModel.Predict(null, "Bán đất nền 120m2 phường Hưng Bình TP Vinh Nghệ An giá 2,4 tỷ sổ đỏ chính chủ LH 0912345678");
if (offerPred.Label != PostIntentLabel.Offer || offerPred.OfferProb < 0.75)
    throw new Exception($"Expected OFFER >= 75%, got {offerPred.Label} (Offer={offerPred.OfferProb:P1})");

var demandPred = nlpModel.Predict(null, "Cần mua đất TP Vinh Nghệ An tài chính tầm 1,8 - 2,2 tỷ diện tích trên 100m2 ai có inbox");
if (demandPred.Label != PostIntentLabel.Demand || demandPred.DemandProb < 0.75)
    throw new Exception($"Expected DEMAND >= 75%, got {demandPred.Label} (Demand={demandPred.DemandProb:P1})");

var fbBuyerNoBudget = nlpModel.Predict(null, "E cần mua đất có nhà tạm khu vực Cửa Lò. Ai có ib e nhé. Zalo 0911.17.2686");
if (fbBuyerNoBudget.Label != PostIntentLabel.Demand || fbBuyerNoBudget.DemandProb < 0.72)
    throw new Exception($"Expected DEMAND >= 72% for Cua Lo FB buyer post, got {fbBuyerNoBudget.Label} (Demand={fbBuyerNoBudget.DemandProb:P1}, Offer={fbBuyerNoBudget.OfferProb:P1})");

var fbBuyerTanKy = nlpModel.Predict(null, "Tài chính 1tỷ Khách cần Mua Đất rừng vùng nghĩa Dũng, Nghĩa Hợp, Nghĩa Bình, Nghĩa Đồng- Tân kỳ cũ - Nghệ An 096.118.5678. Ae, bb kết nối giúp e vs ạ");
if (fbBuyerTanKy.Label != PostIntentLabel.Demand || fbBuyerTanKy.DemandProb < 0.72)
    throw new Exception($"Expected DEMAND >= 72% for Tan Ky FB buyer post, got {fbBuyerTanKy.Label} (Demand={fbBuyerTanKy.DemandProb:P1}, Offer={fbBuyerTanKy.OfferProb:P1})");

Console.WriteLine($"Passed NLP 3-class classifier checks: noise={noisePred.NoiseProb:P1}, offer={offerPred.OfferProb:P1}, demand={demandPred.DemandProb:P1}, fbCuaLo={fbBuyerNoBudget.DemandProb:P1}, fbTanKy={fbBuyerTanKy.DemandProb:P1}.");
