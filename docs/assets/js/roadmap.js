/* Roadmap page: filters the items, opens the phases and items a filter or a link points into. No libraries. */
(function () {
  'use strict';
  var root = document.querySelector('.rm');
  if (!root) return;
  var lang = document.documentElement.lang === 'en' ? 'en' : 'tr';
  var state = { durum: '', oncelik: '', alan: '', q: '' };
  var items = Array.prototype.slice.call(root.querySelectorAll('.rm-item'));
  var phases = Array.prototype.slice.call(root.querySelectorAll('[data-phase]'));
  var groups = Array.prototype.slice.call(root.querySelectorAll('[data-group]'));
  var result = root.querySelector('.rm-result');
  var count = root.querySelector('[data-count]');
  var none = root.querySelector('.rm-none');
  var word = root.getAttribute('data-word') || '';
  var texts = items.map(function (it) { return it.textContent.toLocaleLowerCase(lang); });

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
    groups.forEach(function (g) { g.hidden = !g.querySelector('.rm-item:not([hidden])'); });
    phases.forEach(function (s) {
      var any = !!s.querySelector('.rm-item:not([hidden])');
      s.hidden = on && !any;
      // a filter opens the phases it finds items in; clearing it folds back the ones it opened
      if (on && any && !s.open) { s.open = true; s.setAttribute('data-auto', ''); }
      if (!on && s.hasAttribute('data-auto')) { s.open = false; s.removeAttribute('data-auto'); }
    });
    if (result) {
      result.hidden = !on;
      if (count) count.textContent = shown + ' ' + word;
    }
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

  // a link to a phase or an item (#s014, #madde-...) opens what holds it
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
  root.querySelectorAll('[data-open]').forEach(function (a) {
    a.addEventListener('click', function () { var p = document.getElementById(a.getAttribute('data-open')); if (p) p.open = true; });
  });
  window.addEventListener('hashchange', reveal);
  reveal();
})();
