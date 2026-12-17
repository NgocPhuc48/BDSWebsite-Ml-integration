(() => {
    const el = id => document.getElementById(id);
    let runId = sessionStorage.getItem('socialBotTikTokRun');
    let currentKeyword = sessionStorage.getItem('socialBotTikTokKeyword') || '';
    let lastRunId = runId;
    let rawItems = [];
    let rawNoiseItems = [];
    let cleanRows = [];
    let noiseRows = [];
    let rows = [];

    const message = text => { if (el('ttStatus')) el('ttStatus').textContent = text; };
    const setBusy = value => {
        document.querySelectorAll('.tiktok-keyword-crawl').forEach(x => x.disabled = value);
        if (el('ttStop')) el('ttStop').disabled = !value;
        for (const id of ['ttRegion', 'ttLimit']) {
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

    const REAL_ESTATE_CONTEXT_PATTERN = /(?:\b(?:nha|dat|biet thu|can ho|chung cu|lo dat|mat tien|m2|bds|bat dong san|phong tro|nha tro|mat bang|ki\s*ot|kiot|kho xuong|so do|so hong|tho cu|bia hong)\b|#(bds|nhadat|datnen|batdongsan|chungcu|phongtro|chothue))/;
    const HOUSING_RENT_ACTION_PATTERN = /(?:\b(?:cho thue|can thue|tim thue|thue nha|thue phong|thue tro|thue can ho|thue chung cu|thue mat bang|thue ki\s*ot|thue kiot|thue nguyen can|thue dat|o ghep|pass phong|sang mat bang)\b|#(chothue|phongtro|nhatro|thuenha))/;
    const SALE_IN_RENT_MODE_PATTERN = /\b(can ban|ban gap|ban nha|ban dat|ban can ho|ban chung cu|gia ban|sang ten so|so do chinh chu|so hong rieng|dat dau gia|phan lo ban nen|cat lo)\b/;
    const NON_HOUSING_RENT_PATTERN = /\b(cho thue xe|thue xe|xe tu lai|chuyen nha|chuyen tro|boc vac|may xuc|gian giao|loa dai|ban ghe|rap cuoi|vay cuoi|ao cuoi|trang phuc|giup viec|tap vu|khai thue|nop thue)\b/;
    const NEWS_CRIME_PATTERN = /\b(khoi to|doi tuong|lua dao|chiem doat|bat giu|tam giam|cong an|canh sat|toa an|xet xu|bi can|bi cao|truy to|pham toi|thu doan|gian doi|huy dong von|vu an)\b/;

    const NGHE_AN_PATTERN = /(?:\b(?:nghe an|tp vinh|thanh pho vinh|vinh|dai hoc vinh|dh vinh|ecopark vinh|cua lo|nghi loc|hung nguyen|dien chau|quynh luu|hoang mai|thai hoa|nam dan|do luong|thanh chuong|yen thanh|nghia dan|quy hop|tan ky|anh son|con cuong|ben thuy|trung do|truong thi|hung dung|hung binh|hung phuc|hung loc|hung dong|quang trung|le loi|le mao|ha huy tap|quan bau|dong vinh|doi cung|cua nam|vinh tan|vinh phu|vinh loc|truong vinh|thanh vinh|nghi phu|nghi kim)\b|(?:nghean|tpvinh|bdsvinh|nhadatvinh|doluong|cualo|nghiloch|dienchau|quynhluu))/;
    const HA_TINH_PATTERN = /(?:\b(?:ha tinh|tp ha tinh|thanh pho ha tinh|hong linh|ky anh|nghi xuan|duc tho|huong son|huong khe|can loc|cam xuyen|thach ha|loc ha|vu quang|bac ha|nam ha|tran phu|tan giang|thach quy|thach linh|dai nai|van yen|thanh sen)\b|(?:hatinh|tphatinh|bdshatinh|nhadathatinh|honglinh|kyanh|ductho))/;
    const OTHER_PROVINCE_PATTERN = /\b(?:ha noi|tp\s*hcm|tphcm|sai gon|go vap|binh thanh|tan binh|thu duc|da nang|hai phong|can tho|binh duong|dong nai)\b/;
    const RENT_DORM_ONLY_PATTERN = /\b(phong tro|nha tro|ky tuc xa|sleepbox|o ghep|tim phong|cho thue phong|thue tro)\b/;
    const BUYER_DEMAND_PATTERN = /\b(can mua|tim mua|muon mua|khach can mua|khach tim mua|khach tim dat|khach tim nha|co khach tim|can tim mua)\b/;

    function getSelectedRegion() {
        if (/ha tinh/i.test(normalizeText(currentKeyword || ''))) return 'Hà Tĩnh';
        return el('ttRegion')?.value === 'Hà Tĩnh' ? 'Hà Tĩnh' : 'Nghệ An';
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

    function matchesSelectedCategory(item, text) {
        const baseKw = getBaseKeyword();
        const proseOnly = text.replace(/#\S+/g, ' ');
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

    function parsePostedMs(item) {
        const ts = item?.postedAt ? Date.parse(item.postedAt) : NaN;
        return Number.isNaN(ts) ? 0 : ts;
    }

    function getConfiguredLimit() {
        const raw = el('ttLimit')?.value;
        const val = raw === '' || raw === null || raw === undefined ? 0 : Number(raw);
        return Number.isNaN(val) || val < 0 ? 0 : val;
    }

    function classifyFrontendVideoRejection(item) {
        const text = normalizeText(`${item?.text || ''} ${item?.authorName || ''} ${item?.authorId || ''}`).trim();
        const proseOnly = text.replace(/#\S+/g, ' ');
        if (text.length < 5) return { hardReject: true };

        const deobfuscated = text.replace(/(?<=[a-z])[._\-]+(?=[a-z])/g, '');
        if (NEWS_CRIME_PATTERN.test(text) || NEWS_CRIME_PATTERN.test(deobfuscated)) return { hardReject: true };
        if (OTHER_PROVINCE_PATTERN.test(proseOnly) && !item?.province) return { hardReject: true };

        const expectedRegion = getSelectedRegion();
        if (item?.province) {
            if (item.province !== expectedRegion) return { hardReject: true };
        } else {
            const okRegion = expectedRegion === 'Hà Tĩnh'
                ? (HA_TINH_PATTERN.test(text) && !NGHE_AN_PATTERN.test(proseOnly))
                : (NGHE_AN_PATTERN.test(text) && !HA_TINH_PATTERN.test(proseOnly));
            if (!okRegion) return { hardReject: true };
        }

        const isDemand = BUYER_DEMAND_PATTERN.test(proseOnly);
        if (isRentMode()) {
            if (NON_HOUSING_RENT_PATTERN.test(proseOnly)) return { hardReject: true };
            if (SALE_IN_RENT_MODE_PATTERN.test(proseOnly)) return { label: isDemand ? 'DEMAND' : 'OFFER', reason: 'Video mua bán trong chế độ tìm thuê' };
            if (!HOUSING_RENT_ACTION_PATTERN.test(text)) return { label: isDemand ? 'DEMAND' : 'NOISE', reason: 'Chưa rõ tín hiệu cho thuê' };
        } else {
            const hasExplicitSale = /\b(ban nha|ban dat|can ban|chao ban|gia ban|mua ban|ban lo|ban can|ra bia|sang ten)\b/.test(proseOnly);
            if (isDemand && !hasExplicitSale) return { label: 'DEMAND', reason: 'Video Cần mua (khác chiều Bán)' };
            if (RENT_DORM_ONLY_PATTERN.test(text) && !/\b(ban day tro|ban nha tro)\b/.test(proseOnly)) return { label: 'NOISE', reason: 'Video cho thuê / phòng trọ' };
            if (/\b(cho thue|can thue|tim thue)\b/.test(proseOnly) && !hasExplicitSale) return { label: 'NOISE', reason: 'Video cho thuê / cần thuê' };
            if (!item?.loaiBds) return { label: isDemand ? 'DEMAND' : 'NOISE', reason: 'Chưa xác định rõ loại hình BĐS' };
        }

        if (!matchesSelectedCategory(item, text)) {
            return { label: item?.contentLabel || 'OFFER', reason: 'Khác phân khúc BĐS đang chọn' };
        }

        const hasPrice = Boolean(item?.priceDisplay && item.priceDisplay !== '—');
        const hasArea = item?.area !== null && item?.area !== undefined;
        const addr = (item?.address || '—').trim();
        const hasSpecificAddress = addr !== '—' && !/^(TP Vinh|TP Hà Tĩnh|Nghệ An|Hà Tĩnh)$/i.test(addr);
        if (!hasPrice && !hasArea && !hasSpecificAddress) {
            return { label: 'NOISE', reason: 'Thiếu giá, diện tích và vị trí chi tiết' };
        }

        if (el('ttStrictFilter')?.checked && !hasPrice) {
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

            const rejection = classifyFrontendVideoRejection(item);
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
        if (el('ttNoiseCountBadge')) {
            el('ttNoiseCountBadge').textContent = `${noiseRows.length} nhiễu`;
        }

        const showNoise = Boolean(el('ttShowNoise')?.checked);
        rows = showNoise
            ? [...cleanRows, ...noiseRows].sort((a, b) => parsePostedMs(b) - parsePostedMs(a))
            : cleanRows;

        el('ttResultCount').textContent = showNoise && noiseRows.length > 0
            ? `${cleanRows.length} video chuẩn + ${noiseRows.length} video nhiễu`
            : noiseRows.length > 0
                ? `${cleanRows.length} video (ẩn ${noiseRows.length} nhiễu)`
                : `${cleanRows.length} video`;
        el('ttExport').disabled = !rows.length;
        el('ttSave').disabled = !(cleanRows.length || noiseRows.length);

        if (!rows.length) {
            const emptyMsg = noiseRows.length > 0
                ? `Đã bắt được ${noiseRows.length} video nghi nhiễu / gán nhãn khác (hãy bật công tắc "Hiện nhiễu / nhãn khác" ở cột trái để xem).`
                : 'Chưa có dữ liệu nào được trích xuất.';
            el('ttResultsBody').innerHTML = `<tr><td colspan="8" class="text-center text-muted py-5">${emptyMsg}</td></tr>`;
            return;
        }

        el('ttResultsBody').replaceChildren();
        for (const item of rows) {
            const tr = document.createElement('tr');
            if (item.isNoise) tr.className = 'table-warning';
            const ts = item.postedAt ? Date.parse(item.postedAt) : NaN;
            const dateStr = Number.isNaN(ts) ? '' : new Date(ts).toLocaleDateString('vi-VN');

            // 1. Video / Nội dung đọc được (Caption + Lời thoại video)
            const tdContent = document.createElement('td');
            tdContent.style.minWidth = '250px';
            tdContent.style.maxWidth = '380px';

            const metaDiv = document.createElement('div');
            metaDiv.className = 'small text-muted mb-1 d-flex flex-wrap align-items-center gap-1';
            const authorLabel = item.authorName || (item.authorId ? `@${item.authorId}` : 'TikTok');
            const authorSpan = document.createElement('span');
            authorSpan.textContent = `${authorLabel}${dateStr ? ' · ' + dateStr : ''} · Xem: ${item.playCount ?? 0}`;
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

            const summaryText = (item.caption || item.transcript || item.text || 'Video BĐS TikTok').trim();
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

            if (item.transcript) {
                const badge = document.createElement('span');
                badge.className = 'badge bg-success-subtle text-success border border-success-subtle mt-1';
                badge.textContent = 'Đã đọc lời thoại / chữ video';
                tdContent.append(badge);
            }
            tr.append(tdContent);

            // 2. Loại BĐS
            const tdType = document.createElement('td');
            tdType.className = 'text-nowrap';
            tdType.textContent = item.loaiBds || '—';
            tr.append(tdType);

            // 3. Khoảng giá / Giá (hiển thị kèm nguồn đối chiếu: Khớp tiêu đề & video / Đọc từ trong video / Từ tiêu đề video)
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

            // 8. Link Video
            const tdLink = document.createElement('td');
            tdLink.style.maxWidth = '180px';
            if (item.postUrl) {
                const a = document.createElement('a');
                a.href = item.postUrl;
                a.target = '_blank';
                a.rel = 'noopener noreferrer';
                a.textContent = 'Mở video';
                a.title = item.postUrl;
                a.className = 'btn btn-sm btn-outline-dark text-nowrap';
                tdLink.append(a);
            } else {
                tdLink.textContent = '—';
            }
            tr.append(tdLink);

            el('ttResultsBody').append(tr);
        }
    }

    function syncPriceToggleStorage(checked) {
        const val = checked ? '1' : '0';
        localStorage.setItem('socialBotOnlyWithPrice', val);
        document.cookie = `nhatot_only_priced=${val}; path=/; max-age=2592000; SameSite=Lax`;
    }

    function hasExtractedPrice(item) {
        return Boolean(
            (item?.exactPrice && Number(item.exactPrice) > 0)
            || (item?.priceMin && item?.priceMax && Number(item.priceMax) > 0)
            || (item?.priceDisplay && item.priceDisplay !== '—')
        );
    }

    if (el('ttStrictFilter')) {
        // Luôn mặc định bật công tắc "Chỉ giữ video bóc tách được Giá" khi mở trang
        el('ttStrictFilter').checked = true;
        syncPriceToggleStorage(true);

        el('ttStrictFilter').addEventListener('change', async () => {
            syncPriceToggleStorage(el('ttStrictFilter').checked);
            if (rawItems.length > 0 || rawNoiseItems.length > 0) {
                render(rawItems, rawNoiseItems);
                if (el('ttStrictFilter').checked && !runId && cleanRows.length > 0) {
                    await saveRowsToDatabase(true);
                }
            }
        });
    }

    if (el('ttShowNoise')) {
        el('ttShowNoise').addEventListener('change', () => {
            render(rawItems, rawNoiseItems);
        });
    }

    let isSavingToDb = false;

    async function saveRowsToDatabase(isAuto = false) {
        if (isSavingToDb) return;
        const mustHavePrice = Boolean(el('ttStrictFilter')?.checked);
        syncPriceToggleStorage(mustHavePrice);
        const cleanToSave = mustHavePrice ? cleanRows.filter(hasExtractedPrice) : cleanRows;
        const noiseToSave = noiseRows.slice(0, 25);
        const itemsToSave = [...cleanToSave, ...noiseToSave];
        if (!itemsToSave.length) {
            if (mustHavePrice && !isAuto) {
                message('Chế độ chỉ giữ video có Giá đang bật: không có video nào có giá hợp lệ để lưu vào database.');
            }
            return;
        }
        isSavingToDb = true;
        const saveBtn = el('ttSave');
        if (saveBtn) saveBtn.disabled = true;
        if (!isAuto) message(`Đang lưu ${itemsToSave.length} video vào database…`);
        try {
            const response = await fetch('/Admin/SocialBot/SaveKeywordPosts', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]')?.value
                },
                body: JSON.stringify({
                    keyword: `TikTok: ${currentKeyword}`,
                    runId: lastRunId,
                    requirePrice: mustHavePrice,
                    items: itemsToSave
                })
            });
            const result = await response.json().catch(() => ({}));
            if (!response.ok) throw new Error(result.message || 'Không lưu được vào database.');
            lastAutoSavedCount = cleanRows.length;
            message(`Đã lưu nóng ${result.saved} video mới & đồng bộ ${result.duplicate} video sẵn có sang "Dữ liệu đã thu thập" (bỏ qua: ${result.skipped}).`);
        } catch (error) {
            message(`Lỗi lưu database: ${error.message}`);
        } finally {
            isSavingToDb = false;
            if (saveBtn) saveBtn.disabled = !(cleanRows.length || noiseRows.length);
        }
    }

    let lastAutoSavedCount = 0;

    async function poll() {
        try {
            const result = await request(`TikTokCrawlStatus?runId=${encodeURIComponent(runId)}`, null, 'GET');
            message(result.message || `Trạng thái: ${result.status}`);
            if (Array.isArray(result.items)) {
                render(result.items, result.noiseItems || []);
                if (result.status === 'RUNNING' && cleanRows.length > lastAutoSavedCount && !isSavingToDb) {
                    saveRowsToDatabase(true);
                }
            }
            if (['SUCCEEDED', 'ABORTED', 'FAILED'].includes(result.status)) {
                lastRunId = runId;
                runId = null;
                sessionStorage.removeItem('socialBotTikTokRun');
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
            message('Vui lòng nhập hoặc chọn từ khóa cần quét.');
            return;
        }
        lastAutoSavedCount = 0;
        setBusy(true);
        render([], []);
        const region = el('ttRegion')?.value || 'Nghệ An';
        currentKeyword = `${kw} (ở ${region})`;
        sessionStorage.setItem('socialBotTikTokKeyword', currentKeyword);
        message(`Đang khởi chạy ngầm Playwright & đọc nội dung video TikTok cho "${currentKeyword}"…`);
        const requirePrice = Boolean(el('ttStrictFilter')?.checked);
        syncPriceToggleStorage(requirePrice);
        const rawLimit = el('ttLimit')?.value;
        const limitVal = rawLimit === '' || rawLimit === null || rawLimit === undefined ? 0 : Number(rawLimit);
        try {
            const result = await request('StartTikTokCrawl', {
                keyword: kw,
                region,
                limit: Number.isNaN(limitVal) ? 50 : limitVal,
                requirePrice
            });
            runId = result.runId;
            lastRunId = runId;
            sessionStorage.setItem('socialBotTikTokRun', runId);
            poll();
        } catch (error) {
            message(error.message);
            setBusy(false);
        }
    }

    document.querySelectorAll('.tiktok-keyword-crawl').forEach(btn => {
        btn.addEventListener('click', () => startCrawl(btn.dataset.keyword));
    });

    if (el('ttSave')) {
        el('ttSave').addEventListener('click', () => saveRowsToDatabase(false));
    }

    if (el('ttStop')) {
        el('ttStop').addEventListener('click', async () => {
            if (!runId) return;
            el('ttStop').disabled = true;
            try {
                await request('StopTikTokCrawl', { runId });
                message('Đã gửi lệnh dừng Playwright.');
            } catch (error) {
                message(error.message);
                el('ttStop').disabled = false;
            }
        });
    }

    if (el('ttExport')) {
        el('ttExport').addEventListener('click', () => {
            const cell = value => '"' + String(value ?? '').replace(/^[=+@\-]/, "'$&").replaceAll('"', '""') + '"';
            const csv = [
                ['Loại BĐS', 'Khoảng giá / Giá', 'Diện tích (m2)', 'Địa chỉ', 'Tỉnh', 'Số điện thoại', 'Mô tả & Lời thoại video', 'Tác giả', 'URL'],
                ...rows.map(x => [
                    x.loaiBds || '',
                    x.priceDisplay || '',
                    x.area ?? '',
                    x.address || '',
                    x.province || '',
                    x.phone || '',
                    x.text || '',
                    x.authorName || '',
                    x.postUrl || ''
                ])
            ];
            const url = URL.createObjectURL(new Blob(['\uFEFF' + csv.map(r => r.map(cell).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
            const a = document.createElement('a');
            a.href = url;
            a.download = 'tiktok-bat-dong-san.csv';
            a.click();
            setTimeout(() => URL.revokeObjectURL(url), 1000);
        });
    }

    if (runId) {
        setBusy(true);
        poll();
    }
})();
