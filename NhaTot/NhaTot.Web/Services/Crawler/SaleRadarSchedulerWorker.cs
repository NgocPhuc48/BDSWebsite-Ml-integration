using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Crawler;

public sealed class SaleRadarSchedulerWorker(
    IServiceScopeFactory scopes,
    ILogger<SaleRadarSchedulerWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    await ProcessDueChannelsAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "SaleRadarSchedulerWorker iteration failed.");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Clean shutdown
        }
    }

    private async Task ProcessDueChannelsAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var radar = scope.ServiceProvider.GetRequiredService<ISaleRadarService>();

        var now = DateTime.UtcNow;
        var dueIds = await db.SaleWatchChannels
            .AsNoTracking()
            .Where(c => c.IsActive
                && c.IntervalMinutes > 0
                && (c.NextScanAtUtc == null || c.NextScanAtUtc <= now))
            .OrderBy(c => c.NextScanAtUtc ?? DateTime.MinValue)
            .Select(c => c.Id)
            .Take(2)
            .ToListAsync(ct);

        foreach (var id in dueIds)
        {
            if (ct.IsCancellationRequested) break;
            await radar.ScanChannelAsync(id, "SCHEDULED", ct);
        }
    }
}
