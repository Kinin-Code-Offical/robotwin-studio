/* Roadmap page (/yol-haritasi/, /en/roadmap/): reads the list live from GitHub and draws it.
   Source: docs/_data/yol_haritasi.yml (the list) and docs/_data/roadmap_en.yml (English names) on main, through
   raw.githubusercontent.com (open to browsers, cached for five minutes), so a change to the list shows here without a
   new site build. When GitHub cannot be reached, the site's own copy from its last build (assets/data/roadmap.json)
   is drawn instead and the footer says so. Filters, folded phases and links to an item (#madde-…) work on either. */
(function () {
  'use strict';
  var root = document.querySelector('.rm');
  if (!root) return;
  var T = (window.RW && window.RW.t) || {};
  var lang = root.getAttribute('data-lang') === 'en' ? 'en' : 'tr';
  var base = root.getAttribute('data-base') || '/';
  var list = root.querySelector('[data-list]');
  var phasesBox = root.querySelector('[data-phases]');
  var STATES = ['yapilacak', 'suruyor', 'kismen', 'bitti'];
  var state = { durum: '', oncelik: '', alan: '', q: '' };
  var items = [], texts = [], phaseEls = [], groupEls = [];
  var drawnFrom = '';

  // ---------- small helpers ----------
  function esc(s) {
    return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
  }
  function pad(n) { return (n < 10 ? '0' : '') + n; }
  function day(d) {
    if (!d) return '';
    if (d instanceof Date) return pad(d.getUTCDate()) + '.' + pad(d.getUTCMonth() + 1) + '.' + d.getUTCFullYear();
    var m = String(d).match(/^(\d{4})-(\d{2})-(\d{2})/);
    return m ? m[3] + '.' + m[2] + '.' + m[1] : String(d);
  }
  function iso(d) { return d instanceof Date ? d.toISOString().slice(0, 10) : String(d || '').slice(0, 10); }
  function stateOf(m) { return STATES.indexOf(m.durum) >= 0 ? m.durum : 'yapilacak'; }
  function pageUrl(path) {
    if (/^[a-z]+:\/\//i.test(path)) return path;
    if (path.charAt(0) === '/') return base.replace(/\/$/, '') + path;
    return base + path.replace(/(^|\/)README\.md$/, '$1').replace(/\.md$/, '.html');
  }
  function bar(d, k, n) {
    var h = '<span class="rm-bar" aria-hidden="true">';
    if (d > 0) h += '<span class="b-done" style="width:' + (100 * d / n).toFixed(1) + '%"></span>';
    if (k > 0) h += '<span class="b-part" style="width:' + (100 * k / n).toFixed(1) + '%"></span>';
    return h + '<span class="b-todo"></span></span>';
  }
  function counts(ms) {
    var c = { n: ms.length, bitti: 0, kismen: 0, yapilacak: 0 };
    ms.forEach(function (m) {
      var s = stateOf(m);
      if (s === 'bitti') c.bitti++; else if (s === 'yapilacak') c.yapilacak++; else c.kismen++;
    });
    return c;
  }

  // ---------- drawing ----------
  function draw(data, from) {
    var Y = data.tr || {}, E = data.en || {};
    var phases = Y.asamalar || [];
    var en = lang === 'en';
    var EP = E.phases || {}, EA = E.areas || {}, EI = E.items || {};
    function areaName(a) { return en ? (EA[a] || a) : a; }

    // keep what the reader had open across a redraw
    var openPhases = {}, openItems = {};
    root.querySelectorAll('[data-phase]').forEach(function (p) { if (p.open) openPhases[p.id] = true; });
    root.querySelectorAll('.rm-item > details[open]').forEach(function (d) { openItems[d.parentNode.id] = true; });
    var first = !drawnFrom;

    var all = [];
    phases.forEach(function (a) { (a.maddeler || []).forEach(function (m) { all.push(m); }); });
    var c = counts(all);
    var current = null;
    phases.forEach(function (a) { var pc = counts(a.maddeler || []); if (!current && pc.bitti < pc.n) current = a; });

    // the whole list at a glance
    var total = root.querySelector('[data-total]');
    total.removeAttribute('aria-busy');
    total.innerHTML = '<p class="rm-total-num"><b>' + c.bitti + '</b> / ' + c.n + ' <span>' + esc(T.rm_done_of) + '</span></p>' +
      bar(c.bitti, c.kismen, c.n).replace('class="rm-bar"', 'class="rm-bar rm-bar-big"') +
      '<p class="rm-legend"><span><i class="k-done"></i>' + esc(T.rm_done) + ' ' + c.bitti + '</span><span><i class="k-part"></i>' +
      esc(T.rm_part) + ' ' + c.kismen + '</span><span><i class="k-todo"></i>' + esc(T.rm_todo) + ' ' + c.yapilacak + '</span></p>';
    root.querySelectorAll('[data-n]').forEach(function (s) {
      var k = s.getAttribute('data-n');
      s.textContent = k === 'all' ? c.n : c[k];
    });

    // the phases
    var ov = '';
    phases.forEach(function (a) {
      var pc = counts(a.maddeler || []);
      var name = en && EP[a.id] && EP[a.id].name ? EP[a.id].name : a.ad;
      var ver = en && a.id === 'sonra' ? T.rm_later_ver : a.surum;
      // its items done, a stage is done only when its criterion is met too (olcut_acik says what of it is not)
      var unmet = !!a.olcut_acik && pc.bitti === pc.n, done = pc.bitti === pc.n && !unmet, now = current && a.id === current.id;
      ov += '<li class="' + (done ? 'is-done' : unmet ? 'is-unmet' : now ? 'is-current' : '') + '"><a href="#' + esc(a.id) + '" data-open="' + esc(a.id) + '">' +
        '<span class="ph-ver">' + esc(ver) + '</span><span class="ph-name">' + esc(name) + '</span>' +
        '<span class="ph-state">' + esc(done ? T.rm_done : unmet ? T.rm_unmet : now ? T.rm_now : a.id === 'sonra' ? T.rm_later : T.rm_planned) + '</span>' +
        bar(pc.bitti, pc.kismen, pc.n) + '<span class="ph-count">' + pc.bitti + '/' + pc.n + '</span></a></li>';
    });
    phasesBox.innerHTML = ov;

    // the areas in the filter
    var areas = [];
    all.forEach(function (m) { if (m.alan && areas.indexOf(m.alan) < 0) areas.push(m.alan); });
    areas.sort(function (x, y) { return x.localeCompare(y, 'tr'); });
    var sel = root.querySelector('select[data-filter="alan"]');
    var keep = sel.value;
    sel.innerHTML = '<option value="">' + esc(T.rm_area_all) + '</option>' + areas.map(function (x) {
      return '<option value="' + esc(x) + '">' + esc(areaName(x)) + '</option>';
    }).join('');
    sel.value = keep;

    // the phase sections
    var review = root.getAttribute('data-review'), old = root.getAttribute('data-old');
    var github = root.getAttribute('data-github'), trpage = root.getAttribute('data-trpage');
    function item(m) {
      var s = stateOf(m), tx = en ? EI[m.id] : null;
      var title = m.baslik, detail = m.ayrinti;
      if (en) {
        if (typeof tx === 'string') title = tx;
        else if (tx && tx.title) title = tx.title;
        detail = tx && tx.detail ? tx.detail : null;
      }
      var prio = s !== 'bitti' && m.oncelik ? String(m.oncelik) : '';
      var tags = '';
      if (prio) tags += '<span class="rm-prio rm-' + esc(prio.toLowerCase()) + '">' + esc(prio) + '</span>';
      if (s === 'kismen') tags += '<span class="rm-st">' + esc(T.rm_part) + '</span>';
      if (s === 'suruyor') tags += '<span class="rm-st">' + esc(T.rm_running) + '</span>';
      var meta = '<span class="rm-state">' + esc(s === 'bitti' ? T.rm_done + (m.tarih ? ', ' + day(m.tarih) : '') :
        s === 'suruyor' ? T.rm_running : s === 'kismen' ? T.rm_part : T.rm_todo) + '</span><span>' + esc(areaName(m.alan)) + '</span>';
      if (m.kim && s !== 'bitti') meta += '<span>' + esc(m.kim) + '</span>';
      if (en) meta += '<a href="' + esc(trpage) + '#madde-' + esc(m.id) + '" hreflang="tr">' + esc(T.rm_tr_details) + '</a>';
      if (m.kaynak) {
        // a review id (H1, K35, U8, L2, D1) or a section (15.1; a bare "16" is its heading, "16.") links into the review;
        // any other source (another session's finding) is said, not linked
        var key = String(m.kaynak).split(',')[0].trim();
        if (/^\d+$/.test(key)) key += '.';
        if (/^([A-Z]\d+|\d+(\.\d+)*\.?)$/.test(key))
          meta += '<a href="' + esc(review) + '#:~:text=' + encodeURIComponent(key) + '">' + esc(T.rm_review) + ' ' + esc(m.kaynak) + '</a>';
        else meta += '<span>' + esc(m.kaynak) + '</span>';
      }
      if (m.eski) meta += '<a href="' + esc(old) + '#:~:text=' + encodeURIComponent(m.eski).replace(/-/g, '%2D') + '">' + esc(T.rm_old) + '</a>';
      if (m.baglanti) {
        var b = String(m.baglanti);
        var label = b.indexOf('/arayuz/') >= 0 ? T.rm_ui : b.indexOf('tasarim/') >= 0 ? T.rm_design : T.rm_link;
        meta += '<a href="' + esc(pageUrl(b)) + '">' + esc(label) + '</a>';
      }
      if (m.dis) meta += '<span>' + esc(T.rm_ext) + ' ' + esc(m.dis) + '</span>';
      if (m.commit) meta += '<a href="' + esc(github) + '/commit/' + esc(m.commit) + '">Commit ' + esc(String(m.commit).slice(0, 7)) + '</a>';
      var proof = '';
      if (m.kanit) proof = '<p class="rm-kanit"><span>' + esc(T.rm_evidence) + '</span>' + String(m.kanit).split(',').map(function (k) {
        return '<code>' + esc(k.trim()) + '</code>';
      }).join('') + '</p>';
      var id = 'madde-' + m.id;
      return '<li class="rm-item is-' + s + '" id="' + esc(id) + '" data-durum="' + s + '" data-oncelik="' + esc(prio) + '" data-alan="' + esc(m.alan) + '">' +
        '<details' + (openItems[id] ? ' open' : '') + '><summary><span class="rm-mark" aria-hidden="true"></span><span class="rm-title">' + esc(title) + '</span>' +
        '<span class="rm-tags">' + tags + '</span></summary><div class="rm-body">' +
        (detail ? '<p class="rm-detail">' + esc(detail) + '</p>' : '') + '<p class="rm-meta">' + meta + '</p>' + proof + '</div></details></li>';
    }

    var html = '';
    phases.forEach(function (a) {
      var ms = a.maddeler || [], pc = counts(ms);
      var ph = en ? EP[a.id] || {} : {};
      var name = ph.name || a.ad, goal = en ? ph.goal || a.hedef : a.hedef, exit = en ? ph.exit || a.bitti_olcutu : a.bitti_olcutu;
      var ver = en && a.id === 'sonra' ? T.rm_later_ver : a.surum;
      var now = current && a.id === current.id;
      var open = first ? now : openPhases[a.id];
      // the areas, largest first; in each, what is left before what is done
      var groups = [];
      ms.forEach(function (m) {
        var g = groups.filter(function (x) { return x.name === m.alan; })[0];
        if (!g) groups.push(g = { name: m.alan, items: [] });
        g.items.push(m);
      });
      groups.sort(function (x, y) { return y.items.length - x.items.length; });
      var body = '';
      if (goal) body += '<p class="rm-goal">' + esc(goal) + '</p>';
      if (exit) body += '<p class="rm-exit"><b>' + esc(T.rm_exit) + '</b> ' + esc(exit) + '</p>';
      if (a.olcut_acik) body += '<p class="rm-exit rm-unmet"><b>' + esc(T.rm_unmet) + '</b> ' + esc(en && ph.exit_open ? ph.exit_open : a.olcut_acik) + '</p>';
      groups.forEach(function (g) {
        var sorted = [];
        STATES.forEach(function (s) { g.items.forEach(function (m) { if (stateOf(m) === s) sorted.push(m); }); });
        body += '<section class="rm-group" data-group><h3>' + esc(areaName(g.name)) + ' <span>' + g.items.length + '</span></h3><ul class="rm-items">' +
          sorted.map(item).join('') + '</ul></section>';
      });
      html += '<details class="rm-phase' + (pc.bitti === pc.n && !a.olcut_acik ? ' is-done' : '') + (now ? ' is-current' : '') + '" id="' + esc(a.id) + '" data-phase' + (open ? ' open' : '') + '>' +
        '<summary class="rm-phase-head"><span class="ph-ver">' + esc(ver) + '</span><h2>' + esc(name) + '</h2>' +
        '<span class="ph-count">' + pc.bitti + '/' + pc.n + ' ' + esc(String(T.rm_done || '').toLocaleLowerCase(lang)) +
        (pc.kismen ? ' · ' + pc.kismen + ' ' + esc(String(T.rm_part || '').toLocaleLowerCase(lang)) : '') + '</span>' +
        bar(pc.bitti, pc.kismen, pc.n) + '</summary><div class="rm-phase-body">' + body + '</div></details>';
    });
    list.innerHTML = html;

    items = Array.prototype.slice.call(root.querySelectorAll('.rm-item'));
    texts = items.map(function (it) { return it.textContent.toLocaleLowerCase(lang); });
    phaseEls = Array.prototype.slice.call(root.querySelectorAll('[data-phase]'));
    groupEls = Array.prototype.slice.call(root.querySelectorAll('[data-group]'));

    var upd = root.querySelector('[data-updated]');
    // the list's own date is written by hand and gets forgotten: the newest item's counts too
    var newest = iso(Y.guncelleme);
    phases.forEach(function (a) { (a.maddeler || []).forEach(function (m) { var t = iso(m.tarih); if (t > newest) newest = t; }); });
    if (upd) upd.textContent = (T.rm_updated || '') + ' ' + day(newest);
    var live = root.querySelector('[data-live]');
    if (live) { live.hidden = false; live.textContent = '· ' + (from === 'live' ? T.rm_live : T.rm_copy); live.className = 'rm-live' + (from === 'live' ? ' is-live' : ''); }
    drawnFrom = from;
    apply();
    if (first) reveal();
  }

  // ---------- filters ----------
  function active() { return !!(state.durum || state.oncelik || state.alan || state.q.trim()); }
  function apply() {
    var q = state.q.trim().toLocaleLowerCase(lang);
    var shown = 0;
    items.forEach(function (it, i) {
      var d = it.getAttribute('data-durum');
      var ok = (!state.durum || d === state.durum || (state.durum === 'kismen' && d === 'suruyor')) &&
        (!state.oncelik || it.getAttribute('data-oncelik') === state.oncelik) &&
        (!state.alan || it.getAttribute('data-alan') === state.alan) &&
        (!q || texts[i].indexOf(q) >= 0);
      it.hidden = !ok;
      if (ok) shown++;
    });
    var on = active();
    groupEls.forEach(function (g) { g.hidden = !g.querySelector('.rm-item:not([hidden])'); });
    phaseEls.forEach(function (s) {
      var any = !!s.querySelector('.rm-item:not([hidden])');
      s.hidden = on && !any;
      // a filter opens the phases it finds items in; clearing it folds back the ones it opened
      if (on && any && !s.open) { s.open = true; s.setAttribute('data-auto', ''); }
      if (!on && s.hasAttribute('data-auto')) { s.open = false; s.removeAttribute('data-auto'); }
    });
    var result = root.querySelector('.rm-result'), count = root.querySelector('[data-count]'), none = root.querySelector('.rm-none');
    if (result) result.hidden = !on;
    if (count) count.textContent = shown + ' ' + (T.rm_items || '');
    if (none) none.hidden = !on || shown > 0;
  }

  var seg = root.querySelector('.rm-seg');
  var fields = Array.prototype.slice.call(root.querySelectorAll('select[data-filter], input[data-filter]'));
  function press(b) {
    seg.querySelectorAll('button').forEach(function (x) { x.setAttribute('aria-pressed', x === b ? 'true' : 'false'); });
  }
  if (seg) seg.addEventListener('click', function (e) {
    var b = e.target.closest('button');
    if (!b) return;
    state.durum = b.getAttribute('data-v');
    press(b);
    apply();
  });
  var timer = 0;
  fields.forEach(function (f) {
    f.addEventListener('input', function () {
      state[f.getAttribute('data-filter')] = f.value;
      clearTimeout(timer);
      timer = setTimeout(apply, f.tagName === 'INPUT' ? 120 : 0);
    });
  });
  var clear = root.querySelector('[data-clear]');
  if (clear) clear.addEventListener('click', function () {
    state = { durum: '', oncelik: '', alan: '', q: '' };
    fields.forEach(function (f) { f.value = ''; });
    if (seg) press(seg.querySelector('button'));
    apply();
  });

  // ---------- links into the list ----------
  function reveal() {
    var id = decodeURIComponent(location.hash.slice(1));
    if (!id) return;
    var el = document.getElementById(id);
    if (!el || !root.contains(el)) return;
    var phase = el.matches('[data-phase]') ? el : el.closest('[data-phase]');
    if (phase) phase.open = true;
    var own = el.matches('.rm-item') ? el.querySelector('details') : null;
    if (own) own.open = true;
    requestAnimationFrame(function () { el.scrollIntoView(); });
  }
  root.addEventListener('click', function (e) {
    var a = e.target.closest('[data-open]');
    if (!a) return;
    var p = document.getElementById(a.getAttribute('data-open'));
    if (p) p.open = true;
  });
  window.addEventListener('hashchange', reveal);

  // ---------- the data: live from GitHub, else the site's copy ----------
  function text(url) {
    return fetch(url, { cache: 'no-cache' }).then(function (r) {
      if (!r.ok) throw new Error(url + ' ' + r.status);
      return r.text();
    });
  }
  function live() {
    var raw = root.getAttribute('data-raw');
    if (!raw || !window.jsyaml) return Promise.reject(new Error('no reader'));
    var parts = [text(raw + 'yol_haritasi.yml')];
    if (lang === 'en') parts.push(text(raw + 'roadmap_en.yml'));
    return Promise.all(parts).then(function (t) {
      // json: a key written twice keeps its last value, as the site's build (Jekyll) reads it
      return { tr: window.jsyaml.load(t[0], { json: true }), en: t[1] ? window.jsyaml.load(t[1], { json: true }) : {} };
    });
  }
  function copy() {
    return fetch(root.getAttribute('data-copy')).then(function (r) {
      if (!r.ok) throw new Error('copy ' + r.status);
      return r.json();
    });
  }
  function fail() {
    list.innerHTML = '<p class="rm-loading">' + esc(T.rm_failed) + ' <a href="' + esc(root.getAttribute('data-github')) +
      '/blob/main/docs/_data/yol_haritasi.yml">' + esc(T.rm_source) + '</a></p>';
  }

  // Live first; if it has not come within a few seconds, the copy is drawn and the live list replaces it on arrival.
  var settled = false;
  var wait = setTimeout(function () {
    if (settled) return;
    copy().then(function (d) { if (!drawnFrom) draw(d, 'copy'); }).catch(function () { if (!drawnFrom) fail(); });
  }, 3500);
  function start() {
    live().then(function (d) {
      settled = true;
      clearTimeout(wait);
      draw(d, 'live');
    }).catch(function () {
      settled = true;
      clearTimeout(wait);
      if (!drawnFrom) copy().then(function (d) { draw(d, 'copy'); }).catch(fail);
    });
  }
  if (window.jsyaml) start();
  else window.addEventListener('load', start);
})();
