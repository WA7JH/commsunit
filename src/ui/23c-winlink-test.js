// 3.73.0: Test Winlink, in the Winlink settings: each step in order, with what to do about one that fails. It never transmits: a
// radio has a button of its own, which goes to the Winlink page to connect.
const WLTEST = {
  STEPS:[['call', 'Callsign'], ['pat', 'Pat, the Winlink client'], ['password', 'Password'], ['server', 'Winlink\'s server'], ['login', 'Login']], running:false,
  line(k, n, st, say, more){ return `<div class="ts ${st}" data-ts="${esc(k)}"><i aria-hidden="true">${{ok:'✓', bad:'✕', wait:'…', skip:'–'}[st]}</i><b>${esc(n)}</b><span>${esc(say)}${more || ''}</span></div>`; },
  async run(){
    if (this.running) return; if (!await ASK.yes('Test Winlink now?\n\nIt logs in to Winlink over the internet, the way a real session does. Your Outbox stays where it is, and new mail stays at Winlink. Nothing is transmitted by radio.', 'Test Winlink')) return;
    this.running = true; const b = $('#wsTest'), out = $('#wsTestOut'); b.disabled = true; out.innerHTML = ''; let bad = false; const live = () => { const c = $('#wsTestOut'), d = $('#wsTest'); if (c && c !== out) c.replaceWith(out); if (d) d.disabled = this.running; };   // the settings can be drawn again meanwhile
    try {
      for (const [k, n] of this.STEPS) {
        live(); if (bad && k === 'login') { out.insertAdjacentHTML('beforeend', this.line(k, n, 'skip', 'Not tried: fix the step above first.')); continue; }
        out.insertAdjacentHTML('beforeend', this.line(k, n, 'wait', k === 'login' ? 'Logging in, up to two and a half minutes…' : 'Checking…')); let r; try { r = await WLM.call('test', {step:k}); } catch(e){ r = {ok:false, say:e.message}; }
        const el = out.querySelector(`[data-ts="${k}"]`); if (!el) return; el.outerHTML = this.line(k, n, r.ok ? 'ok' : 'bad', r.say); if (!r.ok) bad = true; live();
      }
      const s = await WLM.status() || {}, ps = (s.paths || []).filter(p => p.kind !== 'telnet' && p.kind !== 'po');
      out.insertAdjacentHTML('beforeend', ps.length ? ps.map(p => this.line('p-' + p.id, p.name, p.ready === false ? 'bad' : 'ok', p.ready === false ? (p.why || 'Not ready') + '. See Configuration > Radios and feeds.' : 'Set up and ready. ', p.ready === false ? '' : `<button class="btn sm ghost" type="button" data-wltradio="${esc(p.id)}">Test by radio…</button>`)).join('') : this.line('p-none', 'Radios', 'skip', 'No radio is set up for Winlink. That\'s fine if you only use the internet.'));
      out.insertAdjacentHTML('beforeend', `<div class="small" style="margin-top:4px">${bad ? 'Fix what\'s marked, then test again.' : 'Winlink is ready to use.'}</div>`);
    } finally { this.running = false; live(); }
  },
  async radio(id){
    const p = ((WLM.st || {}).paths || []).find(x => x.id === id); if (!p) return;
    if (!await ASK.yes('Test ' + p.name + '?\n\nThis is a real session by radio: it transmits, calls a gateway, sends what\'s in your Outbox and gets your mail. You choose the gateway and click Connect on the Winlink page.', 'Go to the Winlink page')) return;
    go('winlink'); const v = $('#wlVia'); if (v) { v.value = id; v.dispatchEvent(new Event('change', {bubbles:true})); }
  }
};
document.addEventListener('click', e => { if (e.target.id === 'wsTest') WLTEST.run(); const r = e.target.closest && e.target.closest('[data-wltradio]'); if (r) WLTEST.radio(r.dataset.wltradio); });
