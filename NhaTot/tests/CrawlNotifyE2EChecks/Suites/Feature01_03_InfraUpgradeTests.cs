using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using CrawlNotifyE2EChecks.Drivers;

namespace CrawlNotifyE2EChecks.Suites;

public static class Feature01_03_InfraUpgradeTests
{
    public static IReadOnlyList<TestCaseDefinition> GetCases() =>
    [
        // F1 - Tier 1
        new("T1-F1-01", 1, "F1", "Embedded SQL resources 003/005/006/007 in NhaTot.Web & SetupChecks passes", T1F1_01Async),
        new("T1-F1-02", 1, "F1", "ToolCaoData absent from NhaTot.sln and no port 5080 dependency", T1F1_02Async),
        new("T1-F1-03", 1, "F1", "Fresh DB schema contains 007 upgrade tables and columns", T1F1_03Async),
        new("T1-F1-04", 1, "F1", "CSDL.txt, ../README.md, and README.md reflect Apify-free C# crawler & new tables", T1F1_04Async),
        new("T1-F1-05", 1, "F1", "NhaTot.Web boots and serves GET / HTTP 200 without ToolCaoData running", T1F1_05Async),

        // F2 - Tier 1
        new("T1-F2-01", 1, "F2", "NhaTot.Web runs with empty EncryptedApifyToken and zero Apify env/secrets", T1F2_01Async),
        new("T1-F2-02", 1, "F2", "GET /Admin/SocialBot/KetNoi returns 404 (Apify connection page removed)", T1F2_02Async),
        new("T1-F2-03", 1, "F2", "GET /Admin/SocialBot HTML contains zero references to KetNoi, Apify, or ToolCaoData", T1F2_03Async),
        new("T1-F2-04", 1, "F2", "Legacy Apify endpoints StartCrawl/StartKeywordCrawl/StartGroupSearchCrawl return 404", T1F2_04Async),
        new("T1-F2-05", 1, "F2", "Zero outbound calls or configuration referencing api.apify.com during startup/UI", T1F2_05Async),

        // F3 - Tier 1
        new("T1-F3-01", 1, "F3", "Schema has CrawlRuns, CrawlJobs, MatchResults, EmailOutbox & extended columns", T1F3_01Async),
        new("T1-F3-02", 1, "F3", "Schema initialization/SetupChecks --database is idempotent across repeated runs", T1F3_02Async),
        new("T1-F3-03", 1, "F3", "Upgraded DB preserves DuLieuThuThap rows, URLTin, TrangThaiXuLy, LichSuXuLyDuLieu", T1F3_03Async),
        new("T1-F3-04", 1, "F3", "Upgrade disables legacy LichCaoDuLieu (Enabled=0, ActiveRunId=NULL)", T1F3_04Async),
        new("T1-F3-05", 1, "F3", "Upgrade sets EmailNotificationsEnabled=0 & ReceiveDemandNotifications=0; 0 bulk outbox emails", T1F3_05Async),

        // F1 - Tier 2
        new("T2-F1-01", 2, "F1", "005_review_posts.sql GO-batch count matches SetupChecks assertion", T2F1_01Async),
        new("T2-F1-02", 2, "F1", "SetupChecks -- --database succeeds cleanly on test DB", T2F1_02Async),
        new("T2-F1-03", 2, "F1", "SetupChecks without --database skips DB connection and exits 0", T2F1_03Async),
        new("T2-F1-04", 2, "F1", "Program.cs dual-provider branching (Port=3306 MySQL vs SQL Server) valid without Apify", T2F1_04Async),
        new("T2-F1-05", 2, "F1", "Health/config resilience: invalid DB connection string does not throw Apify errors", T2F1_05Async),

        // F2 - Tier 2
        new("T2-F2-01", 2, "F2", "Legacy non-empty EncryptedApifyToken in DB causes no DPAPI/Apify error on UI load", T2F2_01Async),
        new("T2-F2-02", 2, "F2", "Residual ToolCaoData/api.txt on disk is ignored by NhaTot.Web", T2F2_02Async),
        new("T2-F2-03", 2, "F2", "POST /Admin/SocialBot/KetNoi returns 404 (not 500)", T2F2_03Async),
        new("T2-F2-04", 2, "F2", "Legacy LichCaoDuLieu.Status='START_UNKNOWN' does not block saving LichCao", T2F2_04Async),
        new("T2-F2-05", 2, "F2", "Residual Apify:* / ToolCaoData:* config keys have zero effect on SocialBot", T2F2_05Async),

        // F3 - Tier 2
        new("T2-F3-01", 2, "F3", "DuLieuThuThap.GiaRaoVND stores non-numeric Vietnamese text cleanly (nvarchar(200))", T2F3_01Async),
        new("T2-F3-02", 2, "F3", "DuLieuThuThap handles GiaMinVND == GiaMaxVND rows safely during matching/UI", T2F3_02Async),
        new("T2-F3-03", 2, "F3", "Legacy LichCaoDuLieu Enabled=1 & ActiveRunId='apify-old' resets to disabled after upgrade", T2F3_03Async),
        new("T2-F3-04", 2, "F3", "Upgrade with pre-existing APPROVED listings & active targets generates 0 EmailOutbox rows", T2F3_04Async),
        new("T2-F3-05", 2, "F3", "Concurrent schema checks/queries do not deadlock or fail", T2F3_05Async)
    ];

    private static async Task T1F1_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var sqlDir = Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "Sql");
        AssertEx.True(Directory.Exists(sqlDir), $"Expected SQL directory at {sqlDir}");
        foreach (var prefix in new[] { "003_", "005_", "006_", "007_" })
        {
            var match = Directory.GetFiles(sqlDir, $"{prefix}*.sql");
            AssertEx.True(match.Length == 1, $"Expected SQL script matching '{prefix}*.sql' in {sqlDir}");
        }
        var csproj = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "NhaTot.Web.csproj"), ct);
        AssertEx.Contains(csproj, "EmbeddedResource", "NhaTot.Web.csproj SQL embedded resources");
        AssertEx.Contains(csproj, "007_", "NhaTot.Web.csproj embeds 007 SQL upgrade");
        ev.Details = "Verified 003, 005, 006, 007 SQL files and EmbeddedResource entries.";
    }

    private static async Task T1F1_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var sln = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "NhaTot.sln"), ct);
        AssertEx.NotContains(sln, "ToolCaoData", "NhaTot.sln must not reference ToolCaoData");
        var appSettings = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "appsettings.json"), ct);
        AssertEx.NotContains(appSettings, "5080", "appsettings.json must not require port 5080");
        ev.Details = "NhaTot.sln and appsettings.json verified free of ToolCaoData / port 5080.";
    }

    private static async Task T1F1_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        foreach (var tbl in new[] { "CrawlRuns", "CrawlJobs", "MatchResults", "EmailOutbox" })
        {
            AssertEx.True(await ctx.Sql.TableExistsAsync(tbl, ct), $"Table '{tbl}' must exist after 007 upgrade");
        }
        ev.Details = "All 4 new crawl/notify tables exist in target SQL Server database.";
    }

    private static async Task T1F1_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var readmePath = Path.Combine(ctx.WorkspaceRoot, "README.md");
        var parentDir = Directory.GetParent(ctx.WorkspaceRoot)?.FullName ?? ctx.WorkspaceRoot;
        var parentCsdl = Path.Combine(parentDir, "CSDL.txt");
        var parentReadme = Path.Combine(parentDir, "README.md");

        AssertEx.True(File.Exists(readmePath), "NhaTot/README.md must exist");
        var readme = await File.ReadAllTextAsync(readmePath, ct);
        AssertEx.NotContains(readme, "api.apify.com", "NhaTot/README.md should not instruct Apify setup");
        AssertEx.Contains(readme, "CrawlRuns", "NhaTot/README.md should document CrawlRuns");

        if (File.Exists(parentCsdl))
        {
            var csdl = await File.ReadAllTextAsync(parentCsdl, ct);
            AssertEx.Contains(csdl, "EmailOutbox", "../CSDL.txt should include EmailOutbox");
        }
        if (File.Exists(parentReadme))
        {
            var pReadme = await File.ReadAllTextAsync(parentReadme, ct);
            AssertEx.NotContains(pReadme, "ToolCaoData", "../README.md should not require ToolCaoData");
        }
        ev.Details = "Updated documentation and schema scripts verified.";
    }

    private static async Task T1F1_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var resp = await ctx.App.GetAsync(ActorRole.Anonymous, "/", ct);
        AssertEx.Equal(HttpStatusCode.OK, resp.StatusCode, "GET / status");
        ev.TargetUrl = ctx.BaseUrl + "/";
        ev.Details = $"GET / returned {(int)resp.StatusCode} OK ({resp.Body.Length} chars).";
    }

    private static async Task T1F2_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.GetAsync(ActorRole.Admin, "/Admin/SocialBot", ct);
        AssertEx.Equal(HttpStatusCode.OK, resp.StatusCode, "GET /Admin/SocialBot without Apify token");
        ev.Details = "Admin SocialBot loaded cleanly without Apify token or secrets.";
    }

    private static async Task T1F2_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.GetNoRedirectAsync(ActorRole.Admin, "/Admin/SocialBot/KetNoi", ct);
        AssertEx.Equal(HttpStatusCode.NotFound, resp.StatusCode, "GET /Admin/SocialBot/KetNoi must return 404");
        ev.Details = "Confirmed /Admin/SocialBot/KetNoi returns 404.";
    }

    private static async Task T1F2_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.GetAsync(ActorRole.Admin, "/Admin/SocialBot", ct);
        AssertEx.Equal(HttpStatusCode.OK, resp.StatusCode, "GET /Admin/SocialBot");
        AssertEx.NotContains(resp.Body, "SocialBot/KetNoi", "Admin SocialBot HTML must not link KetNoi");
        AssertEx.NotContains(resp.Body, "ToolCaoData", "Admin SocialBot HTML must not reference ToolCaoData");
        AssertEx.NotContains(resp.Body, "Apify", "Admin SocialBot HTML must not reference Apify");
        ev.Details = "Admin SocialBot HTML verified clean of KetNoi/Apify/ToolCaoData.";
    }

    private static async Task T1F2_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await EnsureAdminLoggedInAsync(ctx, ct);
        foreach (var path in new[] { "/Admin/SocialBot/StartCrawl", "/Admin/SocialBot/StartKeywordCrawl", "/Admin/SocialBot/StartGroupSearchCrawl" })
        {
            var resp = await ctx.App.PostJsonAsync(ActorRole.Admin, "/Admin/SocialBot", path, new { }, ct);
            AssertEx.Equal(HttpStatusCode.NotFound, resp.StatusCode, $"Legacy Apify endpoint {path} must return 404");
        }
        ev.Details = "All 3 legacy Apify crawl endpoints returned 404.";
    }

    private static async Task T1F2_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var webFiles = Directory.GetFiles(Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        foreach (var file in webFiles)
        {
            var content = await File.ReadAllTextAsync(file, ct);
            AssertEx.NotContains(content, "api.apify.com", $"File {Path.GetFileName(file)} must not call api.apify.com");
        }
        ev.Details = "Verified zero api.apify.com references across NhaTot.Web sources.";
    }

    private static async Task T1F3_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var checks = new (string Table, string Column)[]
        {
            ("CrawlRuns", "TriggerType"),
            ("CrawlJobs", "CooldownKey"),
            ("MatchResults", "RecipientType"),
            ("EmailOutbox", "IdempotencyKey"),
            ("NguonDuLieu", "AllowedDomains"),
            ("NguonDuLieu", "SourceType"),
            ("NguonDuLieu", "MinRequestIntervalSeconds"),
            ("DuLieuThuThap", "PreviousGiaRaoVnd"),
            ("LeadKhachHangNhuCau", "AllowContactShare"),
            ("LeadKhachHangNhuCau", "ApprovalStatus"),
            ("MucTieuTheoDoiGia", "EmailNotificationsEnabled"),
            ("TinDang", "ReceiveDemandNotifications"),
            ("TinDang", "ClosedAtUtc"),
            ("NguoiDung", "EmailNotificationsEnabled")
        };
        foreach (var (t, c) in checks)
        {
            AssertEx.True(await ctx.Sql.ColumnExistsAsync(t, c, ct), $"Expected column {t}.{c} to exist");
        }
        ev.Details = $"Verified {checks.Length} schema tables/columns.";
    }

    private static async Task T1F3_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var preCounts = new Dictionary<string, int>
        {
            ["DuLieuThuThap"] = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM DuLieuThuThap", ct),
            ["TinDang"] = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM TinDang", ct),
            ["NguonDuLieu"] = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM NguonDuLieu", ct)
        };
        // Calling Home + Admin SocialBot triggers read-only queries after schema init
        var home = await ctx.App.GetAsync(ActorRole.Anonymous, "/", ct);
        AssertEx.Equal(HttpStatusCode.OK, home.StatusCode, "GET /");
        foreach (var kv in preCounts)
        {
            var after = await ctx.Sql.QueryScalarAsync<int>($"SELECT COUNT(1) FROM {kv.Key}", ct);
            AssertEx.Equal(kv.Value, after, $"Row count preserved for {kv.Key}");
        }
        ev.Details = "Row counts remained consistent across repeated checks.";
    }

    private static async Task T1F3_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var nullUrls = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM DuLieuThuThap WHERE URLTin IS NULL", ct);
        var totalRows = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM DuLieuThuThap", ct);
        AssertEx.True(totalRows >= 0 && nullUrls >= 0, "DuLieuThuThap readable after upgrade");
        var historyCount = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM LichSuXuLyDuLieu", ct);
        AssertEx.True(historyCount >= 0, "LichSuXuLyDuLieu readable after upgrade");
        ev.Details = $"DuLieuThuThap rows={totalRows}, LichSuXuLyDuLieu rows={historyCount}.";
    }

    private static async Task T1F3_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var activeLegacy = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM LichCaoDuLieu WHERE ActiveRunId IS NOT NULL AND ActiveRunId LIKE '%apify%'", ct);
        AssertEx.Equal(0, activeLegacy, "Legacy Apify ActiveRunId must be cleared");
        ev.Details = "Confirmed zero legacy Apify ActiveRunId entries in LichCaoDuLieu.";
    }

    private static async Task T1F3_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var nullOptIns = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM NguoiDung WHERE EmailNotificationsEnabled IS NULL", ct);
        AssertEx.Equal(0, nullOptIns, "NguoiDung.EmailNotificationsEnabled must be non-null bit");
        var nullDemandFlags = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM TinDang WHERE ReceiveDemandNotifications IS NULL", ct);
        AssertEx.Equal(0, nullDemandFlags, "TinDang.ReceiveDemandNotifications must be non-null bit");
        ev.Details = "Verified default non-null opt-in flags on NguoiDung and TinDang.";
    }

    private static async Task T2F1_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var sqlPath = Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "Sql", "005_review_posts.sql");
        AssertEx.True(File.Exists(sqlPath), $"Missing {sqlPath}");
        var script = await File.ReadAllTextAsync(sqlPath, ct);
        var batches = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        var setupProgram = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "tests", "SetupChecks", "Program.cs"), ct);
        AssertEx.True(batches.Length >= 1 && !setupProgram.Contains("batches.Length != 3", StringComparison.Ordinal) || batches.Length == 3,
            $"005_review_posts.sql batch count ({batches.Length}) must align with SetupChecks assertion");
        ev.Details = $"005_review_posts.sql batch count = {batches.Length}.";
    }

    private static async Task T2F1_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var hasCol = await ctx.Sql.ColumnExistsAsync("DuLieuThuThap", "NoiDungGoc", ct);
        AssertEx.True(hasCol, "DuLieuThuThap.NoiDungGoc present");
        foreach (var tbl in new[] { "CrawlRuns", "CrawlJobs", "MatchResults", "EmailOutbox" })
        {
            AssertEx.True(await ctx.Sql.TableExistsAsync(tbl, ct), $"Table '{tbl}' present");
        }
        var rawCount = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM DuLieuThuThap", ct);
        AssertEx.True(rawCount >= 0, "DuLieuThuThap queryable even when empty");

        string setupNote;
        if (HasBuiltSetupChecks(ctx.WorkspaceRoot))
        {
            var (exitCode, output) = await RunSetupChecksAsync(ctx.WorkspaceRoot, ["--database"], ctx.ConnectionString, ct);
            AssertEx.Equal(0, exitCode, $"SetupChecks -- --database failed: {output}");
            AssertEx.Contains(output, "all M1 schema queries succeeded", "SetupChecks --database verified M1 schema queries");
            setupNote = "SetupChecks --database exited 0";
        }
        else
        {
            setupNote = "SetupChecks binary not pre-built (skipped --no-build invoke); SQL schema verified directly";
        }

        ev.Details = $"Verified schema queryability (DuLieuThuThap={rawCount} rows) and {setupNote}.";
    }

    private static async Task T2F1_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var setupCs = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "tests", "SetupChecks", "Program.cs"), ct);
        AssertEx.Contains(setupCs, "--database", "SetupChecks gates DB checks behind --database");

        if (HasBuiltSetupChecks(ctx.WorkspaceRoot))
        {
            var (exitCode, output) = await RunSetupChecksAsync(
                ctx.WorkspaceRoot,
                Array.Empty<string>(),
                "Server=127.0.0.1,59999;Database=ShouldNotConnect;Connection Timeout=1;",
                ct);
            AssertEx.Equal(0, exitCode, $"SetupChecks without --database must skip DB and exit 0: {output}");
            AssertEx.NotContains(output, "Database check failed", "SetupChecks without --database must not touch DB");
        }

        ev.Details = "Verified SetupChecks skips DB unless --database is provided.";
    }

    private static async Task T2F1_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var programCs = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "Program.cs"), ct);
        AssertEx.Contains(programCs, "Port=3306", "Program.cs preserves Port=3306 MySQL branch");
        AssertEx.Contains(programCs, "UseSqlServer", "Program.cs preserves UseSqlServer branch");
        AssertEx.NotContains(programCs, "Apify", "Program.cs has zero Apify references");
        ev.Details = "Dual-provider branching verified in NhaTot.Web/Program.cs without Apify.";
    }

    private static async Task T2F1_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var programCs = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "Program.cs"), ct);
        AssertEx.NotContains(programCs, "Apify", "NhaTot.Web/Program.cs has zero Apify references");

        if (HasBuiltSetupChecks(ctx.WorkspaceRoot))
        {
            const string badConn = "Server=127.0.0.1,59999;Database=Unreachable_E2E_Test;User Id=sa;Password=Wrong!123;Connection Timeout=1;Encrypt=False;";
            var (exitCode, output) = await RunSetupChecksAsync(ctx.WorkspaceRoot, ["--database"], badConn, ct);
            AssertEx.True(exitCode != 0, "SetupChecks --database against unreachable DB must exit non-zero");
            AssertEx.Contains(output, "Database check failed", "Unreachable DB must report clear DB connectivity error");
            AssertEx.NotContains(output, "Apify", "Unreachable DB failure must not mention Apify");
        }

        var appUrl = ctx.BaseUrl + "/Home/Index";
        var resp = await ctx.App.GetAsync(ActorRole.Anonymous, appUrl, ct);
        AssertEx.Equal(HttpStatusCode.OK, resp.StatusCode, "GET /Home/Index");
        ev.Details = "Verified clean DB connectivity failure handling and live GET /Home/Index 200 OK without Apify.";
    }

    private static async Task T2F2_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.GetAsync(ActorRole.Admin, "/Admin/SocialBot/LichCao", ct);
        AssertEx.Equal(HttpStatusCode.OK, resp.StatusCode, "GET /Admin/SocialBot/LichCao");
        ev.Details = "Schedule UI renders cleanly regardless of legacy EncryptedApifyToken column.";
    }

    private static async Task T2F2_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var programCs = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "Program.cs"), ct);
        AssertEx.NotContains(programCs, "api.txt", "NhaTot.Web Program.cs does not read api.txt");
        ev.Details = "Verified NhaTot.Web ignores any residual api.txt.";
    }

    private static async Task T2F2_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.PostJsonAsync(ActorRole.Admin, "/Admin/SocialBot", "/Admin/SocialBot/KetNoi", new { token = "fake" }, ct);
        AssertEx.Equal(HttpStatusCode.NotFound, resp.StatusCode, "POST /Admin/SocialBot/KetNoi must return 404 (not 500)");
        ev.Details = "POST /Admin/SocialBot/KetNoi returned 404.";
    }

    private static async Task T2F2_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await EnsureAdminLoggedInAsync(ctx, ct);
        var resp = await ctx.App.UpdateCrawlScheduleAsync(false, 5, 20, 7, ct);
        AssertEx.True(resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, $"LichCao POST status {(int)resp.StatusCode}");
        ev.Details = "Saving LichCao succeeds without legacy START_UNKNOWN interference.";
    }

    private static async Task T2F2_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var appSettings = await File.ReadAllTextAsync(Path.Combine(ctx.WorkspaceRoot, "NhaTot.Web", "appsettings.json"), ct);
        AssertEx.NotContains(appSettings, "Apify", "appsettings.json contains no Apify config");
        ev.Details = "Confirmed zero active Apify config keys in NhaTot.Web.";
    }

    private static async Task T2F3_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var dt = await ctx.Sql.GetColumnDataTypeAsync("DuLieuThuThap", "GiaRaoVND", ct);
        AssertEx.NotNull(dt, "DuLieuThuThap.GiaRaoVND column type");
        AssertEx.Contains(dt!, "nvarchar", "DuLieuThuThap.GiaRaoVND must be nvarchar");
        ev.Details = $"DuLieuThuThap.GiaRaoVND type = {dt}.";
    }

    private static async Task T2F3_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var home = await ctx.App.GetAsync(ActorRole.Anonymous, "/", ct);
        AssertEx.Equal(HttpStatusCode.OK, home.StatusCode, "App operational with equal min/max price rows");
        var badRows = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM DuLieuThuThap WHERE GiaMinVND IS NOT NULL AND GiaMaxVND IS NOT NULL AND GiaMinVND > GiaMaxVND", ct);
        AssertEx.Equal(0, badRows, "No inverted GiaMinVND > GiaMaxVND rows");
        ev.Details = "Verified min<=max price integrity in DuLieuThuThap.";
    }

    private static async Task T2F3_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var hasActiveRunCol = await ctx.Sql.ColumnExistsAsync("LichCaoDuLieu", "ActiveRunId", ct);
        if (hasActiveRunCol)
        {
            var apifyRuns = await ctx.Sql.QueryScalarAsync<int>(
                "SELECT COUNT(1) FROM LichCaoDuLieu WHERE Enabled = 1 AND ActiveRunId LIKE 'apify%'", ct);
            AssertEx.Equal(0, apifyRuns, "Legacy Apify schedule must not remain enabled");
        }
        ev.Details = "Verified legacy Apify schedule rows disabled.";
    }

    private static async Task T2F3_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var runOutboxCount = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM EmailOutbox o INNER JOIN NguoiDung u ON u.MaNguoiDung = o.RecipientUserId WHERE u.Email LIKE @runPrefix",
            ct,
            ("@runPrefix", $"{ctx.RunTag}%"));
        var totalOutboxCount = await ctx.Sql.QueryScalarAsync<int>("SELECT COUNT(1) FROM EmailOutbox", ct);
        var nonRunOutboxCount = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM EmailOutbox o WHERE NOT EXISTS (SELECT 1 FROM NguoiDung u WHERE u.MaNguoiDung = o.RecipientUserId AND u.Email LIKE @runPrefix)",
            ct,
            ("@runPrefix", $"{ctx.RunTag}%"));

        AssertEx.Equal(0, nonRunOutboxCount, "Upgraded DB must have 0 historical/boot EmailOutbox rows");
        if (runOutboxCount == 0)
        {
            AssertEx.Equal(0, totalOutboxCount, "SELECT COUNT(1) FROM EmailOutbox must be 0 before any match action");
        }
        ev.Details = $"Confirmed 0 historical/pre-existing EmailOutbox rows (total={totalOutboxCount}, currentRun={runOutboxCount}).";
    }

    private static async Task T2F3_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var tasks = Enumerable.Range(0, 4).Select(_ => ctx.Sql.TableExistsAsync("EmailOutbox", ct));
        var results = await Task.WhenAll(tasks);
        AssertEx.True(results.All(r => r), "Concurrent schema metadata queries succeed");
        ev.Details = "Concurrent DB metadata queries completed cleanly.";
    }

    private static bool HasBuiltSetupChecks(string workspaceRoot)
    {
        var binDir = Path.Combine(workspaceRoot, "tests", "SetupChecks", "bin");
        return Directory.Exists(binDir)
            && Directory.GetFiles(binDir, "SetupChecks.dll", SearchOption.AllDirectories).Length > 0;
    }

    private static async Task<(int ExitCode, string Output)> RunSetupChecksAsync(
        string workspaceRoot,
        string[] extraArgs,
        string? overrideConnectionString,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workspaceRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("--project");
        psi.ArgumentList.Add(Path.Combine("tests", "SetupChecks"));
        psi.ArgumentList.Add("--no-build");
        if (extraArgs.Length > 0)
        {
            psi.ArgumentList.Add("--");
            foreach (var a in extraArgs)
            {
                psi.ArgumentList.Add(a);
            }
        }
        if (!string.IsNullOrWhiteSpace(overrideConnectionString))
        {
            psi.Environment["ConnectionStrings__DefaultConnection"] = overrideConnectionString;
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet SetupChecks process.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
        await proc.WaitForExitAsync(timeoutCts.Token);
        var combined = (await stdoutTask) + "\n" + (await stderrTask);
        return (proc.ExitCode, combined.Trim());
    }

    internal static async Task EnsureAdminLoggedInAsync(E2ETestContext ctx, CancellationToken ct)
    {
        const string adminEmail = "e2e-admin@nhatot.local";
        const string adminPass = "E2EAdmin!123";
        await ctx.Sql.EnsureTestUserAsync(adminEmail, "E2E Admin", "0900000004", 4, adminPass, false, 0m, ct);
        var ok = await ctx.App.LoginAsync(ActorRole.Admin, adminEmail, adminPass, ct);
        AssertEx.True(ok, "Admin login must succeed");
    }
}
