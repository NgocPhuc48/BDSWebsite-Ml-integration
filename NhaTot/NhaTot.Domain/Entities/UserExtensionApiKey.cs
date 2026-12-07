namespace NhaTot.Domain.Entities;

public sealed class UserExtensionApiKey
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string KeyHash { get; set; } = string.Empty;
    public string KeyPrefix { get; set; } = string.Empty;
    public string KeyCiphertext { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAtUtc { get; set; }

    public NguoiDung? UserNavigation { get; set; }
}
