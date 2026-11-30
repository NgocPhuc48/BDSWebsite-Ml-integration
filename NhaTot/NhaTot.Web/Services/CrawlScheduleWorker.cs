using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services;

public sealed class CrawlScheduleWorker(IServiceScopeFactory scopes, ILogger<CrawlScheduleWorker> logger) : BackgroundService
{
    private bool _recoveredStartupState;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Lịch thu thập chưa xử lý được. Kiểm tra kết nối database và cấu hình nguồn dữ liệu.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var crawler = scope.ServiceProvider.GetRequiredService<IPublicWebCrawlerService>();
        var jobQueue = scope.ServiceProvider.GetRequiredService<ICrawlJobQueueService>();

        if (!_recoveredStartupState)
        {
            await RecoverStaleStatesAsync(db, ct);
            _recoveredStartupState = true;
        }

        await jobQueue.ProcessPendingJobsAsync(ct);

        var schedule = await db.LichCaoDuLieus.SingleOrDefaultAsync(x => x.Id == 1, ct);
        if (schedule == null)
            return;

        if (!CrawlScheduleRules.Due(schedule.Enabled, schedule.ActiveRunId, schedule.Status, schedule.NextRunUtc, DateTime.UtcNow))
            return;

        var activeSources = await db.NguonDuLieus
            .AsNoTracking()
            .Where(x => x.TrangThai == "ACTIVE")
            .ToListAsync(ct);

        var validSourceCount = activeSources.Count(x => !string.IsNullOrEmpty(CrawlImportService.CanonicalUrl(x.DiaChiWebsite ?? "")));
        if (validSourceCount == 0 || !CrawlScheduleRules.Valid(schedule.IntervalMinutes, schedule.PostsPerSource, schedule.LookbackDays))
        {
            schedule.Enabled = false;
            schedule.Status = "CONFIG_ERROR";
            schedule.LastMessage = "Cần ít nhất 1 nguồn web công khai đang bật và cấu hình lịch hợp lệ.";
            await db.SaveChangesAsync(ct);
            return;
        }

        schedule.Status = "RUNNING";
        schedule.LastStartedUtc = DateTime.UtcNow;
        schedule.LastMessage = "Đang thu thập dữ liệu từ nguồn web công khai.";
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await crawler.RunAllActiveAsync("SCHEDULED", ct: ct);
            schedule.ActiveRunId = null;
            schedule.Status = string.IsNullOrWhiteSpace(result.Status) ? "IDLE" : result.Status;
            schedule.NextRunUtc = DateTime.UtcNow.AddMinutes(schedule.IntervalMinutes);
            schedule.LastMessage = string.IsNullOrWhiteSpace(result.StopReason)
                ? $"Hoàn tất: phát hiện {result.DiscoveredCount}, thêm {result.InsertedCount}, cập nhật {result.UpdatedCount}, trùng {result.DuplicateCount}, lỗi {result.ErrorCount}."
                : result.StopReason;
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            schedule.ActiveRunId = null;
            schedule.Status = "FAILED";
            schedule.NextRunUtc = DateTime.UtcNow.AddMinutes(schedule.IntervalMinutes);
            schedule.LastMessage = "Phiên thu thập tự động gặp lỗi: " + ex.Message;
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning(ex, "Phiên thu thập tự động gặp lỗi.");
        }
    }

    private static async Task RecoverStaleStatesAsync(NhaTotDbContext db, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var staleThreshold = now.AddMinutes(-15);

        var staleRuns = await db.CrawlRuns
            .Where(r => r.Status == "RUNNING" && r.StartedAtUtc < staleThreshold)
            .ToListAsync(ct);
        foreach (var run in staleRuns)
        {
            run.Status = "FAILED";
            run.CompletedAtUtc = now;
            run.StopReason = "Khôi phục sau khi ứng dụng khởi động lại.";
        }

        var schedule = await db.LichCaoDuLieus.SingleOrDefaultAsync(x => x.Id == 1, ct);
        if (schedule != null && (schedule.Status == "RUNNING" || schedule.Status == "STARTING")
            && (!schedule.LastStartedUtc.HasValue || schedule.LastStartedUtc.Value < staleThreshold))
        {
            schedule.Status = "IDLE";
            schedule.ActiveRunId = null;
        }

        if (staleRuns.Count > 0 || schedule != null)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
