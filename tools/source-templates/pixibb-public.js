  // Public featured rows link to independent galleries. The REST IDs are not
  // interchangeable across hosts, so keep the site and the slug in the local key.
  const publicAlbumId = /^(cosplay|sexy):([\p{L}\p{N}_-]{1,220})$/u;
  function albumCards(source, doc, seen) {
    const items = [];
    for (const row of doc.querySelectorAll('.featured__post-single')) {
      const a = row.querySelector('.post-title a[href]');
      const href = a?.getAttribute('href'), label = Park.html.text(a);
      if (!label || !hostAllowed(href)) continue;
      const url = new URL(href);
      if (row.querySelector('.post-cat')?.getAttribute('href') !== url.origin + '/albums/') continue;
      const match = /^https:\/\/(cosplay|sexy)\.pixibb\.com\/([^/?#]+)\/$/.exec(url.href);
      if (!match) continue;
      let id;
      try { id = match[1] + ':' + idValue(match[2]); } catch (_) { continue; }
      if (!publicAlbumId.test(id) || seen.has(id) || (source.config.blockAI && /\bai\b/i.test(label))) continue;
      const img = row.querySelector('.post-thumb img');
      const cover = img?.getAttribute('data-src') || img?.getAttribute('src') || '';
      seen.add(id);
      items.push({id, title:label, cover:imageAllowed(cover) ? cover : '', url:url.href, coverAspect:0.75});
    }
    return items;
  }
  // /home/ is a fixed selection. Continue in the public archive linked by the
  // site, without replaying the selection or treating it as a paged ranking.
  async function featured(source, req) {
    const page = pageNumber(req.page);
    if (page > 1) return albumList(source, page, page - 1);
    const doc = Park.html.parse(await source.http.text(SITE.home + SITE.popular));
    const items = albumCards(source, doc, new Set());
    if (!items.length) throw Park.error('PARSE','未找到图片推荐或热门列表');
    const hasNext = [...doc.querySelectorAll('a[href]')].some(a =>
      [SITE.home + '/albums/', '/albums/'].includes(a.getAttribute('href')));
    return {items, page, hasNext};
  }
  async function albumList(source, page, batch) {
    const items = [], seen = new Set();
    let hasNext = false;
    // Two 12-card archive pages per batch. Keep page jumps deterministic.
    for (let n = batch * 2 - 1; n <= batch * 2; n++) {
      const base = SITE.home + '/albums/';
      const url = n === 1 ? base : base + 'page/' + n + '/';
      const res = source.http.ensureOk(await source.http.get(url));
      if (new URL(res.url || url).href !== url) throw Park.error('PARSE','图集数据格式无效');
      const doc = Park.html.parse(res.body);
      if (!doc.querySelector('.featured__post-single')) throw Park.error('PARSE','图集数据格式无效');
      items.push(...albumCards(source, doc, seen));
      const next = base + 'page/' + (n + 1) + '/';
      hasNext = [...doc.querySelectorAll('.pagination_wrap a[href]')].some(a =>
        [next, new URL(next).pathname].includes(a.getAttribute('href')));
      if (!hasNext) break;
    }
    return {items, page, hasNext};
  }
  async function albumPage(source, id, page = 1) {
    const m = publicAlbumId.exec(id);
    if (!m || !Number.isInteger(page) || page < 1 || page > 100) throw Park.error('NOT_FOUND','图集编号无效');
    const base = 'https://' + m[1] + '.pixibb.com/' + encodeURIComponent(m[2]) + '/';
    const url = base + (page === 1 ? '' : page + '/');
    const r = source.http.ensureOk(await source.http.get(url));
    if (new URL(r.url || url).origin !== new URL(base).origin) throw Park.error('BLOCKED','访问受限');
    const article = Park.html.parse(r.body).querySelector('article.post-details');
    const title = Park.html.text(article?.querySelector('h1.post-main-title'));
    const expected = m[1] === 'sexy' ? 'category-sexy-girls' : 'category-cosplay';
    if (!title || !article.classList.contains(expected) ||
        (source.config.blockAI && /(?:^|[\s_-])ai(?:$|[\s_-])/i.test(article.className + ' ' + title)))
      throw Park.error('BLOCKED','此图集已被站点的筛选规则屏蔽');
    const content = article.querySelector('.entry-content');
    const pages = images({content:{rendered:content?.innerHTML || ''}});
    if (!pages.length) throw Park.error('NOT_FOUND','此图集没有可用图片');
    let last = 1;
    for (const a of content.querySelectorAll('.page-links a[href]')) {
      const link = a.getAttribute('href') || '';
      const tail = link.startsWith(base) ? link.slice(base.length) : '';
      if (/^[1-9]\d?\/$/.test(tail)) last = Math.max(last, Number(tail.slice(0,-1)));
    }
    return {url:base, title, pages, last};
  }
  async function albumDetail(source, id) {
    const {url,title,pages,last} = await albumPage(source,id);
    return {id,title,url,cover:pages[0].url,thumbnails:pages.map(p=>p.url),
      chapters:Array.from({length:last},(_,i)=>({id:String(i+1),title:String(i+1)}))};
  }
