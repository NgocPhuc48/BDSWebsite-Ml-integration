using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace NhaTot.Web.Services.Email;

public sealed class PasswordResetOtpService
{
    public const int DefaultValidMinutes = 10;
    public const int DefaultCooldownSeconds = 45;
    public const int MaxVerifyAttempts = 5;

    private sealed class OtpRecord
    {
        public required byte[] CodeHash { get; init; }
        public required DateTime IssuedAtUtc { get; init; }
        public required DateTime ExpiresAtUtc { get; init; }
        public int FailedAttempts { get; set; }
    }

    private readonly ConcurrentDictionary<string, OtpRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    public (bool Allowed, string? OtpCode, int CooldownRemainingSeconds) IssueOtp(
        string email,
        DateTime? nowUtcOverride = null,
        int cooldownSeconds = DefaultCooldownSeconds,
        int validMinutes = DefaultValidMinutes)
    {
        var key = NormalizeKey(email);
        if (string.IsNullOrEmpty(key))
            return (false, null, 0);

        var now = nowUtcOverride ?? DateTime.UtcNow;
        PruneExpired(now);

        if (_records.TryGetValue(key, out var existing) && existing.ExpiresAtUtc > now)
        {
            var elapsed = (now - existing.IssuedAtUtc).TotalSeconds;
            if (elapsed >= 0 && elapsed < cooldownSeconds)
            {
                int remaining = Math.Max(1, (int)Math.Ceiling(cooldownSeconds - elapsed));
                return (false, null, remaining);
            }
        }

        int numericCode = RandomNumberGenerator.GetInt32(100000, 1000000);
        string otp = numericCode.ToString("D6");

        _records[key] = new OtpRecord
        {
            CodeHash = HashCodeWithKey(key, otp),
            IssuedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(Math.Max(1, validMinutes)),
            FailedAttempts = 0
        };

        return (true, otp, 0);
    }

    public (bool Valid, string ErrorMessage) VerifyAndConsume(
        string email,
        string? submittedOtp,
        DateTime? nowUtcOverride = null)
    {
        var key = NormalizeKey(email);
        var cleanOtp = (submittedOtp ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(key) || cleanOtp.Length != 6)
        {
            return (false, "Mã xác thực OTP phải gồm đúng 6 chữ số.");
        }

        var now = nowUtcOverride ?? DateTime.UtcNow;
        if (!_records.TryGetValue(key, out var record))
        {
            return (false, "Mã OTP không tồn tại hoặc đã được sử dụng. Vui lòng yêu cầu gửi mã mới.");
        }

        if (record.ExpiresAtUtc <= now)
        {
            _records.TryRemove(key, out _);
            return (false, "Mã OTP đã hết hạn (quá 10 phút). Vui lòng yêu cầu gửi mã mới.");
        }

        var candidateHash = HashCodeWithKey(key, cleanOtp);
        if (!CryptographicOperations.FixedTimeEquals(record.CodeHash, candidateHash))
        {
            record.FailedAttempts++;
            if (record.FailedAttempts >= MaxVerifyAttempts)
            {
                _records.TryRemove(key, out _);
                return (false, "Bạn đã nhập sai mã OTP quá 5 lần. Mã đã bị hủy để bảo mật, vui lòng yêu cầu mã mới.");
            }
            return (false, $"Mã OTP không chính xác (còn {MaxVerifyAttempts - record.FailedAttempts} lần thử).");
        }

        _records.TryRemove(key, out _);
        return (true, string.Empty);
    }

    private void PruneExpired(DateTime nowUtc)
    {
        if (_records.Count < 128) return;
        foreach (var kv in _records)
        {
            if (kv.Value.ExpiresAtUtc <= nowUtc)
            {
                _records.TryRemove(kv.Key, out _);
            }
        }
    }

    private static string NormalizeKey(string? email) =>
        (email ?? string.Empty).Trim().ToLowerInvariant();

    private static byte[] HashCodeWithKey(string normalizedKey, string otp) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{normalizedKey}::{otp}"));
}
