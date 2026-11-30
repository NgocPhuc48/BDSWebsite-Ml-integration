using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace CrawlNotifyE2EChecks.Drivers;

public sealed record CatalogIds(
    int NgheAnTinhId,
    int HaTinhTinhId,
    int TpVinhQuanHuyenId,
    int CuaLoQuanHuyenId,
    int TpHaTinhQuanHuyenId,
    int HungDungPhuongXaId,
    int HungBinhPhuongXaId,
    int CuaLoPhuongXaId,
    int HaTinhWardPhuongXaId,
    int DatNenLoaiBdsId,
    int NhaLoaiBdsId,
    int CanHoLoaiBdsId);

public sealed record CrawlRunRow(
    long Id,
    int? SourceId,
    string TriggerType,
    string Status,
    string? StopReason,
    int DiscoveredCount,
    int InsertedCount,
    int UpdatedCount,
    int DuplicateCount,
    int ErrorCount,
    int UserSharedCount,
    DateTime StartedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record CrawlJobRow(
    long Id,
    string CooldownKey,
    int? ProvinceId,
    int? WardId,
    int? PropertyTypeId,
    string TransactionType,
    string Status,
    long? TriggeredByUserId,
    long? TargetId,
    int SharedRequestCount,
    long? CrawlRunId,
    DateTime? CooldownUntilUtc,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record MatchResultRow(
    long Id,
    string RecipientType,
    long RecipientUserId,
    long? TargetId,
    long? ListingId,
    long? SourceDataId,
    long? LeadId,
    decimal SimilarityScore,
    decimal? MatchedPriceVnd,
    string? MatchReasons,
    string? TargetUrl,
    string? SourceUrl,
    DateTime? SourceReceivedAtUtc,
    DateTime? ApprovedAtUtc,
    DateTime CreatedAtUtc);

public sealed record EmailOutboxRow(
    long Id,
    long MatchResultId,
    string IdempotencyKey,
    string RecipientType,
    long RecipientUserId,
    string RecipientEmail,
    string Subject,
    string? BodyHtml,
    string? MessageId,
    string Status,
    int AttemptCount,
    int MaxAttempts,
    string? LockedBy,
    DateTime? LockedAtUtc,
    string? LastError,
    DateTime CreatedAtUtc,
    DateTime? SentAtUtc);

public sealed record LifecycleDeltas(
    double? SourceToApproveMs,
    double? ApproveToMatchMs,
    double? MatchToSentMs,
    double? SentToSinkMs,
    double? TotalEndToEndMs);

public sealed record RawPostExtractionRow(
    long MaDuLieu,
    string? LoaiNoiDungDaDuyet,
    string? LoaiGiaoDichDaDuyet,
    string? TinhNguon,
    string? PhuongXaNguon,
    int? MaPhuongXaDaDuyet,
    string? DuLieuGocJson,
    IReadOnlyList<string> HistoryDetails);

public sealed class SqlTestHarness
{
    private readonly string _connectionString;
    private readonly PasswordHasher<string> _passwordHasher = new();

    public SqlTestHarness(string connectionString)
    {
        _connectionString = connectionString;
    }

    public string DatabaseName => new SqlConnectionStringBuilder(_connectionString).InitialCatalog;

    public void EnsureIsolatedTestDatabase()
    {
        var builder = new SqlConnectionStringBuilder(_connectionString);
        var db = builder.InitialCatalog?.Trim();
        if (string.IsNullOrWhiteSpace(db)
            || string.Equals(db, "NhaTot", StringComparison.OrdinalIgnoreCase)
            || string.Equals(db, "master", StringComparison.OrdinalIgnoreCase)
            || string.Equals(db, "tempdb", StringComparison.OrdinalIgnoreCase)
            || string.Equals(db, "model", StringComparison.OrdinalIgnoreCase)
            || string.Equals(db, "msdb", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(builder.AttachDBFilename))
        {
            throw new InvalidOperationException(
                $"Safety guard blocked write operation against disallowed database '{db ?? "<empty>"}' (or non-empty AttachDBFilename). Point --connection-string to an isolated test DB (e.g. NhaTot_E2E_Test, NhaTot_FreshTest, NhaTot_UpgradeTest).");
        }
    }

    public async Task<SqlConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    public async Task<bool> TableExistsAsync(string tableName, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT COUNT(1) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = @name", conn);
        cmd.Parameters.AddWithValue("@name", tableName);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0;
    }

    public async Task<bool> ColumnExistsAsync(string tableName, string columnName, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT COUNT(1) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @t AND COLUMN_NAME = @c", conn);
        cmd.Parameters.AddWithValue("@t", tableName);
        cmd.Parameters.AddWithValue("@c", columnName);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0;
    }

    public async Task<string?> GetColumnDataTypeAsync(string tableName, string columnName, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT DATA_TYPE + CASE WHEN CHARACTER_MAXIMUM_LENGTH IS NOT NULL THEN '(' + CAST(CHARACTER_MAXIMUM_LENGTH AS varchar(10)) + ')' ELSE '' END " +
            "FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @t AND COLUMN_NAME = @c", conn);
        cmd.Parameters.AddWithValue("@t", tableName);
        cmd.Parameters.AddWithValue("@c", columnName);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result == DBNull.Value ? null : result?.ToString();
    }

    public async Task<T?> QueryScalarAsync<T>(string sql, CancellationToken ct = default, params (string Name, object? Value)[] parameters)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(sql, conn);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        var raw = await cmd.ExecuteScalarAsync(ct);
        if (raw is null || raw == DBNull.Value)
        {
            return default;
        }
        return (T)Convert.ChangeType(raw, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), CultureInfo.InvariantCulture);
    }

    public async Task<int> ExecuteNonQueryAsync(string sql, CancellationToken ct = default, params (string Name, object? Value)[] parameters)
    {
        EnsureIsolatedTestDatabase();
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(sql, conn);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<CatalogIds> ResolveCatalogAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);

        var tinhs = await LoadLookupAsync(conn, "SELECT MaTinh, TenTinh, CAST(NULL AS int) FROM TinhThanh", ct);
        var huyens = await LoadLookupAsync(conn, "SELECT MaQuanHuyen, TenQuanHuyen, MaTinh FROM QuanHuyen", ct);
        var phungs = await LoadLookupAsync(conn, "SELECT MaPhuongXa, TenPhuongXa, MaQuanHuyen FROM PhuongXa", ct);
        var loais = await LoadLookupAsync(conn, "SELECT MaLoaiBDS, TenLoaiBDS, CAST(NULL AS int) FROM LoaiBDS", ct);

        int ngheAnId = FindByTokens(tinhs, null, "nghe an")
            ?? throw new InvalidOperationException("Could not resolve TinhThanh 'Nghệ An'.");
        int haTinhId = FindByTokens(tinhs, null, "ha tinh")
            ?? throw new InvalidOperationException("Could not resolve TinhThanh 'Hà Tĩnh'.");

        int vinhId = FindByTokens(huyens, ngheAnId, "vinh")
            ?? huyens.First(h => h.ParentId == ngheAnId).Id;
        int cuaLoHuyenId = FindByTokens(huyens, ngheAnId, "cua lo")
            ?? vinhId;
        int tpHaTinhId = FindByTokens(huyens, haTinhId, "ha tinh")
            ?? huyens.First(h => h.ParentId == haTinhId).Id;

        int hungDungId = FindByTokens(phungs, vinhId, "hung dung")
            ?? FindByTokens(phungs, vinhId, "truong vinh")
            ?? phungs.First(p => p.ParentId == vinhId).Id;
        int hungBinhId = FindByTokens(phungs, vinhId, "hung binh")
            ?? FindByTokens(phungs, vinhId, "thanh vinh")
            ?? hungDungId;
        int cuaLoWardId = FindByTokens(phungs, cuaLoHuyenId, "cua lo")
            ?? FindByTokens(phungs, null, "cua lo")
            ?? phungs.First(p => p.ParentId == cuaLoHuyenId).Id;
        int haTinhWardId = FindByTokens(phungs, tpHaTinhId, "thanh sen")
            ?? FindByTokens(phungs, tpHaTinhId, "dai nai")
            ?? FindByTokens(phungs, tpHaTinhId, "thach trung")
            ?? phungs.First(p => p.ParentId == tpHaTinhId).Id;

        int datNenId = FindByTokens(loais, null, "dat nen")
            ?? FindByTokens(loais, null, "dat")
            ?? loais.First().Id;
        int nhaId = FindByTokens(loais, null, "nha")
            ?? loais.First().Id;
        int canHoId = FindByTokens(loais, null, "can ho")
            ?? FindByTokens(loais, null, "chung cu")
            ?? nhaId;

        return new CatalogIds(
            ngheAnId,
            haTinhId,
            vinhId,
            cuaLoHuyenId,
            tpHaTinhId,
            hungDungId,
            hungBinhId,
            cuaLoWardId,
            haTinhWardId,
            datNenId,
            nhaId,
            canHoId);
    }

    public async Task<long> EnsureTestUserAsync(
        string email,
        string fullName,
        string phone,
        int role,
        string password,
        bool? emailNotificationsEnabled = null,
        decimal walletBalance = 0m,
        CancellationToken ct = default)
    {
        EnsureIsolatedTestDatabase();
        await using var conn = await OpenConnectionAsync(ct);

        var hasEmailOptIn = await ColumnExistsAsync("NguoiDung", "EmailNotificationsEnabled", ct);
        long? existingId = null;

        await using (var findCmd = new SqlCommand("SELECT TOP 1 MaNguoiDung FROM NguoiDung WHERE Email = @email", conn))
        {
            findCmd.Parameters.AddWithValue("@email", email);
            var obj = await findCmd.ExecuteScalarAsync(ct);
            if (obj is not null && obj != DBNull.Value)
            {
                existingId = Convert.ToInt64(obj, CultureInfo.InvariantCulture);
            }
        }

        var passwordHash = _passwordHasher.HashPassword(email, password);

        if (existingId.HasValue)
        {
            var updateSql = hasEmailOptIn && emailNotificationsEnabled.HasValue
                ? "UPDATE NguoiDung SET HoTen = @name, SoDienThoai = @phone, VaiTro = @role, HashMatKhau = @hash, TrangThai = 'ACTIVE', EmailNotificationsEnabled = @optIn WHERE MaNguoiDung = @id"
                : "UPDATE NguoiDung SET HoTen = @name, SoDienThoai = @phone, VaiTro = @role, HashMatKhau = @hash, TrangThai = 'ACTIVE' WHERE MaNguoiDung = @id";
            await using var upd = new SqlCommand(updateSql, conn);
            upd.Parameters.AddWithValue("@id", existingId.Value);
            upd.Parameters.AddWithValue("@name", fullName);
            upd.Parameters.AddWithValue("@phone", phone);
            upd.Parameters.AddWithValue("@role", role);
            upd.Parameters.AddWithValue("@hash", passwordHash);
            if (hasEmailOptIn && emailNotificationsEnabled.HasValue)
            {
                upd.Parameters.AddWithValue("@optIn", emailNotificationsEnabled.Value ? 1 : 0);
            }
            await upd.ExecuteNonQueryAsync(ct);
        }
        else
        {
            var insertSql = hasEmailOptIn
                ? "INSERT INTO NguoiDung (HoTen, Email, SoDienThoai, HashMatKhau, VaiTro, TrangThai, NgayTao, EmailNotificationsEnabled) " +
                  "OUTPUT INSERTED.MaNguoiDung VALUES (@name, @email, @phone, @hash, @role, 'ACTIVE', SYSUTCDATETIME(), @optIn)"
                : "INSERT INTO NguoiDung (HoTen, Email, SoDienThoai, HashMatKhau, VaiTro, TrangThai, NgayTao) " +
                  "OUTPUT INSERTED.MaNguoiDung VALUES (@name, @email, @phone, @hash, @role, 'ACTIVE', SYSUTCDATETIME())";

            await using var ins = new SqlCommand(insertSql, conn);
            ins.Parameters.AddWithValue("@name", fullName);
            ins.Parameters.AddWithValue("@email", email);
            ins.Parameters.AddWithValue("@phone", phone);
            ins.Parameters.AddWithValue("@hash", passwordHash);
            ins.Parameters.AddWithValue("@role", role);
            if (hasEmailOptIn)
            {
                ins.Parameters.AddWithValue("@optIn", emailNotificationsEnabled == true ? 1 : 0);
            }
            existingId = Convert.ToInt64(await ins.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        // Ensure ViTaiKhoan exists with requested balance
        await using (var walletCmd = new SqlCommand(
            """
            IF EXISTS (SELECT 1 FROM ViTaiKhoan WHERE MaNguoiDung = @uid)
                UPDATE ViTaiKhoan SET SoDuDiem = @bal WHERE MaNguoiDung = @uid;
            ELSE
                INSERT INTO ViTaiKhoan (MaNguoiDung, SoDuDiem, NgayCapNhat) VALUES (@uid, @bal, SYSUTCDATETIME());
            """, conn))
        {
            walletCmd.Parameters.AddWithValue("@uid", existingId.Value);
            walletCmd.Parameters.AddWithValue("@bal", walletBalance);
            await walletCmd.ExecuteNonQueryAsync(ct);
        }

        return existingId.Value;
    }

    public async Task<long?> GetUserIdByEmailAsync(string email, CancellationToken ct = default) =>
        await QueryScalarAsync<long?>("SELECT TOP 1 MaNguoiDung FROM NguoiDung WHERE Email = @email", ct, ("@email", email));

    public async Task<IReadOnlyList<CrawlRunRow>> GetCrawlRunsAsync(int? sourceId = null, CancellationToken ct = default)
    {
        if (!await TableExistsAsync("CrawlRuns", ct))
        {
            return Array.Empty<CrawlRunRow>();
        }
        await using var conn = await OpenConnectionAsync(ct);
        var sql = sourceId.HasValue
            ? "SELECT Id, SourceId, TriggerType, Status, StopReason, DiscoveredCount, InsertedCount, UpdatedCount, DuplicateCount, ErrorCount, UserSharedCount, StartedAtUtc, CompletedAtUtc FROM CrawlRuns WHERE SourceId = @sid ORDER BY Id DESC"
            : "SELECT Id, SourceId, TriggerType, Status, StopReason, DiscoveredCount, InsertedCount, UpdatedCount, DuplicateCount, ErrorCount, UserSharedCount, StartedAtUtc, CompletedAtUtc FROM CrawlRuns ORDER BY Id DESC";
        await using var cmd = new SqlCommand(sql, conn);
        if (sourceId.HasValue)
        {
            cmd.Parameters.AddWithValue("@sid", sourceId.Value);
        }

        var list = new List<CrawlRunRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new CrawlRunRow(
                r.GetInt64(0),
                r.IsDBNull(1) ? null : r.GetInt32(1),
                r.IsDBNull(2) ? string.Empty : r.GetString(2),
                r.IsDBNull(3) ? string.Empty : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.GetInt32(5),
                r.GetInt32(6),
                r.GetInt32(7),
                r.GetInt32(8),
                r.GetInt32(9),
                r.GetInt32(10),
                r.GetDateTime(11),
                r.IsDBNull(12) ? null : r.GetDateTime(12)));
        }
        return list;
    }

    public async Task<IReadOnlyList<CrawlJobRow>> GetCrawlJobsAsync(long? targetId = null, CancellationToken ct = default)
    {
        if (!await TableExistsAsync("CrawlJobs", ct))
        {
            return Array.Empty<CrawlJobRow>();
        }
        await using var conn = await OpenConnectionAsync(ct);
        var sql = targetId.HasValue
            ? "SELECT Id, CooldownKey, ProvinceId, WardId, PropertyTypeId, TransactionType, Status, TriggeredByUserId, TargetId, SharedRequestCount, CrawlRunId, CooldownUntilUtc, CreatedAtUtc, CompletedAtUtc FROM CrawlJobs WHERE TargetId = @tid ORDER BY Id DESC"
            : "SELECT Id, CooldownKey, ProvinceId, WardId, PropertyTypeId, TransactionType, Status, TriggeredByUserId, TargetId, SharedRequestCount, CrawlRunId, CooldownUntilUtc, CreatedAtUtc, CompletedAtUtc FROM CrawlJobs ORDER BY Id DESC";
        await using var cmd = new SqlCommand(sql, conn);
        if (targetId.HasValue)
        {
            cmd.Parameters.AddWithValue("@tid", targetId.Value);
        }

        var list = new List<CrawlJobRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new CrawlJobRow(
                r.GetInt64(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetInt32(2),
                r.IsDBNull(3) ? null : r.GetInt32(3),
                r.IsDBNull(4) ? null : r.GetInt32(4),
                r.IsDBNull(5) ? string.Empty : r.GetString(5),
                r.IsDBNull(6) ? string.Empty : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetInt64(7),
                r.IsDBNull(8) ? null : r.GetInt64(8),
                r.GetInt32(9),
                r.IsDBNull(10) ? null : r.GetInt64(10),
                r.IsDBNull(11) ? null : r.GetDateTime(11),
                r.GetDateTime(12),
                r.IsDBNull(13) ? null : r.GetDateTime(13)));
        }
        return list;
    }

    public async Task<IReadOnlyList<CrawlJobRow>> GetCrawlJobsByCooldownKeyAsync(
        string cooldownKey,
        long minJobId = 0,
        CancellationToken ct = default)
    {
        if (!await TableExistsAsync("CrawlJobs", ct))
        {
            return Array.Empty<CrawlJobRow>();
        }
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT Id, CooldownKey, ProvinceId, WardId, PropertyTypeId, TransactionType, Status, TriggeredByUserId, TargetId, SharedRequestCount, CrawlRunId, CooldownUntilUtc, CreatedAtUtc, CompletedAtUtc " +
            "FROM CrawlJobs WHERE CooldownKey = @k AND Id >= @minId ORDER BY Id ASC",
            conn);
        cmd.Parameters.AddWithValue("@k", cooldownKey);
        cmd.Parameters.AddWithValue("@minId", minJobId);

        var list = new List<CrawlJobRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new CrawlJobRow(
                r.GetInt64(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetInt32(2),
                r.IsDBNull(3) ? null : r.GetInt32(3),
                r.IsDBNull(4) ? null : r.GetInt32(4),
                r.IsDBNull(5) ? string.Empty : r.GetString(5),
                r.IsDBNull(6) ? string.Empty : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetInt64(7),
                r.IsDBNull(8) ? null : r.GetInt64(8),
                r.GetInt32(9),
                r.IsDBNull(10) ? null : r.GetInt64(10),
                r.IsDBNull(11) ? null : r.GetDateTime(11),
                r.GetDateTime(12),
                r.IsDBNull(13) ? null : r.GetDateTime(13)));
        }
        return list;
    }

    public async Task<IReadOnlyList<MatchResultRow>> GetMatchResultsForUserAsync(long userId, CancellationToken ct = default)
    {
        if (!await TableExistsAsync("MatchResults", ct))
        {
            return Array.Empty<MatchResultRow>();
        }
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT Id, RecipientType, RecipientUserId, TargetId, ListingId, SourceDataId, LeadId, SimilarityScore, MatchedPriceVnd, MatchReasons, TargetUrl, SourceUrl, SourceReceivedAtUtc, ApprovedAtUtc, CreatedAtUtc " +
            "FROM MatchResults WHERE RecipientUserId = @uid ORDER BY Id DESC", conn);
        cmd.Parameters.AddWithValue("@uid", userId);
        var list = new List<MatchResultRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new MatchResultRow(
                r.GetInt64(0),
                r.GetString(1),
                r.GetInt64(2),
                r.IsDBNull(3) ? null : r.GetInt64(3),
                r.IsDBNull(4) ? null : r.GetInt64(4),
                r.IsDBNull(5) ? null : r.GetInt64(5),
                r.IsDBNull(6) ? null : r.GetInt64(6),
                r.GetDecimal(7),
                r.IsDBNull(8) ? null : r.GetDecimal(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                r.IsDBNull(10) ? null : r.GetString(10),
                r.IsDBNull(11) ? null : r.GetString(11),
                r.IsDBNull(12) ? null : r.GetDateTime(12),
                r.IsDBNull(13) ? null : r.GetDateTime(13),
                r.GetDateTime(14)));
        }
        return list;
    }

    public async Task<IReadOnlyList<EmailOutboxRow>> GetEmailOutboxForUserAsync(long userId, CancellationToken ct = default)
    {
        if (!await TableExistsAsync("EmailOutbox", ct))
        {
            return Array.Empty<EmailOutboxRow>();
        }
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT Id, MatchResultId, IdempotencyKey, RecipientType, RecipientUserId, RecipientEmail, Subject, BodyHtml, MessageId, Status, AttemptCount, MaxAttempts, LockedBy, LockedAtUtc, LastError, CreatedAtUtc, SentAtUtc " +
            "FROM EmailOutbox WHERE RecipientUserId = @uid ORDER BY Id DESC", conn);
        cmd.Parameters.AddWithValue("@uid", userId);
        var list = new List<EmailOutboxRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new EmailOutboxRow(
                r.GetInt64(0),
                r.GetInt64(1),
                r.GetString(2),
                r.GetString(3),
                r.GetInt64(4),
                r.GetString(5),
                r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7),
                r.IsDBNull(8) ? null : r.GetString(8),
                r.GetString(9),
                r.GetInt32(10),
                r.GetInt32(11),
                r.IsDBNull(12) ? null : r.GetString(12),
                r.IsDBNull(13) ? null : r.GetDateTime(13),
                r.IsDBNull(14) ? null : r.GetString(14),
                r.GetDateTime(15),
                r.IsDBNull(16) ? null : r.GetDateTime(16)));
        }
        return list;
    }

    public async Task<RawPostExtractionRow?> GetLatestRawPostExtractionAsync(
        string? url = null,
        string? contentContains = null,
        CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        var where = !string.IsNullOrWhiteSpace(url)
            ? "URLTin = @filter"
            : "NoiDungGoc LIKE @filter";
        var paramValue = !string.IsNullOrWhiteSpace(url)
            ? url
            : $"%{contentContains}%";

        long maDuLieu;
        string? loaiNoiDungDaDuyet;
        string? loaiGiaoDichDaDuyet;
        string? tinhNguon;
        string? phuongXaNguon;
        int? maPhuongXaDaDuyet;
        string? duLieuGocJson;

        await using (var cmd = new SqlCommand(
            $"SELECT TOP 1 MaDuLieu, LoaiNoiDungDaDuyet, LoaiGiaoDichDaDuyet, TinhNguon, PhuongXaNguon, MaPhuongXaDaDuyet, DuLieuGocJson " +
            $"FROM DuLieuThuThap WHERE {where} ORDER BY MaDuLieu DESC", conn))
        {
            cmd.Parameters.AddWithValue("@filter", paramValue);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct))
            {
                return null;
            }
            maDuLieu = r.GetInt64(0);
            loaiNoiDungDaDuyet = r.IsDBNull(1) ? null : r.GetString(1);
            loaiGiaoDichDaDuyet = r.IsDBNull(2) ? null : r.GetString(2);
            tinhNguon = r.IsDBNull(3) ? null : r.GetString(3);
            phuongXaNguon = r.IsDBNull(4) ? null : r.GetString(4);
            maPhuongXaDaDuyet = r.IsDBNull(5) ? null : r.GetInt32(5);
            duLieuGocJson = r.IsDBNull(6) ? null : r.GetString(6);
        }

        var history = new List<string>();
        await using (var histCmd = new SqlCommand(
            "SELECT ChiTiet FROM LichSuXuLyDuLieu WHERE MaDuLieu = @id AND ChiTiet IS NOT NULL ORDER BY MaXuLy DESC", conn))
        {
            histCmd.Parameters.AddWithValue("@id", maDuLieu);
            await using var hr = await histCmd.ExecuteReaderAsync(ct);
            while (await hr.ReadAsync(ct))
            {
                history.Add(hr.GetString(0));
            }
        }

        return new RawPostExtractionRow(
            maDuLieu,
            loaiNoiDungDaDuyet,
            loaiGiaoDichDaDuyet,
            tinhNguon,
            phuongXaNguon,
            maPhuongXaDaDuyet,
            duLieuGocJson,
            history);
    }

    public static LifecycleDeltas ComputeLifecycleDeltas(
        DateTime? sourceReceivedAtUtc,
        DateTime? approvedAtUtc,
        DateTime? matchCreatedAtUtc,
        DateTime? outboxSentAtUtc,
        DateTime? sinkReceivedAtUtc)
    {
        return new LifecycleDeltas(
            sourceReceivedAtUtc.HasValue && approvedAtUtc.HasValue
                ? (approvedAtUtc.Value - sourceReceivedAtUtc.Value).TotalMilliseconds
                : null,
            approvedAtUtc.HasValue && matchCreatedAtUtc.HasValue
                ? (matchCreatedAtUtc.Value - approvedAtUtc.Value).TotalMilliseconds
                : null,
            matchCreatedAtUtc.HasValue && outboxSentAtUtc.HasValue
                ? (outboxSentAtUtc.Value - matchCreatedAtUtc.Value).TotalMilliseconds
                : null,
            outboxSentAtUtc.HasValue && sinkReceivedAtUtc.HasValue
                ? (sinkReceivedAtUtc.Value - outboxSentAtUtc.Value).TotalMilliseconds
                : null,
            sourceReceivedAtUtc.HasValue && sinkReceivedAtUtc.HasValue
                ? (sinkReceivedAtUtc.Value - sourceReceivedAtUtc.Value).TotalMilliseconds
                : null);
    }

    public async Task<(long OldListingId, long OldRawDataId)> SeedOlderMatchingRowsBeyondCapsAsync(
        long sellerUserId,
        int sourceId,
        CatalogIds catalog,
        string tag,
        int newerListingsCount = 525,
        int newerRawCount = 335,
        CancellationToken ct = default)
    {
        EnsureIsolatedTestDatabase();
        await using var conn = await OpenConnectionAsync(ct);

        var oldDate = DateTime.UtcNow.AddDays(-60);
        // 1. Insert 1 old matching TinDang (TP Vinh, Hung Dung, Dat nen, BAN, 1.8 ty, 110m2)
        long oldBdsId;
        await using (var cmd = new SqlCommand(
            "INSERT INTO BatDongSan (MaLoaiBDS, MaPhuongXa, DiaChiMoTa, DienTichDat, ViDo, KinhDo, NgayTao) " +
            "OUTPUT INSERTED.MaBDS VALUES (@type, @ward, @addr, 110, 18.6738, 105.6925, @dt)", conn))
        {
            cmd.Parameters.AddWithValue("@type", catalog.DatNenLoaiBdsId);
            cmd.Parameters.AddWithValue("@ward", catalog.HungDungPhuongXaId);
            cmd.Parameters.AddWithValue("@addr", $"{tag} Old Matched Land");
            cmd.Parameters.AddWithValue("@dt", oldDate);
            oldBdsId = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        long oldListingId;
        await using (var cmd = new SqlCommand(
            "INSERT INTO TinDang (MaBDS, MaNguoiDang, TieuDe, MoTa, GiaRaoVND, LoaiGiaoDich, TrangThai, NgayDang, NgayDuyet) " +
            "OUTPUT INSERTED.MaTin VALUES (@bds, @uid, @title, @desc, 1800000000, 'BAN', 'APPROVED', @dt, @dt)", conn))
        {
            cmd.Parameters.AddWithValue("@bds", oldBdsId);
            cmd.Parameters.AddWithValue("@uid", sellerUserId);
            cmd.Parameters.AddWithValue("@title", $"{tag} OLD_MATCH_TIN_DANG Hung Dung 1.8 ty");
            cmd.Parameters.AddWithValue("@desc", "Matched older listing beyond 500 cap");
            cmd.Parameters.AddWithValue("@dt", oldDate);
            oldListingId = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        // 2. Insert newerListingsCount newer APPROVED TinDang in Ha Tinh with high price so they don't match Vinh buyer
        var newerDate = DateTime.UtcNow.AddMinutes(-5);
        await using (var bulkCmd = new SqlCommand(
            """
            DECLARE @i int = 0;
            WHILE @i < @cnt
            BEGIN
                DECLARE @bdsId bigint;
                INSERT INTO BatDongSan (MaLoaiBDS, MaPhuongXa, DiaChiMoTa, DienTichDat, ViDo, KinhDo, NgayTao)
                VALUES (@type, @ward, @addr, 90, 18.34, 105.90, @dt);
                SET @bdsId = SCOPE_IDENTITY();
                INSERT INTO TinDang (MaBDS, MaNguoiDang, TieuDe, MoTa, GiaRaoVND, LoaiGiaoDich, TrangThai, NgayDang, NgayDuyet)
                VALUES (@bdsId, @uid, @title + ' #' + CAST(@i AS nvarchar(10)), 'Filler', 19000000000, 'BAN', 'APPROVED', @dt, @dt);
                SET @i = @i + 1;
            END
            """, conn))
        {
            bulkCmd.Parameters.AddWithValue("@cnt", newerListingsCount);
            bulkCmd.Parameters.AddWithValue("@type", catalog.NhaLoaiBdsId);
            bulkCmd.Parameters.AddWithValue("@ward", catalog.HaTinhWardPhuongXaId);
            bulkCmd.Parameters.AddWithValue("@addr", $"{tag} Filler Ha Tinh");
            bulkCmd.Parameters.AddWithValue("@dt", newerDate);
            bulkCmd.Parameters.AddWithValue("@uid", sellerUserId);
            bulkCmd.Parameters.AddWithValue("@title", $"{tag} FILLER_TIN_DANG");
            await bulkCmd.ExecuteNonQueryAsync(ct);
        }

        // 3. Insert 1 old matching DuLieuThuThap (APPROVED, non-FB URL, DuLieuGocJson != null)
        long oldRawId;
        await using (var cmd = new SqlCommand(
            "INSERT INTO DuLieuThuThap (MaNguon, MaTinNguon, URLTin, TieuDe, NoiDungGoc, DuLieuGocJson, GiaRaoVND, GiaMinVND, GiaMaxVND, DienTich, MaLoaiBdsDaDuyet, MaPhuongXaDaDuyet, LoaiGiaoDichDaDuyet, LoaiNoiDungDaDuyet, TrangThaiXuLy, NgayThuThap) " +
            "OUTPUT INSERTED.MaDuLieu VALUES (@src, @ext, @url, @title, @body, @json, N'1.85 tỷ', 1850000000, 1850000000, 115, @type, @ward, 'BAN', 'OFFER', 'APPROVED', @dt)", conn))
        {
            cmd.Parameters.AddWithValue("@src", sourceId);
            cmd.Parameters.AddWithValue("@ext", $"{tag}_OLD_RAW");
            cmd.Parameters.AddWithValue("@url", $"http://127.0.0.1/listings/{tag}-old-raw");
            cmd.Parameters.AddWithValue("@title", $"{tag} OLD_MATCH_CRAWL_DATA Hung Dung 1.85 ty");
            cmd.Parameters.AddWithValue("@body", "Bán đất nền Hưng Dũng TP Vinh 115m2 giá 1.85 tỷ");
            cmd.Parameters.AddWithValue("@json", "{\"source\":\"local-e2e\"}");
            cmd.Parameters.AddWithValue("@type", catalog.DatNenLoaiBdsId);
            cmd.Parameters.AddWithValue("@ward", catalog.HungDungPhuongXaId);
            cmd.Parameters.AddWithValue("@dt", oldDate);
            oldRawId = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        // 4. Insert newerRawCount newer APPROVED DuLieuThuThap in Ha Tinh high price
        await using (var bulkRaw = new SqlCommand(
            """
            DECLARE @j int = 0;
            WHILE @j < @cnt
            BEGIN
                INSERT INTO DuLieuThuThap (MaNguon, MaTinNguon, URLTin, TieuDe, NoiDungGoc, GiaRaoVND, GiaMinVND, GiaMaxVND, DienTich, MaLoaiBdsDaDuyet, MaPhuongXaDaDuyet, LoaiGiaoDichDaDuyet, LoaiNoiDungDaDuyet, TrangThaiXuLy, NgayThuThap)
                VALUES (@src, @ext + '_' + CAST(@j AS nvarchar(10)), @url + '/' + CAST(@j AS nvarchar(10)), @title + ' #' + CAST(@j AS nvarchar(10)), 'Filler', N'18 tỷ', 18000000000, 18000000000, 80, @type, @ward, 'BAN', 'OFFER', 'APPROVED', @dt);
                SET @j = @j + 1;
            END
            """, conn))
        {
            bulkRaw.Parameters.AddWithValue("@cnt", newerRawCount);
            bulkRaw.Parameters.AddWithValue("@src", sourceId);
            bulkRaw.Parameters.AddWithValue("@ext", $"{tag}_FILLER_RAW");
            bulkRaw.Parameters.AddWithValue("@url", $"http://127.0.0.1/listings/{tag}-filler");
            bulkRaw.Parameters.AddWithValue("@title", $"{tag} FILLER_CRAWL");
            bulkRaw.Parameters.AddWithValue("@type", catalog.NhaLoaiBdsId);
            bulkRaw.Parameters.AddWithValue("@ward", catalog.HaTinhWardPhuongXaId);
            bulkRaw.Parameters.AddWithValue("@dt", newerDate);
            await bulkRaw.ExecuteNonQueryAsync(ct);
        }

        return (oldListingId, oldRawId);
    }

    public static string NormalizeVi(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }
        var formD = text.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            sb.Append(ch switch
            {
                'đ' => 'd',
                'Đ' => 'd',
                _ => char.ToLowerInvariant(ch)
            });
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private sealed record LookupItem(int Id, string NormalizedName, int? ParentId);

    private static async Task<List<LookupItem>> LoadLookupAsync(SqlConnection conn, string sql, CancellationToken ct)
    {
        var items = new List<LookupItem>();
        await using var cmd = new SqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new LookupItem(
                reader.GetInt32(0),
                NormalizeVi(reader.IsDBNull(1) ? null : reader.GetString(1)),
                reader.IsDBNull(2) ? null : reader.GetInt32(2)));
        }
        return items;
    }

    private static int? FindByTokens(IEnumerable<LookupItem> items, int? parentId, string token)
    {
        var normToken = NormalizeVi(token);
        var filtered = parentId.HasValue ? items.Where(i => i.ParentId == parentId.Value) : items;
        var exact = filtered.FirstOrDefault(i => i.NormalizedName == normToken);
        if (exact is not null)
        {
            return exact.Id;
        }
        var contains = filtered.FirstOrDefault(i => i.NormalizedName.Contains(normToken, StringComparison.Ordinal));
        return contains?.Id;
    }
}
