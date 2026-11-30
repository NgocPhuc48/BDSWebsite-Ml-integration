using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CrawlNotifyE2EChecks.Drivers;
using CrawlNotifyE2EChecks.Suites;

var options = CliOptions.Parse(args);

if (options.Help)
{
    CliOptions.PrintUsage();
    return 0;
}

var allCases = TestCatalog.GetAllCases();
TestCatalog.ValidateInvariants(allCases);

if (options.ListOnly)
{
    foreach (var tc in allCases)
    {
        Console.WriteLine($"{tc.Id,-10} | Tier {tc.Tier} | {tc.Feature,-14} | {tc.Title}");
    }
    Console.WriteLine($"Total: {allCases.Count} test cases.");
    return 0;
}

if (options.SelfTest)
{
    return await SelfTestRunner.RunAsync();
}

if (string.IsNullOrWhiteSpace(options.BaseUrl) || string.IsNullOrWhiteSpace(options.ConnectionString))
{
    Console.Error.WriteLine("ERROR: --base-url and --connection-string are required when running --tier.");
    CliOptions.PrintUsage();
    return 2;
}

var selectedTiers = options.Tier?.ToLowerInvariant() switch
{
    null or "all" => new HashSet<int> { 1, 2, 3, 4 },
    "1" => new HashSet<int> { 1 },
    "2" => new HashSet<int> { 2 },
    "3" => new HashSet<int> { 3 },
    "4" => new HashSet<int> { 4 },
    _ => throw new ArgumentException($"Invalid --tier value '{options.Tier}'. Use 1|2|3|4|all.")
};

var toRun = allCases.Where(c => selectedTiers.Contains(c.Tier)).ToList();
var workspaceRoot = ResolveWorkspaceRoot();

Console.WriteLine($"Running {toRun.Count} E2E cases against {options.BaseUrl} (DB: {new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(options.ConnectionString).InitialCatalog}, SMTP port: {options.SmtpPort})...");

await using var ctx = await E2ETestContext.CreateAsync(options.BaseUrl, options.ConnectionString, workspaceRoot, options.SmtpPort);
var results = new List<TestCaseResult>(toRun.Count);

foreach (var tc in toRun)
{
    var ev = new TestEvidence();
    var sw = Stopwatch.StartNew();
    bool passed;
    try
    {
        await tc.ExecuteAsync(ctx, ev, CancellationToken.None);
        passed = true;
    }
    catch (Exception ex)
    {
        passed = false;
        ev.Details = string.IsNullOrWhiteSpace(ev.Details) ? ex.Message : $"{ev.Details} | ERROR: {ex.Message}";
    }
    sw.Stop();

    var result = new TestCaseResult(
        tc.Id,
        tc.Tier,
        tc.Feature,
        tc.Title,
        passed,
        sw.ElapsedMilliseconds,
        ev.SourceUrl,
        ev.TargetUrl,
        ev.RunId,
        ev.MatchId,
        ev.MessageId,
        ev.Details);
    results.Add(result);

    Console.WriteLine(
        $"[{(passed ? "PASS" : "FAIL")}] {result.TestId} | T{result.Tier} | {result.Feature} | {result.ElapsedMs}ms | " +
        $"source={result.SourceUrl ?? "-"} | target={result.TargetUrl ?? "-"} | run={result.RunId ?? "-"} | " +
        $"match={result.MatchId ?? "-"} | msg={result.MessageId ?? "-"} | {result.Details}");
}

if (!string.IsNullOrWhiteSpace(options.ReportJsonPath))
{
    var dir = Path.GetDirectoryName(Path.GetFullPath(options.ReportJsonPath));
    if (!string.IsNullOrEmpty(dir))
    {
        Directory.CreateDirectory(dir);
    }
    var json = JsonSerializer.Serialize(new
    {
        generatedAtUtc = DateTime.UtcNow,
        baseUrl = options.BaseUrl,
        total = results.Count,
        passed = results.Count(r => r.Passed),
        failed = results.Count(r => !r.Passed),
        results
    }, new JsonSerializerOptions { WriteIndented = true });
    await File.WriteAllTextAsync(options.ReportJsonPath, json);
    Console.WriteLine($"JSON report written to {options.ReportJsonPath}");
}

var passCount = results.Count(r => r.Passed);
Console.WriteLine($"Summary: {passCount}/{results.Count} passed.");
return passCount == results.Count ? 0 : 1;

static string ResolveWorkspaceRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "NhaTot.sln")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}

internal sealed record CliOptions(
    bool SelfTest,
    bool ListOnly,
    bool Help,
    string? Tier,
    string? BaseUrl,
    string? ConnectionString,
    string? ReportJsonPath,
    int SmtpPort = 0)
{
    public static CliOptions Parse(string[] args)
    {
        bool selfTest = false;
        bool listOnly = false;
        bool help = false;
        string? tier = null;
        string? baseUrl = null;
        string? conn = null;
        string? report = null;
        int smtpPort = 0;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--self-test":
                    selfTest = true;
                    break;
                case "--list":
                    listOnly = true;
                    break;
                case "-h":
                case "--help":
                    help = true;
                    break;
                case "--tier" when i + 1 < args.Length:
                    tier = args[++i];
                    break;
                case "--base-url" when i + 1 < args.Length:
                    baseUrl = args[++i];
                    break;
                case "--connection-string" when i + 1 < args.Length:
                    conn = args[++i];
                    break;
                case "--report-json" when i + 1 < args.Length:
                    report = args[++i];
                    break;
                case "--smtp-port":
                    if (i + 1 >= args.Length)
                    {
                        throw new ArgumentException("Missing value for --smtp-port. Expected an integer in 0..65535.");
                    }
                    var rawPort = args[++i];
                    if (!int.TryParse(rawPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out smtpPort)
                        || smtpPort is < 0 or > 65535)
                    {
                        throw new ArgumentException($"Invalid --smtp-port value '{rawPort}'. Expected an integer in 0..65535.");
                    }
                    break;
            }
        }
        return new CliOptions(selfTest, listOnly, help, tier, baseUrl, conn, report, smtpPort);
    }

    public static void PrintUsage()
    {
        Console.WriteLine("""
            Usage: dotnet run --project tests/CrawlNotifyE2EChecks -- [options]
              --self-test                     Run offline fixture, CSRF, and 117-case catalog verification
              --list                          List all 117 registered E2E test cases
              --tier <1|2|3|4|all>            Select test tier(s) to execute
              --base-url <url>                Target NhaTot.Web base URL (e.g. http://127.0.0.1:5055)
              --connection-string <cs>        Isolated SQL Server test DB connection string
              --smtp-port <port>              LocalSmtpTestSink TCP port (0 = ephemeral, range 0..65535)
              --report-json <path>            Write structured JSON test report
            """);
    }
}
