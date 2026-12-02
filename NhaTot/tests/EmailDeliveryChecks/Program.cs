using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NhaTot.Domain.Entities;
using NhaTot.Web.Areas.Admin.Controllers;
using NhaTot.Web.Areas.Admin.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.Email;
using NhaTot.Web.Services.ServiceRegistration;

await RunAsync(args);

static async Task RunAsync(string[] args)
{
    Console.WriteLine("=== EmailDeliveryChecks (M4) ===");

    VerifySmtpOptionsAndDi();
    await VerifySmtpTransportAgainstTcpSinkAsync();
    await VerifyAdminControllerAndViewAsync();

    if (args.Contains("--database", StringComparer.OrdinalIgnoreCase))
    {
        var connStr = ResolveConnectionString(args);
        EnsureIsolatedTestDatabase(connStr);
        await VerifyDatabaseOutboxPipelineAsync(connStr);
    }

    Console.WriteLine("ALL EmailDeliveryChecks PASSED.");
}

static void VerifySmtpOptionsAndDi()
{
    // 1. Empty config must NOT mark SMTP as configured (SetupChecks invariant).
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<NhaTotDbContext>(o => o.UseSqlServer("Server=localhost;Database=NhaTot_Dummy;Trusted_Connection=True;TrustServerCertificate=True;"));
        sc.AddEmailModule(emptyConfig);
        using var sp = sc.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var opts = sp.GetRequiredService<IOptions<SmtpOptions>>().Value;
        Assert(!opts.IsConfigured, "Empty config must produce IsConfigured == false.");
    }

    // 2. Minimal TEST_READY loopback launch config: Smtp__Host=127.0.0.1 Smtp__Port=2525
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Smtp:Host"] = "127.0.0.1",
            ["Smtp:Port"] = "2525"
        }).Build();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<NhaTotDbContext>(o => o.UseSqlServer("Server=localhost;Database=NhaTot_Dummy;Trusted_Connection=True;TrustServerCertificate=True;"));
        sc.AddEmailModule(cfg);
        using var sp = sc.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var opts = sp.GetRequiredService<IOptions<SmtpOptions>>().Value;
        Assert(opts.IsConfigured, "Loopback Host+Port must mark IsConfigured == true.");
        Assert(opts.FromAddress == "noreply@nhatot.local", $"Expected loopback FromAddress fallback, got '{opts.FromAddress}'.");
        Assert(!opts.UseTls && !opts.UseStartTls, "Loopback non-465 without explicit TLS flags must use plain TCP.");
    }

    // 3. Loopback with explicit UseTls=false (omitting UseStartTls) must also disable StartTls cleanly
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Smtp:Host"] = "localhost",
            ["Smtp:Port"] = "2525",
            ["Smtp:UseTls"] = "false"
        }).Build();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<NhaTotDbContext>(o => o.UseSqlServer("Server=localhost;Database=NhaTot_Dummy;Trusted_Connection=True;TrustServerCertificate=True;"));
        sc.AddEmailModule(cfg);
        using var sp = sc.BuildServiceProvider();
        var opts = sp.GetRequiredService<IOptions<SmtpOptions>>().Value;
        Assert(opts.IsConfigured && !opts.UseTls && !opts.UseStartTls, "Loopback with UseTls=false must also disable StartTls.");
    }

    // 4. Smtp:From & Smtp:FromEmail alias resolution + non-loopback TLS preservation
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Smtp:Host"] = "smtp.example.com",
            ["Smtp:Port"] = "587",
            ["Smtp:From"] = "Nhà Tốt <alerts@example.com>"
        }).Build();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<NhaTotDbContext>(o => o.UseSqlServer("Server=localhost;Database=NhaTot_Dummy;Trusted_Connection=True;TrustServerCertificate=True;"));
        sc.AddEmailModule(cfg);
        using var sp = sc.BuildServiceProvider();
        var opts = sp.GetRequiredService<IOptions<SmtpOptions>>().Value;
        Assert(opts.IsConfigured, "Non-loopback Host+Port+From must be configured.");
        Assert(opts.FromAddress == "alerts@example.com", $"Expected parsed FromAddress 'alerts@example.com', got '{opts.FromAddress}'.");
        Assert(opts.UseTls && opts.UseStartTls, "Non-loopback host must NEVER silently downgrade TLS.");
    }

    Console.WriteLine("[PASS] VerifySmtpOptionsAndDi");
}

static async Task VerifySmtpTransportAgainstTcpSinkAsync()
{
    await using var sink = MiniSmtpSink.Start();
    var transport = new SmtpEmailTransport();
    var opts = new SmtpOptions
    {
        Host = sink.Host,
        Port = sink.Port,
        UseTls = false,
        UseStartTls = false,
        FromAddress = "noreply@nhatot.local",
        FromName = "Nhà Tốt BĐS",
        Username = "smtp_test_user",
        Password = "Sup3rS3cr3tSmtpPass!",
        TimeoutSeconds = 5,
        MaxAttempts = 5
    };

    // 1. Happy path 250 OK + UTF-8 Vietnamese Subject + AUTH PLAIN + dot-stuffing
    var vnSubject = "🔔 Tin mới phù hợp: Bán căn hộ cao cấp phường Hưng Bình, TP Vinh, Nghệ An - 115m2 - 4.35 tỷ";
    var messageId = EmailOutboxService.ComputeDeterministicMessageId(42, "buyer:1:2:TinDang:42:email", opts.FromAddress);
    var messageId2 = EmailOutboxService.ComputeDeterministicMessageId(42, "buyer:1:2:TinDang:42:email", opts.FromAddress);
    Assert(messageId == messageId2, "Deterministic Message-ID must match across calls.");
    Assert(messageId.StartsWith("<nt-42-") && messageId.EndsWith("@nhatot.local>"), $"Unexpected Message-ID format: {messageId}");

    var okRes = await transport.SendAsync(
        new EmailMessagePayload("buyer@nhatot.local", "Nguyễn Văn A", vnSubject, "<p>Giá 4.35 tỷ</p>", messageId),
        opts);
    Assert(okRes.Outcome == SmtpSendOutcome.Sent, $"Expected Sent, got {okRes.Outcome}: {okRes.ErrorMessage}");
    Assert(sink.Captured.Count == 1, "Expected 1 captured email.");
    Assert(sink.Captured[0].MessageId == messageId, "Captured Message-ID mismatch.");
    Assert(sink.Captured[0].Subject == vnSubject, $"UTF-8 RFC 2047 subject mismatch: '{sink.Captured[0].Subject}'");
    Assert(sink.Captured[0].HtmlBody.Contains("Giá 4.35 tỷ", StringComparison.Ordinal), "Captured HTML body mismatch.");

    // 2. 421 & 450 -> TransientFailure
    sink.EnqueueFault(MiniFault.Transient421);
    var r421 = await transport.SendAsync(new("buyer@nhatot.local", null, "Test 421", "<p>421</p>", "<id421@nhatot.local>"), opts);
    Assert(r421.Outcome == SmtpSendOutcome.TransientFailure, $"Expected TransientFailure on 421, got {r421.Outcome}");

    sink.EnqueueFault(MiniFault.Transient450);
    var r450 = await transport.SendAsync(new("buyer@nhatot.local", null, "Test 450", "<p>450</p>", "<id450@nhatot.local>"), opts);
    Assert(r450.Outcome == SmtpSendOutcome.TransientFailure, $"Expected TransientFailure on 450, got {r450.Outcome}");

    // 3. 550 -> PermanentFailure
    sink.EnqueueFault(MiniFault.Permanent550);
    var r550 = await transport.SendAsync(new("buyer@nhatot.local", null, "Test 550", "<p>550</p>", "<id550@nhatot.local>"), opts);
    Assert(r550.Outcome == SmtpSendOutcome.PermanentFailure, $"Expected PermanentFailure on 550, got {r550.Outcome}");

    // 4. Pre-DATA . disconnect -> TransientFailure (NOT AmbiguousDisconnect)
    sink.EnqueueFault(MiniFault.DropBeforeDataTerminator);
    var rPreDrop = await transport.SendAsync(new("buyer@nhatot.local", null, "Test PreDrop", "<p>drop</p>", "<idpre@nhatot.local>"), opts);
    Assert(rPreDrop.Outcome == SmtpSendOutcome.TransientFailure, $"Pre-DATA drop must be TransientFailure, got {rPreDrop.Outcome}");

    // 5. Post-DATA . disconnect before 250 OK -> AmbiguousDisconnect
    sink.EnqueueFault(MiniFault.DropAfterDataBeforeAck);
    var rPostDrop = await transport.SendAsync(new("buyer@nhatot.local", null, "Test PostDrop", "<p>drop</p>", "<idpost@nhatot.local>"), opts);
    Assert(rPostDrop.Outcome == SmtpSendOutcome.AmbiguousDisconnect, $"Post-DATA drop must be AmbiguousDisconnect, got {rPostDrop.Outcome}");
    Assert(sink.RawDataReceivedWithoutAck, "Sink must observe raw DATA before drop.");

    // 6. Header injection rejection
    var rInj = await transport.SendAsync(new("buyer@nhatot.local", null, "Hello\r\nBcc: evil@attacker.local", "<p>x</p>", "<inj@nhatot.local>"), opts);
    Assert(rInj.Outcome == SmtpSendOutcome.PermanentFailure, "CR/LF header injection must be rejected as PermanentFailure.");

    // 7. Strict STARTTLS on non-loopback host without STARTTLS capability
    var strictOpts = new SmtpOptions
    {
        Host = sink.Host,
        Port = sink.Port,
        UseTls = true,
        UseStartTls = true,
        FromAddress = "noreply@nhatot.local",
        TimeoutSeconds = 5
    };
    var rStrict = await transport.SendAsync(new("buyer@nhatot.local", null, "Test Strict TLS", "<p>x</p>", "<tls@nhatot.local>"), strictOpts);
    Assert(rStrict.Outcome == SmtpSendOutcome.PermanentFailure, $"Required STARTTLS missing must fail cleanly, got {rStrict.Outcome}");

    // 8. Secret masking check on auth error
    sink.EnqueueFault(MiniFault.Auth535WithSecretEcho);
    var rAuthFail = await transport.SendAsync(new("buyer@nhatot.local", null, "Auth fail", "<p>x</p>", "<auth@nhatot.local>"), opts);
    Assert(rAuthFail.Outcome == SmtpSendOutcome.PermanentFailure, "535 auth error must be PermanentFailure.");
    Assert(rAuthFail.ErrorMessage != null
        && !rAuthFail.ErrorMessage.Contains(opts.Password, StringComparison.Ordinal)
        && !rAuthFail.ErrorMessage.Contains(opts.Username, StringComparison.Ordinal),
        "Auth failure error message leaked SMTP credentials!");

    // 9. AUTH LOGIN fallback when server advertises LOGIN only
    sink.AuthLoginOnly = true;
    var rLogin = await transport.SendAsync(new("buyer@nhatot.local", null, "Auth login", "<p>login</p>", "<login@nhatot.local>"), opts);
    Assert(rLogin.Outcome == SmtpSendOutcome.Sent, $"Expected Sent via AUTH LOGIN, got {rLogin.Outcome}: {rLogin.ErrorMessage}");
    sink.AuthLoginOnly = false;

    Console.WriteLine("[PASS] VerifySmtpTransportAgainstTcpSinkAsync");
}

static async Task VerifyAdminControllerAndViewAsync()
{
    var ctrlType = typeof(EmailDeliveryController);
    var areaAttr = ctrlType.GetCustomAttribute<AreaAttribute>();
    var authAttr = ctrlType.GetCustomAttribute<AuthorizeAttribute>();
    Assert(areaAttr?.RouteValue == "Admin", "EmailDeliveryController missing [Area(\"Admin\")].");
    Assert(authAttr?.Roles == "Admin", "EmailDeliveryController missing [Authorize(Roles = \"Admin\")].");

    foreach (var postAction in new[] { nameof(EmailDeliveryController.Reconcile), nameof(EmailDeliveryController.Acknowledge), nameof(EmailDeliveryController.DispatchNow) })
    {
        var method = ctrlType.GetMethod(postAction) ?? throw new Exception($"Missing action {postAction}");
        Assert(method.GetCustomAttribute<HttpPostAttribute>() != null, $"{postAction} missing [HttpPost].");
        Assert(method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() != null, $"{postAction} missing [ValidateAntiForgeryToken].");
    }

    var webRoot = Path.Combine(Directory.GetCurrentDirectory(), "NhaTot.Web");
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        ApplicationName = typeof(EmailDeliveryController).Assembly.GetName().Name,
        ContentRootPath = webRoot
    });
    builder.Services.AddControllersWithViews().AddApplicationPart(typeof(EmailDeliveryController).Assembly);
    builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
    foreach (var reg in builder.Services.Where(x => x.ServiceType == typeof(IHostedService)
        && x.ImplementationType?.Name == "DataProtectionHostedService").ToArray())
    {
        builder.Services.Remove(reg);
    }
    builder.Logging.ClearProviders();

    await using var app = builder.Build();
    app.MapControllerRoute("areas", "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");
    app.Urls.Add("http://127.0.0.1:0");
    await app.StartAsync();

    using var scope = app.Services.CreateScope();
    var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
    http.Request.Scheme = "https";
    http.Request.Host = new HostString("localhost");
    http.Request.RouteValues = new RouteValueDictionary(new { area = "Admin", controller = "EmailDelivery", action = "Index" });
    http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(), "view-check"));

    var route = new RouteData();
    route.Values["area"] = "Admin";
    route.Values["controller"] = "EmailDelivery";
    route.Values["action"] = "Index";

    var descriptor = new ControllerActionDescriptor
    {
        ControllerName = "EmailDelivery",
        ActionName = "Index",
        RouteValues = new Dictionary<string, string?> { ["area"] = "Admin", ["controller"] = "EmailDelivery", ["action"] = "Index" }
    };
    var actionCtx = new ActionContext(http, route, descriptor);
    var engine = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>();
    var found = engine.GetView(null, "/Areas/Admin/Views/EmailDelivery/Index.cshtml", true);
    Assert(found.Success, "EmailDelivery Index.cshtml view not found.");

    var now = DateTime.UtcNow;
    var secretPass = "Sup3rS3cr3tSmtpPass!";
    var vm = new AdminEmailDeliveryViewModel
    {
        SmtpConfigured = true,
        SmtpHostMasked = "127.0.0.1",
        SmtpPort = 2525,
        SmtpTlsMode = "Plain TCP (Loopback)",
        SmtpFromAddress = "noreply@nhatot.local",
        SmtpAuthEnabled = true,
        TotalCount = 6,
        PendingCount = 1,
        ProcessingCount = 1,
        SentCount = 1,
        FailedCount = 1,
        NeedsReconciliationCount = 1,
        CancelledCount = 1,
        WithinSlaCount = 1,
        Items =
        [
            new AdminEmailDeliveryItemDto
            {
                Id = 1, MatchResultId = 10, RecipientType = "BUYER", RecipientUserId = 100,
                RecipientEmail = "buyer@nhatot.local", Subject = "Tin mới phù hợp", MessageId = "<nt-10-abc@nhatot.local>",
                Status = "SENT", AttemptCount = 1, MaxAttempts = 5,
                SourceReceivedAtUtc = now.AddMinutes(-2), ApprovedAtUtc = now.AddMinutes(-1),
                CreatedAtUtc = now.AddSeconds(-40), SmtpAcceptedAtUtc = now.AddSeconds(-10), SentAtUtc = now.AddSeconds(-10)
            },
            new AdminEmailDeliveryItemDto
            {
                Id = 2, MatchResultId = 11, RecipientType = "SELLER", RecipientUserId = 101,
                RecipientEmail = "seller@nhatot.local", Subject = "Nhu cầu mua mới", MessageId = "<nt-11-def@nhatot.local>",
                Status = "NEEDS_RECONCILIATION", AttemptCount = 1, MaxAttempts = 5,
                LastErrorMasked = "Connection lost after DATA terminator before SMTP 250 OK.",
                CreatedAtUtc = now.AddMinutes(-1)
            },
            new AdminEmailDeliveryItemDto { Id = 3, MatchResultId = 12, RecipientType = "BUYER", RecipientUserId = 102, RecipientEmail = "b3@nhatot.local", Subject = "Pending row", MessageId = "<nt-12@nhatot.local>", Status = "PENDING", AttemptCount = 0, MaxAttempts = 5, CreatedAtUtc = now },
            new AdminEmailDeliveryItemDto { Id = 4, MatchResultId = 13, RecipientType = "BUYER", RecipientUserId = 103, RecipientEmail = "b4@nhatot.local", Subject = "Processing row", MessageId = "<nt-13@nhatot.local>", Status = "PROCESSING", AttemptCount = 1, MaxAttempts = 5, LockedBy = "host:1", CreatedAtUtc = now },
            new AdminEmailDeliveryItemDto { Id = 5, MatchResultId = 14, RecipientType = "BUYER", RecipientUserId = 104, RecipientEmail = "b5@nhatot.local", Subject = "Failed row", MessageId = "<nt-14@nhatot.local>", Status = "FAILED", AttemptCount = 1, MaxAttempts = 5, LastErrorMasked = "SMTP 550 User unknown", CreatedAtUtc = now },
            new AdminEmailDeliveryItemDto { Id = 6, MatchResultId = 15, RecipientType = "BUYER", RecipientUserId = 105, RecipientEmail = "b6@nhatot.local", Subject = "Cancelled row", MessageId = "<nt-15@nhatot.local>", Status = "CANCELLED", AttemptCount = 0, MaxAttempts = 5, LastErrorMasked = "Cancelled at pre-send check", CreatedAtUtc = now }
        ]
    };

    var viewData = new ViewDataDictionary<AdminEmailDeliveryViewModel>(
        scope.ServiceProvider.GetRequiredService<IModelMetadataProvider>(),
        new ModelStateDictionary())
    {
        Model = vm
    };

    var view = found.View ?? throw new Exception("EmailDelivery Index.cshtml View instance is null.");
    using var writer = new StringWriter();
    await view.RenderAsync(new ViewContext(
        actionCtx,
        view,
        viewData,
        new TempDataDictionary(http, scope.ServiceProvider.GetRequiredService<ITempDataProvider>()),
        writer,
        new HtmlHelperOptions()));
    var html = writer.ToString();

    Assert(!html.Contains("asp-action=", StringComparison.Ordinal), "Razor view left unrendered asp-action attributes.");
    Assert(html.Contains("href=\"/Admin/EmailDelivery\"", StringComparison.Ordinal), "Sidebar link /Admin/EmailDelivery missing from layout.");
    Assert(html.Contains("name=\"__RequestVerificationToken\"", StringComparison.Ordinal), "Antiforgery token missing from EmailDelivery view.");
    Assert(html.Contains("/Admin/EmailDelivery/Reconcile/2", StringComparison.Ordinal), "Reconcile form action missing.");
    Assert(html.Contains("<nt-10-abc@nhatot.local>", StringComparison.Ordinal) || html.Contains("&lt;nt-10-abc@nhatot.local&gt;", StringComparison.Ordinal), "Message-ID missing.");
    Assert(html.Contains("NEEDS_RECONCILIATION", StringComparison.Ordinal), "NEEDS_RECONCILIATION status missing.");
    Assert(html.Contains("10 phút", StringComparison.Ordinal), "SLA <= 10 phút indicator missing.");
    Assert(!html.Contains(secretPass, StringComparison.Ordinal), "Secret password leaked in rendered view.");

    Console.WriteLine("[PASS] VerifyAdminControllerAndViewAsync");
}

static async Task VerifyDatabaseOutboxPipelineAsync(string connectionString)
{
    await using var sink = MiniSmtpSink.Start();

    var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:DefaultConnection"] = connectionString,
        ["Smtp:Host"] = sink.Host,
        ["Smtp:Port"] = sink.Port.ToString(CultureInfo.InvariantCulture),
        ["Smtp:BaseRetryDelaySeconds"] = "1",
        ["Smtp:WorkerPollSeconds"] = "1",
        ["Smtp:LockTimeoutSeconds"] = "60"
    }).Build();

    var services = new ServiceCollection();
    services.AddLogging();
    services.AddSingleton<IConfiguration>(cfg);
    services.AddDbContext<NhaTotDbContext>(o => o.UseSqlServer(connectionString));
    services.AddEmailModule(cfg);

    using var sp = services.BuildServiceProvider();
    await SocialBotSchemaInitializer.InitializeAsync(sp);

    long buyerId;
    long lockedBuyerId;
    long sellerId;
    long activeTargetId;
    long cancelledTargetId;
    long activeListingId;
    long closedListingId;
    long approvedLeadId;

    using (var seedScope = sp.CreateScope())
    {
        var db = seedScope.ServiceProvider.GetRequiredService<NhaTotDbContext>();

        var tinh = await db.TinhThanhs.FirstAsync();
        var quan = await db.QuanHuyens.FirstAsync(q => q.MaTinh == tinh.MaTinh);
        var phuong = await db.PhuongXas.FirstAsync(p => p.MaQuanHuyen == quan.MaQuanHuyen);
        var loaiBds = await db.LoaiBds.FirstAsync();

        var buyer = new NguoiDung
        {
            HoTen = "M4 Buyer Active",
            Email = $"m4_buyer_{Guid.NewGuid():N}@nhatot.local",
            SoDienThoai = "0911000111",
            HashMatKhau = "hash",
            VaiTro = 1,
            TrangThai = "ACTIVE",
            EmailNotificationsEnabled = true,
            NgayTao = DateTime.UtcNow
        };
        var lockedBuyer = new NguoiDung
        {
            HoTen = "M4 Buyer Locked",
            Email = $"m4_locked_{Guid.NewGuid():N}@nhatot.local",
            SoDienThoai = "0911000222",
            HashMatKhau = "hash",
            VaiTro = 1,
            TrangThai = "LOCKED",
            EmailNotificationsEnabled = true,
            NgayTao = DateTime.UtcNow
        };
        var seller = new NguoiDung
        {
            HoTen = "M4 Seller Active",
            Email = $"m4_seller_{Guid.NewGuid():N}@nhatot.local",
            SoDienThoai = "0911000333",
            HashMatKhau = "hash",
            VaiTro = 2,
            TrangThai = "ACTIVE",
            EmailNotificationsEnabled = true,
            NgayTao = DateTime.UtcNow
        };

        db.NguoiDungs.AddRange(buyer, lockedBuyer, seller);
        await db.SaveChangesAsync();

        buyerId = buyer.MaNguoiDung;
        lockedBuyerId = lockedBuyer.MaNguoiDung;
        sellerId = seller.MaNguoiDung;

        var bds1 = new BatDongSan { MaLoaiBds = loaiBds.MaLoaiBds, MaPhuongXa = phuong.MaPhuongXa, DiaChiMoTa = "Hung Dung", DienTichDat = 100, NgayTao = DateTime.UtcNow };
        var bds2 = new BatDongSan { MaLoaiBds = loaiBds.MaLoaiBds, MaPhuongXa = phuong.MaPhuongXa, DiaChiMoTa = "Hung Binh", DienTichDat = 100, NgayTao = DateTime.UtcNow };
        db.BatDongSans.AddRange(bds1, bds2);
        await db.SaveChangesAsync();

        var activeListing = new TinDang
        {
            MaBds = bds1.MaBds, MaNguoiDang = sellerId, LoaiGiaoDich = "BAN", TieuDe = "M4 Active Listing",
            GiaRaoVnd = 2_000_000_000m, TrangThai = "APPROVED", ReceiveDemandNotifications = true,
            NgayDang = DateTime.UtcNow, NgayDuyet = DateTime.UtcNow
        };
        var closedListing = new TinDang
        {
            MaBds = bds2.MaBds, MaNguoiDang = sellerId, LoaiGiaoDich = "BAN", TieuDe = "M4 Closed Listing",
            GiaRaoVnd = 2_000_000_000m, TrangThai = "APPROVED", ReceiveDemandNotifications = true,
            ClosedAtUtc = DateTime.UtcNow, NgayDang = DateTime.UtcNow, NgayDuyet = DateTime.UtcNow
        };
        db.TinDangs.AddRange(activeListing, closedListing);

        var activeTarget = new MucTieuTheoDoiGia
        {
            MaNguoiDung = buyerId, MaTinh = tinh.MaTinh, MaQuanHuyen = quan.MaQuanHuyen, MaPhuongXa = phuong.MaPhuongXa,
            MaLoaiBds = loaiBds.MaLoaiBds, LoaiGiaoDich = "BAN", GiaMongMuonVnd = 2_200_000_000m,
            TrangThai = "DANG_THEO_DOI", EmailNotificationsEnabled = true, NgayTao = DateTime.Now, NgayHetHan = DateTime.Now.AddDays(30)
        };
        var cancelledTarget = new MucTieuTheoDoiGia
        {
            MaNguoiDung = buyerId, MaTinh = tinh.MaTinh, MaQuanHuyen = quan.MaQuanHuyen, MaPhuongXa = phuong.MaPhuongXa,
            MaLoaiBds = loaiBds.MaLoaiBds, LoaiGiaoDich = "BAN", GiaMongMuonVnd = 2_200_000_000m,
            TrangThai = "CLOSED", EmailNotificationsEnabled = true, NgayTao = DateTime.Now, NgayHetHan = DateTime.Now.AddDays(30)
        };
        db.MucTieuTheoDoiGias.AddRange(activeTarget, cancelledTarget);

        var lead = new LeadKhachHangNhuCau
        {
            TenKhachHang = "Lead M4", SoDienThoai = "0912999888", NoiDungNhuCau = "Mua đất",
            MaLoaiBds = loaiBds.MaLoaiBds, MaTinh = tinh.MaTinh, MaQuanHuyen = quan.MaQuanHuyen, MaPhuongXa = phuong.MaPhuongXa,
            LoaiGiaoDich = "BAN", NganSachMinVnd = 1_500_000_000m, NganSachMaxVnd = 2_500_000_000m,
            AllowContactShare = true, ApprovalStatus = "APPROVED", NgayQuet = DateTime.UtcNow
        };
        db.LeadKhachHangNhuCaus.Add(lead);
        await db.SaveChangesAsync();

        activeListingId = activeListing.MaTin;
        closedListingId = closedListing.MaTin;
        activeTargetId = activeTarget.MaMucTieu;
        cancelledTargetId = cancelledTarget.MaMucTieu;
        approvedLeadId = lead.MaLead;
    }

    async Task<MatchResult> AddMatchAsync(string dedupeKey, string recipientType, long userId, long? targetId, long? listingId, long? leadId)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var m = new MatchResult
        {
            DedupeKey = dedupeKey,
            RecipientType = recipientType,
            RecipientUserId = userId,
            TargetId = targetId,
            ListingId = listingId,
            LeadId = leadId,
            SimilarityScore = 95,
            MatchedPriceVnd = 2_000_000_000m,
            MatchReasons = "Đúng địa bàn, Đạt ngân sách",
            TargetUrl = recipientType == "BUYER" ? $"/BayGia/ChiTiet/{targetId}" : $"/TinDang/NhuCau/{listingId}",
            SourceReceivedAtUtc = DateTime.UtcNow.AddSeconds(-30),
            ApprovedAtUtc = DateTime.UtcNow.AddSeconds(-15),
            CreatedAtUtc = DateTime.UtcNow
        };
        db.MatchResults.Add(m);
        await db.SaveChangesAsync();
        return m;
    }

    // 1. Idempotency + concurrent EnqueueMatchEmailAsync + concurrent DispatchPendingAsync claim
    var m1 = await AddMatchAsync($"m4:conc:{Guid.NewGuid():N}", "BUYER", buyerId, activeTargetId, activeListingId, null);
    using (var s1 = sp.CreateScope())
    using (var s2 = sp.CreateScope())
    {
        var db1 = s1.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var db2 = s2.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var buyerEmail = await db1.NguoiDungs.Where(u => u.MaNguoiDung == buyerId).Select(u => u.Email!).SingleAsync();
        var svc1 = s1.ServiceProvider.GetRequiredService<IEmailOutboxService>();
        var svc2 = s2.ServiceProvider.GetRequiredService<IEmailOutboxService>();

        var enqResults = await Task.WhenAll(
            svc1.EnqueueMatchEmailAsync(m1, buyerEmail, "Concurrent Enqueue", $"<a href=\"/BayGia/ChiTiet/{activeTargetId}\">Xem</a>"),
            svc2.EnqueueMatchEmailAsync(m1, buyerEmail, "Concurrent Enqueue", $"<a href=\"/BayGia/ChiTiet/{activeTargetId}\">Xem</a>"));
        Assert(enqResults.Count(r => r.CreatedNew) == 1, "IdempotencyKey must allow only 1 CreatedNew.");
        Assert(enqResults[0].OutboxId == enqResults[1].OutboxId, "Duplicate enqueue must return same OutboxId.");
        Assert(enqResults[0].MessageId == enqResults[1].MessageId, "Duplicate enqueue must share deterministic MessageId.");

        var dispResults = await Task.WhenAll(svc1.DispatchPendingAsync(), svc2.DispatchPendingAsync());
        Assert(dispResults.Sum() == 1, $"Concurrent DispatchPendingAsync must send exactly 1 email, got {dispResults.Sum()}.");
        Assert(sink.Captured.Count == 1, $"Expected 1 email at sink after concurrent dispatch, got {sink.Captured.Count}.");

        var outboxRow = await db1.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == enqResults[0].OutboxId);
        Assert(outboxRow.Status == "SENT", $"Expected SENT, got {outboxRow.Status}");
        Assert(outboxRow.LockedBy == null && outboxRow.LockedAtUtc == null, "Lock must be cleared after completion.");
        Assert(outboxRow.SmtpAcceptedAtUtc != null && outboxRow.SentAtUtc != null, "Timestamps must be populated.");
        Assert((outboxRow.SentAtUtc!.Value - m1.ApprovedAtUtc!.Value).TotalMinutes <= 10.0, "SLA <= 10 min violated.");
    }

    // 2. Stale-lock recovery -> NEEDS_RECONCILIATION
    {
        var mStale = await AddMatchAsync($"m4:stale:{Guid.NewGuid():N}", "BUYER", buyerId, activeTargetId, activeListingId, null);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var staleRow = new EmailOutbox
        {
            MatchResultId = mStale.Id,
            IdempotencyKey = mStale.DedupeKey + ":email",
            RecipientType = "BUYER",
            RecipientUserId = buyerId,
            RecipientEmail = "stale@nhatot.local",
            Subject = "Stale lock",
            BodyHtml = "<p>stale</p>",
            MessageId = "<stale@nhatot.local>",
            Status = "PROCESSING",
            LockedBy = "dead-worker:999",
            LockedAtUtc = DateTime.UtcNow.AddMinutes(-10),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-10)
        };
        db.EmailOutboxes.Add(staleRow);
        await db.SaveChangesAsync();

        var sentCount = await scope.ServiceProvider.GetRequiredService<IEmailOutboxService>().DispatchPendingAsync();
        Assert(sentCount == 0, "Stale PROCESSING row must not send.");
        var reloaded = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == staleRow.Id);
        Assert(reloaded.Status == "NEEDS_RECONCILIATION", $"Expected NEEDS_RECONCILIATION, got {reloaded.Status}");
        Assert(reloaded.LockedBy == null && reloaded.LockedAtUtc == null, "Stale lock fields must be cleared.");
    }

    // 3. Pre-send eligibility checks -> CANCELLED with AttemptCount == 0 and 0 SMTP sends
    {
        sink.Clear();
        var mLockedUser = await AddMatchAsync($"m4:locked:{Guid.NewGuid():N}", "BUYER", lockedBuyerId, activeTargetId, activeListingId, null);
        var mClosedTarget = await AddMatchAsync($"m4:ctarget:{Guid.NewGuid():N}", "BUYER", buyerId, cancelledTargetId, activeListingId, null);
        var mClosedListing = await AddMatchAsync($"m4:clist:{Guid.NewGuid():N}", "SELLER", sellerId, null, closedListingId, approvedLeadId);

        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<IEmailOutboxService>();
        var buyerEmail = await db.NguoiDungs.Where(u => u.MaNguoiDung == buyerId).Select(u => u.Email!).SingleAsync();
        var lockedEmail = await db.NguoiDungs.Where(u => u.MaNguoiDung == lockedBuyerId).Select(u => u.Email!).SingleAsync();
        var sellerEmail = await db.NguoiDungs.Where(u => u.MaNguoiDung == sellerId).Select(u => u.Email!).SingleAsync();

        var eLocked = await svc.EnqueueMatchEmailAsync(mLockedUser, lockedEmail, "Locked user", "<p>x</p>");
        var eClosedTarget = await svc.EnqueueMatchEmailAsync(mClosedTarget, buyerEmail, "Closed target", "<p>x</p>");
        var eClosedListing = await svc.EnqueueMatchEmailAsync(mClosedListing, sellerEmail, "Closed listing", "<p>x</p>");

        var sent = await svc.DispatchPendingAsync();
        Assert(sent == 0 && sink.Captured.Count == 0, "Ineligible rows must trigger 0 SMTP sends.");

        foreach (var outboxId in new[] { eLocked.OutboxId, eClosedTarget.OutboxId, eClosedListing.OutboxId })
        {
            var r = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == outboxId);
            Assert(r.Status == "CANCELLED", $"Expected CANCELLED for #{outboxId}, got {r.Status}");
            Assert(r.AttemptCount == 0, $"Cancelled outbox #{outboxId} must keep AttemptCount == 0, got {r.AttemptCount}");
        }
    }

    // 4. 421 x2 -> 250 OK (AttemptCount == 3)
    {
        sink.Clear();
        sink.EnqueueFault(MiniFault.Transient421);
        sink.EnqueueFault(MiniFault.Transient421);
        var mRetry = await AddMatchAsync($"m4:retry:{Guid.NewGuid():N}", "BUYER", buyerId, activeTargetId, activeListingId, null);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<IEmailOutboxService>();
        var buyerEmail = await db.NguoiDungs.Where(u => u.MaNguoiDung == buyerId).Select(u => u.Email!).SingleAsync();

        var enq = await svc.EnqueueMatchEmailAsync(mRetry, buyerEmail, "Retry 421x2", "<p>retry</p>");
        await svc.DispatchPendingAsync();
        var after1 = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == enq.OutboxId);
        Assert(after1.Status == "PENDING" && after1.AttemptCount == 1, $"After 1st 421 expected PENDING/1, got {after1.Status}/{after1.AttemptCount}");

        await Task.Delay(1200);
        await svc.DispatchPendingAsync();
        var after2 = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == enq.OutboxId);
        Assert(after2.Status == "PENDING" && after2.AttemptCount == 2, $"After 2nd 421 expected PENDING/2, got {after2.Status}/{after2.AttemptCount}");

        await Task.Delay(2200);
        var sent3 = await svc.DispatchPendingAsync();
        var after3 = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == enq.OutboxId);
        Assert(sent3 == 1 && after3.Status == "SENT" && after3.AttemptCount == 3, $"After 3rd attempt expected SENT/3, got {after3.Status}/{after3.AttemptCount}");
        Assert(sink.Captured.Count == 1, "Expected exactly 1 captured email after 421 retries.");
    }

    // 5. 550 -> immediate FAILED (AttemptCount == 1)
    {
        sink.Clear();
        sink.EnqueueFault(MiniFault.Permanent550);
        var mPerm = await AddMatchAsync($"m4:perm550:{Guid.NewGuid():N}", "BUYER", buyerId, activeTargetId, activeListingId, null);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<IEmailOutboxService>();
        var buyerEmail = await db.NguoiDungs.Where(u => u.MaNguoiDung == buyerId).Select(u => u.Email!).SingleAsync();

        var enq = await svc.EnqueueMatchEmailAsync(mPerm, buyerEmail, "Perm 550", "<p>550</p>");
        await svc.DispatchPendingAsync();
        var row = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == enq.OutboxId);
        Assert(row.Status == "FAILED" && row.AttemptCount == 1, $"Expected FAILED/1 on 550, got {row.Status}/{row.AttemptCount}");
    }

    // 6. DropAfterDataBeforeAck -> NEEDS_RECONCILIATION (0 resends) + Reconcile REQUEUE -> SENT
    {
        sink.Clear();
        sink.EnqueueFault(MiniFault.DropAfterDataBeforeAck);
        var mDrop = await AddMatchAsync($"m4:drop:{Guid.NewGuid():N}", "SELLER", sellerId, null, activeListingId, approvedLeadId);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<IEmailOutboxService>();
        var sellerEmail = await db.NguoiDungs.Where(u => u.MaNguoiDung == sellerId).Select(u => u.Email!).SingleAsync();

        var enq = await svc.EnqueueMatchEmailAsync(mDrop, sellerEmail, "Drop after DATA", $"<a href=\"/TinDang/NhuCau/{activeListingId}\">Nhu cầu</a>");
        await svc.DispatchPendingAsync();
        var row = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == enq.OutboxId);
        Assert(row.Status == "NEEDS_RECONCILIATION" && row.AttemptCount == 1, $"Expected NEEDS_RECONCILIATION/1, got {row.Status}/{row.AttemptCount}");
        Assert(sink.RawDataReceivedWithoutAck && sink.Captured.Count == 0, "DropAfterDataBeforeAck must not resend.");

        // Calling DispatchPendingAsync again must NOT touch NEEDS_RECONCILIATION
        var resend = await svc.DispatchPendingAsync();
        Assert(resend == 0 && sink.Captured.Count == 0, "NEEDS_RECONCILIATION must never auto-resend.");

        // Reconcile via EmailDeliveryController -> REQUEUE -> Dispatch -> SENT
        var ctrl = new EmailDeliveryController(db, scope.ServiceProvider.GetRequiredService<IOptions<SmtpOptions>>(), svc)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            TempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider())
        };
        await ctrl.Reconcile(enq.OutboxId, "REQUEUE", "Verified non-delivery with operator");
        var requeued = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == enq.OutboxId);
        Assert(requeued.Status == "PENDING", $"Expected PENDING after REQUEUE, got {requeued.Status}");

        var sentAfterRequeue = await svc.DispatchPendingAsync();
        Assert(sentAfterRequeue == 1 && sink.Captured.Count == 1, "Requeued row must deliver cleanly.");
    }

    // 7. EmailDeliveryWorker BackgroundService polls automatically and delivers PENDING -> SENT
    {
        sink.Clear();
        var mWorker = await AddMatchAsync($"m4:worker:{Guid.NewGuid():N}", "BUYER", buyerId, activeTargetId, activeListingId, null);
        long workerOutboxId;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
            var svc = scope.ServiceProvider.GetRequiredService<IEmailOutboxService>();
            var buyerEmail = await db.NguoiDungs.Where(u => u.MaNguoiDung == buyerId).Select(u => u.Email!).SingleAsync();
            var enq = await svc.EnqueueMatchEmailAsync(mWorker, buyerEmail, "Worker Poll Test", $"<a href=\"/BayGia/ChiTiet/{activeTargetId}\">Xem</a>");
            workerOutboxId = enq.OutboxId;
        }

        var hostedWorker = sp.GetServices<IHostedService>().OfType<EmailDeliveryWorker>().Single();
        await hostedWorker.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            EmailOutbox? delivered = null;
            while (DateTime.UtcNow < deadline)
            {
                using var checkScope = sp.CreateScope();
                var db = checkScope.ServiceProvider.GetRequiredService<NhaTotDbContext>();
                var row = await db.EmailOutboxes.AsNoTracking().SingleAsync(o => o.Id == workerOutboxId);
                if (row.Status == "SENT")
                {
                    delivered = row;
                    break;
                }
                await Task.Delay(250);
            }

            Assert(delivered != null, "EmailDeliveryWorker failed to deliver PENDING outbox row within 10s.");
            Assert(sink.Captured.Count == 1, $"Expected 1 email captured by sink from EmailDeliveryWorker, got {sink.Captured.Count}.");
        }
        finally
        {
            await hostedWorker.StopAsync(CancellationToken.None);
        }
    }

    Console.WriteLine("[PASS] VerifyDatabaseOutboxPipelineAsync");
}

static string ResolveConnectionString(string[] args)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], "--connection-string", StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    var env = Environment.GetEnvironmentVariable("NHATOT_TEST_CONNECTION_STRING");
    if (!string.IsNullOrWhiteSpace(env))
    {
        return env;
    }

    throw new InvalidOperationException("--database requires --connection-string \"<isolated_test_db>\" (or NHATOT_TEST_CONNECTION_STRING).");
}

static void EnsureIsolatedTestDatabase(string connectionString)
{
    var builder = new SqlConnectionStringBuilder(connectionString);
    var db = builder.InitialCatalog?.Trim();
    if (string.IsNullOrWhiteSpace(db)
        || string.Equals(db, "NhaTot", StringComparison.OrdinalIgnoreCase)
        || string.Equals(db, "master", StringComparison.OrdinalIgnoreCase)
        || string.Equals(db, "tempdb", StringComparison.OrdinalIgnoreCase)
        || string.Equals(db, "model", StringComparison.OrdinalIgnoreCase)
        || string.Equals(db, "msdb", StringComparison.OrdinalIgnoreCase)
        || !string.IsNullOrWhiteSpace(builder.AttachDBFilename))
    {
        throw new InvalidOperationException($"Safety guard blocked write against disallowed database '{db ?? "<empty>"}'. Use an isolated temp test DB.");
    }
}

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new Exception(message);
    }
}

enum MiniFault
{
    Transient421,
    Transient450,
    Permanent550,
    DropBeforeDataTerminator,
    DropAfterDataBeforeAck,
    Auth535WithSecretEcho
}

sealed record MiniCapturedMail(string? MessageId, string? Subject, string HtmlBody);

sealed class NullTempDataProvider : ITempDataProvider
{
    public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
    public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
}

sealed class MiniSmtpSink : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly ConcurrentQueue<MiniCapturedMail> _captured = new();
    private readonly ConcurrentQueue<MiniFault> _faults = new();

    private MiniSmtpSink(TcpListener listener)
    {
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _loop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public string Host => "127.0.0.1";
    public int Port { get; }
    public IReadOnlyList<MiniCapturedMail> Captured => _captured.ToArray();
    public bool RawDataReceivedWithoutAck { get; private set; }
    public bool AuthLoginOnly { get; set; }

    public static MiniSmtpSink Start()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return new MiniSmtpSink(l);
    }

    public void EnqueueFault(MiniFault fault) => _faults.Enqueue(fault);

    public void Clear()
    {
        while (_captured.TryDequeue(out _)) { }
        while (_faults.TryDequeue(out _)) { }
        RawDataReceivedWithoutAck = false;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.NoDelay = true;
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, true) { NewLine = "\r\n", AutoFlush = true };

            await writer.WriteLineAsync("220 127.0.0.1 ESMTP MiniSmtpSink ready");
            MiniFault? txFault = null;

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                var upper = line.ToUpperInvariant();

                if (upper.StartsWith("EHLO", StringComparison.Ordinal))
                {
                    await writer.WriteLineAsync("250-127.0.0.1 Hello");
                    await writer.WriteLineAsync(AuthLoginOnly ? "250-AUTH LOGIN" : "250-AUTH PLAIN LOGIN");
                    await writer.WriteLineAsync("250 OK");
                    continue;
                }
                if (upper == "AUTH LOGIN")
                {
                    await writer.WriteLineAsync("334 VXNlcm5hbWU6");
                    var u = await reader.ReadLineAsync(ct);
                    if (u is null) break;
                    await writer.WriteLineAsync("334 UGFzc3dvcmQ6");
                    var p = await reader.ReadLineAsync(ct);
                    if (p is null) break;
                    await writer.WriteLineAsync("235 2.7.0 Authentication successful");
                    continue;
                }
                if (upper.StartsWith("AUTH PLAIN", StringComparison.Ordinal))
                {
                    if (_faults.TryPeek(out var authFault) && authFault == MiniFault.Auth535WithSecretEcho && _faults.TryDequeue(out _))
                    {
                        await writer.WriteLineAsync($"535 5.7.8 Auth failed for token {line[10..].Trim()}");
                        continue;
                    }
                    await writer.WriteLineAsync("235 2.7.0 Authentication successful");
                    continue;
                }
                if (upper.StartsWith("MAIL FROM:", StringComparison.Ordinal))
                {
                    txFault = _faults.TryDequeue(out var f) ? f : null;
                    if (txFault == MiniFault.DropBeforeDataTerminator)
                    {
                        client.Client.LingerState = new LingerOption(true, 0);
                        client.Client.Close();
                        return;
                    }
                    if (txFault == MiniFault.Transient421)
                    {
                        await writer.WriteLineAsync("421 4.4.2 Service temporarily unavailable");
                        txFault = null;
                        continue;
                    }
                    if (txFault == MiniFault.Transient450)
                    {
                        await writer.WriteLineAsync("450 4.2.1 Mailbox busy");
                        txFault = null;
                        continue;
                    }
                    await writer.WriteLineAsync("250 2.1.0 OK");
                    continue;
                }
                if (upper.StartsWith("RCPT TO:", StringComparison.Ordinal))
                {
                    if (txFault == MiniFault.Permanent550)
                    {
                        await writer.WriteLineAsync("550 5.1.1 User unknown");
                        txFault = null;
                        continue;
                    }
                    await writer.WriteLineAsync("250 2.1.5 OK");
                    continue;
                }
                if (upper == "DATA")
                {
                    await writer.WriteLineAsync("354 Start mail input");
                    var sb = new StringBuilder();
                    while (true)
                    {
                        var d = await reader.ReadLineAsync(ct);
                        if (d is null) return;
                        if (d == ".") break;
                        if (d.StartsWith("..", StringComparison.Ordinal)) d = d[1..];
                        sb.Append(d).Append("\r\n");
                    }

                    var raw = sb.ToString();
                    if (txFault == MiniFault.DropAfterDataBeforeAck)
                    {
                        RawDataReceivedWithoutAck = true;
                        client.Client.LingerState = new LingerOption(true, 0);
                        client.Client.Close();
                        return;
                    }

                    var sep = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    var headerBlock = sep >= 0 ? raw[..sep] : raw;
                    var bodyBlock = sep >= 0 ? raw[(sep + 4)..] : string.Empty;

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    string? curKey = null;
                    foreach (var hl in headerBlock.Split("\r\n"))
                    {
                        if ((hl.StartsWith(' ') || hl.StartsWith('\t')) && curKey != null)
                        {
                            headers[curKey] += " " + hl.Trim();
                        }
                        else
                        {
                            var col = hl.IndexOf(':');
                            if (col > 0)
                            {
                                curKey = hl[..col].Trim();
                                headers[curKey] = hl[(col + 1)..].Trim();
                            }
                        }
                    }

                    headers.TryGetValue("message-id", out var mid);
                    headers.TryGetValue("subject", out var rawSubj);
                    var subj = rawSubj == null ? null : DecodeRfc2047(rawSubj);
                    var cleanB64 = Regex.Replace(bodyBlock, @"\s+", string.Empty);
                    var html = Encoding.UTF8.GetString(Convert.FromBase64String(cleanB64));
                    _captured.Enqueue(new MiniCapturedMail(mid, subj, html));
                    await writer.WriteLineAsync("250 2.0.0 OK queued");
                    continue;
                }
                if (upper == "QUIT")
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
                await writer.WriteLineAsync("500 Unrecognized");
            }
        }
    }

    private static string DecodeRfc2047(string value)
    {
        var collapsed = Regex.Replace(value, @"(?<=\?=)\s+(?==\?)", string.Empty);
        var matches = Regex.Matches(collapsed, @"=\?utf-8\?B\?([^?]+)\?=", RegexOptions.IgnoreCase);
        if (matches.Count == 0) return value;
        var bytes = new List<byte>();
        foreach (Match m in matches)
        {
            bytes.AddRange(Convert.FromBase64String(m.Groups[1].Value));
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { await _loop.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        _cts.Dispose();
    }
}
