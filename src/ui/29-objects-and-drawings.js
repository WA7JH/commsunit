/* ---- objects this CommsUnit sends */
const OBJ = {
  cur:null,
  COLS:['Name','Latitude','Longitude','Symbol','Comment','Every (minutes)','Path','Send by'],
  csvCell(v){ v = String(v == null ? '' : v); return /[",\r\n]/.test(v) || /^\s|\s$/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v; },
  exportCsv(){
    const rows = [this.COLS].concat(MAP.objs.map(o => [o.name, o.lat, o.lon, o.sym, o.comment||'', o.every, o.path||'', o.via||'rf']));
    const blob = new Blob([rows.map(r => r.map(v => this.csvCell(v)).join(',')).join('\r\n') + '\r\n'], {type:'text/csv'}), a = document.createElement('a');
    a.href = URL.createObjectURL(blob); a.download = 'my-objects.csv'; document.body.appendChild(a); a.click(); a.remove();
    toast(MAP.objs.length ? 'Saved my-objects.csv to your Downloads folder.' : 'Saved an empty my-objects.csv you can fill in.');
  },
  parseCsv(t){
    const rows = []; let row = [], cell = '', q = false;
    for (let i = 0; i < t.length; i++) { const c = t[i];
      if (q) { if (c === '"') { if (t[i+1] === '"') { cell += '"'; i++; } else q = false; } else cell += c; }
      else if (c === '"') q = true; else if (c === ',') { row.push(cell); cell = ''; }
      else if (c === '\n' || c === '\r') { if (c === '\r' && t[i+1] === '\n') i++; row.push(cell); rows.push(row); row = []; cell = ''; }
      else cell += c; }
    if (cell.length || row.length) { row.push(cell); rows.push(row); }
    return rows.filter(r => r.some(x => x.trim()));
  },
  async importCsv(text){
    let rows = this.parseCsv(text); if (rows.length && /^\s*name\s*$/i.test(rows[0][0])) rows = rows.slice(1);
    if (!rows.length) { toast('No objects found in that file.', true); return; }
    if (!MY.call && !(LINK.d && (LINK.d.stations || []).some(s => s.reach != null))) { toast('Link this CommsUnit to others, or set a callsign in Configuration first.', true); return; }
    const list = rows.map(r => ({name:(r[0]||'').trim(), oldName:(r[0]||'').trim(), lat:parseCoord((r[1]||'').trim(), true), lon:parseCoord((r[2]||'').trim(), false), sym:(r[3]||'').trim() || '/o',
      comment:(r[4]||'').trim(), every:+(r[5]||10) || 0, path:(r[6]||'WIDE2-1').trim(), via:['rf','is','both'].includes((r[7]||'').trim().toLowerCase()) ? (r[7]||'').trim().toLowerCase() : 'rf', from:MY.call || ''}));
    if (OPR.op && OPR.op.kind === 'support') try { await OPR.check(list.map(o => o.name + ' ' + o.comment).join('\n')); } catch(e){ toast(e.message, true); return; }
    if (!await ASK.yes('Add ' + list.length + ' object' + (list.length === 1 ? '' : 's') + ' from this file? Objects with the same name are updated. They go out one a minute, so ' + list.length + ' take about ' + list.length + ' minute' + (list.length === 1 ? '' : 's') + '.')) return;
    try {
      const r = await api('/api/objects', {import:list}); MAP.objs = r.objects || []; this.render(); MAP.drawObjs();
      OREQ.load(); toast((r.requested ? 'Sent the Control Station ' : 'Added ') + r.added + ' object' + (r.added === 1 ? '' : 's') + '.' + (r.errors.length ? ' Skipped ' + r.errors.length + ': ' + r.errors.slice(0, 3).join('; ') : ''), r.errors.length > 0);
    } catch(e){ toast(e.message, true); }
  },
  byName(n){ return MAP.objs.find(o => o.name===n); },
  async foreignChange(op, f, o){
    const body = Object.assign({foreign:op, target:f.name, owner:f.owner, oldLat:f.lat, oldLon:f.lon, oldSym:f.sym, oldComment:f.comment, lat:f.lat, lon:f.lon, sym:f.sym, comment:f.comment, from:MY.call || ''}, f.via ? {via:f.via} : {}, o || {}, {name:f.name});
    try {
      const r = await api('/api/objects', body); MAP.objs = r.objects || MAP.objs; this.render(); MAP.drawObjs(); this.close();
      const e = MAP.ents[f.key];
      if (r.routed) { if (e) { e.pending = op === 'remove' ? 'removal' : 'update'; MAP.draw(e); } toast((op === 'remove' ? 'Removal' : 'Change') + ' for ' + f.name + ' sent to ' + r.routed + ', which sends it under its own call.'); }
      else toast(op === 'remove' ? 'Removed ' + f.name + ': a kill is going out under your call.' : 'Took ' + f.name + ' over: it now goes out under your call with your change.');
      if (op === 'remove' && e && !r.routed) MAP.killed(f.name, f.layer);
      LOGV.load();
    } catch(x){ toast(x.message, true); }
  },
  async sendNow(name){ try { const r = await api('/api/objects', {sendNow:name}); toast(r.message, /^Couldn't/.test(r.message)); setTimeout(() => this.load(), 1500); } catch(e){ toast(e.message, true); } },
  async load(){ try { const r = await api('/api/objects'); MAP.objs = r.objects||[]; this.render(); MAP.drawObjs(); LOGV.load(); } catch(e){ QUIET(e); } },
  render(){
    const l = MAP.objs;
    $('#objList').innerHTML = l.length ? l.map(o => `<div class="objrow">${symArt(o.sym[0], o.sym[1], 24)}<span class="nm">${esc(o.name)}</span><span class="meta">${o.paused === '1' ? '<span class="bad">' + (o.takenBy ? 'Taken over by ' + esc(o.takenBy) + ', not being sent' : 'Not being sent') + '</span> · ' : ''}${o.taken ? '<span class="muted">taken over from ' + esc(o.taken) + '</span> · ' : ''}${esc(o.comment||'')}${o.comment?' · ':''}${/^c:/.test(o.via||'')?esc(ARAD.viaName(o.via))+' · ':o.via==='is'?'internet · ':o.via==='both'?'radio and internet · ':''}${o.every?'every '+o.every+' min':'sent only when saved'}${LH.sent(o)}</span><button class="btn sm" data-osend="${esc(o.name)}" title="Send this object now instead of waiting for its schedule">Send now</button><button class="btn sm" data-oedit="${esc(o.name)}">Edit</button><button class="btn sm ghost" data-mapit="obj:${esc(o.name)}">Map it</button></div>`).join('')
      : '<div class="empty">No objects yet. Press Add object, then click the map.</div>';
    $$('[data-oedit]').forEach(b => b.onclick = () => this.open(this.byName(b.dataset.oedit)));
    $$('[data-osend]').forEach(b => b.onclick = () => this.sendNow(b.dataset.osend));
    $('#objSendAll').hidden = !l.length; this.sentLine();
  },
  // In the editor: when this object last went out, kept current while it's open.
  sentLine(){
    const o = this.cur && !this.foreign && this.byName(this.cur.name);
    $('#objSent').innerHTML = o ? LH.sent(o, 'By ' + (/^c:/.test(o.via || '') ? esc(ARAD.viaName(o.via)) : {is:'internet', both:'radio and internet'}[o.via] || 'radio') + (+o.every ? ', every ' + o.every + ' min' : ', only when you save it')) : '';
  },
  // Edit another station's object (heard on the map): the change goes to its owner if linked, else this station takes it over.
  openForeign(e){
    this.open({name:e.label, lat:e.lat, lon:e.lon, sym:(e.symT || '/') + (e.symC || 'r'), comment:e.comment || '', every:10, path:'WIDE2-1', via:e.layer ? 'c:' + ARAD.conn(e.layer) : e.is && !e.rf ? 'is' : 'rf'});
    this.foreign = {layer:e.layer, key:e.key, name:e.label, owner:e.by || '', lat:e.lat, lon:e.lon, sym:(e.symT || '/') + (e.symC || 'r'), comment:e.comment || ''};
    $('#objTitle').textContent = 'Edit ' + e.label + ' (from ' + (e.by || 'another station') + ')';
    $('#oName').disabled = true; $('#objDelete').style.display = 'none'; $('#objSendNow').style.display = 'none';
    $('#objWhere').textContent = 'Your change goes to the station that sends it if it\'s linked; otherwise this station takes the object over and sends it as ' + (MY.call || 'your call') + '.';
  },
  open(o, lat, lon){
    this.cur = o; this.foreign = null; $('#oName').disabled = false;
    $('#objTitle').textContent = o ? 'Edit '+o.name : 'Add an object';
    $('#oName').value = o ? o.name : ''; $('#oComment').value = o ? o.comment : '';
    // A drawing keeps its code (area Tyy/Cxx first, multiline " }…{id}" last) out of the comment box.
    this.drawCode = null; $('#oComment').maxLength = 43;
    if (o && o.comment) { const a = o.sym === '\\l' ? DRAW.parseArea(o.comment) : null, m = a ? null : DRAW.parseMulti(o.comment);
      if (a) { const code = o.comment.slice(0, o.comment.length - (o.comment.slice(o.comment.indexOf(a.rest)).length || 0)); this.drawCode = {prefix:/^\d\d\d[\/1]\d\d\d(\{\d+\})?/.exec(o.comment)[0], suffix:'', what:DRAW.describe({area:a.area})}; $('#oComment').value = a.rest; }
      else if (m) { this.drawCode = {prefix:'', suffix:o.comment.slice(o.comment.lastIndexOf(' }') >= 0 ? o.comment.lastIndexOf(' }') : o.comment.lastIndexOf('}')), what:DRAW.describe({ml:m.ml})}; $('#oComment').value = m.rest; } }
    $('#oLat').value = (o ? o.lat : lat).toFixed(5); $('#oLon').value = (o ? o.lon : lon).toFixed(5);
    $('#oEvery').value = o ? String(o.every) : '10'; $('#oPath').value = o ? o.path : 'WIDE2-1'; ARAD.options($('#oVia'), o && o.via ? o.via : ARAD.view && ARAD.conn(ARAD.view) ? 'c:' + ARAD.conn(ARAD.view) : 'rf');   // on another radio's map: that radio
    $('#oSymFind').value = '';
    this.setSym(o ? o.sym : '/o'); this.sentLine();
    $('#objDelete').style.display = o ? '' : 'none'; $('#objSendNow').style.display = o ? '' : 'none'; $('#objHist').style.display = o ? '' : 'none'; this.hlBtn(); EVT.objBox();
    $('#objWhere').textContent = ((OPR.op && OPR.op.kind === 'support') || !MY.call ? (LINK.d && (LINK.d.stations || []).some(s => s.reach != null) ? 'It goes on every linked map, and a station with an APRS radio sends it under its callsign.' : MY.call ? 'Sent under this station\'s callsign, ' + MY.call + '.' : 'Link this CommsUnit to others, or set a callsign in Configuration first.') : 'Sent as ' + MY.call + '.') + (this.drawCode ? ' Drawing: ' + this.drawCode.what + '.' : '');
    if (this.drawCode) $('#oComment').maxLength = Math.max(0, (this.drawCode.suffix ? 200 : 43) - this.drawCode.prefix.length - this.drawCode.suffix.length);
    $('#objState').className = 'state'; $('#objState').textContent = '';
    SAVE.dirty($('#objSave'), false); $('#objDlg').classList.add('show'); setTimeout(() => $('#oName').focus(), 50);
  },
  close(){ $('#objDlg').classList.remove('show'); },
  hlBtn(){ const b = $('#objHl'), o = this.cur; b.style.display = o && !this.foreign ? '' : 'none'; if (o) b.textContent = HL.has('obj:' + o.name) ? 'Remove highlight' : 'Highlight'; const x = o && HL.get('obj:' + o.name); b.title = x ? 'Highlighted by ' + HL.by(x) + ' ' + HL.when(x) + (x.note ? ': ' + x.note : '') : 'Yellow rings on this map and every linked map'; },
  symCode:'/o',
  sym(){ return this.symCode; },
  setSym(code, fromCode, fromOverlay){
    this.symCode = code;
    if (!fromCode) $('#oSymOther').value = code;
    const alt = code[0] !== '/';
    if (!fromOverlay) $('#oOvl').value = alt && code[0] !== BSL ? code[0] : '';
    symBoth('#oSymPrev', code);
    $('#oSymName').textContent = code.length===2 ? symName(code[0], code[1]) : '';
    if (!$('#oSymFind').value) symTab(alt ? BSL : '/');
    ovlState();
    renderSymGrid();
  },
  async save(o, quiet){
    try {
      if (OPR.op && OPR.op.kind === 'support' && !quiet) await OPR.check(o.name + '\n' + (o.comment || ''));
      const r = await api('/api/objects', Object.assign({from:MY.call||''}, o));
      MAP.objs = r.objects; this.render(); MAP.drawObjs();
      if (!quiet) this.close();
      if (r.requested) { toast('Sent ' + o.name + ' to the Control Station (' + (r.requested.toName || 'another station') + '). It goes out once the Control Station publishes it.'); OREQ.load(); return; }
      if (r.published) { toast(o.name + ' is on every linked CommsUnit\'s map.' + (r.onAir === false ? ' It goes out on APRS when a station with an APRS radio is running.' : '')); OREQ.load(); return; }
      toast(r.tnc ? 'Sent '+o.name : 'Saved '+o.name+'. It goes out when the TNC is running.');
    } catch(e){ if (quiet) { toast(e.message, true); MAP.drawObjs(); } else { const b = $('#objSave'); if (!b.classList.contains('blocked')) SAVE.block(b, e.message); } }
  }
};
// The object change log: who created, changed, removed or took over an object, with Restore.
const LOGV = {
  d:null,
  async load(){ try { this.d = await api('/api/objects?log=1'); } catch(e){ return; } this.render(); },
  verb(a){ return {created:'created', changed:'changed', removed:'removed', takenOver:'taken over', restored:'restored'}[a] || a; },
  render(){
    const d = this.d; if (!d) return; const me = d.me, mine = new Set(MAP.objs.map(o => o.name));
    const rel = (d.log || []).filter(x => d.nc || x.ownerId === me || x.byId === me || mine.has(x.name) || x.action === 'takenOver').slice(0, 60);
    $('#objLogN').textContent = rel.length ? '(' + rel.length + ' in the last 7 days)' : '';
    $('#objLog').innerHTML = rel.length ? rel.map(x => {
      const can = x.before && (d.nc || x.ownerId === me || x.byId === me || (mine.has(x.name) && x.action === 'takenOver'));
      const t = new Date(+x.ts), when = t.toLocaleDateString(undefined, {month:'short', day:'numeric'}) + ' ' + t.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'});
      return `<div class="row" style="gap:8px;align-items:flex-start;padding:5px 0;border-bottom:1px solid var(--line)"><span class="muted" style="min-width:8.5em">${esc(when)}</span><span style="flex:1"><b>${esc(x.name)}</b> ${esc(this.verb(x.action))} by ${esc(x.byName || x.byCall)}${x.byCall && x.byName !== x.byCall ? ' (' + esc(x.byCall) + ')' : ''}${x.changes ? ': ' + esc(x.changes) : ''}${x.note ? ' <span class="muted">· ' + esc(x.note) + '</span>' : ''}</span>${can ? `<button class="btn sm ghost" type="button" data-orestore="${esc(x.id)}" title="Put it back the way it was before this change">Restore</button>` : ''}</div>`;
    }).join('') : '<div class="muted">No changes yet.</div>';
  },
  onEntry(e){ if (!this.d) return this.load(); if (!(this.d.log || []).some(x => x.id === e.id)) this.d.log.unshift(e); this.render();
    const en = MAP.ents['obj:' + e.name]; if (en && en.pending) { en.pending = null; const af = e.after; if (af && +af.lat && +af.lon && e.action === 'changed') { en.lat = +af.lat; en.lon = +af.lon; } MAP.draw(en); }   // 3.59.0: the station that sends it has moved it: show it there now
    if (e.ownerId === this.d.me && e.byId !== this.d.me) { toast(e.name + ' ' + this.verb(e.action) + ' by ' + (e.byName || e.byCall) + (e.changes ? ': ' + e.changes : '') + '.'); OBJ.load(); }
  }
};
document.addEventListener('click', async ev => { const b = ev.target.closest('[data-orestore]'); if (!b) return; ev.preventDefault();
  if (!await ASK.yes('Restore this object the way it was before that change? It goes out right away.')) return;
  try { const r = await api('/api/objects', {restore:b.dataset.orestore}); MAP.objs = r.objects || MAP.objs; OBJ.render(); MAP.drawObjs(); toast(r.routed ? 'Asked ' + r.routed + ' to restore it.' : 'Restored.'); LOGV.load(); } catch(e){ toast(e.message, true); } });
const SYMNAMES = {"/": {"!": "Police station", "#": "Digipeater", "$": "Phone", "%": "DX cluster", "&": "HF gateway", "'": "Small aircraft", "(": "Mobile satellite station", ")": "Wheelchair", "*": "Snowmobile", "+": "Red Cross", ",": "Boy Scouts", "-": "House", ".": "X", "/": "Red dot", "0": "Numbered circle 0", "1": "Numbered circle 1", "2": "Numbered circle 2", "3": "Numbered circle 3", "4": "Numbered circle 4", "5": "Numbered circle 5", "6": "Numbered circle 6", "7": "Numbered circle 7", "8": "Numbered circle 8", "9": "Numbered circle 9", ":": "Fire", ";": "Campground", "<": "Motorcycle", "=": "Railroad engine", ">": "Car", "?": "File server", "@": "Hurricane predicted path", "A": "Aid station", "B": "BBS", "C": "Canoe", "E": "Eyeball (event)", "F": "Farm vehicle (tractor)", "G": "Grid square (6 character)", "H": "Hotel", "I": "TCP/IP", "K": "School", "L": "PC user", "M": "Mac APRS", "N": "NTS station", "O": "Balloon", "P": "Police", "R": "RV", "S": "Space shuttle", "T": "SSTV", "U": "Bus", "V": "ATV", "W": "National Weather Service site", "X": "Helicopter", "Y": "Yacht (sailboat)", "Z": "WinAPRS", "[": "Person (jogger)", "\\": "Triangle (DF station)", "]": "Mailbox (PBBS)", "^": "Large aircraft", "_": "Weather station", "`": "Dish antenna", "a": "Ambulance", "b": "Bicycle", "c": "Incident command post", "d": "Fire station", "e": "Horse", "f": "Fire truck", "g": "Glider", "h": "Hospital", "i": "IOTA (islands on the air)", "j": "Jeep", "k": "Truck", "l": "Laptop", "m": "Mic-E repeater", "n": "Node", "o": "Emergency operations center", "p": "Rover (dog)", "q": "Grid square (4 character)", "r": "Repeater", "s": "Ship (power boat)", "t": "Truck stop", "u": "Semi truck", "v": "Van", "w": "Water station", "x": "X APRS (Unix)", "y": "Yagi antenna at home", "z": "Shelter"}, "\\": {"!": "Emergency", "#": "Digipeater (overlay)", "$": "Bank or ATM", "%": "Power plant", "&": "Gateway (overlay: I = IGate, R = receive only)", "'": "Crash site", "(": "Cloudy", ")": "Fire detection (MEO/MODIS)", "*": "Snow", "+": "Church", ",": "Girl Scouts", "-": "House (HF)", ".": "Unknown position", "/": "Waypoint destination", "0": "Circle (overlay: E = EchoLink, I = IRLP, S = AllStar)", "8": "Network node (802.11)", "9": "Gas station", ":": "Hail", ";": "Park or picnic area", "<": "Advisory (flag)", "=": "APRStt (touch tone)", ">": "Car (overlay)", "?": "Information kiosk", "@": "Hurricane or tropical storm", "A": "Box (overlay)", "B": "Blowing snow", "C": "Coast Guard", "D": "Drizzle", "E": "Smoke", "F": "Freezing rain", "G": "Snow shower", "H": "Haze", "I": "Rain shower", "J": "Lightning", "K": "Kenwood radio", "L": "Lighthouse", "M": "MARS", "N": "Navigation buoy", "O": "Rocket or balloon (overlay)", "P": "Parking", "Q": "Earthquake", "R": "Restaurant", "S": "Satellite", "T": "Thunderstorm", "U": "Sunny", "V": "VORTAC navigation aid", "W": "NWS site (overlay)", "X": "Pharmacy", "Y": "Radios and devices", "[": "Wall cloud", "^": "Aircraft (overlay)", "_": "Weather site (overlay)", "`": "Rain", "a": "ARRL, ARES or Winlink (overlay)", "b": "Blowing dust or sand", "c": "CERT, RACES or civil defense (overlay)", "d": "DX spot", "e": "Sleet", "f": "Funnel cloud", "g": "Gale flags", "h": "Ham store or hamfest", "i": "Point of interest (box)", "j": "Work zone", "k": "SUV or ATV (overlay)", "l": "Area symbol", "m": "Value sign", "n": "Triangle (overlay)", "o": "Small circle", "p": "Partly cloudy", "r": "Restrooms", "s": "Boat (overlay)", "t": "Tornado", "u": "Truck (overlay)", "v": "Van (overlay)", "w": "Flooding", "x": "Wreck or obstruction", "y": "Skywarn", "z": "Shelter (overlay)", "{": "Fog"}};
const BSL = String.fromCharCode(92);   // the alternate-table character
const SYMPICK = {tab:'/'};
function symName(t, c){ const base = (t==='/' ? SYMNAMES['/'] : SYMNAMES[BSL])[c]; return base ? base + (t!=='/' && t!==BSL ? ', overlay '+t : '') : 'Symbol '+t+c; }
function symTab(t){ SYMPICK.tab = t; $$('[data-symtab]').forEach(x => x.classList.toggle('on', x.dataset.symtab===t)); ovlState(); }
function ovlState(){ const on = SYMPICK.tab===BSL || OBJ.sym()[0]!=='/'; $('#oOvl').disabled = !on; $('#oOvlL').style.opacity = $('#oOvl').style.opacity = on ? 1 : .4; }
function renderSymGrid(){
  const q = $('#oSymFind').value.trim().toLowerCase(), cur = OBJ.sym();
  const tabs = q ? ['/', BSL] : [SYMPICK.tab];
  const items = [];
  tabs.forEach(t => Object.entries(SYMNAMES[t]).forEach(([c, n]) => { if (!q || n.toLowerCase().includes(q)) items.push([t, c, n]); }));
  const isOn = (t, c) => cur[1]===c && (t==='/' ? cur[0]==='/' : cur[0]!=='/');
  $('#oSymGrid').innerHTML = items.length ? items.map(([t,c,n]) => `<button type="button" data-sym="${esc(t+c)}" title="${esc(n)}  (${esc(t+c)})" class="${isOn(t,c)?'on':''}">${symPair(t, c)}</button>`).join('') : '<div class="none">No symbols match.</div>';
}
$('#oSymGrid').onclick = e => { const b = e.target.closest('[data-sym]'); if (!b) return; const ov = $('#oOvl').value.trim().toUpperCase(), code = b.dataset.sym; OBJ.setSym(code[0]===BSL && /^[0-9A-Z]$/.test(ov) ? ov+code[1] : code); SAVE.check($('#objSave')); };
$('#oSymFind').oninput = renderSymGrid;
$$('[data-symtab]').forEach(t => t.onclick = () => { symTab(t.dataset.symtab); renderSymGrid(); });
$('#oSymOther').oninput = () => { const v = $('#oSymOther').value; if (v.length===2) OBJ.setSym(v, true); };
$('#oOvl').oninput = () => { const ov = $('#oOvl').value.trim().toUpperCase(), cur = OBJ.sym(); if (cur[0]==='/') return; if (!ov || /^[0-9A-Z]$/.test(ov)) OBJ.setSym((ov || BSL) + cur[1], false, true); };
$('#objClose').onclick = () => OBJ.close();
function objProblem(){
  if (!$('#oName').value.trim()) return 'Give the object a name.';
  if (OBJ.sym().length !== 2) return 'The symbol code is two characters, like /r.';
  const la = $('#oLat').value.trim(), lo = $('#oLon').value.trim(); if (!la || !lo || isNaN(+la) || isNaN(+lo) || Math.abs(+la) > 90 || Math.abs(+lo) > 180) return 'Check the latitude and longitude.';
  return '';
}
SAVE.rule('#objSave', objProblem);
$('#objSave').onclick = () => {
  const dc = OBJ.drawCode, o = {name:$('#oName').value.trim(), oldName:OBJ.cur ? OBJ.cur.name : '', sym:OBJ.sym(), comment:dc ? dc.prefix + $('#oComment').value.trim() + dc.suffix : $('#oComment').value, lat:+$('#oLat').value, lon:+$('#oLon').value, every:+$('#oEvery').value, path:$('#oPath').value.trim(), via:$('#oVia').value};
  const why = objProblem(); if (why) { SAVE.failed(why); if (!o.name) $('#oName').focus({preventScroll:true}); return; }
  if (OBJ.foreign) { OBJ.foreignChange('edit', OBJ.foreign, o); return; }
  OBJ.save(o);
};
$('#objSendNow').onclick = () => { if (OBJ.cur) OBJ.sendNow(OBJ.cur.name); };
// My objects rolls up like the Configuration sections; remembered.
{ const pn = $('#objPanel'); try { pn.classList.toggle('cfg-rolled', localStorage.getItem('dws.objRolled') === '1'); } catch(e){ QUIET(e); }
  $('#objPanelH').addEventListener('click', e => { if (e.target.closest('.act, button, input, select, label, a')) return; const r = !pn.classList.contains('cfg-rolled'); pn.classList.toggle('cfg-rolled', r); try { localStorage.setItem('dws.objRolled', r ? '1' : '0'); } catch(x){ QUIET(x); } }); }
$('#objHl').onclick = () => { if (OBJ.cur) HL.set('obj:' + OBJ.cur.name, !HL.has('obj:' + OBJ.cur.name)); };
$('#objHist').onclick = () => { if (!OBJ.cur) return; const n = OBJ.cur.name; OBJ.close(); go('map'); setTimeout(() => PLAY.add('obj:' + n), 200); };
$('#objSendAll').onclick = async () => { if (!await ASK.yes('Send all ' + MAP.objs.length + ' objects now, 3 seconds apart?')) return; try { const r = await api('/api/objects', {sendNow:'*'}); toast(r.message); setTimeout(() => OBJ.load(), 4000); } catch(e){ toast(e.message, true); } };
$('#objDelete').onclick = async () => {
  const o = OBJ.cur; if (!o) return;
  try { const r = await api('/api/objects', {delete:o.name, lat:o.lat, lon:o.lon}); MAP.objs = r.objects; OBJ.render(); MAP.drawObjs(); OBJ.close(); if (r.requested) { toast('Asked the Control Station to remove ' + o.name + '.'); OREQ.load(); return; } toast(r.tnc ? 'Deleted '+o.name+' and told other stations to remove it' : 'Deleted '+o.name+'. Start the TNC next time first so other maps remove it too.'); }
  catch(e){ $('#objState').className='state bad'; $('#objState').textContent = e.message; }
};
document.addEventListener('keydown', e => { if (e.key==='Escape' && $('#objDlg').classList.contains('show')) OBJ.close(); });


/* ================================================ APRS PACKET PARSER (positions, symbols, objects, Mic-E) */
// Works on "SRC>DST,PATH:info" text as Dire Wolf prints it (non-printing bytes as <0xNN>) or as APRS-IS sends it.
// Drawings on the map: APRS area objects (symbol \l with Tyy/Cxx: circle, line, ellipse, triangle, box, outlined or
// filled, in 16 colors; lines may carry a {miles} corridor) and multiline drawings (" }" + line type + shape + scale +
// point pairs + "{" + 5-character id at the end of an object's comment: polygons and paths, as the NWS sends).
var DRAW = {
  layer:null, shapes:{}, own:{},
  COLORS:['#111111','#2f6bff','#29b34a','#22c3d6','#e5484d','#b05ce0','#f0d020','#b8c2c8','#3a3a3a','#1f3f8f','#1f6e33','#1a7380','#8c2b2e','#6b3a87','#8f7d14','#6d767c'],
  COLOR_NAMES:['Black','Blue','Green','Cyan','Red','Violet','Yellow','Gray','Dark gray','Dark blue','Dark green','Dark cyan','Dark red','Dark violet','Dark yellow','Dark gray'],
  SHAPES:{0:'Circle',1:'Line',2:'Ellipse',3:'Triangle',4:'Box',5:'Filled circle',6:'Line',7:'Filled ellipse',8:'Filled triangle',9:'Filled box'},
  ML_COLOR:{a:'#e5484d',b:'#e5484d',c:'#e5484d',d:'#f0d020',e:'#f0d020',f:'#f0d020',g:'#2f6bff',h:'#2f6bff',i:'#2f6bff',j:'#29b34a',k:'#29b34a',l:'#29b34a'},
  // offsets: degrees = value² / 1500 (APRS 1.0.1 errata, WB4APR)
  deg(v){ return v * v / 1500; },
  val(deg){ return Math.max(0, Math.min(99, Math.round(Math.sqrt(Math.abs(deg) * 1500)))); },
  parseArea(c){
    const m = /^(\d)(\d\d)([\/1])(\d)(\d\d)(\{(\d{1,4})\})?/.exec(c || ''); if (!m) return null;
    const color = (m[3] === '1' ? 10 : 0) + +m[4]; if (color > 15) return null;
    return {area:{t:+m[1], yy:+m[2], color, xx:+m[5], corr:m[7] != null ? +m[7] : null}, rest:c.slice(m[0].length).trim()};
  },
  areaCode(t, yy, xx, color, corr){ return String(t) + String(yy).padStart(2, '0') + (color >= 10 ? '1' : '/') + String(color % 10) + String(xx).padStart(2, '0') + (corr ? '{' + Math.round(corr) + '}' : ''); },
  parseMulti(c){
    const m = /\s?\}([a-l])([0-9?])([!-~])([!-z]*)\{([0-9A-Za-z]{5})\s*$/.exec(c || ''); if (!m || m[4].length < 4 || m[4].length % 2) return null;
    const scale = 0.0001 * Math.pow(10, (m[3].charCodeAt(0) - 33) / 20), pts = [];
    for (let i = 0; i < m[4].length; i += 2) pts.push([(m[4].charCodeAt(i) - 78) * scale, (m[4].charCodeAt(i + 1) - 78) * scale]);
    return {ml:{lt:m[1], shape:m[2], pts, id:m[5]}, rest:c.slice(0, m.index).trim()};
  },
  // points (lat, lon) → " }" code; the first point is the object's own position
  multiCode(lt, shape, pts, id){
    const [la0, lo0] = pts[0]; let mx = 0; pts.forEach(([a, b]) => { mx = Math.max(mx, Math.abs(a - la0), Math.abs(b - lo0)); });
    let k = 33; while (k < 113 && mx / (0.0001 * Math.pow(10, (k - 33) / 20)) > 44) k += 20;   // whole decades only (0.0001° to 1°), as the spec writes the scale
    const sc = 0.0001 * Math.pow(10, (k - 33) / 20), ch = v => String.fromCharCode(Math.max(33, Math.min(122, 78 + Math.round(v / sc))));
    return ' }' + lt + shape + String.fromCharCode(k) + pts.slice(0, 23).map(([a, b]) => ch(a - la0) + ch(-(b - lo0))).join('') + '{' + (id || Math.random().toString(36).slice(2, 7).toUpperCase().padEnd(5, 'X')) + '';
  },
  describe(e){
    if (e.area) return (this.SHAPES[e.area.t] || 'Area') + ', ' + this.COLOR_NAMES[e.area.color].toLowerCase() + (e.area.corr ? ', ' + e.area.corr + ' mi corridor each side' : '');
    if (e.ml) { const c = {a:'red',b:'red',c:'red',d:'yellow',e:'yellow',f:'yellow',g:'blue',h:'blue',i:'blue',j:'green',k:'green',l:'green'}[e.ml.lt]; return (e.ml.shape === '0' ? 'Area' : 'Line') + ', ' + c + ', ' + (e.ml.pts.length) + ' points'; }
    return '';
  },
  // Leaflet layers for a drawing at lat/lon
  build(lat, lon, area, ml){
    const out = [];
    if (area) {
      const col = this.COLORS[area.color], dy = this.deg(area.yy), dx = this.deg(area.xx), t = area.t, fill = t >= 5 && t !== 6;
      const st = {color:col, weight:3, opacity:.95, fill, fillColor:col, fillOpacity:fill ? .28 : 0, interactive:false};
      const ell = (ry, rx) => { const p = []; for (let i = 0; i < 48; i++) { const a = i / 48 * 2 * Math.PI; p.push([lat + ry * Math.sin(a), lon + rx * Math.cos(a)]); } return p; };
      if (t === 0 || t === 5) out.push(L.polygon(ell(dy, dy / Math.cos(lat * Math.PI / 180)), st));
      else if (t === 2 || t === 7) out.push(L.polygon(ell(dy, dx), st));
      else if (t === 4 || t === 9) out.push(L.polygon([[lat, lon], [lat, lon + dx], [lat - dy, lon + dx], [lat - dy, lon]], st));
      else if (t === 3 || t === 8) out.push(L.polygon([[lat, lon], [lat - dy, lon + dx], [lat - dy, lon - dx]], st));
      else if (t === 1 || t === 6) {
        const end = [lat - dy, t === 1 ? lon + dx : lon - dx];
        if (area.corr) {   // corridor: miles each side of the line
          const kmLat = 111.32, kmLon = 111.32 * Math.cos(lat * Math.PI / 180), vx = (end[1] - lon) * kmLon, vy = (end[0] - lat) * kmLat, len = Math.hypot(vx, vy) || 1, w = area.corr * 1.609;
          const ox = -vy / len * w / kmLon, oy = vx / len * w / kmLat;
          out.push(L.polygon([[lat + oy, lon + ox], [end[0] + oy, end[1] + ox], [end[0] - oy, end[1] - ox], [lat - oy, lon - ox]], Object.assign({}, st, {weight:1, fill:true, fillOpacity:.15, dashArray:'4 4'})));
        }
        out.push(L.polyline([[lat, lon], end], st));
      }
    } else if (ml) {
      const col = this.ML_COLOR[ml.lt] || '#e5484d', k = 'abcdefghijkl'.indexOf(ml.lt) % 3, dash = k === 1 ? '10 7' : k === 2 ? '3 5 10 5' : null;
      const pts = ml.pts.map(([a, b]) => [lat + a, lon - b]);
      const st = {color:col, weight:3, opacity:.95, dashArray:dash, interactive:false};
      out.push(ml.shape === '0' ? L.polygon(pts, Object.assign({fill:true, fillColor:col, fillOpacity:.08}, st)) : L.polyline(pts, st));
    }
    return out;
  },
  put(key, layers){ this.drop(key); if (!layers.length) return; if (!this.layer) this.layer = L.layerGroup().addTo(MAP.map); this.shapes[key] = layers; layers.forEach(l => l.addTo(this.layer)); },
  drop(key){ const l = this.shapes[key]; if (l) { l.forEach(x => x.remove()); delete this.shapes[key]; } },
  // keep a heard object's drawing in step with its marker
  sync(e){
    if (!MAP.map || !e) return;
    if (!(e.area || e.ml) || e.dead || !MAP.marks[e.key] || OBJ.byName(e.label)) { this.drop(e.key); return; }
    const sig = JSON.stringify([e.lat, e.lon, e.area, e.ml]); if (this.shapes[e.key] && this.shapes[e.key]._sig === sig) return;
    this.put(e.key, this.build(e.lat, e.lon, e.area, e.ml)); if (this.shapes[e.key]) this.shapes[e.key]._sig = sig;
  },
  // your own objects that are drawings
  syncOwn(shown){
    const names = new Set();
    shown.forEach(o => { const a = o.sym === '\\l' ? this.parseArea(o.comment) : null, m = a ? null : this.parseMulti(o.comment);
      if (!a && !m) return; const k = 'mine:' + o.name; names.add(k);
      const sig = JSON.stringify([o.lat, o.lon, o.comment]); if (this.shapes[k] && this.shapes[k]._sig === sig) return;
      this.put(k, this.build(+o.lat, +o.lon, a && a.area, m && m.ml)); if (this.shapes[k]) this.shapes[k]._sig = sig; });
    Object.keys(this.shapes).forEach(k => { if (k.startsWith('mine:') && !names.has(k)) this.drop(k); });
  },
  sweep(){ Object.keys(this.shapes).forEach(k => { if (!k.startsWith('mine:') && !MAP.marks[k]) this.drop(k); }); }
};
function aprsParse(raw){
  try {
    raw = String(raw).replace(/<0x([0-9a-f]{2})>/gi, (_, h) => String.fromCharCode(parseInt(h, 16)));
    const c = raw.indexOf(':'); if (c < 0) return null;
    const head = raw.slice(0, c), info = raw.slice(c+1);
    const gt = head.indexOf('>'); if (gt < 1) return null;
    const src = head.slice(0, gt).replace(/\*$/,''), rest = head.slice(gt+1).split(',');
    const dst = rest[0], path = rest.slice(1);
    const r = {src, dst, path, info, viaIs: path.some(x => /^(TCPIP|TCPXX|qA.)\*?$/i.test(x))};
    const t = info[0];
    if (t === '}') { const inner = aprsParse(info.slice(1)); if (inner) inner.thirdParty = true; return inner; }
    let pos = null, body = '';
    if (t === '!' || t === '=') { pos = aprsPos(info.slice(1)); }
    else if (t === '/' || t === '@') { pos = aprsPos(info.slice(8)); }
    else if (t === ';' && info.length >= 18) {
      r.obj = info.slice(1, 10).replace(/\s+$/,''); r.kill = info[10] === '_';
      pos = aprsPos(info.slice(18));
    }
    else if (t === ')') {
      const m = /^\)([\x20-\x7e]{3,9}?)([!_])/.exec(info);
      if (m) { r.obj = m[1].trim(); r.item = true; r.kill = m[2] === '_'; pos = aprsPos(info.slice(m[0].length)); }
    }
    else if ((t === '`' || t === "'" || t === '\x1c' || t === '\x1d') && info.length >= 9) { pos = micE(dst, info); }
    if (t === '_' && info.length > 9) { r.wx = aprsWx(info.slice(9)); return r; }   // weather report without a position
    if (!pos) return r;
    Object.assign(r, pos);
    if (r.symC === '_') { const w = aprsWx(r.comment); if (w) r.wx = w; }
    if (r.comment) { const ml = DRAW.parseMulti(r.comment); if (ml) { r.ml = ml.ml; r.comment = ml.rest; } }   // a multiline drawing at the end of the comment
    return r;
  } catch(e){ return null; }
}
function aprsPos(s){
  let m = /^(\d{2})([\d ]{2}\.[\d ]{2})([NS])(.)(\d{3})([\d ]{2}\.[\d ]{2})([EW])(.)/.exec(s);
  if (m) {
    const lat = (+m[1] + parseFloat(m[2].replace(/ /g,'0'))/60) * (m[3]==='S'?-1:1);
    const lon = (+m[5] + parseFloat(m[6].replace(/ /g,'0'))/60) * (m[7]==='W'?-1:1);
    const r = {lat, lon, symT:m[4], symC:m[8], comment:s.slice(19)};
    const ar = m[4] === '\\' && m[8] === 'l' ? DRAW.parseArea(r.comment) : null;   // an area object: Tyy/Cxx after the symbol, not course/speed
    if (ar) { r.area = ar.area; r.comment = ar.rest; return r; }
    const cs = /^(\d{3})\/(\d{3})/.exec(r.comment); if (cs && m[8] !== '_') { r.course = +cs[1]; r.speed = Math.round(+cs[2]*1.852); r.comment = r.comment.slice(7); }
    return r;
  }
  // compressed: table, 4 lat, 4 lon (base 91), code
  if (s.length >= 10 && /^[\/\\A-Za-j]$/.test(s[0]) && /^[!-{]{8}$/.test(s.slice(1,9))) {
    const b91 = x => [...x].reduce((a, ch) => a*91 + ch.charCodeAt(0) - 33, 0);
    const lat = 90 - b91(s.slice(1,5))/380926, lon = -180 + b91(s.slice(5,9))/190463;
    if (Math.abs(lat) <= 90 && Math.abs(lon) <= 180) {
      let tab = s[0]; if (/[a-j]/.test(tab)) tab = String.fromCharCode(tab.charCodeAt(0) - 49);   // a-j stand for overlay 0-9
      return {lat, lon, symT:tab, symC:s[9], comment:s.slice(13)};
    }
  }
  return null;
}
function micE(dst, info){
  const d = dst.split('-')[0]; if (d.length < 6) return null;
  const dig = ch => /[0-9]/.test(ch) ? +ch : /[A-J]/.test(ch) ? ch.charCodeAt(0)-65 : /[P-Y]/.test(ch) ? ch.charCodeAt(0)-80 : /[KLZ]/.test(ch) ? 0 : NaN;
  const n = [...d.slice(0,6)].map(dig); if (n.some(isNaN)) return null;
  let lat = n[0]*10 + n[1] + (n[2]*10 + n[3] + (n[4]*10 + n[5])/100)/60;
  if (!/[P-Z]/.test(d[3])) lat = -lat;
  const off = /[P-Z]/.test(d[4]) ? 100 : 0, west = /[P-Z]/.test(d[5]);
  const b = i => info.charCodeAt(i) - 28;
  let deg = b(1) + off; if (deg >= 180 && deg <= 189) deg -= 80; else if (deg >= 190 && deg <= 199) deg -= 190;
  let min = b(2); if (min >= 60) min -= 60;
  let lon = deg + (min + b(3)/100)/60; if (west) lon = -lon;
  let sp = b(4)*10 + Math.floor(b(5)/10), course = (b(5)%10)*100 + b(6);
  if (sp >= 800) sp -= 800; if (course >= 400) course -= 400;
  if (Math.abs(lat) > 90 || Math.abs(lon) > 180) return null;
  const emerg = [...d.slice(0,3)].every(ch => /[0-9L]/.test(ch));   // Mic-E message 000 = Emergency
  return {lat, lon, symC:info[7], symT:info[8], speed:Math.round(sp*1.852), course, comment:info.slice(9), mice:true, emerg};
}
// The aprs.fi symbol set: 16 per row starting at "!", in primary (/), alternate (\) and overlay sheets.
function symHtml(t, c, size){
  size = size || 24;
  const k = (c||'').charCodeAt(0) - 33; if (!(k >= 0 && k < 94)) return `<span class="sym" style="width:${size}px;height:${size}px"></span>`;
  const pos = i => `-${(i%16)*size}px -${Math.floor(i/16)*size}px`;
  const sheet = t === '/' ? 0 : 1, sz = `${16*size}px ${6*size}px`;
  let h = `<span class="sym" style="width:${size}px;height:${size}px;background:url(/sym${sheet}.png?t=${TOKEN}) ${pos(k)} / ${sz}">`;
  if (t && t !== '/' && t !== '\\') { const o = t.charCodeAt(0) - 33; if (o >= 0 && o < 94) h += `<span style="position:absolute;inset:0;background:url(/sym2.png?t=${TOKEN}) ${pos(o)} / ${sz}"></span>`; }
  return h + '</span>';
}

