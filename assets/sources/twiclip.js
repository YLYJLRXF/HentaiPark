Park.register({
  key: 'twiclip', name: 'TwiClip', version: '0.0.1', minAppVersion: '0.16.1',
  type: 'video', category: 'shortvideo', language: 'zh', color: '#179BE8',
  description: '推特视频热榜',
  i18n: {
    'zh-Hant': {'推特视频热榜': '推特影片熱榜'},
    ja: {'推特视频热榜': 'X（Twitter）動画人気ランキング'},
    ko: {'推特视频热榜': '트위터 인기 동영상 순위'},
    en: {'推特视频热榜': 'Trending videos on X (Twitter)'},
    es: {'推特视频热榜': 'Vídeos populares de X (Twitter)'},
    ru: {'推特视频热榜': 'Популярные видео из X (Twitter)'},
    ar: {'推特视频热榜': 'الفيديوهات الرائجة على إكس (تويتر)'},
  },
  homepage: 'https://twiclip.app/?view=heat&sort=rank', domains: ['twiclip.app'],
  network: {mode: 'native', vpnHint: true},
  media: {mode: 'native', scope: 'session', origin: 'https://twiclip.app'},
  idPattern: '^[a-zA-Z0-9_-]{1,100}$',
  defaultFeed: 'heat', feeds: [{key: 'heat', label: '推特视频热榜'}],
  rankings: [{key: 'heat', label: '推特视频热榜', category: 'shortvideo', metric: '站内热度', feed: 'heat'}],

  validId(id) {
    if (typeof id !== 'string' || !new RegExp(this.idPattern).test(id)) throw Park.error('NOT_FOUND', '影片编号无效');
    return id;
  },
  async clips(board, keyword, offset) {
    const url = 'https://twiclip.app/api/clips?board=' + board + '&q=' + encodeURIComponent(keyword)
      + '&duration=&likes=0&sort=rank&offset=' + offset;
    const data = await this.http.json(url, {timeout: 20000});
    if (!Array.isArray(data?.items) || !Number.isSafeInteger(data.total) || data.total < 0)
      throw Park.error('PARSE', '短视频数据解析失败');
    return data;
  },
  item(row, ranked) {
    const id = this.validId(row.id);
    const duration = Math.max(0, Math.round(Number(row.duration_seconds) || 0));
    const time = Math.floor(duration / 60) + ':' + String(duration % 60).padStart(2, '0');
    const rank = ranked && Number.isSafeInteger(row.rank) && row.rank > 0 ? row.rank : null;
    return {
      id, duration, title: (rank ? '#' + rank : 'TwiClip') + ' · ' + time + ' · ' + id.slice(-8),
      ...(rank ? {rank} : {}),
      cover: 'https://twiclip.app/media/cover/' + id,
      url: this.homepage + '&clip=' + id,
    };
  },
  async listing({page = 1, cursor}, keyword) {
    // 原站用已取回的记录数作为偏移量，末页可能不足 40 条。
    const offset = cursor ? Number(cursor) : (page - 1) * 40;
    if (!Number.isSafeInteger(offset) || offset < 0) throw Park.error('CONFIG', '短视频分页数据无效');
    const data = await this.clips(keyword ? 'all' : 'heat', keyword, offset);
    const items = data.items.map(row => this.item(row, !keyword));
    const next = offset + items.length;
    if (!items.length && offset < data.total) throw Park.error('PARSE', '短视频数据解析失败');
    return {items, page, hasNext: next < data.total, ...(next < data.total ? {cursor: String(next)} : {})};
  },
  async feed(key, req = {}) { return this.listing(req, ''); },
  async search(req = {}) {
    const keyword = String(req.keyword || '').trim();
    return keyword ? this.listing(req, keyword) : {items: [], page: 1, hasNext: false};
  },
  async detail(id) {
    // 与原站分享链接恢复逻辑一致，脱榜后仍可按完整编号查找。
    const data = await this.clips('all', this.validId(id), 0);
    const row = data.items.find(item => item.id === id);
    if (!row) throw Park.error('NOT_FOUND', '影片不存在');
    return {...this.item(row, false), tags: [], chapters: null};
  },
  async videos(id) {
    return [{url: 'https://twiclip.app/media/video/' + this.validId(id), format: 'mp4',
      quality: 0, label: '原画', preferred: true}];
  },
});
