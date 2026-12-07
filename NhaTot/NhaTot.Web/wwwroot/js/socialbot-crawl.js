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

    const fbCheck = el('msSrcFacebook');
    const fbCustomBox = el('msCustomFbBox');
    if (fbCheck && fbCustomBox) {
        const syncFbBox = () => {
            fbCustomBox.style.display = fbCheck.checked ? '' : 'none';
        };
        fbCheck.addEventListener('change', syncFbBox);
        syncFbBox();
    }

    const msBtn = el('btnRunMultiSource');
    if (msBtn) {
        msBtn.addEventListener('click', async () => {
            const msStatus = el('msStatus');
            const selectedSources = Array.from(document.querySelectorAll('.ms-src:checked')).map(x => x.value);
            if (!selectedSources.length) {
                if (msStatus) msStatus.textContent = 'Vui lòng chọn ít nhất 1 nguồn.';
                return;
            }
            const maxItems = Number(el('msMaxItems')?.value || 20);
            msBtn.disabled = true;
            if (msStatus) msStatus.textContent = `Đang chạy Playwright trên ${selectedSources.join(', ')} (tối đa ${maxItems} bài/nguồn)...`;
            try {
                const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
                const response = await fetch('/Admin/SocialBot/RunMultiSource', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'RequestVerificationToken': token
                    },
                    body: JSON.stringify({
                        keyword: el('msKeyword')?.value || 'mua bán nhà đất',
                        province: el('msProvince')?.value || 'Nghệ An',
                        transactionType: el('msTx')?.value || 'BAN',
                        sources: selectedSources,
                        maxItemsPerSource: maxItems,
                        autoApproveClean: !!el('msAutoApprove')?.checked,
                        customFacebookUrls: el('msCustomFbUrls')?.value || ''
                    })
                });
                const report = await response.json().catch(() => ({}));
                if (!response.ok) throw new Error(report.message || 'Không chạy được quét đa nguồn.');
                const summary = (report.sources || [])
                    .map(s => `${s.sourceKey}: ${s.status} — Phát hiện ${s.discovered} = Mới ${s.inserted} + Trùng ${s.duplicate} + Lọc nhiễu ${s.filteredOut ?? 0} (Duyệt ${s.autoApproved}, Khớp ${s.matched}${s.message ? ' — ' + s.message : ''})`)
                    .join(' | ');
                if (msStatus) msStatus.textContent = summary || `Tổng mới: ${report.totalInserted || 0}, lọc nhiễu: ${report.totalFilteredOut || 0}, tự duyệt: ${report.totalAutoApproved || 0}.`;
                await refreshRuns();
            } catch (err) {
                if (msStatus) msStatus.textContent = err.message || 'Lỗi khi chạy quét đa nguồn.';
            } finally {
                msBtn.disabled = false;
            }
        });
    }

    const fbLoginBtn = el('btnOpenFbLogin');
    if (fbLoginBtn) {
        fbLoginBtn.addEventListener('click', async () => {
            const msg = el('fbSessionMsg');
            const badge = el('fbSessionBadge');
            fbLoginBtn.disabled = true;
            if (msg) msg.textContent = 'Đang mở cửa sổ trình duyệt Facebook... Hãy đăng nhập trên cửa sổ vừa mở (tối đa 3 phút).';
            try {
                const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
                const res = await fetch('/Admin/SocialBot/OpenFacebookLogin', {
                    method: 'POST',
                    headers: { 'RequestVerificationToken': token }
                });
                const data = await res.json().catch(() => ({}));
                if (msg) msg.textContent = data.message || 'Hoàn tất.';
                if (badge && data.success) {
                    badge.className = 'badge bg-success';
                    badge.textContent = 'Đã sẵn sàng';
                }
            } catch (err) {
                if (msg) msg.textContent = err.message || 'Lỗi khi mở cửa sổ đăng nhập Facebook.';
            } finally {
                fbLoginBtn.disabled = false;
            }
        });
    }

    const fbSaveBtn = el('btnSaveFbCookies');
    if (fbSaveBtn) {
        fbSaveBtn.addEventListener('click', async () => {
            const msg = el('fbSessionMsg');
            const badge = el('fbSessionBadge');
            fbSaveBtn.disabled = true;
            try {
                const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
                const res = await fetch('/Admin/SocialBot/SaveFacebookCookies', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'RequestVerificationToken': token
                    },
                    body: JSON.stringify({ cookiesJson: el('txtFbCookies')?.value || '' })
                });
                const data = await res.json().catch(() => ({}));
                if (msg) msg.textContent = data.message || 'Đã xử lý.';
                if (badge && data.success) {
                    badge.className = 'badge bg-success';
                    badge.textContent = 'Đã sẵn sàng';
                }
            } catch (err) {
                if (msg) msg.textContent = err.message || 'Lỗi khi lưu cookie Facebook.';
            } finally {
                fbSaveBtn.disabled = false;
            }
        });
    }

    const fbGroupsBtn = el('btnSaveFbGroups');
    if (fbGroupsBtn) {
        fbGroupsBtn.addEventListener('click', async () => {
            const msg = el('fbGroupsMsg');
            fbGroupsBtn.disabled = true;
            try {
                const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
                const res = await fetch('/Admin/SocialBot/SaveFacebookGroups', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'RequestVerificationToken': token
                    },
                    body: JSON.stringify({ groupUrls: el('txtFbGroups')?.value || '' })
                });
                const data = await res.json().catch(() => ({}));
                if (msg) msg.textContent = data.message || 'Đã lưu danh sách Group.';
            } catch (err) {
                if (msg) msg.textContent = err.message || 'Lỗi khi lưu danh sách Group.';
            } finally {
                fbGroupsBtn.disabled = false;
            }
        });
    }
})();
