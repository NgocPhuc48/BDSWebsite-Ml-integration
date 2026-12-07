using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Email;

public sealed class SmtpRuntimeConfigStore : ISmtpRuntimeConfigStore, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string? _appDataDir;
    private readonly string? _settingsPath;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private StoredSmtpSettings? _cachedOverride;
    private bool _loaded;
    private bool _disposed;

    public SmtpRuntimeConfigStore(IHostEnvironment? hostEnvironment)
    {
        var contentRoot = hostEnvironment?.ContentRootPath;
        if (!string.IsNullOrWhiteSpace(contentRoot))
        {
            _appDataDir = Path.Combine(contentRoot, "App_Data");
            _settingsPath = Path.Combine(_appDataDir, "smtp_settings.json");
        }
    }

    public bool HasRuntimeOverride
    {
        get
        {
            var ov = GetCachedOverride();
            return IsValidOverride(ov);
        }
    }

    public SmtpOptions ResolveEffectiveOptions(SmtpOptions configuredOptions)
    {
        if (configuredOptions.IsConfigured && SmtpOptions.IsLoopbackHost(configuredOptions.Host))
        {
            return configuredOptions;
        }

        var ov = GetCachedOverride();
        if (!IsValidOverride(ov))
        {
            return configuredOptions;
        }

        return new SmtpOptions
        {
            Host = ov!.Host.Trim(),
            Port = ov.Port,
            UseTls = ov.UseTls,
            UseStartTls = ov.UseStartTls,
            FromAddress = ov.FromAddress.Trim(),
            FromName = string.IsNullOrWhiteSpace(ov.FromName) ? "Nhà Tốt" : ov.FromName.Trim(),
            Username = ov.Username?.Trim() ?? string.Empty,
            Password = ov.Password ?? string.Empty,
            TimeoutSeconds = configuredOptions.TimeoutSeconds,
            MaxAttempts = configuredOptions.MaxAttempts,
            BaseRetryDelaySeconds = configuredOptions.BaseRetryDelaySeconds,
            WorkerPollSeconds = configuredOptions.WorkerPollSeconds,
            LockTimeoutSeconds = configuredOptions.LockTimeoutSeconds,
            DailyMaxEmailsPerRecipient = configuredOptions.DailyMaxEmailsPerRecipient
        };
    }

    public async Task<SmtpRuntimeActionResult> SaveAsync(
        SmtpRuntimeSaveRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settingsPath) || string.IsNullOrWhiteSpace(_appDataDir))
        {
            return new SmtpRuntimeActionResult(false, "Không xác định được thư mục App_Data để lưu cấu hình SMTP.");
        }

        var host = string.IsNullOrWhiteSpace(request.Host) ? "smtp.gmail.com" : request.Host.Trim();
        if (ContainsControlChars(host))
        {
            return new SmtpRuntimeActionResult(false, "SMTP Host không hợp lệ.");
        }

        var port = request.Port is > 0 and <= 65535 ? request.Port.Value : 587;
        var fromName = string.IsNullOrWhiteSpace(request.FromName) ? "Nhà Tốt" : request.FromName.Trim();
        if (ContainsControlChars(fromName))
        {
            return new SmtpRuntimeActionResult(false, "Tên người gửi chứa ký tự không hợp lệ.");
        }

        var rawFrom = request.FromAddress?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawFrom)
            || ContainsControlChars(rawFrom)
            || !MailAddress.TryCreate(rawFrom, out var parsedFrom))
        {
            return new SmtpRuntimeActionResult(false, "Vui lòng nhập địa chỉ Gmail / Email gửi hợp lệ.");
        }

        var username = string.IsNullOrWhiteSpace(request.Username)
            ? parsedFrom.Address
            : request.Username.Trim();
        if (ContainsControlChars(username))
        {
            return new SmtpRuntimeActionResult(false, "Tên đăng nhập SMTP chứa ký tự không hợp lệ.");
        }

        var security = (request.SecurityMode ?? string.Empty).Trim().ToUpperInvariant();
        bool useTls;
        bool useStartTls;
        if (security == "IMPLICIT_TLS" || (string.IsNullOrEmpty(security) && port == 465))
        {
            useTls = true;
            useStartTls = false;
        }
        else if (security == "NONE" && SmtpOptions.IsLoopbackHost(host))
        {
            useTls = false;
            useStartTls = false;
        }
        else
        {
            useTls = false;
            useStartTls = true;
        }

        var normalizedPassword = (request.Password ?? string.Empty).Trim();
        if (host.Contains("gmail", StringComparison.OrdinalIgnoreCase))
        {
            normalizedPassword = string.Concat(normalizedPassword.Where(c => !char.IsWhiteSpace(c)));
        }

        if (ContainsControlChars(normalizedPassword))
        {
            return new SmtpRuntimeActionResult(false, "Mật khẩu ứng dụng chứa ký tự điều khiển không hợp lệ.");
        }

        var isExternalGmail = host.Contains("gmail", StringComparison.OrdinalIgnoreCase)
            && !SmtpOptions.IsLoopbackHost(host);
        if (isExternalGmail
            && !string.IsNullOrWhiteSpace(normalizedPassword)
            && (normalizedPassword.Length != 16 || !normalizedPassword.All(char.IsAsciiLetter)))
        {
            return new SmtpRuntimeActionResult(
                false,
                "Gmail SMTP bắt buộc dùng Mật khẩu ứng dụng (App Password) gồm đúng 16 chữ cái (không dùng mật khẩu đăng nhập Gmail thường).");
        }

        await _ioLock.WaitAsync(ct);
        try
        {
            var existing = LoadFromDiskUnsafe();
            if (string.IsNullOrWhiteSpace(normalizedPassword))
            {
                if (existing is not null
                    && string.Equals(existing.Username?.Trim(), username, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(existing.Password))
                {
                    normalizedPassword = existing.Password;
                }
                else if (!SmtpOptions.IsLoopbackHost(host))
                {
                    return new SmtpRuntimeActionResult(false, "Vui lòng nhập Mật khẩu ứng dụng (App Password 16 ký tự).");
                }
            }

            var model = new StoredSmtpSettings
            {
                Host = host,
                Port = port,
                UseTls = useTls,
                UseStartTls = useStartTls,
                FromAddress = parsedFrom.Address,
                FromName = fromName,
                Username = username,
                Password = normalizedPassword,
                UpdatedAtUtc = DateTime.UtcNow
            };

            Directory.CreateDirectory(_appDataDir);
            var tempPath = $"{_settingsPath}.{Guid.NewGuid():N}.tmp";
            var json = JsonSerializer.Serialize(model, JsonOptions);
            await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8, ct);
            File.Move(tempPath, _settingsPath, overwrite: true);

            _cachedOverride = model;
            _loaded = true;

            return new SmtpRuntimeActionResult(
                true,
                $"Đã lưu cấu hình SMTP ({host}:{port}, tài khoản {parsedFrom.Address}) và áp dụng ngay không cần khởi động lại.");
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settingsPath))
        {
            return;
        }

        await _ioLock.WaitAsync(ct);
        try
        {
            if (File.Exists(_settingsPath))
            {
                File.Delete(_settingsPath);
            }
            _cachedOverride = null;
            _loaded = true;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _ioLock.Dispose();
    }

    private StoredSmtpSettings? GetCachedOverride()
    {
        if (string.IsNullOrWhiteSpace(_settingsPath))
        {
            return null;
        }

        if (_loaded)
        {
            return _cachedOverride;
        }

        _ioLock.Wait();
        try
        {
            if (!_loaded)
            {
                _cachedOverride = LoadFromDiskUnsafe();
                _loaded = true;
            }
            return _cachedOverride;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private StoredSmtpSettings? LoadFromDiskUnsafe()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_settingsPath) || !File.Exists(_settingsPath))
            {
                return null;
            }
            var raw = File.ReadAllText(_settingsPath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }
            return JsonSerializer.Deserialize<StoredSmtpSettings>(raw, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsValidOverride(StoredSmtpSettings? ov) =>
        ov is not null
        && !string.IsNullOrWhiteSpace(ov.Host)
        && ov.Port > 0
        && !string.IsNullOrWhiteSpace(ov.FromAddress);

    private static bool ContainsControlChars(string value) =>
        value.IndexOfAny(['\r', '\n', '\0']) >= 0;

    private sealed class StoredSmtpSettings
    {
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool UseTls { get; set; }
        public bool UseStartTls { get; set; } = true;
        public string FromAddress { get; set; } = string.Empty;
        public string FromName { get; set; } = "Nhà Tốt";
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; }
    }
}
