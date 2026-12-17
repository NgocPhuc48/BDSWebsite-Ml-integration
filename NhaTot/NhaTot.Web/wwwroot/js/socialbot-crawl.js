(() => {
    const el = id => document.getElementById(id);
    let runId = sessionStorage.getItem('socialBotFacebookRun');
    let currentKeyword = sessionStorage.getItem('socialBotFacebookKeyword') || '';
    let lastRunId = runId;
    let rawItems = [];
    let rawNoiseItems = [];
    let cleanRows = [];
    let noiseRows = [];
    let rows = [];

    const message = text => { if (el('fbStatus')) el('fbStatus').textContent = text; };
    const setBusy = value => {
        document.querySelectorAll('.fb-keyword-crawl').forEach(x => x.disabled = value);
        if (el('fbStop')) el('fbStop').disabled = !value;
        for (const id of ['fbRegion', 'fbLimit', 'fbMaxGroups']) {
            if (el(id)) el(id).disabled = value;
        }
    };

    async function request(action, data, method = 'POST') {
        const response = await fetch(`/Admin/SocialBot/${action}`, method === 'GET' ? {} : {
            method,
            headers: { 'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]')?.value },
            body: new URLSearchParams(data)
        });
        const result = await response.json().catch(() => ({}));
        if (!response.ok) throw new Error(result.message || 'Không thực hiện được yêu cầu.');
        return result;
    }

    const normalizeText = value => String(value ?? '')
        .toLowerCase()
        .normalize('NFD')
        .replace(/[\u0300-\u036f]/g, '')
        .replace(/đ/g, 'd')
        .normalize('NFC');

    const HOUSING_RENT_ACTION_PATTERN = /\b(cho thue|can thue|tim thue|thue nha|thue phong|thue tro|thue can ho|thue chung cu|thue mat bang|thue ki\s*ot|thue kiot|thue nguyen can|thue dat|thue kho|thue xuong|o ghep|pass phong|sang mat bang)\b/;
    const SALE_IN_RENT_MODE_PATTERN = /\b(can ban|ban gap|ban nha|ban dat|ban can ho|ban chung cu|gia ban|sang ten so|so do chinh chu|so hong rieng|dat dau gia|phan lo ban nen|cat lo)\b/;
    const NON_HOUSING_RENT_PATTERN = /\b(cho thue xe|thue xe|xe tu lai|chuyen nha|chuyen tro|boc vac|may xuc|gian giao|loa dai|ban ghe|rap cuoi|vay cuoi|ao cuoi|trang phuc|giup viec|tap vu|khai thue|nop thue)\b/;
    const NEWS_CRIME_PATTERN = /\b(khoi to|doi tuong|lua dao|chiem doat|bat giu|tam giam|cong an|canh sat|toa an|xet xu|bi can|bi cao|truy to|pham toi|thu doan|gian doi|huy dong von|vu an)\b/;
    const STORY_WARNING_PATTERN = /\b(chuyen kho tin|bai hoc canh tinh|canh tinh|canh bao|vi du bang|mot cau chuyen|1 cau chuyen|cau chuyen co that|a ban cho b|chia se kinh nghiem|kinh nghiem mua|luu y khi mua|bay dat coc|mat coc|mat trang|tranh chap|boc phot|to cao|kien tung|luat dat dai|luat su tu van|nghi dinh|thong tu|quy dinh moi|sot dat|bong bong|phan tich thi truong|nhan dinh thi truong|du bao gia|ngao gia|tam su|goc canh bao|goc boc phot|goc tim nguoi|tim nguoi than|tim giay to|nhat duoc|roi giay to|mat giay to|bi mat xe|chieu tro|tuyen dung|tuyen nhan vien|tuyen ctv|tuyen sale|tuyen moi gioi|nhan lam so|dich vu lam so|xay nha tron goi|sua chua nha)\b/;
    const BUYER_DEMAND_PATTERN = /\b(can mua|tim mua|muon mua|khach can mua|khach tim mua|khach tim dat|khach tim nha|co khach tim|em can tim|minh can tim|toi can tim|can tim mua)\b/;
    const RENT_DORM_ONLY_PATTERN = /\b(phong tro|nha tro|ky tuc xa|sleepbox|o ghep|tim phong|cho thue phong|thue tro)\b/;

    function getSelectedRegion() {
        if (/ha tinh/i.test(normalizeText(currentKeyword || ''))) return 'Hà Tĩnh';
        return el('fbRegion')?.value === 'Hà Tĩnh' ? 'Hà Tĩnh' : 'Nghệ An';
    }

    function getBaseKeyword() {
        return normalizeText(currentKeyword || '')
            .replace(/[()]/g, ' ')
            .replace(/\b(?:o\s+)?(?:nghe an|ha tinh)\b/g, '')
            .replace(/\s+/g, ' ')
            .trim();
    }

    function isRentMode() {
        return /\bthue\b/.test(getBaseKeyword());
    }

    function matchesSelectedCategory(item, proseOnly) {
        const baseKw = getBaseKeyword();
        const type = normalizeText(item?.loaiBds || '');

        if (baseKw === 'mua ban nha') {
            if (!type || type === 'dat nen') return false;
            return type === 'nha' || type === 'biet thu' || type === 'can ho' || type === 'chung cu';
        }
        if (baseKw === 'mua ban dat') {
            return type === 'dat nen';
        }
        if (baseKw === 'mua bat dong san') {
            return Boolean(type);
        }
        if (baseKw === 'thue nha') {
            if (type === 'dat nen') return false;
            return /\b(nha|phong tro|nha tro|can ho|chung cu|biet thu|ki\s*ot|kiot)\b/.test(proseOnly);
        }
        if (baseKw === 'thue dat') {
            if (/\b(phong tro|nha tro|can ho|chung cu)\b/.test(proseOnly)) return false;
            return /\b(thue dat|cho thue dat|dat trong|bai dat|mat bang|kho bai|kho xuong)\b/.test(proseOnly);
        }
        return true;
    }

    function hasExtractedPrice(item) {
        return Boolean(
            (item?.exactPrice && Number(item.exactPrice) > 0)
            || (item?.priceMin && item?.priceMax && Number(item.priceMax) > 0)
            || (item?.priceDisplay && item.priceDisplay !== '—')
        );
    }

    function parsePostedMs(item) {
        const ts = item?.postedAt ? Date.parse(item.postedAt) : NaN;
        return Number.isNaN(ts) ? 0 : ts;
    }

    function getConfiguredLimit() {
        const raw = el('fbLimit')?.value;
        const val = raw === '' || raw === null || raw === undefined ? 0 : Number(raw);
        return Number.isNaN(val) || val < 0 ? 0 : val;
    }

    function classifyFrontendRejection(item) {
        const text = normalizeText(`${item?.text || ''} ${item?.authorName || ''}`).trim();
        const proseOnly = text.replace(/#\S+/g, ' ');
        if (text.length < 15) return { hardReject: true };

        const deobfuscated = text.replace(/(?<=[a-z])[._\-]+(?=[a-z])/g, '');
        if (NEWS_CRIME_PATTERN.test(text) || NEWS_CRIME_PATTERN.test(deobfuscated)) return { hardReject: true };

        const expectedRegion = getSelectedRegion();
        if (item?.province && item.province !== expectedRegion) return { hardReject: true };

        if (STORY_WARNING_PATTERN.test(proseOnly) || STORY_WARNING_PATTERN.test(deobfuscated)) {
            return { label: 'NOISE', reason: 'Bài thảo luận / cảnh báo thị trường' };
        }

        const isDemand = BUYER_DEMAND_PATTERN.test(proseOnly);
        if (isRentMode()) {
            if (NON_HOUSING_RENT_PATTERN.test(proseOnly)) return { hardReject: true };
            if (SALE_IN_RENT_MODE_PATTERN.test(proseOnly)) return { label: isDemand ? 'DEMAND' : 'OFFER', reason: 'Tin mua bán trong chế độ tìm thuê' };
            if (!HOUSING_RENT_ACTION_PATTERN.test(proseOnly)) return { label: isDemand ? 'DEMAND' : 'NOISE', reason: 'Chưa rõ tín hiệu cho thuê' };
        } else {
            const hasExplicitSale = /\b(ban nha|ban dat|can ban|chao ban|gia ban|mua ban|ban lo|ban can|ra bia|sang ten)\b/.test(proseOnly);
            if (isDemand && !hasExplicitSale) return { label: 'DEMAND', reason: 'Tin Cần mua (khác chiều Bán)' };
            if (RENT_DORM_ONLY_PATTERN.test(proseOnly) && !/\b(ban day tro|ban nha tro)\b/.test(proseOnly)) return { label: 'NOISE', reason: 'Tin phòng trọ / nhà trọ cho thuê' };
            if (/\b(cho thue|can thue|tim thue)\b/.test(proseOnly) && !hasExplicitSale) return { label: 'NOISE', reason: 'Tin cho thuê / cần thuê' };
            if (!item?.loaiBds) return { label: isDemand ? 'DEMAND' : 'NOISE', reason: 'Chưa xác định rõ loại hình BĐS' };
        }

        if (!matchesSelectedCategory(item, proseOnly)) {
            return { label: item?.contentLabel || 'OFFER', reason: 'Khác phân khúc BĐS đang chọn' };
        }

        const hasPrice = hasExtractedPrice(item);
        const hasArea = item?.area !== null && item?.area !== undefined && Number(item.area) > 0;
        const hasPhone = Boolean(item?.phone && item.phone !== '—');
        const addr = (item?.address || '—').trim();
        const hasSpecificAddress = addr !== '—' && !/^(TP Vinh|TP Hà Tĩnh|Nghệ An|Hà Tĩnh)$/i.test(addr);
        if (!hasArea && !hasSpecificAddress && !hasPhone) {
            return { label: 'NOISE', reason: 'Thiếu diện tích, vị trí cụ thể và SĐT' };
        }

        if (el('fbStrictFilter')?.checked && !hasPrice) {
            return { label: item?.contentLabel || 'OFFER', reason: 'Chưa bóc tách được Giá' };
        }

        return null;
    }

    function formatArea(area) {
        if (area === null || area === undefined || Number.isNaN(Number(area))) return '—';
        return Number(area).toLocaleString('vi-VN', { minimumFractionDigits: 0, maximumFractionDigits: 2 });
    }

    function render(items, backendNoiseItems = rawNoiseItems) {
        rawItems = Array.isArray(items) ? items : [];
        rawNoiseItems = Array.isArray(backendNoiseItems) ? backendNoiseItems : [];

        const seenKeys = new Set();
        const nextClean = [];
        const nextNoise = [];

        const sortedRaw = [...rawItems].sort((a, b) => parsePostedMs(b) - parsePostedMs(a));
        const limitCap = getConfiguredLimit();

        for (const item of sortedRaw) {
            const key = item.id || item.postUrl || (item.text || '').slice(0, 80);
            if (key && seenKeys.has(key)) continue;
            if (key) seenKeys.add(key);

            const rejection = classifyFrontendRejection(item);
            if (!rejection) {
                if (limitCap <= 0 || nextClean.length < limitCap) {
                    nextClean.push({ ...item, isNoise: false, contentLabel: item.contentLabel || 'OFFER' });
                }
            } else if (!rejection.hardReject) {
                nextNoise.push({
                    ...item,
                    isNoise: true,
                    contentLabel: rejection.label || item.contentLabel || 'NOISE',
                    noiseReason: item.noiseReason || rejection.reason
                });
            }
        }

        const sortedBackendNoise = [...rawNoiseItems].sort((a, b) => parsePostedMs(b) - parsePostedMs(a));
        for (const nItem of sortedBackendNoise) {
            const key = nItem.id || nItem.postUrl || (nItem.text || '').slice(0, 80);
            if (key && seenKeys.has(key)) continue;
            if (key) seenKeys.add(key);
            nextNoise.push({
                ...nItem,
                isNoise: true,
                contentLabel: nItem.contentLabel || 'NOISE',
                noiseReason: nItem.noiseReason || 'Phân loại tự động: Nhiễu / nhãn khác'
            });
        }

        cleanRows = nextClean;
        noiseRows = nextNoise.sort((a, b) => parsePostedMs(b) - parsePostedMs(a));
        if (el('fbNoiseCountBadge')) {
            el('fbNoiseCountBadge').textContent = `${noiseRows.length} nhiễu`;
        }

        const showNoise = Boolean(el('fbShowNoise')?.checked);
        rows = showNoise
            ? [...cleanRows, ...noiseRows].sort((a, b) => parsePostedMs(b) - parsePostedMs(a))
            : cleanRows;

        el('fbResultCount').textContent = showNoise && noiseRows.length > 0
            ? `${cleanRows.length} bài chuẩn + ${noiseRows.length} bài nhiễu`
            : noiseRows.length > 0
                ? `${cleanRows.length} bài (ẩn ${noiseRows.length} nhiễu)`
                : `${cleanRows.length} bài`;
        el('fbExport').disabled = !rows.length;
        el('fbSave').disabled = !(cleanRows.length || noiseRows.length);

        if (!rows.length) {
            const emptyMsg = noiseRows.length > 0
                ? `Đã đọc được ${noiseRows.length} bài nghi nhiễu / gán nhãn khác (hãy bật công tắc "Hiện nhiễu / nhãn khác" ở cột trái để xem).`
                : 'Chưa có dữ liệu nào được trích xuất.';
            el('fbResultsBody').innerHTML = `<tr><td colspan="8" class="text-center text-muted py-5">${emptyMsg}</td></tr>`;
            return;
        }

        el('fbResultsBody').replaceChildren();
        for (const item of rows) {
            const tr = document.createElement('tr');
            if (item.isNoise) tr.className = 'table-warning';
            const ts = item.postedAt ? Date.parse(item.postedAt) : NaN;
            const dateStr = Number.isNaN(ts) ? '' : new Date(ts).toLocaleDateString('vi-VN');

            // 1. Bài viết / Nội dung đọc được
            const tdContent = document.createElement('td');
            tdContent.style.minWidth = '250px';
            tdContent.style.maxWidth = '380px';

            const metaDiv = document.createElement('div');
            metaDiv.className = 'small text-muted mb-1 d-flex flex-wrap align-items-center gap-1';
            const authorLabel = item.authorName || 'Facebook';
            const authorSpan = document.createElement('span');
            authorSpan.textContent = `${authorLabel}${dateStr ? ' · ' + dateStr : ''}${item.groupName ? ' · ' + item.groupName : ''}`;
            metaDiv.append(authorSpan);

            const tagBadge = document.createElement('span');
            const labelCode = (item.contentLabel || (item.isNoise ? 'NOISE' : 'OFFER')).toUpperCase();
            if (item.isNoise || labelCode === 'NOISE') {
                tagBadge.className = 'badge bg-warning text-dark border';
                tagBadge.textContent = labelCode === 'DEMAND' ? 'Nhiễu · Cần mua' : labelCode === 'OFFER' ? 'Nhiễu · Bán' : 'Nhiễu';
            } else if (labelCode === 'DEMAND') {
                tagBadge.className = 'badge bg-info text-dark';
                tagBadge.textContent = 'Cần mua';
            } else {
                tagBadge.className = 'badge bg-success-subtle text-success border border-success-subtle';
                tagBadge.textContent = isRentMode() ? 'Cho thuê' : 'Bán';
            }
            metaDiv.append(tagBadge);
            tdContent.append(metaDiv);

            if (item.isNoise && item.noiseReason) {
                const reasonDiv = document.createElement('div');
                reasonDiv.className = 'small text-warning-emphasis mb-1';
                reasonDiv.textContent = `Lý do lọc: ${item.noiseReason}`;
                tdContent.append(reasonDiv);
            }

            const summaryText = (item.text || 'Bài viết BĐS Facebook').trim();
            const details = document.createElement('details');
            const summary = document.createElement('summary');
            summary.className = 'fw-semibold small';
            summary.textContent = summaryText.length > 110 ? summaryText.slice(0, 110) + '…' : summaryText;
            details.append(summary);

            const bodyPre = document.createElement('div');
            bodyPre.className = 'small text-secondary mt-1';
            bodyPre.style.whiteSpace = 'pre-wrap';
            bodyPre.textContent = item.text || '';
            details.append(bodyPre);
            tdContent.append(details);
            tr.append(tdContent);

            // 2. Loại BĐS
            const tdType = document.createElement('td');
            tdType.className = 'text-nowrap';
            tdType.textContent = item.loaiBds || '—';
            tr.append(tdType);

            // 3. Khoảng giá / Giá
            const tdPrice = document.createElement('td');
            tdPrice.className = 'text-nowrap';
            const priceValDiv = document.createElement('div');
            priceValDiv.className = 'fw-semibold';
            priceValDiv.textContent = item.priceDisplay || '—';
            tdPrice.append(priceValDiv);
            if (item.priceSource) {
                const srcDiv = document.createElement('div');
                srcDiv.className = 'small text-muted';
                srcDiv.textContent = item.priceSource;
                tdPrice.append(srcDiv);
            }
            tr.append(tdPrice);

            // 4. Diện tích (m²)
            const tdArea = document.createElement('td');
            tdArea.className = 'text-nowrap';
            tdArea.textContent = formatArea(item.area);
            tr.append(tdArea);

            // 5. Địa chỉ
            const tdAddr = document.createElement('td');
            tdAddr.style.minWidth = '170px';
            tdAddr.style.maxWidth = '250px';
            tdAddr.textContent = item.address || '—';
            tr.append(tdAddr);

            // 6. Tỉnh
            const tdProv = document.createElement('td');
            tdProv.className = 'text-nowrap';
            tdProv.textContent = item.province || '—';
            tr.append(tdProv);

            // 7. Số điện thoại
            const tdPhone = document.createElement('td');
            tdPhone.className = 'text-nowrap';
            tdPhone.textContent = item.phone || '—';
            tr.append(tdPhone);

            // 8. Link Bài viết
            const tdLink = document.createElement('td');
            tdLink.style.maxWidth = '180px';
            if (item.postUrl) {
                const a = document.createElement('a');
                a.href = item.postUrl;
                a.target = '_blank';
                a.rel = 'noopener noreferrer';
                a.textContent = 'Mở bài';
                a.title = item.postUrl;
                a.className = 'btn btn-sm btn-outline-primary text-nowrap';
                tdLink.append(a);
            } else {
                tdLink.textContent = '—';
            }
            tr.append(tdLink);

            el('fbResultsBody').append(tr);
        }
    }

    function syncPriceToggleStorage(checked) {
        const val = checked ? '1' : '0';
        localStorage.setItem('socialBotOnlyWithPrice', val);
        document.cookie = `nhatot_only_priced=${val}; path=/; max-age=2592000; SameSite=Lax`;
    }

    if (el('fbStrictFilter')) {
        // Luôn mặc định bật công tắc "Chỉ giữ bài bóc tách được Giá" khi mở trang
        el('fbStrictFilter').checked = true;
        syncPriceToggleStorage(true);

        el('fbStrictFilter').addEventListener('change', async () => {
            syncPriceToggleStorage(el('fbStrictFilter').checked);
            if (rawItems.length > 0 || rawNoiseItems.length > 0) {
                render(rawItems, rawNoiseItems);
                if (el('fbStrictFilter').checked && !runId && cleanRows.length > 0) {
                    await saveRowsToDatabase(true);
                }
            }
        });
    }

    if (el('fbShowNoise')) {
        el('fbShowNoise').addEventListener('change', () => {
            render(rawItems, rawNoiseItems);
        });
    }

    async function saveRowsToDatabase(isAuto = false) {
        const mustHavePrice = Boolean(el('fbStrictFilter')?.checked);
        syncPriceToggleStorage(mustHavePrice);
        const cleanToSave = mustHavePrice ? cleanRows.filter(hasExtractedPrice) : cleanRows;
        const noiseToSave = noiseRows.slice(0, 25);
        const itemsToSave = [...cleanToSave, ...noiseToSave];
        if (!itemsToSave.length) {
            if (mustHavePrice && !isAuto) {
                message('Chế độ chỉ giữ bài có Giá đang bật: không có bài viết nào có giá hợp lệ để lưu vào database.');
            }
            return;
        }
        const saveBtn = el('fbSave');
        if (saveBtn) saveBtn.disabled = true;
        message(isAuto ? `Đang lưu nóng ${cleanToSave.length} bài chuẩn (+${noiseToSave.length} dự phòng nhiễu) vào database…` : `Đang lưu ${itemsToSave.length} bài vào database…`);
        try {
            const response = await fetch('/Admin/SocialBot/SaveKeywordPosts', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]')?.value
                },
                body: JSON.stringify({
                    keyword: `Facebook: ${currentKeyword}`,
                    runId: lastRunId,
                    requirePrice: mustHavePrice,
                    items: itemsToSave
                })
            });
            const result = await response.json().catch(() => ({}));
            if (!response.ok) throw new Error(result.message || 'Không lưu được vào database.');
            lastAutoSavedCount = cleanRows.length;
            message(`Đã lưu nóng ${result.saved} bài mới & đồng bộ cập nhật ${result.duplicate} bài sẵn có sang "Dữ liệu BĐS đã thu thập" (bỏ qua: ${result.skipped}).`);
        } catch (error) {
            message(`Lỗi lưu database: ${error.message}`);
        } finally {
            isSavingToDb = false;
            if (saveBtn) saveBtn.disabled = !(cleanRows.length || noiseRows.length);
        }
    }

    let isSavingToDb = false;
    let lastAutoSavedCount = 0;

    async function poll() {
        try {
            const result = await request(`FacebookCrawlStatus?runId=${encodeURIComponent(runId)}`, null, 'GET');
            message(result.message || `Trạng thái: ${result.status}`);
            if (Array.isArray(result.items)) {
                render(result.items, result.noiseItems || []);
                if (result.status === 'RUNNING' && cleanRows.length > lastAutoSavedCount && !isSavingToDb) {
                    isSavingToDb = true;
                    saveRowsToDatabase(true);
                }
            }
            if (['SUCCEEDED', 'ABORTED', 'FAILED'].includes(result.status)) {
                lastRunId = runId;
                runId = null;
                sessionStorage.removeItem('socialBotFacebookRun');
                setBusy(false);
                if ((result.status === 'SUCCEEDED' || result.status === 'ABORTED') && (cleanRows.length > 0 || noiseRows.length > 0)) {
                    await saveRowsToDatabase(true);
                }
                return;
            }
            setTimeout(poll, 2500);
        } catch (error) {
            message(error.message);
            setBusy(false);
        }
    }

    async function startCrawl(keyword) {
        const kw = (keyword || '').trim();
        if (kw.length < 2) {
            message('Vui lòng chọn từ khóa cần quét.');
            return;
        }
        lastAutoSavedCount = 0;
        setBusy(true);
        render([], []);
        const region = el('fbRegion')?.value || 'Nghệ An';
        currentKeyword = `${kw} (ở ${region})`;
        sessionStorage.setItem('socialBotFacebookKeyword', currentKeyword);
        message(`Đang khởi chạy ngầm Playwright & quét Group Facebook cho "${currentKeyword}"…`);
        const requirePrice = Boolean(el('fbStrictFilter')?.checked);
        syncPriceToggleStorage(requirePrice);
        const rawLimit = el('fbLimit')?.value;
        const limitVal = rawLimit === '' || rawLimit === null || rawLimit === undefined ? 0 : Number(rawLimit);
        const rawMaxGroups = el('fbMaxGroups')?.value;
        const maxGroupsVal = rawMaxGroups === '' || rawMaxGroups === null || rawMaxGroups === undefined ? 0 : Number(rawMaxGroups);
        try {
            const result = await request('StartFacebookCrawl', {
                keyword: kw,
                region,
                limit: Number.isNaN(limitVal) ? 50 : limitVal,
                maxGroups: Number.isNaN(maxGroupsVal) ? 10 : maxGroupsVal,
                requirePrice
            });
            runId = result.runId;
            lastRunId = runId;
            sessionStorage.setItem('socialBotFacebookRun', runId);
            poll();
        } catch (error) {
            message(error.message);
            setBusy(false);
        }
    }

    document.querySelectorAll('.fb-keyword-crawl').forEach(btn => {
        btn.addEventListener('click', () => startCrawl(btn.dataset.keyword));
    });

    if (el('fbSave')) {
        el('fbSave').addEventListener('click', () => saveRowsToDatabase(false));
    }

    if (el('fbStop')) {
        el('fbStop').addEventListener('click', async () => {
            if (!runId) return;
            el('fbStop').disabled = true;
            try {
                await request('StopFacebookCrawl', { runId });
                message('Đã gửi lệnh dừng Playwright.');
            } catch (error) {
                message(error.message);
                el('fbStop').disabled = false;
            }
        });
    }

    if (el('fbExport')) {
        el('fbExport').addEventListener('click', () => {
            const cell = value => '"' + String(value ?? '').replace(/^[=+@\-]/, "'$&").replaceAll('"', '""') + '"';
            const csv = [
                ['Loại BĐS', 'Khoảng giá / Giá', 'Diện tích (m2)', 'Địa chỉ', 'Tỉnh', 'Số điện thoại', 'Nội dung bài viết', 'Tác giả', 'Group', 'URL'],
                ...rows.map(x => [
                    x.loaiBds || '',
                    x.priceDisplay || '',
                    x.area ?? '',
                    x.address || '',
                    x.province || '',
                    x.phone || '',
                    x.text || '',
                    x.authorName || '',
                    x.groupName || '',
                    x.postUrl || ''
                ])
            ];
            const url = URL.createObjectURL(new Blob(['\uFEFF' + csv.map(r => r.map(cell).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
            const a = document.createElement('a');
            a.href = url;
            a.download = 'facebook-bat-dong-san.csv';
            a.click();
            setTimeout(() => URL.revokeObjectURL(url), 1000);
        });
    }

    if (runId) {
        setBusy(true);
        poll();
    }
})();
