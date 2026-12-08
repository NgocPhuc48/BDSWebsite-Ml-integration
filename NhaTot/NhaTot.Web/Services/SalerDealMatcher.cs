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
}

public sealed class SalerDealPairDto
{
    public SalerBuyerDemandDto Buyer { get; set; } = default!;
    public List<SalerMatchedOfferDto> MatchedOffers { get; set; } = new();
    public int BestScore => MatchedOffers.Count > 0 ? MatchedOffers[0].MatchScore : 0;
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

        return new SalerBuyerDemandDto
        {
            DemandKey = $"COMMENT_{lead.Id}",
            LeadId = lead.Id,
            SourceBadge = string.IsNullOrWhiteSpace(lead.CaptureMethod) ? "Bình luận" : $"Cmt · {lead.CaptureMethod}",
            BuyerName = string.IsNullOrWhiteSpace(lead.CommenterName) ? "Khách bình luận" : lead.CommenterName.Trim(),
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
        var cleanSummary = RealEstateTextExtractor.CleanIcons(rawText);
        if (cleanSummary.Length > 260) cleanSummary = cleanSummary[..260].TrimEnd() + "…";

        return new SalerBuyerDemandDto
        {
            DemandKey = $"DEMAND_{row.MaDuLieu}",
            SourceDataId = row.MaDuLieu,
            SourceBadge = row.MaNguonNavigation?.TenNguon ?? "Bài tìm mua",
            BuyerName = string.IsNullOrWhiteSpace(row.TieuDe) ? "Khách đăng tìm mua" : row.TieuDe.Trim(),
            BuyerPhone = ExtractPhone(rawText),
            OriginalPostUrl = row.Urltin,
            PostTitle = row.TieuDe,
            SummaryText = string.IsNullOrWhiteSpace(cleanSummary) ? "Bài đăng nhu cầu tìm mua" : cleanSummary,
            Province = !string.IsNullOrWhiteSpace(row.TinhNguon) ? row.TinhNguon : extracted.Province,
            District = ResolveDistrict(!string.IsNullOrWhiteSpace(row.PhuongXaNguon) ? row.PhuongXaNguon : extracted.Ward, !string.IsNullOrWhiteSpace(row.TinhNguon) ? row.TinhNguon : extracted.Province, wards),
            Ward = !string.IsNullOrWhiteSpace(row.PhuongXaNguon) ? row.PhuongXaNguon : extracted.Ward,
            PropertyType = !string.IsNullOrWhiteSpace(row.LoaiBdsnguon) ? row.LoaiBdsnguon : extracted.Type,
            TransactionType = NormalizeTransactionType(row.LoaiGiaoDichDaDuyet ?? extracted.TransactionType),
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
            SellerName = listing.MaNguoiDangNavigation?.HoTen ?? "Chủ tin đăng",
            SellerPhone = ExtractPhone(listing.MaNguoiDangNavigation?.SoDienThoai) ?? listing.MaNguoiDangNavigation?.SoDienThoai,
            ListingUrl = $"/TinDang/ChiTiet/{listing.MaTin}",
            CreatedAtUtc = listing.NgayDang ?? DateTime.UtcNow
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
        var cleanTitle = RealEstateTextExtractor.CleanIcons(string.IsNullOrWhiteSpace(row.TieuDe) ? rawText : row.TieuDe);
        if (cleanTitle.Length > 120) cleanTitle = cleanTitle[..120].TrimEnd() + "…";

        return new SalerSellerOfferDto
        {
            OfferKey = $"CRAWL_{row.MaDuLieu}",
            SourceDataId = row.MaDuLieu,
            SourceLabel = row.MaNguonNavigation?.TenNguon ?? "Nguồn ngoài",
            Title = string.IsNullOrWhiteSpace(cleanTitle) ? $"Tin nguồn #{row.MaDuLieu}" : cleanTitle,
            PriceVnd = price,
            PriceDisplay = priceText,
            Area = row.DienTich ?? extracted.Area,
            PropertyType = !string.IsNullOrWhiteSpace(row.LoaiBdsnguon) ? row.LoaiBdsnguon : extracted.Type,
            TransactionType = NormalizeTransactionType(row.LoaiGiaoDichDaDuyet ?? extracted.TransactionType),
            Province = !string.IsNullOrWhiteSpace(row.TinhNguon) ? row.TinhNguon : extracted.Province,
            District = ResolveDistrict(!string.IsNullOrWhiteSpace(row.PhuongXaNguon) ? row.PhuongXaNguon : extracted.Ward, !string.IsNullOrWhiteSpace(row.TinhNguon) ? row.TinhNguon : extracted.Province, wards),
            Ward = !string.IsNullOrWhiteSpace(row.PhuongXaNguon) ? row.PhuongXaNguon : extracted.Ward,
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
