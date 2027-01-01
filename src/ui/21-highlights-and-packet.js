// Shared highlights: one highlight shows with yellow rings on every linked CommsUnit's map, with who did it and when.
// Not linked: the same, on this map only. Remove highlight clears it everywhere, from any station.
const HL = {
  map:{}, layer:null, rings:{},
  async load(){ try { const r = await api('/api/highlights'); (r.list || []).forEach(x => { this.map[x.key] = x; }); this.refresh(); } catch(e){ QUIET(e); } },
  get(k){ const x = this.map[this.norm(k)]; return x && x.on ? x : null; },
  has(k){ return !!this.get(k); },
  norm(k){ return String(k || '').replace(/^mine:/, 'obj:'); },
  labelOf(k){ const e = MAP.ents[k]; if (e) return e.drone ? e.label : e.ac ? (e.n || e.label || e.hex) : e.ship ? (e.name || String(e.mmsi)) : e.label; return k.replace(/^(obj|mine):/, ''); },
  async set(k, on){
    k = this.norm(k); let note = '';
    if (on) { note = await ASK.text('Highlight ' + this.labelOf(k) + ' on every linked map.\n\nNote for the other stations (optional):', ''); if (note === null) return; }
    try { const r = await api('/api/highlights', {key:k, on, note, label:this.labelOf(k)}); this.onEntry(r, false); toast(on ? 'Highlighted' + (LINKS_ON() ? ' on every linked map.' : '.') : 'Highlight removed' + (LINKS_ON() ? ' everywhere.' : '.')); }
    catch(e){ toast(e.message, true); }
  },
  onEntry(x, remote){
    if (!x || !x.key) return; const old = this.map[x.key]; if (old && old.ts > x.ts) return;
    this.map[x.key] = x; this.refresh(x.key);
    if (remote) toast(x.on ? (x.byName || 'A linked station') + ' highlighted ' + (x.label || x.key) + (x.note ? ': ' + x.note : '') : (x.byName || 'A linked station') + ' removed the highlight on ' + (x.label || x.key) + '.');
  },
  when(x){ const d = new Date(x.ts || 0), today = new Date().toDateString() === d.toDateString(); return (today ? '' : d.toLocaleDateString([], {month:'short', day:'numeric'}) + ' ') + d.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}); },
  by(x){ return (x.byName || 'this station') + (x.byCall && x.byCall !== x.byName ? ' (' + x.byCall + ')' : ''); },
  banner(k){ const x = this.get(k); return x ? `<div class="pp-hl"><b>Highlighted</b> by ${esc(this.by(x))} ${esc(this.when(x))}${x.note ? `<div>${esc(x.note)}</div>` : ''}</div>` : ''; },
  refresh(k){
    const keys = k ? [k] : Object.keys(this.map);
    keys.forEach(key => { const e = MAP.ents[key]; if (e) { try { MAP.draw(e); const m = MAP.marks[key]; if (m && m.isPopupOpen()) m.setPopupContent(MAP.popup(e)); } catch(x){ QUIET(x); } } });
    this.paint(); try { MLIST.sig = ''; MLIST.render(); } catch(x){ QUIET(x); }
    if (OBJ.cur && $('#objDlg').classList.contains('show')) OBJ.hlBtn();
  },
  // Yellow rings for stations and objects (aircraft and ships carry theirs in their own icon).
  paint(){
    if (!MAP.map) return;
    if (!this.layer) this.layer = L.layerGroup().addTo(MAP.map);
    const want = {};
    Object.values(this.map).forEach(x => {
      if (!x.on || /^(ac|sh):/.test(x.key)) return;
      let ll = null; const name = x.key.startsWith('obj:') ? x.key.slice(4) : null;
      if (name && MAP.objMarks[name]) ll = MAP.objMarks[name].getLatLng();
      else { const m = MAP.marks[x.key]; if (m && MAP.map.hasLayer(m)) ll = m.getLatLng(); }
      if (ll) want[x.key] = ll;
    });
    Object.keys(this.rings).forEach(k => { if (!want[k]) { this.rings[k].remove(); delete this.rings[k]; } });
    const z = Math.round(MAP.sz() * 1.6);
    Object.entries(want).forEach(([k, ll]) => {
      let r = this.rings[k];
      if (!r || r._z !== z) { if (r) r.remove(); r = this.rings[k] = L.marker(ll, {interactive:false, keyboard:false, zIndexOffset:-100, icon:L.divIcon({className:'hlring', iconSize:[z, z], iconAnchor:[z/2, z/2], html:[1,2].map(i => `<span class="rolering hl${i===2?' r2':''}" style="width:${z}px;height:${z}px"></span>`).join('')})}).addTo(this.layer); r._z = z; }
      else r.setLatLng(ll);
    });
  }
};
function LINKS_ON(){ try { const d = HOSTCHIP.d; return !!(d && d.on && (d.linkedCount || 0) > 0); } catch(e){ return false; } }
setInterval(() => { try { HL.paint(); } catch(e){ QUIET(e); } }, 1500);
// Packet terminal: connected-mode AX.25 through Dire Wolf's AGW port.
const PT = {
  st:null, cur:null, lines:{}, hist:[], hi:-1,
  async load(){ try { const r = await api('/api/agw'); if (!this.st || !(r.v < this.st.v)) this.st = r; (r.sessions || []).forEach(s => { this.lines[s.id] = s.lines || []; }); if (!this.cur && r.sessions && r.sessions.length) this.cur = r.sessions[r.sessions.length - 1].id; this.render(); } catch(e){ QUIET(e); } },
  onState(st){ if (this.st && st.v < this.st.v) return;   // made before the one on screen
    const had = new Set(((this.st || {}).sessions || []).map(s => s.id)); this.st = st; (st.sessions || []).forEach(s => { if (!this.lines[s.id]) this.lines[s.id] = []; if (!had.has(s.id) && s.incoming) { this.cur = s.id; toast(s.remote + ' connected to you on the packet terminal.'); } }); if (this.cur && !(st.sessions || []).some(s => s.id === this.cur)) this.cur = st.sessions && st.sessions.length ? st.sessions[st.sessions.length - 1].id : null; this.render(); },
  onLine(id, l){ const a = this.lines[id] || (this.lines[id] = []); if (a.some(x => x.n === l.n)) return; a.push(l); if (a.length > 4000) a.splice(0, 500); if (id === this.cur) this.addLine(l); else { const t = document.querySelector(`#ptTabs [data-id="${id}"]`); if (t) t.classList.add('new'); } this.badge(); },
  sess(id){ return ((this.st || {}).sessions || []).find(s => s.id === id); },
  badge(){ const n = ((this.st || {}).sessions || []).filter(s => s.state === 'connected').length; const b = $('#ptBadge'); if (b) { b.textContent = n || ''; b.style.display = n ? '' : 'none'; } },
  addLine(l){ const o = $('#ptOut'), stick = o.scrollTop + o.clientHeight >= o.scrollHeight - 30, d = document.createElement('div'); d.className = 'pt-' + l.dir; d.textContent = (l.dir === 'tx' ? '> ' : '') + (l.text || '').replace(/\n$/, ''); d.title = new Date(l.ts).toLocaleTimeString(); o.appendChild(d); if (stick || l.dir === 'tx') o.scrollTop = o.scrollHeight; },
  render(){
    const st = this.st || {}, ss = st.sessions || [];
    $('#ptMe').textContent = st.call || 'your call'; $('#ptAccept').checked = !!st.accept;
    // 3.84.0: the terminal's own SSID, the same as APRS until it's changed
    const sv = $('#ptSsid'), base = String(st.aprsCall || '').split('-')[0], sk = st.aprsCall + '|' + st.ssid; if (sv.dataset.k !== sk && document.activeElement !== sv) { sv.dataset.k = sk; sv.innerHTML = `<option value="">Same as APRS${st.aprsCall ? ' (' + esc(st.aprsCall) + ')' : ''}</option>` + [...Array(16).keys()].map(n => `<option value="${n}">${esc(base || 'Your call')}${n ? '-' + n : ''}</option>`).join(''); sv.value = st.ssid || ''; }
    sv.disabled = ss.some(s => s.state !== 'closed'); sv.title = sv.disabled ? 'Disconnect first. The callsign can\'t change during a connection.' : '';
    // 3.32: each radio port shows as its connection's name; connections for Packet come first
    // 3.63.2: always shown, so it's clear which radio a call uses; one that isn't ready says why
    const ports = (st.radioPorts || []).slice().sort((a, b) => (b.packet ? 1 : 0) - (a.packet ? 1 : 0) || a.n - b.n);
    const sig = ports.map(p => p.n + p.name + (p.off ? '-' : '')).join('|');
    if (ports.length && this.portSig !== sig) { this.portSig = sig; const v = $('#ptPort').value; $('#ptPort').innerHTML = ports.map(p => `<option value="${p.n}">${esc(p.name || 'Radio ' + (p.n + 1))}${p.packet ? '' : p.aprs ? ' (APRS)' : ''}${p.off ? ' (not ready)' : ''}</option>`).join(''); $('#ptPort').value = this.picked && ports.some(p => String(p.n) === v) ? v : String(ports[0].n); }
    const port = ports.find(p => String(p.n) === $('#ptPort').value);
    const note = port && port.off ? port.name + ' isn\'t ready: ' + port.off.replace(/\.?$/, '.') : '';
    $('#ptNote').hidden = !note; $('#ptNote').textContent = note;
    const lbl = {connecting:'connecting', connected:'connected', disconnecting:'disconnecting', closed:'closed'};
    $('#ptTabs').innerHTML = ss.map(s => `<button type="button" role="tab" class="pttab ${s.state}${s.id === this.cur ? ' on' : ''}" data-id="${s.id}" aria-selected="${s.id === this.cur}"><i></i><span class="mono">${esc(s.remote)}</span><small>${s.incoming ? 'called you · ' : ''}${lbl[s.state] || s.state}</small>${s.state === 'closed' ? `<b class="x" data-forget="${s.id}" title="Close this tab" aria-label="Close tab">×</b>` : ''}</button>`).join('') || '<span class="small muted">No sessions yet.</span>';
    const s = this.sess(this.cur), live = !!(s && s.state === 'connected');
    const o = $('#ptOut'); if (o.dataset.cur !== String(this.cur)) { o.dataset.cur = this.cur || ''; o.innerHTML = ''; (this.lines[this.cur] || []).forEach(l => this.addLine(l)); o.scrollTop = o.scrollHeight; }
    ['#ptIn', '#ptSend'].forEach(x => $(x).disabled = !live); document.querySelectorAll('.ptcmd').forEach(b => b.disabled = !live);
    $('#ptBye').disabled = !(s && (s.state === 'connected' || s.state === 'connecting')); $('#ptSave').disabled = !s;
    // 3.46.2: while a call goes out, Connect is a red Stop, whichever connection is picked; otherwise it names the radio it uses
    const go = $('#ptGo'), calling = this.calling(), was = go.classList.contains('stop'), pn = (port || {}).name || '';
    if (!!calling !== was) go.dataset.since = Date.now();
    go.classList.toggle('stop', !!calling); go.classList.toggle('primary', !calling);
    go.textContent = calling ? 'Stop' : pn ? 'Connect on ' + (pn.length > 26 ? pn.slice(0, 25) + '…' : pn) : 'Connect';
    go.disabled = !calling && !!(port && port.off); go.title = calling ? 'Stop calling ' + calling.remote : pn ? 'Connect on ' + pn : '';
    this.badge();
  },
  calling(){ const ss = ((this.st || {}).sessions || []).filter(s => !s.incoming && (s.state === 'connecting' || s.state === 'disconnecting')); return ss.find(s => s.id === this.cur) || ss[0] || null; },
  async go(){
    const s = this.calling(); if (!s) return this.connect();
    if (Date.now() - (+$('#ptGo').dataset.since || 0) < 700) return;   // the second half of a double-click on Connect
    try { await api('/api/agw', {action:'disconnect', id:s.id}); } catch(e){ toast(e.message, true); }
  },
  async connect(){
    if (this.calling()) { toast('A call is still going out. Press Stop first.', true); return; }
    const call = $('#ptCall').value.trim().toUpperCase(), via = $('#ptVia').value.trim().toUpperCase();
    if (!call) { $('#ptCall').focus(); return; }
    if ($('#ptGo').disabled) { toast($('#ptNote').textContent, true); return; }
    try { const r = await api('/api/agw', {action:'connect', call, via, port:$('#ptPort').value || '0'}); this.cur = r.id; this.onState(r.state);
      try { const rec = JSON.parse(localStorage.getItem('dws.ptRecent') || '[]').filter(x => x.call !== call); rec.unshift({call, via}); localStorage.setItem('dws.ptRecent', JSON.stringify(rec.slice(0, 6))); } catch(e){ QUIET(e); }
      this.recent(); $('#ptIn').focus(); }
    catch(e){ toast(e.message, true); }
  },
  recent(){ let rec = []; try { rec = JSON.parse(localStorage.getItem('dws.ptRecent') || '[]'); } catch(e){ QUIET(e); } $('#ptRecent').innerHTML = rec.length ? 'Recent: ' + rec.map((r, i) => `<a href="#" data-rec="${i}" class="mono">${esc(r.call)}${r.via ? ' via ' + esc(r.via) : ''}</a>`).join(', ') : ''; this._rec = rec; },
  async send(text){
    const s = this.sess(this.cur); if (!s) return;
    try { await api('/api/agw', {action:'send', id:s.id, text}); if (text) { this.hist.unshift(text); this.hist = this.hist.slice(0, 50); } this.hi = -1; } catch(e){ toast(e.message, true); }
  },
  save(){ const s = this.sess(this.cur); if (!s) return; const txt = (this.lines[s.id] || []).map(l => new Date(l.ts).toLocaleTimeString() + ' ' + (l.dir === 'tx' ? '> ' : l.dir === 'sys' ? '' : '  ') + l.text.replace(/\n+$/, '')).join('\r\n');
    const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([txt], {type:'text/plain'})); a.download = 'packet-' + s.remote + '-' + new Date(s.started).toISOString().slice(0, 16).replace(/[:T-]/g, '') + '.txt'; document.body.appendChild(a); a.click(); a.remove(); }
};
$('#ptGo').onclick = () => PT.go();
$('#ptPort').addEventListener('change', () => { PT.picked = true; PT.render(); });
['#ptCall', '#ptVia'].forEach(x => $(x).addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); PT.connect(); } }));
$('#ptIn').addEventListener('keydown', e => {
  if (e.key === 'Enter') { e.preventDefault(); const t = $('#ptIn').value; $('#ptIn').value = ''; PT.send(t); }
  else if (e.key === 'ArrowUp' && PT.hist.length) { e.preventDefault(); PT.hi = Math.min(PT.hist.length - 1, PT.hi + 1); $('#ptIn').value = PT.hist[PT.hi]; }
  else if (e.key === 'ArrowDown') { e.preventDefault(); PT.hi = Math.max(-1, PT.hi - 1); $('#ptIn').value = PT.hi < 0 ? '' : PT.hist[PT.hi]; }
});
$('#ptSend').onclick = () => { const t = $('#ptIn').value; $('#ptIn').value = ''; PT.send(t); $('#ptIn').focus(); };
document.querySelectorAll('.ptcmd').forEach(b => b.onclick = () => PT.send(b.dataset.c));
$('#ptBye').onclick = async () => { const s = PT.sess(PT.cur); if (s) try { await api('/api/agw', {action:'disconnect', id:s.id}); } catch(e){ toast(e.message, true); } };
$('#ptSave').onclick = () => PT.save();
$('#ptSsid').onchange = async () => { const v = $('#ptSsid'); try { const r = await api('/api/agw', {action:'ssid', ssid:v.value}); v.blur(); PT.onState(r.state); toast('The packet terminal uses ' + r.state.call + ' now.'); } catch(e){ v.dataset.k = ''; v.blur(); PT.render(); toast(e.message, true); } };
$('#ptAccept').onchange = async () => { try { const r = await api('/api/agw', {action:'accept', on:$('#ptAccept').checked}); PT.onState(r.state); toast($('#ptAccept').checked ? 'Stations can connect to ' + (PT.st.call || 'you') + ' now.' : 'Incoming connections are off.'); } catch(e){ $('#ptAccept').checked = false; toast(e.message, true); } };
$('#ptTabs').addEventListener('click', async e => {
  const f = e.target.closest('[data-forget]'); if (f) { e.stopPropagation(); try { const r = await api('/api/agw', {action:'forget', id:f.dataset.forget}); delete PT.lines[f.dataset.forget]; await PT.load(); } catch(x){ toast('Couldn\'t remove it: ' + x.message, true); } return; }
  const t = e.target.closest('.pttab'); if (t) { PT.cur = t.dataset.id; t.classList.remove('new'); PT.render(); $('#ptIn').disabled || $('#ptIn').focus(); }
});
$('#ptRecent').addEventListener('click', e => { const a = e.target.closest('[data-rec]'); if (!a) return; e.preventDefault(); const r = PT._rec[+a.dataset.rec]; $('#ptCall').value = r.call; $('#ptVia').value = r.via || ''; });
PT.recent();
