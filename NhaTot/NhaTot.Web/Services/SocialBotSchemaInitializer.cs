using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services;

public static class SocialBotSchemaInitializer
{
    private const string LegacyDisabledMessage =
        "Lịch thu thập Apify cũ đã được chuyển sang trạng thái ngừng khi nâng cấp. Vui lòng cấu hình nguồn web công khai trước khi bật lại.";

    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NhaTotDbContext>();

        var isSqlServer = (db.Database.ProviderName ?? "").Contains("SqlServer", StringComparison.OrdinalIgnoreCase);

        await db.Database.OpenConnectionAsync();
        if (isSqlServer)
        {
            try
            {
                await using var rcsiCmd = db.Database.GetDbConnection().CreateCommand();
                rcsiCmd.CommandText = @"
                    IF EXISTS (SELECT 1 FROM sys.databases WHERE name = DB_NAME() AND is_read_committed_snapshot_on = 0)
                    BEGIN
                        DECLARE @dbName sysname = DB_NAME();
                        DECLARE @sql nvarchar(400) = N'ALTER DATABASE ' + QUOTENAME(@dbName) + N' SET READ_COMMITTED_SNAPSHOT ON WITH NO_WAIT';
                        EXEC(@sql);
                    END";
                await rcsiCmd.ExecuteNonQueryAsync();
            }
            catch
            {
                // If active sessions temporarily block ALTER DATABASE WITH NO_WAIT, continue startup gracefully.
            }
        }
        await using var transaction = await db.Database.BeginTransactionAsync();

        async Task ExecuteAsync(string sql)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        async Task<int> ScalarIntAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                var p = command.CreateParameter();
                p.ParameterName = name;
                p.Value = value;
                command.Parameters.Add(p);
            }
            var result = await command.ExecuteScalarAsync();
            return result is null or DBNull ? 0 : Convert.ToInt32(result);
        }

        async Task<bool> TableExistsAsync(string tableName)
        {
            var sql = isSqlServer
                ? "SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = @tableName"
                : "SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @tableName";
            return await ScalarIntAsync(sql, ("@tableName", tableName)) > 0;
        }

        async Task<bool> ColumnExistsAsync(string tableName, string columnName)
        {
            var sql = isSqlServer
                ? "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = @tableName AND COLUMN_NAME = @columnName"
                : "SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @tableName AND COLUMN_NAME = @columnName";
            return await ScalarIntAsync(sql, ("@tableName", tableName), ("@columnName", columnName)) > 0;
        }

        async Task EnsureColumnAsync(string tableName, string columnName, string mysqlDefinition, string sqlServerDefinition)
        {
            if (await ColumnExistsAsync(tableName, columnName))
                return;

            var sql = isSqlServer
                ? $"ALTER TABLE dbo.{tableName} ADD {columnName} {sqlServerDefinition}"
                : $"ALTER TABLE {tableName} ADD COLUMN {columnName} {mysqlDefinition}";
            await ExecuteAsync(sql);
        }

        async Task<bool> IndexExistsAsync(string tableName, string indexName)
        {
            var sql = isSqlServer
                ? "SELECT COUNT(*) FROM sys.indexes WHERE name = @indexName AND object_id = OBJECT_ID(@fullTableName)"
                : "SELECT COUNT(*) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @tableName AND INDEX_NAME = @indexName";
            return isSqlServer
                ? await ScalarIntAsync(sql, ("@indexName", indexName), ("@fullTableName", $"dbo.{tableName}")) > 0
                : await ScalarIntAsync(sql, ("@tableName", tableName), ("@indexName", indexName)) > 0;
        }

        if (isSqlServer)
        {
            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.SocialBotSchemaVersions', N'U') IS NULL
                CREATE TABLE dbo.SocialBotSchemaVersions (
                    Version varchar(20) NOT NULL PRIMARY KEY,
                    AppliedUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
                )");

            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.LichCaoDuLieu', N'U') IS NULL
                CREATE TABLE dbo.LichCaoDuLieu (
                    Id int NOT NULL PRIMARY KEY,
                    Enabled bit NOT NULL DEFAULT 0,
                    IntervalMinutes int NOT NULL DEFAULT 60,
                    CooldownMinutes int NOT NULL DEFAULT 15,
                    PostsPerSource int NOT NULL DEFAULT 10,
                    LookbackDays int NOT NULL DEFAULT 1,
                    NextRunUtc datetime2 NULL,
                    LastStartedUtc datetime2 NULL,
                    ActiveRunId varchar(100) NULL,
                    SourcesJson nvarchar(max) NULL,
                    Status varchar(30) NOT NULL DEFAULT 'IDLE',
                    LastMessage nvarchar(1000) NULL
                )");

            await EnsureColumnAsync("LichCaoDuLieu", "CooldownMinutes", "int NOT NULL DEFAULT 15", "int NOT NULL DEFAULT 15");

            if (await TableExistsAsync("LichCaoDuLieus"))
            {
                await ExecuteAsync(@"
                    INSERT INTO dbo.LichCaoDuLieu (Id, Enabled, IntervalMinutes, CooldownMinutes, PostsPerSource, LookbackDays, NextRunUtc, LastStartedUtc, ActiveRunId, SourcesJson, Status, LastMessage)
                    SELECT s.Id, s.Enabled, s.IntervalMinutes, 15, s.PostsPerSource, s.LookbackDays, s.NextRunUtc, s.LastStartedUtc,
                           LEFT(s.ActiveRunId, 100), s.SourcesJson, LEFT(ISNULL(s.Status, 'IDLE'), 30), LEFT(s.LastMessage, 1000)
                    FROM dbo.LichCaoDuLieus s
                    WHERE NOT EXISTS (SELECT 1 FROM dbo.LichCaoDuLieu d WHERE d.Id = s.Id)");

                await ExecuteAsync(@"
                    UPDATE d
                    SET d.Enabled = s.Enabled,
                        d.IntervalMinutes = s.IntervalMinutes,
                        d.PostsPerSource = s.PostsPerSource,
                        d.LookbackDays = s.LookbackDays,
                        d.NextRunUtc = COALESCE(d.NextRunUtc, s.NextRunUtc),
                        d.LastStartedUtc = COALESCE(d.LastStartedUtc, s.LastStartedUtc),
                        d.ActiveRunId = COALESCE(d.ActiveRunId, LEFT(s.ActiveRunId, 100)),
                        d.SourcesJson = COALESCE(d.SourcesJson, s.SourcesJson),
                        d.Status = LEFT(ISNULL(s.Status, 'IDLE'), 30),
                        d.LastMessage = LEFT(s.LastMessage, 1000)
                    FROM dbo.LichCaoDuLieu d
                    INNER JOIN dbo.LichCaoDuLieus s ON s.Id = d.Id
                    WHERE d.Id = 1 AND d.Status = 'IDLE' AND d.LastMessage IS NULL
                      AND (s.LastMessage IS NOT NULL OR ISNULL(s.Status, 'IDLE') <> 'IDLE')");

                await ExecuteAsync("DROP TABLE dbo.LichCaoDuLieus");
            }

            await ExecuteAsync(@"
                IF NOT EXISTS (SELECT 1 FROM dbo.LichCaoDuLieu WHERE Id = 1)
                INSERT INTO dbo.LichCaoDuLieu(Id, Enabled, IntervalMinutes, CooldownMinutes, PostsPerSource, LookbackDays, Status)
                VALUES(1, 0, 60, 15, 10, 1, 'IDLE')");

            if (await ColumnExistsAsync("LichCaoDuLieu", "EncryptedApifyToken"))
            {
                await ExecuteAsync($@"
                    UPDATE dbo.LichCaoDuLieu
                    SET Enabled = 0,
                        Status = 'DISABLED_LEGACY',
                        ActiveRunId = NULL,
                        SourcesJson = NULL,
                        EncryptedApifyToken = NULL,
                        LastMessage = N'{LegacyDisabledMessage}'
                    WHERE EncryptedApifyToken IS NOT NULL");
            }

            await ExecuteAsync($@"
                UPDATE dbo.LichCaoDuLieu
                SET Enabled = 0,
                    Status = 'DISABLED_LEGACY',
                    ActiveRunId = NULL,
                    SourcesJson = NULL,
                    LastMessage = N'{LegacyDisabledMessage}'
                WHERE Status IN ('CONFIG_ERROR', 'START_UNKNOWN', 'STARTING')
                  AND (LastMessage LIKE N'%Apify%' OR SourcesJson LIKE N'%facebook.com%')");

            await ExecuteAsync($@"
                UPDATE dbo.LichCaoDuLieu
                SET Enabled = 0,
                    Status = 'DISABLED_LEGACY',
                    ActiveRunId = NULL,
                    SourcesJson = NULL,
                    LastMessage = N'{LegacyDisabledMessage}'
                WHERE Enabled = 1
                  AND (SourcesJson LIKE N'%facebook.com%'
                       OR NOT EXISTS (SELECT 1 FROM dbo.NguonDuLieu WHERE TrangThai = 'ACTIVE' AND (DiaChiWebsite IS NULL OR DiaChiWebsite NOT LIKE N'%facebook.com%')))");

            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.GoiDichVuNguoiDung', N'U') IS NULL
                CREATE TABLE dbo.GoiDichVuNguoiDung (
                    MaGoiNguoiDung bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    MaNguoiDung bigint NOT NULL,
                    MaGoi varchar(20) NOT NULL DEFAULT 'FREE',
                    TrangThai varchar(20) NOT NULL DEFAULT 'ACTIVE',
                    TuDongGiaHan bit NOT NULL DEFAULT 1,
                    GiaVnd decimal(18, 2) NOT NULL DEFAULT 0,
                    NgayBatDau datetime2 NOT NULL,
                    NgayHetHan datetime2 NULL,
                    NgayTao datetime2 NOT NULL,
                    NgayCapNhat datetime2 NULL,
                    CONSTRAINT FK_GoiDichVuNguoiDung_NguoiDung FOREIGN KEY (MaNguoiDung) REFERENCES dbo.NguoiDung(MaNguoiDung)
                )");

            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.CrawlRuns', N'U') IS NULL
                CREATE TABLE dbo.CrawlRuns (
                    Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    SourceId int NULL,
                    TriggerType varchar(30) NOT NULL DEFAULT 'SCHEDULED',
                    Status varchar(30) NOT NULL DEFAULT 'RUNNING',
                    StopReason nvarchar(1000) NULL,
                    DiscoveredCount int NOT NULL DEFAULT 0,
                    InsertedCount int NOT NULL DEFAULT 0,
                    UpdatedCount int NOT NULL DEFAULT 0,
                    DuplicateCount int NOT NULL DEFAULT 0,
                    ErrorCount int NOT NULL DEFAULT 0,
                    UserSharedCount int NOT NULL DEFAULT 0,
                    StartedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                    CompletedAtUtc datetime2 NULL,
                    CONSTRAINT FK_CrawlRuns_NguonDuLieu FOREIGN KEY (SourceId) REFERENCES dbo.NguonDuLieu(MaNguon)
                )");

            if (!await IndexExistsAsync("CrawlRuns", "IX_CrawlRuns_SourceId_StartedAtUtc"))
                await ExecuteAsync("CREATE INDEX IX_CrawlRuns_SourceId_StartedAtUtc ON dbo.CrawlRuns(SourceId, StartedAtUtc)");

            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.CrawlJobs', N'U') IS NULL
                CREATE TABLE dbo.CrawlJobs (
                    Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    CooldownKey varchar(120) NOT NULL,
                    ProvinceId int NULL,
                    WardId int NULL,
                    PropertyTypeId int NULL,
                    TransactionType varchar(20) NOT NULL,
                    Status varchar(30) NOT NULL DEFAULT 'PENDING',
                    TriggeredByUserId bigint NULL,
                    TargetId bigint NULL,
                    SharedRequestCount int NOT NULL DEFAULT 1,
                    CrawlRunId bigint NULL,
                    CooldownUntilUtc datetime2 NOT NULL,
                    CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                    StartedAtUtc datetime2 NULL,
                    CompletedAtUtc datetime2 NULL,
                    ErrorMessage nvarchar(1000) NULL,
                    CONSTRAINT FK_CrawlJobs_TinhThanh FOREIGN KEY (ProvinceId) REFERENCES dbo.TinhThanh(MaTinh),
                    CONSTRAINT FK_CrawlJobs_PhuongXa FOREIGN KEY (WardId) REFERENCES dbo.PhuongXa(MaPhuongXa),
                    CONSTRAINT FK_CrawlJobs_LoaiBDS FOREIGN KEY (PropertyTypeId) REFERENCES dbo.LoaiBDS(MaLoaiBDS),
                    CONSTRAINT FK_CrawlJobs_NguoiDung FOREIGN KEY (TriggeredByUserId) REFERENCES dbo.NguoiDung(MaNguoiDung),
                    CONSTRAINT FK_CrawlJobs_MucTieuTheoDoiGia FOREIGN KEY (TargetId) REFERENCES dbo.MucTieuTheoDoiGia(MaMucTieu),
                    CONSTRAINT FK_CrawlJobs_CrawlRuns FOREIGN KEY (CrawlRunId) REFERENCES dbo.CrawlRuns(Id)
                )");

            if (!await IndexExistsAsync("CrawlJobs", "IX_CrawlJobs_Status_CreatedAtUtc"))
                await ExecuteAsync("CREATE INDEX IX_CrawlJobs_Status_CreatedAtUtc ON dbo.CrawlJobs(Status, CreatedAtUtc)");
            if (!await IndexExistsAsync("CrawlJobs", "IX_CrawlJobs_CooldownKey_CooldownUntilUtc"))
                await ExecuteAsync("CREATE INDEX IX_CrawlJobs_CooldownKey_CooldownUntilUtc ON dbo.CrawlJobs(CooldownKey, CooldownUntilUtc)");

            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.MatchResults', N'U') IS NULL
                CREATE TABLE dbo.MatchResults (
                    Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    DedupeKey varchar(160) NOT NULL,
                    RecipientType varchar(20) NOT NULL,
                    RecipientUserId bigint NOT NULL,
                    TargetId bigint NULL,
                    ListingId bigint NULL,
                    SourceDataId bigint NULL,
                    LeadId bigint NULL,
                    SimilarityScore decimal(5, 2) NOT NULL,
                    MatchedPriceVnd decimal(18, 2) NULL,
                    MatchReasons nvarchar(1000) NULL,
                    TargetUrl nvarchar(500) NOT NULL,
                    SourceUrl nvarchar(1500) NULL,
                    SourceReceivedAtUtc datetime2 NULL,
                    ApprovedAtUtc datetime2 NULL,
                    CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT FK_MatchResults_NguoiDung FOREIGN KEY (RecipientUserId) REFERENCES dbo.NguoiDung(MaNguoiDung),
                    CONSTRAINT FK_MatchResults_MucTieuTheoDoiGia FOREIGN KEY (TargetId) REFERENCES dbo.MucTieuTheoDoiGia(MaMucTieu),
                    CONSTRAINT FK_MatchResults_TinDang FOREIGN KEY (ListingId) REFERENCES dbo.TinDang(MaTin),
                    CONSTRAINT FK_MatchResults_DuLieuThuThap FOREIGN KEY (SourceDataId) REFERENCES dbo.DuLieuThuThap(MaDuLieu),
                    CONSTRAINT FK_MatchResults_LeadKhachHangNhuCau FOREIGN KEY (LeadId) REFERENCES dbo.LeadKhachHangNhuCau(MaLead)
                )");

            if (!await IndexExistsAsync("MatchResults", "UX_MatchResults_DedupeKey"))
                await ExecuteAsync("CREATE UNIQUE INDEX UX_MatchResults_DedupeKey ON dbo.MatchResults(DedupeKey)");

            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.EmailOutbox', N'U') IS NULL
                CREATE TABLE dbo.EmailOutbox (
                    Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    MatchResultId bigint NOT NULL,
                    IdempotencyKey varchar(200) NOT NULL,
                    RecipientType varchar(20) NOT NULL,
                    RecipientUserId bigint NOT NULL,
                    RecipientEmail nvarchar(254) NOT NULL,
                    Subject nvarchar(500) NOT NULL,
                    BodyHtml nvarchar(max) NOT NULL,
                    MessageId varchar(255) NOT NULL,
                    Status varchar(30) NOT NULL DEFAULT 'PENDING',
                    AttemptCount int NOT NULL DEFAULT 0,
                    MaxAttempts int NOT NULL DEFAULT 5,
                    NextAttemptAtUtc datetime2 NULL,
                    LockedBy varchar(100) NULL,
                    LockedAtUtc datetime2 NULL,
                    SmtpAcceptedAtUtc datetime2 NULL,
                    LastError nvarchar(1000) NULL,
                    CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                    SentAtUtc datetime2 NULL,
                    CONSTRAINT FK_EmailOutbox_MatchResults FOREIGN KEY (MatchResultId) REFERENCES dbo.MatchResults(Id),
                    CONSTRAINT FK_EmailOutbox_NguoiDung FOREIGN KEY (RecipientUserId) REFERENCES dbo.NguoiDung(MaNguoiDung)
                )");

            if (!await IndexExistsAsync("EmailOutbox", "UX_EmailOutbox_IdempotencyKey"))
                await ExecuteAsync("CREATE UNIQUE INDEX UX_EmailOutbox_IdempotencyKey ON dbo.EmailOutbox(IdempotencyKey)");
            if (!await IndexExistsAsync("EmailOutbox", "IX_EmailOutbox_Status_NextAttemptAtUtc"))
                await ExecuteAsync("CREATE INDEX IX_EmailOutbox_Status_NextAttemptAtUtc ON dbo.EmailOutbox(Status, NextAttemptAtUtc)");
        }
        else
        {
            await ExecuteAsync("CREATE TABLE IF NOT EXISTS SocialBotSchemaVersions (Version varchar(20) NOT NULL PRIMARY KEY, AppliedUtc datetime NOT NULL DEFAULT CURRENT_TIMESTAMP)");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS LichCaoDuLieu (
                    Id int NOT NULL PRIMARY KEY,
                    Enabled boolean NOT NULL DEFAULT FALSE,
                    IntervalMinutes int NOT NULL DEFAULT 60,
                    CooldownMinutes int NOT NULL DEFAULT 15,
                    PostsPerSource int NOT NULL DEFAULT 10,
                    LookbackDays int NOT NULL DEFAULT 1,
                    NextRunUtc datetime NULL,
                    LastStartedUtc datetime NULL,
                    ActiveRunId varchar(100) NULL,
                    SourcesJson longtext NULL,
                    Status varchar(30) NOT NULL DEFAULT 'IDLE',
                    LastMessage varchar(1000) NULL
                ) ENGINE=InnoDB");

            await EnsureColumnAsync("LichCaoDuLieu", "CooldownMinutes", "int NOT NULL DEFAULT 15", "int NOT NULL DEFAULT 15");

            if (await TableExistsAsync("LichCaoDuLieus"))
            {
                await ExecuteAsync(@"
                    INSERT IGNORE INTO LichCaoDuLieu (Id, Enabled, IntervalMinutes, CooldownMinutes, PostsPerSource, LookbackDays, NextRunUtc, LastStartedUtc, ActiveRunId, SourcesJson, Status, LastMessage)
                    SELECT Id, Enabled, IntervalMinutes, 15, PostsPerSource, LookbackDays, NextRunUtc, LastStartedUtc,
                           LEFT(ActiveRunId, 100), SourcesJson, LEFT(COALESCE(Status, 'IDLE'), 30), LEFT(LastMessage, 1000)
                    FROM LichCaoDuLieus");

                await ExecuteAsync(@"
                    UPDATE LichCaoDuLieu d
                    INNER JOIN LichCaoDuLieus s ON s.Id = d.Id
                    SET d.Enabled = s.Enabled,
                        d.IntervalMinutes = s.IntervalMinutes,
                        d.PostsPerSource = s.PostsPerSource,
                        d.LookbackDays = s.LookbackDays,
                        d.NextRunUtc = COALESCE(d.NextRunUtc, s.NextRunUtc),
                        d.LastStartedUtc = COALESCE(d.LastStartedUtc, s.LastStartedUtc),
                        d.ActiveRunId = COALESCE(d.ActiveRunId, LEFT(s.ActiveRunId, 100)),
                        d.SourcesJson = COALESCE(d.SourcesJson, s.SourcesJson),
                        d.Status = LEFT(COALESCE(s.Status, 'IDLE'), 30),
                        d.LastMessage = LEFT(s.LastMessage, 1000)
                    WHERE d.Id = 1 AND d.Status = 'IDLE' AND d.LastMessage IS NULL
                      AND (s.LastMessage IS NOT NULL OR COALESCE(s.Status, 'IDLE') <> 'IDLE')");

                await ExecuteAsync("DROP TABLE LichCaoDuLieus");
            }

            await ExecuteAsync("INSERT IGNORE INTO LichCaoDuLieu(Id, Enabled, IntervalMinutes, CooldownMinutes, PostsPerSource, LookbackDays, Status) VALUES(1, FALSE, 60, 15, 10, 1, 'IDLE')");

            if (await ColumnExistsAsync("LichCaoDuLieu", "EncryptedApifyToken"))
            {
                await ExecuteAsync($@"
                    UPDATE LichCaoDuLieu
                    SET Enabled = FALSE,
                        Status = 'DISABLED_LEGACY',
                        ActiveRunId = NULL,
                        SourcesJson = NULL,
                        EncryptedApifyToken = NULL,
                        LastMessage = '{LegacyDisabledMessage}'
                    WHERE EncryptedApifyToken IS NOT NULL");
            }

            await ExecuteAsync($@"
                UPDATE LichCaoDuLieu
                SET Enabled = FALSE,
                    Status = 'DISABLED_LEGACY',
                    ActiveRunId = NULL,
                    SourcesJson = NULL,
                    LastMessage = '{LegacyDisabledMessage}'
                WHERE Status IN ('CONFIG_ERROR', 'START_UNKNOWN', 'STARTING')
                  AND (LastMessage LIKE '%Apify%' OR SourcesJson LIKE '%facebook.com%')");

            await ExecuteAsync($@"
                UPDATE LichCaoDuLieu
                SET Enabled = FALSE,
                    Status = 'DISABLED_LEGACY',
                    ActiveRunId = NULL,
                    SourcesJson = NULL,
                    LastMessage = '{LegacyDisabledMessage}'
                WHERE Enabled = TRUE
                  AND (SourcesJson LIKE '%facebook.com%'
                       OR NOT EXISTS (SELECT 1 FROM NguonDuLieu WHERE TrangThai = 'ACTIVE' AND (DiaChiWebsite IS NULL OR DiaChiWebsite NOT LIKE '%facebook.com%')))");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS GoiDichVuNguoiDung (
                    MaGoiNguoiDung bigint NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    MaNguoiDung bigint NOT NULL,
                    MaGoi varchar(20) NOT NULL DEFAULT 'FREE',
                    TrangThai varchar(20) NOT NULL DEFAULT 'ACTIVE',
                    TuDongGiaHan boolean NOT NULL DEFAULT TRUE,
                    GiaVnd decimal(18, 2) NOT NULL DEFAULT 0,
                    NgayBatDau datetime NOT NULL,
                    NgayHetHan datetime NULL,
                    NgayTao datetime NOT NULL,
                    NgayCapNhat datetime NULL,
                    CONSTRAINT FK_GoiDichVuNguoiDung_NguoiDung FOREIGN KEY (MaNguoiDung) REFERENCES NguoiDung(MaNguoiDung)
                ) ENGINE=InnoDB");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS CrawlRuns (
                    Id bigint NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    SourceId int NULL,
                    TriggerType varchar(30) NOT NULL DEFAULT 'SCHEDULED',
                    Status varchar(30) NOT NULL DEFAULT 'RUNNING',
                    StopReason varchar(1000) NULL,
                    DiscoveredCount int NOT NULL DEFAULT 0,
                    InsertedCount int NOT NULL DEFAULT 0,
                    UpdatedCount int NOT NULL DEFAULT 0,
                    DuplicateCount int NOT NULL DEFAULT 0,
                    ErrorCount int NOT NULL DEFAULT 0,
                    UserSharedCount int NOT NULL DEFAULT 0,
                    StartedAtUtc datetime NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    CompletedAtUtc datetime NULL,
                    CONSTRAINT FK_CrawlRuns_NguonDuLieu FOREIGN KEY (SourceId) REFERENCES NguonDuLieu(MaNguon)
                ) ENGINE=InnoDB");

            if (!await IndexExistsAsync("CrawlRuns", "IX_CrawlRuns_SourceId_StartedAtUtc"))
                await ExecuteAsync("CREATE INDEX IX_CrawlRuns_SourceId_StartedAtUtc ON CrawlRuns(SourceId, StartedAtUtc)");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS CrawlJobs (
                    Id bigint NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    CooldownKey varchar(120) NOT NULL,
                    ProvinceId int NULL,
                    WardId int NULL,
                    PropertyTypeId int NULL,
                    TransactionType varchar(20) NOT NULL,
                    Status varchar(30) NOT NULL DEFAULT 'PENDING',
                    TriggeredByUserId bigint NULL,
                    TargetId bigint NULL,
                    SharedRequestCount int NOT NULL DEFAULT 1,
                    CrawlRunId bigint NULL,
                    CooldownUntilUtc datetime NOT NULL,
                    CreatedAtUtc datetime NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    StartedAtUtc datetime NULL,
                    CompletedAtUtc datetime NULL,
                    ErrorMessage varchar(1000) NULL,
                    CONSTRAINT FK_CrawlJobs_TinhThanh FOREIGN KEY (ProvinceId) REFERENCES TinhThanh(MaTinh),
                    CONSTRAINT FK_CrawlJobs_PhuongXa FOREIGN KEY (WardId) REFERENCES PhuongXa(MaPhuongXa),
                    CONSTRAINT FK_CrawlJobs_LoaiBDS FOREIGN KEY (PropertyTypeId) REFERENCES LoaiBDS(MaLoaiBDS),
                    CONSTRAINT FK_CrawlJobs_NguoiDung FOREIGN KEY (TriggeredByUserId) REFERENCES NguoiDung(MaNguoiDung),
                    CONSTRAINT FK_CrawlJobs_MucTieuTheoDoiGia FOREIGN KEY (TargetId) REFERENCES MucTieuTheoDoiGia(MaMucTieu),
                    CONSTRAINT FK_CrawlJobs_CrawlRuns FOREIGN KEY (CrawlRunId) REFERENCES CrawlRuns(Id)
                ) ENGINE=InnoDB");

            if (!await IndexExistsAsync("CrawlJobs", "IX_CrawlJobs_Status_CreatedAtUtc"))
                await ExecuteAsync("CREATE INDEX IX_CrawlJobs_Status_CreatedAtUtc ON CrawlJobs(Status, CreatedAtUtc)");
            if (!await IndexExistsAsync("CrawlJobs", "IX_CrawlJobs_CooldownKey_CooldownUntilUtc"))
                await ExecuteAsync("CREATE INDEX IX_CrawlJobs_CooldownKey_CooldownUntilUtc ON CrawlJobs(CooldownKey, CooldownUntilUtc)");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS MatchResults (
                    Id bigint NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    DedupeKey varchar(160) NOT NULL,
                    RecipientType varchar(20) NOT NULL,
                    RecipientUserId bigint NOT NULL,
                    TargetId bigint NULL,
                    ListingId bigint NULL,
                    SourceDataId bigint NULL,
                    LeadId bigint NULL,
                    SimilarityScore decimal(5, 2) NOT NULL,
                    MatchedPriceVnd decimal(18, 2) NULL,
                    MatchReasons varchar(1000) NULL,
                    TargetUrl varchar(500) NOT NULL,
                    SourceUrl varchar(1500) NULL,
                    SourceReceivedAtUtc datetime NULL,
                    ApprovedAtUtc datetime NULL,
                    CreatedAtUtc datetime NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    CONSTRAINT FK_MatchResults_NguoiDung FOREIGN KEY (RecipientUserId) REFERENCES NguoiDung(MaNguoiDung),
                    CONSTRAINT FK_MatchResults_MucTieuTheoDoiGia FOREIGN KEY (TargetId) REFERENCES MucTieuTheoDoiGia(MaMucTieu),
                    CONSTRAINT FK_MatchResults_TinDang FOREIGN KEY (ListingId) REFERENCES TinDang(MaTin),
                    CONSTRAINT FK_MatchResults_DuLieuThuThap FOREIGN KEY (SourceDataId) REFERENCES DuLieuThuThap(MaDuLieu),
                    CONSTRAINT FK_MatchResults_LeadKhachHangNhuCau FOREIGN KEY (LeadId) REFERENCES LeadKhachHangNhuCau(MaLead)
                ) ENGINE=InnoDB");

            if (!await IndexExistsAsync("MatchResults", "UX_MatchResults_DedupeKey"))
                await ExecuteAsync("CREATE UNIQUE INDEX UX_MatchResults_DedupeKey ON MatchResults(DedupeKey)");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS EmailOutbox (
                    Id bigint NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    MatchResultId bigint NOT NULL,
                    IdempotencyKey varchar(200) NOT NULL,
                    RecipientType varchar(20) NOT NULL,
                    RecipientUserId bigint NOT NULL,
                    RecipientEmail varchar(254) NOT NULL,
                    Subject varchar(500) NOT NULL,
                    BodyHtml longtext NOT NULL,
                    MessageId varchar(255) NOT NULL,
                    Status varchar(30) NOT NULL DEFAULT 'PENDING',
                    AttemptCount int NOT NULL DEFAULT 0,
                    MaxAttempts int NOT NULL DEFAULT 5,
                    NextAttemptAtUtc datetime NULL,
                    LockedBy varchar(100) NULL,
                    LockedAtUtc datetime NULL,
                    SmtpAcceptedAtUtc datetime NULL,
                    LastError varchar(1000) NULL,
                    CreatedAtUtc datetime NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    SentAtUtc datetime NULL,
                    CONSTRAINT FK_EmailOutbox_MatchResults FOREIGN KEY (MatchResultId) REFERENCES MatchResults(Id),
                    CONSTRAINT FK_EmailOutbox_NguoiDung FOREIGN KEY (RecipientUserId) REFERENCES NguoiDung(MaNguoiDung)
                ) ENGINE=InnoDB");

            if (!await IndexExistsAsync("EmailOutbox", "UX_EmailOutbox_IdempotencyKey"))
                await ExecuteAsync("CREATE UNIQUE INDEX UX_EmailOutbox_IdempotencyKey ON EmailOutbox(IdempotencyKey)");
            if (!await IndexExistsAsync("EmailOutbox", "IX_EmailOutbox_Status_NextAttemptAtUtc"))
                await ExecuteAsync("CREATE INDEX IX_EmailOutbox_Status_NextAttemptAtUtc ON EmailOutbox(Status, NextAttemptAtUtc)");
        }

        // Extend NguonDuLieu
        await EnsureColumnAsync("NguonDuLieu", "AllowedDomains", "varchar(1000) NULL", "nvarchar(1000) NULL");
        await EnsureColumnAsync("NguonDuLieu", "SourceType", "varchar(30) NULL", "varchar(30) NULL");
        await EnsureColumnAsync("NguonDuLieu", "ParserConfigJson", "longtext NULL", "nvarchar(max) NULL");
        await EnsureColumnAsync("NguonDuLieu", "MinRequestIntervalSeconds", "int NOT NULL DEFAULT 5", "int NOT NULL DEFAULT 5");
        await EnsureColumnAsync("NguonDuLieu", "LastCrawledAtUtc", "datetime NULL", "datetime2 NULL");
        await EnsureColumnAsync("NguonDuLieu", "LastError", "varchar(1000) NULL", "nvarchar(1000) NULL");

        // Extend DuLieuThuThap
        await EnsureColumnAsync("DuLieuThuThap", "NoiDungGoc", "longtext NULL", "nvarchar(max) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "DuLieuGocJson", "longtext NULL", "nvarchar(max) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "MaLoaiBdsDaDuyet", "int NULL", "int NULL");
        await EnsureColumnAsync("DuLieuThuThap", "MaPhuongXaDaDuyet", "int NULL", "int NULL");
        await EnsureColumnAsync("DuLieuThuThap", "LoaiGiaoDichDaDuyet", "varchar(30) NULL", "varchar(30) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "LoaiNoiDungDaDuyet", "varchar(30) NULL", "varchar(30) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "GiaRaoVND", "varchar(200) NULL", "nvarchar(200) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "GiaMinVND", "decimal(18, 2) NULL", "decimal(18, 2) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "GiaMaxVND", "decimal(18, 2) NULL", "decimal(18, 2) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "LastPriceChangeAtUtc", "datetime NULL", "datetime2 NULL");
        await EnsureColumnAsync("DuLieuThuThap", "PreviousGiaRaoVND", "varchar(200) NULL", "nvarchar(200) NULL");
        await EnsureColumnAsync("DuLieuThuThap", "CrawlRunId", "bigint NULL", "bigint NULL");
        await EnsureColumnAsync("DuLieuThuThap", "CanonicalUrlHash", "char(64) NULL", "char(64) NULL");

        if (isSqlServer)
        {
            await ExecuteAsync(@"
                IF EXISTS (
                    SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = 'DuLieuThuThap' AND COLUMN_NAME = 'GiaRaoVND' AND DATA_TYPE <> 'nvarchar'
                )
                BEGIN
                    ALTER TABLE dbo.DuLieuThuThap ALTER COLUMN GiaRaoVND nvarchar(200) NULL;
                END");

            await ExecuteAsync(@"
                IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DuLieuThuThap_CrawlRuns')
                    ALTER TABLE dbo.DuLieuThuThap ADD CONSTRAINT FK_DuLieuThuThap_CrawlRuns FOREIGN KEY (CrawlRunId) REFERENCES dbo.CrawlRuns(Id)");

            if (!await IndexExistsAsync("DuLieuThuThap", "UX_DuLieuThuThap_Hash"))
            {
                await ExecuteAsync(@"
                    IF NOT EXISTS (SELECT HashNoiDung FROM dbo.DuLieuThuThap WHERE HashNoiDung IS NOT NULL GROUP BY HashNoiDung HAVING COUNT(*) > 1)
                        CREATE UNIQUE INDEX UX_DuLieuThuThap_Hash ON dbo.DuLieuThuThap(HashNoiDung) WHERE HashNoiDung IS NOT NULL");
            }
            if (!await IndexExistsAsync("DuLieuThuThap", "UX_DuLieuThuThap_SourcePost"))
            {
                await ExecuteAsync(@"
                    IF NOT EXISTS (SELECT MaNguon, MaTinNguon FROM dbo.DuLieuThuThap WHERE MaNguon IS NOT NULL AND MaTinNguon IS NOT NULL GROUP BY MaNguon, MaTinNguon HAVING COUNT(*) > 1)
                        CREATE UNIQUE INDEX UX_DuLieuThuThap_SourcePost ON dbo.DuLieuThuThap(MaNguon, MaTinNguon) WHERE MaNguon IS NOT NULL AND MaTinNguon IS NOT NULL");
            }
            if (!await IndexExistsAsync("DuLieuThuThap", "UX_DuLieuThuThap_SourceUrlHash"))
            {
                await ExecuteAsync(@"
                    IF NOT EXISTS (SELECT MaNguon, CanonicalUrlHash FROM dbo.DuLieuThuThap WHERE MaNguon IS NOT NULL AND CanonicalUrlHash IS NOT NULL GROUP BY MaNguon, CanonicalUrlHash HAVING COUNT(*) > 1)
                        CREATE UNIQUE INDEX UX_DuLieuThuThap_SourceUrlHash ON dbo.DuLieuThuThap(MaNguon, CanonicalUrlHash) WHERE MaNguon IS NOT NULL AND CanonicalUrlHash IS NOT NULL");
            }
            if (!await IndexExistsAsync("DuLieuThuThap", "IX_DuLieuThuThap_Status_Content_Tx"))
            {
                await ExecuteAsync(@"
                    CREATE INDEX IX_DuLieuThuThap_Status_Content_Tx
                    ON dbo.DuLieuThuThap(TrangThaiXuLy, LoaiNoiDungDaDuyet, LoaiGiaoDichDaDuyet, MaLoaiBdsDaDuyet)
                    INCLUDE (MaNguon, MaPhuongXaDaDuyet, NgayDangNguon, NgayThuThap)");
            }
            if (!await IndexExistsAsync("DuLieuThuThap", "IX_DuLieuThuThap_Admin_Sort"))
            {
                await ExecuteAsync(@"
                    CREATE INDEX IX_DuLieuThuThap_Admin_Sort
                    ON dbo.DuLieuThuThap(NgayThuThap DESC, NgayDangNguon DESC, MaDuLieu DESC)
                    INCLUDE (TrangThaiXuLy)");
            }
            if (!await IndexExistsAsync("TinDang", "IX_TinDang_Status_Open_Newest"))
            {
                await ExecuteAsync(@"
                    CREATE INDEX IX_TinDang_Status_Open_Newest
                    ON dbo.TinDang(TrangThai, ClosedAtUtc, NgayDang DESC, MaTin DESC)
                    INCLUDE (MaBDS, LoaiGiaoDich, GiaRaoVND, MaNguoiDang, NgayHetHan)");
            }
        }
        else
        {
            var isMySqlVarchar = await ScalarIntAsync(@"
                SELECT COUNT(*) FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'DuLieuThuThap' AND COLUMN_NAME = 'GiaRaoVND' AND DATA_TYPE = 'varchar' AND COALESCE(CHARACTER_MAXIMUM_LENGTH, 0) >= 200");
            if (isMySqlVarchar == 0)
                await ExecuteAsync("ALTER TABLE DuLieuThuThap MODIFY COLUMN GiaRaoVND varchar(200) NULL");

            var hasFk = await ScalarIntAsync(@"
                SELECT COUNT(*) FROM information_schema.TABLE_CONSTRAINTS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'DuLieuThuThap' AND CONSTRAINT_NAME = 'FK_DuLieuThuThap_CrawlRuns'");
            if (hasFk == 0)
                await ExecuteAsync("ALTER TABLE DuLieuThuThap ADD CONSTRAINT FK_DuLieuThuThap_CrawlRuns FOREIGN KEY (CrawlRunId) REFERENCES CrawlRuns(Id)");

            if (!await IndexExistsAsync("DuLieuThuThap", "UX_DuLieuThuThap_Hash"))
            {
                var dupHash = await ScalarIntAsync("SELECT COUNT(*) FROM (SELECT HashNoiDung FROM DuLieuThuThap WHERE HashNoiDung IS NOT NULL GROUP BY HashNoiDung HAVING COUNT(*) > 1) t");
                if (dupHash == 0)
                    await ExecuteAsync("CREATE UNIQUE INDEX UX_DuLieuThuThap_Hash ON DuLieuThuThap(HashNoiDung)");
            }
            if (!await IndexExistsAsync("DuLieuThuThap", "UX_DuLieuThuThap_SourcePost"))
            {
                var dupPost = await ScalarIntAsync("SELECT COUNT(*) FROM (SELECT MaNguon, MaTinNguon FROM DuLieuThuThap WHERE MaNguon IS NOT NULL AND MaTinNguon IS NOT NULL GROUP BY MaNguon, MaTinNguon HAVING COUNT(*) > 1) t");
                if (dupPost == 0)
                    await ExecuteAsync("CREATE UNIQUE INDEX UX_DuLieuThuThap_SourcePost ON DuLieuThuThap(MaNguon, MaTinNguon)");
            }
            if (!await IndexExistsAsync("DuLieuThuThap", "UX_DuLieuThuThap_SourceUrlHash"))
            {
                var dupUrl = await ScalarIntAsync("SELECT COUNT(*) FROM (SELECT MaNguon, CanonicalUrlHash FROM DuLieuThuThap WHERE MaNguon IS NOT NULL AND CanonicalUrlHash IS NOT NULL GROUP BY MaNguon, CanonicalUrlHash HAVING COUNT(*) > 1) t");
                if (dupUrl == 0)
                    await ExecuteAsync("CREATE UNIQUE INDEX UX_DuLieuThuThap_SourceUrlHash ON DuLieuThuThap(MaNguon, CanonicalUrlHash)");
            }
        }

        // Extend LeadKhachHangNhuCau
        await EnsureColumnAsync("LeadKhachHangNhuCau", "MaLoaiBDS", "int NULL", "int NULL");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "MaTinh", "int NULL", "int NULL");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "MaQuanHuyen", "int NULL", "int NULL");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "NganSachMinVND", "decimal(18, 2) NULL", "decimal(18, 2) NULL");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "NganSachMaxVND", "decimal(18, 2) NULL", "decimal(18, 2) NULL");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "DienTichMin", "decimal(12, 2) NULL", "decimal(12, 2) NULL");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "DienTichMax", "decimal(12, 2) NULL", "decimal(12, 2) NULL");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "AllowContactShare", "boolean NOT NULL DEFAULT FALSE", "bit NOT NULL DEFAULT 0");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "ApprovalStatus", "varchar(20) NOT NULL DEFAULT 'PENDING'", "varchar(20) NOT NULL DEFAULT 'PENDING'");
        await EnsureColumnAsync("LeadKhachHangNhuCau", "CreatedByUserId", "bigint NULL", "bigint NULL");

        // Extend MucTieuTheoDoiGia, TinDang, NguoiDung (all opt-in flags default to 0/false)
        await EnsureColumnAsync("MucTieuTheoDoiGia", "MaTinh", "int NULL", "int NULL");
        await EnsureColumnAsync("MucTieuTheoDoiGia", "MaQuanHuyen", "int NULL", "int NULL");
        await EnsureColumnAsync("MucTieuTheoDoiGia", "MaPhuongXa", "int NULL", "int NULL");
        await EnsureColumnAsync("MucTieuTheoDoiGia", "EmailNotificationsEnabled", "boolean NOT NULL DEFAULT FALSE", "bit NOT NULL DEFAULT 0");
        if (isSqlServer)
        {
            await ExecuteAsync("UPDATE m SET m.MaTinh = q.MaTinh FROM dbo.MucTieuTheoDoiGia m INNER JOIN dbo.QuanHuyen q ON m.MaQuanHuyen = q.MaQuanHuyen WHERE m.MaTinh IS NULL AND q.MaTinh IS NOT NULL");
        }
        else
        {
            await ExecuteAsync("UPDATE MucTieuTheoDoiGia m INNER JOIN QuanHuyen q ON m.MaQuanHuyen = q.MaQuanHuyen SET m.MaTinh = q.MaTinh WHERE m.MaTinh IS NULL AND q.MaTinh IS NOT NULL");
        }
        await EnsureColumnAsync("TinDang", "ReceiveDemandNotifications", "boolean NOT NULL DEFAULT FALSE", "bit NOT NULL DEFAULT 0");
        await EnsureColumnAsync("TinDang", "ClosedAtUtc", "datetime NULL", "datetime2 NULL");
        await EnsureColumnAsync("TinDang", "BuyerSearchUnlockedAtUtc", "datetime NULL", "datetime2 NULL");
        await EnsureColumnAsync("TinDang", "BuyerSearchLastScannedAtUtc", "datetime NULL", "datetime2 NULL");
        await EnsureColumnAsync("TinDang", "BuyerSearchScansToday", "int NOT NULL DEFAULT 0", "int NOT NULL DEFAULT 0");
        await EnsureColumnAsync("NguoiDung", "EmailNotificationsEnabled", "boolean NOT NULL DEFAULT FALSE", "bit NOT NULL DEFAULT 0");

        // Đảm bảo loại trừ lẫn nhau trên bài chưa duyệt: nếu GiaMinVND == GiaMaxVND thì chuyển sang GiaRaoVND và để trống khoảng giá;
        // nếu có GiaRaoVND cụ thể thì để trống GiaMinVND/GiaMaxVND.
        if (isSqlServer)
        {
            await ExecuteAsync("UPDATE DuLieuThuThap SET GiaRaoVND = CAST(CAST(GiaMinVND AS decimal(18, 0)) AS nvarchar(200)), GiaMinVND = NULL, GiaMaxVND = NULL WHERE ISNULL(TrangThaiXuLy, '') <> 'APPROVED' AND GiaMinVND IS NOT NULL AND GiaMaxVND IS NOT NULL AND GiaMinVND = GiaMaxVND");
            await ExecuteAsync("UPDATE DuLieuThuThap SET GiaMinVND = NULL, GiaMaxVND = NULL WHERE ISNULL(TrangThaiXuLy, '') <> 'APPROVED' AND GiaRaoVND IS NOT NULL AND LTRIM(RTRIM(GiaRaoVND)) <> '' AND GiaMinVND IS NOT NULL");

            await ExecuteAsync(@"
                IF OBJECT_ID('dbo.SaleWatchChannel', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.SaleWatchChannel (
                        Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        OwnerUserId bigint NOT NULL,
                        ChannelName nvarchar(200) NOT NULL,
                        Platform varchar(30) NOT NULL DEFAULT 'FACEBOOK',
                        ChannelUrl nvarchar(1000) NOT NULL,
                        WatchMode varchar(20) NOT NULL DEFAULT 'BOTH',
                        Keywords nvarchar(500) NULL,
                        IntervalMinutes int NOT NULL DEFAULT 60,
                        MaxPostsPerScan int NOT NULL DEFAULT 10,
                        IsActive bit NOT NULL DEFAULT 1,
                        NotifyByEmail bit NOT NULL DEFAULT 1,
                        LastScanAtUtc datetime2 NULL,
                        NextScanAtUtc datetime2 NULL,
                        LastStatus varchar(40) NULL,
                        LastSummary nvarchar(500) NULL,
                        CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT FK_SaleWatchChannel_NguoiDung FOREIGN KEY (OwnerUserId) REFERENCES dbo.NguoiDung(MaNguoiDung)
                    );
                    CREATE INDEX IX_SaleWatchChannel_Owner_Active ON dbo.SaleWatchChannel(OwnerUserId, IsActive);
                END");

            await ExecuteAsync(@"
                IF OBJECT_ID('dbo.SocialCommentLead', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.SocialCommentLead (
                        Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        ChannelId bigint NULL,
                        OwnerUserId bigint NOT NULL,
                        SourcePlatform varchar(30) NOT NULL DEFAULT 'FACEBOOK',
                        CaptureMethod varchar(30) NOT NULL DEFAULT 'PLAYWRIGHT',
                        PostUrl nvarchar(1000) NOT NULL,
                        PostTitle nvarchar(500) NULL,
                        CommenterName nvarchar(200) NOT NULL,
                        CommenterUid varchar(120) NULL,
                        CommenterProfileUrl nvarchar(1000) NULL,
                        CommentText nvarchar(2000) NOT NULL,
                        PhoneNumber varchar(30) NULL,
                        IntentScore decimal(5, 2) NOT NULL DEFAULT 0,
                        IntentReasons nvarchar(300) NULL,
                        DedupeHash varchar(64) NOT NULL,
                        Status varchar(20) NOT NULL DEFAULT 'NEW',
                        Notes nvarchar(500) NULL,
                        NotifiedAtUtc datetime2 NULL,
                        CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT FK_SocialCommentLead_SaleWatchChannel FOREIGN KEY (ChannelId) REFERENCES dbo.SaleWatchChannel(Id) ON DELETE SET NULL,
                        CONSTRAINT FK_SocialCommentLead_NguoiDung FOREIGN KEY (OwnerUserId) REFERENCES dbo.NguoiDung(MaNguoiDung)
                    );
                    CREATE UNIQUE INDEX UX_SocialCommentLead_Owner_DedupeHash ON dbo.SocialCommentLead(OwnerUserId, DedupeHash);
                    CREATE INDEX IX_SocialCommentLead_Owner_Created ON dbo.SocialCommentLead(OwnerUserId, CreatedAtUtc);
                END");

            await ExecuteAsync(@"
                IF OBJECT_ID('dbo.SaleRadarScanLog', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.SaleRadarScanLog (
                        Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        OwnerUserId bigint NOT NULL,
                        ChannelId bigint NULL,
                        TriggerType varchar(30) NOT NULL DEFAULT 'MANUAL',
                        Status varchar(30) NOT NULL DEFAULT 'COMPLETED',
                        PostsScanned int NOT NULL DEFAULT 0,
                        CommentsDiscovered int NOT NULL DEFAULT 0,
                        LeadsInserted int NOT NULL DEFAULT 0,
                        DuplicateCount int NOT NULL DEFAULT 0,
                        FilteredOutCount int NOT NULL DEFAULT 0,
                        Summary nvarchar(500) NULL,
                        CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT FK_SaleRadarScanLog_SaleWatchChannel FOREIGN KEY (ChannelId) REFERENCES dbo.SaleWatchChannel(Id) ON DELETE SET NULL,
                        CONSTRAINT FK_SaleRadarScanLog_NguoiDung FOREIGN KEY (OwnerUserId) REFERENCES dbo.NguoiDung(MaNguoiDung)
                    );
                    CREATE INDEX IX_SaleRadarScanLog_Owner_Created ON dbo.SaleRadarScanLog(OwnerUserId, CreatedAtUtc);
                END");

            await ExecuteAsync(@"
                IF OBJECT_ID('dbo.UserExtensionApiKey', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.UserExtensionApiKey (
                        Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        UserId bigint NOT NULL,
                        KeyHash varchar(64) NOT NULL,
                        KeyPrefix varchar(20) NOT NULL,
                        KeyCiphertext nvarchar(500) NOT NULL,
                        CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        LastUsedAtUtc datetime2 NULL,
                        CONSTRAINT FK_UserExtensionApiKey_NguoiDung FOREIGN KEY (UserId) REFERENCES dbo.NguoiDung(MaNguoiDung)
                    );
                    CREATE UNIQUE INDEX UX_UserExtensionApiKey_UserId ON dbo.UserExtensionApiKey(UserId);
                    CREATE UNIQUE INDEX UX_UserExtensionApiKey_KeyHash ON dbo.UserExtensionApiKey(KeyHash);
                END");

            await ExecuteAsync(@"
                IF OBJECT_ID(N'dbo.SaleDealReferral', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.SaleDealReferral (
                        Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        DealCode varchar(24) NOT NULL,
                        BrokerUserId bigint NOT NULL,
                        PairDedupeKey varchar(160) NOT NULL,
                        UnlockFeePoints decimal(18, 2) NOT NULL DEFAULT 0,
                        WalletTransactionId bigint NULL,
                        DemandKey varchar(80) NOT NULL,
                        LeadId bigint NULL,
                        DemandSourceDataId bigint NULL,
                        BuyerName nvarchar(200) NOT NULL,
                        BuyerPhone varchar(30) NULL,
                        BuyerBudgetDisplay nvarchar(150) NULL,
                        BuyerNeedSummary nvarchar(1000) NULL,
                        CompetitorChannelName nvarchar(200) NULL,
                        CompetitorPostTitle nvarchar(500) NULL,
                        OfferKey varchar(80) NOT NULL,
                        ListingId bigint NULL,
                        OfferSourceDataId bigint NULL,
                        OfferTitle nvarchar(500) NOT NULL,
                        PropertyType nvarchar(100) NULL,
                        TransactionType varchar(20) NOT NULL DEFAULT 'BAN',
                        Ward nvarchar(150) NULL,
                        District nvarchar(150) NULL,
                        Province nvarchar(150) NULL,
                        AreaM2 decimal(12, 2) NULL,
                        AskingPriceVnd decimal(18, 2) NULL,
                        AskingPriceDisplay nvarchar(150) NULL,
                        AiDiffPercent float NULL,
                        SellerName nvarchar(200) NULL,
                        SellerPhone varchar(30) NULL,
                        OriginalOfferUrl nvarchar(1000) NULL,
                        CommissionPercent decimal(5, 2) NOT NULL DEFAULT 2.00,
                        BuyerPitchText nvarchar(2500) NULL,
                        SellerPitchText nvarchar(2500) NULL,
                        SellerConfirmedAtUtc datetime2 NULL,
                        SellerConfirmedPhoneLast4 varchar(10) NULL,
                        SellerConfirmedIp varchar(64) NULL,
                        SellerCommitmentNote nvarchar(500) NULL,
                        BuyerConfirmedAtUtc datetime2 NULL,
                        BuyerConfirmedPhoneLast4 varchar(10) NULL,
                        BuyerConfirmedIp varchar(64) NULL,
                        ScheduledViewingAtUtc datetime2 NULL,
                        BuyerConfirmNote nvarchar(500) NULL,
                        Status varchar(30) NOT NULL DEFAULT 'UNLOCKED',
                        CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        UpdatedAtUtc datetime2 NULL,
                        CONSTRAINT FK_SaleDealReferral_NguoiDung FOREIGN KEY (BrokerUserId) REFERENCES dbo.NguoiDung(MaNguoiDung)
                    );
                    CREATE UNIQUE INDEX UX_SaleDealReferral_DealCode ON dbo.SaleDealReferral(DealCode);
                    CREATE UNIQUE INDEX UX_SaleDealReferral_Broker_Pair ON dbo.SaleDealReferral(BrokerUserId, PairDedupeKey);
                    CREATE INDEX IX_SaleDealReferral_Broker_Created ON dbo.SaleDealReferral(BrokerUserId, CreatedAtUtc);
                END");

            await ExecuteAsync(@"
                IF NOT EXISTS (SELECT 1 FROM dbo.SocialBotSchemaVersions WHERE Version = '007-crawl-notify')
                    INSERT INTO dbo.SocialBotSchemaVersions (Version) VALUES ('007-crawl-notify')");
            await ExecuteAsync(@"
                IF NOT EXISTS (SELECT 1 FROM dbo.SocialBotSchemaVersions WHERE Version = '008-sale-radar')
                    INSERT INTO dbo.SocialBotSchemaVersions (Version) VALUES ('008-sale-radar')");
            await ExecuteAsync(@"
                IF NOT EXISTS (SELECT 1 FROM dbo.SocialBotSchemaVersions WHERE Version = '009-deal-unlock')
                    INSERT INTO dbo.SocialBotSchemaVersions (Version) VALUES ('009-deal-unlock')");
        }
        else
        {
            await ExecuteAsync("UPDATE DuLieuThuThap SET GiaRaoVND = CAST(GiaMinVND AS CHAR(200)), GiaMinVND = NULL, GiaMaxVND = NULL WHERE COALESCE(TrangThaiXuLy, '') <> 'APPROVED' AND GiaMinVND IS NOT NULL AND GiaMaxVND IS NOT NULL AND GiaMinVND = GiaMaxVND");
            await ExecuteAsync("UPDATE DuLieuThuThap SET GiaMinVND = NULL, GiaMaxVND = NULL WHERE COALESCE(TrangThaiXuLy, '') <> 'APPROVED' AND GiaRaoVND IS NOT NULL AND TRIM(GiaRaoVND) <> '' AND GiaMinVND IS NOT NULL");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS SaleWatchChannel (
                    Id BIGINT AUTO_INCREMENT PRIMARY KEY,
                    OwnerUserId BIGINT NOT NULL,
                    ChannelName VARCHAR(200) NOT NULL,
                    Platform VARCHAR(30) NOT NULL DEFAULT 'FACEBOOK',
                    ChannelUrl VARCHAR(1000) NOT NULL,
                    WatchMode VARCHAR(20) NOT NULL DEFAULT 'BOTH',
                    Keywords VARCHAR(500) NULL,
                    IntervalMinutes INT NOT NULL DEFAULT 60,
                    MaxPostsPerScan INT NOT NULL DEFAULT 10,
                    IsActive BOOLEAN NOT NULL DEFAULT TRUE,
                    NotifyByEmail BOOLEAN NOT NULL DEFAULT TRUE,
                    LastScanAtUtc DATETIME NULL,
                    NextScanAtUtc DATETIME NULL,
                    LastStatus VARCHAR(40) NULL,
                    LastSummary VARCHAR(500) NULL,
                    CreatedAtUtc DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    INDEX IX_SaleWatchChannel_Owner_Active (OwnerUserId, IsActive),
                    CONSTRAINT FK_SaleWatchChannel_NguoiDung FOREIGN KEY (OwnerUserId) REFERENCES NguoiDung(MaNguoiDung)
                )");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS SocialCommentLead (
                    Id BIGINT AUTO_INCREMENT PRIMARY KEY,
                    ChannelId BIGINT NULL,
                    OwnerUserId BIGINT NOT NULL,
                    SourcePlatform VARCHAR(30) NOT NULL DEFAULT 'FACEBOOK',
                    CaptureMethod VARCHAR(30) NOT NULL DEFAULT 'PLAYWRIGHT',
                    PostUrl VARCHAR(1000) NOT NULL,
                    PostTitle VARCHAR(500) NULL,
                    CommenterName VARCHAR(200) NOT NULL,
                    CommenterUid VARCHAR(120) NULL,
                    CommenterProfileUrl VARCHAR(1000) NULL,
                    CommentText VARCHAR(2000) NOT NULL,
                    PhoneNumber VARCHAR(30) NULL,
                    IntentScore DECIMAL(5, 2) NOT NULL DEFAULT 0,
                    IntentReasons VARCHAR(300) NULL,
                    DedupeHash VARCHAR(64) NOT NULL,
                    Status VARCHAR(20) NOT NULL DEFAULT 'NEW',
                    Notes VARCHAR(500) NULL,
                    NotifiedAtUtc DATETIME NULL,
                    CreatedAtUtc DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    UNIQUE INDEX UX_SocialCommentLead_Owner_DedupeHash (OwnerUserId, DedupeHash),
                    INDEX IX_SocialCommentLead_Owner_Created (OwnerUserId, CreatedAtUtc),
                    CONSTRAINT FK_SocialCommentLead_SaleWatchChannel FOREIGN KEY (ChannelId) REFERENCES SaleWatchChannel(Id) ON DELETE SET NULL,
                    CONSTRAINT FK_SocialCommentLead_NguoiDung FOREIGN KEY (OwnerUserId) REFERENCES NguoiDung(MaNguoiDung)
                )");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS SaleRadarScanLog (
                    Id BIGINT AUTO_INCREMENT PRIMARY KEY,
                    OwnerUserId BIGINT NOT NULL,
                    ChannelId BIGINT NULL,
                    TriggerType VARCHAR(30) NOT NULL DEFAULT 'MANUAL',
                    Status VARCHAR(30) NOT NULL DEFAULT 'COMPLETED',
                    PostsScanned INT NOT NULL DEFAULT 0,
                    CommentsDiscovered INT NOT NULL DEFAULT 0,
                    LeadsInserted INT NOT NULL DEFAULT 0,
                    DuplicateCount INT NOT NULL DEFAULT 0,
                    FilteredOutCount INT NOT NULL DEFAULT 0,
                    Summary VARCHAR(500) NULL,
                    CreatedAtUtc DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    INDEX IX_SaleRadarScanLog_Owner_Created (OwnerUserId, CreatedAtUtc),
                    CONSTRAINT FK_SaleRadarScanLog_SaleWatchChannel FOREIGN KEY (ChannelId) REFERENCES SaleWatchChannel(Id) ON DELETE SET NULL,
                    CONSTRAINT FK_SaleRadarScanLog_NguoiDung FOREIGN KEY (OwnerUserId) REFERENCES NguoiDung(MaNguoiDung)
                )");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS UserExtensionApiKey (
                    Id BIGINT AUTO_INCREMENT PRIMARY KEY,
                    UserId BIGINT NOT NULL,
                    KeyHash VARCHAR(64) NOT NULL,
                    KeyPrefix VARCHAR(20) NOT NULL,
                    KeyCiphertext VARCHAR(500) NOT NULL,
                    CreatedAtUtc DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    LastUsedAtUtc DATETIME NULL,
                    UNIQUE INDEX UX_UserExtensionApiKey_UserId (UserId),
                    UNIQUE INDEX UX_UserExtensionApiKey_KeyHash (KeyHash),
                    CONSTRAINT FK_UserExtensionApiKey_NguoiDung FOREIGN KEY (UserId) REFERENCES NguoiDung(MaNguoiDung)
                )");

            await ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS SaleDealReferral (
                    Id BIGINT AUTO_INCREMENT PRIMARY KEY,
                    DealCode VARCHAR(24) NOT NULL,
                    BrokerUserId BIGINT NOT NULL,
                    PairDedupeKey VARCHAR(160) NOT NULL,
                    UnlockFeePoints DECIMAL(18, 2) NOT NULL DEFAULT 0,
                    WalletTransactionId BIGINT NULL,
                    DemandKey VARCHAR(80) NOT NULL,
                    LeadId BIGINT NULL,
                    DemandSourceDataId BIGINT NULL,
                    BuyerName VARCHAR(200) NOT NULL,
                    BuyerPhone VARCHAR(30) NULL,
                    BuyerBudgetDisplay VARCHAR(150) NULL,
                    BuyerNeedSummary VARCHAR(1000) NULL,
                    CompetitorChannelName VARCHAR(200) NULL,
                    CompetitorPostTitle VARCHAR(500) NULL,
                    OfferKey VARCHAR(80) NOT NULL,
                    ListingId BIGINT NULL,
                    OfferSourceDataId BIGINT NULL,
                    OfferTitle VARCHAR(500) NOT NULL,
                    PropertyType VARCHAR(100) NULL,
                    TransactionType VARCHAR(20) NOT NULL DEFAULT 'BAN',
                    Ward VARCHAR(150) NULL,
                    District VARCHAR(150) NULL,
                    Province VARCHAR(150) NULL,
                    AreaM2 DECIMAL(12, 2) NULL,
                    AskingPriceVnd DECIMAL(18, 2) NULL,
                    AskingPriceDisplay VARCHAR(150) NULL,
                    AiDiffPercent DOUBLE NULL,
                    SellerName VARCHAR(200) NULL,
                    SellerPhone VARCHAR(30) NULL,
                    OriginalOfferUrl VARCHAR(1000) NULL,
                    CommissionPercent DECIMAL(5, 2) NOT NULL DEFAULT 2.00,
                    BuyerPitchText VARCHAR(2500) NULL,
                    SellerPitchText VARCHAR(2500) NULL,
                    SellerConfirmedAtUtc DATETIME NULL,
                    SellerConfirmedPhoneLast4 VARCHAR(10) NULL,
                    SellerConfirmedIp VARCHAR(64) NULL,
                    SellerCommitmentNote VARCHAR(500) NULL,
                    BuyerConfirmedAtUtc DATETIME NULL,
                    BuyerConfirmedPhoneLast4 VARCHAR(10) NULL,
                    BuyerConfirmedIp VARCHAR(64) NULL,
                    ScheduledViewingAtUtc DATETIME NULL,
                    BuyerConfirmNote VARCHAR(500) NULL,
                    Status VARCHAR(30) NOT NULL DEFAULT 'UNLOCKED',
                    CreatedAtUtc DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    UpdatedAtUtc DATETIME NULL,
                    UNIQUE INDEX UX_SaleDealReferral_DealCode (DealCode),
                    UNIQUE INDEX UX_SaleDealReferral_Broker_Pair (BrokerUserId, PairDedupeKey),
                    INDEX IX_SaleDealReferral_Broker_Created (BrokerUserId, CreatedAtUtc),
                    CONSTRAINT FK_SaleDealReferral_NguoiDung FOREIGN KEY (BrokerUserId) REFERENCES NguoiDung(MaNguoiDung)
                )");

            await ExecuteAsync("INSERT IGNORE INTO SocialBotSchemaVersions (Version) VALUES ('007-crawl-notify')");
            await ExecuteAsync("INSERT IGNORE INTO SocialBotSchemaVersions (Version) VALUES ('008-sale-radar')");
            await ExecuteAsync("INSERT IGNORE INTO SocialBotSchemaVersions (Version) VALUES ('009-deal-unlock')");
        }

        await EnsureColumnAsync("SocialCommentLead", "ViewingAtUtc", "datetime NULL", "datetime2 NULL");
        await EnsureColumnAsync("SocialCommentLead", "CommissionPercent", "decimal(5, 2) NULL", "decimal(5, 2) NULL");
        await EnsureColumnAsync("SocialCommentLead", "EstimatedDealValueVnd", "decimal(18, 2) NULL", "decimal(18, 2) NULL");
        await EnsureColumnAsync("SocialCommentLead", "LastContactedAtUtc", "datetime NULL", "datetime2 NULL");

        if (isSqlServer && await TableExistsAsync("DuLieuThuThap") && !await IndexExistsAsync("DuLieuThuThap", "IX_DuLieuThuThap_SaleRadar_Feed"))
        {
            await ExecuteAsync(@"
                CREATE INDEX IX_DuLieuThuThap_SaleRadar_Feed
                ON dbo.DuLieuThuThap (LoaiNoiDungDaDuyet, TrangThaiXuLy, MaDuLieu DESC)
                INCLUDE (NgayDangNguon, NgayThuThap)");
        }

        await transaction.CommitAsync();

        await EnsurePropertyTypesAsync(db);
        await BackfillPriceRangesAsync(db);
        await RepairTikTokSnowflakeDatesAsync(db);
    }

    private static async Task RepairTikTokSnowflakeDatesAsync(NhaTotDbContext db)
    {
        var tiktokRows = await db.DuLieuThuThaps
            .Where(x => (x.Urltin != null && x.Urltin.Contains("tiktok.com"))
                || (x.MaTinNguon != null && x.MaTinNguon.Length >= 18 && x.MaTinNguon.Length <= 20))
            .ToListAsync();

        if (tiktokRows.Count == 0)
            return;

        var changed = false;
        foreach (var row in tiktokRows)
        {
            var trueUtc = Crawler.FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(row.Urltin)
                ?? Crawler.FacebookCommentScannerService.TryExtractTikTokSnowflakeUtc(row.MaTinNguon);
            if (!trueUtc.HasValue)
                continue;

            if (!row.NgayDangNguon.HasValue || Math.Abs((row.NgayDangNguon.Value - trueUtc.Value).TotalHours) > 36)
            {
                row.NgayDangNguon = trueUtc.Value;
                changed = true;
            }
        }

        if (changed)
            await db.SaveChangesAsync();
    }

    private static async Task BackfillPriceRangesAsync(NhaTotDbContext db)
    {
        var candidates = await db.DuLieuThuThaps
            .Where(x => x.TrangThaiXuLy != "APPROVED" && x.NoiDungGoc != null)
            .ToListAsync();

        var updated = false;
        foreach (var row in candidates)
        {
            var (exact, pMin, pMax) = RealEstateTextExtractor.ExtractPriceInfo(row.NoiDungGoc);
            if (exact.HasValue)
            {
                var exactStr = exact.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                if (row.GiaRaoVnd != exactStr || row.GiaMinVnd != null || row.GiaMaxVnd != null)
                {
                    row.GiaRaoVnd = exactStr;
                    row.GiaMinVnd = null;
                    row.GiaMaxVnd = null;
                    updated = true;
                }
            }
            else if (pMin.HasValue && pMax.HasValue && string.IsNullOrWhiteSpace(row.GiaRaoVnd))
            {
                if (row.GiaMinVnd != pMin || row.GiaMaxVnd != pMax)
                {
                    row.GiaMinVnd = pMin;
                    row.GiaMaxVnd = pMax;
                    updated = true;
                }
            }
        }
        if (updated)
            await db.SaveChangesAsync();
    }

    private static async Task EnsurePropertyTypesAsync(NhaTotDbContext db)
    {
        var existing = await db.LoaiBds.ToListAsync();
        var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Bán Căn hộ chung cư"] = "Căn hộ",
            ["Bán Đất nền"] = "Đất nền",
            ["Bán Nhà riêng / Biệt thự"] = "Nhà",
            ["Bán Nhà riêng"] = "Nhà",
            ["Cho thuê Nhà trọ / Căn hộ"] = "Cho thuê căn hộ"
        };

        var changed = false;
        foreach (var item in existing)
        {
            var currentName = (item.TenLoaiBds ?? "").Trim();
            if (renames.TryGetValue(currentName, out var targetName))
            {
                item.TenLoaiBds = targetName;
                item.TrangThai ??= true;
                changed = true;
            }
            else if (currentName.StartsWith("Bán ", StringComparison.OrdinalIgnoreCase))
            {
                item.TenLoaiBds = currentName[4..].Trim();
                changed = true;
            }
        }

        var requiredTypes = new (string Name, string Description)[]
        {
            ("Nhà", "Nhà ở riêng lẻ, nhà phố"),
            ("Căn hộ", "Căn hộ"),
            ("Chung cư", "Chung cư"),
            ("Đất nền", "Đất nền, đất thổ cư, đất dự án"),
            ("Biệt thự", "Biệt thự, liền kề")
        };

        foreach (var (name, desc) in requiredTypes)
        {
            var match = existing.FirstOrDefault(x => string.Equals((x.TenLoaiBds ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                var added = new LoaiBd { TenLoaiBds = name, MoTa = desc, TrangThai = true };
                db.LoaiBds.Add(added);
                existing.Add(added);
                changed = true;
            }
            else if (match.TrangThai != true)
            {
                match.TrangThai = true;
                changed = true;
            }
        }

        var rentalItems = existing
            .Where(x => (x.TenLoaiBds ?? "").Trim().StartsWith("Cho thuê", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var rentItem in rentalItems)
        {
            var id = rentItem.MaLoaiBds;
            var inUse = id > 0 && (
                await db.BatDongSans.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.LichSuDinhGias.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.MucTieuTheoDoiGias.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.NhuCauTimKiems.AnyAsync(x => x.MaLoaiBds == id) ||
                await db.DuLieuThuThaps.AnyAsync(x => x.MaLoaiBdsDaDuyet == id));

            if (inUse)
            {
                if (rentItem.TrangThai != false)
                {
                    rentItem.TrangThai = false;
                    changed = true;
                }
            }
            else
            {
                db.LoaiBds.Remove(rentItem);
                changed = true;
            }
        }

        if (changed)
            await db.SaveChangesAsync();

        // Repair legacy CP1252/UTF-8 double-encoded description rows in LichSuGiaoDich
        var legacyMojibakeTx = await db.LichSuGiaoDiches
            .Where(g => g.MoTa != null && g.MoTa.Contains("iá»"))
            .ToListAsync();
        if (legacyMojibakeTx.Count > 0)
        {
            foreach (var g in legacyMojibakeTx)
            {
                g.MoTa = g.MoTa!
                    .Replace("[Admin Ä iá» u chá»‰nh]", "[Admin Điều chỉnh]", StringComparison.Ordinal)
                    .Replace("Ä iá» u chá»‰nh", "Điều chỉnh", StringComparison.Ordinal);
            }
            await db.SaveChangesAsync();
        }
    }
}
