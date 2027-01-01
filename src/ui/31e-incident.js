/* ---- 3.78.0: Personal use or Incident, changing operators, and who is on duty */
const INCM = {
  st:null, ask:null, no:[],
  get on(){ return !!this.st && this.st.mode === 'incident'; },
  get inc(){ return this.on ? this.st.inc : null; },
  async init(){
    document.body.insertAdjacentHTML('beforeend', '<dialog id="incDlg" class="offdlg opdlg" aria-labelledby="incT"><form id="incForm" method="dialog"></form></dialog><div id="incAsk" role="status" hidden></div><dialog id="dutyDlg" class="offdlg opdlg" aria-labelledby="dutyT" style="max-width:760px"><form id="dutyForm" method="dialog"></form></dialog>');
    try { this.no = JSON.parse(localStorage.getItem('dws.incNo') || '[]'); } catch(e){ QUIET(e); }
    $('#modeBtn').onclick = () => { if (this.on) this.finish(); else this.begin(); };
    $('#incForm').onsubmit = e => { e.preventDefault(); this.go(); }; $('#incForm').addEventListener('click', e => { if (e.target.closest('[data-inc=close]')) $('#incDlg').close(); });
    $('#incBar').onclick = e => { const b = e.target.closest('[data-incb]'); if (!b) return; const a = b.dataset.incb; if (a === 'signin') OPR.open(); else if (a === 'duty') DUTY.open(); else if (a === 'change') HANDOV.start(); else if (a === 'start') this.start(); else if (a === 'next') this.next(); else if (a === 'nc') NC.act('become', true); else if (a === 'nonc') { this.nonc = (this.inc || {}).id || 'x'; this.paint(); } };
    $('#incAsk').onclick = e => { const b = e.target.closest('[data-inca]'); if (b) this.answer(b.dataset.inca === 'join'); };
    try { this.set(await api('/api/incident')); } catch(e){ QUIET(e); } setInterval(() => { this.paint(); this.offer(); this.still(); }, 5000);
  },
  set(s){
    const was = this.on; this.st = s; NAVM.inc = this.on; try { localStorage.setItem('dws.mode', s.mode); } catch(e){ QUIET(e); } if (was !== this.on || !this.placed) { this.placed = true; NAVM.place(); }
    this.apply(); this.paint(); setTimeout(() => ICAL.render(), 0); if (this.inc) this.hideAsk();
  },
  // 3.78.1: straight to who's here. That may be all they know: the name and period are added from the bar, or by joining a linked station's.
  async begin(){
    try { localStorage.setItem('dws.incOpen', Date.now()); this.no = []; localStorage.removeItem('dws.incNo'); this.set(await api('/api/incident', {action:'on'})); INC.cur = ''; FORMS.render(); } catch(e){ toast(e.message, true); return; }
    HANDOV.isYou();
  },
  // drafts written before the incident had a name get it now
  async adopt(name){
    const t = +localStorage.getItem('dws.incOpen') || 0; localStorage.removeItem('dws.incOpen'); if (!t) return;
    for (const f of FORMS.list.filter(f => f.dir === 'draft' && f.type !== 'WINLNK' && f.ts >= t && !INC.of(f))) {
      const d = JSON.parse(JSON.stringify(f.data || {})); d[INC.key(f.type)] = name; INC.fill(f.type, d);
      try { FORMS.onEvent(await api('/api/forms', {action:'save', id:f.id, type:f.type, subject:f.subject, data:d, to:''})); } catch(e){ toast(e.message, true); return; }
    }
    if (FORMS.cur && !FORMS.cur.id && FORMS.draft) { const k = $(`#fmPane [data-k="${INC.key(FORMS.cur.type)}"]`); if (k && !k.value.trim()) { k.value = INC.full(name); k.dispatchEvent(new Event('input', {bubbles:true})); } }
  },
  // the forms use the same incident and period
  apply(){
    const i = this.inc; if (!i) return; if (!APPSET) { setTimeout(() => this.apply(), 1000); return; } const k = i.id + '.' + i.n; if (localStorage.getItem('dws.incApplied') === k) return;
    const x = INC.learn(i.name); INC.cur = x.name; const p = i.per || {}; if (p.df || p.tf) INC.setPer(x, p, i.n > 1, true); else INC.keep(); localStorage.setItem('dws.incApplied', k); FORMS.render(); this.adopt(x.name);
  },
  end(i){ const p = (i || {}).per || {}; return p.dt && p.tt ? new Date(p.dt + 'T' + p.tt).getTime() : 0; },
  paint(){
    if (!this.st || !$('#incBar')) return; const mb = $('#modeBtn'); mb.textContent = this.on ? 'Incident' : 'Personal use'; mb.title = this.on ? 'CommsUnit is set up for an incident. Click to go back to personal use.' : 'CommsUnit is set up for personal use. Click to set it up for an incident.'; mb.setAttribute('aria-label', mb.textContent + '. ' + mb.title); mb.classList.toggle('inc', this.on); document.body.classList.toggle('incident', this.on);
    const o = OPR.op, b = $('#incBar'), i = this.inc; b.hidden = !this.on; if (!this.on) { b.dataset.h = ''; return; }
    const d = (typeof LINK !== 'undefined' && LINK.d) || {}, linked = d.on && (d.linkedCount || 0) > 0, id = (OPR.st || {}).ident || {}, ctl = (OPR.st || {}).ctl, lb = (l, v) => `<span><span class="lb">${l}</span> <b>${esc(v)}</b></span>`, p = (i || {}).per || {}, over = i && this.end(i) && Date.now() >= this.end(i);
    const who = ctl ? ctl.name + ', ' + ctl.call : o && o.kind === 'radio' && o.call ? o.name + ', ' + o.call : 'Nobody';
    const h = (i ? `<span class="nm">${esc(i.name)}</span>${p.tf || p.df ? `<span>Period ${i.n}: ${esc(p.tf || p.df)} to ${esc(p.tt || p.dt || '...')}</span>` : ''}` : '<span class="nm">No incident named yet</span><button class="btn sm primary" type="button" data-incb="start">Add its name and period</button>')
      + (id.call && (id.club || !o || o.call !== id.call) ? lb('Station', id.call) : '') + (o ? lb('At the keyboard', o.name + (o.kind === 'support' ? ', Support' : o.call ? ', ' + o.call : '')) + (ctl || id.club || !(o.kind === 'radio' && o.call) ? lb('Control operator', who) : '') + '<button class="btn sm" type="button" data-incb="change">Change operator</button><button class="btn sm ghost" type="button" data-incb="duty">Who is on duty</button>' : '<span class="lb">Nobody is signed in</span><button class="btn sm primary" type="button" data-incb="signin">Sign in</button>')
      + (linked ? lb('Control Station', d.nc ? (d.nc.me ? 'this station' : d.nc.name) : 'none yet') : '')
      + (over ? `<span class="ask"><b>Period ${i.n} ended at ${esc(p.tt)}.</b><button class="btn sm primary" type="button" data-incb="next">Start period ${i.n + 1}</button></span>` : '')
      + (linked && !d.nc && this.nonc !== ((i || {}).id || 'x') ? '<span class="ask"><span><b>There is no Control Station yet.</b> It checks messages and objects before they go out.</span><button class="btn sm primary" type="button" data-incb="nc">Become the Control Station</button><button class="btn sm ghost" type="button" data-incb="nonc">Not now</button></span>' : '');
    if (b.dataset.h !== h) { b.innerHTML = h; b.dataset.h = h; }
  },
  boxes(p){ return `<div class="grid g2" style="gap:12px"><div><label class="l" for="incDf">Operational period from</label><div class="row" style="gap:6px"><input type="date" id="incDf" data-nosave value="${esc(p.df || '')}"><input id="incTf" data-nosave aria-label="From, time" placeholder="HH:MM" style="width:80px" value="${esc(p.tf || '')}"></div></div><div><label class="l" for="incDt">To</label><div class="row" style="gap:6px"><input type="date" id="incDt" data-nosave value="${esc(p.dt || '')}"><input id="incTt" data-nosave aria-label="To, time" placeholder="HH:MM" style="width:80px" value="${esc(p.tt || '')}"></div></div></div>`; },
  span(a, b){ return {df:localDay(a), tf:T24.at(a), dt:localDay(b), tt:T24.at(b)}; },
  show(what, h){ this.what = what; $('#incForm').innerHTML = h; if (!$('#incDlg').open) $('#incDlg').showModal(); },
  start(){
    const a = new Date(); a.setMinutes(0, 0, 0); const b = new Date(a.getTime() + 12 * 3600000);
    this.show('start', `<h2 id="incT">Name the incident</h2><label class="l" for="incName">Incident name</label><input id="incName" list="incNames" data-nosave autocomplete="off" maxlength="80" style="width:100%;margin-bottom:12px"><datalist id="incNames">${INC.l.slice(0, 30).map(x => `<option value="${esc(x.name)}"></option>`).join('')}</datalist>${this.boxes(this.span(a, b))}
      <p class="hint">Every new form starts with these filled in, and linked CommsUnits are asked to join. Clear the dates and times if you don't know them yet. An exercise or an event works the same way.</p><label class="check"><input type="checkbox" id="incAlways" data-nosave${(this.st || {}).always ? ' checked' : ''}> Always start this computer in Incident</label>
      <div class="row" style="justify-content:flex-end;gap:10px;margin-top:16px"><button class="btn ghost" type="button" data-inc="close">Not now</button><button class="btn primary" type="submit">Save</button></div>`); $('#incName').focus();
  },
  next(){
    const i = this.inc, p = i.per, a = new Date(p.df + 'T' + (p.tf || '00:00')).getTime(), b = this.end(i), len = b > a ? b - a : 12 * 3600000;
    this.show('period', `<h2 id="incT">Start period ${i.n + 1}</h2>${this.boxes(this.span(new Date(b), new Date(b + len)))}<p class="hint">New forms use it. Forms you already have keep theirs. Linked stations that joined ${esc(i.name)} change too.</p><div class="row" style="justify-content:flex-end;gap:10px;margin-top:16px"><button class="btn ghost" type="button" data-inc="close">Not now</button><button class="btn primary" type="submit">Start</button></div>`);
  },
  finish(){
    const i = this.inc, o = OPR.op, n = i ? INC.forms(i.name).length : 0;
    this.show('home', `<h2 id="incT">${i ? 'Finish ' + esc(i.name) + ' and go back to Personal use?' : 'Go back to Personal use?'}</h2>${n ? `<label class="check" style="margin-bottom:10px"><input type="checkbox" id="incPack" data-nosave checked> Package its ${n} form${n === 1 ? '' : 's'}: a printout or one file</label>` : ''}${o ? `<label class="check"><input type="checkbox" id="incOut" data-nosave checked> Sign out ${esc(o.name)}</label>` : ''}
      <p class="hint">Nothing is deleted. Linked CommsUnits stay in Incident until they switch.</p><div class="row" style="justify-content:flex-end;gap:10px;margin-top:16px"><button class="btn ghost" type="button" data-inc="close">Keep working</button><button class="btn primary" type="submit">Personal use</button></div>`);
  },
  async go(){
    try {
      if (this.what === 'home') {
        const pack = $('#incPack') && $('#incPack').checked, out = !!$('#incOut') && $('#incOut').checked, i = this.inc; $('#incDlg').close(); if (pack) { INC.cur = i.name; await FORMS.pack(); }
        this.set(await api('/api/incident', {action:'home', signOut:out})); OPR.load(); return;
      }
      const tm = id => { const v = $(id).value.trim(); return v ? T24.one(v) : ''; }, per = {df:$('#incDf').value, tf:tm('#incTf'), dt:$('#incDt').value, tt:tm('#incTt')}; if (per.tf === null || per.tt === null) throw new Error('That isn\'t a time. Use 24-hour time, like 18:00.');
      this.set(await api('/api/incident', this.what === 'period' ? {action:'period', per} : {action:'start', name:$('#incName').value, per, always:$('#incAlways').checked})); $('#incDlg').close(); if (!OPR.op) OPR.open();
    } catch(e){ toast(e.message, true); }
  },
  // ---- a linked station started one
  offer(){
    if (this.inc || document.querySelector('dialog[open]')) return; const l = ((typeof LINK !== 'undefined' && LINK.d && LINK.d.stations) || []).filter(s => s.inc && s.reach != null && !this.no.includes(s.inc.id)), s = l[0], b = $('#incAsk'); if (!s) { this.hideAsk(); return; } if (this.ask && this.ask.id === s.inc.id) return;
    this.ask = s.inc; b.innerHTML = `<b>${esc(s.name)} started an incident: ${esc(s.inc.name)}</b><div style="margin:4px 0 12px">${this.on ? 'Join it, and its name and period go on your forms too.' : 'Join it, and this CommsUnit switches to Incident too.'}</div><div class="row" style="gap:10px"><button class="btn primary" type="button" data-inca="join">Join</button><button class="btn ghost" type="button" data-inca="no">Not now</button></div>`; b.hidden = false;
  },
  hideAsk(){ this.ask = null; $('#incAsk').hidden = true; },
  async answer(join){
    const i = this.ask, was = this.on; if (!i) return; this.hideAsk(); if (!join) { this.no = this.no.concat(i.id).slice(-50); try { localStorage.setItem('dws.incNo', JSON.stringify(this.no)); } catch(e){ QUIET(e); } return; }
    try { this.set(await api('/api/incident', {action:'join', id:i.id})); if (!was || !OPR.op) HANDOV.isYou(); } catch(e){ toast(e.message, true); }
  },
  // ---- somebody may have left without signing out: asked once when a period ends
  still(){
    const i = this.inc, o = OPR.op, e = this.end(i); if (!i || !o || !e || Date.now() < e || +o.since >= e || document.querySelector('dialog[open]')) return; const k = i.id + '.' + i.n + '.' + o.since; if (localStorage.getItem('dws.still') === k) return;
    localStorage.setItem('dws.still', k); HANDOV.still(i);
  }
};
// The end of a shift: what's open and a note, the next person signs in, and they see where it was left. In the sign-in window.
const HANDOV = {
  step:0, note:'', dirty(){ return FORMS.cur && FORMS.draft && $('#fmPane .fgrid') && FORMS.asWas != null && JSON.stringify(FORMS.collect()) !== FORMS.asWas && FORMS.cur.type !== 'WINLNK'; },
  trail(){ return !this.step || this.step > 3 ? '' : `<div class="steps3">${[['1. You hand over', 'See what is open, leave a note'], ['2. They sign in', 'With their own name and call'], ['3. They carry on', 'The note and the open work']].map((x, i) => `<div class="${this.step === i + 1 ? 'on' : ''}"><b>${x[0]}</b>${x[1]}</div>`).join('')}</div>`; },
  // what's open here: [title, detail, button, what it does]
  async work(){
    const l = [], n = (c, one, many) => c + ' ' + (c === 1 ? one : many || one + 's'); let c = {}; try { c = (await WLM.call('list', {box:'review'})).counts || {}; } catch(e){ QUIET(e); }
    if (c.review) l.push([n(c.review, 'message') + ' to review', 'Winlink, Waiting for review', 'Look', 'review']); if (c.out) l.push([n(c.out, 'message') + ' waiting to go out', 'Winlink, Outbox', 'Look', 'out']);
    if (this.dirty()) l.push([formTag(FORMS.cur.type) + ', ' + (FORMDEFS[FORMS.cur.type] || {}).name, 'Not finished and not saved', this.step === 1 ? 'Save as draft' : '', 'save']);
    const dr = FORMS.list.filter(f => f.dir === 'draft').length; if (dr) l.push([n(dr, 'form') + ' not sent yet', 'Forms, Drafts', 'Look', 'forms']);
    if (WLM.compose && ($('#wlBody') || {}).value) l.push(['A Winlink message being written', 'It stays open on the Winlink page', 'Look', 'compose']);
    const q = NC.d && NC.d.nc && NC.d.nc.me && OREQ.st ? (OREQ.st.reqs || []).filter(r => r.dir !== 'out' && r.state === 'pending').length : 0; if (q) l.push([n(q, 'object') + ' to approve', 'From linked CommsUnits', '', '']);
    return l;
  },
  list(l){ return l.map(x => `<div class="openw"><div><b>${esc(x[0])}</b><div class="small muted">${esc(x[1])}</div></div>${x[2] ? `<button class="btn sm" type="button" data-op="w:${x[3]}">${x[2]}</button>` : ''}</div>`).join('') || '<div class="openw"><div>Nothing is waiting.</div></div>'; },
  async start(){
    if (!OPR.op) { OPR.open(); return; } this.step = 1; const keep = $('#hvNote') ? $('#hvNote').value : this.note, l = await this.work(); if (this.step !== 1) return;
    $('#opForm').innerHTML = this.trail() + `<h2 id="opT">Hand over your shift</h2><p style="margin:0 0 12px">Someone is taking your place. Your work stays on this computer, and they sign in as themselves.</p><h3 style="margin:0 0 8px;font-size:14px">Not finished yet</h3>${this.list(l)}
      <label class="l" for="hvNote" style="margin-top:12px">Anything they should know?</label><textarea id="hvNote" rows="3" maxlength="1000" data-nosave style="width:100%">${esc(keep)}</textarea><p class="hint" style="margin:6px 0 0">SHARES closes when the operator changes.</p>
      <div class="row" style="justify-content:flex-end;gap:10px;margin-top:16px;flex-wrap:wrap"><button class="btn ghost" type="button" data-op="close" style="margin-right:auto">Cancel</button><button class="btn" type="button" data-op="leave">Sign out and leave the note</button><button class="btn primary" type="button" data-op="next">Next: they sign in</button></div>`;
    if (!$('#opDlg').open) $('#opDlg').showModal();
  },
  async save(){ if (!this.dirty()) return true; try { await FORMS.save(false); return !this.dirty(); } catch(e){ toast(e.message, true); return false; } },
  click(a){
    if (a === 'next' || a === 'leave') { this.note = $('#hvNote').value.trim(); this.save().then(async () => {
      if (a === 'leave') { try { OPR.st = await api('/api/operator', {action:'leave', note:this.note}); } catch(e){ toast(e.message, true); return; } OPR.paint(); this.note = ''; this.step = 0; $('#opDlg').close(); toast('Signed out. The note waits for whoever signs in next.'); return; }
      this.step = 2; OPR.kind = 'radio'; OPR.lic = null; OPR.own = ''; OPR.auto = ''; $('#opForm').innerHTML = ''; OPR.render(); $('#opCall').focus(); }); return true; }
    if (a === 'other') { const out = OPR.op ? api('/api/operator', {action:'out'}).then(r => { OPR.st = r; OPR.paint(); }) : Promise.resolve(); out.then(() => OPR.open()).catch(e => toast(e.message, true)); return true; }
    if (a === 'me') { this.itsMe(); return true; }
    if (a === 'got') { this.done(); return true; } if (a === 'mine') { this.step = 0; $('#opDlg').close(); return true; }
    if (a === 'give') { const id = $('#hvGive').value; api('/api/links', {action:'nc', op:'give', on:id}).then(r => { LINK.d = r; LINK.render(); toast('Control Station handed over.'); this.carry(); }).catch(e => toast(e.message, true)); return true; }
    if (a === 'ctlOff') { api('/api/operator', {action:'ctlOff'}).then(r => { OPR.st = r; OPR.paint(); toast('Noted in the log.'); if (this.step === 3) this.carry(); else { this.step = 0; $('#opDlg').close(); } }).catch(e => toast(e.message, true)); return true; }
    if (!/^w:/.test(a)) return false; const w = a.slice(2); if (w === 'save') { this.note = $('#hvNote').value; this.save().then(() => this.start()); return true; }
    if ($('#hvNote')) this.note = $('#hvNote').value; if (this.step === 3) this.done(); this.step = 0; $('#opDlg').close(); go(w === 'forms' ? 'forms' : 'winlink'); if (w === 'review' || w === 'out') WLM.showList(w); return true;
  },
  // 3.78.1: Incident was switched on by somebody CommsUnit most likely knows: one click says it's them
  async isYou(){
    await OPR.load(); const m = (OPR.st || {}).me; if (!m || !m.name) { OPR.open(); return; } this.step = 5; this.me = m;
    $('#opForm').innerHTML = `<h2 id="opT">Is this you?</h2><div class="openw" style="margin-bottom:12px"><div><b style="font-size:17px">${esc(m.name)}</b><div class="muted">${m.kind === 'support' ? 'Support' : 'Radio Operator (RADO)' + (m.call ? ', ' + esc(m.call) + ', ' + esc(m.cls) : '')}</div></div></div>
      <label class="l" for="hvPos">Your position in this incident</label><input id="hvPos" list="hvPosL" maxlength="60" autocomplete="off" data-nosave style="width:100%" value="${esc(m.pos || 'Radio Operator')}"><datalist id="hvPosL"><option value="Radio Operator"></option><option value="Communications Unit Leader"></option><option value="Communications Technician"></option></datalist><p class="hint" style="margin:6px 0 0">It goes on your forms. Keep it if you don't know yet.</p>
      <div class="row" style="justify-content:flex-end;gap:10px;margin-top:16px;flex-wrap:wrap"><button class="btn ghost" type="button" data-op="close" style="margin-right:auto">Not now</button><button class="btn" type="button" data-op="other">Someone else</button><button class="btn primary" type="button" data-op="me">Yes, that's me</button></div>`;
    if (!$('#opDlg').open) $('#opDlg').showModal(); $('#opForm [data-op=me]').focus();
  },
  async itsMe(){
    const m = this.me, pos = $('#hvPos').value.trim() || 'Radio Operator', o = OPR.op;
    try { if (!o || o.pos !== pos) OPR.st = await api('/api/operator', {action:'in', kind:m.kind, call:m.call || '', cls:m.cls || '', name:m.name, pos}); } catch(e){ toast(e.message, true); return; }
    OPR.paint(); if (OPR.st.hand) { this.carry(); return; } this.step = 0; $('#opDlg').close(); toast('Signed in: ' + OPR.op.name + '.');
  },
  done(){ this.step = 0; this.note = ''; $('#opDlg').close(); api('/api/operator', {action:'handDone'}).catch(e => QUIET(e)); },
  async carry(){
    this.step = 3; const o = OPR.op, h = (OPR.st || {}).hand || {}, l = await this.work(); if (this.step !== 3 || !o) return; let warn = ''; const ctl = OPR.st.ctl, R = ['Novice', 'Technician', 'General', 'Advanced', 'Extra'], d = LINK.d || {}, me = d.nc && d.nc.me;
    if (o.kind === 'support' && !ctl && l.some(x => x[3] === 'review' || /to approve/.test(x[0]))) warn += `<div class="note warn" style="margin-bottom:12px"><b>Support can't approve messages</b><div>They wait for a radio operator, or a control operator on duty here.</div></div>`;
    if (o.kind === 'support' && me) { const s = (d.stations || []).filter(x => x.reach != null && x.op && x.op.kind === 'radio' && x.op.call); warn += `<div class="note warn" style="margin-bottom:12px"><b>This computer is the Control Station</b><div>It checks messages for the linked stations, and Support can't.</div>${s.length ? `<div class="row" style="gap:8px;margin-top:8px;flex-wrap:wrap"><select id="hvGive" aria-label="Station" data-nosave style="width:auto">${s.map(x => `<option value="${esc(x.id)}">${esc(x.name)}: ${esc(x.op.name)}, ${esc(x.op.cls)}</option>`).join('')}</select><button class="btn sm primary" type="button" data-op="give">Hand it the Control Station</button></div>` : ''}</div>`; }
    try { const r = await WLM.call('list', {box:'review'}), need = (r.list || []).map(m => (m.held || {}).need).filter(x => x && R.indexOf(x) > R.indexOf(ctl ? ctl.cls : o.cls)); if (need.length && o.kind === 'radio') warn += `<div class="note warn" style="margin-bottom:12px"><b>${need.length} message${need.length === 1 ? ' needs' : 's need'} a higher class</b><div>${need.length === 1 ? 'It waits' : 'They wait'} for someone with ${esc(need.sort((a, b) => R.indexOf(b) - R.indexOf(a))[0])}, or a control operator on duty.</div></div>`; } catch(e){ QUIET(e); }
    if (ctl) warn += `<div class="openw"><div><b>Control operator on duty: ${esc(ctl.name)}, ${esc(ctl.call)}</b><div class="small muted">Still here, watching, and able to stop the transmitter?</div></div><button class="btn sm" type="button" data-op="ctlOff">No longer here</button></div>`; if (this.step !== 3) return;
    $('#opForm').innerHTML = this.trail() + `<h2 id="opT">You're on duty, ${esc(o.name)}</h2><p style="margin:0 0 12px">${h.name ? 'This is where ' + esc(h.name) + ' left off.' : 'This is what is open.'}</p>${h.text ? `<div class="note tip" style="margin-bottom:12px"><div class="small">Note from ${esc(h.name)}, ${T24.at(new Date(+h.at))}</div><div style="font-size:15.5px;white-space:pre-wrap">${esc(h.text)}</div></div>` : ''}${warn}<h3 style="margin:0 0 8px;font-size:14px">For you to finish</h3>${this.list(l)}
      <div class="row" style="justify-content:flex-end;margin-top:16px"><button class="btn primary" type="button" data-op="got">Start working</button></div>`; if (!$('#opDlg').open) $('#opDlg').showModal();
  },
  still(i){
    const o = OPR.op, c = OPR.st.ctl, h = Math.max(1, Math.round((Date.now() - o.since) / 3600000)); this.step = 4;
    $('#opForm').innerHTML = `<h2 id="opT">Still you, ${esc(o.name)}?</h2><p style="margin:0 0 14px">Period ${i.n} ended at ${esc(i.per.tt)}. You signed in ${h} hour${h === 1 ? '' : 's'} ago.</p>${c ? `<div class="openw"><div><b>Control operator on duty: ${esc(c.name)}, ${esc(c.call)}</b></div><button class="btn sm" type="button" data-op="ctlOff">No longer here</button></div>` : ''}<div class="row" style="gap:10px;margin-top:14px"><button class="btn primary" type="button" data-op="mine">Still me</button><button class="btn" type="button" data-op="change">Change operator</button></div>`; $('#opDlg').showModal();
  }
};
// Whose station it is, who's typing, and who's responsible
const DUTY = {
  form:false, lic:null, own:'',
  init(){
    const f = $('#dutyForm'); f.onsubmit = e => e.preventDefault(); $('#dutyDlg').addEventListener('close', () => { this.form = false; });
    f.addEventListener('click', e => { const b = e.target.closest('[data-duty]'), c = e.target.closest('[data-dcls]'); if (c) { this.own = c.dataset.dcls; this.render(); return; } if (b) this.act(b.dataset.duty); });
    f.addEventListener('change', e => { if (e.target.id === 'dtTrustee') this.post({action:'station', trustee:e.target.value}); else if (e.target.id === 'dtClub') this.post({action:'station', club:e.target.checked}); });
    f.addEventListener('input', e => { if (e.target.id === 'dtCall') { clearTimeout(this.t); this.own = ''; this.t = setTimeout(() => this.look(), 450); } this.ready(); });
    document.addEventListener('click', e => { const b = e.target.closest('[data-opwhy]'); if (b) { e.preventDefault(); OPR.addWhy(b.dataset.opwhy); } });
  },
  open(){ if (!OPR.op) { OPR.open(); return; } this.form = false; this.lic = null; this.own = ''; this.render(); if (!$('#dutyDlg').open) $('#dutyDlg').showModal(); },
  async post(b){ try { OPR.st = await api('/api/operator', b); OPR.paint(); this.form = false; this.render(); return true; } catch(e){ toast(e.message, true); return false; } },
  async act(a){
    if (a === 'close') $('#dutyDlg').close(); else if (a === 'add') { this.form = true; this.lic = null; this.own = ''; this.render(); $('#dtCall').focus(); } else if (a === 'no') { this.form = false; this.render(); } else if (a === 'off') this.post({action:'ctlOff'}); else if (a === 'change') { $('#dutyDlg').close(); HANDOV.start(); }
    else if (a === 'on') this.post({action:'ctl', call:$('#dtCall').value, name:$('#dtName').value, cls:this.own, here:$('#dtHere').checked});
  },
  async look(){ const c = $('#dtCall').value.trim().toUpperCase(); if (!c) { this.lic = null; this.render(); return; } let r; try { r = await api('/api/operator', {action:'lookup', call:c}); } catch(e){ return; } if (!$('#dtCall') || $('#dtCall').value.trim().toUpperCase() !== c) return; this.lic = r; this.fill = r.found && !r.club ? r.name : ''; this.render(); },
  ready(){ const g = $('#dtOn'); if (!g) return; const L = this.lic; g.disabled = !(L && L.looks && !L.club && ((L.found && L.cls && !L.expired) || this.own) && $('#dtName').value.trim() && $('#dtHere').checked); },
  render(){
    const s = OPR.st || {}, o = s.op, c = s.ctl, i = s.ident || {}, L = this.lic, v = id => ($('#' + id) || {}), keep = {c:v('dtCall').value || '', n:v('dtName').value || this.fill || '', h:!!v('dtHere').checked}, foc = document.activeElement && document.activeElement.id; this.fill = ''; if (!o) { $('#dutyDlg').close(); return; }
    const mine = o.kind === 'radio' && o.call, an = x => (/^[AE]/.test(x) ? 'an ' : 'a ') + x, trust = i.club ? `<div style="margin-top:12px"><label class="l" for="dtTrustee">Trustee's class</label><select id="dtTrustee" data-nosave style="width:auto"><option value="">Pick one</option>${['Technician', 'General', 'Advanced', 'Extra'].map(x => `<option${i.trustee === x ? ' selected' : ''}>${x}</option>`).join('')}</select><p class="hint" style="margin:6px 0 0">Only used to work out whether a second call is added on the air. The rule says "station licensee" and doesn't mention clubs, so check with your trustee or ARRL.</p></div>` : '';
    $('#dutyForm').innerHTML = `<h2 id="dutyT">Who is on duty</h2><div class="dutyw"><div><span class="muted">Station call: whose station it is</span><b>${esc(i.call || 'Not set')}</b>${i.club ? (i.clubName ? esc(i.clubName) + '. ' : '') + 'A club call has no license class.' : i.lic ? esc(i.lic) + ' class' : ''}</div><div><span class="muted">At the keyboard: who is typing</span><b>${esc(o.name)}${o.call ? ', ' + esc(o.call) : ''}</b>${o.kind === 'support' ? 'Support' : esc(o.cls || 'No amateur license')}</div><div><span class="muted">Control operator: who is responsible</span><b>${c ? esc(c.name) + ', ' + esc(c.call) : mine ? esc(o.name) + ', ' + esc(o.call) : 'Nobody'}</b>${c ? esc(c.cls) : mine ? esc(o.cls) : 'Nothing goes out on ham radio by hand'}</div></div>
      ${i.call && !i.known ? `<label class="check" style="margin-bottom:8px"><input type="checkbox" id="dtClub" data-nosave${i.club ? ' checked' : ''}> ${esc(i.call)} is a club call</label>` : ''}${trust}
      <h3 style="margin:16px 0 6px;font-size:15px">Control operator</h3>${c ? `<div class="openw"><div><b>${esc(c.name)} is here, watching, and can stop the transmitter</b><div class="small muted">What may be sent goes by ${esc(c.cls)} class.</div></div><button class="btn sm" type="button" data-duty="off">No longer here</button></div>` : !this.form ? `<p style="margin:0 0 8px">${mine ? 'It\'s the person at the keyboard. Someone with a higher class can take it while they\'re here.' : 'Someone with a license can take it while they\'re here. They check what Support writes, and send it.'}</p><button class="btn" type="button" data-duty="add">Someone else is the control operator</button>`
        : `<div class="grid g2" style="gap:12px"><div><label class="l" for="dtCall">Their callsign</label><input id="dtCall" data-nosave autocomplete="off" style="text-transform:uppercase"></div><div><label class="l" for="dtName">Name</label><input id="dtName" data-nosave autocomplete="off" maxlength="60"></div></div>${!L ? '' : L.club ? `<div class="note warn" style="margin-top:10px"><b>${esc(L.call)} is a club call</b><div>Use the person's own.</div></div>` : L.found && L.cls && !L.expired ? `<div class="note tip" style="margin-top:10px"><b>${esc(L.cls)} class</b></div>` : L.looks ? `<div class="note warn" style="margin-top:10px"><b>${L.expired ? 'The license expired ' + esc(L.exp) : 'Not found'}</b><div style="margin:4px 0 8px">Check the spelling, then pick their class. The log says it was given, not checked.</div>${['Technician', 'General', 'Advanced', 'Extra'].map(x => `<button class="btn sm${this.own === x ? ' primary' : ''}" type="button" data-dcls="${x}">${x}</button>`).join(' ')}</div>` : ''}
          <label class="check" style="margin-top:12px"><input type="checkbox" id="dtHere" data-nosave> They're here, watching, and can stop the transmitter</label><div class="row" style="gap:10px;margin-top:12px"><button class="btn ghost" type="button" data-duty="no">Cancel</button><button class="btn primary" type="button" id="dtOn" data-duty="on" disabled>Put them on duty</button></div>`}
      <h3 style="margin:18px 0 4px;font-size:15px">What to say on the air</h3><div style="font:700 24px/1.2 var(--display);color:var(--accent);overflow-wrap:anywhere">${esc(i.say || '')}</div><p style="margin:4px 0 0">${i.need === 'trustee' ? 'Pick the trustee\'s class above to see whether a second call is needed.' : i.need ? 'The station\'s license wasn\'t found, so CommsUnit can\'t tell whether a second call is needed.' : i.second ? `The control operator is ${esc(an(i.cls))}, higher than ${i.club ? 'the trustee' : 'the station\'s license'} (${esc(i.lic)}), so their call is added. By voice: "${esc(i.call)} stroke ${esc(i.second)}". On APRS, a status packet says it every 10 minutes while sending. Winlink by radio doesn't carry it.` : 'The station\'s call is enough.'}</p>
      <details style="margin-top:16px"${this.logOpen ? ' open' : ''} id="dtLog"><summary>Operators log</summary>${OPR.logHtml(s.log || [])}</details><div class="row" style="justify-content:flex-end;gap:10px;margin-top:16px"><button class="btn" type="button" data-duty="change">Change operator</button><button class="btn primary" type="button" data-duty="close">Close</button></div>`;
    $('#dtLog').ontoggle = e => { this.logOpen = e.target.open; }; if ($('#dtCall')) { $('#dtCall').value = keep.c; $('#dtName').value = keep.n; $('#dtHere').checked = keep.h; } const el = foc && $('#' + foc); if (el && el.closest('#dutyForm')) { el.focus(); if (el.setSelectionRange && el.type === 'text') el.setSelectionRange(el.value.length, el.value.length); } this.ready();
  }
};
INCM.init(); DUTY.init(); setTimeout(() => ICAL.init(), 0);
