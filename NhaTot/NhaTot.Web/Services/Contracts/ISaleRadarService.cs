namespace NhaTot.Web.Services.Contracts;

public sealed record SaleRadarScanResult(
    bool Success,
    string Status,
    int PostsScanned,
    int CommentsDiscovered,
    int LeadsInserted,
    int DuplicateCount,
    int FilteredOutCount,
    string Message);

public sealed record ExtensionCapturedCommentDto(
    string? CommenterName,
    string? CommenterUid,
    string? CommenterProfileUrl,
    string? CommentText,
    string? CommentedAtText = null,
    DateTime? CommentedAtUtc = null);

public sealed record ExtensionCapturedPostDto(
    string? PostUrl,
    string? PostTitle,
    string? AuthorName,
    IReadOnlyList<ExtensionCapturedCommentDto>? Comments,
    string? PostedAtText = null,
    DateTime? PostedAtUtc = null);

public sealed record ExtensionIngestRequest(
    string? ChannelUrl,
    string? ChannelName,
    IReadOnlyList<ExtensionCapturedPostDto>? Posts);

public sealed record ExtensionIngestResponse(
    bool Success,
    string Message,
    int PostsProcessed,
    int CommentsDiscovered,
    int LeadsInserted,
    int DuplicateCount,
    int FilteredOutCount,
    int ScansUsed,
    int ScansLimit,
    int LeadsUsed,
    int LeadsLimit);

public interface ISaleRadarService
{
    Task<SaleRadarScanResult> ScanChannelAsync(
        long channelId,
        string triggerType = "MANUAL",
        CancellationToken ct = default);

    Task<ExtensionIngestResponse> IngestFromExtensionAsync(
        long userId,
        ExtensionIngestRequest request,
        CancellationToken ct = default);

    Task<(string PlainKey, string Prefix)> CreateOrRotateApiKeyAsync(
        long userId,
        CancellationToken ct = default);

    Task<string?> TryGetVisibleApiKeyAsync(long userId, CancellationToken ct = default);

    Task<long?> AuthenticateExtensionApiKeyAsync(string? rawApiKey, CancellationToken ct = default);
}
