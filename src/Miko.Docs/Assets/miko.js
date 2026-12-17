(() => {
  'use strict';
  const base = document.querySelector('meta[name="miko-base"]').content;
  const zh = document.documentElement.lang.toLowerCase().startsWith('zh');
  const t = (english, chinese) => zh ? chinese : english;
  const languages = document.querySelector('.language-menu');
  const versions = document.querySelector('.version-menu');
  for (const dropdown of [languages, versions].filter(Boolean)) {
    document.addEventListener('click', event => {
      if (!dropdown.contains(event.target)) dropdown.open = false;
    });
    dropdown.addEventListener('keydown', event => {
      if (event.key === 'Escape' && dropdown.open) {
        dropdown.open = false;
        dropdown.querySelector('summary').focus();
      }
    });
  }

  if (versions) {
    // One shared index lets a new release (or retirement) update older builds too.
    const { root, version: current } = versions.dataset;
    const prefix = version => root + (version === 'latest' ? '' : version + '/');
    const locale = base.slice(prefix(current).length);
    fetch(root + 'versions.json', { cache: 'no-cache' }).then(response => {
      if (!response.ok) throw new Error('Version index unavailable');
      return response.json();
    }).then(entries => {
      function updateVersions() {
        const route = decodeURI(location.pathname).slice(prefix(current).length);
        versions.querySelector('div').replaceChildren(...entries.map(({ version, pages }) => {
          const link = document.createElement('a');
          link.textContent = version;
          if (version === current) link.setAttribute('aria-current', 'page');
          // Older releases can lack a page or even the entire translation.
          link.href = prefix(version) + (pages?.includes(route) ? route : pages?.includes(locale) ? locale : '');
          return link;
        }));
      }
      updateVersions();
      document.addEventListener('miko:article', updateVersions);
    }).catch(() => { /* The static link to latest remains available. */ });
  }
  const theme = document.getElementById('theme-toggle');
  const syncTheme = () => {
    const dark = document.documentElement.classList.contains('dark');
    theme?.setAttribute('aria-pressed', String(dark));
    theme?.setAttribute('aria-label', dark ? t('Switch to light theme', '切换浅色模式') : t('Switch to dark theme', '切换深色模式'));
  };
  syncTheme();
  theme?.addEventListener('click', () => {
    const dark = document.documentElement.classList.toggle('dark');
    try { localStorage.setItem('miko-theme', dark ? 'dark' : 'light'); } catch { /* Storage may be disabled. */ }
    syncTheme();
  });
  const menu = document.getElementById('mobile-nav');
  const toggle = document.getElementById('menu-toggle');
  const closeMenu = () => { menu.hidden = true; toggle.setAttribute('aria-expanded', 'false'); };
  toggle.addEventListener('click', () => {
    menu.hidden = !menu.hidden;
    toggle.setAttribute('aria-expanded', String(!menu.hidden));
  });
  menu.addEventListener('click', event => { if (event.target.closest('a')) closeMenu(); });
  matchMedia('(min-width: 1024px)').addEventListener('change', event => { if (event.matches) closeMenu(); });
  document.addEventListener('keydown', event => { if (event.key === 'Escape') closeMenu(); });

  // Keep matching desktop and mobile groups in sync across full-page navigation.
  const groups = [...document.querySelectorAll('.VPSidebarItem[data-nav-key]')];
  const groupKey = group => {
    const path = [];
    for (let current = group; current; current = current.parentElement.closest('.VPSidebarItem[data-nav-key]')) path.unshift(current.dataset.navKey);
    return 'miko-sidebar:' + base + JSON.stringify(path);
  };
  for (const group of groups) {
    const key = groupKey(group);
    try {
      const saved = sessionStorage.getItem(key);
      if (saved !== null) group.open = saved === 'true';
    } catch { /* Storage may be disabled. */ }
    group.addEventListener('toggle', () => {
      try { sessionStorage.setItem(key, String(group.open)); } catch { /* Storage may be disabled. */ }
      for (const other of groups) if (other !== group && groupKey(other) === key && other.open !== group.open) other.open = group.open;
    });
  }
  const flyouts = [...document.querySelectorAll('.VPNavBarMenu > .VPNavBarMenuGroup')];
  for (const flyout of flyouts) {
    flyout.addEventListener('pointerenter', event => { if (event.pointerType === 'mouse') flyout.open = true; });
    flyout.addEventListener('pointerleave', event => { if (event.pointerType === 'mouse' && !flyout.contains(document.activeElement)) flyout.open = false; });
    flyout.addEventListener('focusout', event => { if (!flyout.contains(event.relatedTarget) && !flyout.matches(':hover')) flyout.open = false; });
  }
  document.addEventListener('click', event => { for (const flyout of flyouts) if (!flyout.contains(event.target)) flyout.open = false; });
  document.addEventListener('keydown', event => { if (event.key === 'Escape') for (const flyout of flyouts) flyout.open = false; });

  function initCopyButton(button) {
    let timer;
    let pending = false;
    const label = text => { button.setAttribute('aria-label', text); button.title = text; };
    const reset = () => { button.classList.remove('copied'); label(t('Copy code', '复制代码')); };
    reset();
    button.addEventListener('click', async () => {
      if (pending) return;
      pending = true;
      clearTimeout(timer);
      reset();
      try {
        await navigator.clipboard.writeText(button.parentElement.querySelector('code').textContent);
        button.classList.add('copied');
        label(t('Copied', '已复制'));
      } catch {
        label(t('Copy failed; select the code manually', '复制失败，请手动选择代码'));
      } finally {
        pending = false;
        timer = setTimeout(reset, 2000);
      }
    });
  }

  let observer;
  function initArticle() {
    document.querySelectorAll('button.copy').forEach(initCopyButton);
    observer?.disconnect();
    if (!('IntersectionObserver' in window)) return;
    const links = [...document.querySelectorAll('.outline-link')];
    observer = new IntersectionObserver(entries => {
      for (const entry of entries) if (entry.isIntersecting) {
        for (const link of links) link.classList.toggle('active', decodeURIComponent(link.hash.slice(1)) === entry.target.id);
      }
    }, { rootMargin: '-80px 0px -65% 0px' });
    document.querySelectorAll('.vp-doc h2[id], .vp-doc h3[id]').forEach(heading => observer.observe(heading));
  }
  initArticle();

  function showArticle(next) {
    const content = next.querySelector('#main-content.has-sidebar');
    if (!content || next.querySelector('meta[name="miko-base"]')?.content !== base) throw new Error('Different page layout');
    document.getElementById('main-content').replaceWith(content);
    document.title = next.title;
    document.querySelector('meta[name="description"]').content = next.querySelector('meta[name="description"]').content;
    // Use the generated active states (top navigation can also highlight a whole section).
    for (const selector of ['.VPNavBarMenuLink', '.VPLink.link']) {
      const active = new Map([...next.querySelectorAll(selector + '.active')].map(link =>
        [link.getAttribute('href'), link.hasAttribute('aria-current')]));
      for (const link of document.querySelectorAll(selector)) {
        const href = link.getAttribute('href');
        link.classList.toggle('active', active.has(href));
        if (active.get(href)) link.setAttribute('aria-current', 'page');
        else link.removeAttribute('aria-current');
      }
    }
    if (languages) languages.replaceChildren(...next.querySelector('.language-menu').children);
    initArticle();
    document.dispatchEvent(new Event('miko:article'));
  }

  const sidebar = document.querySelector('.VPSidebar');
  if (sidebar && window.navigation && window.NavigateEvent && 'sourceElement' in NavigateEvent.prototype) {
    let articleUrl = new URL(location.href);
    navigation.addEventListener('navigate', event => {
      if (!event.canIntercept || event.downloadRequest !== null || event.navigationType === 'reload') return;
      const traversal = event.navigationType === 'traverse' && event.destination.sameDocument;
      if (!traversal && !event.hashChange && !event.sourceElement?.closest('a[data-doc-link]')) return;
      const url = new URL(event.destination.url);
      const samePage = url.pathname === articleUrl.pathname && url.search === articleUrl.search;
      if (samePage && event.hashChange) return;
      event.intercept({ handler: async () => {
        if (samePage) return;
        try {
          const response = await fetch(url, { signal: event.signal });
          if (!response.ok || response.redirected) throw new Error('Document unavailable');
          const html = await response.text();
          if (event.signal.aborted) return;
          showArticle(new DOMParser().parseFromString(html, 'text/html'));
          articleUrl = url;
          if (!traversal && !url.hash) window.scrollTo({ top: 0, behavior: 'instant' });
        } catch {
          // The browser already committed the destination URL. Retry as a normal page load.
          if (!event.signal.aborted) location.reload();
        }
      }});
    });
  } else if (sidebar) {
    // Browsers without the Navigation API still follow ordinary links. Carry the offset
    // only to the clicked document, after restoring its expanded groups above.
    const key = 'miko-sidebar-scroll:' + base;
    try {
      const saved = JSON.parse(sessionStorage.getItem(key));
      sessionStorage.removeItem(key);
      if (saved?.href === location.href) sidebar.scrollTop = saved.top;
    } catch { /* Storage may be disabled. */ }
    sidebar.addEventListener('click', event => {
      const link = event.target.closest('a[data-doc-link]');
      if (!link || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      try { sessionStorage.setItem(key, JSON.stringify({ href: link.href, top: sidebar.scrollTop })); } catch { /* Storage may be disabled. */ }
    });
  }

  const dialog = document.getElementById('search-dialog');
  if (!dialog) return;
  const input = document.getElementById('search-input');
  const results = document.getElementById('search-results');
  const status = document.getElementById('search-status');
  let indexPromise;
  let generation = 0;
  function loadIndex() {
    if (!indexPromise) indexPromise = fetch(base + 'assets/search-index.json').then(response => {
      if (!response.ok) throw new Error('Search index unavailable');
      return response.json();
    }).catch(error => { indexPromise = null; throw error; });
    return indexPromise;
  }
  const open = () => { if (!dialog.open) dialog.showModal(); input.focus(); };
  document.getElementById('search-open').addEventListener('click', open);
  document.addEventListener('keydown', event => {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') { event.preventDefault(); open(); }
  });
  dialog.addEventListener('click', event => {
    const rect = dialog.getBoundingClientRect();
    if (event.target === dialog && (event.clientX < rect.left || event.clientX > rect.right || event.clientY < rect.top || event.clientY > rect.bottom)) dialog.close();
  });
  input.addEventListener('input', async () => {
    const current = ++generation;
    const query = input.value.trim().toLocaleLowerCase();
    results.replaceChildren();
    if (!query) { status.textContent = t('Type to search the documentation', '输入关键词搜索文档'); return; }
    status.textContent = t('Searching…', '搜索中…');
    try {
      const index = await loadIndex();
      if (current !== generation) return;
      const terms = query.split(/\s+/);
      const matches = index.map(page => {
        const title = page.title.toLocaleLowerCase();
        const text = page.text.toLocaleLowerCase();
        return { ...page, score: terms.every(term => title.includes(term) || text.includes(term))
          ? terms.reduce((score, term) => score + (title.includes(term) ? 10 : 1), 0) : 0 };
      }).filter(page => page.score > 0).sort((a, b) => b.score - a.score).slice(0, 20);
      status.textContent = matches.length ? t(`Found ${matches.length} results`, `找到 ${matches.length} 条结果`) : t('No matching documents found', '没有找到匹配的文档');
      for (const page of matches) {
        const li = document.createElement('li'); const a = document.createElement('a');
        const title = document.createElement('strong'); const snippet = document.createElement('p');
        a.href = page.url; title.textContent = page.title;
        const at = Math.max(0, page.text.toLocaleLowerCase().indexOf(terms[0]) - 35);
        snippet.textContent = (at > 0 ? '…' : '') + page.text.slice(at, at + 160) + (page.text.length > at + 160 ? '…' : '');
        a.append(title, snippet); li.append(a); results.append(li);
      }
    } catch { if (current === generation) status.textContent = t('Search failed; type again to retry', '搜索加载失败，请重新输入以重试'); }
  });
  dialog.addEventListener('keydown', event => {
    if (event.key === 'Escape') { event.preventDefault(); dialog.close(); return; }
    const links = [...results.querySelectorAll('a')];
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      if (!links.length) return;
      event.preventDefault();
      const index = links.indexOf(document.activeElement);
      const next = event.key === 'ArrowDown' ? index + 1 : index - 1;
      if (next < 0) input.focus(); else links[Math.min(next, links.length - 1)].focus();
    } else if (event.key === 'Enter' && document.activeElement === input && links[0]) {
      event.preventDefault(); links[0].click();
    }
  });
})();
