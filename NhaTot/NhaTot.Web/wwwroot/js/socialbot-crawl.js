(() => {
    const el = id => document.getElementById(id);
    const setStatus = text => {
        if (el('crawlConnectionStatus')) el('crawlConnectionStatus').textContent = text;
    };

    async function refreshRuns() {
        const tbody = el('crawlRunsBody');
        if (!tbody) return;
        try {
            const response = await fetch('/Admin/SocialBot/CrawlStatus');
            if (!response.ok) return;
            const data = await response.json();
            const runs = data.runs || [];
            if (!runs.length) {
                tbody.innerHTML = '<tr><td colspan="6" class="text-center text-muted py-5">Chưa có lượt quét nào được ghi nhận.</td></tr>';
                return;
            }
            tbody.replaceChildren();
            for (const r of runs) {
                const tr = document.createElement('tr');
                const tdId = document.createElement('td');
                tdId.textContent = `#${r.id}`;
                const tdSource = document.createElement('td');
                tdSource.textContent = r.sourceName || 'Tất cả nguồn';
                const tdTrigger = document.createElement('td');
                tdTrigger.textContent = r.triggerType || '';
                const tdStatus = document.createElement('td');
                tdStatus.textContent = r.stopReason ? `${r.status}: ${r.stopReason}` : (r.status || '');
                const tdCounts = document.createElement('td');
                tdCounts.textContent = `${r.discoveredCount} / ${r.insertedCount} / ${r.duplicateCount} / ${r.errorCount}`;
                const tdTime = document.createElement('td');
                tdTime.className = 'small text-nowrap';
                tdTime.textContent = r.startedAtUtc ? new Date(r.startedAtUtc).toLocaleString('vi-VN') : '—';
                tr.append(tdId, tdSource, tdTrigger, tdStatus, tdCounts, tdTime);
                tbody.append(tr);
            }
        } catch {
            // Bỏ qua lỗi mạng tạm thời khi làm mới nhật ký.
        }
    }

    const runBtn = el('crawlRunNow');
    if (runBtn) {
        runBtn.addEventListener('click', async () => {
            runBtn.disabled = true;
            setStatus('Đang thực hiện quét nguồn công khai...');
            try {
                const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
                const sourceId = el('crawlSourceSelect')?.value || '';
                const body = new URLSearchParams();
                if (sourceId) body.set('sourceId', sourceId);
                const response = await fetch('/Admin/SocialBot/RunNow', {
                    method: 'POST',
                    headers: { 'RequestVerificationToken': token },
                    body
                });
                const result = await response.json().catch(() => ({}));
                if (!response.ok) throw new Error(result.message || 'Không thực hiện được lượt quét.');
                const detail = result.stopReason ? ` (${result.stopReason})` : '';
                setStatus(`Trạng thái: ${result.status}${detail}. Phát hiện ${result.discoveredCount}, mới ${result.insertedCount}, trùng ${result.duplicateCount}, lỗi ${result.errorCount}.`);
                await refreshRuns();
            } catch (err) {
                setStatus(err.message || 'Lỗi khi quét dữ liệu.');
            } finally {
                runBtn.disabled = false;
            }
        });
    }

    const refreshBtn = el('crawlRefreshStatus');
    if (refreshBtn) {
        refreshBtn.addEventListener('click', refreshRuns);
    }
})();
