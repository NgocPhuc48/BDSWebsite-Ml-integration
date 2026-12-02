using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace ToolCaoTikTok;

public static class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.UseUrls("http://localhost:5090");
        builder.Services.AddSingleton<TikTokPlaywrightService>();

        var app = builder.Build();

        app.MapGet("/", () => Results.Content(StandaloneUiHtml, "text/html; charset=utf-8"));

        app.MapPost("/api/start", (StartCrawlRequest req, TikTokPlaywrightService tiktok) =>
        {
            var keyword = (req.Keyword ?? "").Trim();
            if (keyword.Length < 2)
                return Results.BadRequest(new { message = "Vui lòng chọn một từ khóa hợp lệ." });
            if (req.Limit < 0)
                return Results.BadRequest(new { message = "Số video mục tiêu phải từ 0 trở lên (0 = không giới hạn)." });

            var location = req.Region?.Trim() == "Hà Tĩnh" ? "Hà Tĩnh" : "Nghệ An";
            var effectiveKeyword = keyword.ToLowerInvariant() switch
            {
                "mua bán nhà" => "mua bán nhà",
                "mua bán đất" => "mua bán đất",
                "mua bất động sản" => "mua bán bất động sản",
                "thuê nhà" => "cho thuê nhà",
                "thuê đất" => "cho thuê đất",
                "thuê bất động sản" => "cho thuê bất động sản",
                _ => keyword
            };

            var scopedKeyword = effectiveKeyword.Contains(location, StringComparison.OrdinalIgnoreCase)
                ? effectiveKeyword
                : $"{effectiveKeyword} ở {location}";

            var state = tiktok.StartCrawl("standalone", scopedKeyword, req.Limit, location, keyword, req.RequirePrice);
            return Results.Json(new { runId = state.RunId, keyword, scopedKeyword, location, limit = req.Limit });
        });

        app.MapGet("/api/status/{runId}", (string runId, TikTokPlaywrightService tiktok) =>
        {
            var state = tiktok.GetRun(runId, "standalone");
            if (state == null) return Results.NotFound(new { message = "Không tìm thấy phiên cào TikTok." });
            return Results.Json(new
            {
                status = state.Status,
                message = state.Message,
                items = state.Videos.Values.ToList()
            });
        });

        app.MapPost("/api/stop/{runId}", (string runId, TikTokPlaywrightService tiktok) =>
        {
            if (!tiktok.AbortRun(runId, "standalone"))
                return Results.NotFound(new { message = "Không tìm thấy phiên đang chạy để dừng." });
            return Results.Json(new { success = true });
        });

        Console.WriteLine("Tool Cào TikTok Độc Lập đang chạy tại: http://localhost:5090");
        app.Run();
    }

    public sealed record StartCrawlRequest(string Keyword, string Region = "Nghệ An", int Limit = 50, bool RequirePrice = true);

    private const string StandaloneUiHtml = """
<!DOCTYPE html>
<html lang="vi">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>Tool Cào Dữ Liệu TikTok BĐS (Độc Lập)</title>
    <link href="https://cdn.jsdelivr.net/npm/bootstrap@5.3.3/dist/css/bootstrap.min.css" rel="stylesheet" />
    <link href="https://cdn.jsdelivr.net/npm/bootstrap-icons@1.11.3/font/bootstrap-icons.min.css" rel="stylesheet" />
</head>
<body class="bg-light">
<div class="container-fluid py-4 px-3 px-lg-4">
    <div class="d-flex flex-wrap justify-content-between align-items-center mb-4 gap-3">
        <div>
            <h3 class="fw-bold mb-1 text-dark"><i class="bi bi-tiktok text-danger me-2"></i>Tool Cào Dữ Liệu TikTok BĐS (Bản Độc Lập)</h3>
            <p class="text-muted mb-0">Chạy ngầm Playwright + đọc lời thoại video (ASR), khung hình &amp; đối chiếu giá Tiêu đề – Video</p>
        </div>
    </div>

    <div class="row g-3">
        <div class="col-12 col-xl-3">
            <section class="card border-0 shadow-sm h-100">
                <div class="card-body">
                    <h5 class="fw-bold mb-1"><i class="bi bi-tiktok me-2 text-danger"></i>Quét Video BĐS TikTok</h5>
                    <p class="text-muted small mb-3">Tự động đọc phụ đề giọng nói trong video, chữ dán khung hình &amp; ảnh bìa để trích xuất 6 cột BĐS.</p>

                    <div class="form-check form-switch mb-3">
                        <input id="ttStrictFilter" class="form-check-input" type="checkbox" checked>
                        <label for="ttStrictFilter" class="form-check-label fw-semibold">Chỉ giữ video bóc tách được Giá</label>
                    </div>

                    <div class="row g-2 mb-3">
                        <div class="col-6">
                            <label for="ttRegion" class="form-label fw-semibold small mb-1">Khu vực cào</label>
                            <select id="ttRegion" class="form-select">
                                <option value="Nghệ An" selected>Nghệ An</option>
                                <option value="Hà Tĩnh">Hà Tĩnh</option>
                            </select>
                        </div>
                        <div class="col-6">
                            <label for="ttLimit" class="form-label fw-semibold small mb-1" title="0 = quét không giới hạn">Mục tiêu (0 = KGH)</label>
                            <input id="ttLimit" type="number" class="form-control" value="50" min="0" step="10">
                        </div>
                    </div>

                    <label class="form-label fw-semibold">Chọn từ khóa nhanh</label>
                    <div class="d-grid gap-2">
                        <button type="button" class="btn btn-dark tiktok-keyword-crawl" data-keyword="mua bán nhà"><span>mua bán nhà</span><i class="bi bi-play-fill float-end"></i></button>
                        <button type="button" class="btn btn-dark tiktok-keyword-crawl" data-keyword="mua bán đất"><span>mua bán đất</span><i class="bi bi-play-fill float-end"></i></button>
                        <button type="button" class="btn btn-dark tiktok-keyword-crawl" data-keyword="mua bất động sản"><span>mua bất động sản</span><i class="bi bi-play-fill float-end"></i></button>
                        <button type="button" class="btn btn-dark tiktok-keyword-crawl" data-keyword="thuê nhà"><span>thuê nhà</span><i class="bi bi-play-fill float-end"></i></button>
                        <button type="button" class="btn btn-dark tiktok-keyword-crawl" data-keyword="thuê đất"><span>thuê đất</span><i class="bi bi-play-fill float-end"></i></button>
                        <button type="button" class="btn btn-dark tiktok-keyword-crawl" data-keyword="thuê bất động sản"><span>thuê bất động sản</span><i class="bi bi-play-fill float-end"></i></button>
                    </div>

                    <button id="ttStop" type="button" class="btn btn-outline-danger w-100 mt-3" disabled>
                        <i class="bi bi-stop-fill me-1"></i>Dừng cào dữ liệu
                    </button>
                    <p id="ttStatus" class="small text-muted mt-3 mb-0">Sẵn sàng thu thập dữ liệu TikTok.</p>
                </div>
            </section>
        </div>

        <div class="col-12 col-xl-9">
            <section class="card border-0 shadow-sm h-100">
                <div class="card-header bg-white d-flex flex-wrap align-items-center justify-content-between gap-2 py-3">
                    <h5 class="fw-bold mb-0">
                        Kết quả đọc nội dung video TikTok <span id="ttResultCount" class="badge bg-secondary ms-1">0 video</span>
                    </h5>
                    <div class="d-flex gap-2">
                        <button id="ttExportJson" type="button" class="btn btn-sm btn-outline-primary" disabled>
                            <i class="bi bi-filetype-json me-1"></i>Xuất JSON
                        </button>
                        <button id="ttExport" type="button" class="btn btn-sm btn-outline-success" disabled>
                            <i class="bi bi-filetype-csv me-1"></i>Xuất CSV
                        </button>
                    </div>
                </div>
                <div class="table-responsive" style="max-height:740px">
                    <table class="table table-hover align-middle mb-0">
                        <thead class="table-light sticky-top">
                            <tr>
                                <th>Video / Nội dung đọc được</th>
                                <th>Loại BĐS</th>
                                <th>Khoảng giá / Giá</th>
                                <th>Diện tích (m²)</th>
                                <th>Địa chỉ</th>
                                <th>Tỉnh</th>
                                <th>Số điện thoại</th>
                                <th>Link Video</th>
                            </tr>
                        </thead>
                        <tbody id="ttResultsBody">
                            <tr><td colspan="8" class="text-center text-muted py-5">Chưa có dữ liệu nào được trích xuất.</td></tr>
                        </tbody>
                    </table>
                </div>
            </section>
        </div>
    </div>
</div>

<script>
(() => {
    const el = id => document.getElementById(id);
    let runId = null;
    let rawItems = [];
    let rows = [];

    const message = text => { if (el('ttStatus')) el('ttStatus').textContent = text; };
    const setBusy = value => {
        document.querySelectorAll('.tiktok-keyword-crawl').forEach(x => x.disabled = value);
        if (el('ttStop')) el('ttStop').disabled = !value;
        for (const id of ['ttRegion', 'ttLimit']) if (el(id)) el(id).disabled = value;
    };

    const hasPrice = item => Boolean(
        (item?.exactPrice && Number(item.exactPrice) > 0)
        || (item?.priceMin && item?.priceMax && Number(item.priceMax) > 0)
        || (item?.priceDisplay && item.priceDisplay !== '—')
    );

    const formatArea = area => (area === null || area === undefined || Number.isNaN(Number(area)))
        ? '—'
        : Number(area).toLocaleString('vi-VN', { minimumFractionDigits: 0, maximumFractionDigits: 2 });

    function render(items) {
        rawItems = items || [];
        rows = el('ttStrictFilter')?.checked ? rawItems.filter(hasPrice) : rawItems;
        el('ttResultCount').textContent = `${rows.length} video`;
        el('ttExport').disabled = !rows.length;
        el('ttExportJson').disabled = !rows.length;

        if (!rows.length) {
            el('ttResultsBody').innerHTML = '<tr><td colspan="8" class="text-center text-muted py-5">Chưa có dữ liệu phù hợp.</td></tr>';
            return;
        }

        el('ttResultsBody').replaceChildren();
        for (const item of rows) {
            const tr = document.createElement('tr');
            const ts = item.postedAt ? Date.parse(item.postedAt) : NaN;
            const dateStr = Number.isNaN(ts) ? '' : new Date(ts).toLocaleDateString('vi-VN');

            const tdContent = document.createElement('td');
            tdContent.style.minWidth = '250px';
            tdContent.style.maxWidth = '380px';
            const meta = document.createElement('div');
            meta.className = 'small text-muted mb-1';
            meta.textContent = `${item.authorName || item.authorId || 'TikTok'}${dateStr ? ' · ' + dateStr : ''} · Xem: ${item.playCount ?? 0}`;
            tdContent.append(meta);

            const summaryText = (item.caption || item.transcript || item.text || 'Video BĐS TikTok').trim();
            const details = document.createElement('details');
            const summary = document.createElement('summary');
            summary.className = 'fw-semibold small';
            summary.textContent = summaryText.length > 110 ? summaryText.slice(0, 110) + '…' : summaryText;
            const pre = document.createElement('div');
            pre.className = 'small text-secondary mt-1';
            pre.style.whiteSpace = 'pre-wrap';
            pre.textContent = item.text || '';
            details.append(summary, pre);
            tdContent.append(details);
            if (item.transcript) {
                const badge = document.createElement('span');
                badge.className = 'badge bg-success-subtle text-success border border-success-subtle mt-1';
                badge.textContent = 'Đã đọc lời thoại / chữ video';
                tdContent.append(badge);
            }
            tr.append(tdContent);

            const addCell = (val, cls = 'text-nowrap') => {
                const td = document.createElement('td');
                td.className = cls;
                td.textContent = val || '—';
                tr.append(td);
            };

            addCell(item.loaiBds);

            const tdPrice = document.createElement('td');
            tdPrice.className = 'text-nowrap';
            const pv = document.createElement('div');
            pv.className = 'fw-semibold';
            pv.textContent = item.priceDisplay || '—';
            tdPrice.append(pv);
            if (item.priceSource) {
                const ps = document.createElement('div');
                ps.className = 'small text-muted';
                ps.textContent = item.priceSource;
                tdPrice.append(ps);
            }
            tr.append(tdPrice);

            addCell(formatArea(item.area));
            addCell(item.address, '');
            addCell(item.province);
            addCell(item.phone);

            const tdLink = document.createElement('td');
            if (item.postUrl) {
                const a = document.createElement('a');
                a.href = item.postUrl;
                a.target = '_blank';
                a.rel = 'noopener noreferrer';
                a.textContent = 'Mở video';
                a.className = 'btn btn-sm btn-outline-dark text-nowrap';
                tdLink.append(a);
            } else {
                tdLink.textContent = '—';
            }
            tr.append(tdLink);
            el('ttResultsBody').append(tr);
        }
    }

    async function poll() {
        if (!runId) return;
        try {
            const res = await fetch(`/api/status/${encodeURIComponent(runId)}`);
            const data = await res.json();
            message(data.message || data.status);
            if (Array.isArray(data.items)) render(data.items);
            if (['SUCCEEDED', 'ABORTED', 'FAILED'].includes(data.status)) {
                runId = null;
                setBusy(false);
                return;
            }
            setTimeout(poll, 2200);
        } catch (err) {
            message('Lỗi kiểm tra trạng thái: ' + err.message);
            setBusy(false);
        }
    }

    async function startCrawl(keyword) {
        setBusy(true);
        render([]);
        const region = el('ttRegion')?.value || 'Nghệ An';
        const rawLimit = el('ttLimit')?.value;
        const limit = rawLimit === '' ? 0 : Number(rawLimit);
        const requirePrice = Boolean(el('ttStrictFilter')?.checked);
        message(`Đang khởi chạy ngầm Playwright cho "${keyword} (ở ${region})"…`);
        try {
            const res = await fetch('/api/start', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ keyword, region, limit: Number.isNaN(limit) ? 50 : limit, requirePrice })
            });
            const data = await res.json();
            if (!res.ok) throw new Error(data.message || 'Không bắt đầu được phiên quét.');
            runId = data.runId;
            poll();
        } catch (err) {
            message(err.message);
            setBusy(false);
        }
    }

    el('ttStrictFilter')?.addEventListener('change', () => render(rawItems));
    document.querySelectorAll('.tiktok-keyword-crawl').forEach(btn =>
        btn.addEventListener('click', () => startCrawl(btn.dataset.keyword))
    );
    el('ttStop')?.addEventListener('click', async () => {
        if (!runId) return;
        el('ttStop').disabled = true;
        await fetch(`/api/stop/${encodeURIComponent(runId)}`, { method: 'POST' });
        message('Đã gửi lệnh dừng Playwright.');
    });
    el('ttExport')?.addEventListener('click', () => {
        const cell = v => '"' + String(v ?? '').replace(/^[=+@\-]/, "'$&").replaceAll('"', '""') + '"';
        const csv = [
            ['Loại BĐS', 'Khoảng giá / Giá', 'Nguồn giá', 'Diện tích (m2)', 'Địa chỉ', 'Tỉnh', 'Số điện thoại', 'Mô tả & Lời thoại video', 'Tác giả', 'URL'],
            ...rows.map(x => [x.loaiBds || '', x.priceDisplay || '', x.priceSource || '', x.area ?? '', x.address || '', x.province || '', x.phone || '', x.text || '', x.authorName || '', x.postUrl || ''])
        ];
        const url = URL.createObjectURL(new Blob(['\uFEFF' + csv.map(r => r.map(cell).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
        const a = document.createElement('a'); a.href = url; a.download = 'tiktok-bat-dong-san.csv'; a.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
    el('ttExportJson')?.addEventListener('click', () => {
        const url = URL.createObjectURL(new Blob([JSON.stringify(rows, null, 2)], { type: 'application/json;charset=utf-8' }));
        const a = document.createElement('a'); a.href = url; a.download = 'tiktok-bat-dong-san.json'; a.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
})();
</script>
</body>
</html>
""";
}

// ==================== TIKTOK PLAYWRIGHT SERVICE ====================
public sealed record TikTokVideoItem(
    string Id,
    string PostUrl,
    string Text,
    string Caption,
    string Transcript,
    string AuthorName,
    string AuthorId,
    string? PostedAt,
    long PlayCount,
    long Likes,
    long CommentCount,
    long ShareCount,
    string? LoaiBds,
    string PriceDisplay,
    string PriceSource,
    decimal? ExactPrice,
    decimal? PriceMin,
    decimal? PriceMax,
    decimal? Area,
    string Address,
    string? Province,
    string Phone);

public sealed class TikTokCrawlRunState
{
    public required string RunId { get; init; }
    public required string Owner { get; init; }
    public required string Keyword { get; init; }
    public required string RawIntentKeyword { get; init; }
    public required string TargetRegion { get; init; }
    public bool RequirePrice { get; init; }
    public volatile string Status = "RUNNING"; // RUNNING | SUCCEEDED | ABORTED | FAILED
    public volatile string Message = "Đang khởi tạo trình duyệt chạy ngầm...";
    public ConcurrentDictionary<string, TikTokVideoItem> Videos { get; } = new(StringComparer.Ordinal);
    internal ConcurrentDictionary<string, TikTokRawVideoCandidate> Candidates { get; } = new(StringComparer.Ordinal);
    public CancellationTokenSource Cts { get; } = new();
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
}

internal sealed record TikTokRawVideoCandidate(
    string Id,
    string PostUrl,
    string Caption,
    string StickerText,
    string PoiAddress,
    string AuthorName,
    string AuthorId,
    string AuthorSignature,
    string? SubtitleUrl,
    string? PlayUrl,
    string? CoverUrl,
    string? PostedAt,
    long PlayCount,
    long Likes,
    long CommentCount,
    long ShareCount)
{
    public bool Enriched { get; set; }
    public string CachedTranscript { get; set; } = "";
    public TikTokVideoItem? LastBuiltItem { get; set; }
}

/// <summary>
/// Dịch vụ cào dữ liệu TikTok chạy ẩn (Headless) bằng C# Playwright:
/// 1) Bắt gói JSON nội bộ (/api/search/general/full/)
/// 2) Tải phụ đề giọng nói tiếng Việt (ASR WebVTT) của từng video
/// 3) Với các video chưa có giá ở tiêu đề &amp; lời thoại, tự động tải luồng video .mp4 nhẹ + quét chữ trên các khung hình trong video (EasyOCR tiếng Việt / WinRT OCR)
/// 4) Đối chiếu giá Tiêu đề vs Video: nếu khớp giữ nguyên tiêu đề, nếu tiêu đề không có giá thì lấy giá đọc từ trong video ra.
/// </summary>
public sealed class TikTokPlaywrightService : IDisposable
{
    private static readonly string[] SupportedProvinces = ["Nghệ An", "Hà Tĩnh"];
    private static readonly HttpClient SubtitleHttp = CreateHttpClient();
    private readonly ConcurrentDictionary<string, TikTokCrawlRunState> _runs = new(StringComparer.Ordinal);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        return client;
    }

    public TikTokCrawlRunState StartCrawl(string owner, string keyword, int limit, string targetRegion = "Nghệ An", string? rawIntentKeyword = null, bool requirePrice = false)
    {
        CleanupOldRuns();

        var runId = "tt-" + Guid.NewGuid().ToString("N")[..16];
        var state = new TikTokCrawlRunState
        {
            RunId = runId,
            Owner = owner,
            Keyword = keyword,
            RawIntentKeyword = string.IsNullOrWhiteSpace(rawIntentKeyword) ? keyword : rawIntentKeyword.Trim(),
            TargetRegion = targetRegion == "Hà Tĩnh" ? "Hà Tĩnh" : "Nghệ An",
            RequirePrice = requirePrice
        };

        _runs[runId] = state;
        _ = Task.Run(() => ExecuteCrawlAsync(state, limit));
        return state;
    }

    public TikTokCrawlRunState? GetRun(string runId, string owner) =>
        _runs.TryGetValue(runId, out var state) && state.Owner == owner ? state : null;

    public bool AbortRun(string runId, string owner)
    {
        if (!_runs.TryGetValue(runId, out var state) || state.Owner != owner)
            return false;

        state.Message = "Đang dừng phiên cào TikTok...";
        state.Cts.Cancel();
        return true;
    }

    private void CleanupOldRuns()
    {
        var cutoff = DateTime.UtcNow.AddHours(-6);
        foreach (var kv in _runs)
        {
            if (kv.Value.CreatedUtc < cutoff && kv.Value.Status != "RUNNING")
            {
                if (_runs.TryRemove(kv.Key, out var removed))
                    removed.Cts.Dispose();
            }
        }
    }

    private static async Task<IBrowser> LaunchOptimalBrowserAsync(IPlaywright playwright)
    {
        string[] headlessArgs =
        [
            "--headless=new",
            "--disable-blink-features=AutomationControlled",
            "--disable-notifications",
            "--no-default-browser-check",
            "--lang=vi-VN"
        ];

        foreach (var channel in new[] { "chrome", "msedge" })
        {
            try
            {
                return await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    Channel = channel,
                    Headless = true,
                    Args = headlessArgs
                });
            }
            catch
            {
                // Thử trình duyệt tiếp theo
            }
        }

        return await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Args = headlessArgs
        });
    }

    private static readonly string[] NgheAnSubAreas =
    [
        "TP Vinh Nghệ An", "Phường Trường Thi TP Vinh", "Phường Hưng Dũng TP Vinh", "Phường Hưng Bình TP Vinh",
        "Phường Quán Bàu TP Vinh", "Phường Hà Huy Tập TP Vinh", "Phường Vinh Phú TP Vinh", "Phường Vinh Tân TP Vinh",
        "Phường Thành Vinh TP Vinh", "Nghi Phú TP Vinh", "Cửa Lò Nghệ An", "Nghi Lộc Nghệ An",
        "Hưng Nguyên Nghệ An", "Diễn Châu Nghệ An", "Đô Lương Nghệ An", "Quỳnh Lưu Nghệ An",
        "Nam Đàn Nghệ An", "Yên Thành Nghệ An", "Thái Hòa Nghệ An", "Hoàng Mai Nghệ An",
        "Tân Kỳ Nghệ An", "Quỳ Hợp Nghệ An", "Thanh Chương Nghệ An"
    ];

    private static readonly string[] HaTinhSubAreas =
    [
        "TP Hà Tĩnh", "Phường Thành Sen Hà Tĩnh", "Phường Bắc Hà Hà Tĩnh", "Phường Hà Huy Tập Hà Tĩnh",
        "Phường Trần Phú Hà Tĩnh", "Phường Thạch Quý Hà Tĩnh", "Thị xã Kỳ Anh Hà Tĩnh", "Thị xã Hồng Lĩnh Hà Tĩnh",
        "Nghi Xuân Hà Tĩnh", "Thạch Hà Hà Tĩnh", "Cẩm Xuyên Hà Tĩnh", "Can Lộc Hà Tĩnh",
        "Đức Thọ Hà Tĩnh", "Hương Sơn Hà Tĩnh", "Hương Khê Hà Tĩnh", "Lộc Hà Hà Tĩnh"
    ];

    private static List<string> BuildExpandedSearchQueries(TikTokCrawlRunState state)
    {
        var queries = new List<string> { state.Keyword };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { state.Keyword };

        var rawNorm = RealEstateTextExtractor.Normalize(state.RawIntentKeyword);
        string[] prefixes = rawNorm switch
        {
            "mua ban nha" => ["bán nhà", "mua bán nhà", "nhà đẹp cần bán"],
            "mua ban dat" => ["bán đất", "bán đất nền", "lô đất cần bán"],
            "mua bat dong san" => ["bất động sản", "bán nhà", "bán đất"],
            "thue nha" => ["cho thuê nhà", "cho thuê phòng trọ căn hộ"],
            "thue dat" => ["cho thuê đất", "cho thuê mặt bằng kho bãi"],
            "thue bat dong san" => ["cho thuê nhà", "cho thuê mặt bằng"],
            _ => [state.RawIntentKeyword]
        };

        var subAreas = state.TargetRegion == "Hà Tĩnh" ? HaTinhSubAreas : NgheAnSubAreas;
        foreach (var prefix in prefixes)
        {
            foreach (var area in subAreas)
            {
                var q = $"{prefix} {area}".Trim();
                if (seen.Add(q))
                    queries.Add(q);
            }
        }

        return queries;
    }

    private static async Task ExecuteCrawlAsync(TikTokCrawlRunState state, int limit)
    {
        var ct = state.Cts.Token;
        var isUnlimited = limit <= 0;
        var effectiveLimit = isUnlimited ? 5_000 : limit;
        var targetLabel = isUnlimited ? "∞" : effectiveLimit.ToString(CultureInfo.InvariantCulture);
        var pendingHandlers = new ConcurrentBag<Task>();

        try
        {
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await LaunchOptimalBrowserAsync(playwright);
            var realVersion = string.IsNullOrWhiteSpace(browser.Version) ? "131.0.0.0" : browser.Version;

            await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                UserAgent = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{realVersion} Safari/537.36",
                Locale = "vi-VN",
                TimezoneId = "Asia/Ho_Chi_Minh",
                ViewportSize = new ViewportSize { Width = 1366, Height = 860 }
            });

            await context.AddInitScriptAsync("Object.defineProperty(navigator, 'webdriver', { get: () => undefined });");

            var page = await context.NewPageAsync();

            var candidateCap = isUnlimited ? 15_000 : Math.Max(effectiveLimit * 4 + 20, 60);
            page.Response += (_, response) =>
            {
                if (ct.IsCancellationRequested) return;
                var url = response.Url;
                if (!url.Contains("/api/search/general/full", StringComparison.OrdinalIgnoreCase)
                    && !url.Contains("/api/search/general/preview", StringComparison.OrdinalIgnoreCase)
                    && !url.Contains("/api/search/item/full", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var task = Task.Run(async () =>
                {
                    try
                    {
                        if (response.Status != 200) return;
                        var body = await response.TextAsync();
                        if (string.IsNullOrWhiteSpace(body) || !body.TrimStart().StartsWith('{')) return;

                        using var doc = JsonDocument.Parse(body);
                        var added = ExtractCandidatesFromJson(doc.RootElement, state.Candidates, candidateCap);
                        if (added > 0)
                        {
                            await EnrichPendingCandidatesAsync(state, browserContext: null, includeVisualOcr: false, effectiveLimit, ct);
                            state.Message = $"Đã lọc được {state.Videos.Count}/{targetLabel} video chuẩn (đã quét {state.Candidates.Count} video)...";
                        }
                    }
                    catch
                    {
                        // Bỏ qua nếu gói tin bị ngắt hoặc không phải JSON
                    }
                });
                pendingHandlers.Add(task);
            };

            state.Message = "Đang khởi tạo phiên khách ngầm với TikTok...";
            await page.GotoAsync("https://www.tiktok.com/explore", new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 30_000
            });
            await Task.Delay(2000, ct);

            // Vượt giới hạn 30–50 video/từ khóa của TikTok Guest bằng cách tự động mở rộng quét qua từng phường/xã/huyện con
            var expandedQueries = BuildExpandedSearchQueries(state);
            var verifiedBlocked = false;

            for (var qIdx = 0; qIdx < expandedQueries.Count && state.Videos.Count < effectiveLimit && !verifiedBlocked; qIdx++)
            {
                ct.ThrowIfCancellationRequested();
                var currentQuery = expandedQueries[qIdx];
                var searchUrl = $"https://www.tiktok.com/search?q={Uri.EscapeDataString(currentQuery)}";
                state.Message = $"[Nhánh {qIdx + 1}/{expandedQueries.Count}] Đang quét \"{currentQuery}\" (đã thu {state.Videos.Count}/{targetLabel} video)...";

                var candsBeforeQuery = state.Candidates.Count;
                await page.GotoAsync(searchUrl, new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = 45_000
                });

                await Task.Delay(4500, ct);
                await Task.WhenAll(pendingHandlers);
                await TryExtractInitialRehydrationDataAsync(page, state.Candidates, candidateCap);

                if (state.Candidates.Count == candsBeforeQuery && !await HasVerificationGateAsync(page))
                {
                    try
                    {
                        var searchInput = page.Locator("input[data-e2e='search-user-input'], input[type='search']");
                        if (await searchInput.CountAsync() > 0 && await searchInput.First.IsVisibleAsync())
                        {
                            await searchInput.First.ClickAsync();
                            await searchInput.First.FillAsync(currentQuery);
                            await page.Keyboard.PressAsync("Enter");
                            await Task.Delay(4500, ct);
                            await Task.WhenAll(pendingHandlers);
                        }
                    }
                    catch { }
                }

                await EnrichPendingCandidatesAsync(state, browserContext: null, includeVisualOcr: false, effectiveLimit, ct);
                await page.Mouse.MoveAsync(680, 450);

                var idleScrolls = 0;
                const int maxScrollsPerSubQuery = 7;

                for (var step = 0; step < maxScrollsPerSubQuery && state.Videos.Count < effectiveLimit && idleScrolls < 2; step++)
                {
                    ct.ThrowIfCancellationRequested();

                    if (await HasVerificationGateAsync(page))
                    {
                        verifiedBlocked = true;
                        state.Message = $"TikTok tạm giới hạn tốc độ phiên khách — dừng an toàn (đã thu được {state.Videos.Count} video hợp lệ).";
                        break;
                    }

                    try { await page.Keyboard.PressAsync("Escape"); } catch { }

                    var before = state.Candidates.Count;
                    state.Message = $"[Nhánh {qIdx + 1}/{expandedQueries.Count}] Cuộn trang {step + 1} cho \"{currentQuery}\" (đã lọc {state.Videos.Count}/{targetLabel} video)...";

                    await page.Mouse.WheelAsync(0, 2400);
                    try { await page.EvaluateAsync("window.scrollBy(0, 2000);"); } catch { }
                    await Task.Delay(Random.Shared.Next(2400, 3900), ct);

                    await Task.WhenAll(pendingHandlers);
                    idleScrolls = state.Candidates.Count == before ? idleScrolls + 1 : 0;
                }

                // Quét bổ sung OCR khung hình cuối mỗi nhánh từ khóa
                await EnrichPendingCandidatesAsync(state, browserContext: context, includeVisualOcr: true, effectiveLimit, ct);

                if (state.Videos.Count < effectiveLimit && qIdx + 1 < expandedQueries.Count && !verifiedBlocked)
                {
                    await Task.Delay(Random.Shared.Next(1500, 2800), ct);
                }
            }

            await Task.WhenAll(pendingHandlers);

            state.Status = "SUCCEEDED";
            state.Message = state.Videos.Count > 0
                ? $"Hoàn tất! Đã lọc & bóc tách {state.Videos.Count} video BĐS hợp lệ tại {state.TargetRegion}."
                : $"Không tìm thấy video hợp lệ tại {state.TargetRegion} cho \"{state.RawIntentKeyword}\".";
        }
        catch (OperationCanceledException)
        {
            await Task.WhenAll(pendingHandlers);
            try { await EnrichPendingCandidatesAsync(state, browserContext: null, includeVisualOcr: false, effectiveLimit, CancellationToken.None); } catch { }
            state.Status = "ABORTED";
            state.Message = $"Đã dừng phiên cào TikTok (thu được {state.Videos.Count} video hợp lệ).";
        }
        catch (PlaywrightException ex)
        {
            state.Status = "FAILED";
            state.Message = "Lỗi trình duyệt Playwright: " + ex.Message;
        }
        catch (Exception ex)
        {
            state.Status = "FAILED";
            state.Message = "Lỗi khi cào dữ liệu TikTok: " + ex.Message;
        }
    }

    private static bool PassesStrictVideoFilter(TikTokVideoItem item, TikTokCrawlRunState state)
    {
        // 1. Bắt buộc đúng Tỉnh đang chọn (Nghệ An không lẫn sang Hà Tĩnh và ngược lại)
        if (string.IsNullOrWhiteSpace(item.Province) || !string.Equals(item.Province, state.TargetRegion, StringComparison.OrdinalIgnoreCase))
            return false;

        var normAll = RealEstateTextExtractor.Normalize($"{item.Caption}\n{item.Transcript}\n{item.AuthorName}\n{item.AuthorId}");
        var normProse = Regex.Replace(normAll, @"#\S+", " ");
        var intentNorm = RealEstateTextExtractor.Normalize(state.RawIntentKeyword);
        var isRentIntent = Regex.IsMatch(intentNorm, @"\bthue\b");

        // Loại bỏ tin tức hình sự / dịch vụ không phải BĐS
        if (Regex.IsMatch(normProse, @"\b(khoi to|lua dao|bat giu|tam giam|cong an|toa an|xet xu|cho thue xe|vay cuoi|ao cuoi|rap cuoi|chuyen nha|boc vac)\b"))
            return false;

        if (isRentIntent)
        {
            // Đang tìm THUÊ: loại bỏ hoàn toàn các bài rao BÁN nhà/đất
            if (Regex.IsMatch(normProse, @"\b(can ban|ban gap|ban nha|ban dat|gia ban|so do chinh chu|so hong rieng|bia hong chinh chu|phan lo|cat lo)\b"))
                return false;
            if (!Regex.IsMatch(normAll, @"\b(cho thue|can thue|tim thue|thue nha|thue dat|thue mat bang|thue can ho|thue phong|phong tro|nha tro|o ghep|chung cu mini)\b"))
                return false;

            if (intentNorm.Contains("thue nha", StringComparison.Ordinal))
            {
                if (item.LoaiBds == "Đất nền") return false;
                if (!Regex.IsMatch(normProse, @"\b(nha|phong tro|nha tro|can ho|chung cu|biet thu|ki ot|kiot)\b")) return false;
            }
            else if (intentNorm.Contains("thue dat", StringComparison.Ordinal))
            {
                if (Regex.IsMatch(normProse, @"\b(phong tro|nha tro|can ho|chung cu)\b")) return false;
                if (!Regex.IsMatch(normProse, @"\b(dat|mat bang|kho|xuong|bai)\b")) return false;
            }
        }
        else
        {
            // Đang tìm MUA BÁN: loại bỏ hoàn toàn các kênh/video Phòng trọ, Nhà trọ, Ký túc xá, Cho thuê
            var hasExplicitSale = Regex.IsMatch(normProse, @"\b(ban nha|ban dat|can ban|chao ban|gia ban|mua ban|ban lo|ban can|ra bia|sang ten)\b");
            if (Regex.IsMatch(normAll, @"\b(phong tro|nha tro|ky tuc xa|sleepbox|o ghep|tim phong|cho thue phong|thue tro)\b") && !Regex.IsMatch(normProse, @"\b(ban day tro|ban nha tro)\b"))
                return false;
            if (Regex.IsMatch(normProse, @"\b(cho thue|can thue|tim thue)\b") && !hasExplicitSale)
                return false;

            // Bắt buộc xác định được Loại BĐS chuẩn
            if (string.IsNullOrWhiteSpace(item.LoaiBds))
                return false;

            if (intentNorm.Contains("mua ban nha", StringComparison.Ordinal))
            {
                if (item.LoaiBds == "Đất nền") return false;
            }
            else if (intentNorm.Contains("mua ban dat", StringComparison.Ordinal))
            {
                if (item.LoaiBds != "Đất nền") return false;
            }
        }

        // 3. Nếu bật chế độ "Chỉ giữ video bóc tách được Giá", loại bỏ hoàn toàn mọi video không có Giá
        var hasPrice = item.PriceDisplay != "—" && (item.ExactPrice > 0 || (item.PriceMin > 0 && item.PriceMax > 0));
        if (state.RequirePrice && !hasPrice)
            return false;

        // 4. Loại bỏ video quảng cáo rỗng không có thông tin BĐS cụ thể:
        var hasArea = item.Area.HasValue;
        var hasSpecificAddress = item.Address != "—"
            && !string.Equals(item.Address, "TP Vinh", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Address, "TP Hà Tĩnh", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Address, "Nghệ An", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Address, "Hà Tĩnh", StringComparison.OrdinalIgnoreCase);

        if (!hasPrice && !hasArea && !hasSpecificAddress)
            return false;

        return true;
    }

    internal static async Task EnrichPendingCandidatesAsync(
        TikTokCrawlRunState state,
        IBrowserContext? browserContext,
        bool includeVisualOcr,
        int limit,
        CancellationToken ct)
    {
        var unenriched = state.Candidates.Values.Where(c => !c.Enriched).ToArray();
        if (unenriched.Length > 0)
        {
            using var gate = new SemaphoreSlim(6);
            var tasks = unenriched.Select(async candidate =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    candidate.Enriched = true;
                    var transcript = await DownloadWebVttTranscriptAsync(candidate.SubtitleUrl, ct);
                    candidate.CachedTranscript = transcript;
                    var built = BuildVideoItem(candidate, transcript, visualOcrText: "");
                    candidate.LastBuiltItem = built;
                    if (state.Videos.Count < limit && PassesStrictVideoFilter(built, state))
                    {
                        state.Videos[candidate.Id] = built;
                    }
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks);
        }

        if (!includeVisualOcr || !OperatingSystem.IsWindows())
            return;

        // Quét thêm khung hình / ảnh bìa cho các video đúng tỉnh nhưng chưa đọc ra Giá hoặc Diện tích
        var needVisualOcr = state.Candidates.Values
            .Where(c => (!string.IsNullOrWhiteSpace(c.PlayUrl) || !string.IsNullOrWhiteSpace(c.CoverUrl))
                && (state.Videos.TryGetValue(c.Id, out var existing)
                    ? (existing.PriceDisplay == "—" || !existing.Area.HasValue)
                    : (c.LastBuiltItem != null && c.LastBuiltItem.Province == state.TargetRegion && c.LastBuiltItem.PriceDisplay == "—")))
            .Take(8)
            .ToArray();

        if (needVisualOcr.Length == 0)
            return;

        var visualTexts = await RunVideoFrameAndCoverOcrBatchAsync(needVisualOcr, browserContext, ct);
        foreach (var candidate in needVisualOcr)
        {
            if (visualTexts.TryGetValue(candidate.Id, out var ocrText) && !string.IsNullOrWhiteSpace(ocrText))
            {
                var rebuilt = BuildVideoItem(candidate, candidate.CachedTranscript, ocrText);
                if (PassesStrictVideoFilter(rebuilt, state))
                {
                    if (state.Videos.ContainsKey(candidate.Id) || state.Videos.Count < limit)
                        state.Videos[candidate.Id] = rebuilt;
                }
                else
                {
                    state.Videos.TryRemove(candidate.Id, out _);
                }
            }
        }
    }

    private static TikTokVideoItem BuildVideoItem(
        TikTokRawVideoCandidate c,
        string transcript,
        string visualOcrText)
    {
        var allPhones = RealEstateTextExtractor.ExtractPhones($"{c.Caption}\n{c.StickerText}\n{transcript}\n{c.AuthorSignature}\n{c.AuthorName}");
        if (allPhones.Count == 0 && !string.IsNullOrWhiteSpace(visualOcrText))
            allPhones = RealEstateTextExtractor.ExtractPhones(visualOcrText);
        var phoneStr = allPhones.Count > 0 ? string.Join(", ", allPhones) : "—";

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(c.Caption))
            sb.AppendLine($"[Mô tả]: {c.Caption.Trim()}");
        if (!string.IsNullOrWhiteSpace(c.StickerText))
            sb.AppendLine($"[Chữ trên video]: {c.StickerText.Trim()}");
        if (!string.IsNullOrWhiteSpace(transcript))
            sb.AppendLine($"[Lời thoại video]: {transcript.Trim()}");
        if (!string.IsNullOrWhiteSpace(visualOcrText))
            sb.AppendLine($"[Khung hình video]: {visualOcrText.Trim()}");
        if (!string.IsNullOrWhiteSpace(c.PoiAddress))
            sb.AppendLine($"[Vị trí ghim]: {c.PoiAddress.Trim()}");
        if (allPhones.Count > 0)
            sb.AppendLine($"Liên hệ SĐT: {phoneStr}");

        var fullText = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(fullText))
            fullText = c.Caption;

        var videoInnerContent = string.Join("\n", new[] { c.StickerText, transcript, visualOcrText }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var (_, _, priceSource) = RealEstateTextExtractor.ResolveTitleAndVideoPrice(c.Caption, videoInnerContent);

        var extracted = RealEstateTextExtractor.Extract(fullText, SupportedProvinces, []);
        var loaiBds = extracted.Type;
        if (loaiBds == null && Regex.IsMatch(RealEstateTextExtractor.Normalize(fullText), @"\b(phong tro|nha tro|nha nguyen can)\b"))
        {
            loaiBds = "Nhà";
        }
        var province = extracted.Province;
        if (province == null && !string.IsNullOrWhiteSpace(c.AuthorSignature))
        {
            var sigNorm = RealEstateTextExtractor.Normalize(c.AuthorSignature);
            if (sigNorm.Contains("nghe an", StringComparison.Ordinal) || sigNorm.Contains("tp.vinh", StringComparison.Ordinal) || sigNorm.Contains("tp vinh", StringComparison.Ordinal))
                province = "Nghệ An";
            else if (sigNorm.Contains("ha tinh", StringComparison.Ordinal))
                province = "Hà Tĩnh";
        }

        var priceDisplay = extracted.ExactPrice.HasValue
            ? RealEstateTextExtractor.FormatVndReadable(extracted.ExactPrice.Value)
            : (extracted.PriceMin.HasValue || extracted.PriceMax.HasValue)
                ? RealEstateTextExtractor.FormatPriceRange(extracted.PriceMin, extracted.PriceMax)
                : "—";

        var address = RealEstateTextExtractor.ExtractAddress(fullText);
        var combinedVideoRead = string.Join(" | ", new[] { transcript, visualOcrText }.Where(x => !string.IsNullOrWhiteSpace(x)));

        return new TikTokVideoItem(
            Id: c.Id,
            PostUrl: c.PostUrl,
            Text: fullText,
            Caption: c.Caption,
            Transcript: combinedVideoRead,
            AuthorName: c.AuthorName,
            AuthorId: c.AuthorId,
            PostedAt: c.PostedAt,
            PlayCount: c.PlayCount,
            Likes: c.Likes,
            CommentCount: c.CommentCount,
            ShareCount: c.ShareCount,
            LoaiBds: loaiBds,
            PriceDisplay: priceDisplay,
            PriceSource: priceDisplay == "—" ? "" : priceSource,
            ExactPrice: extracted.ExactPrice,
            PriceMin: extracted.PriceMin,
            PriceMax: extracted.PriceMax,
            Area: extracted.Area,
            Address: address,
            Province: province,
            Phone: phoneStr);
    }

    private static async Task<string> DownloadWebVttTranscriptAsync(string? subtitleUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(subtitleUrl))
            return "";

        try
        {
            using var res = await SubtitleHttp.GetAsync(subtitleUrl, ct);
            if (!res.IsSuccessStatusCode)
                return "";

            var rawVtt = await res.Content.ReadAsStringAsync(ct);
            return ParseWebVttToPlainText(rawVtt);
        }
        catch
        {
            return "";
        }
    }

    public static string ParseWebVttToPlainText(string? rawVtt)
    {
        if (string.IsNullOrWhiteSpace(rawVtt))
            return "";

        var lines = new List<string>();
        string? prev = null;

        foreach (var rawLine in rawVtt.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (line.Length == 0) continue;
            if (line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains("-->", StringComparison.Ordinal)) continue;
            if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;

            line = Regex.Replace(line, @"<[^>]+>", " ").Trim();
            if (line.Length == 0 || string.Equals(line, prev, StringComparison.OrdinalIgnoreCase))
                continue;

            lines.Add(line);
            prev = line;
        }

        return string.Join(" ", lines).Trim();
    }

    private static async Task<Dictionary<string, string>> RunVideoFrameAndCoverOcrBatchAsync(
        IReadOnlyList<TikTokRawVideoCandidate> candidates,
        IBrowserContext? browserContext,
        CancellationToken ct)
    {
        var results = new Dictionary<string, string>(StringComparer.Ordinal);
        var tempDir = Path.Combine(Path.GetTempPath(), "nhatot-tt-vocr-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(tempDir);
            var hasMedia = false;

            foreach (var c in candidates)
            {
                if (browserContext != null && !string.IsNullOrWhiteSpace(c.PlayUrl))
                {
                    try
                    {
                        var resp = await browserContext.APIRequest.GetAsync(c.PlayUrl, new APIRequestContextOptions
                        {
                            Headers = new Dictionary<string, string> { ["Referer"] = "https://www.tiktok.com/" },
                            Timeout = 7_500
                        });
                        if (resp.Status == 200)
                        {
                            var mp4Bytes = await resp.BodyAsync();
                            if (mp4Bytes.Length is > 5_000 and <= 15_000_000)
                            {
                                await File.WriteAllBytesAsync(Path.Combine(tempDir, c.Id + ".mp4"), mp4Bytes, ct);
                                hasMedia = true;
                            }
                        }
                    }
                    catch
                    {
                        // Nếu tải .mp4 quá thời gian thì chuyển sang ảnh bìa
                    }
                }

                if (!string.IsNullOrWhiteSpace(c.CoverUrl))
                {
                    try
                    {
                        var jpgBytes = await SubtitleHttp.GetByteArrayAsync(c.CoverUrl, ct);
                        if (jpgBytes.Length > 500)
                        {
                            await File.WriteAllBytesAsync(Path.Combine(tempDir, c.Id + "_cover.jpg"), jpgBytes, ct);
                            hasMedia = true;
                        }
                    }
                    catch { }
                }
            }

            if (!hasMedia)
                return results;

            // Bước 1: Dùng OpenCV (cv2) trích nhanh 5 khung hình đầu - giữa - cuối từ các video .mp4 (~0.3s, không tốn CPU nạp PyTorch)
            await TryExtractMp4KeyframesWithOpenCvAsync(tempDir, ct);

            // Bước 2: Dùng Windows.Media.Ocr bản địa đọc siêu tốc (< 1.5s cho toàn bộ lô ảnh bìa & khung hình video)
            await TryRunWinRtImageOcrAsync(tempDir, results, ct);
        }
        catch
        {
            // An toàn tuyệt đối nếu môi trường không có OCR
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }

        return results;
    }

    private static async Task TryExtractMp4KeyframesWithOpenCvAsync(
        string tempDir,
        CancellationToken ct)
    {
        try
        {
            if (Directory.GetFiles(tempDir, "*.mp4").Length == 0)
                return;

            var pyScript = @"
import sys, os, glob, cv2
folder = sys.argv[1]
for mp4 in glob.glob(os.path.join(folder, '*.mp4')):
    vid = os.path.splitext(os.path.basename(mp4))[0]
    cap = cv2.VideoCapture(mp4)
    total = int(cap.get(cv2.CAP_PROP_FRAME_COUNT) or 0)
    frames = []
    if total > 0:
        for ratio in [0.06, 0.28, 0.52, 0.76, 0.92]:
            cap.set(cv2.CAP_PROP_POS_FRAMES, max(0, min(total - 1, int(total * ratio))))
            ok, frm = cap.read()
            if ok and frm is not None:
                frames.append(frm)
    cap.release()
    if frames:
        cv2.imwrite(os.path.join(folder, vid + '.jpg'), cv2.vconcat(frames))
";
            var pyPath = Path.Combine(tempDir, "extract_frames.py");
            await File.WriteAllTextAsync(pyPath, pyScript, new UTF8Encoding(false), ct);

            var psi = new ProcessStartInfo
            {
                FileName = "python",
                Arguments = $"\"{pyPath}\" \"{tempDir}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch { }
    }

    private static async Task TryRunWinRtImageOcrAsync(
        string tempDir,
        Dictionary<string, string> results,
        CancellationToken ct)
    {
        try
        {
            var psScript = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType=WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Foundation, ContentType=WindowsRuntime]
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($WinRtTask, $ResultType) {
    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
    $netTask = $asTask.Invoke($null, @($WinRtTask))
    $netTask.Wait(-1) | Out-Null
    $netTask.Result
}
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($null -eq $engine) { exit 0 }
Get-ChildItem -LiteralPath $args[0] -Filter '*.jpg' | ForEach-Object {
    try {
        $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($_.FullName)) ([Windows.Storage.StorageFile])
        $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
        $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
        $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
        $ocr = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
        $stream.Dispose()
        Write-Output ($_.BaseName + '||' + ($ocr.Text -replace '[\r\n]+', ' '))
    } catch {}
}
";
            var scriptPath = Path.Combine(tempDir, "ocr.ps1");
            await File.WriteAllTextAsync(scriptPath, psScript, Encoding.UTF8, ct);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\" \"{tempDir}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc == null) return;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
            var stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);

            foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var sep = line.IndexOf("||", StringComparison.Ordinal);
                if (sep <= 0) continue;
                var rawId = line[..sep].Trim();
                var id = rawId.EndsWith("_cover", StringComparison.Ordinal) ? rawId[..^6] : rawId;
                var text = line[(sep + 2)..].Trim();
                if (text.Length >= 3)
                {
                    results[id] = results.TryGetValue(id, out var prev) ? $"{prev} | {text}" : text;
                }
            }
        }
        catch { }
    }

    private static async Task<bool> HasVerificationGateAsync(IPage page)
    {
        try
        {
            var locator = page.Locator("#captcha-verify-image, .captcha_verify_container, [id*='captcha-verify']");
            return await locator.CountAsync() > 0 && await locator.First.IsVisibleAsync();
        }
        catch
        {
            return false;
        }
    }

    private static async Task TryExtractInitialRehydrationDataAsync(
        IPage page,
        ConcurrentDictionary<string, TikTokRawVideoCandidate> target,
        int limit)
    {
        try
        {
            var scriptEl = page.Locator("script#__UNIVERSAL_DATA_FOR_REHYDRATION__");
            if (await scriptEl.CountAsync() == 0) return;
            var rawJson = await scriptEl.First.TextContentAsync();
            if (string.IsNullOrWhiteSpace(rawJson)) return;

            using var doc = JsonDocument.Parse(rawJson);
            ExtractCandidatesFromJson(doc.RootElement, target, limit);
        }
        catch { }
    }

    private static async Task TryExtractDomCardsFallbackAsync(
        IPage page,
        ConcurrentDictionary<string, TikTokRawVideoCandidate> target,
        int limit)
    {
        try
        {
            var links = page.Locator("a[href*='/video/']");
            var count = await links.CountAsync();
            for (var i = 0; i < count && target.Count < limit; i++)
            {
                var el = links.Nth(i);
                var href = await el.GetAttributeAsync("href");
                if (string.IsNullOrWhiteSpace(href)) continue;

                var vidIdx = href.IndexOf("/video/", StringComparison.OrdinalIgnoreCase);
                if (vidIdx < 0) continue;
                var idPart = href[(vidIdx + 7)..].Split(['?', '/'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (idPart.Length < 5) continue;

                var authorId = "";
                var atIdx = href.IndexOf("/@", StringComparison.Ordinal);
                if (atIdx >= 0 && atIdx < vidIdx)
                    authorId = href[(atIdx + 2)..vidIdx];

                var desc = (await el.InnerTextAsync())?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(desc))
                    desc = (await el.GetAttributeAsync("title"))?.Trim() ?? "";
                if (desc.Length < 4) continue;

                var fullUrl = href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? href.Split('?')[0]
                    : "https://www.tiktok.com" + href.Split('?')[0];

                target.TryAdd(idPart, new TikTokRawVideoCandidate(
                    Id: idPart,
                    PostUrl: fullUrl,
                    Caption: desc,
                    StickerText: "",
                    PoiAddress: "",
                    AuthorName: authorId,
                    AuthorId: authorId,
                    AuthorSignature: "",
                    SubtitleUrl: null,
                    PlayUrl: null,
                    CoverUrl: null,
                    PostedAt: null,
                    PlayCount: 0,
                    Likes: 0,
                    CommentCount: 0,
                    ShareCount: 0));
            }
        }
        catch { }
    }

    internal static int ExtractCandidatesFromJson(
        JsonElement root,
        ConcurrentDictionary<string, TikTokRawVideoCandidate> target,
        int limit)
    {
        var added = 0;

        void Visit(JsonElement node)
        {
            if (target.Count >= limit) return;

            if (node.ValueKind == JsonValueKind.Object)
            {
                if (TryParseVideoCandidate(node, out var candidate) && candidate != null)
                {
                    if (target.TryAdd(candidate.Id, candidate))
                        added++;
                    return;
                }

                foreach (var prop in node.EnumerateObject())
                {
                    if (target.Count >= limit) break;
                    Visit(prop.Value);
                }
            }
            else if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in node.EnumerateArray())
                {
                    if (target.Count >= limit) break;
                    Visit(el);
                }
            }
        }

        Visit(root);
        return added;
    }

    private static bool TryParseVideoCandidate(JsonElement node, out TikTokRawVideoCandidate? candidate)
    {
        candidate = null;
        if (!node.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
            return false;
        if (!node.TryGetProperty("desc", out var descProp) || descProp.ValueKind != JsonValueKind.String)
            return false;
        if (!node.TryGetProperty("author", out var authorProp) || authorProp.ValueKind != JsonValueKind.Object)
            return false;

        var id = idProp.GetString()?.Trim() ?? "";
        if (id.Length < 5)
            return false;

        var desc = descProp.GetString()?.Trim() ?? "";
        var uniqueId = ReadString(authorProp, "uniqueId");
        var nickname = ReadString(authorProp, "nickname");
        var signature = ReadString(authorProp, "signature");

        var stickerLines = new List<string>();
        if (node.TryGetProperty("stickersOnItem", out var stickers) && stickers.ValueKind == JsonValueKind.Array)
        {
            foreach (var st in stickers.EnumerateArray())
            {
                if (st.ValueKind == JsonValueKind.Object && st.TryGetProperty("stickerText", out var stArr) && stArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var line in stArr.EnumerateArray())
                    {
                        if (line.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(line.GetString()))
                            stickerLines.Add(line.GetString()!.Trim());
                    }
                }
            }
        }
        var stickerText = string.Join(" | ", stickerLines);

        if (string.IsNullOrWhiteSpace(desc) && node.TryGetProperty("imagePost", out var imgPost) && imgPost.ValueKind == JsonValueKind.Object)
        {
            desc = ReadString(imgPost, "title");
        }

        var poiAddress = "";
        if (node.TryGetProperty("poi", out var poi) && poi.ValueKind == JsonValueKind.Object)
        {
            var pAddr = ReadString(poi, "address");
            var pName = ReadString(poi, "name");
            poiAddress = !string.IsNullOrWhiteSpace(pAddr) ? pAddr : pName;
        }

        string? subtitleUrl = null;
        string? playUrl = null;
        string? coverUrl = null;
        if (node.TryGetProperty("video", out var videoProp) && videoProp.ValueKind == JsonValueKind.Object)
        {
            subtitleUrl = PickVietnameseSubtitleUrl(videoProp);
            playUrl = PickSmallestPlayUrl(videoProp);
            coverUrl = ReadString(videoProp, "originCover");
            if (string.IsNullOrWhiteSpace(coverUrl))
                coverUrl = ReadString(videoProp, "cover");
        }

        if (desc.Length < 2 && string.IsNullOrWhiteSpace(subtitleUrl) && string.IsNullOrWhiteSpace(stickerText))
            return false;

        string? postedIso = null;
        if (node.TryGetProperty("createTime", out var ctProp))
        {
            long unix = ctProp.ValueKind == JsonValueKind.Number && ctProp.TryGetInt64(out var n) ? n
                : ctProp.ValueKind == JsonValueKind.String && long.TryParse(ctProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s
                : 0;
            if (unix > 0)
                postedIso = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime.ToString("O");
        }

        long playCount = 0, likes = 0, comments = 0, shares = 0;
        if (node.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            playCount = ReadLong(stats, "playCount");
            likes = ReadLong(stats, "diggCount");
            comments = ReadLong(stats, "commentCount");
            shares = ReadLong(stats, "shareCount");
        }

        var postUrl = !string.IsNullOrWhiteSpace(uniqueId)
            ? $"https://www.tiktok.com/@{uniqueId}/video/{id}"
            : $"https://www.tiktok.com/video/{id}";

        candidate = new TikTokRawVideoCandidate(
            Id: id,
            PostUrl: postUrl,
            Caption: desc,
            StickerText: stickerText,
            PoiAddress: poiAddress,
            AuthorName: string.IsNullOrWhiteSpace(nickname) ? uniqueId : nickname,
            AuthorId: uniqueId,
            AuthorSignature: signature,
            SubtitleUrl: subtitleUrl,
            PlayUrl: playUrl,
            CoverUrl: coverUrl,
            PostedAt: postedIso,
            PlayCount: playCount,
            Likes: likes,
            CommentCount: comments,
            ShareCount: shares);

        return true;
    }

    private static string? PickSmallestPlayUrl(JsonElement videoProp)
    {
        string? bestUrl = null;
        var bestSize = long.MaxValue;

        if (videoProp.TryGetProperty("bitrateInfo", out var bitrates) && bitrates.ValueKind == JsonValueKind.Array)
        {
            foreach (var gear in bitrates.EnumerateArray())
            {
                if (gear.ValueKind != JsonValueKind.Object) continue;
                var size = ReadLong(gear, "DataSize");
                if (size <= 0) size = ReadLong(gear, "Bitrate");
                if (!gear.TryGetProperty("PlayAddr", out var pa) || pa.ValueKind != JsonValueKind.Object) continue;
                if (!pa.TryGetProperty("UrlList", out var list) || list.ValueKind != JsonValueKind.Array) continue;

                string? firstHttp = null;
                foreach (var u in list.EnumerateArray())
                {
                    if (u.ValueKind == JsonValueKind.String && (u.GetString()?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        firstHttp = u.GetString();
                        break;
                    }
                }
                if (firstHttp != null && size > 0 && size < bestSize)
                {
                    bestSize = size;
                    bestUrl = firstHttp;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(bestUrl))
            return bestUrl;

        var fallback = ReadString(videoProp, "playAddr");
        return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
    }

    private static string? PickVietnameseSubtitleUrl(JsonElement videoProp)
    {
        if (videoProp.TryGetProperty("subtitleInfos", out var subs) && subs.ValueKind == JsonValueKind.Array)
        {
            string? fallback = null;
            foreach (var sub in subs.EnumerateArray())
            {
                if (sub.ValueKind != JsonValueKind.Object) continue;
                var url = ReadString(sub, "Url");
                if (string.IsNullOrWhiteSpace(url)) url = ReadString(sub, "url");
                if (string.IsNullOrWhiteSpace(url)) continue;

                var lang = ReadString(sub, "LanguageCodeName");
                if (lang.StartsWith("vie", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("vi", StringComparison.OrdinalIgnoreCase))
                    return url;
                fallback ??= url;
            }
            if (fallback != null) return fallback;
        }

        if (videoProp.TryGetProperty("claInfo", out var cla) && cla.ValueKind == JsonValueKind.Object
            && cla.TryGetProperty("captionInfos", out var caps) && caps.ValueKind == JsonValueKind.Array)
        {
            string? fallback = null;
            foreach (var cap in caps.EnumerateArray())
            {
                if (cap.ValueKind != JsonValueKind.Object) continue;
                var url = ReadString(cap, "url");
                if (string.IsNullOrWhiteSpace(url)) continue;

                var lang = ReadString(cap, "language");
                if (lang.StartsWith("vie", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("vi", StringComparison.OrdinalIgnoreCase))
                    return url;
                fallback ??= url;
            }
            return fallback;
        }

        return null;
    }

    private static string ReadString(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString()?.Trim() ?? "") : "";

    private static long ReadLong(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v)) return v;
        if (p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv)) return sv;
        return 0;
    }

    public void Dispose()
    {
        foreach (var kv in _runs.Values)
        {
            try { kv.Cts.Cancel(); kv.Cts.Dispose(); } catch { }
        }
        _runs.Clear();
    }
}


// ==================== REAL ESTATE TEXT EXTRACTOR ====================
public sealed record WardCandidate(string Name, string? Province);
public sealed record ExtractedProperty(decimal? ExactPrice, decimal? PriceMin, decimal? PriceMax, decimal? Area, string? Type, string? Province, string? Ward)
{
    public bool Complete => (ExactPrice.HasValue || (PriceMin.HasValue && PriceMax.HasValue)) && Area.HasValue && Type != null && Province != null && Ward != null;
}

/// <summary>Tiền xử lý văn bản &amp; lời thoại/khung hình video BĐS: đối chiếu giá Tiêu đề vs Video, bóc tách SĐT, địa chỉ, khoảng giá, diện tích, tỉnh và loại BĐS.</summary>
public static class RealEstateTextExtractor
{
    private const string Number = @"\d+(?:[.,]\d+)*";

    private static readonly Regex KeycapDigitRegex = new(@"(\d)\uFE0F?\u20E3", RegexOptions.Compiled);
    private static readonly Regex PinEmojiRegex = new(@"(?:\uD83D\uDCCD|\uD83D\uDCCC)", RegexOptions.Compiled);
    private static readonly Regex IconStripRegex = new(@"[\p{Cs}\u200B-\u200D\uFE00-\uFE0F\u20E3\u2190-\u21FF\u2300-\u27BF\u2B00-\u2BFF]+", RegexOptions.Compiled);
    private static readonly Regex HorizontalSpacesRegex = new(@"[ \t]{2,}", RegexOptions.Compiled);
    private static readonly Regex SectionHeaderRegex = new(@"(?im)^\[(?:Mô tả|Chữ trên video|Lời thoại video|Khung hình video|Chữ ảnh bìa|Vị trí ghim)\]\s*:\s*", RegexOptions.Compiled);

    private static readonly Regex PhoneCandidateRegex = new(
        @"(?<![\dA-Za-z])(?:\+?84|0|[@Oo])[\s.\-/]*(?:3|5|7|8|9)(?:[\s.\-/]*\d){8}(?!\d)",
        RegexOptions.Compiled);

    private static readonly Regex MultiWordAddressCutRegex = new(
        @"(?i)\b(?:liên\s+hệ|phù\s+hợp|thích\s+hợp|quý\s+anh\s+chị|anh\s+chị|mọi\s+người|cô\s+chú|kinh\s+doanh|buôn\s+bán|sầm\s+uất|diện\s+tích|mặt\s+tiền|tài\s+chính|pháp\s+lý|nội\s+thất|thang\s+máy|ô\s+tô|loanh\s+quanh|thành\s+phố|thị\s+trấn|thị\s+xã|nghệ\s+an|hà\s+tĩnh)\b",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, string> SpokenDigits = new(StringComparer.Ordinal)
    {
        ["khong"] = "0",
        ["linh"] = "0",
        ["le"] = "0",
        ["mot"] = "1",
        ["mos"] = "1",
        ["hai"] = "2",
        ["ba"] = "3",
        ["bon"] = "4",
        ["tu"] = "4",
        ["nam"] = "5",
        ["lam"] = "5",
        ["sau"] = "6",
        ["bay"] = "7",
        ["tam"] = "8",
        ["chin"] = "9"
    };

    private static MatchCollection Matches(string text, string pattern) => Regex.Matches(text, pattern,
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static string CleanIcons(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var decodedDigits = KeycapDigitRegex.Replace(raw, "$1");
        var noIcons = IconStripRegex.Replace(decodedDigits, " ");
        var lines = noIcons
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => HorizontalSpacesRegex.Replace(line, " ").Trim(' ', '\t', '|', '•', '▪', '▫'))
            .Where(line => line.Length > 0);
        return string.Join("\n", lines).Trim();
    }

    public static IReadOnlyList<string> ExtractPhones(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var decoded = KeycapDigitRegex.Replace(raw, "$1");
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match m in PhoneCandidateRegex.Matches(decoded))
        {
            var token = m.Value.Trim();
            if (token.StartsWith('@') || token.StartsWith('O') || token.StartsWith('o'))
                token = "0" + token[1..];
            var digits = Regex.Replace(token, @"[^\d+]", "");
            if (digits.StartsWith("+84", StringComparison.Ordinal))
                digits = "0" + digits[3..];
            else if (digits.StartsWith("84", StringComparison.Ordinal) && digits.Length == 11)
                digits = "0" + digits[2..];

            if (digits.Length == 10 && digits[0] == '0' && "35789".Contains(digits[1]) && seen.Add(digits))
                results.Add(digits);
        }
        return results;
    }

    public static string ExtractPhonesDisplay(string? raw)
    {
        var phones = ExtractPhones(raw);
        return phones.Count > 0 ? string.Join(", ", phones) : "—";
    }

    private static (string TitleSection, string VideoSection, string FullBodyWithoutPoi, string? PoiOnly, bool HasStructuredVideo) SplitStructuredSections(string raw)
    {
        if (!raw.Contains("[Lời thoại video]:", StringComparison.Ordinal)
            && !raw.Contains("[Chữ trên video]:", StringComparison.Ordinal)
            && !raw.Contains("[Khung hình video]:", StringComparison.Ordinal)
            && !raw.Contains("[Chữ ảnh bìa]:", StringComparison.Ordinal)
            && !raw.Contains("[Vị trí ghim]:", StringComparison.Ordinal)
            && !raw.Contains("[Mô tả]:", StringComparison.Ordinal))
        {
            return (raw, "", raw, null, false);
        }

        var titleSb = new StringBuilder();
        var videoSb = new StringBuilder();
        var bodySb = new StringBuilder();
        string? poi = null;

        foreach (var line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("Liên hệ SĐT:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (line.StartsWith("[Vị trí ghim]:", StringComparison.OrdinalIgnoreCase))
            {
                poi = line["[Vị trí ghim]:".Length..].Trim();
                continue;
            }
            var stripped = SectionHeaderRegex.Replace(line, "").Trim();
            if (stripped.Length == 0) continue;

            bodySb.AppendLine(stripped);
            if (line.StartsWith("[Mô tả]:", StringComparison.OrdinalIgnoreCase))
            {
                titleSb.AppendLine(stripped);
            }
            else
            {
                videoSb.AppendLine(stripped);
            }
        }

        return (titleSb.ToString().Trim(), videoSb.ToString().Trim(), bodySb.ToString().Trim(), poi, true);
    }

    private sealed record AddressParts(
        string? SubLocal,
        string? DirectStreet,
        string? Ward,
        string? District,
        string? Province,
        string? Nearby);

    private static readonly HashSet<string> AddressStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "chỉ", "cách", "gần", "sát", "cạnh", "rộng", "thoáng", "đẹp", "siêu", "cực", "kỳ", "rất", "quá",
        "vừa", "ở", "có", "đã", "đang", "sẽ", "là", "thì", "mà", "và", "hoặc", "hay", "của", "đâu", "mặt",
        "cho", "với", "tại", "thuộc", "bám", "nằm", "trong", "ngoài", "phường", "xã", "huyện", "bằng",
        "tp", "tx", "tỉnh", "nha", "nhá", "nhé", "ạ", "ơi", "luôn", "thôi", "đây", "đó", "kia",
        "này", "ấy", "đấy", "như", "hướng", "tổng", "sâu", "dài", "ngang", "giá", "mức", "tỷ",
        "tỉ", "triệu", "tr", "sổ", "bìa", "cũ", "full", "sắm", "tầng", "phòng", "ngủ", "gara",
        "oto", "xe", "đi", "ra", "vào", "tầm", "khoảng", "hơn", "nhỉnh", "lh", "zalo", "sđt",
        "sdt", "alo", "hotline", "cần", "mua", "thuê", "chào", "tuyệt", "vời", "em", "quý", "anh", "chị",
        "còn", "đoạn", "bây", "giờ", "chúng", "ta", "phía", "trước", "sau", "bên", "nhà", "đất"
    };

    private static readonly (string NormalizedKey, string WardDisplay, string DistrictDisplay, string ProvinceDisplay, bool AmbiguousWithStreet)[] KnownWards =
    [
        ("truong thi", "Phường Trường Thi", "TP Vinh", "Nghệ An", false),
        ("hung binh", "Phường Hưng Bình", "TP Vinh", "Nghệ An", false),
        ("hung dung", "Phường Hưng Dũng", "TP Vinh", "Nghệ An", false),
        ("hung phuc", "Phường Hưng Phúc", "TP Vinh", "Nghệ An", false),
        ("hung loc", "Xã Hưng Lộc", "TP Vinh", "Nghệ An", false),
        ("hung dong", "Xã Hưng Đông", "TP Vinh", "Nghệ An", false),
        ("hung chinh", "Xã Hưng Chính", "TP Vinh", "Nghệ An", false),
        ("vinh phu", "Phường Vinh Phú", "TP Vinh", "Nghệ An", false),
        ("vinh tan", "Phường Vinh Tân", "TP Vinh", "Nghệ An", false),
        ("vinh loc", "Phường Vinh Lộc", "TP Vinh", "Nghệ An", false),
        ("truong vinh", "Phường Trường Vinh", "TP Vinh", "Nghệ An", false),
        ("thanh vinh", "Phường Thành Vinh", "TP Vinh", "Nghệ An", false),
        ("nghi phu", "Phường Nghi Phú", "TP Vinh", "Nghệ An", false),
        ("nghi kim", "Xã Nghi Kim", "TP Vinh", "Nghệ An", false),
        ("nghi lien", "Xã Nghi Liên", "TP Vinh", "Nghệ An", false),
        ("nghi an", "Xã Nghi Ân", "TP Vinh", "Nghệ An", false),
        ("nghi duc", "Xã Nghi Đức", "TP Vinh", "Nghệ An", false),
        ("nghi huong", "Phường Nghi Hương", "TX Cửa Lò", "Nghệ An", false),
        ("nghi thu", "Phường Nghi Thu", "TX Cửa Lò", "Nghệ An", false),
        ("nghi thuy", "Phường Nghi Thủy", "TX Cửa Lò", "Nghệ An", false),
        ("quan bau", "Phường Quán Bàu", "TP Vinh", "Nghệ An", false),
        ("ben thuy", "Phường Bến Thủy", "TP Vinh", "Nghệ An", false),
        ("trung do", "Phường Trung Đô", "TP Vinh", "Nghệ An", false),
        ("dong vinh", "Phường Đông Vĩnh", "TP Vinh", "Nghệ An", false),
        ("doi cung", "Phường Đội Cung", "TP Vinh", "Nghệ An", true),
        ("cua nam", "Phường Cửa Nam", "TP Vinh", "Nghệ An", false),
        ("hong son", "Phường Hồng Sơn", "TP Vinh", "Nghệ An", true),
        ("le mao", "Phường Lê Mao", "TP Vinh", "Nghệ An", true),
        ("le loi", "Phường Lê Lợi", "TP Vinh", "Nghệ An", true),
        ("quang trung", "Phường Quang Trung", "TP Vinh", "Nghệ An", true),
        ("ha huy tap", "Phường Hà Huy Tập", "TP Vinh", "Nghệ An", true),
        ("nhan son", "Xã Nhân Sơn", "Đô Lương", "Nghệ An", false),
        ("bac ha", "Phường Bắc Hà", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("nam ha", "Phường Nam Hà", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("tan giang", "Phường Tân Giang", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("thach quy", "Phường Thạch Quý", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("thach linh", "Phường Thạch Linh", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("dai nai", "Phường Đại Nài", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("van yen", "Phường Văn Yên", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("thanh sen", "Phường Thành Sen", "TP Hà Tĩnh", "Hà Tĩnh", false),
        ("tran phu", "Phường Trần Phú", "TP Hà Tĩnh", "Hà Tĩnh", true)
    ];

    private static readonly (string NormalizedKey, string DistrictDisplay, string ProvinceDisplay)[] KnownDistricts =
    [
        ("tp vinh", "TP Vinh", "Nghệ An"),
        ("thanh pho vinh", "TP Vinh", "Nghệ An"),
        ("cua lo", "TX Cửa Lò", "Nghệ An"),
        ("hoang mai", "TX Hoàng Mai", "Nghệ An"),
        ("thai hoa", "TX Thái Hòa", "Nghệ An"),
        ("do luong", "Đô Lương", "Nghệ An"),
        ("dien chau", "Diễn Châu", "Nghệ An"),
        ("nghi loc", "Nghi Lộc", "Nghệ An"),
        ("hung nguyen", "Hưng Nguyên", "Nghệ An"),
        ("nam dan", "Nam Đàn", "Nghệ An"),
        ("quynh luu", "Quỳnh Lưu", "Nghệ An"),
        ("yen thanh", "Yên Thành", "Nghệ An"),
        ("thanh chuong", "Thanh Chương", "Nghệ An"),
        ("tan ky", "Tân Kỳ", "Nghệ An"),
        ("quy hop", "Quỳ Hợp", "Nghệ An"),
        ("nghia dan", "Nghĩa Đàn", "Nghệ An"),
        ("anh son", "Anh Sơn", "Nghệ An"),
        ("con cuong", "Con Cuông", "Nghệ An"),
        ("tp ha tinh", "TP Hà Tĩnh", "Hà Tĩnh"),
        ("thanh pho ha tinh", "TP Hà Tĩnh", "Hà Tĩnh"),
        ("hong linh", "TX Hồng Lĩnh", "Hà Tĩnh"),
        ("ky anh", "TX Kỳ Anh", "Hà Tĩnh"),
        ("nghi xuan", "Nghi Xuân", "Hà Tĩnh"),
        ("duc tho", "Đức Thọ", "Hà Tĩnh"),
        ("huong son", "Hương Sơn", "Hà Tĩnh"),
        ("huong khe", "Hương Khê", "Hà Tĩnh"),
        ("can loc", "Can Lộc", "Hà Tĩnh"),
        ("cam xuyen", "Cẩm Xuyên", "Hà Tĩnh"),
        ("thach ha", "Thạch Hà", "Hà Tĩnh"),
        ("loc ha", "Lộc Hà", "Hà Tĩnh")
    ];

    private static string ToVietnameseTitleCase(string phrase)
    {
        var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.All(c => char.IsDigit(c) || char.IsUpper(c))) continue;
            var lower = w.ToLower(CultureInfo.InvariantCulture);
            words[i] = char.ToUpper(lower[0], CultureInfo.InvariantCulture) + lower[1..];
        }
        return string.Join(" ", words);
    }

    private static string PrecleanBlockForAddress(string block)
    {
        var s = KeycapDigitRegex.Replace(block, "$1");
        s = Regex.Replace(s, @"#\S+", " ");
        s = Regex.Replace(s, @"(?i),\s*Vietnam\b", " ");
        s = IconStripRegex.Replace(s, " ");

        // Sửa lỗi phiên âm phổ biến của phụ đề ASR TikTok trên địa danh Nghệ An / Hà Tĩnh
        s = Regex.Replace(s, @"(?i)\bphương\s+thường\s+thi\b|\bthường\s+thi\b", "Phường Trường Thi");
        s = Regex.Replace(s, @"(?i)\bphương\s+hướng\s+dũng\b|\bhướng\s+dũng\b", "Phường Hưng Dũng");
        s = Regex.Replace(s, @"(?i)\bhồ\s+tùng\s+mẫu\b", "Hồ Tùng Mậu");
        s = Regex.Replace(s, @"(?i)\bquy\s+hợp\b", "Quỳ Hợp");
        s = Regex.Replace(s, @"(?i)\bnăm\s+đàn\b", "Nam Đàn");
        s = Regex.Replace(s, @"(?i)\bcuộc\s+lộ\b", "Quốc lộ");
        s = Regex.Replace(s, @"(?i)\bquốc\s+lộ\s+một\b", "Quốc lộ 1A");
        s = Regex.Replace(s, @"(?i)\bquốc\s+lộ\s+4\s+8\b", "Quốc lộ 48");
        s = Regex.Replace(s, @"(?i)\bquốc\s+lộ\s+4\s+6\b", "Quốc lộ 46");

        // Đổi số đếm bằng lời sau Xóm / Khối / Thôn / Lối / Ngõ
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+một\b", "$1 1");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+hai\b", "$1 2");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+ba\b", "$1 3");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+bốn\b", "$1 4");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+năm\b", "$1 5");
        s = Regex.Replace(s, @"(?i)\b(xóm|khối|thôn|tổ|lối|ngõ)\s+sáu\b", "$1 6");

        // Mở rộng chữ viết tắt địa giới hành chính
        s = Regex.Replace(s, @"\bP\.\s*", "Phường ");
        s = Regex.Replace(s, @"(?i)\bĐ\.\s*", "Đường ");
        s = Regex.Replace(s, @"\bTT\.\s*", "Thị trấn ");
        s = Regex.Replace(s, @"(?i)\bQL\.?\s*(\d{1,3}[A-Za-z]?)\b", "Quốc lộ $1");
        s = Regex.Replace(s, @"(?i)\bTP\.?\s*Vinh\b|\bthành\s+phố\s+Vinh\b", "TP Vinh");
        s = Regex.Replace(s, @"(?i)\bTP\.?\s*Hà\s+Tĩnh\b|\bthành\s+phố\s+Hà\s+Tĩnh\b", "TP Hà Tĩnh");

        return HorizontalSpacesRegex.Replace(s, " ").Trim();
    }

    private static string? TakeProperNameTokens(string tail, int minWords = 2, int maxWords = 4)
    {
        // Dừng ngay tại dấu ngắt câu / gạch ngang đầu tiên để không nối câu sau vào tên đường ("Nguyễn Khuyến - Vinh Tân", "Lý Tự Trọng. Mặt bằng")
        var punctIdx = tail.IndexOfAny([',', ';', '.', '!', '?', '…', '|', '/', '(', ')', '-', '–', '—', ':']);
        if (punctIdx >= 0)
            tail = tail[..punctIdx];

        var cut = MultiWordAddressCutRegex.Match(tail);
        if (cut.Success)
            tail = tail[..cut.Index];

        var rawTokens = tail.TrimStart().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

        var collected = new List<string>();
        foreach (var tok in rawTokens)
        {
            if (collected.Count >= maxWords) break;
            var cleanTok = tok.Trim('\'', '"');
            if (cleanTok.Length == 0) break;
            if (AddressStopWords.Contains(cleanTok)) break;
            if (Regex.IsMatch(cleanTok, @"^\d")) break;
            if (!Regex.IsMatch(cleanTok, @"^[\p{L}]+$")) break;
            collected.Add(cleanTok);
        }

        if (collected.Count < minWords)
            return null;

        return ToVietnameseTitleCase(string.Join(" ", collected));
    }

    private static AddressParts ParseAddressParts(string? rawBlock)
    {
        if (string.IsNullOrWhiteSpace(rawBlock))
            return new(null, null, null, null, null, null);

        var s = PrecleanBlockForAddress(rawBlock);
        var norm = Normalize(s);

        string? subLocal = null;
        string? directStreet = null;
        string? nearby = null;
        string? ward = null;
        string? district = null;
        string? province = null;

        // 1. KĐT / Khối / Xóm / Thôn
        var kdtMatch = Regex.Match(s, @"(?i)\b(KĐT|KDC|Khu\s+đô\s+thị)\s+([A-Za-zÀ-ỹĐđ0-9]+(?:\s+[A-Za-zÀ-ỹĐđ0-9]+){0,2})");
        if (kdtMatch.Success)
        {
            var kdtName = TakeProperNameTokens(kdtMatch.Groups[2].Value, minWords: 1, maxWords: 3);
            if (kdtName != null) subLocal = $"KĐT {kdtName}";
        }
        if (subLocal == null)
        {
            var hamletMatch = Regex.Match(s, @"(?i)\b(Khối|Xóm|Thôn)\s+(\d{1,2}|[A-Za-zÀ-ỹĐđ]+(?:\s+[A-Za-zÀ-ỹĐđ]+)?)");
            if (hamletMatch.Success)
            {
                var kind = ToVietnameseTitleCase(hamletMatch.Groups[1].Value);
                var val = hamletMatch.Groups[2].Value.Trim();
                if (int.TryParse(val, out _))
                    subLocal = $"{kind} {val}";
                else
                {
                    var hName = TakeProperNameTokens(val, minWords: 1, maxWords: 2);
                    if (hName != null) subLocal = $"{kind} {hName}";
                }
            }
        }

        // 2. Quốc lộ / Đường số (QL15A, QL7C (N5), Đường 72m, Đường N5)
        var hwMatch = Regex.Match(s, @"(?i)\b(?<hw>(?:Quốc\s+lộ|Tỉnh\s+lộ)\s+\d{1,3}[A-Za-z]?(?:\s*\(N\d+\))?|Đường\s+(?:72m|35m|N5))\b");
        if (hwMatch.Success)
        {
            var hwRaw = Regex.Replace(hwMatch.Groups["hw"].Value, @"(?i)^quốc\s+lộ", "Quốc lộ");
            hwRaw = Regex.Replace(hwRaw, @"(?i)^tỉnh\s+lộ", "Tỉnh lộ");
            hwRaw = Regex.Replace(hwRaw, @"(?i)^đường", "Đường");
            directStreet = hwRaw;
        }

        // 3. Số nhà / Lối + Tên đường (ví dụ "117 Nguyễn Viết Xuân", "lối 2 Hà Huy Tập", tránh nhầm "Quốc lộ 1A" hoặc "mã 2 / căn 2")
        if (directStreet == null)
        {
            var alleyBareMatch = Regex.Match(s, @"(?i)\b(?<loi>lối\s+\d+)\s+(?!Đường\b)(?<tail>[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-Za-zÀ-ỹĐđ]+){1,3})\b");
            if (alleyBareMatch.Success)
            {
                var stName = TakeProperNameTokens(alleyBareMatch.Groups["tail"].Value, minWords: 2, maxWords: 4);
                if (stName != null)
                    directStreet = $"{ToVietnameseTitleCase(alleyBareMatch.Groups["loi"].Value)} Đường {stName}";
            }
        }
        // 3b. Ngõ + Số/Tên đường không có chữ "Đường" ở giữa (ví dụ "ngõ Phùng Chí Kiên", "ngõ 268 Thăng Long", "ngõ Cao Lỗ")
        if (directStreet == null)
        {
            var bareNgoMatch = Regex.Match(s, @"(?i)\bngõ\s+(?:(?<ngonum>\d{1,4})\s+)?(?!Đường\b|của\b|ô\b|oto\b|rộng\b|thông\b|nông\b|\d+\s*m\b)(?<tail>[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-Za-zÀ-ỹĐđ]+){1,3})");
            if (bareNgoMatch.Success)
            {
                var stName = TakeProperNameTokens(bareNgoMatch.Groups["tail"].Value, minWords: 2, maxWords: 4);
                if (stName != null)
                {
                    var ngoNum = bareNgoMatch.Groups["ngonum"].Success ? bareNgoMatch.Groups["ngonum"].Value + " " : "";
                    directStreet = $"Ngõ {ngoNum}{stName}";
                }
            }
        }
        if (directStreet == null)
        {
            var houseMatch = Regex.Match(s, @"(?<!(?i:Quốc\s+lộ|Tỉnh\s+lộ|QL|Lối|Khối|Xóm|Thôn|Tổ|Ngõ|Mã|Căn|Tầng|Phòng|Lô)\s+)(?<![\d.,/])\b(?<num>\d{1,4}[A-Za-z]?)\s+(?<tail>(?:Đường\s+)?[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-ZĐÀ-Ỹ][a-zà-ỹđ]+){1,3})\b");
            if (houseMatch.Success)
            {
                var tailText = Regex.Replace(houseMatch.Groups["tail"].Value, @"^(?i)Đường\s+", "");
                var stName = TakeProperNameTokens(tailText, minWords: 2, maxWords: 4);
                if (stName != null && !Regex.IsMatch(stName, @"(?i)^(Tầng|Mặt|Phòng|Năm|Phút|Mét)\b"))
                    directStreet = $"{houseMatch.Groups["num"].Value} {stName}";
            }
        }

        // 4. Đường / Đại lộ / Phố + Tên riêng (chỉ lấy đúng tên đường sạch, loại bỏ mọi từ thừa xung quanh; ưu tiên tên đường cụ thể hơn tên Quốc lộ chung)
        foreach (Match sm in Regex.Matches(s, @"(?i)(?<prefix>\b(?:lối\s+\d+|ngõ(?:\s+của)?)\s+)?\b(?<kind>Đường(?:\s+kinh\s+doanh)?|Đại\s+lộ|(?<!(?:thành|mặt|dãy|khu|nhà)\s+)Phố)\s+(?!\d+\s*m\b|rộng\b|trước\b|nhựa\b|bê\s*tông\b|ô\s*tô\b|oto\b|thông\b|trục\b|dân\s*sinh\b|nội\s*bộ\b|vào\b|đi\b|bộ\b|lớn\b|to\b|quốc\s*lộ\b|ờ\b|à\b)(?<tail>\S+(?:\s+\S+){0,4})"))
        {
            var tail = sm.Groups["tail"].Value.TrimStart();
            var stName = TakeProperNameTokens(tail, minWords: 2, maxWords: 4);
            if (stName == null) continue;

            var kindLabel = sm.Groups["kind"].Value.StartsWith("Đại", StringComparison.OrdinalIgnoreCase) ? "Đại lộ"
                : sm.Groups["kind"].Value.StartsWith("Phố", StringComparison.OrdinalIgnoreCase) ? "Phố"
                : "Đường";

            var prefixRaw = sm.Groups["prefix"].Value.Trim();
            var prefixLabel = "";
            if (prefixRaw.StartsWith("lối", StringComparison.OrdinalIgnoreCase))
                prefixLabel = ToVietnameseTitleCase(prefixRaw) + " ";
            else if (prefixRaw.StartsWith("ngõ", StringComparison.OrdinalIgnoreCase))
                prefixLabel = "Ngõ ";

            var fullStreet = $"{prefixLabel}{kindLabel} {stName}";
            if (directStreet == null || directStreet.StartsWith("Quốc lộ 1A", StringComparison.OrdinalIgnoreCase))
            {
                directStreet = fullStreet;
                break;
            }
        }

        // Xác định trước Quận/Huyện/Tỉnh từ toàn khối để tránh nhầm các phường trùng tên giữa TP Vinh và TP Hà Tĩnh (như Phường Hà Huy Tập, Phường Trần Phú)
        foreach (var kd in KnownDistricts)
        {
            if (Contains(norm, kd.NormalizedKey))
            {
                district ??= kd.DistrictDisplay;
                province ??= kd.ProvinceDisplay;
                break;
            }
        }
        if (province == null)
        {
            if (Contains(norm, "ha tinh")) province = "Hà Tĩnh";
            else if (Contains(norm, "nghe an")) province = "Nghệ An";
        }

        // 5. Tra cứu Phường / Xã trong từ điển địa danh Nghệ An - Hà Tĩnh (khớp đúng tỉnh nếu đã biết)
        foreach (var kw in KnownWards)
        {
            if (!Contains(norm, kw.NormalizedKey)) continue;
            if (province != null && kw.ProvinceDisplay != province)
            {
                if (kw.NormalizedKey is "ha huy tap" or "tran phu" or "quang trung" && province == "Hà Tĩnh")
                {
                    if (!kw.AmbiguousWithStreet || Contains(norm, "phuong " + kw.NormalizedKey) || !Contains(norm, "duong " + kw.NormalizedKey))
                    {
                        ward = kw.WardDisplay;
                        district ??= "TP Hà Tĩnh";
                        break;
                    }
                }
                continue;
            }
            if (kw.AmbiguousWithStreet
                && !Contains(norm, "phuong " + kw.NormalizedKey)
                && !Contains(norm, "trung tam " + kw.NormalizedKey)
                && Contains(norm, "duong " + kw.NormalizedKey))
            {
                continue;
            }
            if (Contains(norm, "cho " + kw.NormalizedKey) && !Contains(norm, "phuong " + kw.NormalizedKey))
            {
                district ??= kw.DistrictDisplay;
                province ??= kw.ProvinceDisplay;
                continue;
            }

            ward = kw.WardDisplay;
            district ??= kw.DistrictDisplay;
            province ??= kw.ProvinceDisplay;
            break;
        }

        // 6. Bắt động Phường / Xã / Thị trấn nếu ngoài danh mục cố định (chỉ nhận tên 2 từ trở lên và không chứa từ chung "thành thị")
        if (ward == null)
        {
            foreach (Match wm in Regex.Matches(s, @"(?i)\b(?<wkind>Phường|Xã|Thị\s+trấn)\s+(?!thành\s+thị\b)(?<wtail>[^|\r\n,.;!?]{2,35})"))
            {
                var wName = TakeProperNameTokens(wm.Groups["wtail"].Value, minWords: 2, maxWords: 2);
                if (wName == null) continue;
                var wKind = wm.Groups["wkind"].Value.StartsWith("Phường", StringComparison.OrdinalIgnoreCase) ? "Phường"
                    : wm.Groups["wkind"].Value.StartsWith("Thị", StringComparison.OrdinalIgnoreCase) ? "Thị trấn"
                    : "Xã";
                ward = $"{wKind} {wName}";
                break;
            }
        }

        // 7. Tra cứu Quận / Huyện / Thành phố / Thị xã
        foreach (var kd in KnownDistricts)
        {
            if (Contains(norm, kd.NormalizedKey))
            {
                district ??= kd.DistrictDisplay;
                province ??= kd.ProvinceDisplay;
                break;
            }
        }

        if (province == null)
        {
            if (Contains(norm, "nghe an")) province = "Nghệ An";
            else if (Contains(norm, "ha tinh")) province = "Hà Tĩnh";
        }

        // 8. Mốc nổi bật ("gần sân bay Vinh", "gần chợ ...", "gần Đại học Vinh") nếu chưa có đường/phường
        if (nearby == null)
        {
            var lm = Regex.Match(s, @"(?i)\bgần\s+(sân\s+bay\s+Vinh|Quảng\s+trường(?:\s+Hồ\s+Chí\s+Minh)?|Đại\s+học\s+(?:Vinh|Y\s+Khoa\s+Vinh|Kinh\s+tế)|Bệnh\s+viện\s+(?:Cửa\s+Đông|Ba\s+Lan| Hữu\s+Nghị)|chợ\s+[A-ZĐÀ-Ỹ][a-zà-ỹđ]+(?:\s+[A-ZĐÀ-Ỹ][a-zà-ỹđ]+)?)");
            if (lm.Success)
                nearby = "Gần " + ToVietnameseTitleCase(lm.Groups[1].Value);
        }

        return new AddressParts(subLocal, directStreet, ward, district, province, nearby);
    }

    private static string ComposeAddressParts(AddressParts p)
    {
        var segments = new List<string>();

        void AddUnique(string? part)
        {
            if (string.IsNullOrWhiteSpace(part)) return;
            var normPart = Normalize(part);
            // Tránh lặp địa danh trùng tên (ví dụ "Xã Quỳ Hợp" và huyện "Quỳ Hợp")
            if (segments.Any(existing =>
            {
                var normEx = Normalize(existing);
                return normEx.Contains(normPart, StringComparison.Ordinal) || normPart.Contains(normEx, StringComparison.Ordinal);
            }))
            {
                return;
            }
            segments.Add(part);
        }

        AddUnique(p.SubLocal);
        AddUnique(p.DirectStreet);
        AddUnique(p.Ward);
        AddUnique(p.District);

        // Chỉ gắn thêm Tỉnh nếu chưa có TP Vinh / TP Hà Tĩnh hoặc là huyện/xã ngoại thành
        if (!string.IsNullOrWhiteSpace(p.Province)
            && (p.District == null || (!p.District.StartsWith("TP ", StringComparison.Ordinal) && !p.District.StartsWith("TX ", StringComparison.Ordinal))))
        {
            AddUnique(p.Province);
        }

        return segments.Count > 0 ? string.Join(", ", segments) : "";
    }

    /// <summary>
    /// Bóc tách địa chỉ chuẩn xác và sạch nhiễu:
    /// - Làm sạch từ thừa trên Tiêu đề.
    /// - Nếu Tiêu đề chưa có địa chỉ hoặc còn thiếu Đường / Phường / Huyện-TP thì tự động đọc trong Video để ghép thành địa chỉ đầy đủ, đúng chuẩn.
    /// </summary>
    public static string ExtractAddress(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return "—";

        var (titleSec, videoSec, fullBody, poi, hasStructuredVideo) = SplitStructuredSections(content);

        if (hasStructuredVideo)
        {
            var t = ParseAddressParts(titleSec);
            var v = ParseAddressParts(videoSec);

            var merged = new AddressParts(
                SubLocal: t.SubLocal ?? v.SubLocal,
                DirectStreet: t.DirectStreet ?? v.DirectStreet,
                Ward: t.Ward ?? v.Ward,
                District: t.District ?? v.District,
                Province: t.Province ?? v.Province,
                Nearby: t.Nearby ?? v.Nearby);

            // Nếu cả tiêu đề và lời thoại đều thiếu Đường & Phường, bổ sung thêm từ vị trí ghim (POI) nếu có
            if (merged.DirectStreet == null && merged.Ward == null && !string.IsNullOrWhiteSpace(poi))
            {
                var p = ParseAddressParts(poi);
                merged = merged with
                {
                    DirectStreet = merged.DirectStreet ?? p.DirectStreet,
                    Ward = merged.Ward ?? p.Ward,
                    District = merged.District ?? p.District,
                    Province = merged.Province ?? p.Province
                };
            }

            var composed = ComposeAddressParts(merged);
            if (!string.IsNullOrWhiteSpace(composed))
                return composed;
        }
        else
        {
            var single = ComposeAddressParts(ParseAddressParts(fullBody));
            if (!string.IsNullOrWhiteSpace(single))
                return single;
        }

        return "—";
    }

    public static string FormatVndReadable(decimal vnd)
    {
        if (vnd >= 1_000_000_000m)
        {
            var billions = Math.Floor(vnd / 1_000_000_000m);
            var remMillions = Math.Round((vnd - billions * 1_000_000_000m) / 1_000_000m);
            if (remMillions >= 1000m) { billions += 1m; remMillions = 0m; }
            if (remMillions <= 0m) return $"{billions:0} tỷ";
            return $"{billions:0} tỷ {remMillions:000}";
        }
        if (vnd >= 1_000_000m)
        {
            var millions = vnd / 1_000_000m;
            return millions == Math.Floor(millions) ? $"{millions:0} triệu" : $"{millions:0.##} triệu";
        }
        return $"{vnd:N0} đ";
    }

    public static string FormatPriceRange(decimal? minVnd, decimal? maxVnd)
    {
        if (!minVnd.HasValue && !maxVnd.HasValue) return "—";
        var lo = minVnd ?? maxVnd!.Value;
        var hi = maxVnd ?? minVnd!.Value;
        if (lo <= 0 && hi <= 0) return "—";
        if (lo == hi) return FormatVndReadable(lo);
        return $"{FormatVndReadable(lo)} - {FormatVndReadable(hi)}";
    }

    public static string Normalize(string text)
    {
        // Phân biệt "một tí / tí thôi / tí xíu" (= một chút) và "tỏi" (= tỷ slang) trước khi bỏ dấu
        var pre = Regex.Replace(text, @"(?i)\b(một|1)\s+tí\b|\btí\s+(thôi|xíu|nữa)\b", "một chút");
        pre = Regex.Replace(pre, @"(?i)\b(\d+(?:[.,]\d+)?)\s+tỏi\b", "$1 tỷ");
        return string.Concat(pre.ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).Replace('đ', 'd')
            .Normalize(NormalizationForm.FormC);
    }

    /// <summary>Chuẩn hóa toàn diện cách đọc giá bằng lời nói trong video TikTok &amp; lỗi OCR khung hình.</summary>
    private static string NormalizeSpokenAndOcr(string normalized)
    {
        var s = normalized;

        // 1. OCR lỗi chữ m2 thành n2 sau nhãn S / DT ("s 118n2" -> "s 118m2") và OCR dính chữ "Hö4ty" / "Hon4ty" -> "hon 4 ty"
        s = Regex.Replace(s, @"\b(s|dt|dien\s*tich)\s*[:\-]?\s*(\d{2,4})\s*n2\b", "$1 $2m2", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\bho\s*(\d{1,2})\s*(ty|ti)\b", "$1.x ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\bhon\s*(\d{1,2})\s*(ty|ti)\b", "$1.x ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 2. Số hàng chục bằng lời trước "tỷ": "mười tỷ" -> "10 tỷ", "mười lăm tỷ" -> "15 tỷ", "hai mươi tỷ" -> "20 tỷ"
        s = Regex.Replace(s, @"\bmuoi\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)\s+(?=ty\b|ti\b|phay\b|cham\b)", m =>
            "1" + SpokenDigits[m.Groups[1].Value] + " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\bmuoi\s+(?=ty\b|ti\b|phay\b|cham\b)", "10 ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(hai|ba|bon|nam|sau|bay|tam|chin)\s+muoi(?:\s+(mot|mos|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin))?\s+(?=ty\b|ti\b)", m =>
        {
            var tens = SpokenDigits[m.Groups[1].Value];
            var ones = m.Groups[2].Success ? SpokenDigits[m.Groups[2].Value] : "0";
            return tens + ones + " ";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 3. Chữ số đơn bằng lời trước "tầng / tỷ / phẩy / chấm / trăm"
        s = Regex.Replace(s, @"\b(mot|hai|ba|bon|nam|sau|bay|tam|chin)\s+(?=tang\b|ty\b|ti\b|phay\b|cham\b|tram\b)", m =>
            SpokenDigits.TryGetValue(m.Groups[1].Value, out var d) ? d + " " : m.Value,
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 4. Lược bỏ số 1 trước "tỷ" trong khẩu ngữ Nghệ An/Hà Tĩnh: "giá chỉ tỷ rưỡi", "lô này tỷ tư", "nhỉnh tỷ tám", "tài chính tỷ x"
        s = Regex.Replace(s, @"\b(gia(?:\s*chi|\s*ban|\s*chao)?|chi(?:\s*co|\s*con)?|nhinh|hon|tam|loanh\s*quanh|tai\s*chinh|nay(?:\s*con)?)\s+(?:la\s+)?ty\s+ruoi\b",
            "$1 1.5 ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(gia(?:\s*chi|\s*ban|\s*chao)?|chi(?:\s*co|\s*con)?|nhinh|hon|tam|loanh\s*quanh|tai\s*chinh|nay(?:\s*con)?)\s+(?:la\s+)?ty\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin|x+|\d{1,3})\b", m =>
        {
            var rawSub = m.Groups[2].Value;
            var sub = SpokenDigits.TryGetValue(rawSub, out var mapped) ? mapped : rawSub;
            return $"{m.Groups[1].Value} 1 ty {sub}";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 5. Hàng trăm triệu bằng lời: "8 trăm rưỡi" -> "850 triệu", "8 trăm 50 triệu" -> "850 triệu", "8 trăm triệu" -> "800 triệu", "8 trăm x" -> "8xx triệu"
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+ruoi(?:\s*(?:trieu|tr|cu))?\b", "${1}50 trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)(?:\s*muoi)?\s*(?:trieu|tr|cu)\b", m =>
            $"{m.Groups[1].Value}{SpokenDigits[m.Groups[2].Value]}0 trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+(\d{2})\s*(?:trieu|tr|cu)\b", "${1}${2} trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s+(x+)(?:\s*(?:trieu|tr|cu))?\b", "${1}${2} trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b([1-9])\s+tram\s*(?:trieu|tr|cu)\b", "${1}00 trieu", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 6. Số thập phân đọc bằng "phẩy" / "chấm" (hỗ trợ cả chữ số bằng lời đứng sau: "3 phẩy năm tỷ" -> "3.5 tỷ", "7 phẩy x tỷ" -> "7.x tỷ")
        s = Regex.Replace(s, @"\b(\d{1,2})\s+(?:phay|cham)\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)\s*(ty|ti|trieu|tr)\b", m =>
            $"{m.Groups[1].Value}.{SpokenDigits[m.Groups[2].Value]} {m.Groups[3].Value}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s+(?:phay|cham)\s+(x+|\d{1,2})\s*(ty|ti|trieu|tr)\b", "$1.$2 $3", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 7. "3 tỷ rưỡi" -> "3.5 tỷ", "5 triệu rưỡi" -> "5.5 triệu", "3 tỷ ba" -> "3 tỷ 3", "2 tỷ chín 50" -> "2 tỷ 950"
        s = Regex.Replace(s, @"\b(\d{1,2})\s*(ty|ti|trieu|tr)\s+ruoi\b", "$1.5 $2", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*(ty|ti)\s+(khong|linh|le)\s+(mot|hai|ba|bon|tu|nam|sau|bay|tam|chin)\b", m =>
            $"{m.Groups[1].Value} {m.Groups[2].Value} 0{SpokenDigits[m.Groups[4].Value]}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*(ty|ti)\s+(mot|hai|ba|bon|tu|nam|lam|sau|bay|tam|chin)(?:\s+(\d{1,2}))?\b", m =>
        {
            var d = SpokenDigits[m.Groups[3].Value];
            var tail = m.Groups[4].Success ? m.Groups[4].Value : "";
            return $"{m.Groups[1].Value} {m.Groups[2].Value} {d}{tail}";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 8. Lời thoại ASR TikTok viết tắt "giá chỉ hơn 4 T", "loanh quanh hơn 6 T", "nhỉnh 2T", "6 T x" (tránh cụm "giảm sâu hơn 2T")
        s = Regex.Replace(s, @"(?<!(?:giam|sau|bot)\s+)\b(?:gia(?:\s*chi|\s*ban)?\s+)?(?:loanh\s*quanh\s+)?(?:hon|nhinh)\s+(\d{1,2})\s*t\b(?!\s*ang)", "$1.x ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*t\s+(x+)\b", "$1.$2 ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = Regex.Replace(s, @"\b(\d{1,2})\s*t\s+(\d{1,3})\b(?!\s*(?:tang|thang|tuoi))", "$1 ty $2", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        // 9. "gia 6 x x" -> "gia 6.xx ty"
        s = Regex.Replace(s, @"\b(gia(?:\s*ban|\s*chao|\s*chi)?|tai\s*chinh)\s+(\d{1,2})\s+x\s*x(?:\s*x)?\b", "$1 $2.xx ty", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        return s;
    }

    private static decimal? ParseNumber(string value)
    {
        if (Regex.IsMatch(value, @"^\d{1,3}([.,]\d{3})+$", RegexOptions.None, TimeSpan.FromSeconds(1)))
            value = value.Replace(".", "").Replace(",", "");
        else if (value.Count(c => c is '.' or ',') <= 1) value = value.Replace(',', '.');
        else return null;
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }

    private static bool Contains(string text, string phrase) => Matches(text, @"(?<!\w)" + Regex.Escape(phrase) + @"(?!\w)").Count > 0;

    private static (decimal Min, decimal Max) BuildMaskedBillionRange(decimal billions, string knownSubDigits)
    {
        var baseVnd = billions * 1_000_000_000m;
        if (string.IsNullOrEmpty(knownSubDigits))
            return (baseVnd + 1_000_000m, baseVnd + 999_000_000m);
        if (knownSubDigits.Length == 1)
        {
            var sub = decimal.Parse(knownSubDigits, CultureInfo.InvariantCulture) * 100_000_000m;
            return (baseVnd + sub + 1_000_000m, baseVnd + sub + 99_000_000m);
        }
        var sub2 = decimal.Parse(knownSubDigits[..2], CultureInfo.InvariantCulture) * 10_000_000m;
        return (baseVnd + sub2 + 1_000_000m, baseVnd + sub2 + 9_000_000m);
    }

    /// <summary>Kiểm tra hai mức giá (hoặc khoảng giá) có khớp / nằm trong nhau không.</summary>
    public static bool PricesMatch(decimal aMin, decimal aMax, decimal bMin, decimal bMax)
    {
        if (aMin == bMin && aMax == bMax)
            return true;

        // Giao nhau (ví dụ tiêu đề ghi "6xxx tỷ" [6.001B..6.999B] và trong video đọc "6 tỷ 500" [6.5B])
        if (Math.Max(aMin, bMin) <= Math.Min(aMax, bMax))
            return true;

        // Sai số làm tròn nhỏ <= 5%
        var midA = (aMin + aMax) / 2m;
        var midB = (bMin + bMax) / 2m;
        var maxMid = Math.Max(midA, midB);
        return maxMid > 0 && Math.Abs(midA - midB) / maxMid <= 0.05m;
    }

    /// <summary>
    /// Đối chiếu giá giữa Tiêu đề video và Nội dung đọc trong video theo đúng quy tắc:
    /// - Nếu giá trong video khớp với tiêu đề video -> giữ nguyên giá của tiêu đề.
    /// - Nếu tiêu đề không có giá -> lấy giá đã đọc được từ trong video ra.
    /// - Nếu tiêu đề có giá mà video không nêu giá -> giữ nguyên giá của tiêu đề.
    /// </summary>
    public static (decimal? PriceMin, decimal? PriceMax, string PriceSource) ResolveTitleAndVideoPrice(
        string? titleOrCaption,
        string? videoInnerContent)
    {
        var titleNorm = string.IsNullOrWhiteSpace(titleOrCaption)
            ? ""
            : NormalizeSpokenAndOcr(Normalize(CleanIcons(titleOrCaption)).Replace('²', '2'));
        var videoNorm = string.IsNullOrWhiteSpace(videoInnerContent)
            ? ""
            : NormalizeSpokenAndOcr(Normalize(CleanIcons(videoInnerContent)).Replace('²', '2'));

        var (tLo, tHi) = titleNorm.Length > 0 ? ExtractPriceRangeFromNormalized(titleNorm) : (null, null);
        var (vLo, vHi) = videoNorm.Length > 0 ? ExtractPriceRangeFromNormalized(videoNorm) : (null, null);

        if (tLo.HasValue && tHi.HasValue)
        {
            if (vLo.HasValue && vHi.HasValue)
            {
                if (PricesMatch(tLo.Value, tHi.Value, vLo.Value, vHi.Value))
                    return (tLo, tHi, "Khớp tiêu đề & video");

                // Trường hợp tiêu đề chỉ ghi số cọc nhỏ (< 500tr) nhưng trong video nói rõ tổng giá bán tiền tỷ -> lấy tổng giá trong video;
                // còn lại giữ nguyên mức giá đã ghi trên tiêu đề
                if (tHi.Value < 500_000_000m && vLo.Value >= 800_000_000m)
                    return (vLo, vHi, "Đọc từ trong video");

                return (tLo, tHi, "Từ tiêu đề video");
            }
            return (tLo, tHi, "Từ tiêu đề video");
        }

        if (vLo.HasValue && vHi.HasValue)
            return (vLo, vHi, "Đọc từ trong video");

        return (null, null, "");
    }

    public static (decimal? ExactPrice, decimal? PriceMin, decimal? PriceMax) ExtractPriceInfo(string? rawContent)
    {
        var (lo, hi) = ExtractPriceRange(rawContent);
        if (!lo.HasValue || !hi.HasValue) return (null, null, null);
        return lo.Value == hi.Value ? (lo.Value, null, null) : (null, lo.Value, hi.Value);
    }

    public static (decimal? PriceMin, decimal? PriceMax) ExtractPriceRange(string? rawContent)
    {
        if (string.IsNullOrWhiteSpace(rawContent)) return (null, null);
        var (titleSec, videoSec, fullBody, _, hasStructuredVideo) = SplitStructuredSections(rawContent);

        if (hasStructuredVideo)
        {
            var (lo, hi, _) = ResolveTitleAndVideoPrice(titleSec, videoSec);
            return (lo, hi);
        }

        var fullNorm = NormalizeSpokenAndOcr(Normalize(CleanIcons(fullBody)).Replace('²', '2'));
        return ExtractPriceRangeFromNormalized(fullNorm);
    }

    private static (decimal? PriceMin, decimal? PriceMax) ExtractPriceRangeFromNormalized(string normalizedText)
    {
        var hasSaleIntent = Matches(normalizedText, @"\b(ban\s+nha|ban\s+dat|can\s+ban|chao\s+ban|gia\s+ban|sang\s+nhuong)\b").Count > 0;
        var isRentalContext = !hasSaleIntent && Matches(normalizedText, @"\b(cho\s+thue|can\s+thue|tim\s+thue|thue\s+nha|thue\s+dat|thue\s+can\s+ho|thue\s+chung\s+cu|thue\s+mat\s+bang|phong\s+tro|nha\s+tro)\b").Count > 0;

        // Loại bỏ cục bộ các cụm đơn giá /m2 để không làm hỏng tổng giá nếu lời thoại video nhắc cả hai ("25tr/m2, tổng 2.5 tỷ")
        var priceText = Regex.Replace(
            normalizedText,
            @"(?<![\w.,])" + Number + @"\s*(?:ty|ti|trieu|tr|cu|vnd|dong)?\s*(?:/\s*(?:m2|met)\b|\b(?:moi|tren|1|mot)\s+m2\b)",
            " ",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        // Với bài BÁN (không phải cho thuê), loại bỏ cục bộ cụm trả góp / dòng tiền theo tháng ("5 triệu mỗi tháng") thay vì hủy toàn bộ lời thoại
        if (!isRentalContext)
        {
            priceText = Regex.Replace(
                priceText,
                @"(?<![\w.,])" + Number + @"\s*(?:ty|ti|trieu|tr|cu|vnd|dong)\s*(?:/\s*(?:thang|th|nam|ngay)\b|\b(?:moi|tren|1|mot)\s+(?:thang|nam|ngay)\b)",
                " ",
                RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1));
        }

        // Loại bỏ cụm giảm giá / cắt lỗ / đặt cọc / vay ngân hàng ("giảm sâu hơn 2 tỷ", "cọc 100 triệu")
        priceText = Regex.Replace(
            priceText,
            @"\b(?:giam(?:\s+sau)?(?:\s+hon)?|cat\s+lo|bot(?:\s+loc)?|chiet\s+khau|dat\s+coc|coc(?:\s+truoc)?|tra\s+truoc|ho\s+tro\s+vay|vay(?:\s+ngan\s+hang)?)\s+(?:hon\s+|toi\s+|den\s+)?\d+(?:[.,](?:\d+|x+))?\s*(?:ty|ti|t\b|trieu|tr\b|cu\b)",
            " ",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        // 1. Dạng "1 tỷ 7xx", "4 tỷ xxx", "1 tỷ 75x"
        var maskedAfterTy = Matches(priceText, @"(?<![\w.,])(?<maj>\d{1,4})\s*(?:ty|ti)\s*(?<sub>\d{0,2})x+(?:\s*(?:trieu|tr))?(?!\w)");
        if (maskedAfterTy.Count >= 1)
        {
            var maj = decimal.Parse(maskedAfterTy[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = maskedAfterTy[0].Groups["sub"].Value;
            return BuildMaskedBillionRange(maj, sub);
        }

        // 2. Dạng "1.7xx tỷ", "7.x tỷ", "6xxx tỷ"
        var maskedBeforeTy = Matches(priceText, @"(?<![\w.,])(?<maj>\d{1,4})(?:[.,](?<sub>\d{0,2}))?x+\s*(?:ty|ti)(?![a-z])");
        if (maskedBeforeTy.Count >= 1)
        {
            var maj = decimal.Parse(maskedBeforeTy[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = maskedBeforeTy[0].Groups["sub"].Value;
            return BuildMaskedBillionRange(maj, sub);
        }

        // 3. Dạng "8xx triệu", "85x tr"
        var maskedTrieu = Matches(priceText, @"(?<![\w.,])(?<known>\d{1,2})(?<xs>x{1,2})\s*(?:trieu|tr|cu)(?!\w)");
        if (maskedTrieu.Count >= 1)
        {
            var known = maskedTrieu[0].Groups["known"].Value;
            if (known.Length == 1)
            {
                var baseVal = decimal.Parse(known, CultureInfo.InvariantCulture) * 100_000_000m;
                return (baseVal + 1_000_000m, baseVal + 99_000_000m);
            }
            var baseVal2 = decimal.Parse(known, CultureInfo.InvariantCulture) * 10_000_000m;
            return (baseVal2 + 1_000_000m, baseVal2 + 9_000_000m);
        }

        // 4. Dạng viết tắt sau nhãn: "giá bán: 4.x", "tài chính 1.7x"
        var shortLabeledTy = Matches(priceText, @"\b(?:gia\s*ban|gia\s*chao|tai\s*chinh|gia)\s*[:\-]?\s*(?<maj>\d{1,2})[.,](?<sub>\d{0,2})x+\b");
        if (shortLabeledTy.Count >= 1)
        {
            var maj = decimal.Parse(shortLabeledTy[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = shortLabeledTy[0].Groups["sub"].Value;
            return BuildMaskedBillionRange(maj, sub);
        }

        // 5. Khoảng giá tường minh: "1.7 - 1.8 tỷ", "800 - 900 triệu"
        var explicitRange = Matches(priceText, @"(?<![\w.,])(?<n1>" + Number + @")\s*(?:-|–|den|toi)\s*(?<n2>" + Number + @")\s*(?<unit>ty|ti|trieu|tr)\b");
        if (explicitRange.Count == 1)
        {
            var n1 = ParseNumber(explicitRange[0].Groups["n1"].Value);
            var n2 = ParseNumber(explicitRange[0].Groups["n2"].Value);
            var mult = explicitRange[0].Groups["unit"].Value is "ty" or "ti" ? 1_000_000_000m : 1_000_000m;
            if (n1.HasValue && n2.HasValue && n1.Value <= n2.Value)
                return (n1.Value * mult, n2.Value * mult);
        }

        // 6. Ưu tiên mức giá chốt hiện tại ("chỉ còn 3,8 tỷ", "nay bán 3 tỷ 3", "giá chào bán ... là 2,8 tỷ")
        var currentAskingCompound = Matches(priceText, @"\b(?:chi\s*con|nay\s*(?:ban|con|giam\s*con)|gia\s*(?:chi(?:\s*co)?(?:\s*la)?|ban|chao)?|chao\s*ban[^.;!\r\n]{0,35}?la|tong\s*gia|tai\s*chinh)\s*[:\-]?\s*(?<maj>\d{1,4})\s*(?:ty|ti)\s*(?<min>\d{1,3})(?:\s*(?:trieu|tr))?(?![a-z0-9])");
        if (currentAskingCompound.Count >= 1)
        {
            var m = currentAskingCompound[0];
            var maj = decimal.Parse(m.Groups["maj"].Value, CultureInfo.InvariantCulture);
            var minVal = decimal.Parse(m.Groups["min"].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
            var exact = maj * 1_000_000_000m + minVal * 1_000_000m;
            return (exact, exact);
        }

        // 7. Dạng chính xác gộp: "1 tỷ 750", "3ty3", "1ty390#nhadat" (và "5tr5" khi cho thuê)
        var compoundMatches = Matches(priceText, @"(?<![\w.,])(?<maj>\d{1,4})\s*(?<unit>ty|ti|trieu|tr)\s*(?<min>\d{1,3})(?:\s*(?:trieu|tr|nghin|k))?(?![a-z0-9])");
        if (compoundMatches.Count >= 1)
        {
            var m = compoundMatches[0];
            var maj = decimal.Parse(m.Groups["maj"].Value, CultureInfo.InvariantCulture);
            var isBillion = m.Groups["unit"].Value is "ty" or "ti";
            var minVal = decimal.Parse(m.Groups["min"].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
            var exact = isBillion
                ? maj * 1_000_000_000m + minVal * 1_000_000m
                : maj * 1_000_000m + minVal * 1_000m;
            return (exact, exact);
        }

        // 8. Ưu tiên câu chốt giá mới nhất nếu lời thoại nhắc giá cũ -> giá mới ("trước 4 tỷ nay chỉ còn 3,5 tỷ")
        var discountedToPrice = Matches(priceText, @"\b(?:chi\s*con|nay\s*(?:con|ban)|ha\s*(?:xuong\s*)?con)\s*(?<n>" + Number + @")\s*(?<unit>ty|ti|trieu|tr)\b");
        if (discountedToPrice.Count >= 1)
        {
            var last = discountedToPrice[^1];
            var n = ParseNumber(last.Groups["n"].Value);
            var mult = last.Groups["unit"].Value is "ty" or "ti" ? 1_000_000_000m : 1_000_000m;
            if (n.HasValue)
            {
                var exact = n.Value * mult;
                return (exact, exact);
            }
        }

        var labeledPrice = Matches(priceText, @"\b(?:gia\s*(?:ban|chao|chi)?|muc\s*gia[^.;!\r\n]{0,35}?la|chao\s*ban(?:\s+[^.;!\r\n\d]{0,30}?)?|tong\s*gia|tai\s*chinh)\s*[:\-]?\s*(?:chi\s+|la\s+|khoang\s+|tam\s+|loanh\s*quanh\s+)?(?<n>" + Number + @")\s*(?<unit>ty|ti|trieu|tr)\b");
        if (labeledPrice.Count >= 1)
        {
            var n = ParseNumber(labeledPrice[0].Groups["n"].Value);
            var mult = labeledPrice[0].Groups["unit"].Value is "ty" or "ti" ? 1_000_000_000m : 1_000_000m;
            if (n.HasValue)
            {
                var exact = n.Value * mult;
                return (exact, exact);
            }
        }

        // 9. Dạng chuẩn một con số: "2,5 tỷ", "850 triệu"
        var priceMatches = Matches(priceText, @"(?<![\w.,])(?<n>" + Number + @")\s*(?<unit>ty|ti|trieu|tr|cu|vnd|dong)(?!\w)");
        var prices = priceMatches.Select(m =>
        {
            var n = ParseNumber(m.Groups["n"].Value);
            var multiplier = m.Groups["unit"].Value switch { "ty" or "ti" => 1_000_000_000m, "trieu" or "tr" or "cu" => 1_000_000m, _ => 1m };
            return n <= 9999999999999999.99m / multiplier ? n * multiplier : null;
        }).Where(p => p.HasValue).Select(p => p!.Value).Distinct().ToArray();

        if (prices.Length >= 1) return (prices[0], prices[0]);

        // 10. Dạng viết tắt TikTok "tài chính 2.5T", "giá 3T2", "chỉ 4T"
        var shortT = Matches(priceText, @"\b(?:tai\s*chinh|gia(?:\s*chi|\s*ban)?|chi(?:\s*co)?)\s*[:\-]?\s*(?<maj>\d{1,2})(?:[.,](?<sub>\d{1,2}))?\s*t\b(?!\s*ang)");
        if (shortT.Count >= 1)
        {
            var maj = decimal.Parse(shortT[0].Groups["maj"].Value, CultureInfo.InvariantCulture);
            var sub = shortT[0].Groups["sub"].Success
                ? decimal.Parse(shortT[0].Groups["sub"].Value.PadRight(3, '0'), CultureInfo.InvariantCulture) * 1_000_000m
                : 0m;
            var exact = maj * 1_000_000_000m + sub;
            return (exact, exact);
        }

        return (null, null);
    }

    private static decimal? ExtractAreaFromNormalized(string text)
    {
        var areas = Matches(text, @"(?<![\w.,])(?<n>" + Number + @")\s*(?:m2|met vuong)(?!\w)")
            .Select(m => ParseNumber(m.Groups["n"].Value))
            .Where(n => n is >= 10m and <= 9999999999.99m)
            .Distinct()
            .ToArray();
        return areas.Length >= 1 ? areas[0] : null;
    }

    private static string? ExtractTypeFromNormalized(string text)
    {
        var withoutHashtags = Regex.Replace(text, @"#\S+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var proseForType = Regex.Replace(
            withoutHashtags,
            @"\b(?:(?:re|tot|dep|rong)\s+hon\s+(?:chung\s+cu|can\s+ho|biet\s+thu)|(?:phu\s+hop|thich\s+hop|co\s+the\s+lam|lam|xay(?:\s+dung)?)\s+[^.;!\r\n#]{0,60}?(?:biet\s+thu(?:\s+vuon)?|chung\s+cu|can\s+ho))\b",
            " ",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        var fromProse = new[]
        {
            ("Biệt thự", new[] { "biet thu" }),
            ("Chung cư", new[] { "chung cu" }),
            ("Căn hộ", new[] { "can ho" }),
            ("Đất nền", new[] { "ban dat", "mua dat", "lo dat", "dat nen", "dat dep", "dat mat tien", "dat tho cu", "dat dau gia", "tach 2 lo", "tach 3 lo", "dat 2 mat tien" }),
            ("Nhà", new[] { "ban nha", "mua nha", "thue nha", "can nha", "can goc", "can lien ke", "nha pho", "nha rieng", "nha dep", "nha mat tien", "nha trung tam", "nha duong", "nha 1 tang", "nha 2 tang", "nha 3 tang", "nha 4 tang", "nha 5 tang", "nha cap 4" })
        }.Where(t => t.Item2.Any(p => Contains(proseForType, p)))
         .Select(t => t.Item1)
         .FirstOrDefault();

        if (fromProse != null)
            return fromProse;

        if (text.Contains("#bietthu", StringComparison.Ordinal)) return "Biệt thự";
        if (text.Contains("#chungcu", StringComparison.Ordinal)) return "Chung cư";
        if (text.Contains("#canho", StringComparison.Ordinal)) return "Căn hộ";
        if (text.Contains("#datnen", StringComparison.Ordinal) || text.Contains("#datthocu", StringComparison.Ordinal)) return "Đất nền";
        return null;
    }

    private static bool HasNgheAnPlace(string s) =>
        Contains(s, "nghe an") || Contains(s, "tp vinh") || Contains(s, "tp.vinh") || Contains(s, "thanh pho vinh")
        || Contains(s, "cua lo") || Contains(s, "do luong") || Contains(s, "dien chau") || Contains(s, "nghi loc")
        || Contains(s, "hung nguyen") || Contains(s, "quynh luu") || Contains(s, "quy hop") || Contains(s, "nam dan")
        || Contains(s, "tan ky") || Contains(s, "yen thanh") || Contains(s, "thanh chuong") || Contains(s, "thai hoa")
        || Contains(s, "hoang mai") || Contains(s, "nghia dan") || Contains(s, "anh son") || Contains(s, "con cuong")
        || Contains(s, "truong thi") || Contains(s, "hung binh") || Contains(s, "hung dung") || Contains(s, "vinh phu")
        || Contains(s, "vinh tan") || Contains(s, "vinh loc") || Contains(s, "truong vinh") || Contains(s, "thanh vinh")
        || Contains(s, "nghi phu") || Contains(s, "nghi kim") || Contains(s, "quan bau") || Contains(s, "ben thuy");

    private static bool HasHaTinhPlace(string s) =>
        Contains(s, "ha tinh") || Contains(s, "tp ha tinh") || Contains(s, "thanh pho ha tinh")
        || Contains(s, "hong linh") || Contains(s, "ky anh") || Contains(s, "nghi xuan") || Contains(s, "duc tho")
        || Contains(s, "huong son") || Contains(s, "huong khe") || Contains(s, "can loc") || Contains(s, "cam xuyen")
        || Contains(s, "thach ha") || Contains(s, "loc ha") || Contains(s, "vu quang") || Contains(s, "thanh sen")
        || Contains(s, "bac ha") || Contains(s, "nam ha") || Contains(s, "tan giang") || Contains(s, "thach quy")
        || Contains(s, "thach linh") || Contains(s, "dai nai") || Contains(s, "van yen");

    private static string? ExtractProvinceFromNormalized(string text, IReadOnlyList<string> provinces)
    {
        // 1. Ưu tiên tuyệt đối phần câu văn địa chỉ thật (bỏ hashtag spam kiểu #bdsnghean #bdshatinh gắn chung mọi bài)
        var prose = Regex.Replace(text, @"#\S+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        var proseProvinces = provinces.Where(p => Contains(prose, Regex.Replace(Normalize(p),
            @"^(?:tinh|thanh pho)\s+", "", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))).Distinct().ToArray();
        if (proseProvinces.Length == 1)
            return proseProvinces[0];

        var hasHaTinh = HasHaTinhPlace(prose);
        var hasNgheAn = HasNgheAnPlace(prose);
        if (hasHaTinh && !hasNgheAn) return "Hà Tĩnh";
        if (hasNgheAn && !hasHaTinh) return "Nghệ An";

        // 2. Nếu câu văn không ghi địa danh mới xét đến hashtag
        var tagHaTinh = Regex.IsMatch(text, @"(?:#|\b)(?:bds|nhadat)?(?:hatinh|tphatinh|honglinh|kyanh|ductho)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var tagNgheAn = Regex.IsMatch(text, @"(?:#|\b)(?:bds|nhadat)?(?:nghean|tpvinh|bdsvinh|cualo|doluong)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (tagHaTinh && !tagNgheAn) return "Hà Tĩnh";
        if (tagNgheAn && !tagHaTinh) return "Nghệ An";

        return null;
    }

    public static ExtractedProperty Extract(string content, IReadOnlyList<string> provinces, IReadOnlyList<WardCandidate> wards)
    {
        var (titleRaw, videoRaw, fullRaw, poiRaw, hasStructuredVideo) = SplitStructuredSections(content ?? "");
        var titleNorm = NormalizeSpokenAndOcr(Normalize(CleanIcons(titleRaw)).Replace('²', '2'));
        var fullNorm = NormalizeSpokenAndOcr(Normalize(CleanIcons(fullRaw + (poiRaw != null ? "\n" + poiRaw : ""))).Replace('²', '2'));

        var area = (titleNorm.Length > 0 ? ExtractAreaFromNormalized(titleNorm) : null) ?? ExtractAreaFromNormalized(fullNorm);

        decimal? rawLo, rawHi;
        if (hasStructuredVideo)
        {
            (rawLo, rawHi, _) = ResolveTitleAndVideoPrice(titleRaw, videoRaw);
        }
        else
        {
            (rawLo, rawHi) = ExtractPriceRangeFromNormalized(fullNorm);
        }

        decimal? exactPrice = rawLo.HasValue && rawHi.HasValue && rawLo.Value == rawHi.Value ? rawLo.Value : null;
        decimal? priceMin = rawLo.HasValue && rawHi.HasValue && rawLo.Value != rawHi.Value ? rawLo.Value : null;
        decimal? priceMax = rawLo.HasValue && rawHi.HasValue && rawLo.Value != rawHi.Value ? rawHi.Value : null;

        var detectedType = (titleNorm.Length > 0 ? ExtractTypeFromNormalized(titleNorm) : null) ?? ExtractTypeFromNormalized(fullNorm);
        var province = (titleNorm.Length > 0 ? ExtractProvinceFromNormalized(titleNorm, provinces) : null) ?? ExtractProvinceFromNormalized(fullNorm, provinces);

        var foundWards = wards.Where(w => province != null && w.Province == province)
            .Where(w =>
            {
                var name = Normalize(w.Name);
                var bare = Regex.Replace(name, @"^(?:phuong|xa|thi tran)\s+", "");
                return Contains(fullNorm, name.StartsWith("phuong ") || name.StartsWith("xa ") || name.StartsWith("thi tran ")
                        ? name : "phuong " + name)
                    || Contains(fullNorm, "xa " + bare)
                    || Contains(fullNorm, "p. " + bare)
                    || Contains(fullNorm, "p." + bare);
            }).Distinct().ToArray();
        var ward = foundWards.Length == 1 ? foundWards[0].Name : null;
        return new(exactPrice, priceMin, priceMax, area, detectedType, province, ward);
    }
}
