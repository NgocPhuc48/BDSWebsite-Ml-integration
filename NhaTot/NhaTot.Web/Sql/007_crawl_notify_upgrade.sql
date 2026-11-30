SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.SocialBotSchemaVersions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SocialBotSchemaVersions (
        Version varchar(20) NOT NULL PRIMARY KEY,
        AppliedUtc datetime2 NOT NULL CONSTRAINT DF_SocialBotSchemaVersions_AppliedUtc DEFAULT(SYSUTCDATETIME())
    );
END;
GO

IF OBJECT_ID(N'dbo.LichCaoDuLieu', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LichCaoDuLieu (
        Id int NOT NULL PRIMARY KEY,
        Enabled bit NOT NULL CONSTRAINT DF_LichCaoDuLieu_Enabled DEFAULT(0),
        IntervalMinutes int NOT NULL CONSTRAINT DF_LichCaoDuLieu_Interval DEFAULT(60),
        CooldownMinutes int NOT NULL CONSTRAINT DF_LichCaoDuLieu_Cooldown DEFAULT(15),
        PostsPerSource int NOT NULL CONSTRAINT DF_LichCaoDuLieu_Posts DEFAULT(10),
        LookbackDays int NOT NULL CONSTRAINT DF_LichCaoDuLieu_Lookback DEFAULT(1),
        NextRunUtc datetime2 NULL,
        LastStartedUtc datetime2 NULL,
        ActiveRunId varchar(100) NULL,
        SourcesJson nvarchar(max) NULL,
        Status varchar(30) NOT NULL CONSTRAINT DF_LichCaoDuLieu_Status DEFAULT('IDLE'),
        LastMessage nvarchar(1000) NULL
    );
END;
GO

IF COL_LENGTH(N'dbo.LichCaoDuLieu', N'CooldownMinutes') IS NULL
    ALTER TABLE dbo.LichCaoDuLieu ADD CooldownMinutes int NOT NULL CONSTRAINT DF_LichCaoDuLieu_CooldownMinutes DEFAULT(15);
GO

IF OBJECT_ID(N'dbo.LichCaoDuLieus', N'U') IS NOT NULL
BEGIN
    EXEC sp_executesql N'
        INSERT INTO dbo.LichCaoDuLieu (Id, Enabled, IntervalMinutes, CooldownMinutes, PostsPerSource, LookbackDays, NextRunUtc, LastStartedUtc, ActiveRunId, SourcesJson, Status, LastMessage)
        SELECT s.Id, s.Enabled, s.IntervalMinutes, 15, s.PostsPerSource, s.LookbackDays, s.NextRunUtc, s.LastStartedUtc,
               LEFT(s.ActiveRunId, 100), s.SourcesJson, LEFT(ISNULL(s.Status, ''IDLE''), 30), LEFT(s.LastMessage, 1000)
        FROM dbo.LichCaoDuLieus s
        WHERE NOT EXISTS (SELECT 1 FROM dbo.LichCaoDuLieu d WHERE d.Id = s.Id);

        UPDATE d
        SET d.Enabled = s.Enabled,
            d.IntervalMinutes = s.IntervalMinutes,
            d.PostsPerSource = s.PostsPerSource,
            d.LookbackDays = s.LookbackDays,
            d.NextRunUtc = COALESCE(d.NextRunUtc, s.NextRunUtc),
            d.LastStartedUtc = COALESCE(d.LastStartedUtc, s.LastStartedUtc),
            d.ActiveRunId = COALESCE(d.ActiveRunId, LEFT(s.ActiveRunId, 100)),
            d.SourcesJson = COALESCE(d.SourcesJson, s.SourcesJson),
            d.Status = LEFT(ISNULL(s.Status, ''IDLE''), 30),
            d.LastMessage = LEFT(s.LastMessage, 1000)
        FROM dbo.LichCaoDuLieu d
        INNER JOIN dbo.LichCaoDuLieus s ON s.Id = d.Id
        WHERE d.Id = 1 AND d.Status = ''IDLE'' AND d.LastMessage IS NULL
          AND (s.LastMessage IS NOT NULL OR ISNULL(s.Status, ''IDLE'') <> ''IDLE'');

        DROP TABLE dbo.LichCaoDuLieus;';
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.LichCaoDuLieu WHERE Id = 1)
    INSERT INTO dbo.LichCaoDuLieu (Id, Enabled, IntervalMinutes, CooldownMinutes, PostsPerSource, LookbackDays, Status)
    VALUES (1, 0, 60, 15, 10, 1, 'IDLE');
GO

IF COL_LENGTH(N'dbo.LichCaoDuLieu', N'EncryptedApifyToken') IS NOT NULL
BEGIN
    EXEC sp_executesql N'
        UPDATE dbo.LichCaoDuLieu
        SET Enabled = 0,
            Status = ''DISABLED_LEGACY'',
            ActiveRunId = NULL,
            SourcesJson = NULL,
            EncryptedApifyToken = NULL,
            LastMessage = N''Lịch thu thập Apify cũ đã được chuyển sang trạng thái ngừng khi nâng cấp. Vui lòng cấu hình nguồn web công khai trước khi bật lại.''
        WHERE EncryptedApifyToken IS NOT NULL;';
END;
GO

UPDATE dbo.LichCaoDuLieu
SET Enabled = 0,
    Status = 'DISABLED_LEGACY',
    ActiveRunId = NULL,
    SourcesJson = NULL,
    LastMessage = N'Lịch thu thập Apify cũ đã được chuyển sang trạng thái ngừng khi nâng cấp. Vui lòng cấu hình nguồn web công khai trước khi bật lại.'
WHERE Status IN ('CONFIG_ERROR', 'START_UNKNOWN', 'STARTING')
  AND (LastMessage LIKE N'%Apify%' OR SourcesJson LIKE N'%facebook.com%');
GO

UPDATE dbo.LichCaoDuLieu
SET Enabled = 0,
    Status = 'DISABLED_LEGACY',
    ActiveRunId = NULL,
    SourcesJson = NULL,
    LastMessage = N'Lịch thu thập Apify cũ đã được chuyển sang trạng thái ngừng khi nâng cấp. Vui lòng cấu hình nguồn web công khai trước khi bật lại.'
WHERE Enabled = 1
  AND (SourcesJson LIKE N'%facebook.com%'
       OR NOT EXISTS (SELECT 1 FROM dbo.NguonDuLieu WHERE TrangThai = 'ACTIVE' AND (DiaChiWebsite IS NULL OR DiaChiWebsite NOT LIKE N'%facebook.com%')));
GO

IF OBJECT_ID(N'dbo.GoiDichVuNguoiDung', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.GoiDichVuNguoiDung (
        MaGoiNguoiDung bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
        MaNguoiDung bigint NOT NULL,
        MaGoi varchar(20) NOT NULL CONSTRAINT DF_GoiDichVuNguoiDung_MaGoi DEFAULT('FREE'),
        TrangThai varchar(20) NOT NULL CONSTRAINT DF_GoiDichVuNguoiDung_TrangThai DEFAULT('ACTIVE'),
        TuDongGiaHan bit NOT NULL CONSTRAINT DF_GoiDichVuNguoiDung_TuDongGiaHan DEFAULT(1),
        GiaVnd decimal(18, 2) NOT NULL CONSTRAINT DF_GoiDichVuNguoiDung_GiaVnd DEFAULT(0),
        NgayBatDau datetime2 NOT NULL,
        NgayHetHan datetime2 NULL,
        NgayTao datetime2 NOT NULL,
        NgayCapNhat datetime2 NULL,
        CONSTRAINT FK_GoiDichVuNguoiDung_NguoiDung FOREIGN KEY (MaNguoiDung) REFERENCES dbo.NguoiDung(MaNguoiDung)
    );
END;
GO

IF OBJECT_ID(N'dbo.CrawlRuns', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CrawlRuns (
        Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
        SourceId int NULL,
        TriggerType varchar(30) NOT NULL CONSTRAINT DF_CrawlRuns_TriggerType DEFAULT('SCHEDULED'),
        Status varchar(30) NOT NULL CONSTRAINT DF_CrawlRuns_Status DEFAULT('RUNNING'),
        StopReason nvarchar(1000) NULL,
        DiscoveredCount int NOT NULL CONSTRAINT DF_CrawlRuns_DiscoveredCount DEFAULT(0),
        InsertedCount int NOT NULL CONSTRAINT DF_CrawlRuns_InsertedCount DEFAULT(0),
        UpdatedCount int NOT NULL CONSTRAINT DF_CrawlRuns_UpdatedCount DEFAULT(0),
        DuplicateCount int NOT NULL CONSTRAINT DF_CrawlRuns_DuplicateCount DEFAULT(0),
        ErrorCount int NOT NULL CONSTRAINT DF_CrawlRuns_ErrorCount DEFAULT(0),
        UserSharedCount int NOT NULL CONSTRAINT DF_CrawlRuns_UserSharedCount DEFAULT(0),
        StartedAtUtc datetime2 NOT NULL CONSTRAINT DF_CrawlRuns_StartedAtUtc DEFAULT(SYSUTCDATETIME()),
        CompletedAtUtc datetime2 NULL,
        CONSTRAINT FK_CrawlRuns_NguonDuLieu FOREIGN KEY (SourceId) REFERENCES dbo.NguonDuLieu(MaNguon)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CrawlRuns_SourceId_StartedAtUtc' AND object_id = OBJECT_ID(N'dbo.CrawlRuns'))
    CREATE INDEX IX_CrawlRuns_SourceId_StartedAtUtc ON dbo.CrawlRuns(SourceId, StartedAtUtc);
GO

IF OBJECT_ID(N'dbo.CrawlJobs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CrawlJobs (
        Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
        CooldownKey varchar(120) NOT NULL,
        ProvinceId int NULL,
        WardId int NULL,
        PropertyTypeId int NULL,
        TransactionType varchar(20) NOT NULL,
        Status varchar(30) NOT NULL CONSTRAINT DF_CrawlJobs_Status DEFAULT('PENDING'),
        TriggeredByUserId bigint NULL,
        TargetId bigint NULL,
        SharedRequestCount int NOT NULL CONSTRAINT DF_CrawlJobs_SharedRequestCount DEFAULT(1),
        CrawlRunId bigint NULL,
        CooldownUntilUtc datetime2 NOT NULL,
        CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_CrawlJobs_CreatedAtUtc DEFAULT(SYSUTCDATETIME()),
        StartedAtUtc datetime2 NULL,
        CompletedAtUtc datetime2 NULL,
        ErrorMessage nvarchar(1000) NULL,
        CONSTRAINT FK_CrawlJobs_TinhThanh FOREIGN KEY (ProvinceId) REFERENCES dbo.TinhThanh(MaTinh),
        CONSTRAINT FK_CrawlJobs_PhuongXa FOREIGN KEY (WardId) REFERENCES dbo.PhuongXa(MaPhuongXa),
        CONSTRAINT FK_CrawlJobs_LoaiBDS FOREIGN KEY (PropertyTypeId) REFERENCES dbo.LoaiBDS(MaLoaiBDS),
        CONSTRAINT FK_CrawlJobs_NguoiDung FOREIGN KEY (TriggeredByUserId) REFERENCES dbo.NguoiDung(MaNguoiDung),
        CONSTRAINT FK_CrawlJobs_MucTieuTheoDoiGia FOREIGN KEY (TargetId) REFERENCES dbo.MucTieuTheoDoiGia(MaMucTieu),
        CONSTRAINT FK_CrawlJobs_CrawlRuns FOREIGN KEY (CrawlRunId) REFERENCES dbo.CrawlRuns(Id)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CrawlJobs_Status_CreatedAtUtc' AND object_id = OBJECT_ID(N'dbo.CrawlJobs'))
    CREATE INDEX IX_CrawlJobs_Status_CreatedAtUtc ON dbo.CrawlJobs(Status, CreatedAtUtc);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CrawlJobs_CooldownKey_CooldownUntilUtc' AND object_id = OBJECT_ID(N'dbo.CrawlJobs'))
    CREATE INDEX IX_CrawlJobs_CooldownKey_CooldownUntilUtc ON dbo.CrawlJobs(CooldownKey, CooldownUntilUtc);
GO

IF OBJECT_ID(N'dbo.MatchResults', N'U') IS NULL
BEGIN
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
        CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_MatchResults_CreatedAtUtc DEFAULT(SYSUTCDATETIME()),
        CONSTRAINT FK_MatchResults_NguoiDung FOREIGN KEY (RecipientUserId) REFERENCES dbo.NguoiDung(MaNguoiDung),
        CONSTRAINT FK_MatchResults_MucTieuTheoDoiGia FOREIGN KEY (TargetId) REFERENCES dbo.MucTieuTheoDoiGia(MaMucTieu),
        CONSTRAINT FK_MatchResults_TinDang FOREIGN KEY (ListingId) REFERENCES dbo.TinDang(MaTin),
        CONSTRAINT FK_MatchResults_DuLieuThuThap FOREIGN KEY (SourceDataId) REFERENCES dbo.DuLieuThuThap(MaDuLieu),
        CONSTRAINT FK_MatchResults_LeadKhachHangNhuCau FOREIGN KEY (LeadId) REFERENCES dbo.LeadKhachHangNhuCau(MaLead)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_MatchResults_DedupeKey' AND object_id = OBJECT_ID(N'dbo.MatchResults'))
    CREATE UNIQUE INDEX UX_MatchResults_DedupeKey ON dbo.MatchResults(DedupeKey);
GO

IF OBJECT_ID(N'dbo.EmailOutbox', N'U') IS NULL
BEGIN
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
        Status varchar(30) NOT NULL CONSTRAINT DF_EmailOutbox_Status DEFAULT('PENDING'),
        AttemptCount int NOT NULL CONSTRAINT DF_EmailOutbox_AttemptCount DEFAULT(0),
        MaxAttempts int NOT NULL CONSTRAINT DF_EmailOutbox_MaxAttempts DEFAULT(5),
        NextAttemptAtUtc datetime2 NULL,
        LockedBy varchar(100) NULL,
        LockedAtUtc datetime2 NULL,
        SmtpAcceptedAtUtc datetime2 NULL,
        LastError nvarchar(1000) NULL,
        CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_EmailOutbox_CreatedAtUtc DEFAULT(SYSUTCDATETIME()),
        SentAtUtc datetime2 NULL,
        CONSTRAINT FK_EmailOutbox_MatchResults FOREIGN KEY (MatchResultId) REFERENCES dbo.MatchResults(Id),
        CONSTRAINT FK_EmailOutbox_NguoiDung FOREIGN KEY (RecipientUserId) REFERENCES dbo.NguoiDung(MaNguoiDung)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_EmailOutbox_IdempotencyKey' AND object_id = OBJECT_ID(N'dbo.EmailOutbox'))
    CREATE UNIQUE INDEX UX_EmailOutbox_IdempotencyKey ON dbo.EmailOutbox(IdempotencyKey);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EmailOutbox_Status_NextAttemptAtUtc' AND object_id = OBJECT_ID(N'dbo.EmailOutbox'))
    CREATE INDEX IX_EmailOutbox_Status_NextAttemptAtUtc ON dbo.EmailOutbox(Status, NextAttemptAtUtc);
GO

IF COL_LENGTH(N'dbo.NguonDuLieu', N'AllowedDomains') IS NULL
    ALTER TABLE dbo.NguonDuLieu ADD AllowedDomains nvarchar(1000) NULL;
IF COL_LENGTH(N'dbo.NguonDuLieu', N'SourceType') IS NULL
    ALTER TABLE dbo.NguonDuLieu ADD SourceType varchar(30) NULL;
IF COL_LENGTH(N'dbo.NguonDuLieu', N'ParserConfigJson') IS NULL
    ALTER TABLE dbo.NguonDuLieu ADD ParserConfigJson nvarchar(max) NULL;
IF COL_LENGTH(N'dbo.NguonDuLieu', N'MinRequestIntervalSeconds') IS NULL
    ALTER TABLE dbo.NguonDuLieu ADD MinRequestIntervalSeconds int NOT NULL CONSTRAINT DF_NguonDuLieu_MinReqInterval DEFAULT(5);
IF COL_LENGTH(N'dbo.NguonDuLieu', N'LastCrawledAtUtc') IS NULL
    ALTER TABLE dbo.NguonDuLieu ADD LastCrawledAtUtc datetime2 NULL;
IF COL_LENGTH(N'dbo.NguonDuLieu', N'LastError') IS NULL
    ALTER TABLE dbo.NguonDuLieu ADD LastError nvarchar(1000) NULL;
GO

IF COL_LENGTH(N'dbo.DuLieuThuThap', N'NoiDungGoc') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD NoiDungGoc nvarchar(max) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'DuLieuGocJson') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD DuLieuGocJson nvarchar(max) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'MaLoaiBdsDaDuyet') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD MaLoaiBdsDaDuyet int NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'MaPhuongXaDaDuyet') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD MaPhuongXaDaDuyet int NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'LoaiGiaoDichDaDuyet') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD LoaiGiaoDichDaDuyet varchar(30) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'LoaiNoiDungDaDuyet') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD LoaiNoiDungDaDuyet varchar(30) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'GiaRaoVND') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD GiaRaoVND nvarchar(200) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'GiaMinVND') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD GiaMinVND decimal(18, 2) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'GiaMaxVND') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD GiaMaxVND decimal(18, 2) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'LastPriceChangeAtUtc') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD LastPriceChangeAtUtc datetime2 NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'PreviousGiaRaoVND') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD PreviousGiaRaoVND nvarchar(200) NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'CrawlRunId') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD CrawlRunId bigint NULL;
IF COL_LENGTH(N'dbo.DuLieuThuThap', N'CanonicalUrlHash') IS NULL
    ALTER TABLE dbo.DuLieuThuThap ADD CanonicalUrlHash char(64) NULL;
GO

IF EXISTS (
    SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = 'DuLieuThuThap' AND COLUMN_NAME = 'GiaRaoVND' AND DATA_TYPE <> 'nvarchar'
)
    ALTER TABLE dbo.DuLieuThuThap ALTER COLUMN GiaRaoVND nvarchar(200) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DuLieuThuThap_CrawlRuns')
    ALTER TABLE dbo.DuLieuThuThap ADD CONSTRAINT FK_DuLieuThuThap_CrawlRuns FOREIGN KEY (CrawlRunId) REFERENCES dbo.CrawlRuns(Id);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DuLieuThuThap_Hash' AND object_id = OBJECT_ID(N'dbo.DuLieuThuThap'))
   AND NOT EXISTS (SELECT HashNoiDung FROM dbo.DuLieuThuThap WHERE HashNoiDung IS NOT NULL GROUP BY HashNoiDung HAVING COUNT(*) > 1)
    CREATE UNIQUE INDEX UX_DuLieuThuThap_Hash ON dbo.DuLieuThuThap(HashNoiDung) WHERE HashNoiDung IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DuLieuThuThap_SourcePost' AND object_id = OBJECT_ID(N'dbo.DuLieuThuThap'))
   AND NOT EXISTS (SELECT MaNguon, MaTinNguon FROM dbo.DuLieuThuThap WHERE MaNguon IS NOT NULL AND MaTinNguon IS NOT NULL GROUP BY MaNguon, MaTinNguon HAVING COUNT(*) > 1)
    CREATE UNIQUE INDEX UX_DuLieuThuThap_SourcePost ON dbo.DuLieuThuThap(MaNguon, MaTinNguon) WHERE MaNguon IS NOT NULL AND MaTinNguon IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DuLieuThuThap_SourceUrlHash' AND object_id = OBJECT_ID(N'dbo.DuLieuThuThap'))
   AND NOT EXISTS (SELECT MaNguon, CanonicalUrlHash FROM dbo.DuLieuThuThap WHERE MaNguon IS NOT NULL AND CanonicalUrlHash IS NOT NULL GROUP BY MaNguon, CanonicalUrlHash HAVING COUNT(*) > 1)
    CREATE UNIQUE INDEX UX_DuLieuThuThap_SourceUrlHash ON dbo.DuLieuThuThap(MaNguon, CanonicalUrlHash) WHERE MaNguon IS NOT NULL AND CanonicalUrlHash IS NOT NULL;
GO

IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'MaLoaiBDS') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD MaLoaiBDS int NULL;
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'MaTinh') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD MaTinh int NULL;
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'MaQuanHuyen') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD MaQuanHuyen int NULL;
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'NganSachMinVND') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD NganSachMinVND decimal(18, 2) NULL;
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'NganSachMaxVND') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD NganSachMaxVND decimal(18, 2) NULL;
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'DienTichMin') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD DienTichMin decimal(12, 2) NULL;
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'DienTichMax') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD DienTichMax decimal(12, 2) NULL;
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'AllowContactShare') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD AllowContactShare bit NOT NULL CONSTRAINT DF_LeadKhachHangNhuCau_AllowContactShare DEFAULT(0);
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'ApprovalStatus') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD ApprovalStatus varchar(20) NOT NULL CONSTRAINT DF_LeadKhachHangNhuCau_ApprovalStatus DEFAULT('PENDING');
IF COL_LENGTH(N'dbo.LeadKhachHangNhuCau', N'CreatedByUserId') IS NULL
    ALTER TABLE dbo.LeadKhachHangNhuCau ADD CreatedByUserId bigint NULL;
GO

IF COL_LENGTH(N'dbo.MucTieuTheoDoiGia', N'EmailNotificationsEnabled') IS NULL
    ALTER TABLE dbo.MucTieuTheoDoiGia ADD EmailNotificationsEnabled bit NOT NULL CONSTRAINT DF_MucTieuTheoDoiGia_EmailEnabled DEFAULT(0);
GO

IF COL_LENGTH(N'dbo.TinDang', N'ReceiveDemandNotifications') IS NULL
    ALTER TABLE dbo.TinDang ADD ReceiveDemandNotifications bit NOT NULL CONSTRAINT DF_TinDang_ReceiveDemand DEFAULT(0);
IF COL_LENGTH(N'dbo.TinDang', N'ClosedAtUtc') IS NULL
    ALTER TABLE dbo.TinDang ADD ClosedAtUtc datetime2 NULL;
GO

IF COL_LENGTH(N'dbo.NguoiDung', N'EmailNotificationsEnabled') IS NULL
    ALTER TABLE dbo.NguoiDung ADD EmailNotificationsEnabled bit NOT NULL CONSTRAINT DF_NguoiDung_EmailEnabled DEFAULT(0);
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SocialBotSchemaVersions WHERE Version = '007-crawl-notify')
    INSERT INTO dbo.SocialBotSchemaVersions (Version) VALUES ('007-crawl-notify');
GO
