using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public sealed class SalerBuyerDemandDto
{
    public string DemandKey { get; set; } = string.Empty;
    public long? LeadId { get; set; }
    public long? SourceDataId { get; set; }
    public string SourceBadge { get; set; } = string.Empty;
    public string BuyerName { get; set; } = string.Empty;
    public string? BuyerPhone { get; set; }
    public string? FacebookProfileUrl { get; set; }
    public string? OriginalPostUrl { get; set; }
    public string? PostTitle { get; set; }
    public string SummaryText { get; set; } = string.Empty;
    public string? Province { get; set; }
    public string? District { get; set; }
    public string? Ward { get; set; }
    public string? PropertyType { get; set; }
    public string TransactionType { get; set; } = "BAN";
    public decimal? BudgetMinVnd { get; set; }
    public decimal? BudgetMaxVnd { get; set; }
    public decimal? AreaMin { get; set; }
    public decimal IntentScore { get; set; }
    public string? IntentReasons { get; set; }
    public string Status { get; set; } = "NEW";
    public string? Notes { get; set; }
    public long? ChannelId { get; set; }
    public string? ChannelName { get; set; }
    public bool IsNoise { get; set; }
    public string? NoiseReason { get; set; }
    public DateTime? ViewingAtUtc { get; set; }
    public decimal? CommissionPercent { get; set; }
    public decimal? EstimatedDealValueVnd { get; set; }
    public DateTime? LastContactedAtUtc { get; set; }
    public string? FollowUpAlertCode { get; set; }
    public string? FollowUpAlertLabel { get; set; }
    public decimal? EstimatedCommissionVnd { get; set; }
    public int MergedInquiryCount { get; set; } = 1;
    public List<string> MergedSummaries { get; set; } = new();
    public bool IsHotLead { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public string BudgetDisplay
    {
        get
        {
            if (BudgetMinVnd.HasValue && BudgetMaxVnd.HasValue && BudgetMinVnd.Value != BudgetMaxVnd.Value)
                return $"{RealEstateTextExtractor.FormatVndReadable(BudgetMinVnd.Value)} – {RealEstateTextExtractor.FormatVndReadable(BudgetMaxVnd.Value)}";
            if (BudgetMaxVnd.HasValue && BudgetMaxVnd.Value > 0)
                return RealEstateTextExtractor.FormatVndReadable(BudgetMaxVnd.Value);
            if (BudgetMinVnd.HasValue && BudgetMinVnd.Value > 0)
                return RealEstateTextExtractor.FormatVndReadable(BudgetMinVnd.Value);
            return "Thỏa thuận / Chưa nêu rõ";
        }
    }
}

public sealed class SalerSellerOfferDto
{
    public string OfferKey { get; set; } = string.Empty;
    public long? ListingId { get; set; }
    public long? SourceDataId { get; set; }
    public string SourceLabel { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public decimal? PriceVnd { get; set; }
    public string PriceDisplay { get; set; } = "Thỏa thuận";
    public decimal? Area { get; set; }
    public string? PropertyType { get; set; }
    public string TransactionType { get; set; } = "BAN";
    public string? Province { get; set; }
    public string? District { get; set; }
    public string? Ward { get; set; }
    public string? SellerName { get; set; }
    public string? SellerPhone { get; set; }
    public string? ListingUrl { get; set; }
    public bool IsNoise { get; set; }
    public string? NoiseReason { get; set; }
    public int? WardId { get; set; }
    public int? DistrictId { get; set; }
    public int? ProvinceId { get; set; }
    public int? PropertyTypeId { get; set; }
    public decimal? AiEstimatedPriceVnd { get; set; }
    public double? AiDiffPercent { get; set; }
    public string? AiBenchmarkSource { get; set; }
    public bool IsBargain { get; set; }
    public string SellerRole { get; set; } = "UNKNOWN";
    public int BrokerPostCount { get; set; }
    public bool IsDuplicateOffer { get; set; }
    public int DuplicateGroupCount { get; set; } = 1;
    public string? DuplicateOfOfferKey { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class SalerMatchedOfferDto
{
    public SalerSellerOfferDto Offer { get; set; } = default!;
    public int MatchScore { get; set; }
    public int LocationTier { get; set; } = 3;
    public List<string> Reasons { get; set; } = new();
    public string SellerOutreachScript { get; set; } = string.Empty;
    public string BuyerOutreachScript { get; set; } = string.Empty;
    public bool IsUnlocked { get; set; }
    public long? UnlockedReferralId { get; set; }
    public string? DealCode { get; set; }
    public string? ReferralStatus { get; set; }
    public bool SellerConfirmed { get; set; }
    public bool BuyerConfirmed { get; set; }
}

public sealed class SalerDualPitchDto
{
    public string SellerPitch { get; set; } = string.Empty;
    public string BuyerPitch { get; set; } = string.Empty;
    public string AnalysisSummary { get; set; } = string.Empty;
    public bool IsCompetitorInterception { get; set; }
    public string? CompetitorChannelName { get; set; }
}

public sealed class SalerDealPairDto
{
    public SalerBuyerDemandDto Buyer { get; set; } = default!;
    public List<SalerMatchedOfferDto> MatchedOffers { get; set; } = new();
    public int BestScore => MatchedOffers.Count > 0 ? MatchedOffers[0].MatchScore : 0;
}

public sealed class SalerValuationBenchmark
{
    public ValuationArtifact? ActiveModel { get; init; }
    public Dictionary<(int WardId, string TypeGroup), decimal> WardMedianPerM2 { get; init; } = new();
    public Dictionary<(int DistrictId, string TypeGroup), decimal> DistrictMedianPerM2 { get; init; } = new();
    public Dictionary<(int ProvinceId, string TypeGroup), decimal> ProvinceMedianPerM2 { get; init; } = new();
    public Dictionary<string, int> StandardTypeIds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class SalerReverseMatchResultDto
{
    public SalerBuyerDemandDto Buyer { get; set; } = default!;
    public int MatchScore { get; set; }
    public int LocationTier { get; set; } = 3;
    public List<string> Reasons { get; set; } = new();
    public string BuyerOutreachScript { get; set; } = string.Empty;
    public string SourcePool { get; set; } = string.Empty;
}

/// <summary>Động cơ ghép kèo 2 đầu cho Saler: từ khách tìm mua (bình luận &amp; bài DEMAND) tìm nguồn bán khớp (TinDang &amp; OFFER).</summary>
public static class SalerDealMatcher
{
    private static readonly Regex PhoneRegex = new(
        @"(?<!\d)(?:\+?84|0)[.\-\s]?([35789](?:[.\-\s]?\d){8})(?!\d)",
        RegexOptions.Compiled);

    public static string? ExtractPhone(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = PhoneRegex.Match(text);
        if (!m.Success) return null;
        var tail = Regex.Replace(m.Groups[1].Value, @"\D", "");
        if (tail.Length != 9) return null;
        return "0" + tail;
    }

    public static string? BuildZaloUrl(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = Regex.Replace(phone, @"\D", "");
        if (digits.StartsWith("84") && digits.Length == 11)
            digits = "0" + digits[2..];
        if (digits.Length < 9 || digits.Length > 11) return null;
        return $"https://zalo.me/{digits}";
    }

    public static string NormalizeKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var formD = text.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat != UnicodeCategory.NonSpacingMark)
                sb.Append(ch == 'đ' ? 'd' : ch == 'Đ' ? 'd' : char.ToLowerInvariant(ch));
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    private static readonly Regex ObfuscatedSellerRegex = new(
        @"(?:\bb[\.\-\s/_]+an\b|\bb[\.\-\s/_]+a[\.\-\s/_]+n\b|\bcan\s+tien\b.{0,35}\bb[\.\-\s/_]?an\b)",
        RegexOptions.Compiled);

    private static readonly Regex BrokerPitchRegex = new(
        @"(?:ace|anh\s*chi|ai|khach)\s+nao.{0,60}(?:can\s+mua|tim\s+mua).{0,80}\b(?:lh|lien\s+he|goi|ib)\b",
        RegexOptions.Compiled);

    private static readonly Regex ExplicitBuyerNeedRegex = new(
        @"\b(can\s+(?:tim\s+)?mua|tim\s+mua|muon\s+mua|nhu\s+cau\s+mua|khach\s+(?:can\s+mua|tim\s+mua|dang\s+tim)|can\s+(?:tim\s+)?thue|tim\s+thue|muon\s+thue|nhu\s+cau\s+thue|khach\s+(?:can\s+thue|tim\s+thue)|can\s+tim\s+(?:dat|nha|can\s+ho|chung\s+cu|mat\s+bang|phong\s+tro)|tim\s+(?:dat|nha)\s+(?:khu\s+vuc|tai|o|quanh|tai\s+chinh))\b",
        RegexOptions.Compiled);

    /// <summary>Phát hiện rác điều hướng từ DOM kết quả tìm kiếm Facebook (Pages, Groups, People...).</summary>
    public static bool IsSocialDirectoryNoise(string? title, string? content)
    {
        var tNorm = NormalizeKey(title);
        if (tNorm is "pages" or "groups" or "people" or "posts" or "trang" or "nhom")
            return true;

        var cNorm = NormalizeKey($"{title} {content}");
        if (string.IsNullOrEmpty(cNorm))
            return true;

        if (cNorm.Contains("followers", StringComparison.Ordinal)
            && (cNorm.Contains("see all", StringComparison.Ordinal)
                || cNorm.Contains("always open", StringComparison.Ordinal)
                || cNorm.Contains("local business", StringComparison.Ordinal)
                || cNorm.Contains("retail company", StringComparison.Ordinal)
                || cNorm.Contains("estate agent", StringComparison.Ordinal)
                || cNorm.Contains("product/service", StringComparison.Ordinal)))
        {
            return true;
        }

        return false;
    }

    /// <summary>Kiểm tra chặt chẽ xem bài đăng có thực sự là khách/môi giới đăng nhu cầu tìm mua/thuê hay không.</summary>
    public static bool IsGenuineBuyerDemand(string? title, string? content)
    {
        if (IsSocialDirectoryNoise(title, content))
            return false;

        var norm = NormalizeKey($"{title} {content}");
        if (string.IsNullOrWhiteSpace(norm))
            return false;

        if (ObfuscatedSellerRegex.IsMatch(norm) || BrokerPitchRegex.IsMatch(norm))
            return false;

        string[] nonBuyerPhrases =
        [
            "tai chinh chi", "tai chinh thap", "nen tham khao", "tham khao lo dat",
            "chinh chu gui ban", "nguon f0", "em co vai lo", "gia f0", "hang f0",
            "so huu ngay", "#nhadatgiare", "#bdsgiare", "#cuongvinhland",
            "muon mua dat an toan", "muon mua nha an toan", "khong duoc bo qua",
            "kinh nghiem mua", "luu y khi mua", "co quan don vi", "trung tam hanh chinh"
        ];
        if (nonBuyerPhrases.Any(p => norm.Contains(p, StringComparison.Ordinal)))
            return false;

        return ExplicitBuyerNeedRegex.IsMatch(norm);
    }

    private static readonly Regex TimestampOnlyAuthorRegex = new(
        @"^\d+\s*(?:s|m|h|d|w|y|giay|phut|gio|ngay|tuan|nam|sec|min|hr|day|wk|yr)s?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RelativeTimeTitleRegex = new(
        @"^(?:hom\s+nay|hom\s+qua|vua\s+xong|\d+\s*(?:giay|phut|gio|ngay|tuan|thang|nam|s|m|h|d|w|y)s?(?:\s+truoc)?)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PureNumberOrMetricLineRegex = new(
        @"^[\d\s.,/-]+(?:ty|ti|trieu|tr|nghin|ngan|k|dong|vnd|m2|m|ha)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string TruncateAtWord(string text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length <= maxLength)
            return text.Trim();

        var slice = text[..maxLength];
        var lastSpace = slice.LastIndexOf(' ');
        if (lastSpace > maxLength / 2)
            slice = slice[..lastSpace];

        return slice.TrimEnd(' ', ',', '.', ';', ':', '-', '·') + "…";
    }

    /// <summary>Dọn tiêu đề rao tin, loại bỏ emoji rác và thay thế tiêu đề chỉ chứa thời gian (VD: "14 ngày trước").</summary>
    public static string SanitizeListingTitle(
        string? rawTitle,
        string? fallbackContent,
        string? propertyType,
        string? ward,
        string? province,
        decimal? area,
        string transactionType,
        long? fallbackId = null)
    {
        static string NormalizeLine(string? input)
            => Regex.Replace(RealEstateTextExtractor.CleanIcons(input), @"\s+", " ").Trim();

        static bool IsUsableTitle(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate) || candidate.Length < 6)
                return false;
            var norm = NormalizeKey(candidate);
            if (string.IsNullOrEmpty(norm))
                return false;
            if (RelativeTimeTitleRegex.IsMatch(norm) || PureNumberOrMetricLineRegex.IsMatch(norm))
                return false;
            return true;
        }

        var clean = NormalizeLine(rawTitle);
        if (!IsUsableTitle(clean) && !string.IsNullOrWhiteSpace(fallbackContent))
        {
            var cleanedLines = RealEstateTextExtractor.CleanIcons(fallbackContent)
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in cleanedLines)
            {
                var line = Regex.Replace(rawLine, @"\s+", " ").Trim();
                if (line.Length >= 10 && IsUsableTitle(line))
                {
                    clean = line;
                    break;
                }
            }
        }

        if (!IsUsableTitle(clean))
        {
            var txPrefix = NormalizeTransactionType(transactionType) == "THUE" ? "Cho thuê" : "Bán";
            var typeLabel = string.IsNullOrWhiteSpace(propertyType) ? "Bất động sản" : propertyType.Trim();
            var areaPart = area is > 0 ? $" {area.Value:0.##}m²" : "";
            var loc = string.Join(", ", new[] { ward, province }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var locPart = !string.IsNullOrWhiteSpace(loc)
                ? $" tại {loc}"
                : (fallbackId.HasValue ? $" #{fallbackId.Value}" : "");
            clean = $"{txPrefix} {typeLabel}{areaPart}{locPart}".Trim();
        }

        return TruncateAtWord(clean, 115);
    }

    /// <summary>Phân loại một hồ sơ khách cần mua có phải tin nhiễu hay không (dùng cho nút Hiện/Ẩn bài nhiễu).</summary>
    public static (bool IsNoise, string? Reason) EvaluateBuyerNoise(SalerBuyerDemandDto buyer)
    {
        if (string.Equals(buyer.Status, "IGNORED", StringComparison.OrdinalIgnoreCase))
            return (true, "Đã bỏ qua / lọc nhiễu");

        var authorNorm = NormalizeKey(buyer.BuyerName);
        if (!string.IsNullOrEmpty(authorNorm) && TimestampOnlyAuthorRegex.IsMatch(authorNorm))
            return (true, "Tên tài khoản lỗi thời gian");

        if (IsSocialDirectoryNoise(buyer.PostTitle, buyer.SummaryText))
            return (true, "Rác điều hướng MXH");

        var textNorm = NormalizeKey($"{buyer.SummaryText} {buyer.PostTitle}");
        string[] brokerCommentPhrases =
        [
            "nguon f0", "em co vai lo", "chinh chu gui ban", "ban ke", "gia f0", "hang f0", "gui ban"
        ];
        if (brokerCommentPhrases.Any(p => textNorm.Contains(p, StringComparison.Ordinal)))
            return (true, "Bình luận môi giới / rao bán ké");

        if (buyer.SourceDataId.HasValue && !IsGenuineBuyerDemand(buyer.PostTitle, buyer.SummaryText))
            return (true, "Chưa rõ nhu cầu tìm mua");

        return (false, null);
    }

    /// <summary>Phân loại một tin chào bán/cho thuê nguồn ngoài có phải tin nhiễu hay không.</summary>
    public static (bool IsNoise, string? Reason) EvaluateOfferNoise(
        SalerSellerOfferDto offer,
        string? rawContent,
        string? processingStatus)
    {
        if (offer.ListingId.HasValue)
            return (false, null);

        if (string.Equals(processingStatus, "REJECTED", StringComparison.OrdinalIgnoreCase))
            return (true, "Đã bị từ chối");

        if (IsSocialDirectoryNoise(offer.Title, rawContent))
            return (true, "Rác điều hướng MXH");

        var combined = NormalizeKey($"{offer.Title} {rawContent} {offer.Province} {offer.Ward}");
        string[] outOfAreaMarkers =
        [
            "long bien", "ha noi", "ho chi minh", "tp hcm", "tphcm", "binh duong", "dong nai",
            "da nang", "hai phong", "thu duc", "go vap", "binh thanh", "cau giay", "dong anh",
            "gia lam", "bac ninh", "hung yen", "hai duong"
        ];
        string[] targetAreaMarkers =
        [
            "nghe an", "ha tinh", "tp vinh", "cua lo", "hung nguyen", "nghi loc",
            "hung binh", "ha huy tap", "quan bau", "nghi kim", "nghi phu", "nghi an", "nghi phong",
            "nghi lien", "dong vinh", "le mao", "truong thi", "ben thuy", "hung dung", "thanh vinh",
            "truong vinh", "vinh phu", "vinh hung", "vinh loc", "do luong", "thai hoa", "dien chau", "nghi xuan"
        ];
        if (outOfAreaMarkers.Any(m => combined.Contains(m, StringComparison.Ordinal))
            && !targetAreaMarkers.Any(t => combined.Contains(t, StringComparison.Ordinal)))
        {
            return (true, "Ngoài khu vực Nghệ An / Hà Tĩnh");
        }

        string[] chatterPhrases =
        [
            "khach xem dat", "ngao gia chua", "het ngao gia", "chia se kinh nghiem",
            "muon mua dat an toan", "khong duoc bo qua", "tuyen dung", "vay tin chap", "sim so dep"
        ];
        if (chatterPhrases.Any(p => combined.Contains(p, StringComparison.Ordinal)))
            return (true, "Bài chia sẻ / bàn tán, không phải tin rao");

        if (IsGenuineBuyerDemand(offer.Title, rawContent))
            return (true, "Tin tìm mua lẫn vào nguồn bán");

        var isApproved = string.Equals(processingStatus, "APPROVED", StringComparison.OrdinalIgnoreCase);
        if (!isApproved && offer.PriceVnd is null or <= 0 && string.IsNullOrWhiteSpace(offer.Ward) && string.IsNullOrWhiteSpace(offer.SellerPhone))
            return (true, "Chưa duyệt, thiếu giá & khu vực/SĐT");

        return (false, null);
    }

    public static string NormalizeTransactionType(string? raw)
    {
        var norm = NormalizeKey(raw);
        if (norm.Contains("thue", StringComparison.Ordinal))
            return "THUE";
        return "BAN";
    }

    public static string NormalizePropertyTypeGroup(string? raw)
    {
        var norm = NormalizeKey(raw);
        if (string.IsNullOrEmpty(norm)) return string.Empty;
        if (norm.Contains("can ho", StringComparison.Ordinal) || norm.Contains("chung cu", StringComparison.Ordinal))
            return "CAN_HO";
        if (norm.Contains("biet thu", StringComparison.Ordinal) || norm.Contains("lien ke", StringComparison.Ordinal))
            return "BIET_THU";
        if (norm.Contains("dat", StringComparison.Ordinal))
            return "DAT";
        if (norm.Contains("nha", StringComparison.Ordinal))
            return "NHA";
        return norm;
    }

    public static SalerBuyerDemandDto BuildBuyerFromComment(
        SocialCommentLead lead,
        IReadOnlyList<string> provinces,
        IReadOnlyList<WardCandidate> wards)
    {
        // Ghép tiêu đề/nội dung bài gốc đối thủ + nội dung bình luận để bình luận ngắn như "ib giá" vẫn suy luận được khu vực & tầm tiền
        var combined = $"{lead.PostTitle} {lead.CommentText}".Trim();
        var extracted = RealEstateTextExtractor.ExtractDetailed(combined, provinces, wards);
        var budgetLo = extracted.PriceMin ?? extracted.ExactPrice;
        var budgetHi = extracted.PriceMax ?? extracted.ExactPrice;
        var phone = !string.IsNullOrWhiteSpace(lead.PhoneNumber)
            ? ExtractPhone(lead.PhoneNumber) ?? lead.PhoneNumber.Trim()
            : ExtractPhone(lead.CommentText);

        var cleanCommenter = Regex.Replace(RealEstateTextExtractor.CleanIcons(lead.CommenterName), @"\s+", " ").Trim();

        return new SalerBuyerDemandDto
        {
            DemandKey = $"COMMENT_{lead.Id}",
            LeadId = lead.Id,
            SourceBadge = string.IsNullOrWhiteSpace(lead.CaptureMethod) ? "Bình luận" : $"Cmt · {lead.CaptureMethod}",
            BuyerName = string.IsNullOrWhiteSpace(cleanCommenter) ? "Khách bình luận" : TruncateAtWord(cleanCommenter, 50),
            BuyerPhone = phone,
            FacebookProfileUrl = lead.CommenterProfileUrl,
            OriginalPostUrl = lead.PostUrl,
            PostTitle = lead.PostTitle,
            SummaryText = lead.CommentText,
            Province = extracted.Province,
            District = ResolveDistrict(extracted.Ward, extracted.Province, wards),
            Ward = extracted.Ward,
            PropertyType = extracted.Type,
            TransactionType = NormalizeTransactionType(extracted.TransactionType),
            BudgetMinVnd = budgetLo,
            BudgetMaxVnd = budgetHi,
            AreaMin = extracted.Area,
            IntentScore = lead.IntentScore,
            IntentReasons = lead.IntentReasons,
            Status = string.IsNullOrWhiteSpace(lead.Status) ? "NEW" : lead.Status.Trim().ToUpperInvariant(),
            Notes = lead.Notes,
            ChannelId = lead.ChannelId,
            ChannelName = lead.ChannelNavigation?.ChannelName,
            ViewingAtUtc = lead.ViewingAtUtc,
            CommissionPercent = lead.CommissionPercent,
            EstimatedDealValueVnd = lead.EstimatedDealValueVnd,
            LastContactedAtUtc = lead.LastContactedAtUtc,
            CreatedAtUtc = lead.CreatedAtUtc
        };
    }

    public static SalerBuyerDemandDto BuildBuyerFromDemandPost(
        DuLieuThuThap row,
        IReadOnlyList<string> provinces,
        IReadOnlyList<WardCandidate> wards)
    {
        var rawText = !string.IsNullOrWhiteSpace(row.NoiDungGoc) ? row.NoiDungGoc : (row.TieuDe ?? string.Empty);
        var candidateWards = SelectCandidateWards(wards, row.PhuongXaNguon, row.TinhNguon);
        var extracted = RealEstateTextExtractor.ExtractDetailed($"{row.TieuDe} {rawText}", provinces, candidateWards);
        var exactVnd = RealEstateTextExtractor.TryParseGiaRaoVnd(row.GiaRaoVnd) ?? extracted.ExactPrice;
        var lo = row.GiaMinVnd ?? extracted.PriceMin ?? exactVnd;
        var hi = row.GiaMaxVnd ?? extracted.PriceMax ?? exactVnd;
        var cleanSummary = Regex.Replace(RealEstateTextExtractor.CleanIcons(rawText), @"\s+", " ").Trim();
        if (cleanSummary.Length > 260) cleanSummary = TruncateAtWord(cleanSummary, 260);
        var tx = NormalizeTransactionType(row.LoaiGiaoDichDaDuyet ?? extracted.TransactionType);
        var resolvedWard = !string.IsNullOrWhiteSpace(row.PhuongXaNguon) ? row.PhuongXaNguon : extracted.Ward;
        var resolvedProv = !string.IsNullOrWhiteSpace(row.TinhNguon) ? row.TinhNguon : extracted.Province;
        var cleanBuyerTitle = Regex.Replace(RealEstateTextExtractor.CleanIcons(row.TieuDe), @"\s+", " ").Trim();
        var normBuyerTitle = NormalizeKey(cleanBuyerTitle);
        string buyerDisplayName;
        if (string.IsNullOrWhiteSpace(cleanBuyerTitle)
            || cleanBuyerTitle.Length < 4
            || RelativeTimeTitleRegex.IsMatch(normBuyerTitle)
            || PureNumberOrMetricLineRegex.IsMatch(normBuyerTitle))
        {
            var loc = string.Join(", ", new[] { resolvedWard, resolvedProv }.Where(x => !string.IsNullOrWhiteSpace(x)));
            buyerDisplayName = (tx == "THUE" ? "Khách đăng cần thuê" : "Khách đăng cần mua")
                + (!string.IsNullOrWhiteSpace(loc) ? $" · {loc}" : $" #{row.MaDuLieu}");
        }
        else
        {
            buyerDisplayName = TruncateAtWord(cleanBuyerTitle, 50);
        }

        return new SalerBuyerDemandDto
        {
            DemandKey = $"DEMAND_{row.MaDuLieu}",
            SourceDataId = row.MaDuLieu,
            SourceBadge = row.MaNguonNavigation?.TenNguon ?? "Bài tìm mua",
            BuyerName = buyerDisplayName,
            BuyerPhone = ExtractPhone(rawText),
            OriginalPostUrl = row.Urltin,
            PostTitle = cleanBuyerTitle,
            SummaryText = string.IsNullOrWhiteSpace(cleanSummary) ? "Bài đăng nhu cầu tìm mua" : cleanSummary,
            Province = resolvedProv,
            District = ResolveDistrict(resolvedWard, resolvedProv, wards),
            Ward = resolvedWard,
            PropertyType = !string.IsNullOrWhiteSpace(row.LoaiBdsnguon) ? row.LoaiBdsnguon : extracted.Type,
            TransactionType = tx,
            BudgetMinVnd = lo,
            BudgetMaxVnd = hi,
            AreaMin = row.DienTich ?? extracted.Area,
            IntentScore = 88m,
            IntentReasons = "Bài đăng nhu cầu mua (DEMAND)",
            Status = "NEW",
            CreatedAtUtc = row.NgayDangNguon ?? row.NgayThuThap ?? DateTime.UtcNow
        };
    }

    public static SalerSellerOfferDto BuildOfferFromListing(TinDang listing)
    {
        var bds = listing.MaBdsNavigation;
        var ward = bds?.MaPhuongXaNavigation?.TenPhuongXa;
        var district = bds?.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.TenQuanHuyen;
        var province = bds?.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinhNavigation?.TenTinh;
        var typeName = bds?.MaLoaiBdsNavigation?.TenLoaiBds;
        var area = bds?.DienTichDat ?? bds?.DienTichSuDung;
        var price = listing.GiaRaoVnd;

        return new SalerSellerOfferDto
        {
            OfferKey = $"LISTING_{listing.MaTin}",
            ListingId = listing.MaTin,
            SourceLabel = "Tin trên web",
            Title = string.IsNullOrWhiteSpace(listing.TieuDe) ? $"Tin bán #{listing.MaTin}" : listing.TieuDe.Trim(),
            PriceVnd = price,
            PriceDisplay = price is > 0 ? RealEstateTextExtractor.FormatVndReadable(price.Value) : "Thỏa thuận",
            Area = area,
            PropertyType = typeName,
            TransactionType = NormalizeTransactionType(listing.LoaiGiaoDich),
            Province = province,
            District = district,
            Ward = ward,
            WardId = bds?.MaPhuongXa,
            DistrictId = bds?.MaPhuongXaNavigation?.MaQuanHuyen,
            ProvinceId = bds?.MaPhuongXaNavigation?.MaQuanHuyenNavigation?.MaTinh,
            PropertyTypeId = bds?.MaLoaiBds,
            SellerName = listing.MaNguoiDangNavigation?.HoTen ?? "Chủ tin đăng",
            SellerPhone = ExtractPhone(listing.MaNguoiDangNavigation?.SoDienThoai) ?? listing.MaNguoiDangNavigation?.SoDienThoai,
            ListingUrl = $"/TinDang/ChiTiet/{listing.MaTin}",
            CreatedAtUtc = listing.NgayDang.HasValue
                ? (listing.NgayDang.Value.Kind == DateTimeKind.Utc
                    ? listing.NgayDang.Value
                    : DateTime.SpecifyKind(listing.NgayDang.Value.AddHours(-7), DateTimeKind.Utc))
                : DateTime.UtcNow
        };
    }

    public static SalerSellerOfferDto BuildOfferFromCrawledPost(
        DuLieuThuThap row,
        IReadOnlyList<string> provinces,
        IReadOnlyList<WardCandidate> wards)
    {
        var rawText = !string.IsNullOrWhiteSpace(row.NoiDungGoc) ? row.NoiDungGoc : (row.TieuDe ?? string.Empty);
        var candidateWards = SelectCandidateWards(wards, row.PhuongXaNguon, row.TinhNguon);
        var extracted = RealEstateTextExtractor.ExtractDetailed($"{row.TieuDe} {rawText}", provinces, candidateWards);
        var price = RealEstateTextExtractor.TryParseGiaRaoVnd(row.GiaRaoVnd)
            ?? (row.GiaMinVnd.HasValue && row.GiaMaxVnd.HasValue ? (row.GiaMinVnd + row.GiaMaxVnd) / 2m : row.GiaMinVnd ?? row.GiaMaxVnd)
            ?? extracted.ExactPrice;
        var priceText = price is > 0
            ? RealEstateTextExtractor.FormatVndReadable(price.Value)
            : (!string.IsNullOrWhiteSpace(row.GiaRaoVnd) ? row.GiaRaoVnd! : "Thỏa thuận");
        var resolvedTx = NormalizeTransactionType(row.LoaiGiaoDichDaDuyet ?? extracted.TransactionType);
        var resolvedType = !string.IsNullOrWhiteSpace(row.LoaiBdsnguon) ? row.LoaiBdsnguon : extracted.Type;
        var resolvedWard = !string.IsNullOrWhiteSpace(row.PhuongXaNguon) ? row.PhuongXaNguon : extracted.Ward;
        var resolvedProv = !string.IsNullOrWhiteSpace(row.TinhNguon) ? row.TinhNguon : extracted.Province;
        var resolvedArea = row.DienTich ?? extracted.Area;
        var cleanTitle = SanitizeListingTitle(row.TieuDe, rawText, resolvedType, resolvedWard, resolvedProv, resolvedArea, resolvedTx, row.MaDuLieu);

        return new SalerSellerOfferDto
        {
            OfferKey = $"CRAWL_{row.MaDuLieu}",
            SourceDataId = row.MaDuLieu,
            SourceLabel = row.MaNguonNavigation?.TenNguon
                ?? (row.Urltin != null && row.Urltin.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase)
                    ? "Tool Cào TikTok"
                    : row.Urltin != null && row.Urltin.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)
                        ? "Tool Cào Facebook"
                        : "Nguồn ngoài"),
            Title = cleanTitle,
            PriceVnd = price,
            PriceDisplay = priceText,
            Area = resolvedArea,
            PropertyType = resolvedType,
            TransactionType = resolvedTx,
            Province = resolvedProv,
            District = ResolveDistrict(resolvedWard, resolvedProv, wards),
            Ward = resolvedWard,
            SellerName = "Người đăng nguồn ngoài",
            SellerPhone = ExtractPhone(rawText),
            ListingUrl = row.Urltin,
            CreatedAtUtc = row.NgayDangNguon ?? row.NgayThuThap ?? DateTime.UtcNow
        };
    }

    private static IReadOnlyList<WardCandidate> SelectCandidateWards(
        IReadOnlyList<WardCandidate> wards,
        string? existingWard,
        string? existingProvince)
    {
        if (!string.IsNullOrWhiteSpace(existingWard) || wards.Count == 0)
            return Array.Empty<WardCandidate>();

        if (!string.IsNullOrWhiteSpace(existingProvince))
        {
            var provKey = StripProvincePrefix(NormalizeKey(existingProvince));
            if (!string.IsNullOrEmpty(provKey))
            {
                var scoped = wards
                    .Where(w => !string.IsNullOrWhiteSpace(w.Province)
                        && string.Equals(StripProvincePrefix(NormalizeKey(w.Province)), provKey, StringComparison.Ordinal))
                    .ToList();
                if (scoped.Count > 0)
                    return scoped;
            }
        }

        return wards;
    }

    private static readonly string[][] AdjacentAreaClusters =
    [
        ["vsip", "nghi kim", "hung chinh", "hung tay", "quan bau", "nghi lien", "hung dong"],
        ["nghi an", "nghi phu", "nghi phong", "nghi duc", "cua lo", "ql46"],
        ["hung binh", "le loi", "ha huy tap", "truong thi", "hung dung", "ben thuy", "cua nam", "vinh tan", "quang trung", "doi cung", "hong son", "dong vinh", "le mao", "hung phuc", "hung loc", "trung do"],
        ["nam dan", "hung nguyen", "nghi loc", "ql46"],
        ["ha tinh", "thach ha", "cam xuyen", "loc ha"]
    ];

    private static string? ResolveDistrict(string? ward, string? province, IReadOnlyList<WardCandidate> wards)
    {
        if (string.IsNullOrWhiteSpace(ward) || wards.Count == 0)
            return null;

        var wardKey = StripWardPrefix(NormalizeKey(ward));
        if (string.IsNullOrEmpty(wardKey))
            return null;

        var provKey = StripProvincePrefix(NormalizeKey(province));
        var match = wards.FirstOrDefault(w =>
            !string.IsNullOrWhiteSpace(w.District)
            && string.Equals(StripWardPrefix(NormalizeKey(w.Name)), wardKey, StringComparison.Ordinal)
            && (string.IsNullOrEmpty(provKey)
                || string.Equals(StripProvincePrefix(NormalizeKey(w.Province)), provKey, StringComparison.Ordinal)));

        return match?.District;
    }

    private static bool AreNearbyAreas(SalerBuyerDemandDto buyer, SalerSellerOfferDto seller)
    {
        var bAll = NormalizeKey($"{buyer.Ward} {buyer.District} {buyer.PostTitle} {buyer.SummaryText}");
        var sAll = NormalizeKey($"{seller.Ward} {seller.District} {seller.Title}");
        if (string.IsNullOrEmpty(bAll) || string.IsNullOrEmpty(sAll))
            return false;

        foreach (var cluster in AdjacentAreaClusters)
        {
            var buyerInCluster = cluster.Any(loc => bAll.Contains(loc, StringComparison.Ordinal));
            var sellerInCluster = cluster.Any(loc => sAll.Contains(loc, StringComparison.Ordinal));
            if (buyerInCluster && sellerInCluster)
                return true;
        }
        return false;
    }

    public static (int Score, List<string> Reasons) ScoreMatch(SalerBuyerDemandDto buyer, SalerSellerOfferDto seller)
    {
        var (score, _, reasons) = ScoreMatchDetailed(buyer, seller);
        return (score, reasons);
    }

    public static (int Score, int LocationTier, List<string> Reasons) ScoreMatchDetailed(SalerBuyerDemandDto buyer, SalerSellerOfferDto seller)
    {
        if (!string.Equals(NormalizeTransactionType(buyer.TransactionType), NormalizeTransactionType(seller.TransactionType), StringComparison.Ordinal))
            return (0, 3, new List<string> { "Lệch loại giao dịch" });

        var bProv = StripProvincePrefix(NormalizeKey(buyer.Province));
        var sProv = StripProvincePrefix(NormalizeKey(seller.Province));
        if (!string.IsNullOrEmpty(bProv) && !string.IsNullOrEmpty(sProv) && !string.Equals(bProv, sProv, StringComparison.Ordinal))
            return (0, 3, new List<string> { "Khác tỉnh/thành" });

        var bContext = NormalizeKey($"{buyer.PostTitle} {buyer.SummaryText}");
        var sContext = NormalizeKey($"{seller.Ward} {seller.Title}");

        // Kiểm tra ngưỡng giá cứng trước khi chấm điểm
        var refBudget = buyer.BudgetMaxVnd ?? buyer.BudgetMinVnd;
        var isStrictCap = bContext.Contains("quay dau", StringComparison.Ordinal)
            || bContext.Contains("do lai", StringComparison.Ordinal)
            || bContext.Contains("toi da", StringComparison.Ordinal)
            || bContext.Contains("khong qua", StringComparison.Ordinal)
            || bContext.Contains("duoi ", StringComparison.Ordinal);

        if (refBudget is > 0 && seller.PriceVnd is > 0)
        {
            var lo = buyer.BudgetMinVnd ?? refBudget.Value;
            var hi = buyer.BudgetMaxVnd ?? refBudget.Value;
            var hardMaxFactor = isStrictCap ? 1.15m : 1.25m;
            if (seller.PriceVnd.Value > hi * hardMaxFactor)
                return (0, 3, new List<string> { "Giá vượt quá ngưỡng ngân sách" });
            if (seller.PriceVnd.Value < lo * 0.60m)
                return (0, 3, new List<string> { "Giá thấp hơn ngân sách quá 40%" });
        }

        var score = 0;
        var reasons = new List<string>();
        int locationTier;

        // 1. Khu vực 3 tầng: Đúng phường/xã -> Vùng lân cận/Cùng huyện -> Cùng tỉnh (tối đa 45 điểm)
        var bWard = StripWardPrefix(NormalizeKey(buyer.Ward));
        var sWard = StripWardPrefix(NormalizeKey(seller.Ward));
        var bDist = StripDistrictPrefix(NormalizeKey(buyer.District));
        var sDist = StripDistrictPrefix(NormalizeKey(seller.District));

        if (!string.IsNullOrEmpty(bWard) && !string.IsNullOrEmpty(sWard) && string.Equals(bWard, sWard, StringComparison.Ordinal))
        {
            locationTier = 1;
            score += 45;
            reasons.Add($"Đúng khu vực {seller.Ward ?? buyer.Ward}");
        }
        else if (!string.IsNullOrEmpty(sWard) && bContext.Contains(sWard, StringComparison.Ordinal))
        {
            locationTier = 1;
            score += 40;
            reasons.Add($"Đúng khu vực {seller.Ward}");
        }
        else if (!string.IsNullOrEmpty(bWard) && sContext.Contains(bWard, StringComparison.Ordinal))
        {
            locationTier = 1;
            score += 40;
            reasons.Add($"Đúng khu vực {buyer.Ward}");
        }
        else if (!string.IsNullOrEmpty(bDist) && !string.IsNullOrEmpty(sDist) && string.Equals(bDist, sDist, StringComparison.Ordinal))
        {
            locationTier = 2;
            score += 32;
            reasons.Add($"Vùng lân cận (cùng {seller.District})");
        }
        else if (AreNearbyAreas(buyer, seller))
        {
            locationTier = 2;
            score += 32;
            reasons.Add(!string.IsNullOrWhiteSpace(seller.Ward)
                ? $"Vùng lân cận ({seller.Ward})"
                : "Vùng lân cận gần khu vực tìm");
        }
        else if (!string.IsNullOrEmpty(bProv) && !string.IsNullOrEmpty(sProv) && string.Equals(bProv, sProv, StringComparison.Ordinal))
        {
            locationTier = 3;
            score += 18;
            reasons.Add($"Cùng tỉnh {seller.Province}");
        }
        else if (string.IsNullOrEmpty(bProv) && !string.IsNullOrEmpty(sProv))
        {
            locationTier = 3;
            score += 15;
            reasons.Add($"Khu vực {seller.Province}");
        }
        else
        {
            locationTier = 3;
            score += 12;
        }

        // 2. Ngân sách bất đối xứng: khớp sát (-15%..+10%), mở rộng (-25%..+20%) (tối đa 25 điểm)
        if (refBudget is > 0 && seller.PriceVnd is > 0)
        {
            var lo = buyer.BudgetMinVnd ?? refBudget.Value;
            var hi = buyer.BudgetMaxVnd ?? refBudget.Value;
            var extMaxFactor = isStrictCap ? 1.15m : 1.20m;

            if (seller.PriceVnd.Value >= lo * 0.85m && seller.PriceVnd.Value <= hi * 1.10m)
            {
                score += 25;
                reasons.Add("Giá khớp sát (-15%..+10%)");
            }
            else if (seller.PriceVnd.Value >= lo * 0.75m && seller.PriceVnd.Value <= hi * extMaxFactor)
            {
                score += 14;
                reasons.Add(isStrictCap ? "Gần tầm giá (sát trần quay đầu)" : "Gần tầm giá (-25%..+20%)");
            }
            else
            {
                score += 6;
                reasons.Add("Trong biên độ thương lượng");
            }
        }
        else
        {
            score += 12;
        }

        // 3. Loại BĐS (tối đa 20 điểm)
        var bType = NormalizePropertyTypeGroup(buyer.PropertyType);
        var sType = NormalizePropertyTypeGroup(seller.PropertyType);
        if (!string.IsNullOrEmpty(bType) && !string.IsNullOrEmpty(sType))
        {
            if (bType == sType)
            {
                score += 20;
                reasons.Add($"Cùng loại {seller.PropertyType ?? buyer.PropertyType}");
            }
            else
            {
                score -= 12;
            }
        }
        else
        {
            score += 10;
        }

        // 4. Diện tích & thông tin liên hệ đầu bán (tối đa 10 điểm)
        if (buyer.AreaMin is > 0 && seller.Area is > 0 && seller.Area.Value >= buyer.AreaMin.Value * 0.85m)
        {
            score += 5;
            reasons.Add($"Diện tích {seller.Area.Value:0.##}m² đạt yêu cầu");
        }
        if (!string.IsNullOrWhiteSpace(seller.SellerPhone))
        {
            score += 5;
            reasons.Add("Có SĐT chủ tin");
        }

        score = Math.Clamp(score, 0, 100);
        return (score, locationTier, reasons);
    }

    public static List<SalerDealPairDto> MatchDeals(
        IReadOnlyList<SalerBuyerDemandDto> buyers,
        IReadOnlyList<SalerSellerOfferDto> offers,
        int minScore = 55,
        int maxOffersPerBuyer = 3)
    {
        var result = new List<SalerDealPairDto>();
        foreach (var buyer in buyers)
        {
            var matched = new List<SalerMatchedOfferDto>();
            foreach (var offer in offers)
            {
                if (buyer.SourceDataId.HasValue && offer.SourceDataId.HasValue && buyer.SourceDataId.Value == offer.SourceDataId.Value)
                    continue;

                var (score, tier, reasons) = ScoreMatchDetailed(buyer, offer);
                if (score < minScore) continue;

                matched.Add(new SalerMatchedOfferDto
                {
                    Offer = offer,
                    MatchScore = score,
                    LocationTier = tier,
                    Reasons = reasons,
                    SellerOutreachScript = BuildSellerOutreachScript(buyer, offer),
                    BuyerOutreachScript = BuildBuyerOutreachScript(buyer, offer)
                });
            }

            if (matched.Count == 0) continue;

            var top = matched
                .OrderBy(x => x.LocationTier)
                .ThenByDescending(x => x.Offer.CreatedAtUtc)
                .ThenByDescending(x => x.MatchScore)
                .ThenByDescending(x => !string.IsNullOrWhiteSpace(x.Offer.SellerPhone))
                .Take(maxOffersPerBuyer)
                .ToList();

            result.Add(new SalerDealPairDto
            {
                Buyer = buyer,
                MatchedOffers = top
            });
        }

        return result
            .OrderByDescending(d => d.Buyer.CreatedAtUtc)
            .ThenBy(d => d.MatchedOffers[0].LocationTier)
            .ThenByDescending(d => d.BestScore)
            .ThenByDescending(d => !string.IsNullOrWhiteSpace(d.Buyer.BuyerPhone))
            .ToList();
    }

    /// <summary>Feature 1: Định giá tham chiếu AI cho tin rao bán và gắn cờ Hàng Ngộp (-10% trở lên so với thị trường).</summary>
    public static void ApplyAiValuationBenchmark(SalerSellerOfferDto offer, SalerValuationBenchmark? benchmark)
    {
        if (benchmark == null
            || offer.IsNoise
            || !string.Equals(offer.TransactionType, "BAN", StringComparison.OrdinalIgnoreCase)
            || offer.PriceVnd is null or < 150_000_000m
            || offer.Area is null or < 15m or > 5_000m)
        {
            return;
        }

        var typeGroup = NormalizePropertyTypeGroup(offer.PropertyType);
        if (string.IsNullOrEmpty(typeGroup))
            typeGroup = "DAT";

        decimal? estimated = null;
        string? sourceLabel = null;

        if (benchmark.ActiveModel != null && offer.WardId is > 0 && offer.DistrictId is > 0)
        {
            var modelTypeId = offer.PropertyTypeId ?? 0;
            if (modelTypeId <= 0 || !benchmark.ActiveModel.Categories.Contains($"type:{modelTypeId}"))
                benchmark.StandardTypeIds.TryGetValue(typeGroup, out modelTypeId);

            if (modelTypeId > 0)
            {
                var now = DateTime.UtcNow;
                var evalDate = (now - benchmark.ActiveModel.LastDate) > TimeSpan.FromDays(180)
                    ? benchmark.ActiveModel.LastDate
                    : now;
                var sample = new ValuationSample(
                    "saler",
                    modelTypeId,
                    offer.DistrictId.Value,
                    offer.WardId.Value,
                    (double)offer.Area.Value,
                    0,
                    evalDate);

                if (benchmark.ActiveModel.Supports(sample))
                {
                    var pred = benchmark.ActiveModel.Predict(sample);
                    if (double.IsFinite(pred) && pred >= 50_000_000 && pred <= 500_000_000_000)
                    {
                        estimated = Math.Round((decimal)pred);
                        sourceLabel = "AI · RidgeLogPrice";
                    }
                }
            }
        }

        if (!estimated.HasValue && offer.WardId is > 0
            && benchmark.WardMedianPerM2.TryGetValue((offer.WardId.Value, typeGroup), out var wardPerM2)
            && wardPerM2 > 0)
        {
            estimated = Math.Round(wardPerM2 * offer.Area.Value);
            sourceLabel = "AI · Trung vị phường/xã";
        }

        if (!estimated.HasValue && offer.DistrictId is > 0
            && benchmark.DistrictMedianPerM2.TryGetValue((offer.DistrictId.Value, typeGroup), out var distPerM2)
            && distPerM2 > 0)
        {
            estimated = Math.Round(distPerM2 * offer.Area.Value);
            sourceLabel = "AI · Trung vị quận/huyện";
        }

        if (!estimated.HasValue && offer.ProvinceId is > 0
            && benchmark.ProvinceMedianPerM2.TryGetValue((offer.ProvinceId.Value, typeGroup), out var provPerM2)
            && provPerM2 > 0)
        {
            estimated = Math.Round(provPerM2 * offer.Area.Value);
            sourceLabel = "AI · Trung vị tỉnh";
        }

        if (!estimated.HasValue || estimated.Value <= 0)
            return;

        var diffPct = Math.Round((double)((offer.PriceVnd.Value - estimated.Value) / estimated.Value * 100m), 1);
        offer.AiEstimatedPriceVnd = estimated.Value;
        offer.AiDiffPercent = diffPct;
        offer.AiBenchmarkSource = sourceLabel;
        offer.IsBargain = diffPct <= -10.0 && diffPct >= -65.0;
    }

    /// <summary>Feature 2: Phân biệt Chính chủ vs Môi giới và gom nhóm tin trùng rải nhiều nơi.</summary>
    public static void AnalyzeOfferOwnershipAndDuplicates(
        List<SalerSellerOfferDto> offers,
        IReadOnlyDictionary<string, string?>? rawContentsByKey = null)
    {
        var active = offers.Where(o => !o.IsNoise).ToList();
        if (active.Count == 0) return;

        var phoneCounts = active
            .Where(o => !string.IsNullOrWhiteSpace(o.SellerPhone))
            .GroupBy(o => o.SellerPhone!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        string[] brokerCues =
        [
            "chinh chu gui", "gui ban", "nguon f0", "gia f0", "hang f0", "em lien", "em co",
            "ben em", "san giao dich", "moi gioi", "ky gui", "nhan ky gui", "#cuongvinhland",
            "bdsnghean", "kim chi", "lo 1", "lo 2", "hoa hong"
        ];
        string[] ownerCues =
        [
            "chinh chu ban", "chinh chu can ban", "chinh chu chuyen", "chinh chu",
            "so trao tay", "gia dinh can ban", "nha em ban", "nha em co du",
            "khong qua trung gian", "mien trung gian", "cua bo me"
        ];

        foreach (var offer in active)
        {
            var raw = rawContentsByKey != null && rawContentsByKey.TryGetValue(offer.OfferKey, out var r) ? r : "";
            var norm = NormalizeKey($"{offer.Title} {raw}");
            var freq = !string.IsNullOrWhiteSpace(offer.SellerPhone)
                && phoneCounts.TryGetValue(offer.SellerPhone!, out var c) ? c : 0;

            var hasBrokerPrefix = Regex.IsMatch(norm, @"\bma\s*\d+\b", RegexOptions.IgnoreCase);
            var hasBrokerCue = hasBrokerPrefix || brokerCues.Any(p => norm.Contains(p, StringComparison.Ordinal));
            var hasOwnerCue = ownerCues.Any(p => norm.Contains(p, StringComparison.Ordinal));

            if (freq >= 2 || (hasBrokerCue && !norm.Contains("khong qua trung gian", StringComparison.Ordinal)))
            {
                offer.SellerRole = "BROKER";
                offer.BrokerPostCount = Math.Max(1, freq);
            }
            else if (hasOwnerCue)
            {
                offer.SellerRole = "OWNER";
            }
            else
            {
                offer.SellerRole = "UNKNOWN";
            }
        }

        // Gom nhóm tin trùng (cùng phường + xấp xỉ diện tích ±3% & giá ±5%, hoặc tiêu đề tương đồng >= 80%)
        var tokenCache = active.ToDictionary(
            o => o.OfferKey,
            o => NormalizeKey(o.Title).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 2)
                .ToHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal);

        var assigned = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < active.Count; i++)
        {
            var seed = active[i];
            if (!assigned.Add(seed.OfferKey)) continue;

            var cluster = new List<SalerSellerOfferDto> { seed };
            var seedWard = StripWardPrefix(NormalizeKey(seed.Ward));
            var seedTokens = tokenCache[seed.OfferKey];

            for (var j = i + 1; j < active.Count; j++)
            {
                var cand = active[j];
                if (assigned.Contains(cand.OfferKey)) continue;
                if (!string.Equals(seed.TransactionType, cand.TransactionType, StringComparison.Ordinal))
                    continue;

                var sameSpecs = false;
                var candWard = StripWardPrefix(NormalizeKey(cand.Ward));
                if (!string.IsNullOrEmpty(seedWard) && seedWard == candWard
                    && seed.Area is > 0 && cand.Area is > 0
                    && seed.PriceVnd is > 0 && cand.PriceVnd is > 0)
                {
                    var areaDiff = Math.Abs(seed.Area.Value - cand.Area.Value) / Math.Max(seed.Area.Value, cand.Area.Value);
                    var priceDiff = Math.Abs(seed.PriceVnd.Value - cand.PriceVnd.Value) / Math.Max(seed.PriceVnd.Value, cand.PriceVnd.Value);
                    sameSpecs = areaDiff <= 0.03m && priceDiff <= 0.05m;
                }

                var titleSimilar = false;
                if (!sameSpecs && seed.Title.Length >= 25 && cand.Title.Length >= 25)
                {
                    var candTokens = tokenCache[cand.OfferKey];
                    if (seedTokens.Count >= 5 && candTokens.Count >= 5)
                    {
                        var inter = seedTokens.Count(t => candTokens.Contains(t));
                        var union = seedTokens.Count + candTokens.Count - inter;
                        if (union > 0 && (double)inter / union >= 0.80)
                            titleSimilar = true;
                    }
                }

                if (sameSpecs || titleSimilar)
                {
                    assigned.Add(cand.OfferKey);
                    cluster.Add(cand);
                }
            }

            if (cluster.Count < 2) continue;

            var leader = cluster
                .OrderByDescending(x => x.SellerRole == "OWNER")
                .ThenByDescending(x => !string.IsNullOrWhiteSpace(x.SellerPhone))
                .ThenByDescending(x => x.ListingId.HasValue)
                .ThenByDescending(x => x.CreatedAtUtc)
                .First();

            leader.DuplicateGroupCount = cluster.Count;
            leader.IsDuplicateOffer = false;

            foreach (var item in cluster)
            {
                if (ReferenceEquals(item, leader)) continue;
                item.IsDuplicateOffer = true;
                item.DuplicateOfOfferKey = leader.OfferKey;
                item.DuplicateGroupCount = cluster.Count;
            }
        }
    }

    /// <summary>Feature 3: Tạo nội dung so sánh 1-5 lô gửi khách qua Zalo (tự ẩn SĐT/tên/link chủ nhà để bảo vệ kèo).</summary>
    public static string BuildBlindComparisonText(string? buyerName, IReadOnlyList<SalerSellerOfferDto> offers)
    {
        if (offers.Count == 0) return string.Empty;

        static string StripPhones(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = PhoneRegex.Replace(raw, "[Liên hệ Saler]");
            s = Regex.Replace(s, @"(?:\+?84|0)\d{8,10}", "[Liên hệ Saler]");
            return s.Trim();
        }

        var greetingName = string.IsNullOrWhiteSpace(buyerName) ? "anh/chị" : buyerName.Trim();
        var sb = new StringBuilder();
        sb.AppendLine($"Chào {greetingName}, em tổng hợp {offers.Count} lựa chọn phù hợp nhất để mình dễ so sánh (giá & vị trí thực tế):");
        sb.AppendLine();

        for (var idx = 0; idx < offers.Count; idx++)
        {
            var o = offers[idx];
            var loc = string.Join(", ", new[] { StripPhones(o.Ward), StripPhones(o.Province) }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var areaText = o.Area is > 0 ? $"{o.Area.Value:0.##}m²" : "Chưa rõ DT";
            var unitPriceText = o.Area is > 0 && o.PriceVnd is > 0
                ? $" (~{Math.Round(o.PriceVnd.Value / o.Area.Value / 1_000_000m, 1):0.#} tr/m²)"
                : "";
            var aiTag = o.IsBargain && o.AiDiffPercent.HasValue
                ? $" 🔥 Rẻ hơn mặt bằng AI {Math.Abs(o.AiDiffPercent.Value):0.#}%"
                : "";
            var safeTitle = StripPhones(SanitizeListingTitle(
                o.Title,
                null,
                o.PropertyType,
                o.Ward,
                o.Province,
                o.Area,
                o.TransactionType,
                o.ListingId ?? o.SourceDataId));
            if (safeTitle.Length > 90) safeTitle = TruncateAtWord(safeTitle, 90);

            sb.AppendLine($"{idx + 1}. [{(o.TransactionType == "THUE" ? "Cho thuê" : "Bán")}] {safeTitle}");
            sb.AppendLine($"   • Khu vực: {(string.IsNullOrWhiteSpace(loc) ? "Nghệ An / Hà Tĩnh" : loc)} | Loại: {o.PropertyType ?? "BĐS"}");
            sb.AppendLine($"   • Diện tích: {areaText} | Giá: {o.PriceDisplay}{unitPriceText}{aiTag}");
        }

        sb.AppendLine();
        sb.Append("Anh/chị ưng mã số nào nhắn lại em gửi định vị Google Maps & hẹn lịch đi xem thực tế trực tiếp nhé!");
        return sb.ToString();
    }

    /// <summary>Feature 4 &amp; 5: Tính hoa hồng dự kiến, cảnh báo nhắc lịch hẹn xem / follow-up quá 3 ngày và cờ Khách Nóng.</summary>
    public static void ApplyCrmPipelineMetrics(SalerBuyerDemandDto buyer, DateTime utcNow)
    {
        var baseValue = buyer.EstimatedDealValueVnd ?? buyer.BudgetMaxVnd ?? buyer.BudgetMinVnd;
        if (buyer.CommissionPercent is > 0 && baseValue is > 0)
        {
            buyer.EstimatedCommissionVnd = Math.Round(baseValue.Value * buyer.CommissionPercent.Value / 100m);
        }
        else
        {
            buyer.EstimatedCommissionVnd = null;
        }

        var isClosedOrIgnored = string.Equals(buyer.Status, "CLOSED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(buyer.Status, "IGNORED", StringComparison.OrdinalIgnoreCase);

        if (!buyer.IsNoise && !isClosedOrIgnored)
        {
            if (buyer.ViewingAtUtc.HasValue && buyer.ViewingAtUtc.Value < utcNow)
            {
                buyer.FollowUpAlertCode = "OVERDUE_VIEWING";
                buyer.FollowUpAlertLabel = $"Quá lịch xem ({buyer.ViewingAtUtc.Value.AddHours(7):dd/MM HH:mm})";
            }
            else if (buyer.ViewingAtUtc.HasValue && buyer.ViewingAtUtc.Value <= utcNow.AddHours(48))
            {
                buyer.FollowUpAlertCode = "UPCOMING_VIEWING";
                buyer.FollowUpAlertLabel = $"Hẹn xem {buyer.ViewingAtUtc.Value.AddHours(7):dd/MM HH:mm}";
            }
            else
            {
                var lastTouch = buyer.LastContactedAtUtc ?? buyer.CreatedAtUtc;
                if (lastTouch <= utcNow.AddDays(-3))
                {
                    buyer.FollowUpAlertCode = "NEED_FOLLOWUP";
                    buyer.FollowUpAlertLabel = "Quá 3 ngày chưa follow-up";
                }
            }
        }

        buyer.IsHotLead = !buyer.IsNoise
            && string.Equals(buyer.Status, "NEW", StringComparison.OrdinalIgnoreCase)
            && (!string.IsNullOrWhiteSpace(buyer.BuyerPhone) || buyer.IntentScore >= 85m);
    }

    /// <summary>Feature 6a: Gộp hồ sơ khách trùng (cùng SĐT hoặc cùng link FB + phường/xã) để tránh gọi trùng.</summary>
    public static List<SalerBuyerDemandDto> DeduplicateBuyers(IReadOnlyList<SalerBuyerDemandDto> buyers)
    {
        var result = new List<SalerBuyerDemandDto>(buyers.Count);
        var clean = new List<SalerBuyerDemandDto>();
        foreach (var b in buyers)
        {
            if (b.IsNoise)
                result.Add(b);
            else
                clean.Add(b);
        }

        var groups = new Dictionary<string, List<SalerBuyerDemandDto>>(StringComparer.OrdinalIgnoreCase);
        var unkeyed = new List<SalerBuyerDemandDto>();

        foreach (var b in clean)
        {
            string? key = null;
            if (!string.IsNullOrWhiteSpace(b.BuyerPhone))
            {
                key = $"PHONE:{b.BuyerPhone.Trim()}";
            }
            else if (!string.IsNullOrWhiteSpace(b.FacebookProfileUrl) && !string.IsNullOrWhiteSpace(b.Ward))
            {
                var canonProfile = CrawlImportService.CanonicalUrl(b.FacebookProfileUrl);
                var pKey = string.IsNullOrEmpty(canonProfile) ? b.FacebookProfileUrl.Trim().ToLowerInvariant() : canonProfile;
                key = $"FB:{pKey}|{StripWardPrefix(NormalizeKey(b.Ward))}";
            }
            else if (!string.IsNullOrWhiteSpace(b.FacebookProfileUrl) && !string.IsNullOrWhiteSpace(b.OriginalPostUrl))
            {
                var canonProfile = CrawlImportService.CanonicalUrl(b.FacebookProfileUrl);
                var canonPost = CrawlImportService.CanonicalUrl(b.OriginalPostUrl);
                var pKey = string.IsNullOrEmpty(canonProfile) ? b.FacebookProfileUrl.Trim().ToLowerInvariant() : canonProfile;
                var uKey = string.IsNullOrEmpty(canonPost) ? b.OriginalPostUrl.Trim().ToLowerInvariant() : canonPost;
                key = $"FB_POST:{pKey}|{uKey}";
            }
            else if (!string.IsNullOrWhiteSpace(b.SummaryText))
            {
                var nameNorm = NormalizeKey(b.BuyerName);
                var summaryNorm = NormalizeKey(b.SummaryText);
                if (!string.IsNullOrEmpty(summaryNorm) && (!string.IsNullOrEmpty(nameNorm) || b.ChannelId.HasValue))
                {
                    key = $"CMT:{b.ChannelId ?? 0}|{nameNorm}|{summaryNorm}";
                }
            }

            if (key == null)
            {
                unkeyed.Add(b);
                continue;
            }

            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<SalerBuyerDemandDto>();
                groups[key] = list;
            }
            list.Add(b);
        }

        foreach (var g in groups.Values)
        {
            if (g.Count == 1)
            {
                result.Add(g[0]);
                continue;
            }

            var primary = g
                .OrderByDescending(x => x.LeadId.HasValue)
                .ThenByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.IntentScore)
                .First();

            primary.MergedInquiryCount = g.Count;
            primary.MergedSummaries = g
                .Select(x => x.SummaryText)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToList();
            primary.BudgetMinVnd ??= g.Select(x => x.BudgetMinVnd).FirstOrDefault(v => v is > 0);
            primary.BudgetMaxVnd ??= g.Select(x => x.BudgetMaxVnd).FirstOrDefault(v => v is > 0);
            primary.Ward ??= g.Select(x => x.Ward).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            primary.District ??= g.Select(x => x.District).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            primary.Province ??= g.Select(x => x.Province).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            primary.IntentScore = Math.Max(primary.IntentScore, g.Max(x => x.IntentScore));
            primary.CreatedAtUtc = g.Max(x => x.CreatedAtUtc);

            result.Add(primary);
        }

        result.AddRange(unkeyed);
        return result.OrderByDescending(b => b.CreatedAtUtc).ToList();
    }

    /// <summary>Feature 6b: Quét ngược từ 1 lô đất mới ra toàn bộ khách cần mua phù hợp theo khung 3 tầng khu vực.</summary>
    public static List<SalerReverseMatchResultDto> MatchReverseOfferToBuyers(
        SalerSellerOfferDto customOffer,
        IReadOnlyList<SalerBuyerDemandDto> allBuyers,
        int minScore = 50,
        int maxResults = 25)
    {
        var matches = new List<SalerReverseMatchResultDto>();
        foreach (var buyer in allBuyers)
        {
            if (buyer.IsNoise || string.Equals(buyer.Status, "IGNORED", StringComparison.OrdinalIgnoreCase))
                continue;

            var (score, tier, reasons) = ScoreMatchDetailed(buyer, customOffer);
            if (score < minScore) continue;

            matches.Add(new SalerReverseMatchResultDto
            {
                Buyer = buyer,
                MatchScore = score,
                LocationTier = tier,
                Reasons = reasons,
                BuyerOutreachScript = BuildBuyerOutreachScript(buyer, customOffer),
                SourcePool = buyer.SourceBadge
            });
        }

        return matches
            .OrderBy(m => m.LocationTier)
            .ThenByDescending(m => m.Buyer.CreatedAtUtc)
            .ThenByDescending(m => m.MatchScore)
            .ThenByDescending(m => !string.IsNullOrWhiteSpace(m.Buyer.BuyerPhone))
            .Take(maxResults)
            .ToList();
    }

    public static string BuildPairDedupeKey(string demandKey, string offerKey)
        => $"{(demandKey ?? string.Empty).Trim()}|{(offerKey ?? string.Empty).Trim()}";

    public static string? MaskPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = Regex.Replace(phone, @"\D", "");
        if (digits.Length >= 8)
            return $"{digits[..4]}***{digits[^3..]}";
        if (digits.Length >= 5)
            return $"{digits[..2]}***{digits[^2..]}";
        return "09xx***xxx";
    }

    public static string StripSensitiveContactAndAddress(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var s = PhoneRegex.Replace(raw, "");
        s = Regex.Replace(s, @"(?:\+?84|0)\d{8,10}", "");
        s = Regex.Replace(s, @"https?://\S+|www\.\S+|(?:facebook\.com|fb\.com|zalo\.me|tiktok\.com)/\S+", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\b(?:số\s*nhà|sn|ngõ|ngách|hẻm|kiệt|lô\s*số|thửa\s*số)\s*[A-Za-z0-9\/\-\.]+\b", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s{2,}", " ").Trim(' ', '-', ',', '.', '|', ':', ';');
        return s;
    }

    /// <summary>
    /// Tạo bộ Phân tích & Đặt vấn đề chào hàng 2 đầu (che tuyệt đối SĐT/URL/số nhà gốc),
    /// tự động nhận diện khách từ bình luận Trang đối thủ để nhấn mạnh lợi thế so sánh.
    /// </summary>
    public static SalerDualPitchDto BuildStructuredDualPitch(
        SalerBuyerDemandDto buyer,
        SalerSellerOfferDto offer,
        int matchScore,
        IReadOnlyList<string>? matchReasons,
        string? dealCode = null)
    {
        var isRent = string.Equals(offer.TransactionType, "THUE", StringComparison.OrdinalIgnoreCase);
        var buyerTxLabel = isRent ? "cần thuê" : "cần mua";
        var propType = string.IsNullOrWhiteSpace(offer.PropertyType) ? "bất động sản" : offer.PropertyType.Trim();
        var loc = string.Join(", ", new[] { offer.Ward, offer.District, offer.Province }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(StripSensitiveContactAndAddress)
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(loc)) loc = "Nghệ An";

        var safeTitle = StripSensitiveContactAndAddress(SanitizeListingTitle(
            offer.Title,
            null,
            offer.PropertyType,
            offer.Ward,
            offer.Province,
            offer.Area,
            offer.TransactionType,
            offer.ListingId ?? offer.SourceDataId));
        if (string.IsNullOrWhiteSpace(safeTitle))
            safeTitle = $"{(isRent ? "Cho thuê" : "Bán")} {propType} khu vực {loc}";
        if (safeTitle.Length > 100)
            safeTitle = TruncateAtWord(safeTitle, 100);

        var areaText = offer.Area is > 0 ? $"{offer.Area.Value:0.##}m²" : "Chưa nêu rõ DT";
        var unitPriceText = offer.Area is > 0 && offer.PriceVnd is > 0
            ? $" (~{Math.Round(offer.PriceVnd.Value / offer.Area.Value / 1_000_000m, 1):0.#} tr/m²)"
            : string.Empty;

        var aiInsight = offer.IsBargain && offer.AiDiffPercent.HasValue
            ? $"Thấp hơn mặt bằng Định giá AI khoảng {Math.Abs(offer.AiDiffPercent.Value):0.#}% (giá rất tốt để chốt sớm)"
            : offer.AiDiffPercent.HasValue
                ? $"Sát mặt bằng Định giá AI khu vực ({offer.AiDiffPercent.Value:+0.#;-0.#;0}%)"
                : "Mức giá phù hợp tầm ngân sách tìm kiếm";

        var isCompetitor = !string.IsNullOrWhiteSpace(buyer.ChannelName);
        var greetingBuyer = string.IsNullOrWhiteSpace(buyer.BuyerName) ? "anh/chị" : buyer.BuyerName.Trim();

        // 1. Kịch bản đặt vấn đề gửi KHÁCH MUA (ẩn hoàn toàn SĐT/tên chủ bán/số nhà/link gốc để khách làm việc qua môi giới)
        var buyerSb = new StringBuilder();
        if (isCompetitor)
        {
            buyerSb.AppendLine($"Chào {greetingBuyer}, thấy anh/chị đang quan tâm tìm {propType} khu vực {loc} — bên em hiện có sẵn 1 sản phẩm tương đương để mình so sánh thêm trước khi quyết định:");
        }
        else
        {
            buyerSb.AppendLine($"Chào {greetingBuyer}, dựa theo nhu cầu {buyerTxLabel} {propType} tầm {buyer.BudgetDisplay} tại {loc}, em gửi anh/chị tham khảo sản phẩm phù hợp ({matchScore}%):");
        }
        buyerSb.AppendLine($"• Sản phẩm: [{(isRent ? "Cho thuê" : "Bán")}] {safeTitle}");
        buyerSb.AppendLine($"• Khu vực: {loc} | Diện tích: {areaText}");
        buyerSb.AppendLine($"• Giá chào: {offer.PriceDisplay}{unitPriceText}");
        buyerSb.AppendLine($"• Điểm nổi bật: {aiInsight}.{(offer.SellerRole == "OWNER" ? " Nguồn chính chủ dễ thương lượng trực tiếp." : string.Empty)}");
        if (matchReasons != null && matchReasons.Count > 0)
        {
            buyerSb.AppendLine($"• Lý do phù hợp: {string.Join(" · ", matchReasons.Take(3))}.");
        }
        buyerSb.Append("Anh/chị quan tâm phương án này nhắn lại giúp em để em gửi thêm thông tin & sắp xếp lịch đi xem thực tế nhé!");

        // 2. Kịch bản đặt vấn đề gửi CHỦ BÁN (ẩn tuyệt đối tên & SĐT khách mua để chủ làm việc qua môi giới)
        var sellerSb = new StringBuilder();
        var buyerProfileCode = !string.IsNullOrWhiteSpace(dealCode) ? dealCode : $"KH-{Math.Abs(buyer.DemandKey.GetHashCode()) % 10000:D4}";
        sellerSb.AppendLine($"Chào anh/chị, em là môi giới BĐS phụ trách khu vực {loc}.");
        sellerSb.AppendLine($"Hiện bên em đang có khách nét ({buyerProfileCode}) tìm mua đúng {propType} tại {loc}, tài chính sẵn sàng tầm {buyer.BudgetDisplay}.");
        sellerSb.AppendLine($"Cho em hỏi sản phẩm \"{safeTitle}\" (giá chào {offer.PriceDisplay}) hiện bên mình còn giao dịch không ạ?");
        sellerSb.Append("Nếu còn và bên mình có gửi phí môi giới cho anh em dẫn khách, anh/chị nhắn giúp em để em trao đổi và hẹn lịch dẫn khách qua xem trực tiếp nhé!");

        var summary = $"Khớp {matchScore}% · {loc} · {offer.PriceDisplay}{unitPriceText} · {aiInsight}"
            + (isCompetitor ? $" · Đón khách từ kênh đối thủ ({buyer.ChannelName})" : string.Empty);

        return new SalerDualPitchDto
        {
            SellerPitch = sellerSb.ToString().Trim(),
            BuyerPitch = buyerSb.ToString().Trim(),
            AnalysisSummary = summary,
            IsCompetitorInterception = isCompetitor,
            CompetitorChannelName = buyer.ChannelName
        };
    }

    private static string BuildSellerOutreachScript(SalerBuyerDemandDto buyer, SalerSellerOfferDto offer)
    {
        var loc = !string.IsNullOrEmpty(offer.Ward) ? offer.Ward : (offer.Province ?? "khu vực này");
        return $"Chào anh/chị, em là môi giới BĐS tại {loc}. Em hiện có khách đang tìm mua {offer.PropertyType ?? "bất động sản"} tầm giá {buyer.BudgetDisplay}. Cho em hỏi sản phẩm \"{offer.Title}\" ({offer.PriceDisplay}) còn giao dịch không ạ? Nếu phù hợp em xin phép dẫn khách xem và trao đổi phí hoa hồng môi giới trước khi dẫn khách.";
    }

    private static string BuildBuyerOutreachScript(SalerBuyerDemandDto buyer, SalerSellerOfferDto offer)
    {
        var areaPart = offer.Area is > 0 ? $", diện tích {offer.Area.Value:0.##}m²" : "";
        var locPart = !string.IsNullOrEmpty(offer.Ward) ? $" tại {offer.Ward}" : "";
        return $"Chào {buyer.BuyerName}, em gửi anh/chị tham khảo sản phẩm đang bán{locPart}: \"{offer.Title}\" — giá {offer.PriceDisplay}{areaPart}. Nếu anh/chị quan tâm, nhắn lại giúp em để em gửi vị trí và hẹn lịch xem thực tế nhé!";
    }

    private static string StripProvincePrefix(string text)
    {
        if (text.StartsWith("tinh ", StringComparison.Ordinal)) return text[5..].Trim();
        if (text.StartsWith("thanh pho ", StringComparison.Ordinal)) return text[10..].Trim();
        return text;
    }

    private static string StripWardPrefix(string text)
    {
        if (text.StartsWith("phuong ", StringComparison.Ordinal)) return text[7..].Trim();
        if (text.StartsWith("xa ", StringComparison.Ordinal)) return text[3..].Trim();
        if (text.StartsWith("thi tran ", StringComparison.Ordinal)) return text[9..].Trim();
        return text;
    }

    private static string StripDistrictPrefix(string text)
    {
        if (text.StartsWith("quan ", StringComparison.Ordinal)) return text[5..].Trim();
        if (text.StartsWith("huyen ", StringComparison.Ordinal)) return text[6..].Trim();
        if (text.StartsWith("thi xa ", StringComparison.Ordinal)) return text[7..].Trim();
        if (text.StartsWith("thanh pho ", StringComparison.Ordinal)) return text[10..].Trim();
        if (text.StartsWith("tp ", StringComparison.Ordinal)) return text[3..].Trim();
        if (text.StartsWith("tp.", StringComparison.Ordinal)) return text[3..].Trim();
        return text;
    }
}
