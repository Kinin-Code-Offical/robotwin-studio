/* Roadmap page: filters the items; opens a folded (finished) phase when a filter or a link points into it. No libraries. */
(function () {
  'use strict';
  var state = { durum: '', oncelik: '', alan: '', q: '' };
  var items = Array.prototype.slice.call(document.querySelectorAll('.rm-item'));
  var phases = Array.prototype.slice.call(document.querySelectorAll('[data-phase]'));
  var result = document.querySelector('.rm-result');
  var none = document.querySelector('.rm-none');

  function active() {
    return !!(state.durum || state.oncelik || state.alan || state.q);
  }

  function apply() {
    var q = state.q.trim().toLocaleLowerCase('tr-TR');
    var shown = 0;
    items.forEach(function (it) {
      var ok = (!state.durum || it.getAttribute('data-durum') === state.durum) &&
        (!state.oncelik || it.getAttribute('data-oncelik') === state.oncelik) &&
        (!state.alan || it.getAttribute('data-alan') === state.alan) &&
        (!q || it.textContent.toLocaleLowerCase('tr-TR').indexOf(q) >= 0);
      it.hidden = !ok;
      if (ok) shown++;
    });
    var on = active();
    document.querySelectorAll('[data-group]').forEach(function (g) {
      g.hidden = !g.querySelector('.rm-item:not([hidden])');
    });
    phases.forEach(function (s) {
      var any = !!s.querySelector('.rm-item:not([hidden])');
      s.hidden = on && !any;
      var fold = s.querySelector('[data-fold]');
      if (!fold) return;
      if (on && any && !fold.open) { fold.open = true; fold.setAttribute('data-auto', ''); }
      if (!on && fold.hasAttribute('data-auto')) { fold.open = false; fold.removeAttribute('data-auto'); }
    });
    if (result) {
      result.hidden = !on;
      result.textContent = shown + ' madde';
    }
    if (none) none.hidden = !on || shown > 0;
  }

  var seg = document.querySelector('.rm-seg');
  if (seg) seg.addEventListener('click', function (e) {
    var b = e.target.closest('button');
    if (!b) return;
    state.durum = b.getAttribute('data-v');
    seg.querySelectorAll('button').forEach(function (x) { x.setAttribute('aria-pressed', x === b ? 'true' : 'false'); });
    apply();
  });
  document.querySelectorAll('select[data-filter], input[data-filter]').forEach(function (f) {
    f.addEventListener('input', function () { state[f.getAttribute('data-filter')] = f.value; apply(); });
  });

  // a link to an item inside a folded phase (#madde-...) opens the phase first
  function reveal() {
    var id = decodeURIComponent(location.hash.slice(1));
    if (!id) return;
    var el = document.getElementById(id);
    if (!el) return;
    var fold = el.closest('[data-fold]');
    if (fold && !fold.open) {
      fold.open = true;
      requestAnimationFrame(function () { el.scrollIntoView(); });
    }
  }
  window.addEventListener('hashchange', reveal);
  reveal();
})();
