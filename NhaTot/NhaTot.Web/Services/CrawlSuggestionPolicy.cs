namespace NhaTot.Web.Services;

public static class CrawlSuggestionPolicy
{
    // Gợi ý theo giá/diện tích với ngân sách chặt (không nới vượt trần); diện tích chỉ bắt buộc khi người dùng đặt minimumArea > 0.
    public static bool Fits(decimal? price, decimal? area, decimal? minimumPrice, decimal? maximumPrice, decimal? minimumArea)
    {
        if (maximumPrice is <= 0) return false;
        if (minimumPrice.HasValue && maximumPrice.HasValue && minimumPrice.Value > maximumPrice.Value) return false;
        if (price is not > 0) return false;
        if (minimumPrice.HasValue && price.Value < minimumPrice.Value) return false;
        if (maximumPrice.HasValue && price.Value > maximumPrice.Value) return false;
        if (minimumArea is > 0 && !(area is > 0 && area.Value >= minimumArea.Value)) return false;
        return true;
    }

    public static bool FitsRange(decimal? priceMin, decimal? priceMax, decimal? area, decimal? minimumPrice, decimal? maximumPrice, decimal? minimumArea, bool strictBudget = true)
    {
        if (maximumPrice is <= 0) return false;
        if (minimumPrice.HasValue && maximumPrice.HasValue && minimumPrice.Value > maximumPrice.Value) return false;
        var lo = priceMin ?? priceMax;
        var hi = priceMax ?? priceMin;
        if (lo is not > 0 || hi is not > 0 || hi.Value < lo.Value) return false;
        if (minimumPrice.HasValue && hi.Value < minimumPrice.Value) return false;
        if (maximumPrice.HasValue)
        {
            var upper = strictBudget ? maximumPrice.Value : maximumPrice.Value * 1.1m;
            if (lo.Value > upper) return false;
        }
        if (minimumArea is > 0 && !(area is > 0 && area.Value >= minimumArea.Value)) return false;
        return true;
    }
}
