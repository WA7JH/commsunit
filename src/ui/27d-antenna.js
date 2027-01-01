// 3.93.0: antenna tuning before a call by radio. A notice at the corner of every page while it runs, and NO MATCH! CHECK ANTENNA when it can't.
const ANT = {
  d:null,
  KIND:[['', 'No tuning needed'], ['in', 'The radio\'s own tuner'], ['sock', 'An Icom tuner on the radio\'s tuner socket'], ['auto', 'Another automatic tuner'], ['hand', 'By hand'], ['none', 'No tuner: just check the SWR']],
  HINT:{'':'CommsUnit never tunes or checks the antenna of this radio.', in:'Before a call on a new frequency, CommsUnit starts the radio\'s tuner, then checks the SWR.', sock:'Like the radio\'s own tuner: the radio starts it. CommsUnit can\'t see if it\'s changed by hand.', auto:'CommsUnit sends a low-power tone for up to 15 seconds while the tuner works, and watches the SWR.', hand:'CommsUnit waits while you tune, with a low-power tone when you ask for one. Calls that start by themselves don\'t go out until the antenna has been tuned.', none:'For a resonant antenna. A short low-power tone checks the SWR before a call on a new frequency.'},
  set(t){ this.d = t || null; this.show(); },
  show(){
    const el = $('#antNote'), t = this.d; if (!el) return; el.hidden = !t; if (!t) { el.dataset.h = ''; return; }
    const n = esc(t.radio), b = (a, l, c) => `<button class="btn sm ${c}" type="button" data-ant="${a}">${l}</button>`, row = x => `<span class="row" style="display:inline-flex;gap:8px;flex-wrap:wrap;margin-top:8px">${x}</span>`;
    const swr = t.swr ? `<b class="antswr${t.high ? ' bad' : ''}">SWR ${esc(t.swr)} to 1</b>` : 'Reading the SWR…';
    const h = t.state === 'nomatch' ? `<b class="antbad">NO MATCH! CHECK ANTENNA</b><br>${n}: ${esc(t.text)} The radio is in receive.<br>${row(b('again', 'Try again', 'primary') + b('close', 'Close', 'ghost'))}`
      : t.state === 'hand' ? `<b>Tune the antenna on ${n} by hand.</b>${t.text ? `<br><span class="bad">${esc(t.text)}</span>` : ''}<br>The radio is on the frequency for this call. <b>Transmit low power</b> keys it for up to 30 seconds while you tune. The call goes out if the SWR is under 3 to 1.<br>${row(b('tx', 'Transmit low power', '') + b('done', 'It\'s tuned', 'primary') + b('stop', 'Stop', 'stop'))}`
      : t.state === 'handtx' ? `<b>${n} is transmitting at low power.</b> ${swr}<br>${row(b('quiet', 'Stop transmitting', '') + b('done', 'It\'s tuned', 'primary') + b('stop', 'Stop', 'stop'))}`
      : `<b>${esc(t.text)} on ${n}…</b> ${row(b('stop', 'Stop', 'stop'))}`;
    el.classList.toggle('warn', t.state === 'nomatch'); if (el.dataset.h !== h) { el.dataset.h = h; el.innerHTML = h; }
  },
  async act(a){
    try { this.set((await api('/api/anttune', {action:a})).tune); } catch(e){ toast(e.message, true); }
  },
  // ---- in a connection's editor
  fits(c, P){ return c.ptt === 'cat' && (c.catProto || 'icom') === 'icom' && c.iface !== 'tnc' && (c.functions || []).includes('winlink') && (!P || P.hf !== false); },
  where(r){ return (r || '').split(',').filter(Boolean).map(x => x.split('-').map(v => (+v).toFixed(3).replace(/0{1,2}$/, '')).join(' to ')).join(', '); },
  html(c){
    const k = c.tuner || '', r = (CONN.wiz || {}).ranges || {};
    return `<div class="conn-vara" id="cwAnt" style="margin-top:10px"><b>Antenna</b>
      <div class="fields roomy" style="margin-top:6px"><div class="field"><label class="l" for="cwTuner">How is the antenna tuned?</label><select id="cwTuner">${this.KIND.map(([v, l]) => `<option value="${v}"${v === k ? ' selected' : ''}>${l}</option>`).join('')}</select><span class="hint" id="cwTunerH">${this.HINT[k]}</span></div></div>
      <div id="cwTunerM"${k ? '' : ' hidden'}><p class="hint" style="margin:6px 0 0">CommsUnit tunes only when the radio isn't where it was after the last good tune. Under 3 to 1 the call goes out. Otherwise nothing is sent and you see <b>NO MATCH! CHECK ANTENNA</b>. The radio then stays on the last frequency it was used on, and goes back to how it was when you quit CommsUnit or remove this connection.</p><p class="hint" style="margin:6px 0 0">Try it into a dummy load first.</p></div>
      <div class="ctest" style="margin-top:8px"><div><b>Where it can transmit</b><span class="hint" style="display:block" id="cwRanges">${r.bad ? `<span class="bad">${esc(r.bad)}</span>` : c.txRanges ? esc(this.where(c.txRanges)) + ' MHz, says the radio. Calls outside that don\'t go out.' : 'Asks the radio, without transmitting. CommsUnit then refuses a call where the radio can\'t transmit.'}</span></div><button class="btn sm" type="button" data-cwrange>${r.on ? 'Asking…' : c.txRanges ? 'Check again' : 'Check'}</button></div></div>`;
  },
  async check(){
    const w = CONN.wiz, c = w.c; if ((w.ranges || {}).on) return; CONN.collect(); w.ranges = {on:true}; CONN.wizRender(); let bad = '';
    try { const r = await api('/api/conntest', Object.assign({test:'cat', id:w.editing ? c.id : ''}, c)); if (r.ranges) c.txRanges = r.ranges; else bad = r.ok ? 'The radio didn\'t say where it can transmit.' : r.detail; } catch(e){ bad = e.message; }
    w.ranges = {bad}; if (CONN.wiz === w) CONN.wizRender();
  }
};
$('#antNote').onclick = e => { const b = e.target.closest('[data-ant]'); if (b) ANT.act(b.dataset.ant); };
document.addEventListener('change', e => { if (e.target.id !== 'cwTuner') return; const v = e.target.value; $('#cwTunerH').textContent = ANT.HINT[v]; $('#cwTunerM').hidden = !v; });
document.addEventListener('click', e => { if (e.target.closest('[data-cwrange]')) ANT.check(); });
api('/api/anttune').then(r => ANT.set(r.tune)).catch(QUIET);
