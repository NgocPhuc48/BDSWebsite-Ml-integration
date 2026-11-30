using CrawlNotifyE2EChecks.Fixtures;

namespace CrawlNotifyE2EChecks.Drivers;

public sealed record TestCaseResult(
    string TestId,
    int Tier,
    string Feature,
    string Title,
    bool Passed,
    long ElapsedMs,
    string? SourceUrl,
    string? TargetUrl,
    string? RunId,
    string? MatchId,
    string? MessageId,
    string Details);

public sealed class TestEvidence
{
    public string? SourceUrl { get; set; }
    public string? TargetUrl { get; set; }
    public string? RunId { get; set; }
    public string? MatchId { get; set; }
    public string? MessageId { get; set; }
    public string Details { get; set; } = string.Empty;
}

public sealed class E2ETestContext : IAsyncDisposable
{
    public required string BaseUrl { get; init; }
    public required string ConnectionString { get; init; }
    public required string WorkspaceRoot { get; init; }
    public required LocalRealEstateFeedServer FeedServer { get; init; }
    public required LocalSmtpTestSink SmtpSink { get; init; }
    public required NhaTotAppDriver App { get; init; }
    public required SqlTestHarness Sql { get; init; }
    public string RunTag { get; } = $"E2E_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";

    public static async Task<E2ETestContext> CreateAsync(
        string baseUrl,
        string connectionString,
        string workspaceRoot,
        int smtpPort = 0,
        CancellationToken ct = default)
    {
        if (smtpPort is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(smtpPort), smtpPort, "SMTP port must be between 0 and 65535.");
        }

        var feedServer = await LocalRealEstateFeedServer.StartAsync(ct);
        var smtpSink = LocalSmtpTestSink.Start(smtpPort);
        var app = new NhaTotAppDriver(baseUrl);
        var sql = new SqlTestHarness(connectionString);

        return new E2ETestContext
        {
            BaseUrl = baseUrl.TrimEnd('/'),
            ConnectionString = connectionString,
            WorkspaceRoot = workspaceRoot,
            FeedServer = feedServer,
            SmtpSink = smtpSink,
            App = app,
            Sql = sql
        };
    }

    public async ValueTask DisposeAsync()
    {
        App.Dispose();
        await FeedServer.DisposeAsync();
        await SmtpSink.DisposeAsync();
    }
}
