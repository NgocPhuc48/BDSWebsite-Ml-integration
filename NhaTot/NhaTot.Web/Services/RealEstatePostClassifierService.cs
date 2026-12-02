using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public sealed class RealEstatePostClassifierService(NhaTotDbContext db, IMemoryCache cache)
{
    private const string CacheKey = "nlp-post-classifier-v1";

    public Task<RealEstateTextClassifierModel> GetModelAsync(CancellationToken ct = default)
    {
        return cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15);
            return await TrainFromDatabaseAsync(ct);
        })!;
    }

    public async Task<(int TotalSamples, int OfferCount, int DemandCount, int NoiseCount, double SelfAccuracy)> RetrainAsync(
        CancellationToken ct = default)
    {
        var model = await TrainFromDatabaseAsync(ct);
        cache.Set(CacheKey, model, TimeSpan.FromMinutes(15));
        return (model.TotalSamples, model.OfferSampleCount, model.DemandSampleCount, model.NoiseSampleCount, model.TrainingAccuracy);
    }

    public async Task<PostClassificationResult> ClassifyAsync(string? title, string? content, CancellationToken ct = default)
    {
        var model = await GetModelAsync(ct);
        return model.Predict(title, content);
    }

    private async Task<RealEstateTextClassifierModel> TrainFromDatabaseAsync(CancellationToken ct)
    {
        var extraSamples = new List<LabeledTextSample>();
        try
        {
            var approvedListings = await db.TinDangs.AsNoTracking()
                .Where(t => t.TrangThai == "APPROVED" && (t.TieuDe != null || t.MoTa != null))
                .OrderByDescending(t => t.NgayDang)
                .Take(150)
                .Select(t => new { t.TieuDe, t.MoTa })
                .ToListAsync(ct);

            foreach (var t in approvedListings)
            {
                var combined = string.Join(" ", new[] { t.TieuDe, t.MoTa }.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (combined.Length >= 15)
                    extraSamples.Add(new LabeledTextSample(combined, PostIntentLabel.Offer));
            }

            var crawledLabeled = await db.DuLieuThuThaps.AsNoTracking()
                .Where(p => p.NoiDungGoc != null && (p.TrangThaiXuLy == "APPROVED" || p.TrangThaiXuLy == "REJECTED"))
                .OrderByDescending(p => p.MaDuLieu)
                .Take(250)
                .Select(p => new { p.TieuDe, p.NoiDungGoc, p.TrangThaiXuLy, p.LoaiNoiDungDaDuyet })
                .ToListAsync(ct);

            foreach (var p in crawledLabeled)
            {
                var combined = string.Join(" ", new[] { p.TieuDe, p.NoiDungGoc }.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (combined.Length < 15) continue;

                if (string.Equals(p.TrangThaiXuLy, "REJECTED", StringComparison.OrdinalIgnoreCase))
                {
                    extraSamples.Add(new LabeledTextSample(combined, PostIntentLabel.Noise));
                }
                else if (string.Equals(p.LoaiNoiDungDaDuyet, "DEMAND", StringComparison.OrdinalIgnoreCase))
                {
                    extraSamples.Add(new LabeledTextSample(combined, PostIntentLabel.Demand));
                }
                else if (string.Equals(p.LoaiNoiDungDaDuyet, "OFFER", StringComparison.OrdinalIgnoreCase))
                {
                    extraSamples.Add(new LabeledTextSample(combined, PostIntentLabel.Offer));
                }
            }
        }
        catch
        {
            // Fallback gracefully to DefaultSeedSamples if DB is unavailable (e.g. unit checks).
        }

        return RealEstateTextClassifierModel.Train(extraSamples);
    }
}
