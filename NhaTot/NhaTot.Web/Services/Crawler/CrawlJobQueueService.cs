using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Crawler;

public sealed class CrawlJobQueueService(
    NhaTotDbContext db,
    IPublicWebCrawlerService crawler,
    ILogger<CrawlJobQueueService> logger,
    IServiceScopeFactory? scopeFactory = null,
    IConfiguration? configuration = null) : ICrawlJobQueueService
{
    private const string AsyncCrawlingMessage = "Đang tự động quét thêm nguồn ngoài";
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> CooldownGates = new(StringComparer.OrdinalIgnoreCase);

    public async Task<CrawlEnqueueResult> EnqueueOnDemandAsync(
        int? provinceId,
        int? wardId,
        int? propertyTypeId,
        string transactionType,
        long userId,
        long? targetId,
        CancellationToken ct = default)
    {
        var tx = string.IsNullOrWhiteSpace(transactionType)
            ? "BAN"
            : transactionType.Trim().ToUpperInvariant();
        if (tx.Length > 20) tx = tx[..20];

        var cooldownKey = string.Join(
            ":",
            provinceId?.ToString(CultureInfo.InvariantCulture) ?? "*",
            wardId?.ToString(CultureInfo.InvariantCulture) ?? "*",
            propertyTypeId?.ToString(CultureInfo.InvariantCulture) ?? "*",
            tx);
        if (cooldownKey.Length > 120) cooldownKey = cooldownKey[..120];

        var cooldownMinutes = await db.LichCaoDuLieus
            .AsNoTracking()
            .Where(x => x.Id == 1)
            .Select(x => (int?)x.CooldownMinutes)
            .FirstOrDefaultAsync(ct) ?? 15;
        if (cooldownMinutes < 1) cooldownMinutes = 15;

        var gate = CooldownGates.GetOrAdd(cooldownKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var ownsTransaction = db.Database.CurrentTransaction == null;
            const int maxAttempts = 4;

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await using var txScope = ownsTransaction
                        ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
                        : null;

                    var now = DateTime.UtcNow;
                    var activeJob = await db.CrawlJobs
                        .Where(j => j.CooldownKey == cooldownKey
                                    && j.Status != "FAILED"
                                    && j.Status != "SKIPPED_COOLDOWN"
                                    && j.CooldownUntilUtc > now)
                        .OrderByDescending(j => j.Id)
                        .FirstOrDefaultAsync(ct);

                    if (activeJob != null)
                    {
                        activeJob.SharedRequestCount += 1;
                        if (activeJob.CrawlRunId.HasValue)
                        {
                            var linkedRun = await db.CrawlRuns.FirstOrDefaultAsync(r => r.Id == activeJob.CrawlRunId.Value, ct);
                            if (linkedRun != null)
                            {
                                linkedRun.UserSharedCount = Math.Max(linkedRun.UserSharedCount + 1, activeJob.SharedRequestCount);
                            }
                        }

                        await db.SaveChangesAsync(ct);
                        if (txScope != null) await txScope.CommitAsync(ct);

                        return new CrawlEnqueueResult(
                            activeJob.Id,
                            cooldownKey,
                            false,
                            true,
                            activeJob.CooldownUntilUtc,
                            activeJob.Status,
                            AsyncCrawlingMessage);
                    }

                    var job = new CrawlJob
                    {
                        CooldownKey = cooldownKey,
                        ProvinceId = provinceId,
                        WardId = wardId,
                        PropertyTypeId = propertyTypeId,
                        TransactionType = tx,
                        Status = "PENDING",
                        TriggeredByUserId = userId,
                        TargetId = targetId,
                        SharedRequestCount = 1,
                        CooldownUntilUtc = now.AddMinutes(cooldownMinutes),
                        CreatedAtUtc = now
                    };

                    db.CrawlJobs.Add(job);
                    await db.SaveChangesAsync(ct);
                    if (txScope != null) await txScope.CommitAsync(ct);

                    return new CrawlEnqueueResult(
                        job.Id,
                        job.CooldownKey,
                        true,
                        false,
                        job.CooldownUntilUtc,
                        job.Status,
                        AsyncCrawlingMessage);
                }
                catch (Exception ex) when (ownsTransaction && attempt < maxAttempts && IsDeadlockException(ex))
                {
                    logger.LogWarning(ex, "Deadlock khi xếp hàng CrawlJob ({CooldownKey}), thử lại lần {Attempt}.", cooldownKey, attempt);
                    db.ChangeTracker.Clear();
                    await Task.Delay(Random.Shared.Next(15, 60) * attempt, ct);
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<int> ProcessPendingJobsAsync(CancellationToken ct = default)
    {
        var staleThreshold = DateTime.UtcNow.AddMinutes(-10);
        await db.CrawlJobs
            .Where(j => j.Status == "RUNNING" && j.StartedAtUtc != null && j.StartedAtUtc < staleThreshold)
            .ExecuteUpdateAsync(u => u
                .SetProperty(j => j.Status, "PENDING")
                .SetProperty(j => j.StartedAtUtc, (DateTime?)null), ct);

        var pendingIds = await db.CrawlJobs
            .AsNoTracking()
            .Where(j => j.Status == "PENDING")
            .OrderBy(j => j.Id)
            .Select(j => j.Id)
            .Take(10)
            .ToListAsync(ct);

        var processed = 0;
        foreach (var jobId in pendingIds)
        {
            if (ct.IsCancellationRequested) break;

            var claimed = await db.CrawlJobs
                .Where(j => j.Id == jobId && j.Status == "PENDING")
                .ExecuteUpdateAsync(u => u
                    .SetProperty(j => j.Status, "RUNNING")
                    .SetProperty(j => j.StartedAtUtc, DateTime.UtcNow), ct);

            if (claimed == 0) continue;

            var job = await db.CrawlJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job == null) continue;

            try
            {
                var runResult = await crawler.RunAllActiveAsync("ON_DEMAND", job.ProvinceId, job.PropertyTypeId, ct);
                var primaryRunId = runResult.CrawlRunIds.FirstOrDefault() is > 0
                    ? runResult.CrawlRunIds[0]
                    : runResult.CrawlRunId;

                var multiEnabled = configuration?.GetValue<bool?>("MultiSourceCrawler:Enabled") ?? false;
                if (multiEnabled && scopeFactory != null)
                {
                    var hasLoopbackTestSource = await db.NguonDuLieus.AsNoTracking()
                        .Where(s => s.TrangThai == "ACTIVE" && s.DiaChiWebsite != null)
                        .AnyAsync(s => s.DiaChiWebsite!.Contains("127.0.0.1") || s.DiaChiWebsite.Contains("localhost"), ct);

                    if (!hasLoopbackTestSource)
                    {
                        using var msScope = scopeFactory.CreateScope();
                        var multiCrawler = msScope.ServiceProvider.GetService<IMultiSourcePlaywrightCrawler>();
                        if (multiCrawler != null)
                        {
                            await multiCrawler.RunForJobAsync(job, ct);
                        }
                    }
                }

                job.CrawlRunId = primaryRunId;
                job.CompletedAtUtc = DateTime.UtcNow;
                job.Status = runResult.Status == "FAILED" ? "FAILED" : "COMPLETED";
                if (runResult.Status == "FAILED" && !string.IsNullOrWhiteSpace(runResult.StopReason))
                {
                    job.ErrorMessage = runResult.StopReason.Length <= 1000
                        ? runResult.StopReason
                        : runResult.StopReason[..1000];
                }

                var latestSharedCount = await db.CrawlJobs
                    .AsNoTracking()
                    .Where(j => j.Id == jobId)
                    .Select(j => j.SharedRequestCount)
                    .FirstOrDefaultAsync(CancellationToken.None);
                var effectiveSharedCount = Math.Max(job.SharedRequestCount, latestSharedCount);

                if (primaryRunId.HasValue && effectiveSharedCount > 1)
                {
                    var run = await db.CrawlRuns.FirstOrDefaultAsync(r => r.Id == primaryRunId.Value, CancellationToken.None);
                    if (run != null)
                    {
                        run.UserSharedCount = Math.Max(run.UserSharedCount, effectiveSharedCount);
                    }
                }

                await db.SaveChangesAsync(CancellationToken.None);
                processed++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Xử lý CrawlJob #{JobId} gặp lỗi.", jobId);
                job.Status = "FAILED";
                job.CompletedAtUtc = DateTime.UtcNow;
                job.ErrorMessage = ex.Message.Length <= 1000 ? ex.Message : ex.Message[..1000];
                await db.SaveChangesAsync(CancellationToken.None);
            }
        }

        return processed;
    }

    private static bool IsDeadlockException(Exception ex)
    {
        for (Exception? cur = ex; cur != null; cur = cur.InnerException)
        {
            var type = cur.GetType();
            var numberProp = type.GetProperty("Number");
            if (numberProp?.GetValue(cur) is int num && num is 1205 or 1213)
                return true;

            var sqlStateProp = type.GetProperty("SqlState");
            if (sqlStateProp?.GetValue(cur) is string state && state == "40001")
                return true;

            if (cur.Message.Contains("deadlock", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
