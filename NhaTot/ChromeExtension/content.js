(() => {
  if (window.__nhatotRadarLoaded) return;
  window.__nhatotRadarLoaded = true;

  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const noiseBtnRegex = /^(Like|Comment|Share|Send|Reply|See more|See translation|Follow|Join|Thích|Bình luận|Chia sẻ|Trả lời|Phản hồi|Xem thêm|Xem bản dịch|Theo dõi|Tham gia)$/i;

  function cleanHref(url) {
    if (!url) return '';
    return url.split('?__cft__')[0].split('&__cft__')[0].split('#')[0];
  }

  function extractUid(profileUrl) {
    if (!profileUrl) return null;
    const idMatch = profileUrl.match(/profile\.php\?id=(\d{6,})/i);
    if (idMatch) return idMatch[1];
    const slugMatch = profileUrl.match(/facebook\.com\/([A-Za-z0-9\.]{3,60})/i);
    if (slugMatch && !['groups', 'pages', 'watch', 'reel', 'photo', 'hashtag', 'search'].includes(slugMatch[1].toLowerCase())) {
      return slugMatch[1];
    }
    return null;
  }

  async function trySelectNewestSortOnPage() {
    try {
      const feedTrigger = /^(phù hợp nhất|hoạt động gần đây|bài viết nổi bật|most relevant|recent activity|top posts)$/i;
      const feedNewest = /(bài viết mới|mới nhất|new posts|most recent)/i;
      const buttons = Array.from(document.querySelectorAll('div[role="button"], span[role="button"], a[role="button"]'));
      const openFeedBtn = buttons.find(el => feedTrigger.test((el.innerText || '').trim().split('\n')[0].trim()));
      if (openFeedBtn) {
        openFeedBtn.click();
        await sleep(700);
        const options = Array.from(document.querySelectorAll('div[role="menuitem"], div[role="menuitemradio"], span'));
        const newestOpt = options.find(opt => {
          const txt = (opt.innerText || '').trim();
          return txt.length > 0 && txt.length <= 40 && feedNewest.test(txt);
        });
        if (newestOpt) {
          newestOpt.click();
          await sleep(1200);
        }
      }

      const commentTrigger = /^(phù hợp nhất|bình luận hàng đầu|most relevant|top comments)$/i;
      const commentNewest = /(mới nhất|newest)/i;
      const commentBtns = Array.from(document.querySelectorAll('div[role="button"], span[role="button"]'));
      const openCmtBtn = commentBtns.find(el => commentTrigger.test((el.innerText || '').trim().split('\n')[0].trim()));
      if (openCmtBtn) {
        openCmtBtn.click();
        await sleep(500);
        const cOptions = Array.from(document.querySelectorAll('div[role="menuitem"], div[role="menuitemradio"], span'));
        const newestCmtOpt = cOptions.find(opt => {
          const txt = (opt.innerText || '').trim();
          return txt.length > 0 && txt.length <= 40 && commentNewest.test(txt);
        });
        if (newestCmtOpt) {
          newestCmtOpt.click();
          await sleep(800);
        }
      }
    } catch {}
  }

  async function scrapeCurrentFacebookTab(scrollSteps) {
    const channelName = (document.querySelector('h1')?.innerText || document.title || 'Facebook').trim();
    const steps = Math.max(1, Math.min(20, Number(scrollSteps) || 6));

    await trySelectNewestSortOnPage();

    for (let i = 0; i < steps; i++) {
      window.scrollBy(0, 1100);
      await sleep(1100 + Math.floor(Math.random() * 700));
    }

    // Mở nhẹ một số nút "Xem thêm bình luận" đang hiển thị trên viewport
    const moreBtns = Array.from(document.querySelectorAll('div[role="button"], span[role="button"]'))
      .filter(b => /xem thêm.*bình luận|view more comments|bình luận khác/i.test(b.innerText || ''))
      .slice(0, 8);
    for (const btn of moreBtns) {
      try { btn.click(); } catch {}
    }
    if (moreBtns.length > 0) await sleep(1200);

    const postsMap = new Map();
    const articles = Array.from(document.querySelectorAll('div[role="article"]'));

    for (const art of articles) {
      const postLinkEl = art.querySelector('a[href*="/posts/"], a[href*="/permalink/"], a[href*="story_fbid"], a[href*="pfbid"], a[href*="/videos/"]');
      if (!postLinkEl || !postLinkEl.href) continue;

      const postUrl = cleanHref(postLinkEl.href);
      if (!postUrl || postUrl.includes('/comment_id=')) continue;

      const msgEl = art.querySelector('div[data-ad-preview="message"]');
      const title = (msgEl?.innerText || art.innerText || '').trim().split('\n')[0].slice(0, 280);
      const authorEl = art.querySelector('h2 a, h3 a, h4 a, strong a');
      const authorName = (authorEl?.innerText || '').trim() || channelName;

      if (!postsMap.has(postUrl)) {
        postsMap.set(postUrl, {
          postUrl,
          postTitle: title,
          authorName,
          comments: []
        });
      }

      const entry = postsMap.get(postUrl);
      const tsRegex = /^\d+\s*(?:s|m|h|d|w|y|giây|phút|giờ|ngày|tuần|năm|sec|min|hr|day|wk|yr)s?$/i;
      const subArticles = Array.from(art.querySelectorAll('div[role="article"]'));
      for (const cArt of subArticles) {
        const cCandidates = Array.from(cArt.querySelectorAll('a[href*="facebook.com/"]'))
          .map(a => ({ a, txt: (a.innerText || '').trim(), href: a.href || '' }))
          .filter(x => x.txt && !tsRegex.test(x.txt) && !noiseBtnRegex.test(x.txt));
        const cLink = (cCandidates.find(x => !x.href.includes('comment_id=')) || cCandidates[0])?.a;
        const commenterName = (cLink?.innerText || '').trim();
        const commenterProfileUrl = cleanHref(cLink?.href || '');
        const parts = Array.from(cArt.querySelectorAll('div[dir="auto"], span[dir="auto"]'))
          .map(x => (x.innerText || '').trim())
          .filter(t => t && t !== commenterName && !noiseBtnRegex.test(t));
        const commentText = Array.from(new Set(parts)).join(' ').trim();
        if (!commenterName || !commentText) continue;
        if (!entry.comments.some(x => x.commenterName === commenterName && x.commentText === commentText)) {
          entry.comments.push({
            commenterName: commenterName.slice(0, 180),
            commenterUid: extractUid(commenterProfileUrl),
            commenterProfileUrl,
            commentText: commentText.slice(0, 1500)
          });
        }
      }
    }

    return {
      channelName,
      posts: Array.from(postsMap.values()).slice(0, 60)
    };
  }

  chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
    if (msg?.action === 'SCRAPE_FB_TAB') {
      scrapeCurrentFacebookTab(msg.scrollSteps)
        .then(res => sendResponse(res))
        .catch(err => sendResponse({ error: err.message, posts: [] }));
      return true;
    }
  });
})();
