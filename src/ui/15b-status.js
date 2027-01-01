// 3.91.0: one status button in the top bar, in place of a chip for each thing. "All OK", the one problem's name, or how many there are.
// A click lists every part, problems first, each with its fix. Each part still says how it is in its own old chip, kept out of sight.
const STAT = {
  aprsSet(){ const t = (CF.loaded ? CF.text : window._bootConf) || ''; return !!(getDirective(t, 'ADEVICE') || getDirective(t, 'PTT') || /CAT PTT/.test(t)) || (typeof KTNC !== 'undefined' && !!KTNC.cfg && KTNC.cfg.type === 'kiss'); },
  rows(){
    const l = [], add = o => l.push(o), txt = s => ($(s).textContent || '').trim(), on = s => !$(s).hidden, press = s => () => $(s).click();
    const rx = typeof sdrRxOnly === 'function' && sdrRxOnly();
    if (on('#chipAprsPause')) add({k:'pause', bad:1, n:'APRS radio', s:txt('#chipAprsPause') + '. Winlink has the radio, or it couldn\'t be put back.', one:'APRS is paused', b:'Open Winlink', f:press('#chipAprsPause')});
    else if (TNC.running) add({k:'aprs', n:'APRS radio', s:'On' + (rx ? ', receiving only' : ''), b:'Stop', f:press('#chipTnc')});
    else if (rx || this.aprsSet()) add({k:'aprs', bad:1, n:'APRS radio', s:'Stopped. Nothing is sent or heard by radio.', one:'APRS is stopped', b:'Start APRS', f:press('#chipTnc')});
    else add({k:'aprs', n:'APRS radio', s:'None set up', b:'Set up', f:() => { go('setup'); CFM.show('radio'); }});
    const vh = !NET.online && !NET.offline && NET.viaHost;
    add(NET.offline ? {k:'net', bad:1, n:'Internet', s:'Not used: you chose to work offline.', one:'Working offline', b:'Go online', f:() => NET.toggle(true)}
      : NET.online ? {k:'net', n:'Internet', s:'Working', b:'Work offline', f:() => NET.toggle(true)}
      : vh ? {k:'net', n:'Internet', s:'Through ' + NET.viaHost, b:'Work offline', f:() => NET.toggle(true)}
      : {k:'net', bad:1, n:'Internet', s:'Not reachable. Using saved maps and data.', one:'No internet', b:'Try again', f:() => NET.load()});
    const word = {ok:'Receiving', idle:'Nothing heard yet', quiet:'Quiet: nothing heard lately', copying:'Copying'};
    ((NET.st || {}).local || []).filter(r => r.state !== 'unused' && r.key !== 'tnc').forEach(r => {
      const bad = r.state === 'down', short = r.label.replace(/:.*/, ''), air = /^Aircraft/.test(r.label), sh = /^Ship/.test(r.label);
      add({k:'l:' + r.key, bad, n:short, s:bad ? 'Not answering' + (r.detail ? ': ' + r.detail : '') : (air || sh ? word[r.state] : {ok:'Working'}[r.state] || word[r.state]) || r.state, one:air ? 'No aircraft feed' : sh ? 'No ship feed' : short + ' isn\'t answering', b:bad && r.act ? 'Try again' : '', f:() => NET.act(r.act)});
    });
    if (on('#hostChip')) { const red = $('#hostChip').classList.contains('red'); add({k:'host', bad:red, n:'Linked CommsUnits', s:txt('#hostChip .htxt'), one:'A link problem', b:'Open', f:press('#hostChip')}); }
    if (on('#soChip')) { const off = $('#soChip').classList.contains('rejoin'); add({k:'so', n:off ? 'Linked CommsUnits' : 'Leaving?', s:off ? 'You signed off from the linked network.' : 'Sign off first, so the others know.', b:txt('#soChip'), f:press('#soChip')}); }
    if (on('#ncBtn') && getComputedStyle($('#ncBtn')).display === 'none') add({k:'nc', n:'Control Station', s:'None. Everything works without one.', b:txt('#ncBtn'), f:press('#ncBtn')});
    const c = typeof GPSF !== 'undefined' && GPSF.d && GPSF.d.clock; if (c && c.off != null && Math.abs(c.off) > 10000) add({k:'clock', bad:1, n:'Clock', s:'This computer\'s clock is ' + GPSF.offText(c.off) + ', by ' + GPSF.byText(c.src) + '.', one:'The clock is wrong', b:'Fix the clock', f:async () => { if (await GPSF.set({action:'setClock'})) toast('The clock is fixed.'); }});
    if (on('#svcChip')) add({k:'svc', n:'Runs in the background', s:'Yes. Closing this window leaves the station on.'});
    return l.map((r, i) => [r, i]).sort((a, b) => (b[0].bad ? 1 : 0) - (a[0].bad ? 1 : 0) || a[1] - b[1]).map(x => x[0]);
  },
  render(){
    const b = $('#statBtn'); if (!b) return; let l; try { l = this.rows(); } catch(e){ QUIET(e); return; }
    const bad = l.filter(r => r.bad), known = !!NET.st, t = !known && !bad.length ? 'Checking' : !bad.length ? 'All OK' : bad.length === 1 ? bad[0].one : bad.length + ' problems';
    if ($('#statTxt').textContent !== t) $('#statTxt').textContent = t; b.classList.toggle('prob', bad.length > 0); b.querySelector('.stic').textContent = bad.length ? '!' : '✓';
    const tip = bad.length ? bad.map(r => r.n + ': ' + r.s).join('\n') : 'Every part of the station is working. Click for the list.'; if (b.title !== tip) b.title = tip;
    const m = $('#statMenu'); if (m.hidden) return; this.list = l;
    const u = (typeof UPD !== 'undefined' && UPD.st) || {}, h = l.map(r => `<div class="strow${r.bad ? ' bad' : ''}"><div><b>${r.bad ? '<span aria-hidden="true">⚠ </span>' : ''}${esc(r.n)}</b><span>${esc(r.s || '')}</span></div>${r.b ? `<button class="btn sm${r.bad ? ' primary' : ''}" type="button" data-stat="${esc(r.k)}">${esc(r.b)}</button>` : ''}</div>`).join('')
      + `<div class="stfoot"><span>CommsUnit ${esc(u.current || (typeof INFO !== 'undefined' && INFO && INFO.version) || '')}${u.available ? ', ' + esc(u.available) + ' is ready' : u.current ? ', up to date' : ''}</span><a href="#" data-statgo>Everything that uses the network</a></div>`;
    if (m.dataset.h !== h) { const f = m.contains(document.activeElement) ? document.activeElement.dataset.stat : null; m.dataset.h = h; m.innerHTML = h; if (f) { const e = m.querySelector(`[data-stat="${CSS.escape(f)}"]`); if (e) e.focus(); } }
    this.place();
  },
  place(){ const m = $('#statMenu'), r = $('#statBtn').getBoundingClientRect(), y = r.bottom + 6; m.style.top = y + 'px'; m.style.maxHeight = Math.max(160, innerHeight - y - 8) + 'px'; m.style.left = Math.max(8, Math.min(r.right - m.offsetWidth, innerWidth - m.offsetWidth - 8)) + 'px'; },
  open(on){ const m = $('#statMenu'); m.hidden = !on; $('#statBtn').setAttribute('aria-expanded', String(!!on)); if (on) { try { CLOCK.open(false); } catch(e){ QUIET(e); } m.dataset.h = ''; this.render(); NET.load().then(() => this.render()); } }
};
$('#statBtn').onclick = () => STAT.open($('#statMenu').hidden);
$('#statMenu').addEventListener('click', e => {
  const b = e.target.closest('[data-stat]'); if (b) { const r = (STAT.list || []).find(x => x.k === b.dataset.stat); if (r && r.f) { if (!/^(net|l:)/.test(r.k)) STAT.open(false); r.f(); setTimeout(() => STAT.render(), 400); } return; }
  if (e.target.closest('[data-statgo]')) { e.preventDefault(); STAT.open(false); go('net'); }
});
document.addEventListener('pointerdown', e => { if (!$('#statMenu').hidden && !e.target.closest('#statMenu,#statBtn,dialog')) STAT.open(false); }, true);
document.addEventListener('keydown', e => { if (e.key === 'Escape' && !$('#statMenu').hidden) { STAT.open(false); $('#statBtn').focus(); e.stopImmediatePropagation(); } }, true);
window.addEventListener('resize', () => { if (!$('#statMenu').hidden) STAT.place(); });
setInterval(() => STAT.render(), 1000);
