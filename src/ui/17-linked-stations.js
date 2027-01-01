const NC = {
  d:null,
  async act(op, on){ try { LINK.d = await api('/api/links', {action:'nc', op, on:on ? 'true' : 'false'}); LINK.render(); } catch(e){ toast(e.message, true); } },
  btn(d){
    const b = $('#ncBtn'); if (!b) return;
    const linked = d && d.on && (d.peers || []).some(p => p.state === 'connected');
    b.hidden = !(d && d.on) || (!linked && !(d.nc && d.nc.me));
    const n = d && d.nc;
    let text, cls = '', title;
    if (n && n.me && d.ncRequest) { text = 'Release Control Station'; cls = 'release'; title = d.ncRequest + ' asks to be the Control Station. Click to hand it over.'; b.dataset.op = 'release'; }
    else if (n && n.me) { text = '★ Control Station'; cls = 'held'; title = 'This station is the Control Station.'; b.dataset.op = 'panel'; }
    else if (n) { text = d.ncRequested ? 'Control Station requested…' : 'Request Control Station'; cls = 'req'; title = n.name + ' is the Control Station. Click to ask for it.'; b.dataset.op = d.ncRequested ? 'panel' : 'request'; }
    else { text = 'Become the Control Station'; title = 'No linked CommsUnit is the Control Station. Click to take it.'; b.dataset.op = 'become'; }
    b.textContent = text; b.className = 'chip ncbtn ' + cls; b.title = title; if (CFM.ready) CFM.status();
  },
  panel(d){
    if (!d || !d.on) return '';
    const n = d.nc, bk = d.backup;
    const who = n ? (n.me ? '<b>This station is the Control Station.</b>' : '<b>' + esc(n.name) + '</b> is the Control Station.') : 'No station is the Control Station. Everything works without one; use <b>Become the Control Station</b> at the top to coordinate.';
    const bkTxt = n ? (bk ? (bk.me ? ' <b>This station</b> is the backup: it takes over if the Control Station can\'t be reached for 2 minutes.' : ' Backup: <b>' + esc(bk.name) + '</b>.') : ' No backup yet: chosen automatically from the linked stations.') : '';
    const acts = [n && n.me ? '<button class="btn sm ghost" data-ncop="stepDown">Stop being the Control Station</button>' : '', d.bkDecline ? '<button class="btn sm ghost" data-ncbk="false">Let this station be the backup again</button>' : bk && bk.me ? '<button class="btn sm ghost" data-ncbk="true">Decline being the backup</button>' : ''].filter(Boolean).join('');
    const callRow = n && n.me
      ? `<div class="row" style="gap:8px;align-items:center;margin-top:8px;flex-wrap:wrap"><label class="small" for="ncCall">Objects from every station go out as</label><input id="ncCall" class="mono" style="width:130px" placeholder="each station's own" value="${esc(d.ncObjCall || '')}"><button class="btn sm" data-ncsetcall="nc">Set</button><span class="hint">A club or organization call such as KC7Z, or blank for each station's own.</span></div>`
      : !n ? `<div class="row" style="gap:8px;align-items:center;margin-top:8px;flex-wrap:wrap"><label class="small" for="ownCall">This station's objects go out as</label><input id="ownCall" class="mono" style="width:130px" placeholder="${esc(MY.call || 'your call')}" value="${esc(d.ownObjCall || '')}"><button class="btn sm" data-ncsetcall="own">Set</button><span class="hint">Your own call, or a club call you're authorized to use. The Control Station's choice replaces this while there is one.</span></div>` : '';
    return `<div style="margin-top:12px;padding-top:10px;border-top:1px solid var(--line)"><h4 style="margin:0 0 4px;font-size:13px">Control Station</h4><div class="small">${who}${bkTxt}</div>${acts ? `<div class="row" style="gap:8px;margin-top:6px">${acts}</div>` : ''}${callRow}${n && n.me ? OREQ.settings(d) : ''}</div>`;
  },
  // notices that need the operator: a request to this Control Station, or this station chosen as the backup
  show(d){
    this.d = d; this.btn(d); this.callLine(d);
    const el = $('#ncNote'); if (!el || !d) return;
    if (d.nc && d.nc.me && d.ncRequest) {
      el.className = 'note tip ncnote'; el.hidden = false;
      el.innerHTML = `<b>${esc(d.ncRequest)} asks to be the Control Station.</b> <span class="row" style="display:inline-flex;gap:8px;margin-left:8px"><button class="btn sm primary" data-ncop="release">Release Control Station</button><button class="btn sm ghost" data-ncop="keep">Keep it</button></span>`;
    } else if (d.backup && d.backup.me && sessionStorage.getItem('dws.bkSeen') !== '1' && !d.unattended) {
      el.className = 'note tip ncnote'; el.hidden = false;
      el.innerHTML = `<b>This station is the Backup Control Station.</b> It was chosen automatically, as the linked station best placed to reach the others. If ${d.nc ? esc(d.nc.name) : 'the Control Station'} can't be reached for 2 minutes, this station takes over. <span class="row" style="display:inline-flex;gap:8px;margin-left:8px"><button class="btn sm" data-ncbkok>OK</button><button class="btn sm ghost" data-ncbk="true">Decline</button></span>`;
    } else el.hidden = true;
  },
  // "Your objects are being sent as …" on the object list
  callLine(d){
    const el = $('#objCallLine'); if (!el) return;
    if (d && d.objCall) {
      const oc = String(d.objCall).toUpperCase().split('-')[0], mine = String(MY.call || '').toUpperCase().split('-')[0], al = (typeof ISTX !== 'undefined' && ISTX.st && ISTX.st.also) || {};
      const isNote = oc && oc !== mine && !(al.call === oc && al.hasPass) ? ` By radio they go out as usual; APRS-IS needs ${esc(oc)}'s passcode (Configuration, Internet (APRS-IS), Also send as).` : '';
      el.hidden = false; el.innerHTML = `Your objects are being sent as <b>${esc(d.objCall)}</b>${d.objCallFrom === 'nc' ? ' (chosen by the Control Station' + (d.nc && !d.nc.me ? ', ' + esc(d.nc.name) : '') + ')' : ''}.${isNote}`; }
    else el.hidden = true;
  },
  onEvent(ev){
    const m = {became:'This station is now the Control Station.', requested:'Asked ' + (ev.to || 'the other station') + ' to hand over the Control Station.', released:(ev.to || 'The other station') + ' is the Control Station now.',
      given:'This station is now the Control Station (handed over by ' + (ev.from || 'the previous Control Station') + ').', denied:(ev.by || 'The Control Station') + ' stays the Control Station.',
      tookOver:'This station took over as the Control Station: ' + (ev.from || 'the one before') + ' couldn\'t be reached for 2 minutes.', takenOver:(ev.by || 'Another station') + ' took over as the Control Station while this station couldn\'t be reached. Use Request Control Station to take it back.',
      yielded:(ev.by || 'Another station') + ' is the Control Station.', steppedDown:'This station stopped being the Control Station.', backup:'This station is now the Backup Control Station.', request:(ev.from || 'A station') + ' asks to be the Control Station.',
      call:ev.call ? 'Objects from every linked station now go out as ' + ev.call + '.' : 'Each station now sends objects under its own call.'}[ev.state];
    if (ev.state === 'backup') sessionStorage.removeItem('dws.bkSeen');
    if (m) toast(m, ev.state === 'takenOver' || ev.state === 'denied');
    LINK.load();
  }
};
document.addEventListener('click', e => {
  const b = e.target.closest('#ncBtn');
  if (b) { const op = b.dataset.op; if (op === 'panel') { go('setup'); CFM.show('link'); setTimeout(() => { const m = $('#lkMesh'); if (m) m.scrollIntoView({block:'center'}); }, 300); } else if (op === 'release') NC.act('release'); else NC.act(op); return; }
  const t = e.target.closest('[data-ncop],[data-ncbk],[data-ncbkok],[data-ncsetcall]'); if (!t) return;
  if (t.dataset.ncop) NC.act(t.dataset.ncop);
  else if (t.hasAttribute('data-ncbkok')) { sessionStorage.setItem('dws.bkSeen', '1'); NC.show(NC.d); }
  else if (t.dataset.ncbk) { sessionStorage.setItem('dws.bkSeen', '1'); NC.act('bkDecline', t.dataset.ncbk === 'true'); }
  else if (t.dataset.ncsetcall) { const w = t.dataset.ncsetcall, v = $(w === 'nc' ? '#ncCall' : '#ownCall').value;
    api('/api/links', {action:'objCall', which:w, call:v}).then(r => { LINK.d = r; LINK.render(); toast(v.trim() ? 'Objects will go out as ' + v.trim().toUpperCase() + '.' : 'Objects go out under each station\'s own call.'); }).catch(x => toast(x.message, true)); }
});

// Top-bar chip on every linked station: who the services host is, whether it's reachable, and data going to it.
const HOSTCHIP = {
  d:null, flashT:null, reloadT:null,
  show(d){
    this.d = d; const b = $('#hostChip'); if (!b) return;
    const g = d && d.gateway, linked = d && d.on && (d.linkedCount || 0) > 0;
    const so = $('#soChip');
    if (so) {   // Sign off while linked; Rejoin after signing off
      const off = !!(d && (d.on || d.linkOn) && d.signedOff);
      so.hidden = !(off || (linked && !d.signedOff));
      so.textContent = off ? 'Rejoin' : 'Sign off';
      so.className = 'chip sochip' + (off ? ' rejoin' : '');
      so.title = off ? 'Reconnect to the linked network and catch up on what you missed' : 'Disconnect from the linked network, for when you\'re leaving for somewhere off it';
    }
    if (d && d.signedOff) { b.hidden = true; return; }
    b.hidden = !linked; if (!linked) return;
    const a = d.hostAct || {}, bad = a.result === 'err';
    let txt, cls, tip;
    if (!g) { txt = d.gwAlone ? 'No services host' : 'Connected: choosing a host…'; cls = d.gwAlone ? 'red' : 'amber'; tip = d.gwAlone ? 'No linked station with internet can host services.' : 'A services host is chosen once a linked station has internet.'; }
    else if (g.me) { txt = 'Hosting for ' + d.linkedCount + ' station' + (d.linkedCount === 1 ? '' : 's'); cls = bad ? 'amber' : ''; }
    else { txt = 'Connected to: ' + g.name; cls = !g.reach ? 'red' : bad ? 'amber' : ''; }
    if (g) {
      const when = a.lastAt ? new Date(a.lastAt).toLocaleTimeString() : '';
      tip = g.me ? (a.lastAt ? 'Received from ' + (a.lastFrom || 'a linked station') + ' ' + when + ' (' + a.lastWhat + ')' : 'Nothing received from linked stations yet') + ' · ' + (a.count10 || 0) + ' items in the last 10 minutes · ' + (a.relayed10 || 0) + ' objects sent to APRS-IS for others since start'
        : (!g.reach ? g.name + ' can\'t be reached right now. ' : '') + (a.lastAt ? 'Last sent toward ' + g.name + ' ' + when + ' (' + a.lastWhat + ')' : 'Nothing sent to ' + g.name + ' yet') + ' · ' + (a.count10 || 0) + ' items in the last 10 minutes'
          + (a.result ? ' · last answer: ' + (a.result === 'ok' ? 'sent' : a.err) : '');
      if (g.me && a.result === 'err') tip += ' · last problem: ' + a.err;
    }
    b.className = 'chip hostchip' + (cls ? ' ' + cls : '') + (b.classList.contains('flash') ? ' flash' : '');
    b.querySelector('.htxt').textContent = txt; b.querySelector('.harr').textContent = g && g.me ? '⬇' : '⬆'; b.title = tip;
  },
  act(ev){
    const b = $('#hostChip'); if (b && !b.hidden && ev.dir !== 'result') { b.classList.add('flash'); clearTimeout(this.flashT); this.flashT = setTimeout(() => b.classList.remove('flash'), 600); }
    if (!this.reloadT) this.reloadT = setTimeout(async () => { this.reloadT = null; try { const d = await api('/api/links'); this.show(d); } catch(e){ QUIET(e); } }, ev.dir === 'result' ? 200 : 3000);
  }
};
setInterval(async () => { if (!HOSTCHIP.d || !(HOSTCHIP.d.on || HOSTCHIP.d.linkOn)) return; try { HOSTCHIP.show(await api('/api/links')); } catch(e){ QUIET(e); } }, 30000);
$('#soChip').addEventListener('click', async () => { if (LINK.d && LINK.d.signedOff) await LINK.rejoin(); else { LINK.d = LINK.d || HOSTCHIP.d; await LINK.signOff(); } try { HOSTCHIP.show(LINK.d); } catch(e){ QUIET(e); } });
$('#hostChip').addEventListener('click', () => { go('setup'); try { CFM.show('link', true); } catch(e){ QUIET(e); } setTimeout(() => { const h = [...document.querySelectorAll('#lkMesh h4')].find(x => /Services host/.test(x.textContent)); if (h) h.scrollIntoView({block:'center'}); }, 200); });
const GW = {
  d:null,
  panel(d){
    const g = d.gateway, hc = d.hostChosen;
    const how = g && hc && hc.id === g.id && hc.ok ? (hc.by === 'nc' ? ' (assigned by the Control Station)' : ' (volunteered)') : g ? ' (chosen automatically: fastest to the internet, then fewest hops)' : '';
    const who = g ? (g.me ? '<b>This station</b> is the services host' : '<b>' + esc(g.name) + '</b> is the services host') + how + '. It takes in APRS-IS and shares it with every linked CommsUnit.'
      : d.gwAlone ? '<span class="bad">No services host: this station declined, and no other linked CommsUnit has internet.</span>' : 'No services host yet: chosen automatically once a linked station has internet.';
    const fail = hc && !hc.ok ? `<div class="small bad" style="margin-top:4px">${esc(hc.name)} was ${hc.by === 'nc' ? 'assigned by the Control Station' : 'volunteered'} but hasn't passed its checks, so the automatic choice hosts for now.</div>` : '';
    const checks = (d.hostSelf || (hc && hc.me)) && (d.hostChecks || []).length ? `<ul class="small" style="margin:6px 0 0 18px;padding:0">${d.hostChecks.map(c => `<li>${c.ok ? '<span class="ok">✓</span>' : '<span class="bad">✗</span>'} ${esc(c.what)}: ${esc(c.detail)}</li>`).join('')}</ul>` : (d.hostSelf ? '<div class="hint">Checking this station…</div>' : '');
    const self = `<label class="check small" style="margin-top:8px"><input type="checkbox" data-hostself ${d.hostSelf ? 'checked' : ''}> Host services here</label><span class="hint" style="margin-left:6px">This station asks to host. It must have internet, log in to APRS-IS and reach every linked CommsUnit; it's checked every minute.</span><details class="small" style="margin-top:6px"><summary>What does the host do?</summary><p style="margin:6px 0">One linked CommsUnit, the services host, uses its internet for all of you. It takes in APRS-IS and shares it, sends your objects to APRS-IS, fetches weather and other internet data for stations without internet, and passes on the aircraft registry, the Light List and CommsUnit updates. One does it for all, so nothing arrives twice.</p><p style="margin:6px 0">You don't have to tick anything: CommsUnit picks the station with the best internet, and another one if that one goes away. Tick <b>Host services here</b> when this station should do it, such as an EOC that's always on.</p></details>`;
    const st = (d.stations || []).filter(x => x.reach != null);
    const pick = d.nc && d.nc.me ? `<div class="row" style="gap:8px;align-items:center;margin-top:8px;flex-wrap:wrap"><label class="small" for="hostPick">Control Station: services host</label><select id="hostPick" class="sm" style="width:auto"><option value="">Automatic</option><option value="${esc(d.id)}" ${d.hostPick === d.id ? 'selected' : ''}>This station (${esc(d.name)})</option>${st.map(x => `<option value="${esc(x.id)}" ${d.hostPick === x.id ? 'selected' : ''}>${esc(x.name || x.call)}</option>`).join('')}</select></div>` : '';
    const act = d.gwDecline ? '<button class="btn sm ghost" data-gwallow>Let this station host again</button>' : g && g.me ? '<button class="btn sm ghost" data-gwdecline>Decline</button>' : '';
    return `<div style="margin-top:12px;padding-top:10px;border-top:1px solid var(--line)"><h4 style="margin:0 0 4px;font-size:13px">Services host</h4><div class="small">${who}</div>${fail}${act ? `<div class="row" style="margin-top:6px">${act}</div>` : ''}${self}${checks}${pick}</div>`;
  },
  // A notice on the station that's chosen, with Decline; a warning when it declined and nobody else can do it.
  show(d){
    this.d = d; const el = $('#gwNote'); if (!el || !d) return;
    const g = d.gateway, dismissed = sessionStorage.getItem('dws.gwSeen') === '1';
    if (g && g.me && !dismissed && false) {   // 3.24: no notice that waits for a click; the host chip shows it, and its section has Decline
      el.className = 'note tip gwnote'; el.hidden = false;
      const hc = d.hostChosen, why = hc && hc.me && hc.ok ? (hc.by === 'nc' ? 'The Control Station assigned it' : 'you asked to host here') : 'it was chosen automatically, because it reaches the internet fastest of the linked CommsUnits';
      el.innerHTML = '<b>This station is the services host.</b> ' + why.charAt(0).toUpperCase() + why.slice(1) + '. It takes in APRS-IS and shares it with all the linked CommsUnits. <span class="row" style="display:inline-flex;gap:8px;margin-left:8px"><button class="btn sm" data-gwok>OK</button><button class="btn sm ghost" data-gwdecline>Decline</button></span>';
    } else if (d.gwAlone && sessionStorage.getItem('dws.gwAloneSeen') !== '1' && !d.unattended) {
      el.className = 'note warn gwnote'; el.hidden = false;
      el.innerHTML = '<b>No other internet connections are available.</b> This station declined to be the APRS-IS gateway, and no other linked CommsUnit has internet, so the linked stations get no APRS-IS. <span class="row" style="display:inline-flex;gap:8px;margin-left:8px"><button class="btn sm" data-gwallow>Be the gateway</button><button class="btn sm ghost" data-gwalonedismiss>Keep it off</button></span>';
    } else el.hidden = true;
  },
  onEvent(ev){
    if (ev.state === 'elected') { sessionStorage.removeItem('dws.gwSeen'); toast('This station is now the services host for the linked CommsUnits. To decline, click the host chip at the top.'); }
    if (ev.state === 'stepped' && ev.to) toast('Services host moved to ' + ev.to + '.');
    if (ev.state === 'hostFailed') toast('This station can\'t host services right now: ' + ev.why + '. The automatic choice hosts until it passes.', true);
    LINK.load();
  },
  async decline(on){ try { LINK.d = await api('/api/links', {action:'gwDecline', on:on ? 'true' : 'false'}); sessionStorage.removeItem('dws.gwAloneSeen'); toast(on ? 'Declined. Another linked station with internet takes over, if there is one.' : 'This station can be the gateway again.'); setTimeout(() => LINK.load(), 2500); LINK.render(); } catch(e){ toast(e.message, true); } }
};
document.addEventListener('change', e => {
  if (e.target.matches('[data-hostself]')) api('/api/links', {action:'hostSelf', on:e.target.checked ? 'true' : 'false'}).then(r => { LINK.d = r; LINK.render(); toast(e.target.checked ? 'Checking whether this station can host. It takes over once the checks pass.' : 'This station no longer asks to host.'); setTimeout(() => LINK.load(), 4000); }).catch(x => toast(x.message, true));
  if (e.target.id === 'hostPick') api('/api/links', {action:'hostPick', id:e.target.value}).then(r => { LINK.d = r; LINK.render(); toast(e.target.value ? 'Services host assigned. It takes over once its checks pass.' : 'The services host is chosen automatically again.'); }).catch(x => toast(x.message, true));
});
document.addEventListener('click', e => {
  const t = e.target.closest('[data-gwdecline],[data-gwallow],[data-gwok],[data-gwalonedismiss]'); if (!t) return;
  e.preventDefault();
  if (t.hasAttribute('data-gwdecline')) GW.decline(true);
  else if (t.hasAttribute('data-gwallow')) GW.decline(false);
  else if (t.hasAttribute('data-gwok')) { sessionStorage.setItem('dws.gwSeen', '1'); GW.show(GW.d); }
  else { sessionStorage.setItem('dws.gwAloneSeen', '1'); GW.show(GW.d); }
});

/* ---- CommsUnit chat between linked CommsUnits */
const CHAT = {
  list:[], me:'', cur:'*', loaded:false, groups:[], form:null,
  async load(){ try { const r = await api('/api/chat'); this.list = r.list || []; this.me = r.me || ''; this.groups = r.groups || []; this.loaded = true; } catch(e){ return; } this.render(); },
  thread(e){ return e.dir === 'out' ? (e.to || '*') : (e.to === '*' || /^g:/.test(e.to || '') ? e.to : e.from); },
  group(k){ return this.groups.find(g => g.id === k); },
  read(){ try { return JSON.parse(localStorage.getItem('dws.chatRead') || '{}'); } catch(e){ return {}; } },
  markRead(k){ const r = this.read(); r[k] = Date.now(); try { localStorage.setItem('dws.chatRead', JSON.stringify(r)); } catch(e){ QUIET(e); } },
  unread(k){ const r = this.read()[k] || 0; return this.list.filter(e => e.dir === 'in' && this.thread(e) === k && e.ts > r).length; },
  stations(){ const d = LINK.d || {}; return (d.stations || []).map(x => ({id:x.id, name:x.name || x.call || 'CommsUnit', call:x.call, reach:x.reach})); },
  name(k){ if (k === '*') return 'Everyone'; const g = this.group(k); if (g) return g.name; if (/^g:/.test(k)) { const o = this.list.find(x => x.to === k); return o ? o.toName : 'A group'; } const s = this.stations().find(x => x.id === k); if (s) return s.name; const e = this.list.find(x => this.thread(x) === k); return e ? (e.dir === 'in' ? e.fromName : e.toName) : 'CommsUnit'; },
  render(){
    const d = LINK.d || {}, on = !!d.on && ((d.peers || []).length > 0);
    $('#navChat').hidden = !on && !this.list.length;
    const tot = ['*'].concat(this.groups.map(x => x.id), this.stations().map(x => x.id)).reduce((a, k) => a + this.unread(k), 0);
    $('#chatBadge').textContent = tot || ''; $('#chatBadge').style.display = tot ? '' : 'none';
    if (!$('section[data-page="chat"]').classList.contains('on')) return;
    $('#chatOff').style.display = on ? 'none' : '';
    // 3.86.0: everyone, then your groups, then the stations. Messages from a group you left stay under the name it had.
    const gs = this.groups.map(g => g.id), st = this.stations().map(x => x.id); this.list.forEach(e => { const k = this.thread(e); if (k === '*') return; const l = /^g:/.test(k) ? gs : st; if (!l.includes(k)) l.push(k); });
    const conv = k => { const s = this.stations().find(x => x.id === k), g = this.group(k), n = this.unread(k), last = this.list.filter(e => this.thread(e) === k).slice(-1)[0];
      const sub = k === '*' ? 'Every linked CommsUnit' : g ? g.members.map(m => m.name).join(', ') || 'Only you' : /^g:/.test(k) ? 'You left this group' : s ? (s.call || '') + (s.reach == null ? ' · not reachable' : s.reach === 1 ? ' · direct' : ' · ' + s.reach + ' hops') : 'not linked now';
      return `<button class="conv${k === this.cur && !this.form ? ' on' : ''}" data-chatto="${esc(k)}"><b>${esc(this.name(k))}</b>${n ? ` <span class="chip">${n} new</span>` : ''}<span class="svcname">${esc(sub)}</span>${last ? `<span class="svcname">${esc((last.dir === 'out' ? 'You: ' : '') + last.text).slice(0, 60)}</span>` : ''}</button>`; };
    $('#chatConvs').innerHTML = `<div style="padding:10px 12px"><button class="btn primary" type="button" data-chatnew style="width:100%"${on ? '' : ' disabled'}>New group</button></div>` + conv('*') + (gs.length ? '<h3 class="convh">Groups</h3>' + gs.map(conv).join('') : '') + (st.length ? '<h3 class="convh">Stations</h3>' + st.map(conv).join('') : '');
    $('#chatForm').hidden = !this.form; ['#chatHead', '#chatBubbles', '#chatCompose'].forEach(x => { $(x).hidden = !!this.form; }); if (this.form) { this.drawForm(); return; }
    const grp = this.group(this.cur), left = /^g:/.test(this.cur) && !grp;
    $('#chatEdit').hidden = $('#chatLeave').hidden = !grp; $('#chatText').disabled = $('#chatSend').disabled = left;
    const msgs = this.list.filter(e => this.thread(e) === this.cur);
    $('#chatWho').textContent = this.name(this.cur);
    $('#chatInfo').textContent = this.cur === '*' ? 'Sent to every linked CommsUnit, including ones reached through another' : grp ? 'You' + grp.members.map(m => ', ' + m.name).join('') : left ? 'You\'re not in this group any more' : '';
    $('#chatText').placeholder = 'Message to ' + (this.cur === '*' ? 'everyone' : this.name(this.cur));
    $('#chatBubbles').innerHTML = msgs.length ? msgs.map(e => {
      const acks = e.acks || [];
      const st = e.dir === 'out' ? (acks.length ? `<small class="ok">✓ Delivered${grp && grp.members.length > 1 && grp.members.every(m => acks.includes(m.name)) ? ' to all ' + grp.members.length : this.cur === '*' || /^g:/.test(this.cur) ? ' to ' + esc(acks.join(', ')) : ''}</small>` : '<small>Waiting for delivery</small>') : '';
      return `<div class="bub${e.dir === 'out' ? ' me' : ''}">${e.dir === 'in' && (this.cur === '*' || /^g:/.test(this.cur)) ? `<b class="small">${esc(e.fromName)}</b><br>` : ''}${esc(e.text).replace(/\n/g, '<br>')}<small>${fmtTime(e.ts)}${e.dir === 'in' && e.fromCall ? ' · ' + esc(e.fromCall) : ''}</small>${st}<button type="button" class="bdel" data-chatdel="${esc(e.id)}" title="Delete this message" aria-label="Delete this message">✕</button></div>`; }).join('')
      : '<div class="empty">No messages yet. A station that was off or out of reach for up to 7 days gets what it missed when it links again.</div>';
    $('#chatClear').hidden = !msgs.length;
    const b = $('#chatBubbles'); b.scrollTop = b.scrollHeight;
  },
  // ---- groups: a name, and which stations are in it
  edit(id){ const g = this.group(id); this.form = {id:g ? g.id : '', name:g ? g.name : '', on:g ? g.members.map(m => m.id) : []}; this.drawn = null; this.render(); $('#cgName').focus(); },
  why(){ const f = this.form, n = $('#cgName').value.trim(); return !n ? 'Give it a name.' : this.groups.some(g => g.id !== f.id && g.name.toLowerCase() === n.toLowerCase()) ? 'You already have a group with that name.' : !$$('#chatForm [data-cgm]:checked').length ? 'Tick at least one station.' : ''; },
  check(){ const w = this.why(); $('#cgSave').disabled = !!w; $('#cgWhy').textContent = w; },
  drawForm(){
    const f = this.form, g = this.group(f.id), m = new Map(this.stations().map(s => [s.id, s])); (g ? g.members : []).forEach(x => { if (!m.has(x.id)) m.set(x.id, {id:x.id, name:x.name, gone:true}); });
    const old = s => !s.gone && !this.takes(s.id), sig = [...m.values()].map(s => s.id + s.name + s.reach + old(s)).join('|'); if (this.drawn === sig) return;
    const on = this.drawn == null ? f.on : $$('#chatForm [data-cgm]:checked').map(x => x.value), name = this.drawn == null ? f.name : $('#cgName').value; this.drawn = sig;
    $('#chatForm').innerHTML = `<h2 style="margin:0 0 4px">${f.id ? 'Change the group' : 'New group'}</h2><p class="hint" style="margin:0 0 14px">Only the stations you tick see what's written in the group.</p>
      <label class="l" for="cgName">Group name</label><input id="cgName" maxlength="24" placeholder="Such as Logistics" autocomplete="off" data-nosave value="${esc(name)}"><div class="l" style="margin-top:14px">Who is in it</div>
      ${[...m.values()].map(s => `<label class="check cgm"><input type="checkbox" data-cgm data-nosave value="${esc(s.id)}"${on.includes(s.id) ? ' checked' : ''}${old(s) && !on.includes(s.id) ? ' disabled' : ''}> <span>${esc(s.name)}</span><span class="small muted">${s.gone ? 'not linked now' : old(s) ? 'needs CommsUnit 3.86.0 or newer' : s.reach == null ? 'not reachable: gets it later' : s.call ? esc(s.call) : ''}</span></label>`).join('') || '<p class="muted">No linked CommsUnits yet.</p>'}
      <div class="row" style="gap:10px;margin-top:16px;align-items:center;flex-wrap:wrap"><button class="btn primary" type="button" id="cgSave">${f.id ? 'Save' : 'Make the group'}</button><button class="btn" type="button" id="cgNo">Cancel</button><span class="small" id="cgWhy" role="status" style="color:var(--amber)"></span></div>`;
    this.check();
  },
  // groups came with 3.86.0; a station that hasn't said its version yet counts as new enough
  takes(id){ const s = ((LINK.d || {}).stations || []).find(x => x.id === id), v = String((s || {}).ver || '').split('.').map(Number); return !s || !s.ver || v[0] > 3 || (v[0] === 3 && v[1] >= 86); },
  async saveGroup(){ if (this.why()) return; const b = $('#cgSave'); b.disabled = true; try { const g = await api('/api/chat', {action:'group', id:this.form.id, name:$('#cgName').value.trim(), members:$$('#chatForm [data-cgm]:checked').map(x => x.value)}); this.form = null; this.cur = g.id; await this.load(); $('#chatText').focus(); } catch(e){ toast(e.message, true); b.disabled = false; } },
  async leave(){ const g = this.group(this.cur); if (!g || !await ASK.yes('Leave ' + g.name + '?\n\nYou won\'t see new messages in it. Somebody in the group can add you again.', 'Leave')) return; try { await api('/api/chat', {action:'leave', id:g.id}); await this.load(); } catch(e){ toast(e.message, true); } },
  onGroups(ev){ if (ev.added) toast((ev.by || 'A linked station') + ' added you to the chat group ' + ev.added + '.'); this.load(); },
  open(k){ this.form = null; this.cur = k || '*'; this.markRead(this.cur); if (!this.loaded) this.load(); else this.render(); },
  onEntry(e){ if (this.list.some(x => x.id === e.id)) return; this.list.push(e); if ($('section[data-page="chat"]').classList.contains('on') && this.thread(e) === this.cur) this.markRead(this.cur); else if (e.dir === 'in') toast((/^g:/.test(e.to || '') ? e.toName + ', ' : 'Chat from ') + e.fromName + ': ' + e.text.slice(0, 80)); this.render(); },
  // 3.84.0: a message you wrote is deleted at every linked CommsUnit; one from somebody else, or a whole conversation, only here
  onGone(ids){ const n = this.list.length; this.list = this.list.filter(e => !ids.includes(e.id)); if (this.list.length !== n) this.render(); },
  async del(id){
    const e = id && this.list.find(x => x.id === id), who = this.cur === '*' ? 'everyone' : this.name(this.cur); if (id && !e) return;
    if (!await ASK.yes(!id ? 'Delete the whole conversation with ' + who + '?\n\nIt\'s deleted on this CommsUnit only. The other stations keep theirs.' : e.dir === 'out' ? 'Delete this message for everyone?\n\nIt\'s deleted here and at every linked CommsUnit with 3.84.0 or newer. Somebody may have read it already.' : 'Delete this message?\n\nIt\'s deleted on this CommsUnit only.', 'Delete')) return;
    try { await api('/api/chat', id ? {action:'delete', id} : {action:'delete', thread:this.cur}); await this.load(); } catch(x){ toast(x.message, true); }
  },
  onAck(id, by){ const e = this.list.find(x => x.id === id); if (!e) return; e.acks = e.acks || []; if (!e.acks.includes(by)) e.acks.push(by); this.render(); },
  async send(){
    const t = $('#chatText').value.trim(); if (!t) return;
    try { const e = await api('/api/chat', {to:this.cur, text:t}); $('#chatText').value = ''; this.onEntry(e); } catch(x){ toast(x.message, true); }
  }
};
$('#chatSend').onclick = () => CHAT.send();
$('#chatClear').onclick = () => CHAT.del('');
$('#chatEdit').onclick = () => CHAT.edit(CHAT.cur);
$('#chatLeave').onclick = () => CHAT.leave();
$('#chatConvs').addEventListener('click', e => { if (e.target.closest('[data-chatnew]')) CHAT.edit(''); });
$('#chatForm').addEventListener('input', () => CHAT.check());
$('#chatForm').addEventListener('click', e => { if (e.target.id === 'cgSave') CHAT.saveGroup(); if (e.target.id === 'cgNo') { CHAT.form = null; CHAT.render(); } });
$('#chatForm').addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.id === 'cgName') { e.preventDefault(); CHAT.saveGroup(); } });
$('#chatBubbles').addEventListener('click', e => { const b = e.target.closest('[data-chatdel]'); if (b) CHAT.del(b.dataset.chatdel); });
$('#chatText').addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); CHAT.send(); } });
document.addEventListener('click', e => { const t = e.target.closest('[data-chatto]'); if (t) CHAT.open(t.dataset.chatto); });

const LINK = {
  d:null, t:null, pairing:null,
  NETS:{lan:'This network', amateur:'Amateur data network (AREDN, HamWAN)', vpn:'VPN', internet:'Internet'},
  SHARE:{map:['Map picture', 'Stations, objects, aircraft and ships heard here, passed on from other linked stations, and APRS-IS from the gateway'], chat:['CommsUnit chat', 'Typed messages between the operators'], msgs:['Messages and bulletins', 'APRS messages and bulletins heard here (shown on their map in a later version)'], forms:['ICS forms', 'Arrives with the ICS forms in a later version'], wx:['My Tempest', 'Your weather station\'s readings, once a minute']},
  async load(){ try { this.d = await api('/api/links'); } catch(e){ return; } this.render(); },
  render(){
    const d = this.d; if (!d || !$('#lkList')) return;
    // 3.48.0: Other CommsUnits has its own page now, so its settings always show there
    if (typeof CONN !== 'undefined') CONN.render();
    if (!PEND.btns.has($('#lkSave')) && !(document.activeElement && document.activeElement.closest('#lkName,#lkPort'))) { $('#lkOn').checked = d.on; $('#lkName').value = d.name || ''; $('#lkPort').value = d.port || ''; }
    let h = d.signedOff ? `<div class="note tip" style="margin:0 0 10px;display:flex;gap:12px;align-items:center;flex-wrap:wrap"><span><b>You signed off</b> from the linked network at ${this.hm(d.signedOff)}. Your pairings are kept; this station works on its own until you rejoin.</span><button class="btn sm primary" type="button" id="lkRejoin">Rejoin</button></div>` : '';
    h += d.peers.map(p => this.card(p)).join('');
    if (d.on) h += d.found.map(f => `<div class="conn-card"><div class="cc-top"><b>${esc(f.name || f.call || 'CommsUnit')}</b><span class="hint">${esc(f.call || '')} · found on this network at ${esc(f.addr)}</span><div class="chips"><button class="btn sm" data-lkpair="${esc(f.addr)}:${f.port}">Pair</button></div></div></div>`).join('');
    const add = !d.on ? '' : `<div class="conn-card"><div class="cc-top"><b>Add a CommsUnit by address</b></div><div class="row" style="gap:8px;margin-top:8px;flex-wrap:wrap"><input id="lkAddr" class="mono" placeholder="Address or name, e.g. 10.54.12.7" style="flex:1;min-width:200px"><input id="lkAPort" class="mono" placeholder="7373" style="width:80px"><select id="lkNet">${Object.entries(this.NETS).filter(([k]) => k !== 'lan').map(([k, n]) => `<option value="${k}">${n}</option>`).join('')}</select><button class="btn sm" id="lkGo" type="button">Pair</button></div></div>`;
    if (!d.on && !d.peers.length) h += '<p class="hint" style="margin:0">Turn on linking above to find other CommsUnits.</p>';
    // 3.76.0: what's being typed is never redrawn. An open form keeps its fields and only its status line follows; the box for
    // adding a station is drawn once.
    if (!$('#lkCards')) $('#lkList').innerHTML = '<div id="lkCards"></div><div id="lkAdd"></div>';
    const form = $('#lkCards [data-lkform]');
    if (form && form.dataset.lkform === this.editing && d.peers.some(p => p.id === this.editing)) {
      const t = document.createElement('template'); t.innerHTML = h;
      ['.cc-top', '.cc-st'].forEach(c => { form.querySelector(c).innerHTML = t.content.querySelector('[data-lkform] ' + c).innerHTML; });
    } else $('#lkCards').innerHTML = h;
    if (!!add !== !!$('#lkAdd').innerHTML) $('#lkAdd').innerHTML = add;
    MESH.render(d); CHAT.render();
  },
  hm(t){ const d = new Date(t), today = d.toDateString() === new Date().toDateString(); return (today ? '' : d.toLocaleDateString([], {month:'short', day:'numeric'}) + ' ') + d.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}); },
  async signOff(){
    const d = this.d || {}, roles = [d.nc && d.nc.me ? 'Control Station (it goes to ' + (d.backup && !d.backup.me ? d.backup.name : 'nobody: there is no backup') + ')' : '', d.backup && d.backup.me ? 'backup Control Station' : '', d.gateway && d.gateway.me ? 'the services host' : ''].filter(Boolean);
    if (!await ASK.yes('Sign off from the linked network?\n\nUse this when you\'re leaving for somewhere off the network. ' + (roles.length ? 'This station hands on ' + roles.join(' and ') + ' first. ' : '') + 'The other stations see that you signed off. Your pairings stay; Rejoin brings you back and catches you up.')) return;
    try { const r = await api('/api/links', {action:'signoff'}); this.d = r; this.render(); toast('Signed off' + (r.handed ? ': ' + r.handed : '') + '.'); setTimeout(() => this.load(), 3500); } catch(e){ toast(e.message, true); }
  },
  async rejoin(){ try { this.d = await api('/api/links', {action:'rejoin'}); this.render(); toast('Rejoining the linked network. Catching up on what you missed.'); setTimeout(() => this.load(), 3000); } catch(e){ toast(e.message, true); } },
  card(p){
    const net = this.NETS[p.network] || p.network, live = p.state === 'connected';
    const so = ((this.d && this.d.stations) || []).find(x => x.id === p.id && x.signedOff > 0);
    const st = live ? `<span class="ok">● Connected over ${esc(p.network === 'amateur' ? 'an amateur data network' : net.toLowerCase())}${p.rtt >= 0 ? ', ' + p.rtt + ' ms' : ''}</span>` : so ? `<span>○ Signed off at ${LINK.hm(so.signedOff)} by ${esc(so.call || so.name || 'its operator')}</span>` : this.d && this.d.signedOff ? '<span>○ You signed off</span>' : `<span>○ ${p.state === 'connecting' ? 'Connecting' : 'Not connected'}${p.error ? ': ' + esc(p.error) : ''}</span>`;
    const ed = this.editing === p.id;
    let edit = '';
    if (ed) {
      const dir = (k, v) => `<select data-lkshare="${k}" style="width:150px;flex:none" ${k === 'forms' ? 'disabled' : ''}>${[['both', 'Both ways'], ['send', 'Send only'], ['recv', 'Receive only'], ['off', 'Off']].map(([a, b]) => `<option value="${a}" ${v === a ? 'selected' : ''}>${b}</option>`).join('')}</select>`;
      edit = `<div class="fields roomy" style="margin-top:10px"><div class="field"><label class="l">Network</label><select id="lkeNet">${Object.entries(this.NETS).map(([k, n]) => `<option value="${k}" ${p.network === k ? 'selected' : ''}>${n}</option>`).join('')}</select></div>
        <div class="field"><label class="l">Address</label><input id="lkeAddr" class="mono" value="${esc(p.addr)}"></div><div class="field"><label class="l">Port</label><input id="lkePort" class="mono" value="${p.port}"></div></div>
        <h4 style="margin:12px 0 4px;font-size:12.5px;color:var(--muted)">Share with this station</h4>
        ${Object.entries(this.SHARE).map(([k, [n, sub]]) => `<div class="row" style="padding:6px 0;border-top:1px solid var(--line);gap:10px"><div style="flex:1"><b style="font-size:13px">${n}</b><div class="hint">${sub}</div></div>${dir(k, (p.share || {})[k] || 'both')}</div>`).join('')}
        <h4 style="margin:12px 0 4px;font-size:12.5px;color:var(--muted)">Security</h4>
        <div class="row" style="gap:10px;padding:4px 0"><span class="ok">✓</span><div><b style="font-size:13px">Signed</b><div class="hint">Always on. Each station can tell traffic really came from the other and wasn't changed or replayed.</div></div></div>
        <label class="check" style="margin-top:6px;align-items:flex-start"><input type="checkbox" id="lkeEnc" ${p.encrypt ? 'checked' : ''}><span><b style="font-size:13px">Encrypt this connection</b><span class="hint" style="display:block">Off by default on amateur data networks: Part 97 doesn't allow encrypting traffic sent on amateur frequencies. Turn it on when this link runs on Part 15 channels or a tunnel. On by default for VPN and internet.</span></span></label>
        <div class="row" style="gap:8px;margin-top:10px"><button class="btn primary save" data-lksave="${p.id}">Save</button><button class="btn sm ghost" data-lkcancel>Cancel</button></div>`;
    }
    return `<div class="conn-card"${ed ? ` data-lkform="${esc(p.id)}"` : ''}><div class="cc-top"><b>${esc(p.name || p.call)}</b><span class="hint">${esc(p.call || '')}</span><div class="chips"><span class="chip">CommsUnit</span><span class="chip">${esc(net)}</span>${p.encrypt ? '<span class="chip">Encrypted</span>' : '<span class="chip">Signed</span>'}</div></div>
      <div class="cc-st">${st}<span class="hint">Security code ${esc(p.fingerprint)}</span>${live ? `<span class="hint">${p.in} in · ${p.out} out</span>` : ''}</div>${CLKN.peer(p)}
      ${ed ? edit : `<div class="cc-acts"><button class="btn sm ghost" data-lkedit="${p.id}">Change</button><button class="btn sm ghost" data-lkunpair="${p.id}">Unpair</button></div>`}</div>`;
  },
  async pair(addr, port, network){
    try { const r = await api('/api/links', {action:'pair', addr, port:+port || 7373, network}); this.pairing = {token:r.token, addr}; }
    catch(e){ toast(e.message, true); return; }
    $('#lkPair').hidden = false;
    $('#lkPair').innerHTML = `<b>Type the code shown on the other station</b><p class="hint" style="margin:4px 0 8px">${esc(addr)} is showing a 6-digit code now.</p><div class="row" style="gap:8px"><input id="lkCode" class="mono" inputmode="numeric" maxlength="7" placeholder="123 456" style="width:120px;font-size:18px;letter-spacing:2px"><button class="btn primary" id="lkCodeGo" type="button">Pair</button><button class="btn ghost" id="lkCodeX" type="button">Cancel</button></div>`;
    $('#lkCode').focus();
  },
  async code(){
    const c = $('#lkCode').value.trim(); if (!c) return;
    try { const r = await api('/api/links', {action:'code', token:this.pairing.token, code:c}); this.d = r; $('#lkAdd').innerHTML = ''; this.render();
      $('#lkPair').innerHTML = `<b class="ok" style="color:var(--green)">Paired with ${esc(r.paired.name)}.</b><p class="hint" style="margin:4px 0 0">Security code <b class="mono">${esc(r.paired.fingerprint)}</b>. It should match the code shown for this station on ${esc(r.paired.name)}. If it doesn't, unpair and pair again.</p><button class="btn sm" style="margin-top:8px" id="lkCodeX" type="button">Done</button>`; }
    catch(e){ toast(e.message, true); $('#lkPair').hidden = true; }
    this.pairing = null;
  },
  showCode(ev){
    let el = $('#lkCodeShow'); if (!el) { el = document.createElement('div'); el.id = 'lkCodeShow'; el.className = 'lk-code'; document.body.appendChild(el); }
    el.innerHTML = `<div><div class="small muted">${esc(ev.who || 'Another CommsUnit')} wants to link with this station. Type this code there:</div><div class="mono" style="font-size:44px;letter-spacing:6px;margin:10px 0">${esc(ev.code)}</div><div class="hint">If you didn't expect this, ignore it: without the code, nothing is paired.</div></div>`;
    el.hidden = false; clearTimeout(this.ct); this.ct = setTimeout(() => this.hideCode(), 120000);
  },
  hideCode(){ const el = $('#lkCodeShow'); if (el) el.hidden = true; }
};
document.addEventListener('click', async e => {
  const t = e.target.closest('#lkSignOff,#lkRejoin,#lkSave,#lkGo,#lkCodeGo,#lkCodeX,[data-lkpair],[data-lkedit],[data-lkunpair],[data-lksave],[data-lkcancel]'); if (!t) return;
  if (t.id === 'lkSignOff') { LINK.signOff(); return; }
  if (t.id === 'lkRejoin') { LINK.rejoin(); return; }
  if (t.id === 'lkSave') { try { LINK.d = await api('/api/links', {action:'on', on:$('#lkOn').checked ? 'true' : 'false', name:$('#lkName').value.trim(), port:$('#lkPort').value.trim()}); LINK.render(); toast($('#lkOn').checked ? 'Linking is on.' : 'Linking is off.'); } catch(err){ toast(err.message, true); } return; }
  if (t.id === 'lkGo') { const a = $('#lkAddr').value.trim(); if (!a) { toast('Type the other station\'s address.', true); return; } LINK.pair(a, $('#lkAPort').value.trim(), $('#lkNet').value); return; }
  if (t.dataset.lkpair) { const [a, pt] = t.dataset.lkpair.split(':'); LINK.pair(a, pt, 'lan'); return; }
  if (t.id === 'lkCodeGo') { LINK.code(); return; }
  if (t.id === 'lkCodeX') { $('#lkPair').hidden = true; LINK.pairing = null; return; }
  if (t.dataset.lkedit) { LINK.editing = t.dataset.lkedit; LINK.render(); return; }
  if (t.hasAttribute('data-lkcancel')) { LINK.editing = null; LINK.render(); return; }
  if (t.dataset.lksave) { const share = {}; $$('[data-lkshare]').forEach(s => share[s.dataset.lkshare] = s.value);
    try { LINK.d = await api('/api/links', {action:'update', id:t.dataset.lksave, network:$('#lkeNet').value, addr:$('#lkeAddr').value.trim(), port:$('#lkePort').value.trim(), encrypt:$('#lkeEnc').checked ? 'true' : 'false', share}); LINK.editing = null; LINK.render(); toast('Saved.'); } catch(err){ toast(err.message, true); } return; }
  if (t.dataset.lkunpair) { const p = LINK.d.peers.find(x => x.id === t.dataset.lkunpair); if (!await ASK.yes('Unpair ' + (p ? p.name : 'this station') + '? You\'ll need a new code to link again.')) return; try { LINK.d = await api('/api/links', {action:'unpair', id:t.dataset.lkunpair}); LINK.render(); } catch(err){ toast(err.message, true); } return; }
});
document.addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.id === 'lkCode') LINK.code(); });
document.addEventListener('change', e => { if (e.target.id === 'lkeNet') { const enc = $('#lkeEnc'); if (enc) enc.checked = e.target.value === 'vpn' || e.target.value === 'internet'; } });

/* ================================================ CONFIGURATION MENU */
// Groups the Configuration sections behind a menu on the left, one group at a time, with a status line under each.
// Each section says where its settings are kept (3.11): Dire Wolf's file, CommsUnit's settings, or both.
const KEPT = (() => {
  const DW = 'Saved in direwolf.conf, for Dire Wolf.', CU = 'Kept in CommsUnit\'s settings.';
  const map = {
    'Station': 'Callsign and modem speed are saved in direwolf.conf; the station location is kept in CommsUnit\'s settings.',
    'Client ports': DW, 'Sound card': DW, 'Dire Wolf digipeater (old)': DW, 'Dire Wolf IGate (old)': DW,
    'Beacon': 'Radio beacons are saved in direwolf.conf; the internet beacon is kept in CommsUnit\'s settings.',
    'Radio and interface': 'Radio settings are saved in direwolf.conf; which radio you picked is kept in CommsUnit\'s settings.',
    'Push to talk': 'PTT lines are saved in direwolf.conf; CAT push to talk is kept in CommsUnit\'s settings.',
    'Connections': 'Kept in CommsUnit\'s settings. Each connection that carries packet runs its own Dire Wolf; direwolf.conf is only for the APRS connection.',
    'TNC': CU, 'Backup and restore': 'Backups hold both CommsUnit\'s settings and direwolf.conf.', 'Windows service': 'Set up in Windows; nothing is saved in direwolf.conf.', 'Updates': CU, 'Share the map': CU,
    'Tactical names': CU, 'Digipeater': CU, 'Internet gateway (IGate)': CU, 'Internet (APRS-IS)': CU, 'Answering queries': CU,
    'Aircraft (ADS-B)': CU, 'Ships (AIS)': CU, 'Tags and names': CU, 'Address search': CU, 'Winlink': 'Kept in CommsUnit\'s settings; the password is encrypted on this computer.'
  };
  function mark(){
    document.querySelectorAll('#cfForm .panel > h2').forEach(h => {
      if (h.nextElementSibling && h.nextElementSibling.classList.contains('kept')) return;
      const t = (h.firstChild && h.firstChild.nodeType === 3 ? h.firstChild.textContent : h.textContent).trim();
      const note = map[t]; if (!note) return;
      const p = document.createElement('p'); p.className = 'kept'; p.textContent = note; h.after(p);
    });
  }
  return {mark};
})();
// Updates (3.14): the chip, the dialog, the Configuration panel, and reconnecting after a restart or a move to the service.
const UPD = {
  st:null, waiting:false,
  async load(){ try { this.st = await api('/api/update'); } catch(e){ return; } this.render(); this.stale(); },
  // 3.95.1: CommsUnit was updated by itself while this window stayed open, so the window is still the old version. It loads the new one
  // when nobody is in the middle of something; otherwise it says so and waits for Reload.
  busy(){
    if (performance.now() - this.used < 20000 || document.querySelector('dialog[open], .btn.save.dirty') || (CF.loaded && CF.text !== CF.saved)) return true;
    return [...document.querySelectorAll('textarea, input[type=text], input:not([type]), [contenteditable=true]')].some(x => this.typed.has(x) && x.offsetParent && (x.value || x.textContent || '').trim());
  },
  used:-1e9, typed:new WeakSet(),
  stale(){
    const now = this.st && this.st.current, n = $('#verNote'), old = !!(now && INFO.studioVersion && now !== INFO.studioVersion); n.hidden = true; clearTimeout(this.staleT); if (!old || this.waiting) return;
    let tried = ''; try { tried = sessionStorage.getItem('cu.reloaded'); } catch(e){ QUIET(e); }
    if (!this.busy() && tried !== now) { try { sessionStorage.setItem('cu.reloaded', now); } catch(e){ QUIET(e); } location.reload(); return; }
    n.innerHTML = `<b>CommsUnit is now ${esc(now)}.</b> This window still shows ${esc(INFO.studioVersion)}. Finish what you're typing, then reload it.<div class="row" style="margin-top:8px"><button class="btn sm primary" type="button" id="verReload">Reload</button></div>`; n.hidden = false; if (tried !== now) this.staleT = setTimeout(() => this.stale(), 15000);
  },
  onEvent(ev){ if (ev.error) toast('Update: ' + ev.error, true); this.load(); },
  render(){
    const st = this.st || {}, c = $('#updChip');
    if (c) { c.hidden = !st.available; c.querySelector('span').textContent = st.available ? 'Update ' + st.available : ''; }
    if (!$('#updPanel')) return;
    const when = st.last ? new Date(st.last).toLocaleString([], {month:'short', day:'numeric', hour:'2-digit', minute:'2-digit'}) : 'not yet';
    $('#updState').innerHTML = `This is CommsUnit <b>${esc(st.current || '')}</b>. `
      + (st.detail ? esc(st.detail) + '…' : st.available ? `<b>CommsUnit ${esc(st.available)}</b> is ready to install${st.from ? ' (from ' + esc(st.from) + ')' : ''}.` : st.error ? '<span class="bad">Last check didn\'t work: ' + esc(st.error) + '</span>' : 'You have the latest version.')
      + `<div class="hint">Last checked: ${esc(when)}.${st.previous ? ' The previous version (' + esc(st.previous) + ') is kept.' : ''}</div>`;
    $('#updInstall').hidden = !st.available; $('#updBack').hidden = !st.previous;
    $('#updCheck').disabled = !!st.checking;
    $('#updAutoCheck').checked = st.autoCheck !== false; $('#updAutoInstall').checked = !!st.autoInstall;
  },
  open(){
    const st = this.st || {}; if (!st.available) return;
    $('#updDlgT').textContent = 'CommsUnit ' + st.available;
    $('#updDlgFrom').textContent = 'You have ' + st.current + '.' + (st.from ? ' This update came from ' + st.from + '.' : '');
    $('#updDlgNotes').textContent = st.notes || 'No notes came with this update.';
    $('#updDlg').showModal();
  },
  async install(){ $('#updDlg').close(); if (this.installing) return; this.installing = true; try { await api('/api/update', {action:'install'}); this.restarting('Updating to CommsUnit ' + (this.st && this.st.available || '')); } catch(e){ this.installing = false; toast(e.message, true); } },
  // CommsUnit is restarting: cover the page, wait for it to answer again, then reload (it may be a new version).
  restarting(why){
    if (this.waiting) return; this.waiting = true;
    $('#restartT').textContent = why || 'Restarting CommsUnit'; $('#restartCover').hidden = false;
    let down = false, boot = null; const t0 = Date.now();
    fetch('/api/ping?t=' + TOKEN, {cache:'no-store'}).then(r => r.json()).then(j => { boot = j.boot || null; }).catch(() => {});
    // reload once CommsUnit answers as a new start (a different boot id), or after it was seen down
    const poll = async () => {
      try { const r = await fetch('/api/ping?t=' + TOKEN, {cache:'no-store'}); const j = r.ok ? await r.json().catch(() => ({})) : {};
        if (r.ok && (down || (boot && j.boot && j.boot !== boot) || Date.now() - t0 > 20000)) { location.reload(); return; } if (!r.ok) down = true; } catch(e){ down = true; }
      if (Date.now() - t0 > 180000) { $('#restartP').textContent = 'CommsUnit hasn\'t come back after 3 minutes. Open it again from its shortcut or the tray icon; the log has details.'; return; }
      setTimeout(poll, 1500);
    };
    setTimeout(poll, 1000);
  },
  // The station moved to the Windows service: follow it there.
  moved(url){ if (!url || this.waiting) return; this.waiting = true; $('#restartT').textContent = 'Moving to the Windows service'; $('#restartP').textContent = 'This window connects to the service in a moment.'; $('#restartCover').hidden = false; setTimeout(() => { location.href = url; }, 800); }
};
$('#updChip').onclick = () => UPD.open();
$('#verNote').onclick = e => { if (e.target.id === 'verReload') location.reload(); };
['pointerdown', 'keydown'].forEach(k => document.addEventListener(k, e => { if (e.isTrusted) UPD.used = performance.now(); }, true)); document.addEventListener('input', e => { if (e.isTrusted) UPD.typed.add(e.target); }, true);
$('#updDlgNo').onclick = () => $('#updDlg').close();
$('#updDlgYes').onclick = () => UPD.install();
$('#updInstall').onclick = () => UPD.open();
$('#updCheck').onclick = async () => { $('#updCheck').disabled = true; try { const r = await api('/api/update', {action:'check'}); UPD.st = r; UPD.render(); if (r.message) toast(r.message); } catch(e){ toast(e.message, true); UPD.load(); } };
$('#updBack').onclick = async () => { if (!await ASK.yes('Go back to CommsUnit ' + (UPD.st && UPD.st.previous) + '?\n\nCommsUnit restarts, which takes about 15 seconds.')) return; try { await api('/api/update', {action:'rollback'}); UPD.restarting('Going back to CommsUnit ' + UPD.st.previous); } catch(e){ toast(e.message, true); } };
['#updAutoCheck', '#updAutoInstall'].forEach(id => $(id).onchange = async () => { try { UPD.st = await api('/api/update', {action:'settings', autoCheck:$('#updAutoCheck').checked, autoInstall:$('#updAutoInstall').checked}); UPD.render(); } catch(e){ toast(e.message, true); } });
