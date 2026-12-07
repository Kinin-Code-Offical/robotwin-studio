/* RobotWin Studio site: menu drawer, theme, search, copy buttons and the download links of the latest release. */
(function () {
  'use strict';
  var RW = window.RW || { t: {} };
  var t = RW.t || {};

  // ---------- menu drawer (narrow screens) ----------
  var menu = document.querySelector('[data-menu]');
  var drawer = document.querySelector('[data-side]');
  var scrim = document.querySelector('[data-scrim]');
  function setMenu(open) {
    document.body.classList.toggle('menu-open', open);
    if (menu) menu.setAttribute('aria-expanded', open ? 'true' : 'false');
    if (scrim) scrim.hidden = !open;
    if (open && drawer) {
      var cur = drawer.querySelector('[aria-current]') || drawer.querySelector('a');
      if (cur) cur.focus({ preventScroll: false });
    }
  }
  if (menu && drawer) {
    menu.addEventListener('click', function () { setMenu(!document.body.classList.contains('menu-open')); });
    if (scrim) scrim.addEventListener('click', function () { setMenu(false); });
    drawer.addEventListener('click', function (e) { if (e.target.closest('a')) setMenu(false); });
    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape' && document.body.classList.contains('menu-open')) { setMenu(false); menu.focus(); }
    });
    window.matchMedia('(min-width: 961px)').addEventListener('change', function (m) { if (m.matches) setMenu(false); });
  }

  // ---------- theme: the app's graphite (dark) or white (light), remembered ----------
  var themeBtn = document.querySelector('[data-theme-toggle]');
  if (themeBtn) themeBtn.addEventListener('click', function () {
    var next = document.documentElement.getAttribute('data-theme') === 'light' ? 'dark' : 'light';
    document.documentElement.setAttribute('data-theme', next);
    try { localStorage.setItem('rw-theme', next); } catch (e) { /* private mode: this page only */ }
  });

  // ---------- copy buttons on code blocks ----------
  document.querySelectorAll('.prose pre').forEach(function (pre) {
    var b = document.createElement('button');
    b.type = 'button';
    b.className = 'copy';
    b.textContent = t.copy || 'Copy';
    b.addEventListener('click', function () {
      var code = pre.querySelector('code') || pre;
      navigator.clipboard.writeText(code.innerText).then(function () {
        b.textContent = t.copied || 'Copied';
        setTimeout(function () { b.textContent = t.copy || 'Copy'; }, 1500);
      });
    });
    pre.appendChild(b);
  });

  // ---------- search ----------
  var input = document.querySelector('[data-search]');
  var list = document.querySelector('[data-results]');
  var index = null, loading = null;

  function load() {
    if (index || loading) return loading;
    loading = fetch(RW.searchUrl).then(function (r) { return r.json(); }).then(function (items) {
      // Only the pages of the language being read: Turkish results on Turkish pages, English on English ones.
      index = items.filter(function (it) { return !it.lang || it.lang === (RW.lang || 'tr'); }).map(function (it) {
        var div = document.createElement('div');
        div.innerHTML = it.html;
        return { title: it.title, url: it.url, text: div.textContent.replace(/\s+/g, ' ') };
      });
      return index;
    });
    return loading;
  }

  function norm(s) { return s.toLocaleLowerCase(RW.lang === 'tr' ? 'tr' : 'en'); }

  function show(q) {
    q = q.trim();
    if (q.length < 2) { list.hidden = true; return; }
    load().then(function () {
      var words = norm(q).split(/\s+/);
      var hits = [];
      index.forEach(function (it) {
        var title = norm(it.title), text = norm(it.text), score = 0, first = -1;
        for (var i = 0; i < words.length; i++) {
          var w = words[i], at = text.indexOf(w);
          if (title.indexOf(w) >= 0) score += 10;
          if (at >= 0) { score += 1; if (first < 0) first = at; }
          else if (title.indexOf(w) < 0) return;
        }
        var snip = first >= 0 ? it.text.substr(Math.max(0, first - 40), 120) : '';
        hits.push({ it: it, score: score, snip: snip });
      });
      hits.sort(function (a, b) { return b.score - a.score; });
      list.innerHTML = '';
      if (!hits.length) {
        var li = document.createElement('li');
        li.className = 'empty';
        li.textContent = t.search_empty || 'No results.';
        list.appendChild(li);
      }
      hits.slice(0, 12).forEach(function (h) {
        var li = document.createElement('li'), a = document.createElement('a'), s = document.createElement('small');
        a.href = h.it.url;
        a.textContent = h.it.title;
        s.textContent = h.snip ? '… ' + h.snip + ' …' : '';
        a.appendChild(s);
        li.appendChild(a);
        list.appendChild(li);
      });
      list.hidden = false;
    }).catch(function () {
      list.innerHTML = '<li class="empty"></li>';
      list.firstChild.textContent = t.search_error || 'Search unavailable.';
      list.hidden = false;
    });
  }

  if (input && list) {
    input.addEventListener('input', function () { show(input.value); });
    input.addEventListener('focus', function () { load(); if (input.value) show(input.value); });
    input.addEventListener('keydown', function (e) {
      if (e.key === 'Escape') { input.value = ''; list.hidden = true; input.blur(); }
      if (e.key === 'Enter') { var a = list.querySelector('a'); if (a) location.href = a.href; }
    });
    document.addEventListener('click', function (e) { if (!e.target.closest('.search') && !e.target.closest('[data-search-open]')) list.hidden = true; });
    document.addEventListener('keydown', function (e) {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); openSearch(); }
    });
    // narrow screens: the search icon opens the field over the header
    var opener = document.querySelector('[data-search-open]'), closer = document.querySelector('[data-search-close]');
    function openSearch() { document.body.classList.add('searching'); input.focus(); }
    function closeSearch() { document.body.classList.remove('searching'); list.hidden = true; input.value = ''; }
    if (opener) opener.addEventListener('click', openSearch);
    if (closer) closer.addEventListener('click', closeSearch);
    input.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeSearch(); });
  }

  // ---------- maths and diagrams ----------
  // Formulas are written so GitHub renders them too: ```math blocks and $`…`$ inline. Here they become
  // MathJax input; ```mermaid blocks become Mermaid diagrams. Both libraries load only where they are used.
  function loadScript(src) {
    return new Promise(function (resolve, reject) {
      var s = document.createElement('script');
      s.src = src;
      s.async = true;
      s.onload = resolve;
      s.onerror = reject;
      document.head.appendChild(s);
    });
  }

  // A fenced block comes out as <pre><code class="language-x"> or, through Rouge, as
  // <div class="language-x highlighter-rouge">…<pre><code>; take the outermost wrapper and its text.
  function fenced(lang) {
    var found = [];
    document.querySelectorAll('.prose .language-' + lang).forEach(function (el) {
      var outer = el.closest('.highlighter-rouge') || el.closest('pre') || el;
      if (found.some(function (f) { return f.outer === outer; })) return;
      var code = outer.querySelector('code') || el;
      found.push({ outer: outer, text: code.textContent });
    });
    return found;
  }

  var mathBlocks = fenced('math');
  var inlineMath = [];
  document.querySelectorAll('.prose code').forEach(function (code) {
    if (code.closest('pre')) return;
    var prev = code.previousSibling, next = code.nextSibling;
    if (prev && next && prev.nodeType === 3 && next.nodeType === 3 && /\$$/.test(prev.nodeValue) && /^\$/.test(next.nodeValue)) inlineMath.push(code);
  });
  if (mathBlocks.length || inlineMath.length) {
    mathBlocks.forEach(function (b) {
      var div = document.createElement('div');
      div.className = 'math-block';
      div.textContent = '\\[' + b.text + '\\]';
      b.outer.replaceWith(div);
    });
    inlineMath.forEach(function (code) {
      code.previousSibling.nodeValue = code.previousSibling.nodeValue.replace(/\$$/, '');
      code.nextSibling.nodeValue = code.nextSibling.nodeValue.replace(/^\$/, '');
      var span = document.createElement('span');
      span.className = 'math-inline';
      span.textContent = '\\(' + code.textContent + '\\)';
      code.replaceWith(span);
    });
    window.MathJax = { tex: { inlineMath: [['\\(', '\\)']], displayMath: [['\\[', '\\]']] }, options: { skipHtmlTags: ['script', 'noscript', 'style', 'textarea', 'pre', 'code'] }, svg: { fontCache: 'global' } };
    loadScript('https://cdn.jsdelivr.net/npm/mathjax@3.2.2/es5/tex-svg.js').catch(function () { /* formulas stay as TeX text */ });
  }

  var diagrams = fenced('mermaid');
  if (diagrams.length) {
    diagrams.forEach(function (b) {
      var div = document.createElement('div');
      div.className = 'mermaid';
      div.textContent = b.text;
      b.outer.replaceWith(div);
    });
    var dark = document.documentElement.getAttribute('data-theme') !== 'light';
    loadScript('https://cdn.jsdelivr.net/npm/mermaid@10.9.1/dist/mermaid.min.js').then(function () {
      window.mermaid.initialize({ startOnLoad: false, theme: dark ? 'dark' : 'default', securityLevel: 'strict', fontFamily: 'inherit' });
      window.mermaid.run({ querySelector: '.prose .mermaid' });
    }).catch(function () { /* the diagram source stays readable */ });
  }

  // ---------- downloads: the latest release's two installers ----------
  var box = document.querySelector('[data-downloads]');
  if (box && RW.api) {
    fetch(RW.api + '/releases?per_page=10').then(function (r) {
      if (!r.ok) throw new Error(r.status);
      return r.json();
    }).then(function (rels) {
      var rel = rels.filter(function (r) { return !r.draft && !r.prerelease; })[0];
      if (!rel) return;
      var exes = rel.assets.filter(function (a) { return /^RobotWinStudio-Setup-.+\.exe$/i.test(a.name); });
      // From 1.1 the full package has the plain name and the small one ends in -lite;
      // older releases called the full one -tam and the small one plain.
      var lite = exes.filter(function (a) { return /-lite\.exe$/i.test(a.name); })[0];
      var full, small;
      if (lite) { small = lite; full = exes.filter(function (a) { return a !== lite; })[0]; }
      else { full = exes.filter(function (a) { return /-tam\.exe$/i.test(a.name); })[0]; small = exes.filter(function (a) { return !/-tam\.exe$/i.test(a.name); })[0]; }
      function mb(n) { return n ? ' · ' + (n / 1048576).toFixed(n < 10485760 ? 1 : 0) + ' MB' : ''; }
      var fb = box.querySelector('[data-pkg="full"]'), lb = box.querySelector('[data-pkg="lite"]');
      if (full && fb) { fb.href = full.browser_download_url; fb.querySelector('.btn-note').textContent += mb(full.size); }
      if (small && lb) { lb.href = small.browser_download_url; lb.querySelector('.btn-note').textContent += mb(small.size); }
      if (!small && lb) lb.style.display = 'none';
      var meta = document.querySelector('[data-release]');
      if (meta) {
        var a = document.createElement('a');
        a.href = rel.html_url;
        a.textContent = rel.tag_name;
        meta.appendChild(a);
      }
    }).catch(function () { /* the buttons already point at the releases page */ });
  }
})();
