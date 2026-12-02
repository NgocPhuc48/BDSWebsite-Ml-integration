namespace NhaTot.Web.Services.Contracts;

public sealed record SmtpRuntimeSaveRequest(
    string? Host,
    int? Port,
    string? SecurityMode,
    string? FromAddress,
    string? FromName,
    string? Username,
    string? Password);

public sealed record SmtpRuntimeActionResult(
    bool Success,
    string Message);

public interface ISmtpRuntimeConfigStore
{
    bool HasRuntimeOverride { get; }

    SmtpOptions ResolveEffectiveOptions(SmtpOptions configuredOptions);

    Task<SmtpRuntimeActionResult> SaveAsync(
        SmtpRuntimeSaveRequest request,
        CancellationToken ct = default);

    Task ClearAsync(CancellationToken ct = default);
}
