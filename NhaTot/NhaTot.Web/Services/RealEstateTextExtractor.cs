using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NhaTot.Web.Services;

public sealed record WardCandidate(string Name, string? Province, string? District)
{
    public WardCandidate(string Name, string? Province) : this(Name, Province, null) { }
}
public sealed record ExtractedProperty(decimal? ExactPrice, decimal? PriceMin, decimal? PriceMax, decimal? Area, string? Type, string? Province, string? Ward)
{
    public bool Complete => (ExactPrice.HasValue || (PriceMin.HasValue && PriceMax.HasValue)) && Area.HasValue && Type != null && Province != null && Ward != null;
}

public sealed record DetailedExtractedProperty(
    decimal? ExactPrice,
    decimal? PriceMin,
    decimal? PriceMax,
    decimal? Area,
    string? Type,
    string? Province,
    string? Ward,
    string? ContentType,
    string? TransactionType)
{
    public bool Complete =>
        (ExactPrice.HasValue || (PriceMin.HasValue && PriceMax.HasValue))
        && Type != null
        && Province != null
        && (string.Equals(ContentType, "DEMAND", StringComparison.OrdinalIgnoreCase)
            || (Area.HasValue && Ward != null));
}

/// <summary>Tiền xử lý văn bản &amp; lời thoại/khung hình video BĐS: đối chiếu giá Tiêu đề vs Video, bóc tách SĐT, địa chỉ, khoảng giá, diện tích, tỉnh và loại BĐS.</summary>
public static class RealEstateTextExtractor
{
    private const string Number = @"\d+(?:[.,]\d+)*";

    private static readonly Regex KeycapDigitRegex = new(@"(\d)\uFE0F?\u20E3", RegexOptions.Compiled);
    private static readonly Regex PinEmojiRegex = new(@"(?:\uD83D\uDCCD|\uD83D\uDCCC)", RegexOptions.Compiled);
    private static readonly Regex IconStripRegex = new(@"[\p{Cs}\u200B-\u200D\uFE00-\uFE0F\u20E3\u2190-\u21FF\u2300-\u27BF\u2B00-\u2BFF]+", RegexOptions.Compiled);
    private static readonly Regex HorizontalSpacesRegex = new(@"[ \t]{2,}", RegexOptions.Compiled);
    private static readonly Regex SectionHeaderRegex = new(@"(?im)^\[(?:Mô tả|Chữ trên video|Lời thoại video|Khung hình video|Chữ ảnh bìa|Vị trí ghim)\]\s*:\s*", RegexOptions.Compiled);

    private static readonly Regex PhoneCandidateRegex = new(
        @"(?<![\dA-Za-z])(?:\+?84|0|[@Oo])[\s.\-/]*(?:3|5|7|8|9)(?:[\s.\-/]*\d){8}(?!\d)",
        RegexOptions.Compiled);

    private static readonly Regex MultiWordAddressCutRegex = new(
        @"(?i)\b(?:liên\s+hệ|phù\s+hợp|thích\s+hợp|quý\s+anh\s+chị|anh\s+chị|mọi\s+người|cô\s+chú|kinh\s+doanh|buôn\s+bán|sầm\s+uất|diện\s+tích|mặt\s+tiền|tài\s+chính|pháp\s+lý|nội\s+thất|thang\s+máy|ô\s+tô|loanh\s+quanh|thành\s+phố|thị\s+trấn|thị\s+xã|nghệ\s+an|hà\s+tĩnh)\b",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, string> SpokenDigits = new(StringComparer.Ordinal)
    {
        ["khong"] = "0",
        ["linh"] = "0",
        ["le"] = "0",
        ["mot"] = "1",
        ["mos"] = "1",
        ["hai"] = "2",
        ["ba"] = "3",
        ["bon"] = "4",
        ["tu"] = "4",
        ["nam"] = "5",
        ["lam"] = "5",
        ["sau"] = "6",
        ["bay"] = "7",
        ["tam"] = "8",
        ["chin"] = "9"
    };

    private static MatchCollection Matches(string text, string pattern) => Regex.Matches(text, pattern,
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static string CleanIcons(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var decodedDigits = KeycapDigitRegex.Replace(raw, "$1");
        var noIcons = IconStripRegex.Replace(decodedDigits, " ");
        var lines = noIcons
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => HorizontalSpacesRegex.Replace(line, " ").Trim(' ', '\t', '|', '•', '▪', '▫'))
            .Where(line => line.Length > 0);
        return string.Join("\n", lines).Trim();
    }

    public static IReadOnlyList<string> ExtractPhones(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var decoded = KeycapDigitRegex.Replace(raw, "$1");
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match m in PhoneCandidateRegex.Matches(decoded))
        {
            var token = m.Value.Trim();
            if (token.StartsWith('@') || token.StartsWith('O') || token.StartsWith('o'))
                token = "0" + token[1..];
            var digits = Regex.Replace(token, @"[^\d+]", "");
            if (digits.StartsWith("+84", StringComparison.Ordinal))
                digits = "0" + digits[3..];
            else if (digits.StartsWith("84", StringComparison.Ordinal) && digits.Length == 11)
                digits = "0" + digits[2..];

            if (digits.Length == 10 && digits[0] == '0' && "35789".Contains(digits[1]) && seen.Add(digits))
                results.Add(digits);
        }
        return results;
    }

    public static string ExtractPhonesDisplay(string? raw)
    {
        var phones = ExtractPhones(raw);
        return phones.Count > 0 ? string.Join(", ", phones) : "—";
    }

    private static (string TitleSection, string VideoSection, string FullBodyWithoutPoi, string? PoiOnly, bool HasStructuredVideo) SplitStructuredSections(string raw)
    {
        if (!raw.Contains("[Lời thoại video]:", StringComparison.Ordinal)
            && !raw.Contains("[Chữ trên video]:", StringComparison.Ordinal)
            && !raw.Contains("[Khung hình video]:", StringComparison.Ordinal)
            && !raw.Contains("[Chữ ảnh bìa]:", StringComparison.Ordinal)
            && !raw.Contains("[Vị trí ghim]:", StringComparison.Ordinal)
            && !raw.Contains("[Mô tả]:", StringComparison.Ordinal))
        {
            return (raw, "", raw, null, false);
        }

        var titleSb = new StringBuilder();
        var videoSb = new StringBuilder();
        var bodySb = new StringBuilder();
        string? poi = null;

        foreach (var line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("Liên hệ SĐT:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (line.StartsWith("[Vị trí ghim]:", StringComparison.OrdinalIgnoreCase))
            {
                poi = line["[Vị trí ghim]:".Length..].Trim();
                continue;
            }
            var stripped = SectionHeaderRegex.Replace(line, "").Trim();
            if (stripped.Length == 0) continue;

            bodySb.AppendLine(stripped);
            if (line.StartsWith("[Mô tả]:", StringComparison.OrdinalIgnoreCase))
            {
                titleSb.AppendLine(stripped);
            }
            else
            {
                videoSb.AppendLine(stripped);
            }
        }

        return (titleSb.ToString().Trim(), videoSb.ToString().Trim(), bodySb.ToString().Trim(), poi, true);
    }

    private sealed record AddressParts(
        string? SubLocal,
        string? DirectStreet,
        string? Ward,
        string? District,
        string? Province,
        string? Nearby);

    private static readonly HashSet<string> AddressStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "chỉ", "cách", "gần", "sát", "cạnh", "rộng", "thoáng", "đẹp", "siêu", "cực", "kỳ", "rất", "quá",
        "vừa", "ở", "có", "đã", "đang", "sẽ", "là", "thì", "mà", "và", "hoặc", "hay", "của", "đâu", "mặt",
        "cho", "với", "tại", "thuộc", "bám", "nằm", "trong", "ngoài", "phường", "xã", "huyện", "bằng",
        "tp", "tx", "tỉnh", "nha", "nhá", "nhé", "ạ", "ơi", "luôn", "thôi", "đây", "đó", "kia",
        "này", "ấy", "đấy", "như", "hướng", "tổng", "sâu", "dài", "ngang", "giá", "mức", "tỷ",
        "tỉ", "triệu", "tr", "sổ", "bìa", "cũ", "full", "sắm", "tầng", "phòng", "ngủ", "gara",
        "oto", "xe", "đi", "ra", "vào", "tầm", "khoảng", "hơn", "nhỉnh", "lh", "zalo", "sđt",
        "sdt", "alo", "hotline", "cần", "mua", "thuê", "chào", "tuyệt", "vời", "em", "quý", "anh", "chị",
        "còn", "đoạn", "bây", "giờ", "chúng", "ta", "phía", "trước", "sau", "bên", "nhà", "đất"
    };

    private static readonly (string NormalizedKey, string WardDisplay, string DistrictDisplay, string ProvinceDisplay, bool AmbiguousWithStreet)[] KnownWards =
    [
        ("truong thi", "Phường Trường Thi", "TP Vinh", "Nghệ An", false),
        ("hung binh", "Phường Hưng Bình", "TP Vinh", "Nghệ An", false),
        ("hung dung", "Phường Hưng Dũng", "TP Vinh", "Nghệ An", false),
        ("hung phuc", "Phường Hưng Phúc", "TP Vinh", "Nghệ An", false),
        ("hung loc", "Xã Hưng Lộc", "TP Vinh", "Nghệ An", false),
        ("hung dong", "Xã Hưng Đông", "TP Vinh", "Nghệ An", false),
        ("hung chinh", "Xã Hưng Chính", "TP Vinh", "Nghệ An", false),
        ("vinh phu", "Phường Vinh Phú", "TP Vinh", "Nghệ An", false),
        ("vinh tan", "Phường Vinh Tân", "TP Vinh", "Nghệ An", false),
        ("vinh loc", "Phường Vinh Lộc", "TP Vinh", "Nghệ An", false),
        ("truong vinh", "Phường Trường Vinh", "TP Vinh", "Nghệ An", false),
        ("thanh vinh", "Phường Thành Vinh", "TP Vinh", "Nghệ An", false),
        ("nghi phu", "Phường Nghi Phú", "TP Vinh", "Nghệ An", false),
        ("nghi kim", "Xã Nghi Kim", "TP Vinh", "Nghệ An", false),
        ("nghi lien", "Xã Nghi Liên", "TP Vinh", "Nghệ An", false),
        ("nghi an", "Xã Nghi Ân", "TP Vinh", "Nghệ An", false),
        ("nghi duc", "Xã Nghi Đức", "TP Vinh", "Nghệ An", false),
        ("nghi huong", "Phường Nghi Hương", "TX Cửa Lò", "Nghệ An", false),
        ("nghi thu", "Phường Nghi Thu", "TX Cửa Lò", "Nghệ An", false),
        ("nghi thuy", "Phường Nghi Thủy", "TX Cửa Lò", "Nghệ An", false),
        ("quan bau", "Phường Quán Bàu", "TP Vinh", "Nghệ An", false),
        ("ben thuy", "Phường Bến Thủy", "TP Vinh", "Nghệ An", false),
        ("trung do", "Phường Trung Đô", "TP Vinh", "Nghệ An", false),
        ("dong vinh", "Phường Đông Vĩnh", "TP Vinh", "Nghệ An", false),
        ("doi cung", "Phường Đội Cung", "TP Vinh", "Nghệ An", true),
        ("cua nam", "Phường Cửa Nam", "TP Vinh", "Nghệ An", false),
        ("hong son", "Phường Hồng Sơn", "TP Vinh", "Nghệ An", true),
        ("le mao", "Phường Lê Mao", "TP Vinh", "Nghệ An", true),
        ("le loi", "Phường Lê Lợi", "TP Vinh", "Nghệ An", true),
        ("quang trung", "Phường Quang Trung", "TP Vinh", "Nghệ An", true),
        ("ha huy tap", "Phường Hà Huy Tập", "TP Vinh", "Nghệ An", true),
        ("nhan son", "Xã Nhân Sơn", "Đô Lương", "Nghệ An", false),
        ("bac ha", "Phường Bắc Hà", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("nam ha", "Phường Nam Hà", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("tan giang", "Phường Tân Giang", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("thach quy", "Phường Thạch Quý", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("thach linh", "Phường Thạch Linh", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("dai nai", "Phường Đại Nài", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("van yen", "Phường Văn Yên", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("thanh sen", "Phường Thành Sen", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("tran phu", "Phường Trần Phú", "TP Hà Tĩnh", "Hà Tĩnh", true)
    ];

    private static readonly (string NormalizedKey, string DistrictDisplay, string ProvinceDisplay)[] KnownDistricts =
    [
        ("tp vinh", "TP Vinh", "Nghệ An"),
        ("thanh pho vinh", "TP Vinh", "Nghệ An"),
        ("cua lo", "TX Cửa Lò", "Nghệ An"),
        ("hoang mai", "TX Hoàng Mai", "Nghệ An"),
        ("thai hoa", "TX Thái Hòa", "Nghệ An"),
        ("do luong", "Đô Lương", "Nghệ An"),
        ("dien chau", "Diễn Châu", "Nghệ An"),
        ("nghi loc", "Nghi Lộc", "Nghệ An"),
        ("hung nguyen", "Hưng Nguyên", "Nghệ An"),
        ("nam dan", "Nam Đàn", "Nghệ An"),
        ("quynh luu", "Quỳnh Lưu", "Nghệ An"),
        ("yen thanh", "Yên Thành", "Nghệ An"),
        ("thanh chuong", "Thanh Chương", "Nghệ An"),
        ("tan ky", "Tân Kỳ", "Nghệ An"),
        ("quy hop", "Quỳ Hợp", "Nghệ An"),
        ("nghia dan", "Nghĩa Đàn", "Nghệ An"),
        ("anh son", "Anh Sơn", "Nghệ An"),
        ("con cuong", "Con Cuông", "Nghệ An"),
        ("tp ha tinh", "TP Hà Tĩnh", "Hà Tĩnh"),
        ("thanh pho ha tinh", "TP Hà Tĩnh", "Hà Tĩnh"),
        ("hong linh", "TX Hồng Lĩnh", "Hà Tĩnh"),
        ("ky anh", "TX Kỳ Anh", "Hà Tĩnh"),
        ("nghi xuan", "Nghi Xuân", "Hà Tĩnh"),
        ("duc tho", "Đức Thọ", "Hà Tĩnh"),
        ("huong son", "Hương Sơn", "Hà Tĩnh"),
        ("huong khe", "Hương Khê", "Hà Tĩnh"),
        ("can loc", "Can Lộc", "Hà Tĩnh"),
        ("cam xuyen", "Cẩm Xuyên", "Hà Tĩnh"),
        ("thach ha", "Thạch Hà", "Hà Tĩnh"),
        ("loc ha", "Lộc Hà", "Hà Tĩnh")
    ];

    private static string ToVietnameseTitleCase(string phrase)
    {
        var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.All(c => char.IsDigit(c) || char.IsUpper(c))) continue;
            var lower = w.ToLower(CultureInfo.InvariantCulture);
            words[i] = char.ToUpper(lower[0], CultureInfo.InvariantCulture) + lower[1..];
        }
        return string.Join(" ", words);
    }

    private static string PrecleanBlockForAddress(string block)
    {
        var s = KeycapDigitRegex.Replace(block, "$1");
        s = Regex.Replace(s, @"#\S+", " ");
        s = Regex.Replace(s, @"(?i),\s*Vietnam\b", " ");
        s = IconStripRegex.Replace(s, " ");

        // Sửa lỗi phiên âm phổ biến của phụ đề ASR TikTok trên địa danh Nghệ An / Hà Tĩnh
        s = Regex.Replace(s, @"(?i)\bphương\s+thường\s+thi\b|\bthường\s+thi\b", "Phường Trường Thi");
        s = Regex.Replace(s, @"(?i)\bphương\s+hướng\s+dũng\b|\bhướng\s+dũng\b", "Phường Hưng Dũng");
        s = Regex.Replace(s, @"(?i)\bhồ\s+tùng\s+mẫu\b", "Hồ Tùng Mậu");
        s = Regex.Replace(s, @"(?i)\bquy\s+hợp\b", "Quỳ Hợp");
        s = Regex.Replace(s, @"(?i)\bnăm\s+đàn\b", "Nam Đàn");
        s = Regex.Replace(s, @"(?i)\bcuộc\s+lộ\b", "Quốc lộ");
        s = Regex.Replace(s, @"(?i)\bquốc\s+lộ\s+một\b", "Quốc lộ 1A");
        s = Regex.Replace(s, @"(?i)\bquốc\s+lộ\s+4\s+8\b", "Quốc lộ 48");
        s = Regex.Replace(s, @"(?i)\bquốc\s+lộ\s+4\s+6\b", "Quốc lộ 46");

        // Đổi số đếm bằng lời sau Xóm / Khối / Thôn / Lối / Ngõ
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+một\b", "$1 1");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+hai\b", "$1 2");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+ba\b", "$1 3");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+bốn\b", "$1 4");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+năm\b", "$1 5");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+sáu\b", "$1 6");

        // Mở rộng chữ viết tắt địa giới hành chính
        s = Regex.Replace(s, @"\bP\.\s*", "Phường ");
        s = Regex.Replace(s, @"(?i)\bĐ\.\s*", "Đường ");
        s = Regex.Replace(s, @"\bTT\.\s*", "Thị trấn ");
        s = Regex.Replace(s, @"(?i)\bQL\.?\s*(\d{1,3}[A-Za-z]?)\b", "Quốc lộ $1");
        s = Regex.Replace(s, @"(?i)\bTP\.?\s*Vinh\b|\bthành\s+phố\s+Vinh\b", "TP Vinh");
        s = Regex.Replace(s, @"(?i)\bTP\.?\s*Hà\s+Tĩnh\b|\bthành\s+phố\s+Hà\s+Tĩnh\b", "TP Hà Tĩnh");

        return HorizontalSpacesRegex.Replace(s, " ").Trim();
    }

    private static string? TakeProperNameTokens(string tail, int minWords = 2, int maxWords = 4)
    {
        // Dừng ngay tại dấu ngắt câu / gạch ngang đầu tiên để không nối câu sau vào tên đường ("Nguyễn Khuyến - Vinh Tân", "Lý Tự Trọng. Mặt bằng")
        var punctIdx = tail.IndexOfAny([',', ';', '.', '!', '?', '…', '|', '/', '(', ')', '-', '–', '—', ':']);
        if (punctIdx >= 0)
            tail = tail[..punctIdx];

        var cut = MultiWordAddressCutRegex.Match(tail);
        if (cut.Success)
            tail = tail[..cut.Index];

        var rawTokens = tail.TrimStart().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

        var collected = new List<string>();
        foreach (var tok in rawTokens)
        {
            if (collected.Count >= maxWords) break;
            var cleanTok = tok.Trim('\'', '"');
            if (cleanTok.Length == 0) break;
            if (AddressStopWords.Contains(cleanTok)) break;
            if (Regex.IsMatch(cleanTok, @"^\d")) break;
            if (!Regex.IsMatch(cleanTok, @"^[\p{L}]+$")) break;
            collected.Add(cleanTok);
        }

        if (collected.Count < minWords)
            return null;

        return ToVietnameseTitleCase(string.Join(" ", collected));
    }

    private static AddressParts ParseAddressParts(string? rawBlock)
    {
        if (string.IsNullOrWhiteSpace(rawBlock))
            return new(null, null, null, null, null, null);

        var s = PrecleanBlockForAddress(rawBlock);
        var norm = Normalize(s);

        string? subLocal = null;
        string? directStreet = null;
        string? nearby = null;
        string? ward = null;
        string? district = null;
        string? province = null;

        // 1. KĐT / Khối / Xóm / Thôn
        var kdtMatch = Regex.Match(s, @"(?i)\b(KĐT|KDC|Khu\s+đô\s+thị)\s+([A-Za-zÀ-ỹĐđ0-9]+(?:\s+[A-Za-zÀ-ỹĐđ0-9]+){0,2})");
        if (kdtMatch.Success)
        {
            var kdtName = TakeProperNameTokens(kdtMatch.Groups[2].Value, minWords: 1, maxWords: 3);
            if (kdtName != null) subLocal = $"KĐT {kdtName}";
        }
        if (subLocal == null)
        {
            var hamletMatch = Regex.Match(s, @"(?i)\b(Khối|Xóm|Thôn)\s+(\d{1,2}|[A-Za-zÀ-ỹĐđ]+(?:\s+[A-Za-zÀ-ỹĐđ]+)?)");
            if (hamletMatch.Success)
            {
                var kind = ToVietnameseTitleCase(hamletMatch.Groups[1].Value);
                var val = hamletMatch.Groups[2].Value.Trim();
                if (int.TryParse(val, out _))
                    subLocal = $"{kind} {val}";
                else
                {
                    var hName = TakeProperNameTokens(val, minWords: 1, maxWords: 2);
                    if (hName != null) subLocal = $"{kind} {hName}";
                }
            }
        }

        // 2. Quốc lộ / Đường số (QL15A, QL7C (N5), Đường 72m, Đường N5)
        var hwMatch = Regex.Match(s, @"(?i)\b(?<hw>(?:Quốc\s+lộ|Tỉnh\s+lộ)\s+\d{1,3}[A-Za-z]?(?:\s*\(N\d+\))?|Đường\s+(?:72m|35m|N5))\b");
        if (hwMatch.Success)
        {
            var hwRaw = Regex.Replace(hwMatch.Groups["hw"].Value, @"(?i)^quốc\s+lộ", "Quốc lộ");
            hwRaw = Regex.Replace(hwRaw, @"(?i)^tỉnh\s+lộ", "Tỉnh lộ");
            hwRaw = Regex.Replace(hwRaw, @"(?i)^đường", "Đường");
            directStreet = hwRaw;
        }

        // 3. Số nhà / Lối + Tên đường (ví dụ "117 Nguyễn Viết Xuân", "lối 2 Hà Huy Tập", tránh nhầm "Quốc lộ 1A" hoặc "mã 2 / căn 2")
        if (directStreet == null)
        {
            var alleyBareMatch = Regex.Match(s, @"(?i)\b(?<loi>lối\s+\d+)\s+(?!Đường\b)(?<tail>[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-Za-zÀ-ỹĐđ]+){1,3})\b");
            if (alleyBareMatch.Success)
            {
                var stName = TakeProperNameTokens(alleyBareMatch.Groups["tail"].Value, minWords: 2, maxWords: 4);
                if (stName != null)
                    directStreet = $"{ToVietnameseTitleCase(alleyBareMatch.Groups["loi"].Value)} Đường {stName}";
            }
        }
        // 3b. Ngõ + Số/Tên đường không có chữ "Đường" ở giữa (ví dụ "ngõ Phùng Chí Kiên", "ngõ 268 Thăng Long", "ngõ Cao Lỗ")
        if (directStreet == null)
        {
            var bareNgoMatch = Regex.Match(s, @"(?i)\bngõ\s+(?:(?<ngonum>\d{1,4})\s+)?(?!Đường\b|của\b|ô\b|oto\b|rộng\b|thông\b|nông\b|\d+\s*m\b)(?<tail>[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-Za-zÀ-ỹĐđ]+){1,3})");
            if (bareNgoMatch.Success)
            {
                var stName = TakeProperNameTokens(bareNgoMatch.Groups["tail"].Value, minWords: 2, maxWords: 4);
                if (stName != null)
                {
                    var ngoNum = bareNgoMatch.Groups["ngonum"].Success ? bareNgoMatch.Groups["ngonum"].Value + " " : "";
                    directStreet = $"Ngõ {ngoNum}{stName}";
                }
            }
        }
        if (directStreet == null)
        {
            var houseMatch = Regex.Match(s, @"(?<!(?i:Quốc\s+lộ|Tỉnh\s+lộ|QL|Lối|Khối|Xóm|Thôn|Tổ|Ngõ|Mã|Căn|Tầng|Phòng|Lô)\s+)(?<![\d.,/])\b(?<num>\d{1,4}[A-Za-z]?)\s+(?<tail>(?:Đường\s+)?[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-ZĐÀ-Ỹ][a-zà-ỹđ]+){1,3})\b");
            if (houseMatch.Success)
            {
                var tailText = Regex.Replace(houseMatch.Groups["tail"].Value, @"^(?i)Đường\s+", "");
                var stName = TakeProperNameTokens(tailText, minWords: 2, maxWords: 4);
                if (stName != null && !Regex.IsMatch(stName, @"(?i)^(Tầng|Mặt|Phòng|Năm|Phút|Mét)\b"))
                    directStreet = $"{houseMatch.Groups["num"].Value} {stName}";
            }
        }

        // 4. Đường / Đại lộ / Phố + Tên riêng (chỉ lấy đúng tên đường sạch, loại bỏ mọi từ thừa xung quanh; ưu tiên tên đường cụ thể hơn tên Quốc lộ chung)
        foreach (Match sm in Regex.Matches(s, @"(?i)(?<prefix>\b(?:lối\s+\d+|ngõ(?:\s+của)?)\s+)?\b(?<kind>Đường(?:\s+kinh\s+doanh)?|Đại\s+lộ|(?<!(?:thành|mặt|dãy|khu|nhà)\s+)Phố)\s+(?!\d+\s*m\b|rộng\b|trước\b|nhựa\b|bê\s*tông\b|ô\s*tô\b|oto\b|thông\b|trục\b|dân\s*sinh\b|nội\s*bộ\b|vào\b|đi\b|bộ\b|lớn\b|to\b|quốc\s*lộ\b|ờ\b|à\b)(?<tail>\S+(?:\s+\S+){0,4})"))
        {
            var tail = sm.Groups["tail"].Value.TrimStart();
            var stName = TakeProperNameTokens(tail, minWords: 2, maxWords: 4);
            if (stName == null) continue;

            var kindLabel = sm.Groups["kind"].Value.StartsWith("Đại", StringComparison.OrdinalIgnoreCase) ? "Đại lộ"
                : sm.Groups["kind"].Value.StartsWith("Phố", StringComparison.OrdinalIgnoreCase) ? "Phố"
                : "Đường";

            var prefixRaw = sm.Groups["prefix"].Value.Trim();
            var prefixLabel = "";
            if (prefixRaw.StartsWith("lối", StringComparison.OrdinalIgnoreCase))
                prefixLabel = ToVietnameseTitleCase(prefixRaw) + " ";
            else if (prefixRaw.StartsWith("ngõ", StringComparison.OrdinalIgnoreCase))
                prefixLabel = "Ngõ ";

            var fullStreet = $"{prefixLabel}{kindLabel} {stName}";
            if (directStreet == null || directStreet.StartsWith("Quốc lộ 1A", StringComparison.OrdinalIgnoreCase))
            {
                directStreet = fullStreet;
                break;
            }
        }

        // Xác định trước Quận/Huyện/Tỉnh từ toàn khối để tránh nhầm các phường trùng tên giữa TP Vinh và TP Hà Tĩnh (như Phường Hà Huy Tập, Phường Trần Phú)
        foreach (var kd in KnownDistricts)
        {
            if (Contains(norm, kd.NormalizedKey))
            {
                district ??= kd.DistrictDisplay;
                province ??= kd.ProvinceDisplay;
                break;
            }
        }
        if (province == null)
        {
            if (Contains(norm, "ha tinh")) province = "Hà Tĩnh";
            else if (Contains(norm, "nghe an")) province = "Nghệ An";
        }

        // 5. Tra cứu Phường / Xã trong từ điển địa danh Nghệ An - Hà Tĩnh (khớp đúng tỉnh nếu đã biết)
        foreach (var kw in KnownWards)
        {
            if (!Contains(norm, kw.NormalizedKey)) continue;
            if (province != null && kw.ProvinceDisplay != province)
            {
                if (kw.NormalizedKey is "ha huy tap" or "tran phu" or "quang trung" && province == "Hà Tĩnh")
                {
                    if (!kw.AmbiguousWithStreet || Contains(norm, "phuong " + kw.NormalizedKey) || !Contains(norm, "duong " + kw.NormalizedKey))
                    {
                        ward = kw.WardDisplay;
                        district ??= "TP Hà Tĩnh";
                        break;
                    }
                }
                continue;
            }
            if (kw.AmbiguousWithStreet
                && !Contains(norm, "phuong " + kw.NormalizedKey)
                && !Contains(norm, "trung tam " + kw.NormalizedKey)
                && Contains(norm, "duong " + kw.NormalizedKey))
            {
                continue;
            }
            if (Contains(norm, "cho " + kw.NormalizedKey) && !Contains(norm, "phuong " + kw.NormalizedKey))
            {
                district ??= kw.DistrictDisplay;
                province ??= kw.ProvinceDisplay;
                continue;
            }

            ward = kw.WardDisplay;
            district ??= kw.DistrictDisplay;
            province ??= kw.ProvinceDisplay;
            break;
        }

        // 6. Bắt động Phường / Xã / Thị trấn nếu ngoài danh mục cố định (chỉ nhận tên 2 từ trở lên và không chứa từ chung "thành thị")
        if (ward == null)
        {
            foreach (Match wm in Regex.Matches(s, @"(?i)\b(?<wkind>Phường|Xã|Thị\s+trấn)\s+(?!thành\s+thị\b)(?<wtail>[^|\r\n,.;!?]{2,35})"))
            {
                var wName = TakeProperNameTokens(wm.Groups["wtail"].Value, minWords: 2, maxWords: 2);
                if (wName == null) continue;
                var wKind = wm.Groups["wkind"].Value.StartsWith("Phường", StringComparison.OrdinalIgnoreCase) ? "Phường"
                    : wm.Groups["wkind"].Value.StartsWith("Thị", StringComparison.OrdinalIgnoreCase) ? "Thị trấn"
                    : "Xã";
                ward = $"{wKind} {wName}";
                break;
            }
        }

        // 7. Tra cứu Quận / Huyện / Thành phố / Thị xã
        foreach (var kd in KnownDistricts)
        {
            if (Contains(norm, kd.NormalizedKey))
            {
                district ??= kd.DistrictDisplay;
                province ??= kd.ProvinceDisplay;
                break;
            }
        }

        if (province == null)
        {
            if (Contains(norm, "nghe an")) province = "Nghệ An";
            else if (Contains(norm, "ha tinh")) province = "Hà Tĩnh";
        }

        // 8. Mốc nổi bật ("gần sân bay Vinh", "gần chợ ...", "gần Đại học Vinh") nếu chưa có đường/phường
        if (nearby == null)
        {
            var lm = Regex.Match(s, @"(?i)\bgần\s+(sân\s+bay\s+Vinh|Quảng\s+trường(?:\s+Hồ\s+Chí\s+Minh)?|Đại\s+học\s+(?:Vinh|Y\s+Khoa\s+Vinh|Kinh\s+tế)|Bệnh\s+viện\s+(?:Cửa\s+Đông|Ba\s+Lan| Hữu\s+Nghị)|chợ\s+[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-ZĐÀ-Ỹ][a-zà-ỹđ]+)?)");
            if (lm.Success)
                nearby = "Gần " + ToVietnameseTitleCase(lm.Groups[1].Value);
        }

        return new AddressParts(subLocal, directStreet, ward, district, province, nearby);
    }

    private static string ComposeAddressParts(AddressParts p)
    {
        var segments = new List<string>();

        void AddUnique(string? part)
        {
            if (string.IsNullOrWhiteSpace(part)) return;
            var normPart = Normalize(part);
            // Tránh lặp địa danh trùng tên (ví dụ "Xã Quỳ Hợp" và huyện "Quỳ Hợp")
            if (segments.Any(existing =>
            {
                var normEx = Normalize(existing);
                return normEx.Contains(normPart, StringComparison.Ordinal) || normPart.Contains(normEx, StringComparison.Ordinal);
            }))
            {
                return;
            }
            segments.Add(part);
        }

        AddUnique(p.SubLocal);
        AddUnique(p.DirectStreet);
        AddUnique(p.Ward);
        AddUnique(p.District);

        // Chỉ gắn thêm Tỉnh nếu chưa có TP Vinh / TP Hà Tĩnh hoặc là huyện/xã ngoại thành
        if (!string.IsNullOrWhiteSpace(p.Province)
            && (p.District == null || (!p.District.StartsWith("TP ", StringComparison.Ordinal) && !p.District.StartsWith("TX ", StringComparison.Ordinal))))
        {
            AddUnique(p.Province);
        }

        return segments.Count > 0 ? string.Join(", ", segments) : "";
    }

    /// <summary>
    /// Bóc tách địa chỉ chuẩn xác và sạch nhiễu:
    /// - Làm sạch từ thừa trên Tiêu đề.
    /// - Nếu Tiêu đề chưa có địa chỉ hoặc còn thiếu Đường / Phường / Huyện-TP thì tự động đọc trong Video để ghép thành địa chỉ đầy đủ, đúng chuẩn.
    /// </summary>
    public static string ExtractAddress(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return "—";

        var (titleSec, videoSec, fullBody, poi, hasStructuredVideo) = SplitStructuredSections(content);

        if (hasStructuredVideo)
        {
            var t = ParseAddressParts(titleSec);
            var v = ParseAddressParts(videoSec);

            var merged = new AddressParts(
                SubLocal: t.SubLocal ?? v.SubLocal,
                DirectStreet: t.DirectStreet ?? v.DirectStreet,
                Ward: t.Ward ?? v.Ward,
                District: t.District ?? v.District,
                Province: t.Province ?? v.Province,
                Nearby: t.Nearby ?? v.Nearby);

            // Nếu cả tiêu đề và lời thoại đều thiếu Đường & Phường, bổ sung thêm từ vị trí ghim (POI) nếu có
            if (merged.DirectStreet == null && merged.Ward == null && !string.IsNullOrWhiteSpace(poi))
            {
                var p = ParseAddressParts(poi);
                merged = merged with
                {
                    DirectStreet = merged.DirectStreet ?? p.DirectStreet,
                    Ward = merged.Ward ?? p.Ward,
                    District = merged.District ?? p.District,
                    Province = merged.Province ?? p.Province
                };
            }

            var composed = ComposeAddressParts(merged);
            if (!string.IsNullOrWhiteSpace(composed))
                return composed;
        }
        else
        {
            var single = ComposeAddressParts(ParseAddressParts(fullBody));
            if (!string.IsNullOrWhiteSpace(single))
                return single;
        }

        return "—";
    }

    public static string FormatVndReadable(decimal vnd)
    {
        if (vnd >= 1_000_000_000m)
        {
            var billions = Math.Floor(vnd / 1_000_000_000m);
            var remMillions = Math.Round((vnd - billions * 1_000_000_000m) / 1_000_000m);
            if (remMillions >= 1000m) { billions += 1m; remMillions = 0m; }
            if (remMillions <= 0m) return $"{billions:0} tỷ";
            return $"{billions:0} tỷ {remMillions:000}";
        }
        if (vnd >= 1_000_000m)
        {
            var millions = vnd / 1_000_000m;
            return millions == Math.Floor(millions) ? $"{millions:0} triệu" : $"{millions:0.##} triệu";
        }
        return $"{vnd:N0} đ";
    }

    public static string FormatPriceRange(decimal? minVnd, decimal? maxVnd)
    {
        if (!minVnd.HasValue && !maxVnd.HasValue) return "—";
        var lo = minVnd ?? maxVnd!.Value;
        var hi = maxVnd ?? minVnd!.Value;
        if (lo <= 0 && hi <= 0) return "—";
        if (lo == hi) return FormatVndReadable(lo);
        return $"{FormatVndReadable(lo)} - {FormatVndReadable(hi)}";
    }

    public static string Normalize(string text)
    {
        // Phân biệt "một tí / tí thôi / tí xíu" (= một chút) và "tỏi" (= tỷ slang) trước khi bỏ dấu
        var pre = Regex.Replace(text, @"(?i)\b(một|1)\s+tí\b|\btí\s+(thôi|xíu|nữa)\b", "một chút");
        pre = Regex.Replace(pre, @"(?i)\b(\d+(?:[.,]\d+)?)\s+tỏi\b", "$1 tỷ");
        return string.Concat(pre.ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).Replace('đ', 'd')
            .Normalize(NormalizationForm.FormC);
    }

    /// <summary>Chuẩn hóa toàn diện cách đọc giá bằng lời nói trong video TikTok &amp; lỗi OCR khung hình.</summary>
    private static string NormalizeSpokenAndOcr(string normalized)
    {
        var s = normalized;

        // 1. OCR lỗi chữ m2 thành n2 sau nhãn S / DT ("s 118n2" -> "s 118m2") và OCR dính chữ "Hö4ty" / "Hon4ty" -> "hon 4 ty"
        s = Regex.Replace(s, @"\b(s|dt|dien\s*tich)\s*[:\-]?\s*(\d{2,4})\s*n2\b", "$1 $2m2", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\bho\s*(\d{1,2})\s*(ty|ti)\b", "$1.x ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\bhon\s*(\d{1,2})\s*(ty|ti)\b", "$1.x ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 2. Số hàng chục bằng lời trước "tỷ": "mười tỷ" -> "10 tỷ", "mười lăm tỷ" -> "15 tỷ", "hai mươi tỷ" -> "20 tỷ"
        s = Regex.Replace(s, @"\bmuoi\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)\s+(?=ty\b|ti\b|phay\b|cham\b)", m =>
            "1" + SpokenDigits[m.Groups[1].Value] + " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\bmuoi\s+(?=ty\b|ti\b|phay\b|cham\b)", "10 ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(hai|ba|bon|nam|sau|bay|tam|chin)\s+muoi(?:\s+(mot|mos|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin))?\s+(?=ty\b|ti\b)", m =>
        {
            var tens = SpokenDigits[m.Groups[1].Value];
            var ones = m.Groups[2].Success ? SpokenDigits[m.Groups[2].Value] : "0";
            return tens + ones + " ";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 3. Chữ số đơn bằng lời trước "tầng / tỷ / phẩy / chấm / trăm"
        s = Regex.Replace(s, @"\b(mot|hai|ba|bon|nam|sau|bay|tam|chin)\s+(?=tang\b|ty\b|ti\b|phay\b|cham\b|tram\b)", m =>
            SpokenDigits.TryGetValue(m.Groups[1].Value, out var d) ? d + " " : m.Value,
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 4. Lược bỏ số 1 trước "tỷ" trong khẩu ngữ Nghệ An/Hà Tĩnh: "giá chỉ tỷ rưỡi", "lô này tỷ tư", "nhỉnh tỷ tám", "tài chính tỷ x"
        s = Regex.Replace(s, @"\b(gia(?:\s*chi|\s*ban|\s*chao)?|chi(?:\s*co|\s*con)?|nhinh|hon|tam|loanh\s*quanh|tai\s*chinh|nay(?:\s*con)?)\s+(?:la\s+)?ty\s+ruoi\b",
            "$1 1.5 ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(gia(?:\s*chi|\s*ban|\s*chao)?|chi(?:\s*co|\s*con)?|nhinh|hon|tam|loanh\s*quanh|tai\s*chinh|nay(?:\s*con)?)\s+(?:la\s+)?ty\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin|x+|\d{1,3})\b", m =>
        {
            var rawSub = m.Groups[2].Value;
            var sub = SpokenDigits.TryGetValue(rawSub, out var mapped) ? mapped : rawSub;
            return $"{m.Groups[1].Value} 1 ty {sub}";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 5. Hàng trăm triệu bằng lời: "8 trăm rưỡi" -> "850 triệu", "8 trăm 50 triệu" -> "850 triệu", "8 trăm triệu" -> "800 triệu", "8 trăm x" -> "8xx triệu"
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+ruoi(?:\s*(?:trieu|tr|cu))?\b", "${1}50 trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)(?:\s*muoi)?\s*(?:trieu|tr|cu)\b", m =>
            $"{m.Groups[1].Value}{SpokenDigits[m.Groups[2].Value]}0 trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+(\d{2})\s*(?:trieu|tr|cu)\b", "${1}${2} trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+(x+)(?:\s*(?:trieu|tr|cu))?\b", "${1}${2} trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s*(?:trieu|tr|cu)\b", "${1}00 trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 6. Số thập phân đọc bằng "phẩy" / "chấm" (hỗ trợ cả chữ số bằng lời đứng sau: "3 phẩy năm tỷ" -> "3.5 tỷ", "7 phẩy x tỷ" -> "7.x tỷ")
        s = Regex.Replace(s, @"\b(\d{1,2})\s+(?:phay|cham)\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)\s*(ty|ti|trieu|tr)\b", m =>
            $"{m.Groups[1].Value}.{SpokenDigits[m.Groups[2].Value]} {m.Groups[3].Value}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s+(?:phay|cham)\s+(x+|\d{1,2})\s*(ty|ti|trieu|tr)\b", "$1.$2 $3", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 7. "3 tỷ rưỡi" -> "3.5 tỷ", "5 triệu rưỡi" -> "5.5 triệu", "3 tỷ ba" -> "3 tỷ 3", "2 tỷ chín 50" -> "2 tỷ 950"
        s = Regex.Replace(s, @"\b(\d{1,2})\s*(ty|ti|trieu|tr)\s+ruoi\b", "$1.5 $2", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*(ty|ti)\s+(khong|linh|le)\s+(mot|hai|ba|bon|tu|nam|sau|bay|tam|chin)\b", m =>
            $"{m.Groups[1].Value} {m.Groups[2].Value} 0{SpokenDigits[m.Groups[4].Value]}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*(ty|ti)\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)(?:\s+(\d{1,2}))?\b", m =>
        {
            var d = SpokenDigits[m.Groups[3].Value];
            var tail = m.Groups[4].Success ? m.Groups[4].Value : "";
            return $"{m.Groups[1].Value} {m.Groups[2].Value} {d}{tail}";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 8. Lời thoại ASR TikTok viết tắt "giá chỉ hơn 4 T", "loanh quanh hơn 6 T", "nhỉnh 2T", "6 T x" (tránh cụm "giảm sâu hơn 2T")
        s = Regex.Replace(s, @"(?<!(?:giam|sau|bot)\s+)\b(?:gia(?:\s*chi|\s*ban)?\s+)?(?:loanh\s*quanh\s+)?(?:hon|nhinh)\s+(\d{1,2})\s*t\b(?!\s*ang)", "$1.x ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*t\s+(x+)\b", "$1.$2 ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*t\s+(\d{1,3})\b(?!\s*(?:tang|thang|tuoi))", "$1 ty $2", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 9. "gia 6 x x" -> "gia 6.xx ty"
        s = Regex.Replace(s, @"\b(gia(?:\s*ban|\s*chao|\s*chi)?|tai\s*chinh)\s+(\d{1,2})\s+x\s*x(?:\s*x)?\b", "$1 $2.xx ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        return s;
    }

    private static decimal? ParseNumber(string value)
    {
        if (Regex.IsMatch(value, @"^\d{1,3}([.,]\d{3})+$", RegexOptions.None, TimeSpan.FromSeconds(1)))
            value = value.Replace(".", "").Replace(",", "");
        else if (value.Count(c => c is '.' or ',') <= 1) value = value.Replace(',', '.');
        else return null;
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }

    private static bool Contains(string text, string phrase) => Matches(text, @"(?<!\w)" + Regex.Escape(phrase) + @"(?!\w)").Count > 0;

    private static (decimal Min, decimal Max) BuildMaskedBillionRange(decimal billions, string knownSubDigits)
    {
        var baseVnd = billions * 1_000_000_000m;
        if (string.IsNullOrEmpty(knownSubDigits))
            return (baseVnd + 1_000_000m, baseVnd + 999_000_000m);
        if (knownSubDigits.Length == 1)
        {
            var sub = decimal.Parse(knownSubDigits, CultureInfo.InvariantCulture) * 100_000_000m;
            return (baseVnd + sub + 1_000_000m, baseVnd + sub + 99_000_000m);
        }
        var sub2 = decimal.Parse(knownSubDigits[..2], CultureInfo.InvariantCulture) * 10_000_000m;
        return (baseVnd + sub2 + 1_000_000m, baseVnd + sub2 + 9_000_000m);
    }

    /// <summary>Kiểm tra hai mức giá (hoặc khoảng giá) có khớp / nằm trong nhau không.</summary>
    public static bool PricesMatch(decimal aMin, decimal aMax, decimal bMin, decimal bMax)
    {
        if (aMin == bMin && aMax == bMax)
            return true;

        // Giao nhau (ví dụ tiêu đề ghi "6xxx tỷ" [6.001B..6.999B] và trong video đọc "6 tỷ 500" [6.5B])
        if (Math.Max(aMin, bMin) <= Math.Min(aMax, bMax))
            return true;

        // Sai số làm tròn nhỏ <= 5%
        var midA = (aMin + aMax) / 2m;
        var midB = (bMin + bMax) / 2m;
        var maxMid = Math.Max(midA, midB);
        return maxMid > 0 && Math.Abs(midA - midB) / maxMid <= 0.05m;
    }

    /// <summary>
    /// Đối chiếu giá giữa Tiêu đề video và Nội dung đọc trong video theo đúng quy tắc:
    /// - Nếu giá trong video khớp với tiêu đề video -> giữ nguyên giá của tiêu đề.
    /// - Nếu tiêu đề không có giá -> lấy giá đã đọc được từ trong video ra.
    /// - Nếu tiêu đề có giá mà video không nêu giá -> giữ nguyên giá của tiêu đề.
    /// </summary>
    public static (decimal? PriceMin, decimal? PriceMax, string PriceSource) ResolveTitleAndVideoPrice(
        string? titleOrCaption,
        string? videoInnerContent)
    {
        var titleNorm = string.IsNullOrWhiteSpace(titleOrCaption)
            ? ""
            : NormalizeSpokenAndOcr(Normalize(CleanIcons(titleOrCaption)).Replace('²', '2'));
        var videoNorm = string.IsNullOrWhiteSpace(videoInnerContent)
            ? ""
            : NormalizeSpokenAndOcr(Normalize(CleanIcons(videoInnerContent)).Replace('²', '2'));

        var (tLo, tHi) = titleNorm.Length > 0 ? ExtractPriceRangeFromNormalized(titleNorm) : (null, null);
        var (vLo, vHi) = videoNorm.Length > 0 ? ExtractPriceRangeFromNormalized(videoNorm) : (null, null);

        if (tLo.HasValue && tHi.HasValue)
        {
            if (vLo.HasValue && vHi.HasValue)
            {
                if (PricesMatch(tLo.Value, tHi.Value, vLo.Value, vHi.Value))
                    return (tLo, tHi, "Khớp tiêu đề & video");

                // Trường hợp tiêu đề chỉ ghi số cọc nhỏ (< 500tr) nhưng trong video nói rõ tổng giá bán tiền tỷ -> lấy tổng giá trong video;
                // còn lại giữ nguyên mức giá đã ghi trên tiêu đề
                if (tHi.Value < 500_000_000m && vLo.Value >= 800_000_000m)
                    return (vLo, vHi, "Đọc từ trong video");

                return (tLo, tHi, "Từ tiêu đề video");
            }
            return (tLo, tHi, "Từ tiêu đề video");
        }

        if (vLo.HasValue && vHi.HasValue)
            return (vLo, vHi, "Đọc từ trong video");

        return (null, null, "");
    }

    public static (decimal? ExactPrice, decimal? PriceMin, decimal? PriceMax) ExtractPriceInfo(string? rawContent)
    {
        var (lo, hi) = ExtractPriceRange(rawContent);
        if (!lo.HasValue || !hi.HasValue) return (null, null, null);
        return lo.Value == hi.Value ? (lo.Value, null, null) : (null, lo.Value, hi.Value);
    }

    public static (decimal? PriceMin, decimal? PriceMax) ExtractPriceRange(string? rawContent)
    {
        if (string.IsNullOrWhiteSpace(rawContent)) return (null, null);
        var (titleSec, videoSec, fullBody, _, hasStructuredVideo) = SplitStructuredSections(rawContent);

        if (hasStructuredVideo)
        {
            var (lo, hi, _) = ResolveTitleAndVideoPrice(titleSec, videoSec);
            return (lo, hi);
        }

        var fullNorm = NormalizeSpokenAndOcr(Normalize(CleanIcons(fullBody)).Replace('²', '2'));
        return ExtractPriceRangeFromNormalized(fullNorm);
    }

    private static (decimal? PriceMin, decimal? PriceMax) ExtractPriceRangeFromNormalized(string normalizedText)
    {
        var hasSaleIntent = Matches(normalizedText, @"\b(ban\s+nha|ban\s+dat|can\s+ban|chao\s+ban|gia\s+ban|sang\s+nhuong)\b").Count > 0;
        var isRentalContext = !hasSaleIntent && Matches(normalizedText, @"\b(cho\s+thue|can\s+thue|tim\s+thue|thue\s+nha|thue\s+dat|thue\s+can\s+ho|thue\s+chung\s+cu|thue\s+mat\s+bang|phong\s+tro|nha\s+tro)\b").Count > 0;

        // Loại bỏ cục bộ các cụm đơn giá /m2 để không làm hỏng tổng giá nếu lời thoại video nhắc cả hai ("25tr/m2, tổng 2.5 tỷ")
        var priceText = Regex.Replace(
            normalizedText,
            @"(?<![\w.,])" + Number + @"\s*(?:ty|ti|trieu|tr|cu|vnd|dong)?\s*(?:/\s*(?:m2|met)\b|\b(?:moi|tren|1|mot)\s+m2\b)",
            " ",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        // Với bài BÁN (không phải cho thuê), loại bỏ cục bộ cụm trả góp / dòng tiền theo tháng ("5 triệu mỗi tháng") thay vì hủy toàn bộ lời thoại
        if (!isRentalContext)
        {
            priceText = Regex.Replace(
                priceText,
                @"(?<![\w.,])" + Number + @"\s*(?:ty|ti|trieu|tr|cu|vnd|dong)\s*(?:/\s*(?:thang|th|nam|ngay)\b|\b(?:moi|tren|1|mot)\s+(?:thang|nam|ngay)\b)",
                " ",
                RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1));
        }

        // Loại bỏ cụm giảm giá / cắt lỗ / đặt cọc / vay ngân hàng ("giảm sâu hơn 2 tỷ", "cọc 100 triệu")
        priceText = Regex.Replace(
            priceText,
            @"\b(?:giam(?:\s+sau)?(?:\s+hon)?|cat\s+lo|bot(?:\s+loc)?|chiet\s+khau|dat\s+coc|coc(?:\s+truoc)?|tra\s+truoc|ho\s+tro\s+vay|vay(?:\s+ngan\s+hang)?)\s+(?:hon\s+|toi\s+|den\s+)?\d+(?:[.,](?:\d+|x+))?\s*(?:ty|ti|t\b|trieu|tr\b|cu\b)",
            " ",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        // 1. Dạng "1 tỷ 7xx", "4 tỷ xxx", "1 tỷ 75x"
        var maskedAfterTy = Matches(priceText, @"(?<![\w.,])(?<maj>\d{1,4})\s*(?:ty|ti)\s*(?<sub>\d{0,2})x+(?:\s*(?:trieu|tr))?(?!\w)");
        if (maskedAfterTy.Count >= 1)
        {
            var maj = decimal.Parse(maskedAfterTy[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = maskedAfterTy[0].Groups["sub"].Value;
            return BuildMaskedBillionRange(maj, sub);
        }

        // 2. Dạng "1.7xx tỷ", "7.x tỷ", "6xxx tỷ"
        var maskedBeforeTy = Matches(priceText, @"(?<![\w.,])(?<maj>\d{1,4})(?:[.,](?<sub>\d{0,2}))?x+\s*(?:ty|ti)(?![a-z])");
        if (maskedBeforeTy.Count >= 1)
        {
            var maj = decimal.Parse(maskedBeforeTy[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = maskedBeforeTy[0].Groups["sub"].Value;
            return BuildMaskedBillionRange(maj, sub);
        }

        // 3. Dạng "8xx triệu", "85x tr"
        var maskedTrieu = Matches(priceText, @"(?<![\w.,])(?<known>\d{1,2})(?<xs>x{1,2})\s*(?:trieu|tr|cu)(?!\w)");
        if (maskedTrieu.Count >= 1)
        {
            var known = maskedTrieu[0].Groups["known"].Value;
            if (known.Length == 1)
            {
                var baseVal = decimal.Parse(known, CultureInfo.InvariantCulture) * 100_000_000m;
                return (baseVal + 1_000_000m, baseVal + 99_000_000m);
            }
            var baseVal2 = decimal.Parse(known, CultureInfo.InvariantCulture) * 10_000_000m;
            return (baseVal2 + 1_000_000m, baseVal2 + 9_000_000m);
        }

        // 4. Dạng viết tắt sau nhãn: "giá bán: 4.x", "tài chính 1.7x"
        var shortLabeledTy = Matches(priceText, @"\b(?:gia\s*ban|gia\s*chao|tai\s*chinh|gia)\s*[:\-]?\s*(?<maj>\d{1,2})[.,](?<sub>\d{0,2})x+\b");
        if (shortLabeledTy.Count >= 1)
        {
            var maj = decimal.Parse(shortLabeledTy[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = shortLabeledTy[0].Groups["sub"].Value;
            return BuildMaskedBillionRange(maj, sub);
        }

        // 5. Khoảng giá tường minh: "1.7 - 1.8 tỷ", "800 - 900 triệu"
        var explicitRange = Matches(priceText, @"(?<![\w.,])(?<n1>" + Number + @")\s*(?:-|–|den|toi)\s*(?<n2>" + Number + @")\s*(?<unit>ty|ti|trieu|tr)\b");
        if (explicitRange.Count == 1)
        {
            var n1 = ParseNumber(explicitRange[0].Groups["n1"].Value);
            var n2 = ParseNumber(explicitRange[0].Groups["n2"].Value);
            var mult = explicitRange[0].Groups["unit"].Value is "ty" or "ti" ? 1_000_000_000m : 1_000_000m;
            if (n1.HasValue && n2.HasValue && n1.Value <= n2.Value)
                return (n1.Value * mult, n2.Value * mult);
        }

        // 6. Ưu tiên mức giá chốt hiện tại ("chỉ còn 3,8 tỷ", "nay bán 3 tỷ 3", "giá chào bán ... là 2,8 tỷ")
        var currentAskingCompound = Matches(priceText, @"\b(?:chi\s*con|nay\s*(?:ban|con|giam\s*con)|gia\s*(?:chi(?:\s*co)?(?:\s*la)?|ban|chao)?|chao\s*ban[^.;!\r\n]{0,35}?la|tong\s*gia|tai\s*chinh)\s*[:\-]?\s*(?<maj>\d{1,4})\s*(?:ty|ti)\s*(?<min>\d{1,3})(?:\s*(?:trieu|tr))?(?![a-z0-9])");
        if (currentAskingCompound.Count >= 1)
        {
            var m = currentAskingCompound[0];
            var maj = decimal.Parse(m.Groups["maj"].Value, CultureInfo.InvariantCulture);
            var minVal = decimal.Parse(m.Groups["min"].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
            var exact = maj * 1_000_000_000m + minVal * 1_000_000m;
            return (exact, exact);
        }

        // 7. Dạng chính xác gộp: "1 tỷ 750", "3ty3", "1ty390#nhadat" (và "5tr5" khi cho thuê)
        var compoundMatches = Matches(priceText, @"(?<![\w.,])(?<maj>\d{1,4})\s*(?<unit>ty|ti|trieu|tr)\s*(?<min>\d{1,3})(?:\s*(?:trieu|tr|nghin|k))?(?![a-z0-9])");
        if (compoundMatches.Count >= 1)
        {
            var m = compoundMatches[0];
            var maj = decimal.Parse(m.Groups["maj"].Value, CultureInfo.InvariantCulture);
            var isBillion = m.Groups["unit"].Value is "ty" or "ti";
            var minVal = decimal.Parse(m.Groups["min"].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
            var exact = isBillion
                ? maj * 1_000_000_000m + minVal * 1_000_000m
                : maj * 1_000_000m + minVal * 1_000m;
            return (exact, exact);
        }

        // 8. Ưu tiên câu chốt giá mới nhất nếu lời thoại nhắc giá cũ -> giá mới ("trước 4 tỷ nay chỉ còn 3,5 tỷ")
        var discountedToPrice = Matches(priceText, @"\b(?:chi\s*con|nay\s*(?:con|ban)|ha\s*(?:xuong\s*)?con)\s*(?<n>" + Number + @")\s*(?<unit>ty|ti|trieu|tr)\b");
        if (discountedToPrice.Count >= 1)
        {
            var last = discountedToPrice[^1];
            var n = ParseNumber(last.Groups["n"].Value);
            var mult = last.Groups["unit"].Value is "ty" or "ti" ? 1_000_000_000m : 1_000_000m;
            if (n.HasValue)
            {
                var exact = n.Value * mult;
                return (exact, exact);
            }
        }

        var labeledPrice = Matches(priceText, @"\b(?:gia\s*(?:ban|chao|chi)?|muc\s*gia[^.;!\r\n]{0,35}?la|chao\s*ban(?:\s+[^.;!\r\n\d]{0,30}?)?|tong\s*gia|tai\s*chinh)\s*[:\-]?\s*(?:chi\s+|la\s+|khoang\s+|tam\s+|loanh\s*quanh\s+)?(?<n>" + Number + @")\s*(?<unit>ty|ti|trieu|tr)\b");
        if (labeledPrice.Count >= 1)
        {
            var n = ParseNumber(labeledPrice[0].Groups["n"].Value);
            var mult = labeledPrice[0].Groups["unit"].Value is "ty" or "ti" ? 1_000_000_000m : 1_000_000m;
            if (n.HasValue)
            {
                var exact = n.Value * mult;
                return (exact, exact);
            }
        }

        // 9. Dạng chuẩn một con số: "2,5 tỷ", "850 triệu"
        var priceMatches = Matches(priceText, @"(?<![\w.,])(?<n>" + Number + @")\s*(?<unit>ty|ti|trieu|tr|cu|vnd|dong)(?!\w)");
        var prices = priceMatches.Select(m =>
        {
            var n = ParseNumber(m.Groups["n"].Value);
            var multiplier = m.Groups["unit"].Value switch { "ty" or "ti" => 1_000_000_000m, "trieu" or "tr" or "cu" => 1_000_000m, _ => 1m };
            return n <= 9999999999999999.99m / multiplier ? n * multiplier : null;
        }).Where(p => p.HasValue).Select(p => p!.Value).Distinct().ToArray();

        if (prices.Length >= 1) return (prices[0], prices[0]);

        // 10. Dạng viết tắt TikTok "tài chính 2.5T", "giá 3T2", "chỉ 4T"
        var shortT = Matches(priceText, @"\b(?:tai\s*chinh|gia(?:\s*chi|\s*ban)?|chi(?:\s*co)?)\s*[:\-]?\s*(?<maj>\d{1,2})(?:[.,](?<sub>\d{1,2}))?\s*t\b(?!\s*ang)");
        if (shortT.Count >= 1)
        {
            var maj = decimal.Parse(shortT[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = shortT[0].Groups["sub"].Success
                ? decimal.Parse(shortT[0].Groups["sub"].Value.PadRight(3, '0'), CultureInfo.InvariantCulture) * 1_000_000m
                : 0m;
            var exact = maj * 1_000_000_000m + sub;
            return (exact, exact);
        }

        return (null, null);
    }

    private static decimal? ExtractAreaFromNormalized(string text)
    {
        var areas = Matches(text, @"(?<![\w.,])(?<n>" + Number + @")\s*(?:m2|met vuong)(?!\w)")
            .Select(m => ParseNumber(m.Groups["n"].Value))
            .Where(n => n is >= 10m and <= 9999999999.99m)
            .Distinct()
            .ToArray();
        return areas.Length >= 1 ? areas[0] : null;
    }

    private static string? ExtractTypeFromNormalized(string text)
    {
        var withoutHashtags = Regex.Replace(text, @"#\S+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var proseForType = Regex.Replace(
            withoutHashtags,
            @"\b(?:(?:re|tot|dep|rong)\s+hon\s+(?:chung\s+cu|can\s+ho|biet\s+thu)|(?:phu\s+hop|thich\s+hop|co\s+the\s+lam|lam|xay(?:\s+dung)?)\s+[^.;!\r\n#]{0,60}?(?:biet\s+thu(?:\s+vuon)?|chung\s+cu|can\s+ho))\b",
            " ",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        var fromProse = new[]
        {
            ("Biệt thự", new[] { "biet thu" }),
            ("Chung cư", new[] { "chung cu" }),
            ("Căn hộ", new[] { "can ho" }),
            ("Đất nền", new[] { "ban dat", "mua dat", "lo dat", "dat nen", "dat dep", "dat mat tien", "dat tho cu", "dat dau gia", "tach 2 lo", "tach 3 lo", "dat 2 mat tien" }),
            ("Nhà", new[] { "ban nha", "mua nha", "thue nha", "can nha", "can goc", "can lien ke", "nha pho", "nha rieng", "nha dep", "nha mat tien", "nha trung tam", "nha duong", "nha 1 tang", "nha 2 tang", "nha 3 tang", "nha 4 tang", "nha 5 tang", "nha cap 4" })
        }.Where(t => t.Item2.Any(p => Contains(proseForType, p)))
         .Select(t => t.Item1)
         .FirstOrDefault();

        if (fromProse != null)
            return fromProse;

        if (text.Contains("#bietthu", StringComparison.Ordinal)) return "Biệt thự";
        if (text.Contains("#chungcu", StringComparison.Ordinal)) return "Chung cư";
        if (text.Contains("#canho", StringComparison.Ordinal)) return "Căn hộ";
        if (text.Contains("#datnen", StringComparison.Ordinal) || text.Contains("#datthocu", StringComparison.Ordinal)) return "Đất nền";
        return null;
    }

    private static bool HasNgheAnPlace(string s) =>
        Contains(s, "nghe an") || Contains(s, "tp vinh") || Contains(s, "tp.vinh") || Contains(s, "thanh pho vinh")
        || Contains(s, "cua lo") || Contains(s, "do luong") || Contains(s, "dien chau") || Contains(s, "nghi loc")
        || Contains(s, "hung nguyen") || Contains(s, "quynh luu") || Contains(s, "quy hop") || Contains(s, "nam dan")
        || Contains(s, "tan ky") || Contains(s, "yen thanh") || Contains(s, "thanh chuong") || Contains(s, "thai hoa")
        || Contains(s, "hoang mai") || Contains(s, "nghia dan") || Contains(s, "anh son") || Contains(s, "con cuong")
        || Contains(s, "truong thi") || Contains(s, "hung binh") || Contains(s, "hung dung") || Contains(s, "vinh phu")
        || Contains(s, "vinh tan") || Contains(s, "vinh loc") || Contains(s, "truong vinh") || Contains(s, "thanh vinh")
        || Contains(s, "nghi phu") || Contains(s, "nghi kim") || Contains(s, "quan bau") || Contains(s, "ben thuy");

    private static bool HasHaTinhPlace(string s) =>
        Contains(s, "ha tinh") || Contains(s, "tp ha tinh") || Contains(s, "thanh pho ha tinh")
        || Contains(s, "hong linh") || Contains(s, "ky anh") || Contains(s, "nghi xuan") || Contains(s, "duc tho")
        || Contains(s, "huong son") || Contains(s, "huong khe") || Contains(s, "can loc") || Contains(s, "cam xuyen")
        || Contains(s, "thach ha") || Contains(s, "loc ha") || Contains(s, "vu quang") || Contains(s, "thanh sen")
        || Contains(s, "bac ha") || Contains(s, "nam ha") || Contains(s, "tan giang") || Contains(s, "thach quy")
        || Contains(s, "thach linh") || Contains(s, "dai nai") || Contains(s, "van yen");

    private static string? ExtractProvinceFromNormalized(string text, IReadOnlyList<string> provinces)
    {
        // 1. Ưu tiên tuyệt đối phần câu văn địa chỉ thật (bỏ hashtag spam kiểu #bdsnghean #bdshatinh gắn chung mọi bài)
        var prose = Regex.Replace(text, @"#\S+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        var proseProvinces = provinces.Where(p => Contains(prose, Regex.Replace(Normalize(p),
            @"^(?:tinh|thanh pho)\s+", "", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))).Distinct().ToArray();
        if (proseProvinces.Length == 1)
            return proseProvinces[0];

        var hasHaTinh = HasHaTinhPlace(prose);
        var hasNgheAn = HasNgheAnPlace(prose);
        if (hasHaTinh && !hasNgheAn) return "Hà Tĩnh";
        if (hasNgheAn && !hasHaTinh) return "Nghệ An";

        // 2. Nếu câu văn không ghi địa danh mới xét đến hashtag
        var tagHaTinh = Regex.IsMatch(text, @"(?:#|\b)(?:bds|nhadat)?(?:hatinh|tphatinh|honglinh|kyanh|ductho)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var tagNgheAn = Regex.IsMatch(text, @"(?:#|\b)(?:bds|nhadat)?(?:nghean|tpvinh|bdsvinh|cualo|doluong)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (tagHaTinh && !tagNgheAn) return "Hà Tĩnh";
        if (tagNgheAn && !tagHaTinh) return "Nghệ An";

        return null;
    }

    public static ExtractedProperty Extract(string content, IReadOnlyList<string> provinces, IReadOnlyList<WardCandidate> wards)
    {
        var (titleRaw, videoRaw, fullRaw, poiRaw, hasStructuredVideo) = SplitStructuredSections(content ?? "");
        var titleNorm = NormalizeSpokenAndOcr(Normalize(CleanIcons(titleRaw)).Replace('²', '2'));
        var fullNorm = NormalizeSpokenAndOcr(Normalize(CleanIcons(fullRaw + (poiRaw != null ? "\n" + poiRaw : ""))).Replace('²', '2'));

        var area = (titleNorm.Length > 0 ? ExtractAreaFromNormalized(titleNorm) : null) ?? ExtractAreaFromNormalized(fullNorm);

        decimal? rawLo, rawHi;
        if (hasStructuredVideo)
        {
            (rawLo, rawHi, _) = ResolveTitleAndVideoPrice(titleRaw, videoRaw);
        }
        else
        {
            (rawLo, rawHi) = ExtractPriceRangeFromNormalized(fullNorm);
        }

        decimal? exactPrice = rawLo.HasValue && rawHi.HasValue && rawLo.Value == rawHi.Value ? rawLo.Value : null;
        decimal? priceMin = rawLo.HasValue && rawHi.HasValue && rawLo.Value != rawHi.Value ? rawLo.Value : null;
        decimal? priceMax = rawLo.HasValue && rawHi.HasValue && rawLo.Value != rawHi.Value ? rawHi.Value : null;

        var detectedType = (titleNorm.Length > 0 ? ExtractTypeFromNormalized(titleNorm) : null) ?? ExtractTypeFromNormalized(fullNorm);
        var province = (titleNorm.Length > 0 ? ExtractProvinceFromNormalized(titleNorm, provinces) : null) ?? ExtractProvinceFromNormalized(fullNorm, provinces);

        var foundWards = wards.Where(w => province != null && w.Province == province)
            .Where(w =>
            {
                var name = Normalize(w.Name);
                var bare = Regex.Replace(name, @"^(?:phuong|xa|thi tran)\s+", "");
                return Contains(fullNorm, name.StartsWith("phuong ") || name.StartsWith("xa ") || name.StartsWith("thi tran ")
                        ? name : "phuong " + name)
                    || Contains(fullNorm, "xa " + bare)
                    || Contains(fullNorm, "p. " + bare)
                    || Contains(fullNorm, "p." + bare);
            }).Distinct().ToArray();
        var ward = foundWards.Length == 1 ? foundWards[0].Name : null;
        return new(exactPrice, priceMin, priceMax, area, detectedType, province, ward);
    }

    private static (string? ContentType, string? TransactionType) ClassifyContentAndTransaction(string normalizedText)
    {
        var isAdviceOrBrokerPitch = Regex.IsMatch(
            normalizedText,
            @"(?:muon\s+mua\s+(?:dat|nha)\s+an\s+toan|khong\s+duoc\s+bo\s+qua|kinh\s+nghiem\s+mua|luu\s+y\s+khi\s+mua|(?:ace|anh\s*chi|ai|khach)\s+nao.{0,60}(?:can\s+mua|tim\s+mua).{0,80}\b(?:lh|lien\s+he|goi|ib)\b)",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        var demandMatch = isAdviceOrBrokerPitch
            ? Match.Empty
            : Regex.Match(
                normalizedText,
                @"\b(can\s+(?:tim\s+)?mua|tim\s+mua|muon\s+mua|nhu\s+cau\s+mua|can\s+(?:tim\s+)?thue|tim\s+thue|muon\s+thue|nhu\s+cau\s+thue|khach\s+(?:tim|can\s+(?:mua|thue)))\b",
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        var offerMatch = Regex.Match(
            normalizedText,
            @"(?:\b(can\s+ban|chinh\s+chu\s+ban|chinh\s+chu\s+gui\s+ban|ban\s+(?:dat|nha|can\s+ho|chung\s+cu|biet\s+thu|lo|nhanh|gap)|gia\s+ban|gia\s+chao|chot\s+gia|cho\s+thue|sang\s+nhuong|nen\s+tham\s+khao\s+lo\s+dat|tai\s+chinh\s+thap\s+chi|nguon\s+f0|em\s+co\s+vai\s+lo)\b|\bb[\.\-\s/_]+an\b)",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        string? contentType = null;
        if (demandMatch.Success && !offerMatch.Success)
            contentType = "DEMAND";
        else if (offerMatch.Success && !demandMatch.Success)
            contentType = "OFFER";
        else if (demandMatch.Success && offerMatch.Success)
            contentType = demandMatch.Index <= offerMatch.Index ? "DEMAND" : "OFFER";

        var rentMatch = Regex.Match(
            normalizedText,
            @"\b(cho\s+thue|can\s+(?:tim\s+)?thue|tim\s+thue|muon\s+thue|nhu\s+cau\s+thue|gia\s+thue|phong\s+tro|nha\s+tro)\b",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        var saleMatch = Regex.Match(
            normalizedText,
            @"(?:(?<!\b(?:van|co|phien|xuat)\s+)\bban\b(?!\s+(?:quyen|than|tin)\b)|\b(?:can\s+(?:tim\s+)?mua|tim\s+mua|muon\s+mua|nhu\s+cau\s+mua|chuyen\s+nhuong|so\s+do|so\s+hong)\b)",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        string? transactionType = null;
        if (rentMatch.Success && !saleMatch.Success)
            transactionType = "CHO_THUE";
        else if (saleMatch.Success && !rentMatch.Success)
            transactionType = "BAN";
        else if (rentMatch.Success && saleMatch.Success)
            transactionType = saleMatch.Index <= rentMatch.Index ? "BAN" : "CHO_THUE";

        return (contentType, transactionType);
    }

    public static DetailedExtractedProperty ExtractDetailed(string content, IReadOnlyList<string> provinces, IReadOnlyList<WardCandidate> wards)
    {
        var baseProp = Extract(content, provinces, wards);
        var cleanContent = CleanIcons(content);
        var text = Normalize(cleanContent).Replace('²', '2');
        var ward = baseProp.Ward;

        if (ward == null && baseProp.Province != null)
        {
            var provinceNorm = Normalize(baseProp.Province);
            var provinceWards = wards
                .Where(w => string.Equals(Normalize(w.Province ?? ""), provinceNorm, StringComparison.Ordinal))
                .Distinct()
                .ToArray();
            var unprefixed = provinceWards.Where(w =>
            {
                var bare = Regex.Replace(Normalize(w.Name), @"^(?:phuong|xa|thi tran)\s+", "").Trim();
                return bare.Length >= 4 && Contains(text, bare);
            }).ToArray();

            if (unprefixed.Length == 1)
            {
                ward = unprefixed[0].Name;
            }
            else if (unprefixed.Length > 1)
            {
                var maxLen = unprefixed.Max(w => Regex.Replace(Normalize(w.Name), @"^(?:phuong|xa|thi tran)\s+", "").Trim().Length);
                var longest = unprefixed
                    .Where(w => Regex.Replace(Normalize(w.Name), @"^(?:phuong|xa|thi tran)\s+", "").Trim().Length == maxLen)
                    .GroupBy(w => Regex.Replace(Normalize(w.Name), @"^(?:phuong|xa|thi tran)\s+", "").Trim())
                    .Select(g => g.First())
                    .ToArray();
                if (longest.Length == 1)
                    ward = longest[0].Name;
            }
        }

        var (contentType, transactionType) = ClassifyContentAndTransaction(text);
        return new(baseProp.ExactPrice, baseProp.PriceMin, baseProp.PriceMax, baseProp.Area, baseProp.Type, baseProp.Province, ward, contentType, transactionType);
    }

    /// <summary>Chuyển GiaRaoVND dạng chuỗi (số hoặc mô tả ngắn như "2.5 tỷ") về số VNĐ nếu phân tích được.</summary>
    public static decimal? TryParseGiaRaoVnd(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var numeric) && numeric > 0)
            return numeric;
        if (trimmed.Contains("x", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("liên hệ", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("thỏa thuận", StringComparison.OrdinalIgnoreCase))
            return null;
        var (exact, _, _) = ExtractPriceInfo(trimmed);
        return exact is > 0 ? exact : null;
    }
}
