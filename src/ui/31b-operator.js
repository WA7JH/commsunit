/* ---- 3.77.0: who's at the keyboard, the license warning, and the message check */
const OPR = {
  st:null, kind:'radio', lic:null, own:'', auto:'',
  get op(){ return (this.st || {}).op || null; },
  POS:['Communications Unit Leader', 'Communications Technician', 'Radio Operator', 'Message Center Manager', 'Incident Commander', 'Planning Section Chief', 'Logistics Section Chief', 'Operations Section Chief', 'Shelter Manager', 'Public Information Officer', 'Safety Officer', 'Liaison Officer'],
  init(){
    $('#nightBtn').insertAdjacentHTML('beforebegin', '<span class="modesw" role="group" aria-label="What CommsUnit is being used for"><button type="button" data-mode="home">Personal use</button><button type="button" data-mode="incident">Incident</button></span><button class="chip" id="chipOp" type="button" title="Who is at the keyboard"><i></i><span>Sign in</span></button>');
    $('header.top').insertAdjacentHTML('afterend', '<div id="incBar" hidden></div>');
    $('#clockMenu').insertAdjacentHTML('beforebegin', '<div class="note warn" id="whyBar" role="status" hidden style="margin:0;border-radius:0"></div><div class="note bad" id="overBar" role="status" hidden style="margin:0;border-radius:0;font-weight:700;text-align:center;background:#7A1712;color:#fff"></div><div class="note warn" id="heldBar" role="status" hidden style="margin:0;border-radius:0"></div>');
    document.body.insertAdjacentHTML('beforeend', `<dialog id="opDlg" class="offdlg opdlg" aria-labelledby="opT"><form id="opForm" method="dialog"></form></dialog>
      <dialog id="txDlg" class="offdlg txdlg" aria-labelledby="txT" aria-describedby="txD"><div class="txstop"><svg width="50" height="45" viewBox="0 0 56 50" aria-hidden="true"><path d="M28 3 54 47H2Z" fill="none" stroke="#fff" stroke-width="5" stroke-linejoin="round"/><path d="M28 18v14" stroke="#fff" stroke-width="5" stroke-linecap="round"/><circle cx="28" cy="40" r="3" fill="#fff"/></svg><span>STOP</span></div><h2 id="txT"></h2><div id="txL"></div><div id="txD"></div><div class="row" style="gap:10px;margin-top:18px;flex-wrap:wrap"><button class="btn" type="button" data-tx="dont">Don't TX</button><button class="btn" type="button" data-tx="hold"></button><button class="btn ghost" type="button" data-tx="any">TX anyway</button></div></dialog>
      <dialog id="mcDlg" class="offdlg" aria-labelledby="mcT" style="max-width:600px;width:92vw"><h2 id="mcT" style="margin:0 0 4px">Look at this before it goes</h2><p class="hint" style="margin:0 0 12px">CommsUnit looks for common problems and can miss some. You decide.</p><div id="mcL"></div><label class="l" for="mcWhy" style="margin-top:12px">Why it should go as it is</label><input id="mcWhy" type="text" maxlength="200" data-nosave autocomplete="off" style="width:100%"><div class="row" style="justify-content:flex-end;gap:10px;margin-top:14px"><button class="btn" id="mcGo" type="button">Submit it anyway</button><button class="btn primary" id="mcBack" type="button">Go back and change it</button></div></dialog>`);
    $('#chipOp').onclick = () => this.open(); $('#opForm').onsubmit = e => { e.preventDefault(); this.signIn(); };
    $('#opForm').addEventListener('click', e => this.click(e)); $('#opForm').addEventListener('input', e => this.input(e));
    $('#heldBar').onclick = async e => { if (e.target.closest('[data-opnc]')) { await NC.act('become', true); go('winlink'); setTimeout(() => WLM.showList('review'), 1500); } else if (e.target.closest('[data-oprev]')) { go('winlink'); WLM.showList('review'); } else if (e.target.closest('[data-opno]')) { this.later = this.heldSig; this.held(); } };
    this.load().then(() => { if (this.op && this.st.hand) HANDOV.carry(); if (this.st && this.st.ask && !this.op) setTimeout(() => { if (!document.querySelector('dialog[open]') && !$('#wizard.show')) this.open(); }, 1200); }); setInterval(() => this.held(), 5000);
  },
  async load(){ try { this.st = await api('/api/operator'); } catch(e){ QUIET(e); } this.paint(); },
  onState(s){ this.st = Object.assign(this.st || {}, s); this.paint(); if ($('#opDlg').open && !HANDOV.step) this.render(); if ($('#dutyDlg').open) DUTY.render(); if (typeof WLM !== 'undefined' && WLM.on()) WLM.load(); },
  paint(){
    const o = this.op, c = $('#chipOp'); if (!c) return; c.querySelector('span').textContent = o ? o.name : 'Sign in'; c.classList.toggle('ok', !!o);
    c.title = o ? o.name + ', ' + o.pos + '. ' + (o.kind === 'support' ? 'Support' : 'Radio operator' + (o.call ? ', ' + o.call + ', ' + o.cls : ', no amateur callsign')) + '. Click to sign out or change.' : 'Nobody is signed in. Click to sign in.';
    INCM.paint(); const b = $('#overBar'), v = (this.st || {}).over; b.hidden = !v; b.textContent = v ? 'Transmitting outside your license: ' + v : ''; this.held();
  },
  // messages that wait for a class this operator has, here or at a linked station
  held(){
    const b = $('#heldBar'); if (!b) return; const o = this.op, R = ['Novice', 'Technician', 'General', 'Advanced', 'Extra'], r = o && o.kind === 'radio' ? R.indexOf(o.cls) : -1, d = (typeof LINK !== 'undefined' && LINK.d) || {}, nc = d.nc;
    const l = r < 0 || (nc && nc.me) ? [] : (d.stations || []).filter(s => s.held && s.reach != null && R.indexOf(s.held.need) <= r && !(nc && R.indexOf(((d.stations.find(x => x.id === nc.id) || {}).op || {}).cls) >= R.indexOf(s.held.need))), s = l[0];
    this.heldSig = s ? s.id + s.held.n : ''; b.hidden = !s || this.later === this.heldSig; if (b.hidden) { b.dataset.h = ''; return; }
    const h = `<b>${s.held.n} message${s.held.n === 1 ? ' needs' : 's need'} your license class.</b> ${esc((s.op && s.op.name) || 'The operator')} at ${esc(s.name)} is holding ${s.held.n === 1 ? 'it' : 'them'} for ${esc(s.held.need)} class. ${nc ? 'Ask ' + esc(nc.name) + ' for the Control Station to check and send ' + (s.held.n === 1 ? 'it' : 'them') + '.' : 'Become the Control Station, and you check and send ' + (s.held.n === 1 ? 'it' : 'them') + `. They keep working. <button class="btn sm primary" type="button" data-opnc>Become the Control Station</button>`} <button class="btn sm ghost" type="button" data-opno>Not now</button>`;
    if (b.dataset.h !== h) { b.innerHTML = h; b.dataset.h = h; }
  },
  open(){ HANDOV.step = 0; this.kind = 'radio'; this.lic = null; this.own = ''; this.auto = ''; this.render(); if (!$('#opDlg').open) $('#opDlg').showModal(); const f = $('#opCall'); if (f) f.focus(); },
  render(){
    const o0 = this.op, o = HANDOV.step ? null : o0, f = $('#opForm'), s = this.st || {}, fcc = s.fcc || {};
    if (o) {
      const can = o.kind === 'support' ? 'Write any message or form. A radio operator checks it and sends it.' : !o.call ? 'Ham connections are off. Other connections, such as SHARES, follow their own rules.' : o.cls === 'Technician' || o.cls === 'Novice' ? 'VHF and UHF, and data on part of 10 meters. For most HF, CommsUnit stops you first and offers to hold the message.' : o.cls === 'Extra' ? 'Every amateur band.' : 'Most of the amateur bands. CommsUnit stops you first outside your class.';
      f.innerHTML = `<h2 id="opT">Signed in: ${esc(o.name)}</h2><p style="margin:0 0 4px">${esc(o.pos)}. ${o.kind === 'support' ? 'Support' : 'Radio Operator (RADO)'}${o.call ? ', ' + esc(o.call) + ', ' + esc(o.cls) : ''}</p><p class="muted" style="margin:0 0 14px">${can}</p>
        <details style="margin-bottom:14px"><summary>Operators log</summary>${this.logHtml(s.log || [])}</details>
        <div class="row" style="justify-content:flex-end;gap:10px"><button class="btn" type="button" data-op="out">Sign out</button><button class="btn" type="button" data-op="duty">Who is on duty</button><button class="btn" type="button" data-op="change">Change operator</button><button class="btn primary" type="button" data-op="close">Close</button></div>`; return;
    }
    const k = this.kind, L = this.lic, v = id => ($('#' + id) || {}).value || '', keep = {c:v('opCall'), n:v('opName'), p:v('opPos')}, foc = document.activeElement && document.activeElement.id;
    f.innerHTML = `${HANDOV.trail()}<h2 id="opT">${HANDOV.step ? 'Your turn: sign in' : 'Who\'s at the keyboard?'}</h2>${HANDOV.step ? `<p style="margin:0 0 12px">The new person sits down here and uses their own name and callsign.</p>` : s.wait ? '<p style="margin:0 0 12px">The last person left a note. You see it once you\'re signed in.</p>' : ''}
      <div class="opkinds" role="group" aria-label="How you're operating"><button type="button" data-kind="radio" aria-pressed="${k === 'radio'}"><b>Radio operator (RADO)</b><span>You run the radios</span></button><button type="button" data-kind="support" aria-pressed="${k === 'support'}"><b>Support</b><span>You write, and a radio operator sends</span></button></div>
      ${k === 'radio' ? `<label class="l" for="opCall">Amateur callsign</label><input id="opCall" autocomplete="off" data-nosave placeholder="Like W7ABC" style="text-transform:uppercase;max-width:220px"><p class="hint" style="margin:4px 0 10px">No amateur license? Leave it empty. Ham connections stay off while you're signed in.</p>
        ${L && L.found && L.club ? `<div class="note warn"><b>${esc(L.call)} is a club call</b><div>Sign in with your own, so the log shows who was here.</div></div>` : L && L.found && L.cls && !L.expired ? `<div class="note tip"><b>${esc(L.cls)} class</b>${L.exp ? ', good until ' + esc(L.exp) : ''}. ${L.src === 'list' ? 'From the FCC list on this computer, dated ' + esc(L.listDate) + '.' : 'Looked up online.'}</div>` : L && L.looks ? `<div class="note warn"><b>${L.expired ? 'The license expired ' + esc(L.exp) : L.found ? 'No operator class on this license' : L.listDate ? 'Not on the FCC list from ' + esc(L.listDate) : 'It couldn\'t be looked up'}</b><div style="margin:4px 0 8px">${L.found ? '' : 'It may be new, or from another country. Check the spelling, then pick'}${L.found ? 'Pick' : ''} your license class.</div><div class="row" role="group" aria-label="License class" style="gap:6px;flex-wrap:wrap">${['Technician', 'General', 'Advanced', 'Extra'].map(c => `<button type="button" class="btn sm${this.own === c ? ' primary' : ''}" data-cls="${c}" aria-pressed="${this.own === c}">${c}</button>`).join('')}</div><div class="hint" style="margin-top:8px">On your honor. The log says you gave it, and CommsUnit checks it when the list is updated.</div></div>` : ''}` : '<p class="hint" style="margin:0 0 10px">You can write anything. A radio operator checks it and sends it.</p>'}
      <div class="grid g2" style="gap:12px;margin-top:10px"><div><label class="l" for="opName">Name</label><input id="opName" autocomplete="off" data-nosave maxlength="60"></div><div><label class="l" for="opPos">Position</label><input id="opPos" list="opPosL" autocomplete="off" data-nosave maxlength="60" placeholder="Pick one or type it"><datalist id="opPosL">${this.POS.map(p => `<option value="${p}"></option>`).join('')}</datalist></div></div>
      ${k === 'radio' ? `<p class="hint" id="opFcc" style="margin:12px 0 0">${this.fccLine(fcc)}</p>` : ''}
      <div class="row" style="justify-content:flex-end;gap:10px;margin-top:16px"><button class="btn ghost" type="button" data-op="${HANDOV.step && o0 ? 'back' : 'close'}">${HANDOV.step && o0 ? 'Back' : 'Not now'}</button><button class="btn primary" type="submit" id="opGo">Sign in</button></div>`;
    if ($('#opCall')) $('#opCall').value = keep.c; $('#opName').value = keep.n; $('#opPos').value = keep.p; const el = foc && $('#' + foc); if (el && el.closest('#opForm')) { el.focus(); if (el.setSelectionRange) el.setSelectionRange(el.value.length, el.value.length); } this.ready();
  },
  fccLine(f){ return f.state === 'downloading' ? 'Getting the FCC license list: ' + esc(f.detail || '') : f.have ? `FCC license list on this computer: ${esc(f.date)}. <a href="#" data-op="list">Get a newer one</a>` : `${f.state === 'error' ? esc(f.detail) + ' ' : 'To check callsigns without internet, get the FCC license list ahead of time. It\'s a large download. '}<a href="#" data-op="list">Get the FCC list</a>`; },
  onFcc(f){ if (this.st) this.st.fcc = f; const el = $('#opFcc'); if (el) el.innerHTML = this.fccLine(f); if (f.state === 'ready' && $('#opCall') && $('#opCall').value) this.look(); },
  ready(){ const g = $('#opGo'); if (!g) return; const c = $('#opCall') ? $('#opCall').value.trim() : '', L = this.lic, ok = !c || (L && !L.club && L.looks && L.call === c.toUpperCase().split('-')[0] && ((L.found && L.cls && !L.expired) || this.own)); g.disabled = !(ok && $('#opName').value.trim() && $('#opPos').value.trim()); },
  input(e){ if (e.target.id === 'opCall') { clearTimeout(this.t); this.own = ''; this.t = setTimeout(() => this.look(), 450); } this.ready(); },
  async look(){
    const c = ($('#opCall') || {value:''}).value.trim().toUpperCase(); if (!c) { if (this.lic) { this.lic = null; this.render(); } return; }
    let r; try { r = await api('/api/operator', {action:'lookup', call:c}); } catch(e){ return; } if (!$('#opCall') || $('#opCall').value.trim().toUpperCase() !== c) return;
    const n = $('#opName'); if (!n.value || n.value === this.auto) { n.value = r.found && !r.club ? r.name : ''; this.auto = n.value; } this.lic = r; this.render();
  },
  async click(e){
    const k = e.target.closest('[data-kind]'), c = e.target.closest('[data-cls]'), o = e.target.closest('[data-op]');
    if (k) { this.kind = k.dataset.kind; this.lic = null; this.own = ''; this.render(); if (this.kind === 'radio' && $('#opCall').value) this.look(); }
    else if (c) { this.own = c.dataset.cls; this.render(); }
    else if (o) { e.preventDefault(); const a = o.dataset.op; if (a === 'close') { HANDOV.step = 0; $('#opDlg').close(); } else if (a === 'back') HANDOV.start(); else if (a === 'change') HANDOV.start(); else if (a === 'duty') { $('#opDlg').close(); DUTY.open(); } else if (HANDOV.click(a, o)) return; else try { this.st = await api('/api/operator', {action:a}); this.paint(); if (a === 'out') this.open(); } catch(x){ toast(x.message, true); } }
  },
  async signIn(){
    try { this.st = await api('/api/operator', {action:'in', hand:!!(HANDOV.step && this.op), note:HANDOV.note, kind:this.kind, call:$('#opCall') ? $('#opCall').value : '', cls:this.own, name:$('#opName').value, pos:$('#opPos').value}); this.paint(); if (this.st.hand) HANDOV.carry(); else { HANDOV.step = 0; $('#opDlg').close(); toast('Signed in: ' + this.op.name + '.'); } if (typeof WLM !== 'undefined') WLM.status(); }
    catch(e){ toast(e.message, true); }
  },
  // ---- the license warning. Resolves to dont, hold or any.
  warn(g){
    return new Promise(res => {
      const d = $('#txDlg'), band = g.why === 'band'; $('#txT').textContent = band ? 'This isn\'t an amateur frequency' : 'Your license doesn\'t cover this frequency';
      $('#txL').textContent = g.at + (band ? '' : (g.ctl ? '. The control operator is ' : '. You are ') + (/^[AE]/.test(g.cls) ? 'an ' : 'a ') + g.cls + '. It needs ' + g.need + '.'); $('#txD').textContent = band ? 'No ham license covers it. On SHARES? Use the SHARES page.' : 'Transmit only in an emergency. This will be logged.';
      const b = k => d.querySelector(`[data-tx="${k}"]`); b('hold').textContent = band ? 'Hold' : 'Hold for higher class'; b('any').hidden = band; let done = false; const end = v => { if (done) return; done = true; d.onclose = null; if (d.open) d.close(); res(v); };
      ['dont', 'hold', 'any'].forEach(k => { b(k).onclick = () => end(k); }); d.onclose = () => end('dont'); d.showModal(); b('hold').focus();
    });
  },
  // Before a radio session: nothing to ask, or what the operator chose
  async gate(args){
    const g = await WLM.call0('gate', {path:args.path, url:args.url}); if (!g) return args; if (g.why !== 'class' && g.why !== 'band') throw new Error(g.text);
    const v = await this.warn(g); if (v === 'any') return Object.assign({}, args, {any:true});
    if (v === 'hold') { const r = await WLM.call0('hold', {need:g.need || '', at:g.at}); WLM.load(); WLM.status(); throw new Error(r.held ? `Held: ${r.held} message${r.held === 1 ? '' : 's'}. Find ${r.held === 1 ? 'it' : 'them'} under Waiting for review.` : 'Nothing was sent. The Outbox is empty.'); }
    WLM.call0('dontTx', {at:g.at, need:g.need || ''}).catch(() => {}); throw new Error('Not sent. It\'s still in the Outbox.');
  },
  // 3.78.0: one line of the operators log, with how it ended and why it was needed
  logHtml(l){
    const t = (ts, d) => esc(new Date(ts).toLocaleString([], Object.assign(d ? {month:'short', day:'numeric'} : {}, {hour:'2-digit', minute:'2-digit', hour12:false})));
    return `<div class="oplog">${l.map(e => `<div class="${e.k === 'over' ? 'over' : ''}"><span class="mono muted">${t(e.ts, true)}</span> ${e.stn ? esc(e.stn) + '. ' : ''}<b>${esc(e.who)}</b>${e.role && e.k !== 'in' && e.k !== 'out' ? ', ' + esc(e.role) : ''}: ${esc(e.what)}${e.at ? ' <span class="muted">(' + esc(e.at) + ')</span>' : ''}${e.ctl ? '. Control operator: ' + esc(e.ctl) : ''}${e.res ? '. Result, ' + t(e.res.ts) + ': ' + esc(e.res.text) : ''}
      ${e.why ? `<div class="why">${t(e.why.ts)} Reason, added by ${esc(e.why.who)}: ${esc(e.why.text)}</div>` : e.k === 'over' && e.id ? `<button class="btn sm" type="button" data-opwhy="${esc(e.id)}">Add why it was needed</button>` : ''}</div>`).join('') || 'Nothing yet.'}</div>`;
  },
  async addWhy(id){ const v = await ASK.text('Why was it needed? Leave out names and medical details.', ''); if (v === null || !v.trim()) return; try { await api('/api/operator', {action:'reason', id, text:v}); toast('Added to the log.'); } catch(e){ toast(e.message, true); } },
  onLog(e){ const s = this.st; if (!s) return; const l = s.log = s.log || [], i = e.id ? l.findIndex(x => x.id === e.id) : -1; if (i >= 0) l[i] = e; else l.unshift(e);
    const w = $('#whyBar'); if (e.k === 'over' && e.res) { w.hidden = !!e.why; w.innerHTML = e.why ? '' : `<b>You transmitted outside your license class.</b> The log can say why it was needed. <button class="btn sm primary" type="button" data-opwhy="${esc(e.id)}">Add why</button> <button class="btn sm ghost" type="button" onclick="$('#whyBar').hidden=true">Not now</button>`; } if ($('#opDlg').open && this.op && !HANDOV.step) this.render(); if ($('#dutyDlg').open) DUTY.render(); },
  // ---- the message check, before a message is submitted. Resolves to the reason, or throws when they go back to change it.
  finds(l, hits){ return l.map(f => `<div class="mcf${f.stop ? ' stop' : ''}"><b>${esc(f.t)}</b>${hits !== false && (f.hits || []).length ? ': <mark>' + f.hits.map(esc).join('</mark>, <mark>') + '</mark>' : ''}<div>${esc(f.why)}</div><div class="muted">Try: ${esc(f.fix)}</div></div>`).join(''); },
  async check(text){
    let r; try { r = await api('/api/operator', {action:'check', text}); } catch(e){ QUIET(e); return ''; } if (!(r.finds || []).length) return '';
    return new Promise((res, rej) => {
      const d = $('#mcDlg'), y = $('#mcWhy'); $('#mcL').innerHTML = this.finds(r.finds); y.value = ''; $('#mcGo').disabled = true; y.oninput = () => { $('#mcGo').disabled = !y.value.trim(); }; let done = false;
      const end = ok => { if (done) return; done = true; d.onclose = null; if (d.open) d.close(); ok ? res(y.value.trim()) : rej(new Error('Not sent. Change it, then send it again.')); };
      $('#mcGo').onclick = () => end(true); $('#mcBack').onclick = () => end(false); d.onclose = () => end(false); d.showModal(); $('#mcBack').focus();
    });
  },
  mark(text, finds){ let h = esc(text); const all = [...new Set((finds || []).flatMap(f => f.hits || []))].filter(x => x.length > 2).sort((a, b) => b.length - a.length); if (!all.length) return h; return h.replace(new RegExp(all.map(x => esc(x).replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|'), 'g'), m => '<mark>' + m + '</mark>'); }
};
// Every message this station writes goes by the check, and every radio session by the license warning.
WLM.call0 = WLM.call;
WLM.call = async function(op, args){
  if (op === 'compose') { const reason = await OPR.check((args.subject || '') + '\n' + (args.body || '')); args = Object.assign({}, args, {reason, who:OPR.op ? OPR.op.name + ', ' + OPR.op.pos : ''}); }
  if (op === 'connect' && !this.remote) args = await OPR.gate(args);
  return this.call0(op, args);
};
// The Control Station's review: what was found, who wrote it and why, and Life safety
const WLREAD0 = WLM.renderRead;
WLM.renderRead = function(){
  WLREAD0.call(this); const m = this.cur; if (!m || m.box !== 'review') return; const b = $('#wlPane .wlbody'); if (!b) return; b.innerHTML = OPR.mark(m.body || '', m.finds);
  const h = m.held && m.held.need ? `<div class="note warn wlnote">Held for ${esc(m.held.need)} class or higher${m.held.at ? ': ' + esc(m.held.at) : ''}.</div>` : '';
  b.insertAdjacentHTML('afterend', `<div class="mcbox">${m.who ? `<p style="margin:0 0 8px">Written by <b>${esc(m.who)}</b></p>` : ''}${(m.finds || []).length ? '<h3>Look at this before it goes</h3>' + OPR.finds(m.finds, false) : '<b>Nothing found. You decide.</b><div class="hint">CommsUnit looks for common problems and can miss some.</div>'}${m.reason ? `<p style="margin:10px 0 0"><b>Writer's reason:</b> ${esc(m.reason)}</p>` : ''}</div>`); if (h) b.insertAdjacentHTML('beforebegin', h);
};
const WLACTS0 = WLM.renderActs;
WLM.renderActs = function(){
  WLACTS0.call(this); const m = this.cur, el = $('#wlActs'); if (!m || !el || m.box !== 'review' || !this.st || this.st.remote) return; const a = el.querySelector('[data-wla="approve"]'), d = el.querySelector('[data-wla="decline"]'); if (!a) return;
  d.textContent = 'Send back with a note'; if (!el.querySelector('[data-wla="life"]')) d.insertAdjacentHTML('afterend', '<button class="btn sm danger" data-wla="life" title="For immediate safety of life or property. It goes right away when the internet is up, and the log says so.">Life safety: send now</button>');
  if (OPR.st && OPR.st.ctl && OPR.op && OPR.op.kind === 'support') a.textContent = 'Approve: ' + OPR.st.ctl.name;
  if (m.cant) { a.disabled = true; a.title = m.cant; const l = el.querySelector('[data-wla="life"]'); l.disabled = true; l.title = m.cant; }
};
const WLACT0 = WLM.act;
WLM.act = async function(a){
  if (a === 'life') { if (!await ASK.yes('Send this for life safety? It skips the wait. The log will say so.', 'Send now')) return; try { await this.call('approve', {mid:this.cur.mid, life:true}); toast('Sent on its way, for life safety.'); await this.showList(); } catch(e){ toast(e.message, true); } return; }
  if (a === 'decline') { const why = await ASK.text('What should they change? They see this note.', ''); if (why === null) return; try { await this.call('decline', {mid:this.cur.mid, why}); await this.showList(); } catch(e){ toast(e.message, true); } return; }
  return WLACT0.call(this, a);
};
