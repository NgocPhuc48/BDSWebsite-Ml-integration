const el = id => document.getElementById(id);

function setStatus(text, type = '') {
  const box = el('statusBox');
  box.textContent = text;
  box.className = `status ${type}`;
}

async function loadSettings() {
  const saved = await chrome.storage.local.get(['serverUrl', 'apiKey', 'scrollSteps']);
  if (saved.serverUrl) el('serverUrl').value = saved.serverUrl;
  if (saved.apiKey) el('apiKey').value = saved.apiKey;
  if (saved.scrollSteps) el('scrollSteps').value = String(saved.scrollSteps);
}

async function saveSettings() {
  const serverUrl = el('serverUrl').value.trim().replace(/\/+$/, '');
  const apiKey = el('apiKey').value.trim();
  const scrollSteps = Number(el('scrollSteps').value || 6);
  await chrome.storage.local.set({ serverUrl, apiKey, scrollSteps });
  return { serverUrl, apiKey, scrollSteps };
}

el('btnCheckQuota').addEventListener('click', async () => {
  const { serverUrl, apiKey } = await saveSettings();
  if (!apiKey) {
    setStatus('Vui lòng dán API Key lấy từ trang /SaleRadar.', 'err');
    return;
  }
  setStatus('Đang kiểm tra kết nối...');
  try {
    const res = await fetch(`${serverUrl}/api/extension/status`, {
      headers: { 'X-NhaTot-Api-Key': apiKey }
    });
    const data = await res.json();
    if (!res.ok || !data.success) {
      setStatus(data.message || 'Không xác thực được API Key.', 'err');
      return;
    }
    setStatus(
      `Kết nối thành công (Gói ${data.planCode})\n` +
      `Lượt quét: ${data.scansUsed}/${data.scansLimit}\n` +
      `Hồ sơ khách: ${data.leadsUsed}/${data.leadsLimit}`,
      'ok'
    );
  } catch (err) {
    setStatus(`Không kết nối được tới ${serverUrl}: ${err.message}`, 'err');
  }
});

el('btnScanTab').addEventListener('click', async () => {
  const btn = el('btnScanTab');
  const { serverUrl, apiKey, scrollSteps } = await saveSettings();
  if (!apiKey) {
    setStatus('Vui lòng dán API Key trước khi quét.', 'err');
    return;
  }

  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!tab || !tab.id || !tab.url || !tab.url.includes('facebook.com')) {
    setStatus('Hãy mở một trang Nhóm hoặc Fanpage Facebook trước khi bấm Quét.', 'err');
    return;
  }

  btn.disabled = true;
  setStatus(`Đang cuộn & đọc bài viết + bình luận trên tab Facebook (${scrollSteps} nhịp)...`);

  try {
    await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      files: ['content.js']
    });

    const scraped = await chrome.tabs.sendMessage(tab.id, {
      action: 'SCRAPE_FB_TAB',
      scrollSteps
    });

    if (!scraped || !scraped.posts || !scraped.posts.length) {
      setStatus('Không tìm thấy bài đăng nào trên tab hiện tại. Hãy cuộn xuống feed rồi thử lại.', 'err');
      return;
    }

    setStatus(`Đã đọc ${scraped.posts.length} bài viết. Đang gửi về Nhà Tốt...`);
    const res = await fetch(`${serverUrl}/api/extension/ingest`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'X-NhaTot-Api-Key': apiKey
      },
      body: JSON.stringify({
        channelUrl: tab.url,
        channelName: scraped.channelName || tab.title,
        posts: scraped.posts
      })
    });

    const data = await res.json();
    if (!res.ok || !data.success) {
      setStatus(data.message || 'Server từ chối dữ liệu.', 'err');
      return;
    }

    setStatus(
      `Hoàn tất!\n` +
      `${data.message}\n` +
      `Hạn mức tháng: ${data.scansUsed}/${data.scansLimit} lượt · ${data.leadsUsed}/${data.leadsLimit} khách`,
      'ok'
    );
  } catch (err) {
    setStatus(`Lỗi khi quét: ${err.message}`, 'err');
  } finally {
    btn.disabled = false;
  }
});

loadSettings();
