using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.ServiceRegistration;

var assembly = typeof(SocialBotSchemaInitializer).Assembly;
foreach (var version in new[] { "003", "005", "006", "007" })
{
    using var stream = assembly.GetManifestResourceStream("SocialBot.Sql." + version) ?? throw new Exception("Missing SQL resource " + version);
    using var reader = new StreamReader(stream);
    var script = reader.ReadToEnd();
    if (string.IsNullOrWhiteSpace(script)) throw new Exception("Empty SQL resource " + version);
    var batches = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
        .Where(b => !string.IsNullOrWhiteSpace(b))
        .ToArray();
    if (version == "003" && batches.Length != 8) throw new Exception($"SQL 003 batch count mismatch: {batches.Length}");
    if (version == "005" && batches.Length != 5) throw new Exception($"SQL 005 batch count mismatch: {batches.Length}");
    if (version == "006" && batches.Length != 2) throw new Exception($"SQL 006 batch count mismatch: {batches.Length}");
    if (version == "007")
    {
        if (batches.Length < 10) throw new Exception($"SQL 007 batch count unexpectedly small: {batches.Length}");
        foreach (var requiredTable in new[] { "CrawlRuns", "CrawlJobs", "MatchResults", "EmailOutbox" })
        {
            if (!script.Contains(requiredTable, StringComparison.Ordinal))
                throw new Exception($"SQL 007 missing table {requiredTable}");
        }
        if (script.Contains("ADD EncryptedApifyToken", StringComparison.OrdinalIgnoreCase)
            || batches.Any(b => b.Contains("CREATE TABLE dbo.LichCaoDuLieu", StringComparison.OrdinalIgnoreCase)
                && b.Contains("EncryptedApifyToken", StringComparison.OrdinalIgnoreCase)))
            throw new Exception("SQL 007 must not add EncryptedApifyToken");
    }
}
Console.WriteLine("SQL resources (003/005/006/007) and GO batches verified.");

var keyDirectory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "NhaTot-SetupChecks-" + Guid.NewGuid().ToString("N")));
try
{
    var provider = DataProtectionProvider.Create(keyDirectory, b => b.SetApplicationName("NhaTot"));
    var encrypted = provider.CreateProtector("NhaTot.Config.v1").Protect("sample-secret-value");
    if (encrypted.Contains("sample-secret-value")) throw new Exception("Secret is not encrypted");
    var reopened = DataProtectionProvider.Create(keyDirectory, b => b.SetApplicationName("NhaTot"));
    var protector = reopened.CreateProtector("NhaTot.Config.v1");
    if (protector.Unprotect(encrypted) != "sample-secret-value") throw new Exception("Key persistence failed");
    try { protector.Unprotect(encrypted[..^5] + "XXXXX"); throw new Exception("Tampered payload accepted"); }
    catch (CryptographicException) { }
    Console.WriteLine("DataProtection encryption, key persistence and tamper rejection verified.");
}
finally
{
    var tempRoot = Path.GetFullPath(Path.GetTempPath());
    if (keyDirectory.FullName.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase)
        && keyDirectory.Name.StartsWith("NhaTot-SetupChecks-", StringComparison.Ordinal) && keyDirectory.Exists)
        keyDirectory.Delete(true);
}

// Verify DI module registration and zero-config boot compatibility (no Apify or SMTP config required).
{
    var emptyConfig = new ConfigurationBuilder().Build();
    var di = new ServiceCollection();
    di.AddLogging();
    di.AddSingleton<IConfiguration>(emptyConfig);
    di.AddDbContext<NhaTotDbContext>(o => o.UseSqlServer("Server=localhost;Database=NhaTot;Trusted_Connection=True;TrustServerCertificate=True;"));
    di.AddCrawlModule();
    di.AddMatchingModule();
    di.AddEmailModule(emptyConfig);
    using var sp = di.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    using var scope = sp.CreateScope();
    _ = scope.ServiceProvider.GetRequiredService<IPublicWebCrawlerService>();
    _ = scope.ServiceProvider.GetRequiredService<ICrawlJobQueueService>();
    _ = scope.ServiceProvider.GetRequiredService<CrawlImportService>();
    _ = scope.ServiceProvider.GetRequiredService<CrawlExtractionService>();
    _ = scope.ServiceProvider.GetRequiredService<CrawlSuggestionService>();
    _ = scope.ServiceProvider.GetRequiredService<IMatchingNotificationService>();
    _ = scope.ServiceProvider.GetRequiredService<IEmailOutboxService>();
    _ = scope.ServiceProvider.GetRequiredService<ISmtpEmailTransport>();
    var hostedServices = sp.GetServices<Microsoft.Extensions.Hosting.IHostedService>().ToList();
    if (hostedServices.Count < 2) throw new Exception($"Expected CrawlScheduleWorker and EmailDeliveryWorker hosted services, found {hostedServices.Count}.");
    var smtpOptions = scope.ServiceProvider.GetRequiredService<IOptions<SmtpOptions>>().Value;
    if (smtpOptions.IsConfigured) throw new Exception("Empty config unexpectedly marked SMTP as configured.");
    Console.WriteLine("Module DI wiring (Crawl, Matching, Email) verified with zero Apify/SMTP config.");
}

if (args.Contains("--database") || args.Contains("--train"))
{
    var webRoot = Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web");
    var config = new ConfigurationBuilder().SetBasePath(webRoot).AddJsonFile("appsettings.json")
        .AddJsonFile("appsettings.Development.json", optional: true).AddEnvironmentVariables().Build();
    var services = new ServiceCollection();
    var connectionString = config.GetConnectionString("DefaultConnection")!;
    services.AddDbContext<NhaTotDbContext>(options =>
    {
        if (connectionString.Contains("Port=3306", StringComparison.OrdinalIgnoreCase))
            options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 46)));
        else
            options.UseSqlServer(connectionString);
    });
    services.AddSingleton<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(new TrainingEnvironment(webRoot));
    services.AddScoped<ValuationTrainingService>();
    services.AddScoped<IAiDinhGiaService, AiDinhGiaService>();
    using var provider = services.BuildServiceProvider();
    try
    {
        await SocialBotSchemaInitializer.InitializeAsync(provider);
        await SocialBotSchemaInitializer.InitializeAsync(provider);
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();

        var schedule = await db.LichCaoDuLieus.AsNoTracking().SingleAsync(x => x.Id == 1);
        if (schedule.CooldownMinutes <= 0) throw new Exception("LichCaoDuLieu.CooldownMinutes invalid.");

        _ = await db.DuLieuThuThaps.AsNoTracking().Select(x => new
        {
            x.NoiDungGoc,
            x.DuLieuGocJson,
            x.MaLoaiBdsDaDuyet,
            x.MaPhuongXaDaDuyet,
            x.LoaiGiaoDichDaDuyet,
            x.LoaiNoiDungDaDuyet,
            x.LastPriceChangeAtUtc,
            x.PreviousGiaRaoVnd,
            x.CrawlRunId,
            x.CanonicalUrlHash
        }).Take(1).ToListAsync();

        _ = await db.NguonDuLieus.AsNoTracking().Select(x => new
        {
            x.AllowedDomains,
            x.SourceType,
            x.ParserConfigJson,
            x.MinRequestIntervalSeconds,
            x.LastCrawledAtUtc,
            x.LastError
        }).Take(1).ToListAsync();

        _ = await db.LeadKhachHangNhuCaus.AsNoTracking().Select(x => new
        {
            x.MaLoaiBds,
            x.MaTinh,
            x.MaQuanHuyen,
            x.NganSachMinVnd,
            x.NganSachMaxVnd,
            x.DienTichMin,
            x.DienTichMax,
            x.AllowContactShare,
            x.ApprovalStatus,
            x.CreatedByUserId
        }).Take(1).ToListAsync();

        _ = await db.MucTieuTheoDoiGias.AsNoTracking().Select(x => new { x.EmailNotificationsEnabled }).Take(1).ToListAsync();
        _ = await db.TinDangs.AsNoTracking().Select(x => new { x.ReceiveDemandNotifications, x.ClosedAtUtc }).Take(1).ToListAsync();
        _ = await db.NguoiDungs.AsNoTracking().Select(x => new { x.EmailNotificationsEnabled }).Take(1).ToListAsync();
        _ = await db.GoiDichVuNguoiDungs.AsNoTracking().Take(1).ToListAsync();
        _ = await db.CrawlRuns.AsNoTracking().Take(1).ToListAsync();
        _ = await db.CrawlJobs.AsNoTracking().Take(1).ToListAsync();
        _ = await db.MatchResults.AsNoTracking().Take(1).ToListAsync();
        _ = await db.EmailOutboxes.AsNoTracking().Take(1).ToListAsync();

        Console.WriteLine("Database initialization twice and all M1 schema queries succeeded. No crawl started; schedule setting preserved.");
        if (args.Contains("--train"))
        {
            var training = scope.ServiceProvider.GetRequiredService<ValuationTrainingService>();
            try { Console.WriteLine(await training.TrainAsync()); }
            catch (InvalidOperationException ex) { Console.WriteLine("Training not activated: " + ex.Message); }
            var samples = await training.DataAsync();
            if (samples.Length > 0)
            {
                var sample = samples[0];
                var prediction = (NhaTot.Web.Models.KetQuaDinhGiaViewModel)await scope.ServiceProvider.GetRequiredService<IAiDinhGiaService>()
                    .DinhGiaBatDongSanAsync(new NhaTot.Web.Models.DinhGiaInputModel { MaLoaiBds = sample.Type, MaPhuongXa = sample.Ward, DienTich = (decimal)sample.Area });
                Console.WriteLine($"Live valuation response: success={prediction.Success}; {prediction.Message}");
            }
        }
    }
    catch (Microsoft.Data.SqlClient.SqlException ex)
    { Console.WriteLine($"Database check failed (SQL error {ex.Number}). Connection details omitted."); Environment.ExitCode = 1; }
    catch (InvalidOperationException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql)
    { Console.WriteLine($"Database check failed (SQL error {sql.Number}). Connection details omitted."); Environment.ExitCode = 1; }
}

sealed class TrainingEnvironment(string root) : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "NhaTot.Web";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = root;
    public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot");
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
}
