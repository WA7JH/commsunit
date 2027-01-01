<script>
'use strict';
// 3.60.0: problems CommsUnit works around by itself are counted here, for the problem report (Copy a problem report).
const QUIET = (() => { const seen = new Map(); const f = e => { try { const at = (String(e && e.stack || '').split('\n').find(l => /:\d+:\d+/.test(l)) || '').replace(/^.*?(\d+:\d+)\)?\s*$/, '$1'), m = String(e && e.message || e).slice(0, 200), k = at + '|' + m, v = seen.get(k); if (v) { v.n++; v.t = Date.now(); } else if (seen.size < 200) seen.set(k, {at, m, n:1, t:Date.now()}); } catch(_){} }; f.list = () => [...seen.values()].sort((a, b) => b.t - a.t); return f; })();
window.addEventListener('error', e => QUIET(e.error || e.message)); window.addEventListener('unhandledrejection', e => QUIET(e.reason));
const TOKEN = '__TOKEN__';
const $ = s => document.querySelector(s);
const $$ = s => Array.from(document.querySelectorAll(s));
const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const stripAnsi = s => s.replace(/\x1b\[[0-9;?]*[A-Za-z]/g, '').replace(/\r/g, '');
let INFO = {tools:{}, confs:[], docs:[], windows:true, sep:'\\'};

function toast(msg, err){ if (err && typeof SAVE !== 'undefined') SAVE.failed(msg); const t=$('#toast'); t.textContent=msg; t.className='toast show'+(err?' err':''); clearTimeout(t._h); t._h=setTimeout(()=>t.className='toast'+(err?' err':''), err?6000:2800); }

// 3.60.0: a small removal happens at once, with a few seconds to take it back.
function toastUndo(msg, undo){ toast(msg); const t = $('#toast'), b = document.createElement('button'); b.type = 'button'; b.className = 'btn sm'; b.style.marginLeft = '12px'; b.textContent = 'Undo'; b.onclick = () => { t.className = 'toast'; undo(); }; t.appendChild(b); t.classList.add('undo'); clearTimeout(t._h); t._h = setTimeout(() => t.className = 'toast', 8000); }
// 3.60.0: CommsUnit's own question window, in place of the browser's plain boxes. yes() answers true or false, text()
// what was typed or null, tell() waits for OK. The first sentence is the heading. One at a time; others wait their turn.
const ASK = {
  last:Promise.resolve(),
  yes(text, ok){ return this.queue({text, ok}); },
  text(text, value){ return this.queue({text, field:true, value}); },
  tell(text){ return this.queue({text, only:true}); },
  queue(o){ const p = this.last.then(() => this.show(o)); this.last = p.catch(() => {}); return p; },
  verb(t){ if (/click OK|\bOK (turns|opens)/.test(t)) return 'OK'; const m = /^(Delete|Remove|Discard|Restore|Leave|Send|Transmit|Kill|Forget|Clear|Stop|Unpair|Add|Run|Load|Go back)\b/.exec(t); return m ? m[1] : /Transmit anyway\?/.test(t) ? 'Transmit anyway' : /Test anyway\?/.test(t) ? 'Test anyway' : 'OK'; },
  show(o){
    return new Promise(res => {
      const d = $('#askDlg'), t = String(o.text || ''), m = /^([^\n]*?[?.:](?=\s|$))\s*([\s\S]*)$/.exec(t), head = m && m[1].length < 110 ? m[1] : '', body = head ? m[2] : t;
      const ok = o.ok || (o.field ? 'OK' : o.only ? 'OK' : this.verb(t)), risky = /^(Delete|Remove|Discard|Kill|Forget|Clear|Leave|Stop|Unpair|Transmit|Test anyway)/.test(ok);
      $('#askT').textContent = head || 'CommsUnit'; $('#askP').textContent = body; $('#askP').hidden = !body;
      const f = $('#askIn'); f.hidden = !o.field; f.value = o.value == null ? '' : o.value; f.setAttribute('aria-label', head || t);
      const y = $('#askYes'), n = $('#askNo'); y.textContent = ok; y.className = 'btn ' + (risky && !o.field ? 'danger' : 'primary'); n.hidden = !!o.only;
      let done = false; const end = v => { if (done) return; done = true; d.onclose = null; if (d.open) d.close(); res(v); };
      $('#askForm').onsubmit = e => { e.preventDefault(); end(o.field ? f.value : true); };
      n.onclick = () => end(o.field ? null : false); d.onclose = () => end(o.field ? null : !!o.only);
      d.showModal(); (o.field ? f : risky ? n : y).focus(); if (o.field) f.select();
    });
  }
};

// 3.60.0: while the window opens, everything it reads goes in one request, and a thing asked for twice is read once. An
// answer CommsUnit doesn't have ready at once comes back empty and is asked for by itself.
const BATCH = {
  until:Date.now() + 5000, wait:null,
  get(path){
    if (!this.wait) { const w = this.wait = {asked:new Map()}; w.done = new Promise(res => setTimeout(async () => { this.wait = null; const list = [...w.asked.keys()];
      try { const a = await apiOne('/api/batch', {get:list}, true); list.forEach((p, i) => { const x = a.answers[i]; if (x) w.asked.set(p, JSON.stringify(x)); }); } catch(e){ QUIET(e); } res(); }, 15)); }
    const w = this.wait; if (!w.asked.has(path)) w.asked.set(path, null);
    return w.done.then(() => { const t = w.asked.get(path); if (!t) return apiOne(path); const x = JSON.parse(t); if (x.code !== 200 || (x.body && x.body.error)) throw new Error((x.body && x.body.error) || 'Request failed: ' + x.code); return x.body; });
  }
};
function api(path, body){ return body === undefined && Date.now() < BATCH.until ? BATCH.get(path) : apiOne(path, body); }
async function apiOne(path, body, quiet){
  const opt = {headers:{'X-Token':TOKEN}};
  if (body !== undefined){ opt.method='POST'; opt.body=JSON.stringify(body); opt.headers['Content-Type']='application/json'; }
  if (body !== undefined && !quiet) SAVE.began();
  const r = await fetch(path, opt);
  const j = await r.json().catch(()=>({error:'No response from CommsUnit.'}));
  if (!r.ok || j.error) { if (body !== undefined && !quiet) SAVE.failed(j.error); throw new Error(j.error || ('Request failed: '+r.status)); }
  if (body !== undefined && !quiet) SAVE.saved();
  return j;
}

/* ---- 3.42: every Save button works the same. A change typed or ticked near a Save button (in the same panel, and
   not nearer another Save) marks it: lit, with "Unsaved changes" beside it. Clicking it: when the save goes through,
   the button reads "Saved ✓" for a moment; if it fails (an error comes back, or the page shows an error), "Not saved".
   3.82: purple means it can be saved. Orange means something stops it, with the reason beside the button: a rule below
   says so while you type, or the last try failed. Changing something makes it purple again once nothing stops it.
   Rules: a button, and what stops it from being saved now ('' for nothing). Number boxes are checked without one.
   Leaving a page with unsaved changes asks first. */
const SAVE = {
  pending:null,
  rules:[], rule(sel, f){ this.rules.push([sel, f]); },
  problem(b){
    for (const [sel, f] of this.rules) if (b.matches(sel)) { let p = ''; try { p = f(b) || ''; } catch(e){ QUIET(e); } if (p) return p; }
    const bad = [...this.scope(b).querySelectorAll('input[type=number]')].find(i => i.offsetParent && !i.disabled && (i.validity.rangeUnderflow || i.validity.rangeOverflow || i.validity.badInput));
    if (!bad) return ''; const l = bad.id && document.querySelector(`label[for="${CSS.escape(bad.id)}"]`), n = ((l && l.textContent) || bad.getAttribute('aria-label') || 'A number').trim().replace(/:$/, '');
    return n + ': ' + (bad.min !== '' && bad.max !== '' ? 'enter ' + bad.min + ' to ' + bad.max : bad.min !== '' ? 'enter ' + bad.min + ' or more' : bad.max !== '' ? 'enter ' + bad.max + ' or less' : 'enter a number') + '.';
  },
  // orange with the reason, or purple
  check(b){ const p = this.problem(b); if (p) this.block(b, p); else this.dirty(b, true); },
  block(b, why){ this.dirty(b, true); b.classList.add('blocked'); const u = b.nextElementSibling; u.textContent = why || 'Not saved'; u.classList.add('why'); u.setAttribute('role', 'status'); },
  relabel(b){ if (b._sv) { clearTimeout(b._sv); b._sv = 0; if (b._label != null) b.textContent = b._label; } },
  scope(b){
    let s = b, p = b.parentElement;
    while (p && p !== document.body) {
      if ([...p.querySelectorAll('.btn.save')].some(x => x !== b)) break;
      s = p; if (p.matches('.panel, section[data-page], #connWiz, dialog, .modal')) break;
      p = p.parentElement;
    }
    return s;
  },
  mark(target){
    if (!target || !target.closest || target.closest('.btn')) return;
    if (target.matches('input[type=search], [data-nosave]') || /^(search|find|filter)/i.test(target.placeholder || '') || /find|filter|search|query/i.test(target.id || '')) return;   // looking, not changing
    const sec = target.closest('section[data-page], #connWiz, dialog, .modal, body');
    $$('.btn.save', sec || document).forEach(b => { if (!b.offsetParent) return; if (!this.scope(b).contains(target)) return; this.check(b); });
  },
  dirty(b, on){
    this.relabel(b); b.classList.toggle('dirty', on); b.classList.remove('done', 'fail', 'blocked');
    let u = b.nextElementSibling && b.nextElementSibling.classList.contains('unsaved') ? b.nextElementSibling : null;
    if (on && !u) { u = document.createElement('span'); u.className = 'unsaved'; b.after(u); }
    if (on) { u.textContent = 'Unsaved changes'; u.classList.remove('why'); u.removeAttribute('role'); }
    if (!on && u) u.remove();
  },
  click(b){ this.relabel(b); b._label = b.textContent; this.pending = {b, t:performance.now(), n:0}; this.later(b); },
  // Nothing was sent: it's saved here in the window, unless the form says why not. Still sending, or asking something: wait.
  later(b){ clearTimeout(this._quiet); this._quiet = setTimeout(() => {
    const p = this.pending; if (!p || p.b !== b) return;
    const asks = [...document.querySelectorAll('dialog[open]')].some(d => !d.contains(b)); if (asks) p.asked = true;
    if (p.n || asks) { if (performance.now() - p.t < 120000) this.later(b); else this.pending = null; return; }
    if (p.asked) { this.pending = null; return; }   // answered No: nothing was saved, so say nothing
    const st = [...this.scope(b).querySelectorAll('.state.bad')].find(x => x.offsetParent && x.textContent.trim()), why = this.problem(b) || (st ? st.textContent.trim() : '');
    if (why) this.failed(why); else this.saved(); }, 1500); },
  began(){ if (this.pending) this.pending.n = 1; },
  saved(){ const p = this.pending; if (!p || performance.now() - p.t > 120000) return; this.pending = null; this.show(p, true); },
  failed(why){ const p = this.pending; if (!p || performance.now() - p.t > 120000) return; this.pending = null; this.show(p, false, why); },
  show(p, ok, why){
    const b = p.b; if (!b.isConnected) return;
    if (ok) this.dirty(b, false); else this.block(b, why);
    b.classList.toggle('done', ok); b.textContent = ok ? 'Saved ✓' : 'Not saved';
    clearTimeout(b._sv); b._sv = setTimeout(() => { if (b.isConnected) { b._sv = 0; b.textContent = b._label; b.classList.remove('done'); } }, ok ? 1600 : 2600);
  },
  unsavedOn(page){ const sec = $(`section[data-page="${page}"]`); return sec ? $$('.btn.save.dirty', sec).filter(b => b.offsetParent) : []; }
};
document.addEventListener('input', e => { if (e.isTrusted) SAVE.mark(e.target); }, true);
document.addEventListener('change', e => { if (e.isTrusted) SAVE.mark(e.target); }, true);
document.addEventListener('click', e => { const b = e.target.closest && e.target.closest('.btn.save'); if (b && !b.disabled) SAVE.click(b); }, true);
window.addEventListener('beforeunload', e => { const cur = ($('section[data-page].on') || {}).dataset; if (cur && SAVE.unsavedOn(cur.page).length) { e.preventDefault(); e.returnValue = ''; } });
const join = (...p) => p.filter(Boolean).join(INFO.sep);

/* ------------------------------------------------ event stream & jobs */
const jobs = {};             // id -> {tool, lines:[], done, code, onLine, onExit}
let lastSeq = 0;
const startHooks = [];       // f(job) for jobs started (including ones seen on replay)
const restartHooks = [];     // f(event) when the host schedules an automatic Dire Wolf restart, or gives up

function jobRec(id, tool){ return jobs[id] || (jobs[id] = {id, tool, lines:[], done:false, code:null, listeners:[]}); }

function connectEvents(){
  const es = new EventSource('/api/events?t='+TOKEN+'&since='+lastSeq);
  es.onmessage = m => {
    const ev = JSON.parse(m.data);
    if (ev.seq <= lastSeq) return;
    lastSeq = ev.seq;
    if (ev.type === 'is'){ ISF.onLine(ev.line, ev.ts); return; }
    if (ev.type === 'link'){ MESH.onLine(ev.line, ev.ts, ev.via, ev.src, ev.vid); return; }
    if (ev.type === 'chat'){ CHAT.onEntry(ev.entry); return; }
    if (ev.type === 'chatAck'){ CHAT.onAck(ev.id, ev.by); return; }
    if (ev.type === 'incDocs'){ ICAL.load(); return; }
    if (ev.type === 'quakes'){ QUAKE.load(); return; }
    if (ev.type === 'mapEvents'){ EVT.load(); return; }
    if (ev.type === 'chatGroups'){ CHAT.onGroups(ev); return; }
    if (ev.type === 'chatGone'){ CHAT.onGone(ev.ids); return; }
    if (ev.type === 'heardBack'){ TOAPRS.onHeard(ev.name); return; }
    if (ev.type === 'gateway'){ GW.onEvent(ev); return; }
    if (ev.type === 'hostAct'){ HOSTCHIP.act(ev); return; }
    if (ev.type === 'objLog'){ LOGV.onEntry(ev.entry); return; }
    if (ev.type === 'wl'){ WLM.onEvent(ev); return; }
    if (ev.type === 'operator'){ OPR.onState(ev.state); return; }
    if (ev.type === 'lend'){ LENDR.on(ev.lend); return; }
    if (ev.type === 'fcc'){ OPR.onFcc(ev.fcc); return; }
    if (ev.type === 'oplog'){ OPR.onLog(ev.e); return; }
    if (ev.type === 'incident'){ INCM.set(ev.state); return; }
    if (ev.type === 'shares'){ clearTimeout(SHR.t); SHR.t = setTimeout(() => SHR.load(), 150); return; }
    if (ev.type === 'sharesSaid'){ SHR.onSaid(ev); return; }
    if (ev.type === 'sharesNew'){ SHR.onNew(ev); return; }
    if (ev.type === 'wlsess'){ WLM.sessLine(ev.line); return; }
    if (ev.type === 'aprsShare'){ APRSP.show(ev); WLM.status && WLM.status().then(() => { WLM.renderStat(); if (typeof CONN !== 'undefined') CONN.render(); }).catch(() => {}); return; }
    if (ev.type === 'hl'){ HL.onEntry(ev.entry, !!ev.remote); return; }
    if (ev.type === 'service'){ WSVC.load(); return; }
    if (ev.type === 'geofence'){ GEO.alert(ev.alert); return; }
    if (ev.type === 'geofences'){ GEO.load(); return; }
    if (ev.type === 'serviceRemoving'){ if (ev.error) WSVC.removing(ev.error); return; }
    if (ev.type === 'update'){ UPD.onEvent(ev); return; }
    if (ev.type === 'gokit'){ GOKIT.render(ev); return; }
    if (ev.type === 'mappack'){ PACK.changed(); return; }
    if (ev.type === 'restarting'){ UPD.restarting(ev.why); return; }
    if (ev.type === 'moved'){ UPD.moved(ev.url); return; }
    if (ev.type === 'addr'){ ADDRCFG.onEvent(ev); return; }
    if (ev.type === 'tags'){ TAGS.load(); return; }
    if (ev.type === 'ref'){ REF.onEvent(ev); return; }
    if (ev.type === 'wlforms'){ WLF.onEvent(ev); return; }
    if (ev.type === 'form'){ FORMS.onEvent(ev.form); return; }
    else if (ev.type === 'formGone'){ FORMS.onGone(ev.id); return; }
    if (ev.type === 'agwLine'){ PT.onLine(ev.id, ev.line); return; }
    else if (ev.type === 'agwState'){ PT.onState(ev.state); return; }
    if (ev.type === 'nc'){ NC.onEvent(ev); return; }
    if (ev.type === 'objReq'){ OREQ.onEvent(ev); return; }
    if (ev.type === 'objPub'){ OREQ.onPub(ev.pub); return; }
    if (ev.type === 'tncBlocked'){ ERR.add('nosound', 'The TNC didn\'t start: no sound card is chosen', 'Dire Wolf needs the radio\'s sound card. Without one it would use the Windows default devices and <b>transmit into the PC speakers instead of the radio</b>, so CommsUnit doesn\'t start it. Choose the sound card under Radio and interface, then start the TNC.', '', 'Choose the sound card', () => { go('setup'); setTimeout(() => { try { CFM.reveal($('#rsPanel')); $('#rsPanel').scrollIntoView({block:'start'}); } catch(e){ QUIET(e); } }, 80); }); return; }
    if (ev.type === 'isStatus'){ ISF.onStatus(ev); return; }
    if (ev.type === 'object'){ OBJ.load(); return; }
    if (ev.type === 'isTx'){ isTxPacket(ev); return; }
    if (ev.type === 'isRelay'){ if (!ev.ok) toast('APRS-IS through ' + (ev.host || 'the services host') + ': ' + ev.err + '.', true); return; }
    if (ev.type === 'adsb'){ ADSB.onEvent(ev); return; }
    if (ev.type === 'acEmg'){ EMGLOG.onEvent(ev.rec); return; }
    if (ev.type === 'acSend'){ ACS.set(ev.list); return; }
    if (ev.type === 'groups'){ GRP.set(ev.state); return; }
    if (ev.type === 'net'){ if (ev.viaHost != null) NET.viaHost = ev.viaHost; NET.set(ev.online, ev.offline); if (ev.online && !ev.offline) MSG.tick(); NET.load(); return; }
    if (ev.type === 'objKill'){ try { MAP.killed(ev.name); } catch(e){ QUIET(e); } return; }
    if (ev.type === 'demo'){ DEMO.set(ev.state); return; }
    if (ev.type === 'demoLoop'){ if (DEMO.sim) DEMO.simView(); return; }
    if (ev.type === 'simCaption'){ if (DEMO.sim) DEMO.caption(ev); return; }
    if (ev.type === 'rline'){ if (DEMO.playing) try { tncLine(stripAnsi(ev.text), ev.s, ev.ts); } catch(e){ QUIET(e); } return; }
    if (ev.type === 'autoAnswer'){ toast('Answered '+({'?APRSP':'a position request','?APRST':'a path query','?APRS?':'a query list request','?VER':'a version query'}[ev.q]||ev.q)+' from '+ev.from+' ('+(ev.via==='rf'?'radio':'internet')+').'); return; }
    if (ev.type === 'adsbFeeds'){ if (ADSB.cfg) ADSB.cfg.feeds = ev.feeds; ADSB.feedStatus(ev.feeds); return; }
    if (ev.type === 'drones'){ DRONES.onEvent(ev); return; }
    if (ev.type === 'droneStatus'){ DRONES.status(ev); return; }
    if (ev.type === 'droneLoad'){ DRONES.loading(ev); return; }
    if (ev.type === 'ais'){ SHIPS.onEvent(ev); return; }
    if (ev.type === 'aton'){ ATON.onEvent(ev); return; }
    if (ev.type === 'aisStatus'){ SHIPS.status(ev); return; }
    if (ev.type === 'aisWeb'){ SHIPS.webStatus(ev.state, ev.detail); return; }
    if (ev.type === 'wx' || ev.type === 'wxStatus' || ev.type === 'wxStrike'){ clearTimeout(WXS.tm); WXS.tm = setTimeout(() => WXS.load(false), 500); if (ev.type === 'wxStrike') { clearTimeout(WX.ltgT); WX.ltgT = setTimeout(() => WX.ltgSpots && WX.ltgSpots(), 800); } return; }
    if (ev.type === 'digi'){ if (DG.d) { DG.d.digiCount++; DG.d.digiLast = Date.now(); DG.render(); } return; }
    if (ev.type === 'links'){ clearTimeout(LINK.t); LINK.t = setTimeout(() => { LINK.load(); LNKOBJ.load(); }, 300); return; }
    if (ev.type === 'linkObjs'){ TOAPRS.onList(ev); return; }
    if (ev.type === 'linkPairCode'){ LINK.showCode(ev); return; }
    if (ev.type === 'linkPairDone'){ LINK.hideCode(); return; }
    if (ev.type === 'rlevel'){ RAD.onLevel(ev.radio); return; }
    if (ev.type === 'rpkt'){ RAD.onPacket(ev); return; }
    if (ev.type === 'aprs2'){ ARAD.onPacket(ev); return; }
    if (ev.type === 'devices'){ CONN.devices(); return; }
    if (ev.type === 'gpsMoved'){ toast('The GPS is on ' + ev.port + ' now (it was on ' + ev.was + ').'); GPSF.load(); CONN.refresh(); return; }
    if (ev.type === 'conn' && 'ptt' in ev){ RAD.keyed(String(ev.key).split(':')[0], !!ev.ptt, ev.ts); return; }
    if (ev.type === 'conn'){ RAD.soon(); clearTimeout(CONN.t); CONN.t = setTimeout(() => CONN.refresh(), 300); return; }
    if (ev.type === 'varaData'){ CONN.onData(ev); return; }
    if (ev.type === 'toast'){ toast(ev.text); return; }
    if (ev.type === 'bulletin' || ev.type === 'bulletinSent'){ clearTimeout(BLN.t); BLN.t = setTimeout(() => BLN.load(), 400); return; }
    if (ev.type === 'sdrChanged'){ SDRUI.load(); return; }
    if (ev.type === 'adsbStatus'){ ADSB.status(ev); return; }
    const j = jobRec(ev.job, ev.tool);
    if (ev.type === 'start'){ j.cmd = ev.cmd; j.ts = ev.ts; j.auto = !!ev.auto; startHooks.forEach(f=>f(j)); }
    else if (ev.type === 'restart' || ev.type === 'restartGaveUp'){ restartHooks.forEach(f=>f(ev)); }
    else if (ev.type === 'is'){ ISF.onLine(ev.line, ev.ts); return; }
    else if (ev.type === 'link'){ MESH.onLine(ev.line, ev.ts, ev.via, ev.src, ev.vid); return; }
    else if (ev.type === 'chat'){ CHAT.onEntry(ev.entry); return; }
    else if (ev.type === 'chatAck'){ CHAT.onAck(ev.id, ev.by); return; }
    else if (ev.type === 'incDocs'){ ICAL.load(); return; }
    else if (ev.type === 'quakes'){ QUAKE.load(); return; }
    else if (ev.type === 'mapEvents'){ EVT.load(); return; }
    else if (ev.type === 'chatGroups'){ CHAT.onGroups(ev); return; }
    else if (ev.type === 'chatGone'){ CHAT.onGone(ev.ids); return; }
    else if (ev.type === 'heardBack'){ TOAPRS.onHeard(ev.name); return; }
    else if (ev.type === 'gateway'){ GW.onEvent(ev); return; }
    else if (ev.type === 'hostAct'){ HOSTCHIP.act(ev); return; }
    else if (ev.type === 'objLog'){ LOGV.onEntry(ev.entry); return; }
    else if (ev.type === 'hl'){ HL.onEntry(ev.entry, !!ev.remote); return; }
    else if (ev.type === 'service'){ WSVC.load(); return; }
    else if (ev.type === 'geofence'){ GEO.alert(ev.alert); return; }
    else if (ev.type === 'geofences'){ GEO.load(); return; }
    else if (ev.type === 'serviceRemoving'){ if (ev.error) WSVC.removing(ev.error); return; }
    else if (ev.type === 'update'){ UPD.onEvent(ev); return; }
    else if (ev.type === 'gokit'){ GOKIT.render(ev); return; }
    else if (ev.type === 'mappack'){ PACK.changed(); return; }
    else if (ev.type === 'restarting'){ UPD.restarting(ev.why); return; }
    else if (ev.type === 'moved'){ UPD.moved(ev.url); return; }
    else if (ev.type === 'addr'){ ADDRCFG.onEvent(ev); return; }
    else if (ev.type === 'tags'){ TAGS.load(); return; }
    else if (ev.type === 'ref'){ REF.onEvent(ev); return; }
    else if (ev.type === 'wlforms'){ WLF.onEvent(ev); return; }
    else if (ev.type === 'form'){ FORMS.onEvent(ev.form); return; }
    else if (ev.type === 'formGone'){ FORMS.onGone(ev.id); return; }
    else if (ev.type === 'agwLine'){ PT.onLine(ev.id, ev.line); return; }
    else if (ev.type === 'agwState'){ PT.onState(ev.state); return; }
    else if (ev.type === 'nc'){ NC.onEvent(ev); return; }
    else if (ev.type === 'objReq'){ OREQ.onEvent(ev); return; }
    else if (ev.type === 'objPub'){ OREQ.onPub(ev.pub); return; }
    else if (ev.type === 'tncBlocked'){ ERR.add('nosound', 'The TNC didn\'t start: no sound card is chosen', 'Dire Wolf needs the radio\'s sound card. Without one it would use the Windows default devices and <b>transmit into the PC speakers instead of the radio</b>, so CommsUnit doesn\'t start it. Choose the sound card under Radio and interface, then start the TNC.', '', 'Choose the sound card', () => { go('setup'); setTimeout(() => { try { CFM.reveal($('#rsPanel')); $('#rsPanel').scrollIntoView({block:'start'}); } catch(e){ QUIET(e); } }, 80); }); return; }
    else if (ev.type === 'isStatus'){ ISF.onStatus(ev); return; }
    else if (ev.type === 'object'){ OBJ.load(); return; }
    else if (ev.type === 'line'){
      const text = stripAnsi(ev.text);
      if (j.lines.length < 20000) j.lines.push(text);
      j.listeners.forEach(l => l.line && l.line(text, ev.s, ev.ts));
    }
    else if (ev.type === 'exit'){ j.done = true; j.code = ev.code; j.listeners.forEach(l => l.exit && l.exit(ev.code)); }
  };
  es.onerror = () => { es.close(); setTimeout(connectEvents, 1000); };
}

function listen(id, tool, l){
  const j = jobRec(id, tool);
  j.listeners.push(l);
  return j;
}

async function start(tool, args, opts={}){
  const r = await api('/api/run', {tool, args, stdin:opts.stdin||'', keepStdin:!!opts.keepStdin, cwd:opts.cwd||''});
  return r.job;
}

// Run a program to completion and return its output lines.
function runOnce(tool, args, stdin){
  return new Promise(async (resolve, reject) => {
    let id;
    try { id = await start(tool, args, {stdin}); } catch(e){ reject(e); return; }
    const j = jobRec(id, tool);
    if (j.done) { resolve({code:j.code, lines:j.lines}); return; }
    j.listeners.push({exit: code => resolve({code, lines:j.lines})});
  });
}

const parseArgs = s => { const out=[]; let cur='', q=false, any=false; for (const c of s){ if(c==='"'){q=!q;any=true;continue;} if(!q && /\s/.test(c)){ if(any||cur){out.push(cur);cur='';any=false;} continue;} cur+=c; } if(any||cur) out.push(cur); return out; };

/* ------------------------------------------------ navigation */
/* ---- 3.43: night mode. The moon button (or Ctrl+Shift+N) turns it on and off; Turn on at sunset follows the sun at the
   station's position. Remembered on this computer. */
const NIGHT = {
  auto: (() => { try { return localStorage.getItem('dws.nightAuto') === '1'; } catch(e){ return false; } })(),
  set(on, why){
    document.documentElement.classList.toggle('night', on);
    const b = $('#nightBtn'); if (b) { b.setAttribute('aria-pressed', on); b.title = (on ? 'Night mode is on' : 'Night mode: dim red, to keep your night vision') + (this.auto ? ' (follows sunset and sunrise)' : '') + ' (Ctrl+Shift+N)'; }
    try { localStorage.setItem('dws.night', on ? '1' : '0'); } catch(e){ QUIET(e); }
    const cb = $('#nightAuto'); if (cb) cb.checked = this.auto;
  },
  toggle(){ const on = !document.documentElement.classList.contains('night'); if (this.auto) { this.auto = false; try { localStorage.setItem('dws.nightAuto', '0'); } catch(e){ QUIET(e); } } this.set(on); toast(on ? 'Night mode on. Ctrl+Shift+N turns it off.' : 'Night mode off.'); },
  async follow(){
    if (!this.auto) return;
    try { if (!this.pos) this.pos = await api('/api/stationpos'); } catch(e){ return; }
    if (this.pos && this.pos.lat != null) { const n = isNight(+this.pos.lat, +this.pos.lon); if (n !== document.documentElement.classList.contains('night')) this.set(n); }
  },
  setAuto(on){ this.auto = on; try { localStorage.setItem('dws.nightAuto', on ? '1' : '0'); } catch(e){ QUIET(e); } this.pos = null; this.follow(); this.set(document.documentElement.classList.contains('night')); },
  init(){
    let on = false; try { on = localStorage.getItem('dws.night') === '1'; } catch(e){ QUIET(e); }
    this.set(on); this.follow(); setInterval(() => this.follow(), 60000);
    $('#nightBtn').addEventListener('click', () => this.toggle());
    $('#nightAuto').addEventListener('change', e => { this.setAuto(e.target.checked); toast(e.target.checked ? 'Night mode will follow sunset and sunrise.' : 'Night mode is up to you now.'); });
    document.addEventListener('keydown', e => { if (e.ctrlKey && e.shiftKey && (e.key === 'N' || e.key === 'n')) { e.preventDefault(); this.toggle(); } });
  }
};
/* ---- 3.44: the go-kit */
// 3.52.0: a map pack, for a map without internet
const PACK = {
  st:null, seen:null,
  look(){ try { const m = MAP.map, z = m && m.getSize(); if (!z || z.x < 50 || z.y < 50) return; const b = m.getBounds(); this.seen = [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()]; localStorage.setItem('dws.mapSeen', JSON.stringify(this.seen)); } catch(e){ QUIET(e); } },
  async load(){ try { this.st = await api('/api/mappack'); } catch(e){ return; } this.render(); },
  async changed(){ await this.load(); if (typeof MAP !== 'undefined' && MAP.tiles) MAP.tiles.redraw(); },
  render(){
    const s = this.st, el = $('#packState'); if (!s || !el) return;
    if (document.activeElement !== $('#packPath')) $('#packPath').value = s.path || '';
    $$('[name=packMode]').forEach(r => r.checked = r.value === (s.mode || ''));
    el.className = 'state' + (s.ok ? ' ok' : s.path ? ' bad' : '');
    el.textContent = s.ok ? ['Ready', s.name, (s.mb || 0).toLocaleString() + ' MB', s.kind === 'vector' ? 'drawn by CommsUnit, sharp at every zoom' : 'pictures, zoom ' + s.minZoom + ' to ' + s.maxZoom, s.credit].filter(Boolean).join(' · ') : s.path ? s.error || 'Can\'t be read.' : '';
    $('#packShow').hidden = !(s.ok && s.bounds); $('#packRemove').hidden = !s.path; this.command(); try { CFM.roll(); } catch(e){ QUIET(e); }
  },
  command(){
    const b = this.seen;   // 3.74.0: the map as it was last looked at. While another page is open the map has no size, so its own answer is one point.
    const d = new Date(Date.now() - 2 * 864e5), day = d.toISOString().slice(0, 10).replace(/-/g, ''), f = n => Math.max(-180, Math.min(180, n)).toFixed(4);
    const box = b ? b.map(f).join(',') : MY.lat != null ? [f(+MY.lon - .6), f(+MY.lat - .4), f(+MY.lon + .6), f(+MY.lat + .4)].join(',') : '-123.4,47.2,-122.0,48.1';
    $('#packArea').textContent = b ? 'This is for the area you last looked at on the Map page' + (MY.lat != null ? ', about ' + fmtDist(distKm(b[1], (b[0] + b[2]) / 2, b[3], (b[0] + b[2]) / 2)) + ' from top to bottom' : '') + '. For another area, move the map there and come back.' : 'This is for the area around your station. For another area, look at it on the Map page first.';
    $('#packCmd').textContent = '.\\pmtiles.exe extract https://build.protomaps.com/' + day + '.pmtiles my-area.pmtiles --bbox=' + box;
  },
  async save(path, mode){ try { this.st = await api('/api/mappack', {path, mode}); $('#packPath').blur(); this.render(); toast(path === '' ? 'The map pack isn\'t used any more. The file is still where it was.' : 'Saved.'); } catch(e){ const el = $('#packState'); el.className = 'state bad'; el.textContent = e.message; } }
};
try { const v = JSON.parse(localStorage.getItem('dws.mapSeen') || 'null'); if (Array.isArray(v) && v.length === 4 && v.every(Number.isFinite) && v[2] > v[0]) PACK.seen = v; } catch(e){ QUIET(e); }
document.addEventListener('click', async e => {
  const id = e.target.id;
  if (id === 'packSave') PACK.save($('#packPath').value.trim(), ($$('[name=packMode]').find(r => r.checked) || {}).value || '');
  else if (id === 'packRemove') PACK.save('', '');
  else if (id === 'packShow') { const b = PACK.st.bounds; go('map'); setTimeout(() => MAP.map && MAP.map.fitBounds([[b[1], b[0]], [b[3], b[2]]]), 150); }
  else if (id === 'packCopy') { try { await navigator.clipboard.writeText($('#packCmd').textContent); toast('Copied.'); } catch(x){ toast('Select the text and copy it.', true); } }
});
const GOKIT = {
  st:null,
  async load(){ try { this.render(await api('/api/gokit')); } catch(e){ QUIET(e); } },
  render(st){
    this.st = st; if (!$('#kitPanel')) return;
    if (document.activeElement !== $('#kitDir')) $('#kitDir').value = st.dir || '';
    $('#kitFree').textContent = st.portable ? 'This CommsUnit is running from a kit.' : st.free || '';
    $('#kitBuild').textContent = st.busy ? 'Building…' : (st.items || []).length ? 'Update the kit' : 'Build the kit';
    $('#kitBuild').disabled = !!st.busy; $('#kitOpen').hidden = !st.exists;
    $('#kitStep').textContent = st.busy ? st.step + '…' : st.error ? '⚠ ' + st.error : '';
    const mark = {ok:'✓', links:'↗', none:'•', missing:'⚠', failed:'⚠', blocked:'⚠'};
    $('#kitList').innerHTML = (st.items || []).length ? `<table class="kittable"><tbody>${st.items.map(i => `<tr class="${i.state}"><td class="km">${mark[i.state] || '•'}</td><td><b>${esc(i.name)}</b>${i.ver ? ` <span class="muted small">${esc(i.ver)}</span>` : ''}<div class="hint">${esc(i.note || '')}</div></td><td class="small muted" style="white-space:nowrap">${i.at ? new Date(i.at).toLocaleString([], {month:'short', day:'numeric', hour:'numeric', minute:'2-digit'}) : ''}</td><td>${i.path ? `<button class="btn sm" type="button" data-kitopen="${esc(i.path)}">Show</button>` : ''}</td></tr>`).join('')}</tbody></table>` : '';
  }
};
document.addEventListener('change', async e => { if (e.target.id !== 'kitDir') return; try { GOKIT.render(await api('/api/gokit', {action:'set', dir:e.target.value})); toast('The kit goes in ' + (e.target.value || '(nowhere yet)') + '.'); } catch(err){ toast(err.message, true); } });
document.addEventListener('click', async e => {
  const t = e.target.closest('#kitBuild, #kitOpen, [data-kitopen]'); if (!t) return;
  try {
    if (t.id === 'kitBuild') { if ($('#kitDir').value.trim() !== (GOKIT.st && GOKIT.st.dir || '')) await api('/api/gokit', {action:'set', dir:$('#kitDir').value}); GOKIT.render(await api('/api/gokit', {action:'build'})); }
    else await api('/api/gokit', {action:'open', path:t.dataset.kitopen || ''});
  } catch(err){ toast(err.message, true); }
});
function go(page, sure){
  if (page === 'wlforms') page = 'forms';
  const cur = $('section[data-page].on');
  if (cur && cur.dataset.page !== page && SAVE.unsavedOn(cur.dataset.page).length && !sure) { ASK.yes('You have unsaved changes on ' + (cur.dataset.title || 'this page') + '. Leave without saving them?', 'Leave without saving').then(y => { if (y) go(page, true); }); return; }
  if (cur && cur.dataset.page !== page) $$('.btn.save.dirty', cur).forEach(b => SAVE.dirty(b, false));
  $$('.nav').forEach(n => n.classList.toggle('on', n.dataset.go===page));
  $$('section[data-page]').forEach(s => s.classList.toggle('on', s.dataset.page===page));
  const s = $(`section[data-page="${page}"]`);
  $('#pageTitle').textContent = s.dataset.title; $('#pageSub').textContent = s.dataset.sub || '';
  $('#scroller').scrollTop = 0;
  try { localStorage.setItem('dws.page', page); } catch(e){ QUIET(e); }
  if (page==='setup' && typeof WLM !== 'undefined') WLM.settings();
  if (page==='setup') { if (!CF.loaded) CF.load(); loadDevices().then(loadAdapters); GOKIT.load(); PACK.load(); }
  if (page==='gpx') gxRefresh();
  if (page==='net') NET.load();
  if (page==='shares') SHR.load();
  if (page==='packet') api('/api/agw', {action:'open'}).then(() => PT.load(), QUIET);   // links to the radios, so the page can list them
  if (page==='setup') setTimeout(() => { CFM.init(); CFM.status(); }, 0);
  if (page==='heard') renderHeard();
  if (page==='chat') CHAT.open(CHAT.cur);
  if (page==='weather') WXS.load(true);
  if (page==='map') { MAP.show(); setTimeout(() => { WXS.badge(); OREQ.drawPending(); }, 300); }
  if (page==='incident') ICAL.load();
  if (page==='messages') MSG.render();
  if (page==='winlink') WLM.open(); else if (typeof WLM !== 'undefined' && WLM.cur) WLM.reading(false);
  if (page==='apps') renderApps();
  if (typeof NAVM !== 'undefined') NAVM.place();
}
// 3.60.0: your pages at the top, the rest under More. The star next to a page (Choose your pages) moves it.
const NAVM = {
  // 3.78.0: Personal use and Incident each keep their own pages at the top
  HOME:['map', 'messages', 'weather', 'station', 'setup'], DEF:['map', 'messages', 'winlink', 'chat', 'incident', 'forms', 'station', 'setup'], inc:false, pinsInc:null, pins:null, open:false, order:[], base:[], seq:null, held:null,
  init(){
    this.order = $$('#navAll .nav').map(b => { const w = document.createElement('div'); w.className = 'navrow'; const p = document.createElement('button'); p.type = 'button'; p.className = 'navpin'; p.dataset.navpin = b.dataset.go; b.before(w); w.append(b, p); w.draggable = true; return w; });
    this.base = this.order.map(w => this.id(w));
    try { const v = JSON.parse(localStorage.getItem('dws.nav') || 'null'); if (v && Array.isArray(v.pins)) this.pins = v.pins; if (v && Array.isArray(v.pinsInc)) this.pinsInc = v.pinsInc; this.inc = localStorage.getItem('dws.mode') === 'incident'; this.open = !!(v && v.open); if (v && Array.isArray(v.seq)) this.seq = v.seq;
      if (this.pins && this.pins.includes('wlforms')) { this.pins = this.pins.filter(x => x !== 'wlforms'); if (!this.pins.includes('forms')) this.pins.push('forms'); this.save(); } } catch(e){ QUIET(e); }   // 3.73.0: Winlink forms and ICS forms are one page, Forms
    $('#navMoreBtn').onclick = () => { this.open = !this.open; this.save(); this.place(); };
    $('.rail').addEventListener('click', e => { const p = e.target.closest('[data-navpin]'); if (!p) return; const id = p.dataset.navpin; this.pin(this.now().includes(id) ? this.now().filter(x => x !== id) : this.now().concat(id)); this.save(); this.place(); const b = $(`[data-navpin="${id}"]`); if (b) b.focus(); });
    this.moves(); this.place(); setInterval(() => this.dot(), 3000);
  },
  id(w){ return w.querySelector('.nav').dataset.go; },
  // 3.73.0: Demo Mode shows in the menu only when App behavior says so, or while one is running
  demo(on){ this.order.forEach(w => { if (this.id(w) === 'demo') w.hidden = !on && !(typeof DEMO !== 'undefined' && (DEMO.playing || DEMO.recording)); }); },
  // 3.68.0: your own order. Drag a page up or down (into or out of More too), or Alt and the up and down arrows.
  list(){   // every page in your order; one that's new in this version goes after the page it normally follows
    const l = (this.seq || []).filter((x, i, a) => this.base.includes(x) && a.indexOf(x) === i);
    if (!l.length) return this.usual();
    this.base.forEach((x, i) => { if (!l.includes(x)) l.splice(i ? l.indexOf(this.base[i - 1]) + 1 : 0, 0, x); });
    return l;
  },
  usual(){ const d = this.inc ? this.DEF : this.HOME; return d.concat(this.base.filter(x => !d.includes(x))); },
  pin(l){ if (this.inc) this.pinsInc = l; else this.pins = l; },
  move(id, to, after){   // next to the page "to", and in the same part of the menu
    if (id === to) return;
    const l = this.list().filter(x => x !== id), top = this.now().includes(to); l.splice(l.indexOf(to) + (after ? 1 : 0), 0, id);
    this.seq = l; if (top !== this.now().includes(id)) this.pin(top ? this.now().concat(id) : this.now().filter(x => x !== id));
    this.save(); this.place();
  },
  moves(){
    const rail = $('.rail'), clear = () => $$('.navrow.above, .navrow.below').forEach(x => x.classList.remove('above', 'below'));
    const at = e => { const w = e.target.closest('.navrow'); if (!w || !this.held) return null; const r = w.getBoundingClientRect(); return {w, after:e.clientY > r.top + r.height / 2}; };
    rail.addEventListener('dragstart', e => { const w = e.target.closest && e.target.closest('.navrow'); if (!w) return; this.held = this.id(w); e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', w.querySelector('.nav span').textContent); w.classList.add('held'); });
    rail.addEventListener('dragover', e => { const a = at(e); clear(); if (!a) return; e.preventDefault(); e.dataTransfer.dropEffect = 'move'; if (this.id(a.w) !== this.held) a.w.classList.add(a.after ? 'below' : 'above'); });
    rail.addEventListener('drop', e => { const a = at(e); if (!a) return; e.preventDefault(); this.move(this.held, this.id(a.w), a.after); });
    rail.addEventListener('dragend', () => { clear(); $$('.navrow.held').forEach(x => x.classList.remove('held')); this.held = null; });
    rail.addEventListener('keydown', e => {
      if (!e.altKey || !/^Arrow(Up|Down)$/.test(e.key)) return; const w = e.target.closest('.navrow'); if (!w) return; e.preventDefault();
      const up = e.key === 'ArrowUp', rows = [...w.parentNode.children].filter(x => x.offsetParent), n = rows[rows.indexOf(w) + (up ? -1 : 1)], f = document.activeElement;
      if (n) { this.move(this.id(w), this.id(n), !up); f.focus(); }
    });
    $('#navReset').onclick = () => { this.seq = null; this.save(); this.place(); $('#navMoreBtn').focus(); };
  },
  now(){ return this.inc ? this.pinsInc || this.DEF : this.pins || this.HOME; },
  save(){ try { localStorage.setItem('dws.nav', JSON.stringify({pins:this.pins, pinsInc:this.pinsInc, open:this.open, seq:this.seq})); } catch(e){ QUIET(e); } },
  place(){
    const pins = this.now(), cur = ($('section[data-page].on') || {dataset:{}}).dataset.page;
    const l = this.list(); this.order.sort((a, b) => l.indexOf(this.id(a)) - l.indexOf(this.id(b)));
    this.order.forEach(w => { const id = w.querySelector('.nav').dataset.go, on = pins.includes(id), p = w.querySelector('.navpin'), t = w.querySelector('.nav span').textContent; $(on || (id === cur && !this.open) ? '#navMain' : '#navMore').appendChild(w);   // the page you're on always shows
      p.textContent = on ? '★' : '☆'; p.setAttribute('aria-pressed', String(on)); p.title = on ? 'Move ' + t + ' to More' : 'Keep ' + t + ' at the top'; p.setAttribute('aria-label', p.title); });
    $('#navTip').hidden = !this.open; $('#navReset').hidden = l.join() === this.usual().join();
    $('#navMore').hidden = !this.open; $('.rail').classList.toggle('stars', this.open);   // 3.62.3: the stars show whenever More is open
    $('#navMoreBtn').setAttribute('aria-expanded', String(this.open)); this.dot();
  },
  // something waiting on a page that's folded away
  dot(){ $('#dotMore').classList.toggle('show', !this.open && $$('#navMore .badge, #navMore .dot').some(x => getComputedStyle(x).display !== 'none' && (x.classList.contains('dot') || x.textContent.trim() !== '0'))); }
};
NAVM.init();
$$('.nav[data-go]').forEach(n => n.onclick = () => go(n.dataset.go));

/* ------------------------------------------------ pickers and links */
document.addEventListener('click', async e => {
  const b = e.target.closest('[data-pick]');
  if (b){
    const target = $('#'+b.dataset.target);
    try {
      const r = await api('/api/pick', {kind:b.dataset.pick, filter:b.dataset.filter||'', initial:target.value});
      if (r.unsupported) { toast('Type the path in the box.'); return; }
      if (r.path) { target.value = r.path; target.dispatchEvent(new Event('change')); }
    } catch(err){ toast(err.message, true); }
  }
  const u = e.target.closest('[data-url]');
  if (u) openThing(u.dataset.url);
});
async function openThing(target, reveal){
  // 3.24: on a Windows service (or a PC with no default browser) CommsUnit can't open the page: this window does
  const web = /^https?:\/\//i.test(target); let w = null;
  try { const r = await api('/api/open', {target, reveal:!!reveal}); if (r && r.inPage) { w = window.open(target, '_blank', 'noopener'); if (!w) toast('Your browser blocked the new window. Allow pop-ups for CommsUnit, or open ' + target, true); } else if (r && r.viaTray) toast('Opening it on your desktop through the CommsUnit tray icon.'); }
  catch(e){ if (web) { window.open(target, '_blank', 'noopener'); return; } toast(e.message, true); }
}

/* ------------------------------------------------ APRS symbols & helpers */
const SYMBOLS = [['/-','House','🏠'],['/>','Car','🚗'],['/j','Jeep','🚙'],['/k','Truck','🛻'],['/v','Van','🚐'],['/<','Motorcycle','🏍️'],['/b','Bicycle','🚲'],['/[','Person walking','🚶'],['/s','Boat','⛵'],['/R','RV','🚌'],['/O','Balloon','🎈'],['/\'','Small aircraft','✈️'],['/r','Antenna','📡'],['/#','Digipeater','🔁'],['R&','IGate, receive only','🌐'],['I&','IGate, two way','🌐'],['/_','Weather station','🌦️'],['/y','Yagi antenna at home','📶'],['/E','Event (eyeball)','👁️'],['/+','Red Cross','➕'],['/a','Ambulance','🚑'],['/f','Fire truck','🚒'],['/U','Bus','🚌'],['/;','Campground','⛺'],['/$','Phone','📱'],['/n','Node','🔷']];
function fillSymbols(sel){ sel.innerHTML = SYMBOLS.map(([c,n,i]) => `<option value="${esc(c)}">${i}  ${esc(n)}</option>`).join(''); }
fillSymbols($('#stSym')); fillSymbols($('#bSym')); fillSymbols($('#wSym'));
const symIcon = c => (SYMBOLS.find(x => x[0]===c) || [,,''])[2];

function parseCoord(s, isLat){
  s = String(s||'').trim().toUpperCase(); if (!s) return NaN;
  let sign = 1;
  if (/[SW]/.test(s)) sign = -1;
  s = s.replace(/[NSEW]/g,' ').replace(/[°º'"′″]/g,' ').trim();
  const p = s.split(/[\s,]+/).filter(Boolean).map(Number);
  if (p.some(isNaN)) return NaN;
  let v = Math.abs(p[0]) + (p[1]||0)/60 + (p[2]||0)/3600;
  if (p[0] < 0) sign = -1;
  v *= sign;
  if (isLat ? Math.abs(v) > 90 : Math.abs(v) > 180) return NaN;
  return v;
}
function aprsLat(v){ const h=v<0?'S':'N'; v=Math.abs(v); const d=Math.floor(v); const m=(v-d)*60; return String(d).padStart(2,'0')+m.toFixed(2).padStart(5,'0')+h; }
function aprsLon(v){ const h=v<0?'W':'E'; v=Math.abs(v); const d=Math.floor(v); const m=(v-d)*60; return String(d).padStart(3,'0')+m.toFixed(2).padStart(5,'0')+h; }
function passcode(call){
  call = String(call||'').toUpperCase().split('-')[0];
  let h = 0x73e2;
  for (let i=0;i<call.length;i+=2){ h ^= call.charCodeAt(i)<<8; if (i+1<call.length) h ^= call.charCodeAt(i+1); }
  return h & 0x7fff;
}
const fmtTime = ts => new Date(ts||Date.now()).toLocaleTimeString([], {hour:'2-digit',minute:'2-digit',second:'2-digit'});
function ago(ts){ const s=Math.round((Date.now()-ts)/1000); if(s<60) return s+' s ago'; if(s<3600) return Math.floor(s/60)+' min ago'; return Math.floor(s/3600)+' h '+Math.floor(s%3600/60)+' min ago'; }

/* ================================================ STATION / TNC */
const TNC = { exitWaiters:[], txWatch:[], job:null, running:false, started:0, mycall:'', kissPort:8001, agwPort:8000, packets:[], heard:{}, rx:0, tx:0,
  devIn:[], devOut:[], facts:{}, cur:null, pendingLevel:null, devMode:null, paused:false, filter:'' };

const DEBUG = [['a','AGW client traffic'],['k','KISS serial clients'],['n','KISS network clients'],['o','PTT and DCD'],['i','IGate'],['g','GPS'],['t','Tracker beacon'],['m','Heard station list'],['f','Packet filtering'],['p','Packets as hex']];
$('#optDebug').innerHTML = DEBUG.map(([k,n]) => `<label class="check small"><input type="checkbox" value="${k}"> ${esc(n)}</label>`).join('');

// 3.64.0: the radios on this station: one receive level for each, one color for each in Traffic and on the meters, and which one is
// transmitting. The host measures and adjusts (RadioLevels in src/host/RadioFeed.cs), so it works with the window closed.
const RAD = {
  list:[], conns:[], aprsName:'APRS radio', aprsRadio:'', kiss:false, open:{}, sel:'all', t:null, loaded:false,
  COLORS:['#C39BFF', '#F0B03C', '#FF8FB1', '#5AA9FF', '#45D0B0', '#E8894A'],
  color(id){ return id === 'aprs' ? '#69BE28' : id === 'net' ? '#62C6D3' : this.COLORS[Math.max(0, this.conns.findIndex(c => c.id === id)) % this.COLORS.length]; },
  name(id){ return id === 'aprs' ? this.aprsName : id === 'net' ? 'Internet and links' : (this.conns.find(c => c.id === id) || {}).name || 'A removed radio'; },
  of(p){ return p.rad || (p.inet || p.lnk || p.dir === 'ig' ? 'net' : 'aprs'); },
  many(){ return this.conns.some(c => c.packet); },
  soon(){ clearTimeout(this.t); this.t = setTimeout(() => this.load(), 500); },
  async load(){
    const n = this.loadN = (this.loadN || 0) + 1; let r; try { r = await api('/api/radios'); } catch(e){ QUIET(e); return; } if (n !== this.loadN) return;
    let old = null; try { old = localStorage.getItem('dws.autoLevel'); } catch(e){ QUIET(e); }
    if (old != null) { try { localStorage.removeItem('dws.autoLevel'); } catch(e){ QUIET(e); } if (old === '0') { try { r = await api('/api/radios', {id:'aprs', auto:false}); } catch(e){ QUIET(e); } } }   // the choice made before 3.64
    this.take(r);
  },
  take(r){
    const was = this.conns.map(c => c.id + c.name + c.packet).join() + this.aprsName; ARAD.soon();
    this.list = r.radios || []; this.conns = r.conns || []; this.aprsName = r.aprsName || 'APRS radio'; this.aprsRadio = r.aprsRadio || ''; this.kiss = !!r.kiss;
    if (this.sel !== 'all' && this.sel !== 'aprs' && this.sel !== 'net' && !this.conns.some(c => c.id === this.sel && c.packet)) this.sel = 'all';
    this.render(); if (!this.loaded || was !== this.conns.map(c => c.id + c.name + c.packet).join() + this.aprsName) rerenderTraffic(); this.loaded = true;
  },
  onLevel(r){
    const x = this.list.find(y => y.id === r.id); if (!x) { this.soon(); return; }
    const note = x.note !== r.note; Object.assign(x, r); this.render(); if (note) this.soon();   // the Windows level moved: read it again
  },
  demo(level, who){ const x = this.list.find(y => y.id === 'aprs'); if (x) { x.level = level; x.typ = -1; x.who = who; this.render(); } },
  verdict(r){
    if (r.level < 0) { const c = this.conns.find(y => y.id === r.id); return c && !c.packet ? ['Opens when needed', ''] : ['Waiting for a packet', '']; }
    if (r.typ < 0) return ['Listening…', ''];
    return r.typ > 85 ? ['⚠ Too loud', 'bad'] : r.typ < 25 ? ['⚠ Too quiet', 'bad'] : ['Good', 'good'];
  },
  tip(r){
    if (r.level < 0 || r.typ <= 85) return '';
    const id = r.id === 'aprs' ? this.aprsRadio : (this.conns.find(c => c.id === r.id) || {}).radio, P = PROFILE(id), low = r.limit || (r.rec != null && r.rec <= 1);
    if (!low && r.auto && id !== 'd878') return '';
    return `<div class="rtip"><b>Turn ${P && P.type !== 'other' && id !== 'ht' && id !== 'mobile' ? 'the ' + esc(P.short) : 'the radio'}'s volume down${id === 'd878' ? ' to only 1 bar' : ''}.</b> ${low ? 'Windows is already at its lowest recording level.' : r.auto ? 'CommsUnit is lowering the Windows recording level too.' : ''}</div>`;
  },
  render(){
    const box = $('#rxRows'); if (!box) return; $('#rxMeter').hidden = !this.list.length;
    const at = document.activeElement && box.contains(document.activeElement) ? document.activeElement.id : '';
    box.innerHTML = this.list.map(r => {
      const [v, k] = this.verdict(r), o = !!this.open[r.id], n = Math.min(40, Math.round(r.level / 2.5));
      return `<div class="rrow${r.level < 0 ? ' idle' : ''}" data-rad="${esc(r.id)}" style="--c:${this.color(r.id)}"><button type="button" class="rh" id="rh_${esc(r.id)}" aria-expanded="${o}"><i class="dot"></i><span class="n">${esc(this.name(r.id))}</span><span class="q ${k}">${v}</span><span class="v">${r.level < 0 ? '--' : r.level}</span><span class="a" aria-hidden="true">${o ? '▾' : '▸'}</span></button>
        <div class="segs" aria-hidden="true">${Array.from({length:40}, (_, i) => `<i class="${i >= 12 && i < 28 ? 'zone' : ''}${i < n ? ' lit' : ''}${i < n && i >= 34 ? ' hot' : ''}"></i>`).join('')}</div>${this.tip(r)}
        ${o ? `<div class="rmore"><span class="small muted">${r.level < 0 ? (v === 'Opens when needed' ? 'VARA shows its own receive level while it\'s open.' : 'Nothing heard yet.') : 'Last packet from ' + esc(r.who) + (r.typ >= 0 ? '. Typical level ' + r.typ + '.' : '.')}</span>
          ${r.dev ? `<label class="check small"><input type="checkbox" id="ra_${esc(r.id)}" data-nosave${r.auto ? ' checked' : ''}> Adjust the Windows recording level for me</label>
          <div class="lv"><span class="small muted">${r.rec != null ? 'Windows recording level ' + r.rec + '%' : ''}</span><button type="button" class="btn sm" id="rd_${esc(r.id)}" title="Turn the Windows recording level down 3 dB" aria-label="${esc(this.name(r.id))}: recording level down">−</button><button type="button" class="btn sm" id="ru_${esc(r.id)}" title="Turn the Windows recording level up 3 dB" aria-label="${esc(this.name(r.id))}: recording level up">+</button></div>` : ''}
          ${r.note ? `<span class="small muted">${esc(r.note)}</span>` : ''}</div>` : ''}</div>`; }).join('');
    if (at && $('#' + CSS.escape(at))) $('#' + CSS.escape(at)).focus({preventScroll:true});
  },
  // ---- Traffic: All, each radio that hears packets, and what came over the internet
  chips(){
    const b = $('#trRadios'); if (!b) return; b.hidden = !this.many(); if (b.hidden) { this.sel = 'all'; return; }
    const n = {}; TNC.packets.forEach(p => { const k = this.of(p); n[k] = (n[k] || 0) + 1; });
    b.innerHTML = [['all', 'All', TNC.packets.length]].concat(['aprs'].concat(this.conns.filter(c => c.packet).map(c => c.id), 'net').map(id => [id, this.name(id), n[id] || 0])).map(([id, nm, k]) => `<button type="button" data-rsel="${esc(id)}" aria-pressed="${this.sel === id}"${id === 'all' ? '' : ` style="--c:${this.color(id)}"`}>${id === 'all' ? '' : '<i></i>'}${esc(nm)} <span>${k}</span></button>`).join('');
  },
  chipsSoon(){ if (!this.ct) this.ct = setTimeout(() => { this.ct = null; const f = document.activeElement && document.activeElement.dataset.rsel; this.chips(); if (f) { const x = $(`[data-rsel="${CSS.escape(f)}"]`); if (x) x.focus({preventScroll:true}); } }, 250); },
  onPacket(ev){
    const m = /^([^>]+)>([^:]+):([\s\S]*)$/.exec(ev.line || ''); if (!m) return;
    const p = {rad:ev.conn, dir:ev.tx ? 'tx' : 'rx', ts:ev.ts || Date.now(), src:m[1].replace(/\*$/, ''), dst:m[2].split(',')[0], raw:ev.line, info:m[3], level:ev.level >= 0 ? ev.level : null, desc:[], warn:[], kind:''};
    TNC.packets.unshift(p); if (TNC.packets.length > 1500) TNC.packets.pop(); if (!TNC.paused) prependPacket(p); this.chipsSoon();
  },
  // ---- which radio is transmitting: its TX chip is solid red
  key:{}, kt:{},
  keyed(id, on, ts){
    if (ts && Date.now() - ts > 15000) return;   // an old event, replayed
    clearTimeout(this.kt[id]); this.key[id] = on; if (on) this.kt[id] = setTimeout(() => this.keyed(id, false), 60000);
    $$(`[data-txof="${CSS.escape(id)}"]`).forEach(e => { e.classList.toggle('key', on); e.title = on ? 'Transmitting now' : 'Can transmit'; });
  },
  pulse(id, ms, ts){ if (ts && Date.now() - ts > 15000) return; this.keyed(id, true); clearTimeout(this.kt[id]); this.kt[id] = setTimeout(() => this.keyed(id, false), ms); }
};
$('#rxRows').addEventListener('click', async e => {
  const b = e.target.closest('button'), id = b && b.closest('[data-rad]').dataset.rad; if (!b) return;
  if (b.classList.contains('rh')) { RAD.open[id] = !RAD.open[id]; RAD.render(); return; }
  try { RAD.take(await api('/api/radios', {id, delta:b.id.startsWith('rd_') ? -3 : 3})); } catch(x){ toast(x.message, true); }
});
$('#rxRows').addEventListener('change', async e => { const id = e.target.closest('[data-rad]').dataset.rad; try { RAD.take(await api('/api/radios', {id, auto:e.target.checked})); } catch(x){ toast(x.message, true); } });
$('#trRadios').addEventListener('click', e => { const b = e.target.closest('[data-rsel]'); if (!b) return; RAD.sel = b.dataset.rsel; rerenderTraffic(); const x = $(`[data-rsel="${CSS.escape(RAD.sel)}"]`); if (x) x.focus({preventScroll:true}); });

// The setup guide's own level
function setMeter(level){
  if (!$('#wLevel')) return;
  $('#wLevel').textContent = level; $('#wLevelNote').textContent = level<30 ? 'Low: turn the radio volume or Windows recording level up' : level<=70 ? 'Good level' : 'Too high: turn it down'; $('#wLevel').style.color = level>=30&&level<=70 ? 'var(--green)' : 'var(--amber)';
}

function setRunning(on){
  TNC.running = on;
  $('#tncToggle').classList.toggle('running', on);
  $('#tncBtnLabel').textContent = on ? 'Stop TNC' : 'Start TNC';
  const kt = typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss' ? 'the KISS TNC on ' + KTNC.cfg.com : null;
  $('#tncBtnSub').textContent = kt ? (on ? 'Running ' : 'Uses ') + kt : on ? 'Running with '+(TNC.conf||'direwolf.conf') : 'Uses '+($('#optConf').value||'direwolf.conf');
  $('#chipTnc').className = 'chip'+(on?' run':'');
  $('#chipTnc span').textContent = on ? 'TNC running' : 'TNC stopped'; $('#chipTnc').title = on ? 'Stop the TNC' : 'Start the TNC';
  $('#sendOff').style.display = on ? 'none' : '';
  $('#cfRestart').style.display = on && CF.savedSinceStart ? '' : 'none';
  renderFacts(); RAD.soon(); if (!on) RAD.keyed('aprs', false);
  if (typeof CONN !== 'undefined' && $('#connPanel').offsetParent) CONN.render();
}

function renderFacts(){
  const f = TNC.facts, rows = [];
  rows.push(['Status', TNC.running ? 'Running' : (TNC.exitNote || 'Stopped')]);
  if (f.input) rows.push(['Receive audio', f.input]);
  if (f.output) rows.push(['Transmit audio', f.output]);
  (f.channels||[]).forEach(c => rows.push(['Channel '+c[0], c[1]]));
  if (f.kiss) rows.push(['KISS TCP port', f.kiss]);
  if (f.agw) rows.push(['AGW port', f.agw]);
  if (f.ptt) rows.push(['Push to talk', f.ptt]);
  if (f.igate) rows.push(['IGate', f.igate]);
  if (f.rate) rows.push(['Sample rate', f.rate]);
  $('#tncFacts').innerHTML = rows.map(r => `<dt>${esc(r[0])}</dt><dd>${esc(r[1])}</dd>`).join('');
}

$('#tncToggle').onclick = async () => { if (TNC.running && TNC.job) stopTnc(); else startTnc(); };
$('#chipTnc').onclick = () => $('#tncToggle').click();   // the chip at the top starts and stops it too
async function stopTnc(){
  if (!TNC.running || !TNC.job) return;
  TNC.stopping = true;
  const done = new Promise(r => TNC.exitWaiters.push(r));
  await api('/api/stop', {job:TNC.job}).catch(e=>toast(e.message,true));
  await Promise.race([done, new Promise(r => setTimeout(r, 6000))]);
}
async function restartTnc(){ await stopTnc(); await new Promise(r => setTimeout(r, 400)); return startTnc(); }
async function startTnc(){
  if (TNC.running) return;
  const args = ['-t','0'];
  const conf = $('#optConf').value; if (conf) args.push('-c', conf);
  args.push('-a', $('#optStats').value);
  const dbg = $$('#optDebug input:checked').map(i=>i.value).join(''); if (dbg) args.push('-d'+dbg);
  const q = ($('#optQh').checked?'h':'')+($('#optQd').checked?'d':''); if (q) args.push('-q'+q);
  if ($('#optLog').checked){ const d=$('#optLogDir').value.trim()||'logs'; try{ await api('/api/mkdir',{path:d}); }catch(e){ QUIET(e); } args.push('-l', d); }
  args.push(...parseArgs($('#optExtra').value));
  saveOpts();
  try { await start('direwolf', args); } catch(e){ toast(e.message, true); }
}
// Wait until the TNC is up and listening for clients. Resolves 'ready', 'exited' (it stopped; the cards say why),
// or 'slow' (still running but hasn't opened its ports yet).
function tncReady(ms){
  const t0 = Date.now(), starts0 = TNC.starts || 0, wasRunning = TNC.running;
  const ready = () => TNC.running && TNC.job && (TNC.facts.kiss || (jobs[TNC.job]?.lines || []).some(l => /Ready to accept KISS TCP/i.test(l)));
  return new Promise(res => {
    const iv = setInterval(() => {
      if (ready()) { clearInterval(iv); if (!TNC.facts.kiss) TNC.facts.kiss = String(TNC.kissPort || 8001); res('ready'); return; }
      const started = (TNC.starts || 0) > starts0 || wasRunning;
      if (started && !TNC.running && TNC.lastExit && TNC.lastExit.at >= t0) { clearInterval(iv); res('exited'); return; }
      if (Date.now() - t0 > ms) { clearInterval(iv); res(TNC.running ? 'slow' : 'exited'); }
    }, 200);
  });
}
// Short plain-English reason for a failed start, for places that aren't the Station page.
function startProblem(){
  const card = $('#errCards .errcard b');
  if (card) return card.textContent + '.';
  const lines = TNC.lastExit && jobs[TNC.lastExit.job] ? jobs[TNC.lastExit.job].lines.filter(l => l.trim()) : [];
  return lines.length ? 'Dire Wolf\'s last words: "' + lines.slice(-2).join(' ') + '"' : 'Dire Wolf stopped without saying why.';
}

startHooks.push(j => {
  if (j.tool !== 'direwolf' || TNC.job === j.id) return;
  // Calibration runs (-x) are handled separately.
  if (/\s-x[amsp]?\d*(\s|$)/.test(' '+(j.cmd||'').split(' ').slice(1).join(' ')+' ')) return;
  const m = /-c\s+("([^"]+)"|(\S+))/.exec(j.cmd||'');
  TNC.conf = m ? (m[2]||m[3]) : 'direwolf.conf';
  TNC.job = j.id; TNC.started = j.ts || Date.now(); TNC.facts = {}; TNC.exitNote = null; TNC.devMode = null;
  CF.savedSinceStart = false;
  ERR.clear();
  if (j.auto && TNC.restart) {
    TNC.restart.count++;
    if (typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss')
      ERR.add('restarted', 'The KISS TNC stopped and was restarted', 'CommsUnit has started it again '+TNC.restart.count+(TNC.restart.count===1?' time':' times')+' since '+fmtTime(TNC.restart.since)+'. Check the TNC is plugged in and powered, and that no other program has its COM port.', '', 'Open TNC settings', () => { go('setup'); setTimeout(() => { const p = $('#tncPanel'); if (p) p.scrollIntoView({block:'start'}); }, 50); });
    else ERR.add('restarted', 'Dire Wolf lost the sound card and was restarted',
      'It has restarted itself '+TNC.restart.count+(TNC.restart.count===1?' time':' times')+' since '+fmtTime(TNC.restart.since)+'. '+AUDIO_LOST_WHY, TNC.restart.last||'', 'Show Dire Wolf\'s log', openDwLog);
  } else if (!j.auto) TNC.restart = null;
  conLine('— '+fmtTime(j.ts)+'  '+j.cmd+(j.auto?'   (automatic restart)':''), 'l-cmd');
  setRunning(true);
  TNC.starts = (TNC.starts||0) + 1;
  listen(j.id, 'direwolf', {line: tncLine, exit: code => {
    TNC.lastExit = {job:j.id, code, at:Date.now()};
    if (TNC.job !== j.id) { TNC.exitWaiters.splice(0).forEach(f => f()); return; }   // an older run finishing late
    finishPacket();
    TNC.job = null; KSEND.job = null;
    const asked = TNC.stopping; TNC.stopping = false; TNC.facts.kiss = null;
    TNC.exitNote = code===0 || asked ? 'Stopped' : 'Stopped unexpectedly (exit code '+code+'). See the console.';
    conLine('— '+(KTNC.cfg && KTNC.cfg.type === 'kiss' ? 'KISS TNC' : 'Dire Wolf')+' stopped'+(code && !asked?' with exit code '+code:''), code && !asked?'l-err':'l-dim');
    if (code && !asked && !ERR.count()) ERR.add('exit', 'Dire Wolf stopped unexpectedly', 'It exited with code '+code+'. The console at the bottom of this page shows the last thing it said.', '', null, null);
    TNC.exitWaiters.splice(0).forEach(f => f());
    setRunning(false);
  }});
});

const AUDIO_LOST_WHY = 'Dire Wolf quits when the sound card goes silent for 2 seconds, which happens when a USB interface drops out for a moment. '
  + 'If it happens while transmitting, RF is getting into the USB or audio cable: put clip-on ferrites on the USB cable at both ends and on the radio cable, '
  + 'move the antenna or coax away from the computer, try lower power, and plug the interface straight into the computer rather than a hub.';
function openDwLog(){ if (APPSET.dwLog) openThing(APPSET.dwLog, true); else toast('The log is in the CommsUnit folder under your AppData\\Local folder.'); }
restartHooks.push(ev => {
  if (ev.type === 'restartGaveUp') {
    TNC.exitNote = 'Stopped. Automatic restarts kept failing.';
    renderFacts();
    conLine('— Gave up restarting Dire Wolf. It kept stopping right after starting.', 'l-err');
    ERR.add('restartFail', 'Dire Wolf keeps stopping, so automatic restarts have paused',
      'It stopped again within 20 seconds of each restart. The radio or interface may be unplugged or turned off. Check it, then press Start. '+AUDIO_LOST_WHY,
      ev.last||'', 'Check the sound card', () => { go('setup'); setTimeout(() => $('#rsPanel').scrollIntoView({block:'start'}), 50); });
    return;
  }
  if (!TNC.restart) TNC.restart = {count:0, since:ev.ts};
  TNC.restart.last = ev.last;
  TNC.exitNote = 'Lost the sound card. Restarting in '+ev.in+' seconds…';
  renderFacts();
  conLine('— Restarting Dire Wolf in '+ev.in+' seconds'+(ev.attempt>1?' (try '+ev.attempt+')':''), 'l-dim');
});

// ---- console
const con = $('#console');
let conCount = 0;
function conLine(text, cls){
  const d = document.createElement('div'); d.textContent = text || ' '; if (cls) d.className = cls;
  con.appendChild(d);
  if (++conCount > 4000){ con.removeChild(con.firstChild); conCount--; }
  if ($('#conFollow').checked) con.scrollTop = con.scrollHeight;
}
$('#conClear').onclick = () => { con.innerHTML=''; conCount=0; };
$('#conCopy').onclick = () => { navigator.clipboard.writeText(con.innerText).then(()=>toast('Console copied')); };

function lineClass(t){
  if (/error|could not|can't|cannot|failed|unable|not found|invalid/i.test(t)) return 'l-err';
  if (/obsolete|looks like|tell the sender|help to improve|not configured|warning|ignore this/i.test(t)) return 'l-warn';
  if (/^\[[^\]]*(ig)[^\]]*\]/i.test(t)) return 'l-ig';
  if (/^\[\d+[LHR]|^\[[^\]]*>[^\]]*\]/.test(t)) return 'l-tx';
  if (/^\[\d+(\.\d+)?\]/.test(t)) return 'l-rx';
  if (/audio level =|receive audio level/.test(t)) return 'l-dim';
  if (/^Ready to accept/.test(t)) return 'l-ok';
  return '';
}

// ---- parser for direwolf output
const HDR = /^\[([^\]]+)\]\s+(?:\d\d:\d\d:\d\d\s+)?([A-Z0-9\-]+\*?)>([^:]+):(.*)$/i;
let finishTimer = null;
function tncLine(text, stream, ts){
  if (/^\s*(DCD|CON)\s+\d+\s*=\s*[01]\s*$/.test(text)) return;
  { const k = /^\s*PTT\s+\d+\s*=\s*([01])\s*$/.exec(text); if (k) RAD.keyed('aprs', k[1] === '1', ts || Date.now()); }
  // In the pseudo console Windows adds a blank line between most lines, so blank lines can't mark
  // the end of a packet. Show at most one in a row, and let the timer or the next packet end it.
  if (text.trim()==='') { if (TNC.lastBlank) return; TNC.lastBlank = true; conLine('', 'l-dim'); return; }
  TNC.lastBlank = false;
  conLine(text, /^\s*PTT\s+\d+\s*=/.test(text) ? 'l-dim' : /^CommsUnit: CAT/.test(text) && !/couldn't/.test(text) ? 'l-ok' : lineClass(text));
  try { ERR.check(text); } catch(e){ QUIET(e); }
  clearTimeout(finishTimer); finishTimer = setTimeout(finishPacket, 600);
  let m;
  // device lists
  if (/^Available audio input devices/i.test(text)) { TNC.devMode='in'; TNC.devIn=[]; return; }
  if (/^Available audio output devices/i.test(text)) { TNC.devMode='out'; TNC.devOut=[]; return; }
  if (TNC.devMode && (m = /^\s*(\*?)\s*(\*?)\s*(\d+):\s+(.*?)\s*(\(channel[^)]*\))?\s*$/i.exec(text))) {
    (TNC.devMode==='in'?TNC.devIn:TNC.devOut).push({num:m[3], name:m[4].trim(), sel:!!(m[1]||m[2]), note:m[5]||''});
    saveDevices(); RAD.soon(); return;
  }
  if (TNC.devMode && !/^\s*\*?\s*\*?\s*\d+:/.test(text)) TNC.devMode = null;

  if ((m = /^Audio input device for receive:\s*(.*)$/i.exec(text))) { TNC.facts.input = m[1]; renderFacts(); }
  else if ((m = /^Audio out device for transmit:\s*(.*)$/i.exec(text))) { TNC.facts.output = m[1]; renderFacts(); }
  else if ((m = /^Channel (\d+):\s*(.*)$/.exec(text))) { (TNC.facts.channels = TNC.facts.channels||[]).push([m[1], m[2].replace(/,\s*\d+ sample rate\.?$/,'').replace(/\.$/,'')]); renderFacts(); }
  else if ((m = /Ready to accept KISS TCP client.* on port (\d+)/i.exec(text))) { TNC.kissPort = +m[1]; TNC.facts.kiss = m[1]; renderFacts(); }
  else if ((m = /Ready to accept AGW client.* on port (\d+)/i.exec(text))) { TNC.agwPort = +m[1]; TNC.facts.agw = m[1]; renderFacts(); }
  else if ((m = /^Note: PTT not configured/i.exec(text))) { TNC.facts.ptt = 'Not configured (VOX)'; renderFacts(); }
  else if ((m = /^Using (.*) for PTT/i.exec(text))) { TNC.facts.ptt = m[1]; renderFacts(); }
  else if ((m = /^Now connected to IGate server (.*)$/i.exec(text))) { TNC.facts.igate = 'Connected to '+m[1]; renderFacts(); }
  else if ((m = /Sample rate approx\.\s*([\d.]+\s*k)/i.exec(text))) { TNC.facts.rate = m[1]+'Hz'; renderFacts(); }

  // "receive audio level CH0 n" averages the whole period, silence included, so it isn't a packet level.

  // heard line: "N7ABC audio level = 50(14/14)   _||||__"
  if ((m = /^(Digipeater\s+)?([A-Z0-9\-]+)(?:\s+\(probably ([A-Z0-9\-]+)\))?\s+audio level = (\d+)\((\d+)\/(\d+)\)/i.exec(text))) {   // 3.74.0: with "Digipeater WIDE2 (probably BALDI)" too
    finishPacket();
    TNC.pendingLevel = {call:m[3] || m[2], digi:!!m[1], level:+m[4]};
    setMeter(+m[4]); if (typeof DEMO !== 'undefined' && DEMO.playing) RAD.demo(+m[4], m[2]);
    return;
  }
  if ((m = HDR.exec(text))) {
    finishPacket();
    const tag = m[1];
    const dir = /ig/i.test(tag) ? 'ig' : (/[LHR>]/.test(tag) && !/^\d+(\.\d+)?$/.test(tag)) ? 'tx' : 'rx';
    const via = m[3].split(',').slice(1).join(',');
    TNC.cur = {ts:ts||Date.now(), tag, dir, src:m[2].replace(/\*$/,''), dst:m[3].split(',')[0], via, info:m[4].replace(/<0x0d>|<0x0a>/g,'').trim(), raw:m[2]+'>'+m[3]+':'+m[4],
      level: TNC.pendingLevel ? TNC.pendingLevel.level : null,
      heardVia: TNC.pendingLevel && TNC.pendingLevel.digi ? TNC.pendingLevel.call : null,
      desc:[], warn:[]};
    TNC.pendingLevel = null;
    return;
  }
  if (TNC.cur) {
    if (/^\s*PTT\s+\d+\s*=|^Audio input level is too high|^Solution is to|^Setting audio input level|^\[ig\]/i.test(text)) return;
    if (/obsolete|looks like|tell the sender|help to improve|for most systems to recognize/i.test(text)) TNC.cur.warn.push(text.trim());
    else {
      TNC.cur.desc.push(text.trim());
      if ((m = /([NS]) (\d+) ([\d.]+), ([EW]) (\d+) ([\d.]+)/.exec(text))) {
        TNC.cur.lat = (+m[2] + +m[3]/60) * (m[1]==='S'?-1:1);
        TNC.cur.lon = (+m[5] + +m[6]/60) * (m[4]==='W'?-1:1);
      }
    }
    if (TNC.cur.desc.length + TNC.cur.warn.length > 12) finishPacket();
  }
}

function finishPacket(){
  const p = TNC.cur; if (!p) return;
  TNC.cur = null;
  p.kind = (p.desc[0]||'').split(',')[0] || (p.info.startsWith('>')?'Status':'');
  p.comment = p.desc.length>1 ? p.desc[p.desc.length-1] : '';
  p.ap = aprsParse(p.raw);
  if (p.ap && p.ap.lat!=null && p.lat==null) { p.lat = p.ap.lat; p.lon = p.ap.lon; }
  if (p.dir==='tx') { TNC.tx++; TNC.lastTxAt = Date.now(); if (RAD.kiss) RAD.pulse('aprs', 1000, p.ts); } else TNC.rx++;
  TNC.packets.unshift(p); if (TNC.packets.length > 1500) TNC.packets.pop();
  if (p.dir!=='tx') {
    const h = TNC.heard[p.src] || (TNC.heard[p.src] = {call:p.src, count:0, first:p.ts});
    h.count++; h.last = p.ts; h.via = p.via; h.kind = p.kind || h.kind; h.raw = p.raw;
    if (p.level != null && !p.heardVia) h.level = p.level;
    if (p.lat != null && !(p.ap && p.ap.obj)) { h.lat = p.lat; h.lon = p.lon; }
    if (p.comment) h.comment = p.comment;
  }
  updateStats();
  try { MSG.onPacket(p); } catch(e){ console.error(e); }
  try { MAP.onPacket(p); } catch(e){ console.error(e); }
  TNC.txWatch.forEach(f => f(p));
  if (!TNC.paused) prependPacket(p);
  if ($('section[data-page="heard"]').classList.contains('on')) renderHeardSoon();
}

function updateStats(){
  $('#sRx').textContent = TNC.rx; $('#sTx').textContent = TNC.tx; $('#sSt').textContent = Object.keys(TNC.heard).length;
}
setInterval(() => {
  if (TNC.running){ const s=Math.floor((Date.now()-TNC.started)/1000); $('#sUp').textContent = s>=3600 ? Math.floor(s/3600)+':'+String(Math.floor(s%3600/60)).padStart(2,'0')+'h' : Math.floor(s/60)+':'+String(s%60).padStart(2,'0'); }
}, 1000);

function isTxPacket(ev){
  RAD.pulse('is', 1500, ev.ts || Date.now());
  const c = ev.line.indexOf(':'), head = ev.line.slice(0, c), src = head.split('>')[0];
  const p = {dir:'tx', ts:ev.ts, src, raw:ev.line, info:ev.line.slice(c+1), desc:['', 'Sent to APRS-IS: '+(ev.what||'packet')], warn:[], kind:'', inet:true};
  p.ap = aprsParse(ev.line); if (p.ap && p.ap.lat!=null) { p.lat = p.ap.lat; p.lon = p.ap.lon; }
  TNC.packets.unshift(p); if (TNC.packets.length > 1500) TNC.packets.pop();
  prependPacket(p);
}
// APRS messages heard by a linked CommsUnit (or from APRS-IS through the services host): into Traffic once, for every station.
const LMSG = {seen:new Map(),
  add(ap, line, ts, via, isrc){
    const info = ap.info || '', to = info.slice(1, 10).trim().toUpperCase(), body = info.slice(11), k = ap.src.toUpperCase() + '>' + to + ':' + body;
    const now = Date.now(); for (const [x, t] of this.seen) if (now - t > 30 * 60e3) this.seen.delete(x);
    if (this.seen.has(k)) return; this.seen.set(k, now);
    if (TNC.packets.some(q => !q.rad && q.info === info && q.src === ap.src && Math.abs((q.ts || 0) - (ts || now)) < 30 * 60e3)) return;   // already heard here
    const ack = /^(ack|rej)[A-Za-z0-9]{1,5}\s*$/i.exec(body), m = /^(.*?)\{([A-Za-z0-9]{1,5})(\}.*)?$/.exec(body);
    const pk = {dir:'rx', ts:ts || now, src:ap.src, raw:line, info, kind:ack ? 'Message ack' : 'Message', warn:[], lnk:isrc === 'is' ? 'APRS-IS' + (via ? ' through ' + via : '') : 'Heard by ' + (via || 'a linked station'),
      desc:['', ack ? (ack[1].toLowerCase() === 'ack' ? 'Ack' : 'Reject') + ' to ' + to : 'Message to ' + to + ': ' + (m ? m[1] : body).trim() + (m ? '  (number ' + m[2] + ')' : '')]};
    TNC.packets.unshift(pk); if (TNC.packets.length > 1500) TNC.packets.pop();
    if (!TNC.paused) prependPacket(pk);
  }
};
function pktHtml(p){
  const rid = RAD.of(p), rtag = RAD.many() && rid !== 'net' ? `<span class="tag rad" style="--c:${RAD.color(rid)}">${esc(RAD.name(rid))}</span>` : '';
  const tag = p.lnk ? `<span class="tag ig" title="Not heard by this station's radio">${esc(p.lnk)}</span>` : p.inet ? '<span class="tag tx">Sent to APRS-IS</span>' : p.dir==='tx' ? '<span class="tag tx">Sent</span>' : p.dir==='ig' ? '<span class="tag ig">IGate</span>' : '';
  const dd = p.lat!=null && MY.lat!=null ? ` &nbsp;<span style="color:var(--ink)">${fmtDist(distKm(MY.lat,MY.lon,p.lat,p.lon))} ${compass(bearing(MY.lat,MY.lon,p.lat,p.lon))}</span>` : '';
  const mk = p.ap && p.ap.lat!=null ? (p.ap.obj ? 'obj:'+p.ap.obj : p.ap.src) : null;
  const pos = p.lat!=null ? `<div class="d">${p.lat.toFixed(4)}, ${p.lon.toFixed(4)}  ${toGrid(p.lat,p.lon)}${dd}${mk && p.dir!=='tx' ? ` <button class="btn sm ghost" data-mapit="${esc(mk)}">Map it</button>` : ''}</div>` : '';
  const desc = p.desc.slice(1).filter(d => !/^[NS] \d+ [\d.]+, [EW]/.test(d)).map(d=>`<div class="d">${esc(d)}</div>`).join('');
  return `<div class="h"><span class="call" data-call="${esc(p.src)}">${esc(p.src)}</span>${rtag}${tag}<span class="kind">${esc(p.kind||'')}</span>
    ${p.level!=null?`<span class="lvl">level ${p.level}${p.heardVia?' via '+esc(p.heardVia):''}</span>`:''}<span class="t">${fmtTime(p.ts)}</span></div>
    ${pos}${desc}${p.warn.map(w=>`<div class="w">${esc(w)}</div>`).join('')}<div class="raw">${esc(p.raw)}</div>`;
}
function matchesFilter(p){ if (RAD.sel !== 'all' && RAD.of(p) !== RAD.sel) return false; const f=TNC.filter; return !f || (p.raw+' '+p.desc.join(' ')).toLowerCase().includes(f); }
function prependPacket(p){
  RAD.chipsSoon();
  if (!matchesFilter(p)) return;
  $('#trEmpty') && ($('#trEmpty').style.display='none');
  const d = document.createElement('div'); d.className = 'pkt '+(p.dir==='rx'?'':p.dir); d.innerHTML = pktHtml(p);
  const list = $('#trList'); list.insertBefore(d, list.firstChild.id==='trEmpty' ? list.firstChild.nextSibling : list.firstChild);
  while (list.children.length > 301) list.removeChild(list.lastChild);
}
function rerenderTraffic(){
  RAD.chips();
  const list = $('#trList'); list.innerHTML = '<div class="empty" id="trEmpty">'+(TNC.packets.length?(TNC.filter?'Nothing matches the filter.':'Nothing from this one yet.'):'Start the TNC. Decoded packets appear here, newest at the top.')+'</div>';
  TNC.packets.slice(0,300).reverse().forEach(prependPacket);
}
$('#trFilter').oninput = e => { TNC.filter = e.target.value.trim().toLowerCase(); rerenderTraffic(); };
$('#trPause').onclick = e => { TNC.paused = !TNC.paused; e.target.textContent = TNC.paused ? 'Resume' : 'Pause'; if (!TNC.paused) rerenderTraffic(); };
$('#trClear').onclick = () => { TNC.packets = []; rerenderTraffic(); };
document.addEventListener('click', e => {
  const c = e.target.closest('[data-call]'); if (!c) return;
  e.preventDefault();
  const k = c.dataset.call, h = TNC.heard[k];
  if ((MAP.ents[k] && MAP.ents[k].lat!=null) || (h && h.lat!=null)) mapIt(k);
  else toast(k+' hasn\'t sent a position yet, so it isn\'t on the map.');
});

/* ---- options persistence */
function saveOpts(){
  const o = {conf:$('#optConf').value, stats:$('#optStats').value, log:$('#optLog').checked, logDir:$('#optLogDir').value, dbg:$$('#optDebug input:checked').map(i=>i.value), qh:$('#optQh').checked, qd:$('#optQd').checked, extra:$('#optExtra').value};
  try { localStorage.setItem('dws.opts', JSON.stringify(o)); } catch(e){ QUIET(e); }
}
function loadOpts(){
  let o; try { o = JSON.parse(localStorage.getItem('dws.opts')||'null'); } catch(e){ QUIET(e); }
  if (!o) return;
  if (o.conf && INFO.confs.includes(o.conf)) $('#optConf').value = o.conf;
  $('#optStats').value = o.stats || '30'; $('#optLog').checked = !!o.log; $('#optLogDir').value = o.logDir || 'logs';
  $$('#optDebug input').forEach(i => i.checked = (o.dbg||[]).includes(i.value));
  $('#optQh').checked = !!o.qh; $('#optQd').checked = !!o.qd; $('#optExtra').value = o.extra || '';
}
['#optConf','#optStats','#optLog','#optLogDir','#optQh','#optQd','#optExtra'].forEach(s => $(s).addEventListener('change', () => { saveOpts(); if (!TNC.running) setRunning(false); }));
$('#optDebug').addEventListener('change', saveOpts);

function saveDevices(){ /* the Configuration page now asks Windows directly */ }
function renderDevices(){}

/* ================================================ HEARD */
let hdSort = {k:'last', dir:-1}, hdTimer = null;
function renderHeardSoon(){ clearTimeout(hdTimer); hdTimer = setTimeout(renderHeard, 300); }
function renderHeard(){
  const f = $('#hdFilter').value.trim().toLowerCase();
  Object.values(TNC.heard).forEach(h => { if (h.lat!=null && MY.lat!=null) { h.dist = distKm(MY.lat, MY.lon, h.lat, h.lon); h.brg = bearing(MY.lat, MY.lon, h.lat, h.lon); } else { h.dist = null; } });
  let rows = Object.values(TNC.heard).filter(h => !f || (h.call+' '+(h.comment||'')+' '+(h.kind||'')).toLowerCase().includes(f));
  const k = hdSort.k;
  rows.sort((a,b) => { const va = k==='pos' ? (a.lat!=null?1:0) : a[k], vb = k==='pos' ? (b.lat!=null?1:0) : b[k]; return (va>vb?1:va<vb?-1:0)*hdSort.dir; });
  $('#hdBody').innerHTML = rows.map(h => `<tr>
    <td class="nw"><span class="call" data-call="${esc(h.call)}" style="cursor:pointer">${esc(h.call)}</span> <button class="btn sm ghost" data-${OBJHIDE.has(h.call)?'objshow':'objhide'}="${esc(h.call)}" title="${OBJHIDE.has(h.call)?'Show':'Hide'} ${esc(h.call)} and its objects on the map${(n => n ? ' ('+n+' object'+(n>1?'s':'')+')' : '')(objCount(h.call))}">${OBJHIDE.has(h.call)?'Show on map':'Hide on map'}</button></td>
    <td class="nw" title="${new Date(h.last).toLocaleString()}">${fmtTime(h.last)}<div class="hint">${ago(h.last)}</div></td>
    <td class="num">${h.count}</td><td class="num">${h.level??''}</td><td class="num nw">${h.dist!=null?fmtDist(h.dist)+' '+compass(h.brg):''}</td><td>${esc(h.kind||'')}</td>
    <td class="mono small nw">${h.lat!=null?h.lat.toFixed(4)+', '+h.lon.toFixed(4)+` <button class="btn sm ghost" data-mapit="${esc(h.call)}">Map it</button>`:''}</td>
    <td class="mono small">${esc(h.via||'direct')}</td><td>${esc(h.comment||'')}</td></tr>`).join('');
  $('#hdEmpty').style.display = rows.length ? 'none' : '';
  $$('#hdTable th').forEach(th => th.classList.toggle('sorted', th.dataset.k===k));
}
$$('#hdTable th').forEach(th => th.onclick = () => { hdSort = {k:th.dataset.k, dir: hdSort.k===th.dataset.k ? -hdSort.dir : (th.dataset.k==='call'?1:-1)}; renderHeard(); });
$('#hdFilter').oninput = renderHeard;
setInterval(() => { if ($('section[data-page="heard"]').classList.contains('on')) renderHeard(); }, 15000);
$('#hdExport').onclick = async () => {
  const q = v => '"'+String(v??'').replace(/"/g,'""')+'"';
  const csv = ['Callsign,First heard,Last heard,Packets,Level,Type,Latitude,Longitude,Path,Last text']
    .concat(Object.values(TNC.heard).map(h => [h.call,new Date(h.first).toISOString(),new Date(h.last).toISOString(),h.count,h.level,h.kind,h.lat?.toFixed(5),h.lon?.toFixed(5),h.via,h.comment].map(q).join(','))).join('\n');
  try {
    const r = await api('/api/pick', {kind:'save', filter:'CSV (*.csv)|*.csv', initial:'heard-'+new Date().toISOString().slice(0,10)+'.csv'});
    const path = r.unsupported ? 'heard.csv' : r.path; if (!path) return;
    await api('/api/write', {path, text:csv}); toast('Saved '+path);
  } catch(e){ toast(e.message, true); }
};

