var WLM = {
  box: 'in', list: [], cur: null, st: null, pres: {claims:{}, readers:{}}, mode: 'list', allPk: localStorage.getItem('dws.wlPk') === '1', compose: null, lastTouch: 0, readBeat: null,
  async call(op, args){ const r = await api('/api/winlink', {action:'mail', op, args: args || {}}); this.remote = r.remote; this.holderName = r.holder; return r.result; },
  async status(){ try { this.st = await api('/api/winlink'); } catch(e){ this.st = null; } try { APRSP.show(this.st && this.st.aprsShare); } catch(e){ QUIET(e); } this.renderStat(); return this.st; },
  open(){ this.status().then(() => this.load()); WLD.event(); },
  on(){ return $('section[data-page="winlink"]').classList.contains('on'); },
  async load(){
    try { const r = await this.call('list', {box: this.box}); this.list = r.list || []; this.pres = r.presence || this.pres; this.counts = r.counts || {}; try { this.folders = await this.call('folders'); } catch(e){ this.folders = this.folders || []; } this.renderFolders(); }
    catch(e){ this.list = []; if (this.mode === 'list') $('#wlPane').innerHTML = `<div class="fempty">${esc(e.message)}</div>`; return; }
    this.renderList(); this.badge();
  },
  // 3.35: your own folders, shareable with linked CommsUnits
  renderFolders(){
    const el = $('#wlFolders'); if (!el) return; const F = this.folders || [];
    el.innerHTML = F.map(f => `<div class="wlfrow"><button type="button" data-wlbox="${esc(f.id)}"><span>${esc(f.name)} ${f.share !== 'none' ? '<span class="wlchip" title="Shared with ' + (f.share === 'all' ? 'every linked CommsUnit' : 'chosen stations') + (f.from ? ', from ' + esc(f.from) : '') + '">Shared</span>' : ''}</span><i>${f.count || ''}</i></button><button type="button" class="btn sm ghost" style="border:0" data-wlfedit="${esc(f.id)}" aria-label="Change ${esc(f.name)}">⋯</button></div>`).join('') +
      '<button type="button" data-wlfnew>+ New folder</button>' +
      (this.fedit ? this.folderForm(this.fedit === 'new' ? {id:'', name:'', share:'none'} : F.find(f => f.id === this.fedit) || {id:'', name:'', share:'none'}) : '');
    this.nav();
  },
  // 3.46.3: one thing highlighted at a time: the folder, New message, Choose gateway or the session
  nav(){
    const m = this.mode;
    $$('.wlboxes [data-wlbox]').forEach(x => { const on = (m === 'list' || m === 'read') && x.dataset.wlbox === this.box; x.classList.toggle('on', on); on ? x.setAttribute('aria-current', 'true') : x.removeAttribute('aria-current'); });
    [['#wlNew', 'compose'], ['#wlPick', 'gw'], ['#wlSess', 'sess']].forEach(([s, k]) => $(s).classList.toggle('on', m === k));
  },
  boxName(b){ return {in:'Inbox', review:'Waiting for review', out:'Outbox', sent:'Sent', archive:'Archive'}[b] || ((this.folders || []).find(f => f.id === b) || {}).name || 'Folder'; },
  showList(box){ if (box && box !== this.box) { this.box = box; this.list = []; this.undo = null; } this.reading(false); this.cur = null; this.mode = 'list'; this.renderList(); this.nav(); return this.load(); },
  folderForm(f){
    return `<div class="wlfform"><div class="field"><label class="l" for="wlfName">Folder name</label><input id="wlfName" value="${esc(f.name)}" maxlength="40" placeholder="Shelter reports"></div>
      <div class="field"><label class="l" for="wlfShare">Share with</label><select id="wlfShare"><option value="none" ${f.share === 'none' ? 'selected' : ''}>Nobody: this station only</option><option value="all" ${f.share === 'all' ? 'selected' : ''}>Every linked CommsUnit</option></select></div>
      <p class="hint">A shared folder's messages are copied to linked CommsUnits over the link (never by radio). Everyone can add messages; only the station that filed a message can take it out.</p>
      <div class="row" style="gap:6px"><button class="btn primary save" type="button" data-wlfsave="${esc(f.id)}">${f.id ? 'Save' : 'Make the folder'}</button>${f.id ? `<button class="btn sm ghost" type="button" data-wlfdel="${esc(f.id)}">Delete folder</button>` : ''}<button class="btn sm ghost" type="button" data-wlfcancel>Cancel</button></div></div>`;
  },
  badge(){ const c = this.counts || {}; const n = c.unread || 0; const b = $('#wlBadge'); if (b) b.textContent = n ? n : '';
    ['in','review','out'].forEach(k => { const el = $('#wlN_'+k); if (el) el.textContent = k === 'in' ? (n || '') : (c[k] || ''); }); },
  when(ts){ if (!ts) return ''; const d = new Date(ts), now = new Date(); return d.toDateString() === now.toDateString() ? d.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}) : d.toLocaleDateString([], {month:'short', day:'numeric'}) + ' ' + d.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}); },
  chips(mid){
    const c = (this.pres.claims || {})[mid], rd = (this.pres.readers || {})[mid] || [];
    let h = c ? `<span class="wlchip own" title="Replying now; others can read but not reply">Owner: ${esc(c.name)}</span>` : '';
    rd.filter(x => (!c || x.id !== c.id) && x.name !== this.holderMe()).forEach(x => { h += `<span class="wlchip rd" title="Has this message open"><i></i>${esc(x.name)}</span>`; });
    return h;
  },
  renderList(){
    this.nav(); if (this.mode !== 'list') return;
    const inb = !['out', 'sent', 'review'].includes(this.box), who = m => inb ? m.from : 'To ' + (m.to || []).join(', '), n = this.list.length, pane = $('#wlPane'), top = pane.scrollTop;
    pane.innerHTML = `<div class="fhead"><h2>${esc(this.boxName(this.box))}</h2><span class="st">${n ? n + ' message' + (n === 1 ? '' : 's') : ''}</span>${this.box === 'archive' && n && !this.remote ? '<button class="btn sm ghost" type="button" id="wlEmpty" style="margin-left:auto">Empty Archive</button>' : ''}</div>
      ${this.undo ? `<div class="wlundo" role="status">${esc(this.undo.text)} <a href="#" data-wlundo>Undo</a></div>` : ''}
      ${n ? `<div class="wlrows">${this.list.map(m => `<button type="button" class="conv wlitem${m.unread ? ' unread' : ''}" data-wlmid="${esc(m.mid)}"><span class="wwho">${esc(who(m) || '')}</span>
      <span class="wm"><b>${esc(m.subject || '(no subject)')}</b><span class="wc">${m.unread ? '<span class="wlchip own">New</span>' : ''}${this.box === 'out' ? `<span class="wlchip">${m.direct ? 'Directly only' : 'Waiting'}</span>` : ''}${m.link ? `<span class="wlchip">${esc(m.link)}</span>` : ''}${m.by && this.box !== 'in' ? `<span class="wlchip">From ${esc(m.by)}</span>` : ''}${(m.replies || []).length ? `<span class="wlchip">Replied</span>` : ''}${m.note ? `<span class="wlchip">Declined</span>` : ''}${this.chips(m.mid)}</span></span><span class="wt">${esc(this.when(m.ts))}</span></button>`).join('')}</div>`
      : `<div class="fempty">${{in:'No mail yet. Send/receive checks for new mail.', review:'Nothing is waiting. Messages from linked stations wait here for the Control Station to approve them.', out:'The outbox is empty.', sent:'Nothing sent yet.', archive:'The archive is empty.'}[this.box] || 'Nothing in this folder.'}</div>`}`;
    pane.scrollTop = top;
  },
  // 3.90.0
  async emptyArchive(){
    const mids = this.list.map(m => m.mid), n = mids.length; if (!n || !await ASK.yes(`Delete ${n === 1 ? 'the 1 message' : 'all ' + n + ' messages'} in the Archive for good? This can't be undone. The Inbox, Sent and your folders aren't touched.`)) return;
    try { const r = await this.call('emptyArchive', {mids}); this.undo = null; toast(r.gone + ' message' + (r.gone === 1 ? '' : 's') + ' deleted.'); await this.load(); } catch(e){ toast(e.message, true); }
  },
  // 3.34: the Session pane: the channel check, what went out and came back, and what Pat said
  sessFmt(l){ const k = {me:'', pat:'Pat', tx:'Sent', rx:'Heard', dw:'Dire Wolf', vr:'VARA', err:'Stopped', ok:'Done'}[l.k] || ''; return `<div class="sl sl-${esc(l.k)}" data-n="${l.n || ''}"><span class="mono muted">${new Date(l.t).toLocaleTimeString([], {hour:'2-digit', minute:'2-digit', second:'2-digit'})}</span> ${k ? `<b>${k}</b> ` : ''}<span class="${l.k === 'tx' || l.k === 'rx' ? 'mono' : ''}">${esc(l.x)}</span></div>`; },
  sessInfo(){   // what the log says about the session: who, by what, and how far it got
    const L = (this.st && this.st.sessLog) || [], busy = !!(this.st && this.st.busy); if (!L.length) return null;
    const c = L.find(l => l.k === 'me' && /^Calling /.test(l.x)), m = c && /^Calling (.+?) by (.+?)(?: on ([\d.]+) MHz)?\.$/.exec(c.x), has = re => L.some(l => re.test(l.x));
    const gw = m ? m[1] : '', by = m ? m[2] : '', radio = !!by && !/^Internet$|^Post office/.test(by), err = L.filter(l => l.k === 'err').pop(), ok = L.some(l => l.k === 'ok'), conn = L.some(l => l.k === 'pat' && /^Connected to/i.test(l.x));
    const aprs = has(/^APRS paused/), tuned = aprs || has(/^Tuned the radio/), steps = [];
    if (radio && (tuned || (m && m[3]))) steps.push(['Tune the radio', tuned]);
    steps.push(['Connect', conn || ok], ['Exchange mail', ok]);
    if (aprs) steps.push(['Back to APRS', !busy && !(((this.st || {}).aprsShare || {}).held)]);
    else if (has(/it goes back to|^Tuned the radio/)) steps.push(['Put the radio back', !busy]);
    return {gw: /^CMS/.test(gw) ? 'Winlink over the internet' : gw, by, busy, err: err && err.x, ok, conn, steps, at: c ? c.t : L[0].t};
  },
  sessTop(){
    const s = this.sessInfo(); if (!s) return '<div class="fhead"><h2>No session yet</h2></div>'; let cur = false;
    return `<div class="fhead"><h2>${s.busy ? (s.conn ? 'Connected to ' : 'Connecting to ') : 'Last session with '}${esc(s.gw || 'the gateway')}</h2><span class="st">${esc(this.when(s.at))}${s.by && s.by !== 'Internet' ? ' · ' + esc(s.by) : ''}</span><span class="wlacts" style="margin-left:auto"><button class="btn sm" type="button" data-wlcopy>Copy details</button></span></div>
      <div class="wlsteps">${s.steps.map(([n, d], i) => { let k = d ? 'done' : ''; if (!d && !cur && !(s.err && i > s.steps.findIndex(x => !x[1]))) { cur = true; k = s.err ? 'fail' : s.busy ? 'now' : ''; } return `<span class="${k}">${k === 'done' ? '✓' : k === 'fail' ? '✕' : k === 'now' ? '●' : '○'} ${n}</span>`; }).join('')}</div>`;
  },
  async showSess(){
    if (this.compose && !(await this.leaveCompose())) return;
    this.reading(false); this.cur = null; this.mode = 'sess'; this.nav();
    const L = (this.st && this.st.sessLog) || [];
    $('#wlPane').innerHTML = `<div id="wlSessTop">${this.sessTop()}</div><label class="check small" style="margin:10px 18px 0"><input type="checkbox" id="wlPk"${this.allPk ? ' checked' : ''}> Show every packet</label><div class="wlsesslog${this.allPk ? '' : ' nopk'}" id="wlSessLog" role="log" aria-live="polite">${L.map(l => this.sessFmt(l)).join('')}</div>`;
    $('#wlPane').scrollTop = 1e6;
  },
  sessRender(){ if (this.mode === 'sess' && $('#wlSessTop')) { const t = this.sessTop(); if ($('#wlSessTop')._h !== t) { $('#wlSessTop').innerHTML = t; $('#wlSessTop')._h = t; } } },
  sessLine(l){
    if (!this.st) return; const L = this.st.sessLog = this.st.sessLog || []; const fresh = l.k === 'me' && /^Calling /.test(l.x); if (fresh) L.length = 0;
    const at = l.n == null ? -1 : L.findIndex(x => x.n === l.n); if (at >= 0) L[at] = l; else L.push(l);
    const b = $('#wlSessLog'); if (this.mode !== 'sess' || !b) return; if (fresh) b.innerHTML = '';
    const p = $('#wlPane'), end = p.scrollHeight - p.scrollTop - p.clientHeight < 60, old = at >= 0 && b.querySelector(`[data-n="${l.n}"]`);
    if (old) old.outerHTML = this.sessFmt(l); else b.insertAdjacentHTML('beforeend', this.sessFmt(l));
    this.sessRender(); if (end) p.scrollTop = p.scrollHeight;
  },
  renderStat(){
    const s = this.st; const el = $('#wlStat'), bn = $('#wlBanner'); if (!el) return;
    if (!s){ el.textContent = ''; return; }
    if (s.remote){ bn.hidden = false; bn.innerHTML = `This is the Control Station's shared mailbox (<b>${esc(s.ncName || '')}</b>). Messages you write wait for the Control Station to review them, then go out under its callsign or tactical address.`; }
    const WL_SET_LINK = '<a href="#" id="' + 'wlBnSet">Configuration, APRS and Winlink</a>';
    if (s.remote) {} else if (s.patGone){ bn.hidden = false; bn.innerHTML = `Windows Security may have removed Pat (pat.exe), most likely a false positive. Open Windows Security › Virus &amp; threat protection › Protection history, find pat.exe and choose Allow on device, or download it again in ${WL_SET_LINK}.`; }
    else if (!s.pat || !s.hasPassword){ bn.hidden = false; bn.innerHTML = `To send and receive, ${!s.pat ? 'download Pat' : ''}${!s.pat && !s.hasPassword ? ' and ' : ''}${!s.hasPassword ? 'save your Winlink password' : ''} in <a href="#" id="wlBnSet">Configuration, APRS and Winlink</a>.`; }
    else if (s.isNc){ bn.hidden = false; bn.innerHTML = `You're the Control Station: every linked CommsUnit shares this mailbox. Review what they send under <b>Waiting for review</b>.`; }
    else bn.hidden = true;
    const a = $('#wlBnSet'); if (a) a.onclick = e => { e.preventDefault(); this.goSettings(); };
    const v = $('#wlVia'), ps = s.paths || [{id:'telnet', name:'Internet'}], via = s.via || 'default', p = this.viaPath(), lg = s.lastGws || {}, sy = $('#wlSync');
    v.closest('.wlvia').hidden = !!s.remote;
    if (!s.remote && document.activeElement !== v) {
      const why = x => x.ready !== false || x.id === via ? '' : x.kind === 'telnet' ? 'no internet' : x.why ? x.why : x.kind === 'packet' ? 'APRS not running' : 'not running';
// 3.74.0: one list. Asking before a radio was a setting of its own (How mail goes out); so was a fixed gateway, which still works where it was set up.
      const fx = s.fixed || {}, fixed = s.route === 'fixed' && fx.path;
      v.innerHTML = `<option value="auto">Automatic</option><option value="ask">Automatic, ask before radio</option><option value="radio">Automatic, radio only</option>${fixed ? `<option value="fixed">Always ${esc(fx.gw || (ps.find(x => x.id === fx.path) || {}).name || 'my gateway')}</option>` : ''}` + ps.map(x => `<option value="${esc(x.id)}"${why(x) ? ` disabled title="${esc(x.note || '')}"` : ''}>${esc(x.name)}${why(x) ? ' (' + why(x) + ')' : ''}</option>`).join('');
      v.value = via !== 'default' ? via : fixed ? 'fixed' : s.route === 'ask' ? 'ask' : s.route === 'radio' ? 'radio' : 'auto'; v.title = {radio:'As Automatic, but never by the internet.', auto:'The best way open: internet, post office, VHF/UHF, then HF. If one fails, the next is tried.', ask:'As Automatic, but asks you before a radio transmits.', fixed:'The gateway saved earlier. Pick another way and it leaves this list.'}[v.value] || '';
    }
    // what the button does: Send/receive, Connect to the last gateway that worked, or Stop
    const noWay = !p && !s.remote && !s.online && (!s.willGo || /^nothing/.test(s.willGo)), all = (s.counts || {}).out || 0, n = s.outGw != null ? s.outGw : all, held = all - n;
    this.go1 = null;
    if (p) { const g = lg[p.id]; this.go1 = g ? {path: p.id, gw: g.gw, url: g.url, name: p.name} : null; }
    else if (noWay) { const c = ps.filter(x => lg[x.id] && x.ready !== false).sort((a, b) => (lg[b.id].at || 0) - (lg[a.id].at || 0))[0]; if (c) this.go1 = {path: c.id, gw: lg[c.id].gw, url: lg[c.id].url, name: c.name}; }
    const stopping = !!s.busy && !s.remote;   // 3.46.2: a red Stop while a session runs
    if (stopping !== sy.classList.contains('stop')) sy.dataset.since = Date.now();
    sy.classList.toggle('stop', stopping); sy.disabled = !!s.busy && !!s.remote;
    if (!stopping) this.stopped = false; else if (this.stopped) sy.disabled = true;
    sy.textContent = stopping ? (this.stopped ? 'Stopping…' : 'Stop') : this.go1 ? 'Connect to ' + this.go1.gw : p ? 'Connect…' : 'Send/receive';
    sy.title = stopping ? 'End this Winlink session' : this.go1 ? 'By ' + this.go1.name + ': the last gateway that worked on it' : p ? 'Choose a gateway' : 'Send the outbox and check for new mail now';
    $('#wlPick').hidden = !!s.remote || !p; $('#wlPick').disabled = stopping;
    const it = n === 1 ? 'It goes' : 'They go', msgs = n + ' message' + (n === 1 ? '' : 's') + ' waiting.';
    el.textContent = s.remote ? '' : s.busy ? 'Winlink session running' + (this.via ? ': ' + this.via : '') + '.' : p ? (n ? msgs + ' ' + it + (s.auto && !s.timerNo ? ' with the next connection.' : ' when you connect.') : 'Nothing waiting to send.')
      : (noWay || (via === 'telnet' && !s.online) ? 'No internet. ' : '') + (!n ? 'Nothing waiting to send.' : /^Waiting/.test(s.lastResult || '') && !s.willGo ? msgs + ' ' + (n === 1 ? 'It waits' : 'They wait') + ' for a way out.' : noWay ? msgs : s.auto && s.willGo && !/^nothing/.test(s.willGo) ? msgs + ' ' + it + ' out next, by ' + (s.willGo === 'Internet' ? 'the internet' : s.willGo) + '.' : msgs + ' Click the button to send.');
    if (held && !s.busy && !s.remote) el.textContent = (n ? el.textContent + ' ' : '') + held + ' message' + (held === 1 ? ' waits' : 's wait') + ' for a direct call.';
    el.hidden = !el.textContent;
    this.timer();
    const ses = $('#wlSess'), si = this.sessInfo(); ses.hidden = !!s.remote || !(si || s.lastRun);
    if (!ses.hidden) ses.innerHTML = s.busy ? `<b>This session</b>${esc(si && si.gw ? si.gw : 'Starting')}` : `<b>Last session${s.lastRun ? ', ' + esc(this.when(s.lastRun)) : ''}</b><span class="${si && si.err ? 'bad' : ''}">${esc((si && si.err) || s.lastResult || '')}</span>`;
    this.sessRender(); this.nav();
    const ask = !s.remote && (s.asking || []).length ? s.asking : null;
    if (ask) { bn.hidden = false; bn.className = 'note warn';
      bn.innerHTML = `<b>No automatic way out for ${s.counts.out} waiting message${s.counts.out === 1 ? '' : 's'}.</b> Tune the radio to the gateway's frequency (radios with CAT are tuned for you), then send by: ` + ask.map((c, i) => `<button class="btn sm" type="button" data-wlask="${i}">${esc(c.label)}${c.dial ? ' · ' + esc(c.dial) : ''}</button>`).join(' ') + ' <button class="btn sm ghost" type="button" data-wlaskno>Not now</button>'; }
    else bn.className = 'note tip';
    // 3.28: the APRS radio didn't go back to the APRS frequency after a Winlink session: APRS transmitting is off until it does
    const sh = s.aprsShare || {};
    if (!s.remote && sh.held) { bn.hidden = false; bn.className = 'note warn';
      bn.innerHTML = sh.manual ? `<b>APRS transmitting is paused.</b> ${s.busy ? 'Winlink is using ' + esc(sh.name || 'the radio') + '.' : 'Put ' + esc(sh.name || 'the radio') + ' back on ' + esc(Number(sh.freq || 144.39).toFixed(3)) + ' MHz, then'} ${s.busy ? '' : `<button class="btn sm" type="button" data-wlaprs>It's back on ${esc(Number(sh.freq || 144.39).toFixed(3))} MHz</button>`}`
        : `<b>APRS transmitting is off.</b> ${esc(sh.held)} Put the radio back on ${esc(Number(sh.freq || 144.39).toFixed(3))} MHz yourself or check its CAT connection, then <button class="btn sm" type="button" data-wlaprs>Try again</button>`; }
    else if (!s.remote && sh.quiet && s.busy) { bn.hidden = false; bn.className = 'note tip'; bn.innerHTML = `Winlink is using the APRS radio. Beacons, digipeating and igate transmit are off until the session ends and the radio is back on ${esc(Number(sh.freq || 144.39).toFixed(3))} MHz.`; }
    if (!s.remote && s.portWait) { bn.hidden = false; bn.className = 'note warn'; bn.innerHTML = this.waitBox(s.portWait); }
  },
  // 3.84.0: another program has the radio, such as WSJT-X: the call waits, or that program is closed for it
  waitBox(w){ return `<b>${esc(w.text)}.</b> Your call starts by itself when the radio is free. ${w.prog ? `<button class="btn sm primary" type="button" data-wlclose>Close ${esc(w.prog)} and call</button>` : 'Close that program, or wait.'}`; },
  async closeOther(b){ const w = (this.st && this.st.portWait) || (SHR.st && SHR.st.portWait); if (!w) return; if (!await ASK.yes('Close ' + w.prog + ' and call?\n\nIf it\'s transmitting, let it finish first.', 'Close it')) return; b.disabled = true; try { await this.call('closeOther'); } catch(e){ toast(e.message, true); } if (b.isConnected) b.disabled = false; },
  // 3.49.0: Connect every, and when the next one is
  timer(){
    const s = this.st, box = $('#wlTimer'), v = $('#wlEvery'), x = $('#wlNext'); if (!box) return;
    box.hidden = !s || !!s.remote || !s.pat || !s.hasPassword; if (box.hidden) return;
    if (document.activeElement !== v) { const o = wlEvery(s.auto); if (v._o !== o) { v.innerHTML = o; v._o = o; } v.value = String(s.auto); }
    const as = $('#wlAs'); if (document.activeElement !== as) { const o = this.asList(s.call, s.tacticals || [], s.sendAs); if (as._o !== o) { as.innerHTML = o; as._o = o; } }
    const left = (s.nextCheck || 0) - Date.now(), min = Math.round(left / 60000), noWay = !this.viaPath() && (!s.willGo || /^nothing/.test(s.willGo));
    const at = new Date(s.nextCheck || 0).toLocaleTimeString([], {hour: CLOCK.fmt === '12' ? 'numeric' : '2-digit', minute:'2-digit', hour12: CLOCK.fmt === '12'});
    x.className = 'small ' + (s.auto && s.timerNo ? 'no' : 'muted');
    x.textContent = !s.auto ? 'Off. New mail waits in the Outbox until you click.' : s.busy ? 'Connected now. The wait starts again after this session.' : s.timerNo ? 'Won\'t connect by itself: ' + s.timerNo : noWay ? 'Waiting for a way out.' : min >= 1 ? 'Next: ' + at + ' (in ' + min + ' min)' : 'Next: in about a minute';
    if (s.auto && !s.busy && left < -90000 && Date.now() - (this.timerAsk || 0) > 60000 && this.on()) { this.timerAsk = Date.now(); this.status(); }   // overdue: ask again
  },
  // the radio picked in Send/receive by, or null (default, automatic, internet and post office send by themselves)
  viaPath(){ const s = this.st || {}; if (s.remote) return null; const p = (s.paths || []).find(x => x.id === s.via); return p && p.kind !== 'telnet' && p.kind !== 'po' ? p : null; },
  mhz(d){ const t = String(d || '').replace(/[^0-9.]/g, ''), i = t.indexOf('.'); let f = parseFloat(i < 0 ? t : t.slice(0, i + 1) + t.slice(i + 1).replace(/\./g, '')); if (!(f > 0)) return d || ''; if (f > 3000) f /= 1000; return f.toFixed(6).replace(/(\.\d{3}\d*?)0+$/, '$1') + ' MHz'; },
  kindName(k){ return {packet:'packet', varafm:'VARA FM', varahf:'VARA HF', ardop:'ARDOP', telnet:'the internet'}[k] || k; },
  // 3.25: radio sessions: pick a gateway the radio can reach, then connect
  async gateways(refresh, quiet){
    const path = this.viaPath(); if (!path) return;
    if (!quiet && this.compose && !(await this.leaveCompose())) return;
    this.reading(false); this.cur = null; this.mode = 'gw'; this.nav();
    const typed = quiet && $('#wlGwCall') ? $('#wlGwCall').value : '', top = quiet ? $('#wlPane').scrollTop : 0;
    if (!quiet) $('#wlPane').innerHTML = `<div class="fhead"><h2>Choose a gateway</h2><span class="st">${esc(path.name)}</span><span class="st">${refresh ? 'Getting the gateway list…' : ''}</span></div><div class="fempty">Loading the gateway list…</div>`;
    let r; try { r = await this.call('gateways', {refresh: !!refresh}); } catch(e){ toast(e.message, true); return; }
    if (this.mode !== 'gw') return;
    const mine = (r.list || []).filter(g => g.kind === path.kind), byCall = new Map(); mine.forEach(g => { if (!byCall.has(g.call + g.dial)) byCall.set(g.call + g.dial, g); });
    const rows = [...byCall.values()].sort((a, b) => !!b.star - !!a.star).slice(0, 60), age = r.ts ? this.when(+r.ts) : '';
    const hist = h => !h ? '<span class="muted">Not tried</span>' : h.lastOk ? `<span class="ok">✓ Worked ${esc(this.when(h.last))}</span>` : `<span class="bad">✕ Failed ${esc(this.when(h.last))}</span>` + (h.ok ? ` · ${h.ok} good` : '');
    const tune = path.cat ? 'CommsUnit tunes the radio to the gateway\'s frequency over CAT.' : path.kind === 'varahf' || path.kind === 'ardop' ? 'Tune the radio to the dial frequency (USB) before you connect.' : path.kind === 'varafm' || path.kind === 'packet' ? 'Tune the radio to the gateway\'s frequency before you connect.' : '';
    // 3.85.0: the forecast Pat makes with VOACAP, 0 to 100, for HF only
    const hf = path.kind === 'varahf' || path.kind === 'ardop', q = g => /^\d+%$/.test(g.qual || '') ? parseInt(g.qual, 10) : null, fc = hf && rows.some(g => q(g) != null);
    const meter = v => v == null ? '<span class="muted">–</span>' : `<span class="wlq ${v >= 60 ? 'good' : v >= 30 ? 'fair' : 'poor'}" title="${v} of 100"><i style="width:${Math.max(4, v)}%"></i></span> ${v >= 60 ? 'Good' : v >= 30 ? 'Fair' : 'Poor'}`;
    $('#wlPane').innerHTML = `<div class="fhead"><h2>Choose a gateway</h2><span class="st">${esc(path.name)}</span><span class="wlacts" style="margin-left:auto"><button class="btn sm" data-wlgwref type="button">Refresh list</button></span></div>
      ${path.ready === false ? `<div class="note warn wlnote">${path.kind === 'packet' ? 'Start APRS first: packet Winlink goes through Dire Wolf.' : 'This modem isn\'t running. Start it from Configuration > Radios and feeds.'}</div>` : ''}
      ${(path.kind === 'varahf' || path.kind === 'varafm') && path.unlicensed ? '<div class="note tip wlnote">VARA is running unlicensed (slower), and some gateways limit unregistered stations. Enter your license key in VARA\'s own settings.</div>' : ''}
      ${r.error ? `<div class="note warn wlnote">${esc(r.error)}</div>` : ''}
      <div class="wlform" style="padding-bottom:4px"><div class="hint">${esc(tune)} ${age ? 'Gateway list from ' + esc(age) + '.' : ''}</div>
      ${path.aprs ? `<div class="hint">On the APRS radio, pick a gateway below: CommsUnit stops APRS transmitting, tunes the radio to the gateway's frequency, and puts it back on the APRS frequency afterwards.</div></div>` : `
      <div class="row" style="gap:8px;flex-wrap:wrap"><input id="wlGwCall" placeholder="Or a gateway's callsign" style="max-width:340px"><button class="btn sm" data-wlgwgo type="button">Connect</button>
        ${path.kind !== 'packet' ? `<label class="check small" title="For when the internet is down: HF gateways on the Hybrid network pass mail between themselves by radio, to your Message Pickup Stations"><input type="checkbox" id="wlRO"> Radio-only (Hybrid network)</label>` : ''}</div>
      <div class="hint">To call another station instead of a gateway, use <b>Call a station</b> at the top of the page.</div></div>`}
      ${rows.length ? `<div class="hint" style="padding:0 18px 8px">★ Starred gateways come first, and they're the only ones CommsUnit connects to by itself. Star one only where automatic control is allowed for your license and band${path.cat || path.aprs ? '' : ', and the radio is left tuned to it'}.</div>${fc ? '<div class="hint" style="padding:0 18px 8px">Forecast: how well the path to each gateway should work this hour, from VOACAP. It\'s an estimate for an average station, and doesn\'t know about noise, your antenna or a gateway that\'s off.</div>' : hf && !r.voacap ? '<div class="hint" style="padding:0 18px 8px">To see a forecast for each gateway here, install <a href="https://its.ntia.gov/software/high-frequency/windows-32-bit-hf-propagation-models/" target="_blank" rel="noopener">VOACAP</a>, free from the US government, in C:\\itshfbc, the folder it suggests. Then open this list again.</div>' : ''}<table class="wlgw"><thead><tr><th><span class="sr">Star</span></th><th>Gateway</th><th>Distance</th><th>Frequency</th>${fc ? '<th>Forecast</th>' : ''}<th>Last time</th><th></th></tr></thead><tbody>${rows.map(g => `<tr><td><button class="fs${g.star ? ' on' : ''}" type="button" data-wlstar="${esc(g.call)}|${esc(g.kind)}|${esc(g.dial)}" aria-pressed="${!!g.star}" title="${g.star ? 'Remove the star: CommsUnit won\'t connect to it by itself' : 'Star it: CommsUnit may connect to it by itself'}" aria-label="Star ${esc(g.call)} on ${esc(this.mhz(g.dial))}">${g.star ? '★' : '☆'}</button></td><td><b>${esc(g.call)}</b> <span class="muted small">${esc(g.grid)}</span></td><td>${g.km != null ? esc(fmtDist(+g.km)) : ''}</td><td class="mono" title="${esc(g.modes)}">${esc(this.mhz(g.dial))}</td>${fc ? `<td style="white-space:nowrap">${meter(q(g))}</td>` : ''}<td>${hist(g.hist)}</td><td><button class="btn sm primary" data-wlgwc="${esc(g.url)}" data-wlgwn="${esc(g.call)}" type="button">Connect</button></td></tr>`).join('')}</tbody></table>` : `<div class="fempty">No ${esc(this.kindName(path.kind))} gateways in the list${r.error ? '' : '. Refresh it, or type a callsign above'}.</div>`}`;
    if (quiet) { if (typed && $('#wlGwCall')) $('#wlGwCall').value = typed; $('#wlPane').scrollTop = top; }
  },
  async connect(url, gw, viaPath, radioOnly){
    const path = viaPath || (this.viaPath() || {}).id; if (!path) return;
    // 3.31: a radio tuned by hand (a KISS TNC): pause APRS first, then ask for the frequency
    const pd = ((this.st || {}).paths || []).find(p => p.id === path);
    if (pd && pd.manual) {
      const f = /[?&]freq=([\d.]+)/.exec(url || ''); if (!f) { toast('Pick a gateway from the list: CommsUnit needs its frequency to tell you where to tune.', true); return; }
      const mhz = (Number(f[1]) / 1000).toFixed(3), back = Number(((this.st || {}).aprsShare || {}).freq || 144.39).toFixed(3);
      try { await this.call('aprsPause', {}); } catch(e){ toast(e.message, true); return; }
      if (!await ASK.yes('APRS transmitting is paused.\n\nTune ' + (pd.name || '').replace(/^Packet on /, '') + ' to ' + mhz + ' MHz, then click OK to connect to ' + gw + '.\n\nAfterwards, put it back on ' + back + ' MHz and click the button on the Winlink page to turn APRS on again.')) {
        if (await ASK.yes('Not connecting. Is the radio still on ' + back + ' MHz (or back on it now)?\n\nOK turns APRS on again. Cancel leaves APRS off until you say it\'s back.')) { try { await this.call('aprsRetry', {}); } catch(e){ QUIET(e); } }
        await this.status(); return;
      }
    }
    try { const r = await this.call('connect', {path, url, gw, radioOnly: !!radioOnly}); if (r && r.busy) toast('A session is already running.'); else { if (this.st) this.st.sessLog = []; await this.showSess(); } } catch(e){ toast(e.message, true); }
  },
  async show(mid){
    if (this.compose && !(await this.leaveCompose())) return;
    this.reading(false);
    let m; try { m = await this.call('get', {box: this.box, mid}); } catch(e){ toast(e.message, true); return; }
    this.cur = m; this.mode = 'read'; this.reading(true); this.renderRead(); this.nav(); $('#wlPane').scrollTop = 0; if (m.unread) this.load();
  },
  reading(open){
    clearInterval(this.readBeat); this.readBeat = null;
    if (!this.cur) return;
    const mid = this.cur.mid; this.call('reading', {mid, open}).then(p => { if (p) { this.pres = p; this.renderChips(); } }).catch(() => {});
    if (open) this.readBeat = setInterval(() => { if (this.cur && this.cur.mid === mid && this.on()) this.call('reading', {mid, open:true}).catch(() => {}); }, 40000);
  },
  renderChips(){ const c = $('#wlChips'); if (c && this.cur) c.innerHTML = this.chips(this.cur.mid); this.renderActs(); this.renderList(); },
  myClaim(mid){ const c = (this.pres.claims || {})[mid]; return c && this.st && c.name === this.holderMe(); },
  holderMe(){ return (this.st && this.st.holder) || ''; },
  renderRead(){
    const m = this.cur; if (!m) return;
    const att = (m.fileNames || []).map((f, i) => (this.remote ? esc(f.name) : `<a href="/api/winlink/file?t=${TOKEN}&box=${esc(m.box)}&mid=${esc(m.mid)}&i=${i}">${esc(f.name)}</a>`)
      + (/^CommsUnit-ICS[\w-]*\.json$/i.test(f.name) ? ` <button class="btn sm" type="button" data-wlform="${i}">Open the form</button>` : /^RMS_Express_Form_.*\.xml$/i.test(f.name) ? ` <button class="btn sm" type="button" data-wlview="${i}">Open the form</button>` : '')).join(', ');
    $('#wlPane').innerHTML = `<button type="button" class="wlback" data-wlback>← Back to ${esc(this.boxName(this.box))}</button><div class="fhead"><h2>${esc(m.subject || '(no subject)')}</h2><span id="wlChips" class="wc" style="display:flex;gap:4px">${this.chips(m.mid)}</span><span style="margin-left:auto" class="wlacts" id="wlActs"></span></div>
      ${m.note ? `<div class="note warn wlnote">${esc(m.note)}</div>` : ''}
      <div class="wlmeta"><span>From</span><b>${esc(m.from)}</b><span>To</span><div>${esc((m.to || []).join(', '))}</div>${(m.cc || []).length ? `<span>Cc</span><div>${esc(m.cc.join(', '))}</div>` : ''}<span>Date</span><div>${esc(new Date(m.ts).toLocaleString())}</div>${m.by ? `<span>Written at</span><div>${esc(m.by)}</div>` : ''}${att ? `<span>Attached</span><div>${att}</div>` : ''}</div>
      <div class="wlbody">${esc(m.body || '')}</div>
      ${(m.thread || []).length ? `<div class="wlthread"><h3>Replies</h3>${m.thread.map(r => `<div class="wlrep"><div class="wf">${esc(r.from)} to ${esc((r.to || []).join(', '))} · ${esc(this.when(r.ts))}${r.by ? ' · written at ' + esc(r.by) : ''} · ${esc({sent:'sent', out:'in the outbox', review:'waiting for review', archive:'archived'}[r.box] || r.box)}</div><pre>${esc(r.body || '')}</pre></div>`).join('')}</div>` : ''}`;
    this.renderActs();
  },
  renderActs(){
    const el = $('#wlActs'); const m = this.cur; if (!el || !m || this.mode !== 'read') return;
    const c = (this.pres.claims || {})[m.mid], mine = c && c.name === this.holderMe(), other = c && !mine;
    const isNcHere = this.st && !this.st.remote;
    let h = '';
    if (m.box === 'in' || m.box === 'archive') h += `<button class="btn sm primary" data-wla="reply" ${other ? `disabled title="${esc(c.name)} is replying"` : ''}>Reply</button><button class="btn sm" data-wla="replyAll" ${other ? 'disabled' : ''}>Reply all</button><button class="btn sm" data-wla="forward">Forward</button>`;
    if (other && isNcHere) h += `<button class="btn sm ghost" data-wla="free" title="Release ${esc(c.name)}'s claim so someone else can reply">Release claim</button>`;
    if (m.box === 'review' && isNcHere) h += `<button class="btn sm primary" data-wla="approve">Approve and send</button><button class="btn sm" data-wla="decline">Decline</button>`;
    const inF = /^f-/.test(m.box), mineF = !inF || !m.filedBy || m.filedBy === this.holderMe() || (this.st && !this.st.remote && m.filedBy === (this.st.myName || ''));
    if (m.box === 'review' || m.box === 'out') h += `<button class="btn sm" data-wla="archive">Withdraw</button>`;
    else if (!mineF) h += `<span class="small muted">Filed by ${esc(m.filedBy)}: only they can take it out.</span>`;
    else {
      if (m.box !== 'archive') h += `<button class="btn sm" data-wla="archive">Archive</button><button class="btn sm ghost" data-wla="trash" title="Takes it out of here. It stays in the Archive until you delete it there.">Delete</button>`; else h += `<button class="btn sm ghost" data-wla="delete">Delete</button>`;
      const to = (inF || m.box === 'archive' ? [{id:'in', name:'Inbox'}] : []).concat((this.folders || []).filter(f => f.id !== m.box));
      h += `<span class="wlmv"><button class="btn sm" type="button" data-wlmv aria-expanded="${!!this.mvOpen}">Move to folder ▾</button>${this.mvOpen ? `<div class="wlmenu">${to.map(f => `<button type="button" data-wlto="${esc(f.id)}">${esc(f.name)}${f.share && f.share !== 'none' ? ' <span class="muted">(shared)</span>' : ''}</button>`).join('')}<div class="nf"><label class="small muted" for="wlmvNew">New folder</label><input id="wlmvNew" maxlength="40" placeholder="Folder name"><button class="btn sm primary" type="button" data-wlmvnew>Create and move</button></div></div>` : ''}</span>`;
    }
    if (el.contains(document.activeElement) && document.activeElement.id === 'wlmvNew' && this.mvOpen) return;   // typing a folder name
    el.innerHTML = h;
  },
  // 3.46.3: move a message, and offer to undo it
  async moveTo(to, said){
    const m = this.cur, from = m.box, text = said || 'Moved to ' + this.boxName(to) + '.'; this.mvOpen = false;
    const go = async (a, b) => a === b ? null : /^f-/.test(b) ? this.call('fileTo', {box:a, mid:m.mid, folder:b}) : /^f-/.test(a) ? this.call('unfile', {mid:m.mid, folder:a, to:b}) : b === 'archive' ? this.call('archive', {box:a, mid:m.mid}) : this.call('toInbox', {mid:m.mid});
    try {
      await go(from, to); const back = from === 'in' || from === 'archive' || /^f-/.test(from);
      await this.showList(); if (back) { this.undo = {text, run: () => go(to, from)}; this.renderList(); } else toast(text);
    } catch(e){ toast(e.message, true); this.renderActs(); }
  },
  async act(a){
    const m = this.cur; if (!m) return;
    try {
      if (a === 'reply' || a === 'replyAll' || a === 'forward'){
        if (a !== 'forward') { this.pres = await this.call('claim', {mid: m.mid}); }
        const re = s => /^re:/i.test(s) ? s : 'Re: ' + s, fw = s => /^fw:/i.test(s) ? s : 'Fw: ' + s;
        const quote = '\n\n--- ' + m.from + ' wrote (' + new Date(m.ts).toLocaleString() + ') ---\n' + (m.body || '').split('\n').map(l => '> ' + l).join('\n');
        const me = [this.st && this.st.call, ...((this.st && this.st.tacticals) || [])].filter(Boolean);
        const to = a === 'forward' ? '' : [m.from, ...(a === 'replyAll' ? [...(m.to || []), ...(m.cc || [])].filter(x => !me.includes(String(x).toUpperCase())) : [])].filter((x, i, l) => l.indexOf(x) === i).join(', ');
        this.startCompose({to, subject: a === 'forward' ? fw(m.subject || '') : re(m.subject || ''), body: quote, replyTo: a === 'forward' ? null : m.mid});
        return;
      }
      if (a === 'free'){ this.pres = await this.call('release', {mid: m.mid, force: true}); this.renderChips(); return; }
      if (a === 'approve'){ await this.call('approve', {mid: m.mid, from: ($('#wlApFrom') || {}).value}); toast('Approved: it goes out with the next session.'); }
      if (a === 'decline'){ const why = await ASK.text('Why is it declined? The sending station sees this note.', ''); if (why === null) return; await this.call('decline', {mid: m.mid, why}); }
      if (a === 'archive' && m.box !== 'review' && m.box !== 'out') { await this.moveTo('archive'); return; }
      if (a === 'trash') { await this.moveTo('archive', 'Deleted. It stays in the Archive until you delete it there.'); return; }
      if (a === 'archive' || a === 'delete'){ if (a === 'delete' && !await ASK.yes('Delete this message for good?')) return; await this.call(a, {box: m.box, mid: m.mid}); }
      await this.showList();
    } catch(e){ toast(e.message, true); }
  },
  startCompose(o){
    this.reading(false); this.mode = 'compose'; this.compose = o; const s = this.st || {}; this.nav();
    const vp = this.viaPath(), note = s.remote ? '' : vp ? 'Waits in the Outbox until ' + (s.auto && !s.timerNo ? 'the next connection' : 'you connect') + ' by ' + vp.name + '.' : !s.auto ? 'Waits in the Outbox until you click Send/receive.' : s.willGo && !/^nothing/.test(s.willGo) ? 'Goes out within a minute, by ' + (s.willGo === 'Internet' ? 'the internet' : s.willGo) + '.' : 'Waits in the Outbox until there\'s a way out.';
    const from = s.remote ? `<div class="hint">Goes to the Control Station (${esc(s.ncName || '')}) for review, then out under its callsign or tactical address.</div>`
      : `<label>From<select id="wlFrom">${[s.call, ...(s.tacticals || [])].filter(Boolean).map(c => `<option${c === s.sendAs ? ' selected' : ''}>${esc(c)}</option>`).join('')}</select></label>`;
    $('#wlPane').innerHTML = `<div class="fhead"><h2>${o.replyTo ? 'Reply' : 'New message'}</h2>${o.replyTo ? `<span class="wlchip own">You're replying; others can't until you send or cancel</span>` : ''}</div>
      <div class="wlform">${from}
        <label>To<input id="wlTo" value="${esc(o.to || '')}" placeholder="Callsigns, tactical addresses or email addresses, separated by commas"></label>
        <label>Cc<input id="wlCc" value="${esc(o.cc || '')}"></label>
        <label>Subject<input id="wlSubj" maxlength="128" value="${esc(o.subject || '')}"></label>
        <label>Message<textarea id="wlBody"${o.ro ? ' readonly title="This form doesn\'t allow changes to its text"' : ''}>${esc(o.body || '')}</textarea></label>
        ${s.remote ? '' : `<label class="check"><input type="checkbox" id="wlDirOnly"${o.direct ? ' checked' : ''}> Send directly only <span class="muted">: it waits until you call that station, or it calls you</span></label>`}
        ${(o.files || []).length ? `<div class="small muted">Attached: ${o.files.map(x => esc(x.name)).join(', ')}</div>` : ''}
        <div class="wlacts"><button class="btn primary" id="wlSend" type="button">${s.remote ? 'Send to the Control Station' : 'Send'}</button><button class="btn ghost" id="wlcCancel" type="button">Cancel</button><span class="small muted">${esc(note)}</span></div></div>`;
    const ta = $('#wlBody'); if (o.replyTo){ ta.focus(); ta.setSelectionRange(0, 0); } else $('#wlTo').focus();
    $('#wlPane').oninput = () => { if (o.replyTo && Date.now() - this.lastTouch > 60000) { this.lastTouch = Date.now(); this.call('touch', {mid: o.replyTo}).catch(() => {}); } };
    $('#wlcCancel').onclick = () => this.leaveCompose(true);
    $('#wlSend').onclick = async () => {
      const b = $('#wlSend'); b.disabled = true;
      try {
        const r = await this.call('compose', {from: ($('#wlFrom') || {}).value, to: $('#wlTo').value, cc: $('#wlCc').value, subject: $('#wlSubj').value, body: $('#wlBody').value, replyTo: o.replyTo || '', files: o.files || [], direct: !!($('#wlDirOnly') || {}).checked});
        toast(r.review ? 'Sent to the Control Station for review.' : $('#wlDirOnly') && $('#wlDirOnly').checked ? 'In the Outbox. It goes when you call that station, or it calls you.' : 'In the Outbox. ' + note); if (o.sent) o.sent(r, $('#wlTo').value.trim());
        this.compose = null; await this.showList(); this.status();
      } catch(e){ toast(e.message, true); b.disabled = false; }
    };
  },
  async leaveCompose(clear){
    const o = this.compose; if (!o) return true;
    const typed = $('#wlBody') && ($('#wlBody').value.trim() !== (o.body || '').trim() || $('#wlSubj').value !== (o.subject || ''));
    if (typed && !await ASK.yes('Discard this message?')) return false;
    this.compose = null; this.mode = 'list';
    if (o.replyTo) try { this.pres = await this.call('release', {mid: o.replyTo}); } catch(e){ QUIET(e); }
    if (clear) this.renderList();
    return true;
  },
  // the Send as list: your callsign, then the tactical addresses
  asList(call, tac, cur){ return (call ? `<option value="${esc(call)}">${esc(call)} (your callsign)</option>` : '') + (tac.length ? tac.map(c => `<option value="${esc(c)}"${c === cur ? ' selected' : ''}>${esc(c)} (tactical address)</option>`).join('') : '<option value="" disabled>No tactical addresses set up</option>'); },
  async settings(){
    const s = await this.status() || {}; const host = $('#wlCfg'); if (!host) return;
    const rt = s.route === 'ask' || s.route === 'radio' ? s.route : 'auto', open = this.moreOpen || s.patGone || !s.pat;
    const ways = [{id:'telnet', n:'Internet', d:'This computer, or the linked CommsUnit that shares its internet', ok:!!s.online, st:s.online ? 'Ready' : 'No internet now'}]
      .concat((s.paths || []).filter(p => p.kind !== 'telnet').map(p => ({id:p.id, n:p.name, d:p.kind === 'po' ? 'On your network' : (p.aprs ? 'Shared with APRS. ' : p.far ? 'A linked station\'s radio. ' : '') + ({packet:'Packet', varafm:'VARA FM', varahf:'VARA HF. Gateways picked by distance and what worked', ardop:'ARDOP. Gateways picked by distance and what worked'}[p.kind] || p.kind) + (p.licensed ? ', licensed' : p.unlicensed ? ', unlicensed (slower)' : ''), ok:p.ready !== false, st:p.ready === false ? p.note || 'Not ready' : 'Ready'})));
    host.innerHTML = `${s.remote ? `<div class="note tip">Control Station (${esc(s.ncName || '')}) runs the Winlink sessions while it holds the shared mailbox.</div>` : ''}
      <div class="wlform wlset">
        <section><h3>1. Your Winlink account</h3><p class="hint">Winlink accounts have no SSID. <a href="https://winlink.org" target="_blank" rel="noopener">winlink.org</a> has the free accounts.</p>
          <div class="fields"><label>Callsign<input id="wsCall" value="${esc(s.call || '')}" maxlength="7"></label>
          <label>Winlink password<div class="row" style="gap:8px;flex-wrap:nowrap"><input id="wsPass" type="password" style="flex:1;min-width:0" maxlength="12" autocomplete="off" placeholder="${s.hasPassword ? 'Saved on this computer' : 'Your Winlink password'}"><button class="btn primary save" id="wsPassSave" type="button">${s.hasPassword ? 'Change password' : 'Save password'}</button></div></label></div>
          <div class="row" style="margin-top:10px"><button class="btn sm" type="button" id="wsTest">Check sign-in</button>${s.hasPassword ? '<button class="btn sm ghost" id="wsPassClr" type="button">Forget the password</button>' : ''}<span class="hint">Kept encrypted on this computer, never shown again and never sent to linked stations.</span></div><div class="wltest" id="wsTestOut" aria-live="polite"></div></section>
        <section><h3>2. Ways to send mail</h3><p class="hint">Found from your connections. Nothing to set up twice.</p>
          ${ways.map(w => `<div class="strow${w.ok ? '' : ' off'}"><div><b>${esc(w.n)}</b><span>${esc(w.d)}</span></div><span class="wlst ${w.ok ? 'ok' : ''}" data-wlwayst="${esc(w.id)}">${esc(w.st)}</span><button class="btn sm" type="button" data-wlway="${esc(w.id)}" aria-label="Test ${esc(w.n)}">Test</button></div>`).join('')}
          <div class="strow"><div><b>${ways.length > 1 ? 'Another radio' : 'A radio'}</b><span>Packet, VARA FM, VARA HF or ARDOP, or let Winlink borrow the APRS radio</span></div><button class="btn sm" type="button" data-gotoconn>Set up</button></div></section>
        <section><h3>3. Which to use</h3><p class="hint">You can still pick another way for any one session.</p>
          <div class="wldwho">${[['auto', 'Automatic', 'Internet first, then radio'], ['ask', 'Ask before radio', 'Internet by itself. It asks before it transmits'], ['radio', 'Radio only', 'For exercises, or to keep off the internet']].map(([v, n, d]) => `<button type="button" data-wlroute="${v}" aria-pressed="${rt === v}"><b>${n}</b><small>${d}</small></button>`).join('')}</div>
          <p class="hint" style="margin-top:8px">CommsUnit calls by radio by itself only gateways you star. On the Winlink page, pick a radio, then <b>Choose gateway</b>.</p></section>
        <details class="more" id="wsMore"${open ? ' open' : ''}><summary>More settings: tactical addresses, post office, pickup stations, Pat</summary><div class="wlform" style="padding:10px 0 0">
        <p class="hint" style="margin:0">Send as and how often to connect are on the <a href="#" id="wsToWl">Winlink page</a>.</p>
        <label>Tactical addresses (KARS and others)<input id="wsTac" value="${esc((s.tacticals || []).join(', '))}" placeholder="e.g. KARS-EOC, KARS-1"><span class="hint">Mail to these is fetched too, and you can send as them. 3 to 24 characters: at least 3 letters, then, if you like, a dash and letters or numbers. Register each one with Winlink first (winlink.org, Tactical Addresses).</span></label>
        ${s.approved ? `<div class="hint" style="margin:0">Frequencies approved before 3.74 still count as starred: <b>${esc(s.approved)}</b> MHz. <button class="btn sm ghost" type="button" id="wsApprClr">Remove them</button></div>` : ''}
        <label>Post office (optional)<input id="wsPO" value="${esc(s.postOffice || '')}" placeholder="host:port of a Winlink post office on your LAN or mesh, like 10.0.0.5:8772"><span class="hint">An RMS Relay set up as a local post office. Automatic tries it right after the internet.</span></label>
        <label>Message Pickup Stations<div class="small" id="wsMpsList">${(s.mps || []).length ? 'Yours: <b>' + s.mps.map(esc).join(', ') + '</b>' : 'None set yet.'}</div>
          <div class="row" style="gap:8px;flex-wrap:wrap"><input id="wsMpsAdd" placeholder="HF gateway callsign, like W7SRZ" style="max-width:240px"><button class="btn sm" type="button" id="wsMpsBtn">Add</button><button class="btn sm ghost" type="button" id="wsMpsRef">Check with Winlink</button><button class="btn sm ghost" type="button" id="wsMpsClr">Clear all</button></div>
          <span class="hint">Where your mail waits when the internet is down. Pick up to three HF gateways you can reach by radio.</span></label>
        <details class="hint" style="margin:0"><summary>How Message Pickup Stations work</summary><p style="margin:6px 0">Normally all Winlink mail goes through servers on the internet, and any gateway can hand you yours. If the internet is down over a wide area, some HF gateways still pass mail to each other by radio (the Hybrid network). They need to know where to leave yours: at your Message Pickup Stations.</p><p style="margin:6px 0">Set them now, while the internet works. In an outage, Automatic calls them and asks for radio-only mail. People writing to you don't have to do anything. Choose the same ones as your group, so you all know where mail is waiting.</p></details>
        ${s.ardop ? `<div class="hint" style="margin:0">The ARDOP modem you run yourself at <b>${esc(s.ardop)}</b> still works. ARDOP is a connection now: add it to your HF radio in Configuration > Radios and feeds, and CommsUnit runs the modem. <button class="btn sm ghost" type="button" id="wsArClr">Remove the old one</button></div>` : ''}
        <div class="wlpat"><b>Pat, the Winlink client</b><div class="row" style="gap:8px;align-items:center;flex-wrap:wrap"><span>${s.pat ? (s.ownPat ? 'Ready: your own copy' : 'Ready' + (s.patVersion ? ' (' + esc(s.patVersion) + ')' : '')) : s.patGone ? 'Missing' : 'Not installed yet'}</span>${s.pat ? '' : '<button class="btn sm" id="wsPat" type="button">Download Pat</button>'}</div>
          ${s.patGone ? `<span class="hint" style="color:var(--amber)">Windows Security may have removed Pat (pat.exe), most likely a false positive. Open Windows Security › Virus &amp; threat protection › Protection history, find pat.exe and choose Allow on device, or download it again here.</span>` : ''}<span class="hint">${s.ownPat ? 'You update your own copy yourself.' : 'Kept up to date by <b>Update everything</b> on the Network page, and included in the Go-kit.'} Free, open-source software by LA5NTA (github.com/la5nta/pat).</span>
          <details${s.ownPat ? ' open' : ''}><summary class="small">Use a pat.exe I already have</summary><input id="wsPatPath" aria-label="Where Pat is" value="${s.ownPat ? esc(s.patPath) : ''}" placeholder="The full path to pat.exe"></details></div>
        </div></details>
        <div class="wlacts"><button class="btn primary save" id="wsSave" type="button">Save</button></div>
      </div>`;
    $('#wsMore').ontoggle = () => { this.moreOpen = $('#wsMore').open; };
    const ac = $('#wsApprClr'); if (ac) ac.onclick = async () => { try { await api('/api/winlink', {action:'settings', approved:''}); this.settings(); } catch(e){ toast(e.message, true); } };
    const ar = $('#wsArClr'); if (ar) ar.onclick = async () => { try { await api('/api/winlink', {action:'settings', ardop:''}); this.settings(); } catch(e){ toast(e.message, true); } };
    $('#wsToWl').onclick = e => { e.preventDefault(); go('winlink'); };
    const mps = async (act) => { const b = $('#wsMpsList'); b.textContent = 'Asking Winlink…';
      try { const r = await this.call('mps', {act, call: $('#wsMpsAdd').value}); b.innerHTML = (r.mine || []).length ? 'Yours: <b>' + r.mine.map(esc).join(', ') + '</b>' : 'None set.'; if (r.hybrid) b.innerHTML += ` <span class="muted">· ${r.hybrid} Hybrid stations known</span>`; if (r.error) toast(r.error, true); if (act === 'add') $('#wsMpsAdd').value = ''; }
      catch(e){ b.textContent = ''; toast(e.message, true); } };
    $('#wsMpsBtn').onclick = () => mps('add'); $('#wsMpsRef').onclick = () => mps('list'); $('#wsMpsClr').onclick = async () => { if (await ASK.yes('Clear all your Message Pickup Stations with Winlink?')) mps('clear'); };
    $('#wsPassSave').onclick = async () => { try { await api('/api/winlink', {action:'setPassword', password: $('#wsPass').value}); $('#wsPass').value = ''; toast('Winlink password saved.'); this.fixing = false; await this.settings(); const n = ((this.st || {}).counts || {}).out || 0; if (n && !(this.st || {}).remote && await ASK.yes('Password saved. Send the ' + n + ' message' + (n === 1 ? '' : 's') + ' waiting in the Outbox now?', 'Send now')) this.sendNow(); } catch(e){ toast(e.message, true); } };
    const clr = $('#wsPassClr'); if (clr) clr.onclick = async () => { if (!await ASK.yes('Forget the saved Winlink password?')) return; try { await api('/api/winlink', {action:'clear'}); this.settings(); } catch(e){ toast(e.message, true); } };
    if ($('#wsPat')) $('#wsPat').onclick = async () => { const b = $('#wsPat'); b.disabled = true; b.textContent = 'Downloading…'; try { await api('/api/winlink', {action:'installPat'}); toast('Pat is ready.'); this.settings(); } catch(e){ toast(e.message, true); b.disabled = false; b.textContent = 'Download Pat'; } };
    $('#wsSave').onclick = async () => { try { this.st = await api('/api/winlink', {action:'settings', call: $('#wsCall').value, tactical: $('#wsTac').value, patPath: $('#wsPatPath').value, postOffice: $('#wsPO').value}); toast('Winlink settings saved.'); this.settings(); } catch(e){ toast(e.message, true); } };
  },
  // 3.92.0: the setup's own buttons
  async route(v){ try { this.st = await api('/api/winlink', {action:'settings', ...(v === 'auto' ? {via:'auto', route:'auto'} : {via:'default', route:v})}); $$('[data-wlroute]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.wlroute === v))); this.renderStat(); } catch(e){ toast(e.message, true); } },
  async way(b){ const id = b.dataset.wlway, o = b.parentElement.querySelector('[data-wlwayst]'); b.disabled = true; o.textContent = 'Checking…'; let r; try { r = id === 'telnet' ? await this.call('test', {step:'server'}) : await this.call('testWay', {path:id}); } catch(e){ r = {ok:false, say:e.message}; } o.textContent = r.say || r.text || ''; o.classList.toggle('ok', !!r.ok); b.disabled = false; },
  // 3.73.0: from a form: send what's waiting, or fix a password Winlink refused
  sendNow(){ if (this.go1 || this.viaPath()) go('winlink'); $('#wlSync').click(); setTimeout(() => FORMS.wlRedraw(), 600); },
  fixPassword(){ this.fixing = true; this.goSettings(); setTimeout(() => { const p = $('#wsPass'); if (p) { p.scrollIntoView({block:'center'}); p.focus(); } }, 900); },
  goSettings(){ go('setup'); setTimeout(() => { try { CFM.opened.add('Winlink'); CFM.show('aprs', true); CFM.openSection('Winlink'); } catch(e){ QUIET(e); } }, 50); },
  onEvent(ev){
    setTimeout(() => FORMS.wlCheck(), 400); WLD.event();
    const s = ev.state || {};
    if (s.claims) { this.pres = {claims: s.claims, readers: s.readers || {}}; }
    if (s.what === 'session' && s.busy && this.st) { this.st.busy = true; this.via = s.gw ? s.gw + ' by ' + s.via : ''; this.renderStat(); return; }
    if (s.what === 'session') this.status().then(() => { if (this.mode === 'gw' && this.st && !this.st.busy) this.gateways(false, true); });   // 3.46.3: Last time, as soon as a session ends
    clearTimeout(this.evT); this.evT = setTimeout(() => { if (s.what && s.what !== 'reading' && s.what !== 'claim') { this.status(); this.load(); if (s.what === 'ask' && (this.st || {}).asking) toast('No automatic way out for waiting Winlink mail: the Winlink page asks which radio to use.'); } else { this.renderList(); this.renderChips(); } }, 250);
  }
};
document.querySelector('.wlboxes').addEventListener('click', async e => { const b = e.target.closest('[data-wlbox]'); if (!b) return; if (WLM.compose && !(await WLM.leaveCompose())) return; WLM.showList(b.dataset.wlbox); });
$('#wlFolders').addEventListener('click', async e => {
  const t = e.target.closest('button'); if (!t) return;
  if (t.dataset.wlbox) return;   // handled with the other folders
  if (t.hasAttribute('data-wlfnew')){ WLM.fedit = 'new'; WLM.renderFolders(); $('#wlfName').focus(); return; }
  if (t.dataset.wlfedit){ WLM.fedit = t.dataset.wlfedit; WLM.renderFolders(); return; }
  if (t.hasAttribute('data-wlfcancel')){ WLM.fedit = null; WLM.renderFolders(); return; }
  if (t.dataset.wlfsave !== undefined){ try { WLM.folders = await WLM.call('folderSave', {id: t.dataset.wlfsave, name: $('#wlfName').value, share: $('#wlfShare').value}); WLM.fedit = null; WLM.renderFolders(); toast('Folder saved.'); } catch(x){ toast(x.message, true); } return; }
  if (t.dataset.wlfdel){ if (!await ASK.yes('Delete this folder? It has to be empty.')) return; try { WLM.folders = await WLM.call('folderDel', {id: t.dataset.wlfdel}); WLM.fedit = null; if (WLM.box === t.dataset.wlfdel) WLM.showList('in'); else { WLM.renderFolders(); WLM.load(); } } catch(x){ toast(x.message, true); } }
});
$('#wlPane').addEventListener('click', async e => {
  const q = s => e.target.closest(s); let b;
  if (b = q('[data-wlmid]')) { WLM.undo = null; WLM.show(b.dataset.wlmid); return; }
  if (q('#wlEmpty')) { WLM.emptyArchive(); return; }
  if (q('[data-wlundo]')) { e.preventDefault(); const u = WLM.undo; WLM.undo = null; try { if (u) await u.run(); } catch(x){ toast(x.message, true); } WLM.showList(); return; }
  if (q('[data-wlback]')) { WLM.showList(); return; }
  if (q('[data-wlmv]')) { WLM.mvOpen = !WLM.mvOpen; WLM.renderActs(); return; }
  if (b = q('[data-wlto]')) { WLM.moveTo(b.dataset.wlto); return; }
  if (q('[data-wlmvnew]')) { const n = $('#wlmvNew').value.trim(); if (!n) { toast('Type a name for the folder.', true); return; } try { WLM.folders = await WLM.call('folderSave', {id:'', name:n, share:'none'}); const f = WLM.folders.find(x => x.name.toLowerCase() === n.toLowerCase()); await WLM.moveTo(f.id); } catch(x){ toast(x.message, true); } return; }
  if (q('[data-wlcopy]')) { const t = ((WLM.st || {}).sessLog || []).map(l => new Date(l.t).toLocaleTimeString() + ' ' + ({pat:'Pat: ', tx:'Sent: ', rx:'Heard: ', dw:'Dire Wolf: ', vr:'VARA: '}[l.k] || '') + l.x).join('\n'); try { await navigator.clipboard.writeText(t); toast('Copied.'); } catch(x){ toast('Couldn\'t copy: ' + x.message, true); } return; }
  if (WLM.mvOpen && !q('.wlmv')) { WLM.mvOpen = false; WLM.renderActs(); }
});
$('#wlPane').addEventListener('keydown', e => { if (e.key === 'Escape' && WLM.mvOpen) { WLM.mvOpen = false; if (document.activeElement) document.activeElement.blur(); WLM.renderActs(); } });
$('#wlPane').addEventListener('change', e => { if (e.target.id === 'wlPk') { WLM.allPk = e.target.checked; try { localStorage.setItem('dws.wlPk', WLM.allPk ? '1' : '0'); } catch(x){ QUIET(x); } $('#wlSessLog').classList.toggle('nopk', !WLM.allPk); } });
$('#wlSess').onclick = () => WLM.showSess();
$('#wlPick').onclick = () => WLM.gateways(false);
$('#wlPane').addEventListener('click', e => { const b = e.target.closest('[data-wla]'); if (b && !b.disabled) WLM.act(b.dataset.wla); });
// 3.30: name the APRS connection; move APRS onto another (sound card) connection
document.addEventListener('click', async e => {
  if (e.target.closest('[data-aprsrm]')) { CONN.removeAprs(); return; }
  if (e.target.closest('[data-aprsren]')) {
    const n = await ASK.text('Name for the APRS connection:', CONN.aprsName); if (n == null || !n.trim()) return;
    try { const r = await api('/api/connections', {aprsName:n.trim()}); CONN.aprsName = r.aprsName; CONN.render(); WLM.status && WLM.status(); toast('Renamed to ' + r.aprsName); } catch(x){ toast(x.message, true); }
    return;
  }
  if (e.target.closest('[data-aprsedit]')) { if (!devLoaded) await loadDevices(); CONN.openAprs(); return; }
  if (e.target.closest('[data-aprshand]')) { CFM.openSection('Radio and interface'); CFM.openSection('Sound card'); CFM.openSection('Push to talk'); CFM.openSection('TNC'); return; }
  if (e.target.closest('[data-aprscal]')) { CFM.openSection('Transmit level calibration'); return; }
  const m = e.target.closest('[data-cmkaprs]'); if (m) await CONN.makeAprs(m.dataset.cmkaprs);
});
CONN.makeAprs = async function(id){
  const x = this.list.find(c => c.id === id); if (!x) return;
  if (!CF.loaded) { toast('Open Configuration once so CommsUnit has direwolf.conf loaded, then try again.', true); return; }
  const kissNow = !!(KTNC.cfg && KTNC.cfg.type === 'kiss');
  const ty = $('#cPttType').value, toData = {'RTS':'rts', 'DTR':'dtr', 'cat':'cat', '':'vox'}, toAprs = {rts:'RTS', dtr:'DTR', cat:'cat', vox:''};
  if (!kissNow && !(ty in toData)) { toast('The APRS connection\'s push to talk (' + ($('#cPttType').selectedOptions[0] || {}).textContent + ') can\'t become a data connection. Change it to RTS, DTR, CAT or none first.', true); return; }
  const sh = (WLM.st && WLM.st.aprsShare) || {};
  const msg = 'Move APRS to ' + x.name + '?\n\n' + x.name + ' becomes the APRS connection (its sound card and push to talk run APRS).\n' + (kissNow ? 'The hardware TNC stays set up, but APRS stops using it.' : this.aprsName + ' becomes a data connection with the APRS sound card and push to talk.') + '\n\nThe TNC restarts to pick up the change.';
  if (!await ASK.yes(msg)) return;
  const old = {name:this.aprsName, adevIn:$('#cAdevIn').value.trim(), adevOut:$('#cAdevOut').value.trim() || $('#cAdevIn').value.trim(), ptt:toData[ty] || 'vox', pttPort:$('#cPttPort').value.trim(), catProto:$('#cCatProto').value, catBaud:$('#cCatBaud').value, civ:$('#cCatCiv').value, radio:($('#rsRadio') || {}).value || ''};
  // the APRS form takes the data connection's sound card and push to talk
  const setv = (sel, v) => { const el = $(sel); if (!el) return; if (el.tagName === 'SELECT' && v && ![...el.options].some(o => o.value === v)) el.add(new Option(v, v)); el.value = v || ''; };
  setv('#cAdevIn', x.adevIn); setv('#cAdevOut', x.adevOut || x.adevIn); setv('#cPttType', toAprs[x.ptt || 'rts']); setv('#cPttPort', x.pttPort);
  if (x.ptt === 'cat') { setv('#cCatProto', x.catProto || 'icom'); setv('#cCatBaud', x.catProto === 'anytone' ? '115200' : (x.catBaud || '19200')); if (x.civ) setv('#cCatCiv', x.civ); }
  if (kissNow) { const r = $$('[name=tncType]').find(r => r.value === 'direwolf'); if (r) { r.checked = true; r.dispatchEvent(new Event('change', {bubbles:true})); } }
  formToText();
  // the data connection takes APRS's old place (unless APRS was on the hardware TNC)
  const list = this.list.filter(c => c.id !== id);
  if (!kissNow) list.push(Object.assign({}, x, {name:old.name, adevIn:old.adevIn, adevOut:old.adevOut, ptt:old.ptt, pttPort:old.pttPort, catProto:old.catProto, catBaud:old.catBaud, civ:old.civ, radio:old.radio,
    modes:[sh.on ? 'packet' : null, sh.vara ? 'varafm' : null].filter(Boolean).length ? [sh.on ? 'packet' : null, sh.vara ? 'varafm' : null].filter(Boolean) : ['packet'], iface:'sound'}));
  try {
    await api('/api/connections', {aprsName:'__moving__' + Date.now()});   // free the names for the swap
    if (await this.commit(list) === false) return;
    await api('/api/connections', {aprsName:x.name}); this.aprsName = x.name;
    const can = x.ptt === 'cat';
    await api('/api/winlink', {action:'settings', aprsShare: can && (x.modes || []).includes('packet') ? '1' : '0', aprsVara: can && (x.modes || []).includes('varafm') ? '1' : '0'});
    $('#cfText').value = CF.text; await CF.saveFile();
    await this.load(); cfToForm && cfToForm();
    toast('APRS now runs on ' + x.name + '.');
  } catch(err){ toast(err.message, true); await this.load(); }
};
// 3.29: the APRS paused chip, and the sharing settings on the APRS card in Connections
const APRSP = {
  since:0, t:null,
  show(st){
    const c = $('#chipAprsPause'); if (!c) return; const on = !!(st && (st.quiet || st.held));
    if (on && !this.since) this.since = Date.now(); if (!on) this.since = 0;
    c.hidden = !on; c.classList.toggle('bad', !!(st && st.held && !st.manual));
    c.title = on ? (st.held ? 'APRS transmitting is off until ' : 'Winlink is using ') + (st.name || 'the APRS connection') + (st.held ? ' is back on the APRS frequency' : '') + '. Click for the Winlink page.' : '';
    const upd = () => { if (!this.since) return; const m = Math.floor((Date.now() - this.since) / 60000);
      c.querySelector('span').textContent = (st.held && st.manual ? 'APRS paused: tune the radio back' : st.held ? 'APRS off: radio not back' : 'APRS paused: Winlink' + (st.mode === 'vara' ? ' on VARA FM' : '')) + (m ? ' · ' + m + ' min' : ''); };
    clearInterval(this.t); if (on) { upd(); this.t = setInterval(upd, 30000); }
  }
};
$('#chipAprsPause').addEventListener('click', () => { const b = document.querySelector('[data-go=winlink]'); if (b) b.click(); });
document.addEventListener('change', e => {
  const t = e.target;
  if (t.matches('[data-share]')) CONN.share({[t.dataset.share]: t.checked ? '1' : '0'});
  else if (t.matches('[data-sharefreq]')) CONN.share({aprsFreq: t.value});
  else if (t.matches('[data-sharefm]')) CONN.share({aprsVaraFm: t.value});
  else if (t.matches('[data-shareport]')) CONN.share({aprsVaraPort: t.value});
});
document.addEventListener('click', async e => {
  if (e.target.closest('[data-gotoconn]')) { e.preventDefault(); const b = document.querySelector('[data-go=setup]'); if (b) b.click(); setTimeout(() => { const p = $('#connPanel'); if (p) p.scrollIntoView({behavior:'smooth'}); }, 300); return; }
  const v = e.target.closest('[data-sharevara]'); if (!v) return; v.disabled = true; v.textContent = 'Working…';
  try { const r = await api('/api/winlink', {action:'mail', op:'aprsVaraSetup', args:{open:true}}); toast((r.result || r).message || 'Done'); } catch(x){ toast(x.message, true); }
  await WLM.status(); CONN.render();
});
$('#wlBanner').addEventListener('click', async e => {
  const b = e.target.closest('[data-wlaprs]'); if (!b) return; b.disabled = true; b.textContent = 'Tuning back…';
  try { await WLM.call('aprsRetry', {}); toast('APRS is on again.'); } catch(x){ toast(x.message, true); }
  await WLM.status(); WLM.renderStat();
});
$('#wlPane').addEventListener('click', async e => {
  const b = e.target.closest('[data-wlview]'); if (!b || !WLM.cur) return; const m = WLM.cur;
  try { const r = await WLM.call('file', {box:m.box, mid:m.mid, i:b.dataset.wlview}); if (!await WLF.leave()) return; go('forms'); await WLF.receive(r.b64, m); } catch(x){ toast(x.message, true); }
});
$('#wlPane').addEventListener('click', async e => {
  const b = e.target.closest('[data-wlform]'); if (!b || !WLM.cur) return;
  try {
    const r = await WLM.call('file', {box: WLM.cur.box, mid: WLM.cur.mid, i: b.dataset.wlform});
    const j = JSON.parse(decodeURIComponent(escape(atob(r.b64))));
    if (j.commsunit !== 'ics-form' || !FORMDEFS[j.type]) throw new Error('That attachment isn\'t an ICS form this version knows.');
    if (!await WLF.leave()) return; go('forms'); const m = WLM.cur, f = await api('/api/forms', {action:'keep', id:'wl-' + m.mid, type:j.type, data:j.data || {}, subject:FORMS.subject(j.type, j.data || {}), ts:m.ts, fromName:m.from, wlMid:m.mid}); FORMS.onEvent(f); FORMS.box = f.dir === 'in' ? 'in' : FORMS.box; FORMS.open(f.id, true);
  } catch(x){ toast(x.message, true); }
});
$('#wlNew').onclick = async () => { if (WLM.compose && !(await WLM.leaveCompose())) return; WLM.startCompose({}); };
$('#wlSetBtn').onclick = () => WLM.goSettings();
$('#wlSync').onclick = async () => {
  if ($('#wlSync').classList.contains('stop')) {
    if (Date.now() - (+$('#wlSync').dataset.since || 0) < 700) return;   // the second half of a double-click
    WLM.stopped = true; WLM.renderStat();
    try { await WLM.call('stop'); } catch(e){ WLM.stopped = false; WLM.renderStat(); toast(e.message, true); } return;
  }
  const s = WLM.st;
  if (WLM.go1) { WLM.connect(WLM.go1.url, WLM.go1.gw, WLM.go1.path); return; }
  if (WLM.viaPath()) { WLM.gateways(false); return; }
  if (s && !s.remote && s.via !== 'telnet') { try { const r = await WLM.call('route'); toast(r && r.busy ? 'A session is already running.' : r && r.ask ? (r.ask.length ? 'No automatic way out right now: choose how to send it at the top of the page.' : 'No way out right now: no internet, and no radio is ready.') : 'Sending by ' + ((r && r.label) || 'the best way') + '…', !!(r && r.ask)); WLM.status(); } catch(e){ toast(e.message, true); } return; }
  try { const r = await WLM.call('sendNow'); toast(r && r.busy ? 'A session is already running.' : 'Winlink session started.'); } catch(e){ toast(e.message, true); }
};
$('#wlEvery').onchange = async () => { const v = $('#wlEvery').value; $('#wlEvery').blur(); try { WLM.st = await api('/api/winlink', {action:'settings', auto:v}); } catch(e){ toast(e.message, true); await WLM.status(); } WLM.renderStat(); };
setInterval(() => { if (WLM.st && WLM.on()) WLM.timer(); }, 5000);
$('#wlAs').onchange = async () => { const v = $('#wlAs').value; $('#wlAs').blur(); try { WLM.st = await api('/api/winlink', {action:'settings', sendAs:v}); } catch(e){ toast(e.message, true); await WLM.status(); } WLM.renderStat(); };
$('#wlVia').onchange = async () => { const v = $('#wlVia').value; $('#wlVia').blur(); try { WLM.st = await api('/api/winlink', {action:'settings', ...(v === 'ask' || v === 'radio' || v === 'fixed' ? {via:'default', route:v} : v === 'auto' ? {via:v, route:'auto'} : {via:v})}); } catch(e){ toast(e.message, true); await WLM.status(); } WLM.renderStat(); if (WLM.mode === 'gw') { if (WLM.viaPath()) WLM.gateways(false); else WLM.showList(); } };
document.addEventListener('click', e => {
  const a = e.target.closest('[data-wlask]'); if (a) { const c = ((WLM.st || {}).asking || [])[+a.dataset.wlask]; if (c) WLM.connect(c.url, c.gw, c.path); return; }
  if (e.target.closest('[data-wlaskno]')) { WLM.call('askDismiss').then(() => WLM.status()).catch(() => {}); }
});
$('#wlPane').addEventListener('click', e => {
  const c = e.target.closest('[data-wlgwc]'); if (c) { WLM.connect(c.dataset.wlgwc, c.dataset.wlgwn, null, $('#wlRO') && $('#wlRO').checked); return; }
  const f = e.target.closest('[data-wlstar]'); if (f) { const [star, starKind, starDial] = f.dataset.wlstar.split('|'), k = f.dataset.wlstar; api('/api/winlink', {action:'settings', star, starKind, starDial, starOn:String(f.getAttribute('aria-pressed') !== 'true')}).then(async st => { WLM.st = st; WLM.renderStat(); await WLM.gateways(false, true); const b = $(`[data-wlstar="${CSS.escape(k)}"]`); if (b) b.focus({preventScroll:true}); }).catch(x => toast(x.message, true)); return; }
  if (e.target.closest('[data-wlgwref]')) { WLM.gateways(true); return; }
  if (e.target.closest('[data-wlgwgo]')) { const call = ($('#wlGwCall').value || '').trim().toUpperCase(); if (!/^[A-Z0-9]{3,7}(-\d{1,2})?$/.test(call)) { toast('Type a gateway callsign, like K7KCR-10.', true); return; }
    const k = (WLM.viaPath() || {}).kind; WLM.connect((k === 'packet' ? 'ax25' : k) + ':///' + call, call, null, $('#wlRO') && $('#wlRO').checked); }
});
setTimeout(() => WLM.status().then(() => WLM.load()), 2500);

document.querySelector('.ftabs').addEventListener('click', e => { const b = e.target.closest('[data-fbox]'); if (b) { FORMS.box = b.dataset.fbox; FORMS.render(); } });
$('#fmList').addEventListener('click', async e => { const x = e.target.closest('[data-fdel]'); if (x) { FORMS.dropDraft(x.dataset.fdel); return; } const b = e.target.closest('[data-fid]'); if (b && await WLF.leave()) FORMS.open(b.dataset.fid); });
$('#fmPane').addEventListener('click', async e => {
  const t = e.target;
  if (t.id === 'fmSend') FORMS.save(true); else if (t.id === 'fmSave') FORMS.save(false); else if (t.id === 'fmReply') FORMS.reply(); else if (t.id === 'fmPrint') FORMS.print();
  else if (t.id === 'fmCopy') FORMS.newForm(FORMS.cur.type, FORMS.cur.data);

  else if (t.id === 'fm309fill') FORMS.fill309();
  else if (t.id === 'fmDel' && FORMS.cur.dir === 'draft') FORMS.dropDraft(FORMS.cur.id);
  else if (t.id === 'fmDel') { if (!await ASK.yes('Delete this form from this station? Copies already sent stay where they are.')) return; try { await api('/api/forms', {action:'delete', id:FORMS.cur.id}); FORMS.onGone(FORMS.cur.id); } catch(x){ toast(x.message, true); } }
  else if (t.dataset.addrows) FORMS.addRows(t.dataset.addrows, 5);
  else if (t.dataset.addnow) { const f = FORMDEFS[FORMS.cur.type].fields.find(x => x.k === t.dataset.addnow), n = new Date(); FORMS.addRows(f.k, 1, f.cols.map((c, i) => i === f.now ? (f.tm ? n.toTimeString().slice(0, 5) : localDay(n) + ' ' + n.toTimeString().slice(0, 5)) : '')); }
});
document.addEventListener('click', e => { const b = e.target.closest('[data-wlclose]'); if (b) WLM.closeOther(b); });
