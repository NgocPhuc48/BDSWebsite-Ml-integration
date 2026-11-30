using Microsoft.Extensions.Options;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Email;

public sealed class EmailDeliveryWorker(
    IServiceScopeFactory scopes,
    IOptions<SmtpOptions> settings,
    ILogger<EmailDeliveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var pollSeconds = Math.Max(1, settings.Value.WorkerPollSeconds);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(pollSeconds));

        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider
                        .GetRequiredService<IEmailOutboxService>()
                        .DispatchPendingAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Email queue dispatch iteration failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Clean shutdown
        }
    }
}
