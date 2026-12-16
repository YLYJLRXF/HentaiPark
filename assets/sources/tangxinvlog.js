/* 糖心Vlog：解析服务端渲染页面与公开搜索索引，播放走原生 HLS 会话。 */
Park.register({
  i18n: {
    'zh-Hant': {'糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放': '糖心Vlog 原創成人影片，支援精選推薦、搜尋與 HLS 播放'},
    ja: {'糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放': '糖心Vlog のオリジナル成人動画。おすすめ、検索、HLS 再生に対応'},
    ko: {'糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放': 'TangxinVlog 오리지널 성인 동영상, 추천 목록, 검색 및 HLS 재생 지원'},
    en: {'糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放': 'Original adult videos from TangxinVlog with featured recommendations, search and HLS playback'},
    es: {'糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放': 'Vídeos para adultos originales de TangxinVlog con recomendaciones destacadas, búsqueda y reproducción HLS'},
    ru: {'糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放': 'Оригинальные видео для взрослых от TangxinVlog: подборки, поиск и воспроизведение HLS'},
    ar: {'糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放': 'فيديوهات أصلية للبالغين من TangxinVlog مع توصيات مختارة وبحث وتشغيل HLS'},
  },
  key: 'tangxinvlog', name: '糖心Vlog', version: '0.0.1', minAppVersion: '0.13.6', type: 'video', category: 'adult',
  color: '#FF5773', description: '糖心Vlog 原创成人视频，支持精选推荐、搜索与 HLS 播放', language: 'zh',
  homepage: 'https://tangxinvlog.app/', domains: ['tangxinvlog.app'],
  network: {mode: 'native', origin: 'https://tangxinvlog.app', vpnHint: true},
  imageHeaders: {Referer: 'https://tangxinvlog.app/'},
  media: {mode: 'native', scope: 'session', origin: 'https://tangxinvlog.app'},
  idPattern: '^[0-9a-f]{3,32}$', idExample: '6b20a4e3625677c878030d61',
  linkPatterns: ['tangxinvlog\\.app/(?:zh-tw/)?v/([0-9a-f]{3,32})(?:[/?#]|$)'],
  defaultFeed: 'featured', feeds: [{key: 'featured', label: '推荐'}], searchHint: '搜索作品名、标签或作者',
  BASE: 'https://tangxinvlog.app', MEDIA: 'https://t.5gcdn.xyz/videos', PAGE_SIZE: 20,
  validId(value) {
    const id = String(value || '').trim().toLowerCase();
    if (!/^[0-9a-f]{3,32}$/.test(id)) throw Park.error('NOT_FOUND', '影片编号无效');
    return id;
  },
  publicUrl(value, base = this.BASE) {
    const raw = String(value || '').trim();
    if (!raw) return null;
    try { const url = new URL(raw, base); return Park.url.parse(url.href, base, [url.hostname]); } catch (_) { return null; }
  },
  mediaUrl(value, id) {
    // 媒体 CDN 会更换主机，按会话授权，只校验公网 HTTPS 与带作品 ID 的 HLS 路径。
    const raw = String(value || '').trim();
    if (!raw) return null;
    try {
      const url = new URL(raw);
      const checked = Park.url.parse(url.href, url.href, [url.hostname]);
      return checked && /\.m3u8$/i.test(checked.pathname) && checked.pathname.includes('/' + id + '/') ? checked.href : null;
    } catch (_) { return null; }
  },
  fold(value) { return String(value ?? '').normalize('NFKC').toLowerCase(); },
  tokens(keyword) { return this.fold(keyword).split(/\s+/).filter(Boolean); },
  async page(url) {
    const r = await this.http.get(url, {headers: {Referer: this.BASE + '/'}, timeout: 30000});
    if (r.status === 404) throw Park.error('NOT_FOUND', '影片不存在');
    if (!r.ok) throw Park.error('HTTP', '短视频请求失败');
    const finalUrl = Park.url.response(this, r, url);
    if (r.body.length > 4 * 1024 * 1024) throw Park.error('PARSE', '短视频数据解析失败');
    return {doc: Park.html.parse(r.body), html: r.body, url: finalUrl};
  },
  ld(doc) {
    for (const node of doc.querySelectorAll('script[type="application/ld+json"]')) {
      let data;
      try { data = JSON.parse(node.textContent || ''); } catch (_) { continue; }
      const list = Array.isArray(data) ? data : Array.isArray(data?.['@graph']) ? data['@graph'] : [data];
      for (const row of list) {
        const type = row && row['@type'];
        if (type === 'VideoObject' || Array.isArray(type) && type.includes('VideoObject')) return row;
      }
    }
    return null;
  },
  cards(doc) {
    const items = [], seen = new Set();
    for (const card of doc.querySelectorAll('article.card')) {
      const link = card.querySelector('a.cover-link[href]') || card.querySelector('h3.title a[href]') || card.querySelector('a[href]');
      const u = link && Park.url.site(this, link.getAttribute('href'));
      const id = u && /^\/v\/([0-9a-f]{3,32})\/$/.exec(u.pathname)?.[1];
      if (!id || seen.has(id)) continue;
      const title = Park.html.text(card.querySelector('h3.title a, .title a, h3.title')).replace(/\s+/g, ' ').trim();
      if (!title) continue;
      const img = card.querySelector('.cover-wrap img, img');
      const cover = img ? this.publicUrl(img.getAttribute('src'))?.href || '' : '';
      const ratio = img ? Number(img.getAttribute('width')) / Number(img.getAttribute('height')) : 0;
      const author = Park.html.text(card.querySelector('.byline a.nickname, a.nickname')).replace(/^@+\s*/, '').trim();
      const duration = Park.html.text(card.querySelector('.duration'));
      seen.add(id);
      const item = {id, title, cover, coverAspect: ratio > 0 && Number.isFinite(ratio) ? ratio : 16 / 9,
        url: this.BASE + '/v/' + id + '/', authors: author ? [author] : []};
      if (duration) item.duration = duration;
      items.push(item);
    }
    return items;
  },
  isoDuration(value) {
    const m = /^PT(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?$/.exec(String(value || ''));
    if (!m) return '';
    const h = Number(m[1] || 0), min = Number(m[2] || 0), sec = Number(m[3] || 0);
    return h ? h + ':' + String(min).padStart(2, '0') + ':' + String(sec).padStart(2, '0')
      : String(min) + ':' + String(sec).padStart(2, '0');
  },
  metric(doc, label) {
    for (const node of doc.querySelectorAll('.byline .metric')) {
      const text = Park.html.text(node);
      if (!text.includes(label)) continue;
      const m = /([\d.,]+\s*[KkMmWw万萬億亿]?)\s*$/.exec(text);
      const value = m ? Park.utils.parseCount(m[1]) : null;
      if (Number.isFinite(value)) return value;
    }
    return null;
  },
  async feed(key, req = {}) {
    if (key !== 'featured') throw Park.error('CONFIG', '未知视频列表');
    const page = Math.max(1, Math.floor(Number(req.page) || 1));
    const path = page === 1 ? '/featured/' : '/featured/' + page + '/';
    const result = await this.page(this.BASE + path);
    if (result.url.pathname !== path) throw Park.error('PARSE', '短视频数据解析失败');
    const items = this.cards(result.doc);
    if (!items.length) throw Park.error('PARSE', '短视频数据解析失败');
    let totalPages, total;
    const countText = Park.html.text(result.doc.querySelector('.featured-head .count, .count'));
    const totalMatch = /共\s*(\d+)\s*部视频/.exec(countText);
    const pageMatch = /第\s*(\d+)\s*\/\s*(\d+)\s*页/.exec(countText);
    if (totalMatch) total = Number(totalMatch[1]);
    if (pageMatch) {
      if (Number(pageMatch[1]) !== page) throw Park.error('PARSE', '短视频数据解析失败');
      totalPages = Number(pageMatch[2]);
    }
    let hasNext = false;
    for (const a of result.doc.querySelectorAll('a.pager-link[href]')) {
      const u = Park.url.site(this, a.getAttribute('href'));
      const m = u && /^\/featured\/(\d+)\/?$/.exec(u.pathname);
      if (m && Number(m[1]) === page + 1) { hasNext = true; break; }
    }
    if (totalPages != null && page >= totalPages) hasNext = false;
    return {items, page, hasNext,
      ...(totalPages != null ? {totalPages} : {}), ...(total != null ? {total} : {})};
  },
  indexEntry(row) {
    if (!Array.isArray(row) || typeof row[0] !== 'string' || typeof row[1] !== 'string') return null;
    const id = row[0].trim().toLowerCase(), title = row[1].replace(/\s+/g, ' ').trim();
    if (!/^[0-9a-f]{3,32}$/.test(id) || !title) return null;
    const author = typeof row[2] === 'string' ? row[2].replace(/\s+/g, ' ').trim() : '';
    const tags = Array.isArray(row[3]) ? row[3].filter(tag => typeof tag === 'string' && tag.trim()).map(tag => tag.trim()) : [];
    const duration = typeof row[4] === 'string' ? row[4].trim() : '';
    const description = typeof row[5] === 'string' ? row[5] : '';
    return {id, title, author, duration,
      nameText: this.fold(title), nicknameText: this.fold(author),
      tagTexts: tags.map(tag => this.fold(tag)), descriptionText: this.fold(description)};
  },
  entryScore(entry, token) {
    let score = 0;
    if (entry.nicknameText === token) score += 8;
    else if (entry.nicknameText.includes(token)) score += 3;
    if (entry.tagTexts.includes(token)) score += 6;
    else if (entry.tagTexts.some(tag => tag.includes(token))) score += 2;
    if (entry.nameText.includes(token)) score += 4;
    if (score === 0 && entry.descriptionText.includes(token)) score += 1;
    return score;
  },
  async search(req = {}) {
    const keyword = String(req.keyword || '').trim();
    const page = Math.max(1, Math.floor(Number(req.page) || 1));
    if (!keyword) return {items: [], page: 1, hasNext: false};
    const tokens = this.tokens(keyword);
    if (!tokens.length) return {items: [], page: 1, hasNext: false};
    const searchUrl = this.BASE + '/search/', searchRes = await this.http.get(searchUrl, {headers: {Referer: this.BASE + '/'}, timeout: 30000});
    if (!searchRes.ok) throw Park.error('HTTP', '短视频请求失败');
    const searchFinal = Park.url.response(this, searchRes, searchUrl);
    if (searchFinal.pathname !== '/search/' || searchRes.body.length > 4 * 1024 * 1024) throw Park.error('PARSE', '短视频数据解析失败');
    const node = Park.html.parse(searchRes.body).querySelector('#search[data-index]');
    if (!node) throw Park.error('PARSE', '短视频数据解析失败');
    const indexUrl = Park.url.site(this, node.getAttribute('data-index'));
    if (!indexUrl || indexUrl.pathname !== '/search-index.json') throw Park.error('PARSE', '短视频数据解析失败');
    let mediaBase;
    try {
      const rawBase = new URL(String(node.getAttribute('data-media-base') || '').trim() || this.MEDIA);
      const cleanPath = rawBase.pathname.replace(/\/+$/, '');
      const checked = Park.url.parse(rawBase.href, this.BASE, [rawBase.hostname]);
      if (!checked || checked.search || cleanPath !== '/videos') throw new Error();
      mediaBase = rawBase.origin + cleanPath;
    } catch (_) { throw Park.error('PARSE', '短视频数据解析失败'); }
    const indexRes = await this.http.get(indexUrl.href, {headers: {Referer: searchFinal.href}, timeout: 30000});
    if (!indexRes.ok) throw Park.error('HTTP', '短视频请求失败');
    const indexFinal = Park.url.response(this, indexRes, indexUrl.href);
    if (indexFinal.pathname !== '/search-index.json' || indexRes.body.length > 4 * 1024 * 1024) throw Park.error('PARSE', '短视频数据解析失败');
    let rows;
    try { rows = JSON.parse(indexRes.body); } catch (_) { throw Park.error('PARSE', '短视频数据解析失败'); }
    if (!Array.isArray(rows) || !rows.length) throw Park.error('PARSE', '短视频数据解析失败');
    const matches = [];
    rows.forEach((row, order) => {
      const entry = this.indexEntry(row);
      if (!entry) return;
      let score = 0;
      for (const token of tokens) {
        const value = this.entryScore(entry, token);
        if (!value) return;
        score += value;
      }
      matches.push({entry, score, order});
    });
    matches.sort((a, b) => b.score - a.score || a.order - b.order);
    const start = (page - 1) * this.PAGE_SIZE, slice = matches.slice(start, start + this.PAGE_SIZE);
    const totalPages = Math.ceil(matches.length / this.PAGE_SIZE);
    return {items: slice.map(({entry}) => {
      const cover = this.publicUrl(mediaBase + '/' + entry.id + '/cover.jpg')?.href || '';
      return {id: entry.id, title: entry.title, cover, coverAspect: 16 / 9, url: this.BASE + '/v/' + entry.id + '/',
        duration: entry.duration || undefined, authors: entry.author ? [entry.author] : []};
    }), page, total: matches.length, totalPages, hasNext: page < totalPages};
  },
  async detailPage(id) {
    id = this.validId(id);
    const result = await this.page(this.BASE + '/v/' + id + '/');
    if (result.url.pathname !== '/v/' + id + '/') throw Park.error('NOT_FOUND', '影片不存在');
    return {...result, id, ld: this.ld(result.doc)};
  },
  async detail(id) {
    const result = await this.detailPage(id), {doc, ld} = result, workId = result.id;
    const title = (Park.html.text(doc.querySelector('h1')) || (typeof ld?.name === 'string' ? ld.name : '')).replace(/\s+/g, ' ').trim();
    if (!title) throw Park.error('PARSE', '短视频数据解析失败');
    let author = Park.html.text(doc.querySelector('.byline a.nickname, a.nickname')).replace(/^@+\s*/, '').trim();
    if (!author && ld?.creator) {
      const creator = Array.isArray(ld.creator) ? ld.creator[0] : ld.creator;
      if (typeof creator?.name === 'string') author = creator.name.replace(/\s+/g, ' ').trim();
    }
    const poster = doc.querySelector('#player')?.getAttribute('poster') || doc.querySelector('video[poster]')?.getAttribute('poster')
      || doc.querySelector('meta[property="og:image"]')?.getAttribute('content') || '';
    const rawCover = (typeof ld?.thumbnailUrl === 'string' && ld.thumbnailUrl) || poster;
    const cover = this.publicUrl(rawCover)?.href || '';
    const duration = Park.html.text(doc.querySelector('.byline .duration')).trim() || this.isoDuration(ld?.duration);
    const time = doc.querySelector('.byline time[datetime]');
    const uploaded = (time?.getAttribute('datetime') || (typeof ld?.uploadDate === 'string' ? ld.uploadDate.slice(0, 10) : '')).trim();
    const tags = [], seen = new Set();
    const addTag = (raw) => {
      const name = String(raw || '').replace(/\s+/g, ' ').trim();
      if (!name || name.length > 240 || seen.has(name.toLowerCase())) return;
      seen.add(name.toLowerCase());
      tags.push({name, keyword: name});
    };
    for (const a of doc.querySelectorAll('.tags a.tag')) addTag(Park.html.text(a));
    if (!tags.length && typeof ld?.keywords === 'string') String(ld.keywords).split(/[,，]/).forEach(addTag);
    const likes = this.metric(doc, '喜欢'), views = this.metric(doc, '播放');
    const related = this.cards(doc).filter(item => item.id !== workId);
    const description = typeof ld?.description === 'string' ? ld.description.trim() : '';
    return {id: workId, title, cover, coverAspect: 16 / 9, url: result.url.href,
      description, authors: author ? [author] : [], ...(author ? {authorSearch: {keyword: author}} : {}),
      duration: duration || undefined, uploaded: uploaded || undefined,
      likes: likes ?? undefined, views: views ?? undefined,
      tags: tags.length ? [{namespace: 'tag', label: '标签', tags}] : [], chapters: null, related};
  },
  async videos(id) {
    id = this.validId(id);
    const {html, ld} = await this.detailPage(id), candidates = [];
    if (typeof ld?.contentUrl === 'string') candidates.push(ld.contentUrl);
    for (const m of html.matchAll(/\bm3u8\s*=\s*["']([^"']+)["']/g)) candidates.push(m[1]);
    for (const m of html.matchAll(/https:\/\/[^"'\s<>]+\.m3u8(?:\?[^"'\s<>]*)?/g)) candidates.push(m[0]);
    let url = null;
    for (const value of candidates) { url = this.mediaUrl(value, id); if (url) break; }
    if (!url) throw Park.error('UNSUPPORTED', '此影片暂无可用播放地址');
    return [{url, quality: 0, label: '原画', format: 'hls', preferred: true, headers: {Referer: this.BASE + '/'}}];
  },
});

// 更新订阅维度由本站插件声明，保留原有浏览入口。
Park.enableUpdateSubscriptions(Park.__pending, {"dimensions":[{"key":"search","label":"搜索关键词","hint":"输入作品、作者或话题关键词"},{"key":"filter","label":"标签或作者筛选","hint":"从详情页标签菜单添加"}]});
