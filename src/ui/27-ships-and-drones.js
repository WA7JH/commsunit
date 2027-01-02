// 3.59.0: a ship's name and type, yours or what it sends. Each fills in until AIS sends one, or always wins, as you choose.
const SHNAME = {
  cur:null,
  typeOf(t){ return t == null || t <= 0 ? '' : shipTypeName({type:t}); },
  ais(n, t){ return (n ? n : 'no name yet') + ', ' + (this.typeOf(t) ? this.typeOf(t).toLowerCase() : 'no type yet'); },
  async open(mmsi){
    let r; try { r = await api('/api/ais?mine=' + encodeURIComponent(mmsi)); } catch(x){ toast(x.message, true); return; }
    this.cur = r;
    $('#shnT').textContent = 'Name and type for ' + (r.aisName || r.name || 'ship ' + mmsi); $('#shnMmsi').textContent = 'MMSI ' + mmsi + (r.from ? '. Set by ' + r.from + '; what you save here replaces it.' : '');
    $('#shnName').value = r.name || ''; $('#shnKind').innerHTML = '<option value="">No type of mine</option>' + Object.entries(SHIP_MINE).map(([k, v]) => `<option value="${k}">${v}</option>`).join(''); $('#shnKind').value = r.kind || '';
    $('#shnNameAis').textContent = 'AIS says: ' + (r.aisName || 'nothing yet'); $('#shnKindAis').textContent = 'AIS says: ' + (this.typeOf(r.aisType) || 'nothing yet');
    $(r.nameAlways ? '#shnNA' : '#shnNF').checked = true; $(r.kindAlways ? '#shnKA' : '#shnKF').checked = true;
    $('#shnPriv').checked = !!r.private; $('#shnE').textContent = ''; $('#shnClear').disabled = !r.name && !r.kind;
    SAVE.dirty($('#shnSave'), false); $('#shnSave').textContent = 'Save'; this.hint(); $('#shnDlg').showModal(); setTimeout(() => $('#shnName').focus(), 30);
  },
  // What the map will show with what's in the window now.
  hint(){
    const r = this.cur, n = $('#shnName').value.trim().toUpperCase(), k = $('#shnKind').value; if (!r) return;
    const name = n && ($('#shnNA').checked || !r.aisName) ? n : r.aisName, type = k && ($('#shnKA').checked || !(r.aisType > 0)) ? SHIP_MINE[k] : this.typeOf(r.aisType);
    $('#shnHint').textContent = 'On the map: ' + (name || r.mmsi) + ', ' + (type || 'type not known') + '.';
  },
  async save(clear){
    const body = clear ? {mineMmsi:this.cur.mmsi, name:'', kind:''} : {mineMmsi:this.cur.mmsi, name:$('#shnName').value, nameAlways:$('#shnNA').checked, kind:$('#shnKind').value, kindAlways:$('#shnKA').checked, private:$('#shnPriv').checked};
    try { const r = await api('/api/ais', body); if (SHIPS.cfg) Object.assign(SHIPS.cfg, {info:r.info, names:r.names}); this.list(); $('#shnDlg').close(); toast(clear || (!r.name && !r.kind) ? 'Using what the ship sends.' : 'Saved.'); MAP.map && MAP.map.closePopup(); }
    catch(x){ const b = $('#shnSave'); if (!b.classList.contains('blocked')) SAVE.block(b, x.message); }
  },
  list(){ SHTAG.list(); }
};
document.addEventListener('click', ev => { const b = ev.target.closest('[data-shname]'); if (!b) return; ev.preventDefault(); SHNAME.open(b.dataset.shname); });
$('#shnForm').addEventListener('submit', ev => { ev.preventDefault(); SHNAME.save(); });
$('#shnForm').addEventListener('input', () => SHNAME.hint());
$('#shnNo').onclick = () => $('#shnDlg').close(); $('#shnClear').onclick = () => SHNAME.save(true);
// 3.96.0: your own ship tags as a form and a list. They're kept as the lines they were ("shRoles"); the text is under "Edit as text".
const SHTAG = {
  WORDS:{highlight:'Highlight', cg:'Coast Guard', icebreaker:'Coast Guard icebreaker', tender:'Coast Guard buoy tender', law:'Law enforcement', fire:'Fireboat', medical:'Medical', sar:'Search and rescue', ferry:'Ferry'},
  SAME:{hi:'highlight', hl:'highlight', coastguard:'cg', uscg:'cg', coast:'cg', cutter:'cg', buoytender:'tender', police:'law', fireboat:'fire', rescue:'sar', med:'medical', hospital:'medical', wsf:'ferry'}, was:'', text:null,
  set(text){ this.text = String(text || ''); SHTAGS.set(this.text); const b = $('#shRoles'); if (b && document.activeElement !== b) b.value = this.text; this.list(); },
  lines(){ return String(this.text || '').split('\n').map(l => l.trim()).filter(l => l && l[0] !== '#').map(raw => { const priv = /[\s,]+private\s*$/i.test(raw), l = raw.replace(/[\s,]+private\s*$/i, ''), i = l.search(/[\s,][^\s,]*$/), w = i < 1 ? '' : l.slice(i + 1).toLowerCase(), word = this.SAME[w] || w; return this.WORDS[word] ? {raw, priv, word, key:l.slice(0, i).trim().replace(/,$/, '').toUpperCase()} : {raw, bad:true, key:raw}; }); },
  // 3.98.0: one row for each ship, whoever named or tagged it: {key, tag, info, theirs:{sh, shi}, ...}
  rows(){
    const m = new Map(), at = k => { if (!m.has(k)) m.set(k, {key:k, num:/^\d{9}$/.test(k)}); return m.get(k); }, cfg = SHIPS.cfg || {}, split = l => { const f = l.split(','); return {name:f[0] || '', na:f[1] === 'always', kind:f[2] || '', ka:f[3] === 'always'}; };
    this.lines().forEach(x => { if (x.bad) m.set('!' + x.raw, {key:x.raw, bad:x}); else at(x.key).tag = x; });
    String(cfg.info || '').split('\n').forEach(l => { l = l.trim(); if (l[9] !== ',') return; const priv = /[\s,]+private\s*$/i.test(l); at(l.slice(0, 9)).info = Object.assign(split(l.slice(10).replace(/[\s,]+private\s*$/i, '')), {priv}); });
    TAGS.others('sh').forEach(x => { at(x.key).sh = x; }); TAGS.others('shi').forEach(x => { Object.assign(at(x.key), {shi:x, far:split(String(x.value || ''))}); });
    return [...m.values()].map(r => {
      if (r.bad) return r; const e = r.num && MAP.ents['sh:' + r.key], own = r.info, far = r.far || {}; r.mine = !!(r.tag || own);
      r.name = !r.num ? r.key : own && own.name || far.name || ''; r.ais = r.num && !r.name ? (e && e.name) || (cfg.known || {})[r.key] || '' : ''; r.nameWhen = own && own.name ? own.na : far.na; r.kind = own && own.kind || far.kind || ''; r.kindWhen = own && own.kind ? own.ka : far.ka;
      r.word = r.tag ? r.tag.word : r.sh ? this.word(r.sh.value) : ''; r.priv = !!(r.tag ? r.tag.priv : own && own.priv); return r;
    }).sort((a, b) => !!b.bad - !!a.bad || !(a.name || a.ais) - !(b.name || b.ais) || (a.name || a.ais || a.key).localeCompare(b.name || b.ais || b.key));
  },
  word(v){ v = String(v || '').toLowerCase(); return this.WORDS[v] ? v : this.SAME[v] || v; },
  // Who set it, and what a linked station says when it's something else
  by(r){
    const who = [...new Set([r.sh, r.shi].filter(Boolean).map(x => x.ownerName || x.byName || 'a linked station'))], says = [];
    if (r.tag && r.sh && TAGS.has(r.sh) === 'differs') says.push((r.sh.ownerName || 'A linked station') + '\'s tag: ' + (this.WORDS[this.word(r.sh.value)] || r.sh.value)); if (r.info && r.far) { if (r.far.name && r.info.name && r.far.name !== r.info.name) says.push((r.shi.ownerName || 'A linked station') + '\'s name: ' + r.far.name); if (r.far.kind && r.info.kind && r.far.kind !== r.info.kind) says.push((r.shi.ownerName || 'A linked station') + '\'s type: ' + (SHIP_MINE[r.far.kind] || r.far.kind)); }
    return esc([r.mine ? 'You' : '', ...who].filter(Boolean).join(' and ')) + (r.priv ? '<div class="hint">Kept on this station</div>' : '') + says.map(s => `<div class="hint">${esc(s)}. Yours shows on this map.</div>`).join('');
  },
  copies(r){ return [r.sh, r.shi].filter(x => x && TAGS.has(x) !== 'same'); },
  list(){
    const el = $('#shTagList'); if (!el || this.text == null) return; const all = this.rows(), q = $('#shTagFind').value.trim().toUpperCase(), l = q ? all.filter(r => [r.key, r.name, r.ais, this.WORDS[r.word], SHIP_MINE[r.kind]].join(' ').toUpperCase().includes(q)) : all, when = (v, a) => v && !a ? '<div class="hint">Until the ship sends one</div>' : '';
    $('#shTagFind').hidden = all.length < 9; this.shown = l;
    const h = (l.length ? '<div class="tablewrap" style="max-height:460px;overflow:auto"><table class="tbl small"><thead><tr><th>MMSI</th><th>Name</th><th>Type</th><th>Tag</th><th>Set by</th><th></th></tr></thead><tbody>' + l.map((r, i) =>
      `<tr>${r.bad ? `<td colspan="5"><span class="mono">${esc(r.key)}</span><div class="hint" style="color:var(--warn)">This line isn't used: CommsUnit can't tell the ship or the tag from it.</div></td>` : `<td class="mono" style="white-space:nowrap">${r.num ? esc(r.key) : ''}</td><td>${r.name ? esc(r.name) + (r.num ? when(r.name, r.nameWhen) : '') : r.ais ? esc(r.ais) + '<div class="hint">From the ship</div>' : ''}</td><td>${r.kind ? esc(SHIP_MINE[r.kind] || r.kind) + when(r.kind, r.kindWhen) : ''}</td><td>${esc(this.WORDS[r.word] || r.word || '')}</td><td>${this.by(r)}</td>`}<td style="text-align:right;white-space:nowrap">${!r.bad && this.copies(r).length ? `<button class="btn sm ghost" type="button" data-shcopy="${i}">Copy to mine</button> ` : ''}<button class="btn sm ghost" type="button" data-shtag="${i}">Change</button> <button class="btn sm ghost" type="button" data-shuntag="${i}">Remove</button></td></tr>`).join('') + '</tbody></table></div>' + TAGS.copyAll('sh shi')
      : `<p class="hint" style="margin:0">${q ? 'No ship in the list matches.' : 'No ships named or tagged yet.'}</p>`);
    if (el._h !== h) { el._h = h; el.innerHTML = h; }
  },
  took(r){ if (SHIPS.cfg) Object.assign(SHIPS.cfg, {info:r.info, roles:r.roles, names:r.names, known:r.known}); this.set(r.roles); Object.values(MAP.ents).forEach(e => { if (e.ship) MAP.draw(e); }); },
  clean(){ return !$('#shTagText .btn.save.dirty') || $('#shRoles').value === this.text || (toast('You have unsaved changes under Edit tags as text. Save them first.', true), false); },
  clear(){ this.was = ''; this.had = null; $('#shTagForm').reset(); $('#shTagAdd').textContent = 'Add'; $('#shTagNo').hidden = true; $('#shTagE').textContent = ''; },
  async send(body){ const r = await api('/api/ais', body); this.took(r); }
};
$('#shTagWord').innerHTML = '<option value="">No tag</option>' + Object.entries(SHTAG.WORDS).map(([k, v]) => `<option value="${k}">${v}</option>`).join('');
setTimeout(() => { $('#shTagKind').innerHTML = '<option value="">No type</option>' + Object.entries(SHIP_MINE).map(([k, v]) => `<option value="${k}">${v}</option>`).join(''); }, 0);   // the names of the types come further down
$('#shTagFind').oninput = () => SHTAG.list();
$('#shTagForm').addEventListener('submit', async ev => {
  ev.preventDefault(); if (!SHTAG.clean()) return; const v = id => $('#shTag' + id).value.trim(), mmsi = v('Mmsi'), name = v('Name'), was = SHTAG.was, body = {tagShip:v('Word'), mmsi, name, kind:v('Kind'), private:$('#shTagPriv').checked, was};
  if (name || body.kind) if (!was || SHTAG.had !== v('When')) body.when = v('When');   // not touched: each keeps its own
  try { await SHTAG.send(body); SHTAG.clear(); toast((was ? 'Changed ' : 'Added ') + (name || mmsi) + '.'); $('#shTagMmsi').focus(); } catch(e){ $('#shTagE').textContent = e.message; }
});
$('#shTagNo').onclick = () => SHTAG.clear();
$('#shTagList').addEventListener('click', async ev => {
  const b = ev.target.closest('[data-shtag],[data-shuntag],[data-shcopy]'); if (!b || !SHTAG.clean()) return; const d = b.dataset, r = SHTAG.shown[+(d.shtag || d.shuntag || d.shcopy)]; if (!r) return;
  if (d.shcopy) { TAGS.copy(SHTAG.copies(r).map(x => ({kind:x.kind, key:x.key}))); return; }
  if (d.shuntag) {
    const c = SHIPS.cfg || {}, old = {putBack:true, shRoles:SHTAG.text, shInfo:c.info || '', shNames:c.names || ''};
    try {
      if (r.bad || r.mine) { await SHTAG.send({untagShip:r.key}); if (SHTAG.was === r.key) SHTAG.clear(); toastUndo('Removed ' + (r.name || r.key) + ' from yours.', async () => { try { await SHTAG.send(old); toast('It\'s back.'); } catch(e){ toast(e.message, true); } }); return; }
      if (!await ASK.yes('Remove ' + (r.name || r.key) + ' from the list on every linked CommsUnit? ' + (r.sh || r.shi).ownerName + ' made it.')) return;
      for (const x of [r.sh, r.shi].filter(Boolean)) { const t = await api('/api/tags', {action:'remove', kind:x.kind, key:x.key, value:''}); TAGS.list = t.shared || []; } TAGS.apply(); TAGS.render(); toast('Removed everywhere.');
    } catch(e){ toast(e.message, true); } return;
  }
  const m = r.bad && /\b\d{9}\b/.exec(r.key); SHTAG.clear(); SHTAG.was = r.key; $('#shTagMmsi').value = r.num ? r.key : m ? m[0] : ''; $('#shTagName').value = r.bad ? '' : r.name; $('#shTagKind').value = r.kind || ''; $('#shTagWord').value = r.word || ''; $('#shTagPriv').checked = !!r.priv;
  $('#shTagWhen').value = SHTAG.had = (r.name ? r.nameWhen : r.kind ? r.kindWhen : true) ? 'always' : 'fill'; $('#shTagAdd').textContent = 'Save'; $('#shTagNo').hidden = false; $('#shTagMmsi').focus(); $('#shTagForm').scrollIntoView({block:'nearest'});
});
// The same for aircraft, which have only tags
const ACTAG = {
  WORDS:{law:'Law enforcement', fire:'Firefighting', med:'Medical', cg:'Coast Guard', mil:'Military', highlight:'Highlight', none:'None'}, SAME:{medical:'med', military:'mil', police:'law', coastguard:'cg', uscg:'cg', coast:'cg', hi:'highlight', hl:'highlight', '':'none'}, text:null, was:'',
  word(v){ v = String(v || '').toLowerCase(); return this.WORDS[v] ? v : this.SAME[v] || v; },
  set(text){ this.text = String(text || ''); const b = $('#acRoles'); if (b && document.activeElement !== b) b.value = this.text; this.list(); },
  lines(){ return String(this.text || '').split('\n').map(l => l.trim()).filter(l => l && l[0] !== '#').map(raw => { const priv = /[\s,]+private\s*$/i.test(raw), p = raw.replace(/[\s,]+private\s*$/i, '').split(/[\s,]+/), word = this.word(p[1]); return p[1] && this.WORDS[word] ? {raw, priv, key:p[0].toUpperCase(), word} : {raw, key:raw, bad:true}; }); },
  rows(){ const m = new Map(); this.lines().forEach(x => m.set(x.bad ? '!' + x.raw : x.key, Object.assign({mine:true}, x))); TAGS.others('ac').forEach(x => { const r = m.get(x.key) || {key:x.key, word:this.word(x.value)}; r.ac = x; m.set(x.key, r); }); return [...m.values()].sort((a, b) => !!b.bad - !!a.bad || a.key.localeCompare(b.key)); },
  known(k){ const e = Object.values(MAP.ents).find(x => x.ac && (String(x.hex || '').toUpperCase() === k || String(x.n || '').toUpperCase() === k)); return e ? [e.n && e.n !== k ? e.n : '', e.owner ? titleCase(e.owner) : ''].filter(Boolean).join(', ') : ''; },
  list(){
    const el = $('#acTagList'); if (!el || this.text == null) return; const l = this.shown = this.rows();
    const h = l.length ? '<div class="tablewrap" style="max-height:460px;overflow:auto"><table class="tbl small"><thead><tr><th>Aircraft</th><th>Tag</th><th>Set by</th><th></th></tr></thead><tbody>' + l.map((r, i) => { const who = r.ac && (r.ac.ownerName || r.ac.byName || 'a linked station'), k = r.bad ? '' : this.known(r.key);
      return `<tr>${r.bad ? `<td colspan="3"><span class="mono">${esc(r.raw)}</span><div class="hint" style="color:var(--warn)">This line isn't used: CommsUnit can't tell the aircraft or the tag from it.</div></td>` : `<td><span class="mono">${esc(r.key)}</span>${k ? `<div class="hint">${esc(k)}</div>` : ''}</td><td>${esc(this.WORDS[r.word] || r.word)}</td><td>${esc([r.mine ? 'You' : '', who || ''].filter(Boolean).join(' and '))}${r.priv ? '<div class="hint">Kept on this station</div>' : ''}${r.mine && r.ac && TAGS.has(r.ac) === 'differs' ? `<div class="hint">${esc(who)}'s tag: ${esc(this.WORDS[this.word(r.ac.value)] || r.ac.value)}. Yours shows on this map.</div>` : ''}</td>`}<td style="text-align:right;white-space:nowrap">${r.ac && TAGS.has(r.ac) !== 'same' ? `<button class="btn sm ghost" type="button" data-accopy="${i}">Copy to mine</button> ` : ''}<button class="btn sm ghost" type="button" data-actag="${i}">Change</button> <button class="btn sm ghost" type="button" data-acrem="${i}">Remove</button></td></tr>`; }).join('') + '</tbody></table></div>' + TAGS.copyAll('ac')
      : '<p class="hint" style="margin:0">No aircraft tagged yet.</p>';
    if (el._h !== h) { el._h = h; el.innerHTML = h; }
  },
  clean(){ return !$('#acTagText .btn.save.dirty') || $('#acRoles').value === this.text || (toast('You have unsaved changes under Edit as text. Save them first.', true), false); },
  clear(){ this.was = ''; $('#acTagForm').reset(); $('#acTagAdd').textContent = 'Add'; $('#acTagNo').hidden = true; $('#acTagE').textContent = ''; },
  async save(lines){ const r = await api('/api/acreg', {roles:lines.join('\n')}); this.set(r.roles); },
  rest(...keys){ return String(this.text || '').split('\n').filter(l => { const t = l.trim(); return t && !keys.includes(t) && !keys.includes((t.split(/[\s,]+/)[0] || '').toUpperCase()); }); }
};
$('#acTagWord').innerHTML = '<option value="">Pick a tag</option>' + Object.entries(ACTAG.WORDS).map(([k, v]) => `<option value="${k}">${v}</option>`).join('');
$('#acTagForm').addEventListener('submit', async ev => {
  ev.preventDefault(); if (!ACTAG.clean()) return; const key = $('#acTagKey').value.trim().toUpperCase(), word = $('#acTagWord').value, was = ACTAG.was, no = t => { $('#acTagE').textContent = t; };
  if (!/^[A-Z0-9-]{2,10}$/.test(key)) { no('Type a tail number, such as N123AB, or a 6-character ICAO address.'); return; } if (!word) { no('Pick a tag.'); return; }
  try { await ACTAG.save(ACTAG.rest(key, was).concat(key + ' ' + word + ($('#acTagPriv').checked ? ' private' : ''))); ACTAG.clear(); toast((was ? 'Changed ' : 'Tagged ') + key + '. The map follows within a few seconds.'); $('#acTagKey').focus(); } catch(e){ no(e.message); }
});
$('#acTagNo').onclick = () => ACTAG.clear();
$('#acTagList').addEventListener('click', async ev => {
  const b = ev.target.closest('[data-actag],[data-acrem],[data-accopy]'); if (!b || !ACTAG.clean()) return; const d = b.dataset, r = ACTAG.shown[+(d.actag || d.acrem || d.accopy)]; if (!r) return;
  if (d.accopy) { TAGS.copy([{kind:'ac', key:r.key}]); return; }
  if (d.acrem) { if (!r.mine) { TAGS.edit('ac', r.key, true); return; } const old = ACTAG.text; try { await ACTAG.save(ACTAG.rest(r.bad ? r.raw : r.key)); if (ACTAG.was === r.key) ACTAG.clear(); toastUndo('Removed ' + r.key + ' from yours.', async () => { try { await ACTAG.save([old]); toast('It\'s back.'); } catch(e){ toast(e.message, true); } }); } catch(e){ toast(e.message, true); } return; }
  ACTAG.clear(); ACTAG.was = r.bad ? r.raw : r.key; $('#acTagKey').value = r.bad ? r.raw.split(/[\s,]+/)[0] : r.key; $('#acTagWord').value = ACTAG.WORDS[r.word] ? r.word : ''; $('#acTagPriv').checked = !!r.priv; $('#acTagAdd').textContent = 'Save'; $('#acTagNo').hidden = false; $('#acTagKey').focus(); $('#acTagForm').scrollIntoView({block:'nearest'});
});
$('#shRolesSave').onclick = async () => { try { const r = await api('/api/ais', {shRoles:$('#shRoles').value}); $('#shRoles').blur(); SHTAG.took(r); toast('Ship tags saved.'); } catch(e){ toast(e.message, true); } };
$('#acTypeLookup').onchange = async () => { try { await api('/api/acreg', {typeLookup:$('#acTypeLookup').checked}); toast($('#acTypeLookup').checked ? 'Aircraft types will be looked up online.' : 'Aircraft types won\'t be looked up online.'); } catch(e){ toast(e.message, true); } };
$('#acRolesSave').onclick = async () => { try { const r = await api('/api/acreg', {roles:$('#acRoles').value}); $('#acRoles').blur(); ACTAG.set(r.roles); toast('Saved. Aircraft update within a few seconds.'); } catch(e){ toast(e.message, true); } };


/* ---- hide or show the map controls */
function setCtlHidden(h){ MAP.ctlHidden = h; saveMapPrefs(); MAP.applyView(); const b = $('#mapCtlToggle'); if (h && b && $('#layers') && $('#layers').contains(document.activeElement)) b.focus(); else if (!h) { const t = $('.lytabs [aria-selected="true"]'); if (t) t.focus(); } }
$('#mapHideCtl').hidden = true;
$('#mapListBtn').onclick = () => { MLIST.init(); MLIST.show(MLIST.el.hidden); };
$('#mapWxBtn').onclick = () => { WXLIST.init(); if (WXLIST.el) WXLIST.show(WXLIST.el.hidden); };

/* ---- drones (Remote ID). Everything about one is the sender's own word, so all of it is escaped. */
const DRONE_COL = '#B07CF7';
function droneLabel(id){ id = String(id).replace(/^mac:/, ''); return 'Drone ' + id.slice(-6); }
// The four-rotor shape aircraft use for drones, in its own color; it isn't turned, since a drone can fly any way it faces.
function droneSvg(z, e){
  const c = e.status === 'emergency' ? '#FF2D2D' : DRONE_COL, sh = AC_SHAPES.drone;
  return `<svg class="acico" viewBox="0 0 24 24" style="width:${z}px;height:${z}px;overflow:visible">${sh.rotors.map(r => `<circle cx="${r[0]}" cy="${r[1]}" r="${r[2]}" fill="${c}" fill-opacity=".35" stroke="${c}" stroke-width="1.2"/>`).join('')}<path d="${sh.d}" fill="${c}" stroke="#10161B" stroke-width="1"/></svg>`;
}
const DRONES = {
  cfg:null, pilots:{}, loadBusy:false,
  IDS:{serial:'Serial number', registration:'Registration', utm:'Flight ID (UTM)', session:'Session ID'},
  STATUS:{ground:'On the ground', airborne:'Flying', emergency:'Emergency', failure:'Remote ID failure'},
  PILOT:{live:'Pilot', takeoff:'Takeoff point', fixed:'Pilot (fixed position)'},
  sources(){ const c = this.cfg || {}; return [c.com ? 'Receiver on ' + c.com : '', c.url ? 'List from ' + this.listHost() : ''].filter(Boolean).join(' + '); },
  listHost(){ return ((this.cfg || {}).url || '').replace(/^https?:\/\//, '').split('/')[0]; },
  live(from){ return Object.values(MAP.ents).filter(e => e.drone && !e.lost && (e.from || []).includes(from)).length; },
  heard(from){ const n = this.live(from); return n ? n + (n === 1 ? ' drone' : ' drones') + ' heard now' : 'No drones heard now'; },
  // the choice at the top of the section: which boxes show
  src(){ return ($$('[name=drSrc]').find(r => r.checked) || {}).value || 'off'; },
  pick(v){ $$('[name=drSrc]').forEach(r => r.checked = r.value === v); this.vis(); },
  vis(){ const v = this.src(); $('#drBox').hidden = v === 'off'; $('#drUsbBox').hidden = $('#drPorts').hidden = v === 'list'; $('#drListBox').hidden = v === 'usb'; },
  // from Add a connection: the new kind, next to the one already in use
  add(kind){ const now = (this.cfg && this.cfg.source) || 'off'; if (kind === 'usb') this.ports(); if (now === kind || now === 'both') return; this.pick(now === 'off' ? kind : 'both'); CFM.dirty.add('dronePanel'); },
  // 3.55.0: put the receiver's program on an ESP32-S3 board
  loading(s){
    const busy = this.loadBusy = s.state === 'busy', t = $('#drLoadText');
    $('#drLoadBox').hidden = false; $('#drLoad').disabled = busy;
    const bar = $('#drLoadBar'); bar.hidden = !busy; bar.setAttribute('aria-valuenow', s.pct); bar.firstElementChild.style.width = s.pct + '%';
    t.className = 'state' + (s.state === 'done' ? ' ok' : s.state === 'error' ? ' bad' : ''); t.textContent = s.text + (busy ? ' Keep the board plugged in.' : '');
    ['#drSave', '#drPorts', '#drCom'].forEach(id => $(id).disabled = busy); $$('[name=drSrc]').forEach(r => r.disabled = busy);
    if (s.state === 'done') { CFM.dirty.delete('dronePanel'); this.form(); this.ports(true); $('#mapDrones').checked = true; saveMapPrefs(); }
  },
  async loadBoard(){
    const say = m => this.loading({state:'error', text:m, pct:0});
    $('#drLoad').disabled = true;
    try {
      const r = await api('/api/drones', {action:'boards'});
      if (!r.have) { say("This copy of CommsUnit doesn't have the receiver's program in it. Use one from the GitHub releases page."); return; }
      if (!r.boards.length) { say('No ESP32-S3 board found. Plug one in by the port marked USB, not UART or COM. If it still isn\'t found, hold its BOOT button, press and release RESET, let go of BOOT, and try again.'); return; }
      let port = r.boards[0];
      if (r.boards.length > 1) {
        await this.ports(true); port = $('#drCom').value;
        if (!r.boards.includes(port)) { say('Boards found on ' + r.boards.join(' and ') + '. Choose one in the list above, or unplug the other, then press Load again.'); return; }
      }
      if (!await ASK.yes('Load the drone receiver program onto the board on ' + port + '?\n\nIt replaces whatever is on that board. A Meshtastic radio or an APRS tracker can look the same to CommsUnit, so make sure it\'s the right one.')) return;
      this.loading(await api('/api/drones', {action:'load', port}));
    } catch(e){ say(e.message); }
    finally { $('#drLoad').disabled = this.loadBusy; }
  },
  async save(){
    this.status(await api('/api/drones', {source:this.src(), com:$('#drCom').value, url:$('#drUrl').value.trim()})); CFM.dirty.delete('dronePanel'); this.form();
    if (this.cfg.on) { $('#mapDrones').checked = true; saveMapPrefs(); } MAP.redrawAll();
  },
  drop(key){ this.unpilot(key); MAP.unmark(key); const l = MAP.lines[key]; if (l) { l.remove(); delete MAP.lines[key]; } delete MAP.ents[key]; if (MAP.follow === key) MAP.setFollow(key); },
  clear(){ Object.values(MAP.ents).filter(e => e.drone).forEach(e => this.drop(e.key)); },
  onEvent(ev){
    if (typeof DEMO !== 'undefined' && DEMO.playing && !ev.replay) return;   // presentation mode: no live drones
    clearTimeout(this.ct); this.ct = setTimeout(() => { const n = this.live('USB receiver') + '|' + this.live('Network list'); if (n !== this.count) { this.count = n; try { CONN.render(); } catch(e){ QUIET(e); } } }, 300);   // the cards say how many
    (ev.gone || []).forEach(id => this.drop('dr:' + id));
    (ev.drones || []).forEach(d => {
      const key = 'dr:' + d.id; let e = MAP.ents[key];
      if (!e) e = MAP.ents[key] = {key, drone:true, id:d.id, track:[]};
      Object.assign(e, {at:Date.now(), label:droneLabel(d.id), idt:d.idt, type:d.ua, lat:d.lat, lon:d.lon, alt:d.alt, hgt:d.hgt, hgtRef:d.hgtRef, speed:d.spd, course:d.trk, vr:d.vr, status:d.status, op:d.op, note:d.desc, rssi:d.rssi, from:d.from || [], lost:!!d.lost, pilot:d.pilot, last:LH.of(ev, d)});
      const t = e.track, p = t[t.length-1];
      if (!p || distKm(p[0], p[1], d.lat, d.lon) > 0.005) { t.push([d.lat, d.lon, e.last]); if (t.length > 500) t.shift(); }
      MAP.draw(e);
      if (MAP.follow === key) MAP.trackInfo();
      const m = MAP.marks[key]; if (m && m.isPopupOpen()) m.setPopupContent(MAP.popup(e));
    });
  },
  unpilot(key){ const x = this.pilots[key]; if (x) { x.m.remove(); x.l.remove(); delete this.pilots[key]; } },
  // The pilot or takeoff point, with a dashed line to the drone.
  pilot(e){
    const p = e.pilot; if (!p || !$('#mapPilots').checked || !MAP.visible(e)) { this.unpilot(e.key); return; }
    const z = Math.round(MAP.sz() * .85), at = [p.lat, p.lon], name = this.PILOT[p.kind] || this.PILOT.takeoff;
    const pic = p.kind === 'takeoff' ? `<circle cx="12" cy="12" r="8.5" fill="#fff" stroke="${DRONE_COL}" stroke-width="2.5"/><path d="M8.7 7.5v9M15.3 7.5v9M8.7 12h6.6" stroke="#10161B" stroke-width="2" fill="none"/>`
      : `<circle cx="12" cy="6.8" r="4" fill="${DRONE_COL}" stroke="#fff" stroke-width="1.4"/><path d="M4.5 21.5c0-5.4 3-8.8 7.5-8.8s7.5 3.4 7.5 8.8z" fill="${DRONE_COL}" stroke="#fff" stroke-width="1.4"/>`;
    const ic = L.divIcon({className:'aprs drone' + (e.lost ? ' lost' : ''), html:`<svg viewBox="0 0 24 24" style="width:${z}px;height:${z}px">${pic}</svg>` + MAP.lab('<span class="nm">' + name + ', ' + esc(e.label) + '</span>', z), iconSize:[z,z], iconAnchor:[z/2,z/2]});
    let x = this.pilots[e.key]; const sig = name + z + e.lost;
    if (!x) { x = this.pilots[e.key] = {m:L.marker(at, {icon:ic}).addTo(MAP.map), l:L.polyline([at, [e.lat, e.lon]], {color:DRONE_COL, weight:2, dashArray:'5 6', interactive:false}).addTo(MAP.map)};
      const k = e.key; x.m.on('click', () => { const m = MAP.marks[k]; if (m) m.openPopup(); }); }
    else { x.m.setLatLng(at); x.l.setLatLngs([at, [e.lat, e.lon]]); if (x.sig !== sig) x.m.setIcon(ic); }
    x.sig = sig; x.l.setStyle({opacity:e.lost ? .4 : .9});
  },
  popup(e, row, card, common, dist){
    const u = t => ` <span class="pp-u">${t}</span>`, p = e.pilot, len = km => km < 1 ? (UNITS === 'km' ? Math.round(km*1000) + ' m' : Math.round(km*3280.84).toLocaleString() + ' ft') : fmtDist(km);
    const rows = row('Status', e.lost ? '<b>Signal lost</b>' + u('last position shown') : this.STATUS[e.status] || '')
      + row('Height', e.hgt != null ? fmtAlt(e.hgt) + u(e.hgtRef === 'ground' ? 'above the ground' : 'above takeoff') : '')
      + row('Altitude', e.alt != null ? fmtAlt(e.alt) + u('GPS') + (e.vr != null && Math.abs(e.vr) >= 100 ? u((e.vr > 0 ? '· climbing ' : '· descending ') + Math.abs(e.vr).toLocaleString() + ' ft/min') : '') : '')
      + row('Speed', e.speed != null ? (UNITS === 'km' ? Math.round(e.speed*1.852) + ' km/h' : Math.round(e.speed*1.151) + ' mph') : '') + row('Heading', e.course != null && e.speed > 1 ? e.course + '° ' + compass(e.course) : '') + row('Distance', dist)
      + (p ? row(this.PILOT[p.kind] || this.PILOT.takeoff, `${p.lat.toFixed(5)}, ${p.lon.toFixed(5)}` + u(len(distKm(e.lat, e.lon, p.lat, p.lon)) + ' ' + compass(bearing(e.lat, e.lon, p.lat, p.lon)) + ' of the drone') + (p.kind === 'takeoff' ? u('the pilot may be elsewhere') : '')) : '')
      + row(this.IDS[e.idt] || 'Radio address', esc(e.id.replace(/^mac:/, ''))) + row('Operator ID', e.op ? esc(e.op) : '') + row('Says', e.note ? esc(e.note) : '')
      + row('Heard by', e.from.length ? esc(e.from.join(' and ')) + (e.rssi != null ? u(e.rssi + ' dBm') : '') : '');
    return card(droneSvg(28, e), esc(e.label), esc(e.type || 'Drone'), e.status === 'emergency' ? ['Emergency', 'emg'] : null, rows, LH.html(e, 'Sent by the drone, not verified.'), common);
  },
  async load(){ try { const r = await api('/api/drones'); this.status(r); this.form(); if (r.load && r.load.state === 'busy') this.loading(r.load); this.onEvent({drones:r.drones}); } catch(e){ QUIET(e); } },
  form(){ if (document.activeElement !== $('#drUrl')) $('#drUrl').value = this.cfg.savedUrl || ''; this.fill(this.cfg.savedCom || ''); this.pick(this.cfg.source || 'off'); },
  fill(cur){
    const sel = $('#drCom'), P = (typeof DEV !== 'undefined' && DEV.ports) || [];
    sel.innerHTML = '<option value="">None</option>' + P.map(p => `<option value="${esc(p.port)}">${esc(p.port + (p.desc && p.desc !== p.port ? ': ' + p.desc.replace(/\s*\((COM\d+)\)\s*$/, '') : ''))}</option>`).join('') + (cur && !P.some(p => p.port === cur) ? `<option value="${esc(cur)}">${esc(cur)}</option>` : '');
    sel.value = cur;
  },
  async ports(again){ if (again || !devLoaded) await loadDevices(); this.fill($('#drCom').value || (this.cfg && this.cfg.savedCom) || ''); },
  status(ev){
    if (this.cfg && ev.at < this.cfg.at) return;   // the answer to a save can arrive after a newer status
    this.cfg = Object.assign(this.cfg || {}, {at:ev.at, on:ev.on, source:ev.source, savedCom:ev.savedCom, savedUrl:ev.savedUrl, com:ev.com, url:ev.url, usbState:ev.usbState, usbDetail:ev.usbDetail, netState:ev.netState, netDetail:ev.netDetail});
    const put = (id, st, ok, bad) => { const el = $(id); el.className = 'state' + (st === 'connected' ? ' ok' : st === 'error' ? ' bad' : ''); el.textContent = st === 'connected' ? ok : st === 'error' ? bad + ' Trying again.' : st === 'connecting' ? 'Connecting…' : ''; };
    const dot = t => /[.?]$/.test(t || '') ? t : (t || '') + '.';
    put('#drUsbState', ev.usbState, 'Listening on ' + ev.com + '.', dot(ev.usbDetail)); put('#drNetState', ev.netState, 'Reading the list: ' + ev.netDetail + '.', 'Can\'t read the list: ' + dot(ev.netDetail));
    if (!CFM.dirty.has('dronePanel')) this.form();   // keep up with changes made in another window, but not over what's being typed
    try { CFM.roll(); CONN.render(); } catch(e){ QUIET(e); }
  }
};
['#mapDrones','#mapPilots'].forEach(id => $(id).addEventListener('change', () => {
  if (id === '#mapDrones' && $(id).checked && DRONES.cfg && !DRONES.cfg.on) toast('Drones aren\'t set up yet. Choose where they come from on the Configuration page.');
  saveMapPrefs(); MAP.redrawAll(); }));
$('#drPorts').onclick = () => DRONES.ports(true);
$('#drCom').addEventListener('focus', () => { if (!devLoaded) DRONES.ports(); });
// 3.52.0: a Pi SkyHarbor Feeder has its drone list on port 8095; look at the address typed and the receivers already in use
$('#drFind').onclick = async () => {
  const n = $('#drFindNote'), b = $('#drFind'); b.disabled = true; n.textContent = 'Looking…';
  try {
    const r = await api('/api/drones', {action:'find', url:$('#drUrl').value.trim()});
    if (!r.url) n.textContent = 'No Sky Harbor answered at ' + r.tried + '. Type the Pi\'s address in the box and try again.';
    else if (!r.on) n.textContent = 'Found Sky Harbor at ' + r.host + ', but drone tracking isn\'t set up on it.';
    else { $('#drUrl').value = r.url; CFM.dirty.add('dronePanel'); n.textContent = 'Found it at ' + r.host + '. Press Save to use it.' + (r.old ? ' Update that Sky Harbor to 2.4.1 or newer, so old positions don\'t look new.' : ''); }
  } catch(e){ n.textContent = e.message; }
  b.disabled = false;
};
// Off applies right away, like Aircraft and Ships; so does a choice that's already filled in.
$$('[name=drSrc]').forEach(r => r.onchange = async () => {
  const v = r.value; DRONES.vis(); if (v === 'usb' || v === 'both') await DRONES.ports();
  if (DRONES.src() !== v || (v !== 'off' && v !== 'usb' && !$('#drUrl').value.trim()) || (v !== 'off' && v !== 'list' && !$('#drCom').value)) return;
  try { await DRONES.save(); } catch(e){ toast(e.message, true); }
});
$('#drLoad').onclick = () => DRONES.loadBoard();
$('#drSave').onclick = async () => { try { await DRONES.save(); toast('Saved.'); } catch(e){ toast(e.message, true); } };

/* ---- ships (AIS) */
const WSF = ['CATHLAMET','CHELAN','CHETZEMOKA','CHIMACUM','ISSAQUAH','KALEETAN','KENNEWICK','KITSAP','KITTITAS','PUYALLUP','SALISH','SAMISH','SEALTH','SPOKANE','SUQUAMISH','TACOMA','TILLIKUM','TOKITAE','WALLA WALLA','WENATCHEE','YAKIMA'];
const NAVSTAT = {0:'under way', 1:'at anchor', 2:'not under command', 3:'restricted in movement', 4:'constrained by draught', 5:'moored', 6:'aground', 7:'fishing', 8:'under way, sailing', 14:'emergency beacon (AIS-SART)'};
// 3.59.0: your own type for a ship (e.mk), from its Name and type window: the map's icon for it, and what it's called.
const SHIP_MINE = {tug:'Tug', fish:'Fishing', cargo:'Cargo', tanker:'Tanker', pass:'Passenger', wsfA:'Ferry', sail:'Sailing', pleasure:'Pleasure craft', hsc:'High-speed craft', pilot:'Pilot', wig:'Wing in ground craft', dredge:'Dredger', sar:'Search and rescue', law:'Law enforcement', fire:'Fireboat', mil:'Military', cg:'Coast Guard cutter', cgIce:'Coast Guard icebreaker', cgBuoy:'Coast Guard buoy tender', hosp:'Hospital ship', other:'Other'};
function shipTypeName(e){
  const t = e.type;
  if (e.mk && SHIP_MINE[e.mk] && !(e.mk === 'wsfA' && (isWsf(e) || isKt(e)))) return SHIP_MINE[e.mk];
  if (isWsf(e)) return 'Washington State Ferry';
  if (isKt(e)) return 'Kitsap Transit fast ferry';
  if (t==null || t<0) return 'Vessel';
  if (t===30) return 'Fishing'; if (t===31||t===32) return 'Towing'; if (t===33) return 'Dredging'; if (t===34) return 'Diving'; if (t===35) return 'Military'; if (t===36) return 'Sailing'; if (t===37) return 'Pleasure craft';
  if (t>=40&&t<50) return 'High speed craft'; if (t===50) return 'Pilot'; if (t===51) return 'Search and rescue'; if (t===52) return 'Tug'; if (t===53) return 'Port tender'; if (t===54) return 'Anti-pollution'; if (t===55) return 'Law enforcement'; if (t===58) return 'Medical transport';
  if (t>=60&&t<70) return 'Passenger'; if (t>=70&&t<80) return 'Cargo'; if (t>=80&&t<90) return 'Tanker'; if (t>=20&&t<30) return 'Wing in ground'; return 'Other';
}
// "WSF KALEETAN", "M/V KALEETAN" or just "KALEETAN" (passenger type, or type not known yet).
// The fleet by MMSI (WSDOT VesselWatch, December 2026).
const WSF_MMSI = new Set(['366709770','366772750','367649320','366710820','367480010','368027230','367608860','366772780','366709780','366772760','366749710','366772990','367712660','366772960','366773070','366773040','367463060','366772980','366759130','366773090','367479990']);
// Kitsap Transit fast ferries (3.24: their colors in labels, the List window and info windows, not only the icon)
function isKt(e){ if (e.mk && e.mk !== 'wsfA') return false; const kn = (e.name||'').toUpperCase().trim().replace(/^((M\/?V)\b[ .\/-]*)+/,'').trim(); return !!(KT_MMSI[String(e.mmsi||'')] || KT_FERRY[kn]); }
function isWsf(e){
  if (e.mk && e.mk !== 'wsfA') return false;   // you say it's something else
  if (WSF_MMSI.has(String(e.mmsi||'')) || SHTAGS.of(e) === 'wsf') return true;
  if (e.type!=null && e.type>0 && (e.type<60 || e.type>=70)) return false;
  let n = (e.name||'').toUpperCase().trim().replace(/\s+/g,' '); const tagged = /^WSF\b/.test(n);
  n = n.replace(/^((WSF|M\/?V)\b[ .\/-]*)+/,'').trim();
  return WSF.includes(n) || (tagged && n.length > 0);
}
// Your own ship tags (by MMSI or name), from Configuration or the Highlight button.
const SHTAGS = {map:new Map(), shared:new Map(), set(text){ this.map = new Map(); String(text||'').split('\n').forEach(l => { l = l.trim().replace(/[\s,]+private\s*$/i, ''); if (!l || l[0]==='#') return; const i = l.search(/[\s,][^\s,]*$/); if (i < 1) return;
  const k = l.slice(0, i).trim().replace(/,$/,'').toUpperCase(), r = ({highlight:'hl',hi:'hl',hl:'hl',coastguard:'cg',uscg:'cg',coast:'cg',cg:'cg',cutter:'cg',icebreaker:'cgIce',tender:'cgBuoy',buoytender:'cgBuoy',police:'law',law:'law',fire:'fire',fireboat:'fire',sar:'sar',rescue:'sar',medical:'med',med:'med',hospital:'med',ferry:'wsf',wsf:'wsf'})[l.slice(i+1).trim().toLowerCase()]; if (r) this.map.set(k, r); }); },
  of(e){ const nm = e.name ? String(e.name).toUpperCase().trim() : ''; return this.map.get(String(e.mmsi||'')) || (nm ? this.map.get(nm) : null) || this.shared.get(String(e.mmsi||'')) || (nm ? this.shared.get(nm) : null) || null; } };
function shipColor(e){
  const tag = SHTAGS.of(e);
  if (HL.has(e.key)) { const c = tag === 'hl' || !tag ? shipColorBase(e) : shipColor(Object.assign({}, e, {key:''})); return Object.assign({}, c, {role:'hl'}); }
  if (tag === 'hl') return Object.assign(shipColorBase(e), {role:'hl'});   // highlight keeps its normal color, rings go yellow
  if (tag === 'cg' || tag === 'cgIce' || tag === 'cgBuoy') return {role:'cg', fill:'#F97316', stroke:'#FFFFFF'};
  if (tag === 'law') return {role:'law', fill:'#E5484D', stroke:'#10161B'};
  if (tag === 'fire') return {role:'fire', fill:'#E5484D', stroke:'#10161B'};
  if (tag === 'sar') return {role:'sar', fill:'#F97316', stroke:'#10161B'};
  if (tag === 'med') return {role:'med', fill:'#F2F4F6', stroke:'#10161B'};
  return shipColorBase(e);
}
// Hospital ships (3.23): AIS type 58 (medical transport), or the Navy's USNS Mercy and Comfort by name or MMSI.
function isHospShip(e){ if (e.mk) return e.mk === 'hosp'; return e.type === 58 || /^(USNS )?(MERCY|COMFORT)\b/.test((e.name||'').toUpperCase()) && (e.type === 35 || e.type === 58 || /^USNS/.test((e.name||'').toUpperCase())) || String(e.mmsi||'') === '367816000'; }
function shipColorBase(e){
  const t = e.type, n = (e.name||'').toUpperCase(), dark = '#10161B';
  if (e.mk === 'fire') return {role:'fire', fill:'#E5484D', stroke:dark};   // AIS has no fireboat type: only yours
  if (isHospShip(e)) return {role:'med', fill:'#F2F4F6', stroke:dark};
  if (isCg(e)) return {role:'cg', fill:'#F97316', stroke:'#FFFFFF'};
  if (t===55) return {role:'law', fill:'#E5484D', stroke:dark};
  if (t===51) return {role:'sar', fill:'#F97316', stroke:dark};
  if (t===58) return {role:'med', fill:'#3B82F6', stroke:dark};
  if (t===35) return {role:'', fill:'#8A9399', stroke:dark};
  if (isWsf(e)) return {role:'', fill:'#00843D', stroke:'#FFFFFF'};
  if (isKt(e)) return {role:'', fill:'#1F6FB5', stroke:'#FFFFFF'};   // Kitsap Fast Ferries livery: blue, with orange
  const c = t>=60&&t<70 ? '#7C3AED' : t>=70&&t<80 ? '#8D6E63' : t>=80&&t<90 ? '#B91C1C' : t===30 ? '#0EA5E9' : (t===31||t===32||t===52) ? '#F59E0B' : (t===36||t===37) ? '#EC4899' : t>=40&&t<50 ? '#14B8A6' : t===50 ? '#FACC15' : '#CBD5E1';
  return {role:'', fill:c, stroke:dark};
}
// Vessel icons drawn from above, picked by AIS type (or your tag), plus WSF ferries by class (1.37).
const KT_ICONS = {"ktRP":{"n":"Kitsap fast ferry","b":"<path d=\"M9 1.6C10.3 2.6 10.5 6 10.5 8V22.2H7.5V8C7.5 6 7.7 2.6 9 1.6z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M7.9 8Q8.4 12 7.9 15Q7.6000000000000005 18.5 7.9 22\" fill=\"none\" stroke=\"#4FA3E0\" stroke-width=\"1\"/><path d=\"M8.5 11Q8.8 15 8.5 21.6\" fill=\"none\" stroke=\"#1F6FB5\" stroke-width=\".5\"/><path d=\"M15 1.6C16.3 2.6 16.5 6 16.5 8V22.2H13.5V8C13.5 6 13.7 2.6 15 1.6z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M16.1 8Q15.600000000000001 12 16.1 15Q16.400000000000002 18.5 16.1 22\" fill=\"none\" stroke=\"#4FA3E0\" stroke-width=\"1\"/><path d=\"M15.500000000000002 11Q15.200000000000001 15 15.500000000000002 21.6\" fill=\"none\" stroke=\"#1F6FB5\" stroke-width=\".5\"/><rect x=\"9.4\" y=\"5.8\" width=\"5.2\" height=\"15.8\" rx=\"0.8\" fill=\"#E4ECF0\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.9\" y=\"7.6\" width=\"4.2\" height=\"8.0\" rx=\"1.2\" fill=\"#FFFFFF\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.2\" y=\"10.399999999999999\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"10.2\" y=\"11.999999999999998\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"10.2\" y=\"13.599999999999998\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"10.2\" y=\"15.2\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.25\" y=\"10.399999999999999\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.25\" y=\"11.999999999999998\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.25\" y=\"13.599999999999998\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.25\" y=\"15.2\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"10.3\" y=\"8.0\" width=\"3.4\" height=\"2.6\" rx=\"0.9\" fill=\"#F47A20\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.7\" y=\"8.299999999999999\" width=\"2.6\" height=\"0.7\" rx=\"0.3\" fill=\"#22303A\"/>","fy":1.6,"ry":22.2,"hw":4.6,"sail":false},"ktEC":{"n":"Kitsap fast ferry","b":"<path d=\"M8.6 1.6C9.9 2.6 10.1 6 10.1 8V22.2H7.1V8C7.1 6 7.3 2.6 8.6 1.6z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M7.5 8Q8.0 12 7.5 15Q7.2 18.5 7.5 22\" fill=\"none\" stroke=\"#1C7FA6\" stroke-width=\"1\"/><path d=\"M8.1 11Q8.4 15 8.1 21.6\" fill=\"none\" stroke=\"#1F6FB5\" stroke-width=\".5\"/><path d=\"M15.4 1.6C16.7 2.6 16.9 6 16.9 8V22.2H13.9V8C13.9 6 14.1 2.6 15.4 1.6z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M16.5 8Q16.0 12 16.5 15Q16.8 18.5 16.5 22\" fill=\"none\" stroke=\"#1C7FA6\" stroke-width=\"1\"/><path d=\"M15.9 11Q15.6 15 15.9 21.6\" fill=\"none\" stroke=\"#1F6FB5\" stroke-width=\".5\"/><rect x=\"9.0\" y=\"5.8\" width=\"6.0\" height=\"15.8\" rx=\"0.8\" fill=\"#E4ECF0\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.5\" y=\"6.8\" width=\"5.0\" height=\"11.399999999999999\" rx=\"1.2\" fill=\"#FFFFFF\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.799999999999999\" y=\"9.6\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"9.799999999999999\" y=\"11.2\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"9.799999999999999\" y=\"12.8\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"9.799999999999999\" y=\"14.4\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"9.799999999999999\" y=\"16.0\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"9.799999999999999\" y=\"17.6\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.65\" y=\"9.6\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.65\" y=\"11.2\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.65\" y=\"12.8\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.65\" y=\"14.4\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.65\" y=\"16.0\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"13.65\" y=\"17.6\" width=\".55\" height=\"1.1\" fill=\"#22303A\"/><rect x=\"10.3\" y=\"7.2\" width=\"3.4\" height=\"2.6\" rx=\"0.9\" fill=\"#F47A20\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.7\" y=\"7.5\" width=\"2.6\" height=\"0.7\" rx=\"0.3\" fill=\"#22303A\"/>","fy":1.6,"ry":22.2,"hw":5,"sail":false}};
// Kitsap Transit fast ferries by name (and MMSI where known).
const KT_FERRY = {'RICH PASSAGE 1':'ktRP','RICH PASSAGE I':'ktRP','RELIANCE':'ktRP','LADY SWIFT':'ktRP','FINEST':'ktRP','ENETAI':'ktEC','COMMANDER':'ktEC','SOLANO':'ktEC'},
  KT_MMSI = {'368612000':'ktRP','368067090':'ktRP','368067110':'ktRP','366990580':'ktRP','368151810':'ktEC','368206360':'ktEC','368206330':'ktEC'};
const SHIP_ICONS = {"cargo":{"n":"Container / cargo","b":"<path d=\"M12 0.6C14.52 2.85 15.6 5.6 15.6 7.1V22.4Q15.6 23.4 14.6 23.4H9.4Q8.4 23.4 8.4 22.4V7.1C8.4 5.6 9.48 2.85 12 0.6z\" fill=\"#2F3B45\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"9.6\" y=\"6.6\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#C0392B\"/><rect x=\"11.25\" y=\"6.6\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#2E86C1\"/><rect x=\"12.899999999999999\" y=\"6.6\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#F0B03C\"/><rect x=\"9.6\" y=\"8.5\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#27AE60\"/><rect x=\"11.25\" y=\"8.5\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#8E44AD\"/><rect x=\"12.899999999999999\" y=\"8.5\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#E67E22\"/><rect x=\"9.6\" y=\"10.399999999999999\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#C0392B\"/><rect x=\"11.25\" y=\"10.399999999999999\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#2E86C1\"/><rect x=\"12.899999999999999\" y=\"10.399999999999999\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#F0B03C\"/><rect x=\"9.6\" y=\"12.299999999999999\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#27AE60\"/><rect x=\"11.25\" y=\"12.299999999999999\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#8E44AD\"/><rect x=\"12.899999999999999\" y=\"12.299999999999999\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#E67E22\"/><rect x=\"9.6\" y=\"14.2\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#C0392B\"/><rect x=\"11.25\" y=\"14.2\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#2E86C1\"/><rect x=\"12.899999999999999\" y=\"14.2\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#F0B03C\"/><rect x=\"9.6\" y=\"16.1\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#27AE60\"/><rect x=\"11.25\" y=\"16.1\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#8E44AD\"/><rect x=\"12.899999999999999\" y=\"16.1\" width=\"1.4\" height=\"1.6\" rx=\"0.15\" fill=\"#E67E22\"/><rect x=\"9\" y=\"18.6\" width=\"6\" height=\"3\" rx=\"0.5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.6\" y=\"19.2\" width=\"4.8\" height=\"0.7\" rx=\"0.2\" fill=\"#22303A\"/>","fy":0.6,"ry":23.4,"hw":3.6,"sail":false},"tanker":{"n":"Tanker","b":"<path d=\"M12 0.6C14.52 2.85 15.6 5.6 15.6 7.1V22.4Q15.6 23.4 14.6 23.4H9.4Q8.4 23.4 8.4 22.4V7.1C8.4 5.6 9.48 2.85 12 0.6z\" fill=\"#7B2D26\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"9.4\" y=\"5.6\" width=\"5.2\" height=\"12.4\" rx=\"0.6\" fill=\"#5D6C77\"/><rect x=\"11.7\" y=\"6\" width=\"0.6\" height=\"11.6\" rx=\"0.2\" fill=\"#C9D5DC\"/><circle cx=\"12\" cy=\"11.6\" r=\"1.2\" fill=\"#C9D5DC\"/><rect x=\"9\" y=\"18.6\" width=\"6\" height=\"3\" rx=\"0.5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.6\" y=\"19.2\" width=\"4.8\" height=\"0.7\" rx=\"0.2\" fill=\"#22303A\"/>","fy":0.6,"ry":23.4,"hw":3.6,"sail":false},"pass":{"n":"Passenger / cruise","b":"<path d=\"M12 .8C15 .8 16.2 4.6 16.2 7.6V21.4Q16.2 23.2 14.4 23.2H9.6Q7.8 23.2 7.8 21.4V7.6C7.8 4.6 9 .8 12 .8z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"10\" y=\"4.2\" width=\"4\" height=\"2\" rx=\"0.5\" fill=\"#22303A\"/><rect x=\"10.4\" y=\"12\" width=\"3.2\" height=\"4.2\" rx=\"1\" fill=\"#3BA3D9\"/><rect x=\"8.3\" y=\"7.6\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"8.3\" y=\"9.8\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"8.3\" y=\"12.0\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"8.3\" y=\"14.2\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"8.3\" y=\"16.4\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"8.3\" y=\"18.6\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"15\" y=\"7.6\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"15\" y=\"9.8\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"15\" y=\"12.0\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"15\" y=\"14.2\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"15\" y=\"16.4\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"15\" y=\"18.6\" width=\"0.7\" height=\"1.4\" rx=\"0.2\" fill=\"#F08A24\"/><rect x=\"11\" y=\"18.6\" width=\"2\" height=\"2.4\" rx=\"0.6\" fill=\"#C0392B\" stroke=\"#10161B\" stroke-width=\".35\"/>","fy":0.8,"ry":23.2,"hw":4.2,"sail":false},"tug":{"n":"Tug","b":"<path d=\"M12 4.2C15.6 4.2 16.6 7 16.6 10V17.4Q16.6 20 14 20H10Q7.4 20 7.4 17.4V10C7.4 7 8.4 4.2 12 4.2z\" fill=\"#B03A2E\" stroke=\"#10161B\" stroke-width=\"1.4\"/><rect x=\"9.6\" y=\"8.4\" width=\"4.8\" height=\"5\" rx=\"0.6\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.1\" y=\"8.9\" width=\"3.8\" height=\"0.8\" rx=\"0.2\" fill=\"#22303A\"/><circle cx=\"12\" cy=\"15.8\" r=\"1\" fill=\"#22282C\"/>","fy":4.2,"ry":20,"hw":4.6,"sail":false},"fish":{"n":"Fishing","b":"<path d=\"M12 3.4C13.959999999999999 5.02 14.8 7.0 14.8 8.5V19.6Q14.8 20.6 13.8 20.6H10.2Q9.2 20.6 9.2 19.6V8.5C9.2 7.0 10.040000000000001 5.02 12 3.4z\" fill=\"#2E6DA4\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"10\" y=\"6.6\" width=\"4\" height=\"4\" rx=\"0.5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.4\" y=\"7.1\" width=\"3.2\" height=\"0.7\" rx=\"0.2\" fill=\"#22303A\"/><circle cx=\"12\" cy=\"16.6\" r=\"1.7\" fill=\"#F0B03C\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.6\" y=\"13.4\" width=\"4.8\" height=\"0.4\" rx=\"0.3\" fill=\"#C9D5DC\"/>","fy":3.4,"ry":20.6,"hw":2.8,"sail":false},"sail":{"n":"Sailing","b":"<path d=\"M12 2.4C14 4.6 14.8 8 14.8 11.6V19.6Q14.8 21.6 12.8 21.6H11.2Q9.2 21.6 9.2 19.6V11.6C9.2 8 10 4.6 12 2.4z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M12 6Q15.6 11.4 12 18.6\" fill=\"#E4ECF0\" stroke=\"#8FA0AB\" stroke-width=\".4\"/><circle cx=\"12\" cy=\"8.4\" r=\".6\" fill=\"#22282C\"/><rect x=\"11.85\" y=\"8.4\" width=\"0.3\" height=\"9.6\" rx=\"0.1\" fill=\"#22282C\"/>","fy":2.4,"ry":21.6,"hw":2.8,"sail":true},"pleasure":{"n":"Pleasure craft","b":"<path d=\"M12 3.6C14.2 5.4 15 8.6 15 11.6V18.8Q15 20.6 13.2 20.6H10.8Q9 20.6 9 18.8V11.6C9 8.6 9.8 5.4 12 3.6z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M9.8 10.6Q12 9.2 14.2 10.6V11.6H9.8z\" fill=\"#3BA3D9\" opacity=\".8\"/><rect x=\"10\" y=\"13\" width=\"4\" height=\"4.2\" rx=\"0.6\" fill=\"#C9D5DC\"/><rect x=\"11\" y=\"20.4\" width=\"2\" height=\"1.2\" rx=\"0.3\" fill=\"#22282C\"/>","fy":3.6,"ry":20.6,"hw":3,"sail":false},"hsc":{"n":"High-speed craft","b":"<path d=\"M9.2 1.8C10.6 3 10.8 6 10.8 8V21.8H7.6V8C7.6 6 7.8 3 9.2 1.8z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M14.8 1.8C16.2 3 16.4 6 16.4 8V21.8H13.2V8C13.2 6 13.4 3 14.8 1.8z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"8.4\" y=\"7.4\" width=\"7.2\" height=\"11.4\" rx=\"1\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.2\" y=\"8\" width=\"5.6\" height=\"1.4\" rx=\"0.4\" fill=\"#22303A\"/><rect x=\"8.4\" y=\"15.2\" width=\"7.2\" height=\"1\" rx=\"0\" fill=\"#2E86C1\"/>","fy":1.8,"ry":21.8,"hw":4.4,"sail":false},"pilot":{"n":"Pilot","b":"<path d=\"M12 3.4C13.959999999999999 4.93 14.8 6.8 14.8 8.3V19.6Q14.8 20.6 13.8 20.6H10.2Q9.2 20.6 9.2 19.6V8.3C9.2 6.8 10.040000000000001 4.93 12 3.4z\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"10\" y=\"7.6\" width=\"4\" height=\"5\" rx=\"0.6\" fill=\"#F08A24\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.4\" y=\"8.1\" width=\"3.2\" height=\"0.8\" rx=\"0.2\" fill=\"#22303A\"/><rect x=\"9.4\" y=\"15\" width=\"5.2\" height=\"0.6\" rx=\"0.3\" fill=\"#F2F4F6\"/>","fy":3.4,"ry":20.6,"hw":2.8,"sail":false},"sar":{"n":"Search and rescue","b":"<path d=\"M12 3C14.03 4.62 14.9 6.6 14.9 8.1V20Q14.9 21 13.9 21H10.1Q9.1 21 9.1 20V8.1C9.1 6.6 9.97 4.62 12 3z\" fill=\"#F08A24\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M9.4 9.4h5.2v8.6H9.4z\" fill=\"#22282C\"/><rect x=\"10\" y=\"10\" width=\"4\" height=\"3\" rx=\"0.5\" fill=\"#F2F4F6\"/><rect x=\"10.4\" y=\"10.4\" width=\"3.2\" height=\"0.7\" rx=\"0.2\" fill=\"#22303A\"/>","fy":3,"ry":21,"hw":2.9,"sail":false},"law":{"n":"Law enforcement","b":"<path d=\"M12 3C14.03 4.62 14.9 6.6 14.9 8.1V20Q14.9 21 13.9 21H10.1Q9.1 21 9.1 20V8.1C9.1 6.6 9.97 4.62 12 3z\" fill=\"#1F3A5F\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"10\" y=\"8.4\" width=\"4\" height=\"5.4\" rx=\"0.6\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.4\" y=\"8.9\" width=\"3.2\" height=\"0.8\" rx=\"0.2\" fill=\"#22303A\"/><rect x=\"9.3\" y=\"10.7\" width=\"5.4\" height=\"1.8\" rx=\"0.5\" fill=\"#10161B\"/><rect x=\"9.6\" y=\"11\" width=\"2.2\" height=\"1.2\" rx=\"0.3\" fill=\"#E5484D\"/><rect x=\"12.2\" y=\"11\" width=\"2.2\" height=\"1.2\" rx=\"0.3\" fill=\"#3B82F6\"/>","fy":3,"ry":21,"hw":2.9,"sail":false},"cg":{"n":"Coast Guard cutter","b":"<path d=\"M12 1.2C14.24 3.18 15.2 5.6000000000000005 15.2 7.1000000000000005V21.8Q15.2 22.8 14.2 22.8H9.8Q8.8 22.8 8.8 21.8V7.1000000000000005C8.8 5.6000000000000005 9.76 3.18 12 1.2z\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M8.9 8.2L15.1 5.6V7.4L8.9 10z\" fill=\"#E5484D\"/><path d=\"M8.9 10.4L15.1 7.8V8.6L8.9 11.2z\" fill=\"#2E86C1\"/><rect x=\"10\" y=\"11.6\" width=\"4\" height=\"4.6\" rx=\"0.6\" fill=\"#E4ECF0\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.4\" y=\"12.1\" width=\"3.2\" height=\"0.8\" rx=\"0.2\" fill=\"#22303A\"/><circle cx=\"12\" cy=\"19.6\" r=\"1.8\" fill=\"none\" stroke=\"#F0B03C\" stroke-width=\".4\"/>","fy":1.2,"ry":22.8,"hw":3.2,"sail":false},"mil":{"n":"Military","b":"<path d=\"M12 0.8C14.24 3.5 15.2 6.8 15.2 8.3V22.2Q15.2 23.2 14.2 23.2H9.8Q8.8 23.2 8.8 22.2V8.3C8.8 6.8 9.76 3.5 12 0.8z\" fill=\"#7D8A94\" stroke=\"#10161B\" stroke-width=\"0.7\"/><circle cx=\"12\" cy=\"6.4\" r=\"1.1\" fill=\"#5D6C77\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"11.8\" y=\"3.8\" width=\"0.4\" height=\"2.4\" rx=\"0.3\" fill=\"#5D6C77\"/><rect x=\"10.2\" y=\"9.4\" width=\"3.6\" height=\"5.6\" rx=\"0.5\" fill=\"#9AA6AF\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.6\" y=\"17.4\" width=\"4.8\" height=\"4.6\" rx=\"0.3\" fill=\"#6B7780\"/><path d=\"M11 19.7h2M12 18.7v2\" stroke=\"#C9D5DC\" stroke-width=\".35\"/>","fy":0.8,"ry":23.2,"hw":3.2,"sail":false},"dredge":{"n":"Dredger","b":"<path d=\"M12 2C14.379999999999999 3.35 15.4 5 15.4 6.5V21Q15.4 22 14.4 22H9.6Q8.6 22 8.6 21V6.5C8.6 5 9.620000000000001 3.35 12 2z\" fill=\"#B7950B\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"9.6\" y=\"13\" width=\"4.8\" height=\"5\" rx=\"0.5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><path d=\"M12 11L12 3.2\" stroke=\"#22282C\" stroke-width=\".9\"/><circle cx=\"12\" cy=\"11\" r=\"1.4\" fill=\"#22282C\"/><rect x=\"10.6\" y=\"2.2\" width=\"2.8\" height=\"1.4\" rx=\"0.3\" fill=\"#22282C\"/>","fy":2,"ry":22,"hw":3.4,"sail":false},"other":{"n":"Other / unknown","b":"<path d=\"M12 2C14.1 3.8 15 6 15 7.5V21Q15 22 14 22H10Q9 22 9 21V7.5C9 6 9.9 3.8 12 2z\" fill=\"#8FA0AB\" stroke=\"#10161B\" stroke-width=\"0.7\"/><rect x=\"10\" y=\"14\" width=\"4\" height=\"4\" rx=\"0.5\" fill=\"#E4ECF0\" stroke=\"#10161B\" stroke-width=\".35\"/>","fy":2,"ry":22,"hw":3,"sail":false},"wsfA":{"n":"Ferry","b":"<path d=\"M12 .8C14.9.8 16.6 3.6 16.6 6.8V17.2C16.6 20.4 14.9 23.2 12 23.2S7.4 20.4 7.4 17.2V6.8C7.4 3.6 9.1.8 12 .8z\" fill=\"#00843D\" stroke=\"#10161B\" stroke-width=\".7\"/><path d=\"M12 2.6C14.1 2.6 15.3 4.6 15.3 7V17C15.3 19.4 14.1 21.4 12 21.4S8.7 19.4 8.7 17V7C8.7 4.6 9.9 2.6 12 2.6z\" fill=\"#F2F4F6\"/><rect x=\"9.8\" y=\"4.6\" width=\"4.4\" height=\"1.6\" rx=\".5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.2\" y=\"5.05\" width=\"3.6\" height=\".6\" rx=\".2\" fill=\"#22303A\"/><rect x=\"9.8\" y=\"17.8\" width=\"4.4\" height=\"1.6\" rx=\".5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.2\" y=\"18.25\" width=\"3.6\" height=\".6\" rx=\".2\" fill=\"#22303A\"/><rect x=\"11\" y=\"10.5\" width=\"2\" height=\"3\" rx=\".9\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"11\" y=\"11.6\" width=\"2\" height=\".8\" fill=\"#00843D\"/><rect x=\"11.25\" y=\"10.6\" width=\"1.5\" height=\".7\" rx=\".35\" fill=\"#22282C\"/><rect x=\"9.4\" y=\"7.6\" width=\"5.2\" height=\".35\" fill=\"#C9D5DC\"/><rect x=\"9.4\" y=\"9.0\" width=\"5.2\" height=\".35\" fill=\"#C9D5DC\"/><rect x=\"9.4\" y=\"14.6\" width=\"5.2\" height=\".35\" fill=\"#C9D5DC\"/><rect x=\"9.4\" y=\"16.0\" width=\"5.2\" height=\".35\" fill=\"#C9D5DC\"/>","fy":0.8,"ry":23.2,"hw":4.6,"sail":false,"wsf":true},"wsfB":{"n":"Ferry","b":"<path d=\"M12 .8C14.9.8 16.6 3.6 16.6 6.8V17.2C16.6 20.4 14.9 23.2 12 23.2S7.4 20.4 7.4 17.2V6.8C7.4 3.6 9.1.8 12 .8z\" fill=\"#00843D\" stroke=\"#10161B\" stroke-width=\".7\"/><path d=\"M12 2.6C14.1 2.6 15.3 4.6 15.3 7V17C15.3 19.4 14.1 21.4 12 21.4S8.7 19.4 8.7 17V7C8.7 4.6 9.9 2.6 12 2.6z\" fill=\"#F2F4F6\"/><rect x=\"9.8\" y=\"4.6\" width=\"4.4\" height=\"1.6\" rx=\".5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.2\" y=\"5.05\" width=\"3.6\" height=\".6\" rx=\".2\" fill=\"#22303A\"/><rect x=\"9.8\" y=\"17.8\" width=\"4.4\" height=\"1.6\" rx=\".5\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.2\" y=\"18.25\" width=\"3.6\" height=\".6\" rx=\".2\" fill=\"#22303A\"/><rect x=\"9.6\" y=\"10.5\" width=\"2\" height=\"3\" rx=\".9\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"9.6\" y=\"11.6\" width=\"2\" height=\".8\" fill=\"#00843D\"/><rect x=\"9.85\" y=\"10.6\" width=\"1.5\" height=\".7\" rx=\".35\" fill=\"#22282C\"/><rect x=\"12.4\" y=\"10.5\" width=\"2\" height=\"3\" rx=\".9\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"12.4\" y=\"11.6\" width=\"2\" height=\".8\" fill=\"#00843D\"/><rect x=\"12.65\" y=\"10.6\" width=\"1.5\" height=\".7\" rx=\".35\" fill=\"#22282C\"/>","fy":0.8,"ry":23.2,"hw":4.6,"sail":false,"wsf":true}};
// Hospital ship: white hull with red crosses and a green stripe (as Mercy and Comfort are painted), a flashing blue light under way.
SHIP_ICONS.hosp = {n:'Hospital ship', b:'<path d="M12 0.8C14.4 3.2 15.4 5.9 15.4 7.4V22.2Q15.4 23.2 14.4 23.2H9.6Q8.6 23.2 8.6 22.2V7.4C8.6 5.9 9.6 3.2 12 0.8z" fill="#F2F4F6" stroke="#10161B" stroke-width="0.7"/><rect x="8.75" y="11.2" width="0.5" height="9.6" fill="#1E8449"/><rect x="14.75" y="11.2" width="0.5" height="9.6" fill="#1E8449"/><path d="M11.1 5.2h1.8v1.7h1.7v1.8h-1.7v1.7h-1.8V8.7H9.4V6.9h1.7z" fill="#D62828"/><rect x="9.8" y="12" width="4.4" height="4" rx="0.5" fill="#E4ECF0" stroke="#10161B" stroke-width=".35"/><rect x="10.2" y="12.4" width="3.6" height="0.7" rx="0.2" fill="#22303A"/><path d="M11.3 17.6h1.4v1.3H14v1.4h-1.3v1.3h-1.4v-1.3H10v-1.4h1.3z" fill="#D62828"/>', fy:0.8, ry:23.2, hw:3.4, sail:false, hosp:true};
// 3.79.0: a fireboat: red and amber like fire aircraft, with two water jets and a red and white light bar. AIS has no type for
// one, so it's always yours to pick (Name and type, or a ship tag). The light bars (law and fire) flash one side, then the other.
SHIP_ICONS.fire = {n:'Fireboat', fy:3, ry:21.7, hw:3.2, sail:false, bar:{y:11.9, a:'#FF3B3B', b:'#FFFFFF'}, b:'<path d="M11.2 5.4Q9.2 1.3 5.4 1.5M12.8 5.4Q14.8 1.3 18.6 1.5" fill="none" stroke="#10161B" stroke-width="1.7" stroke-linecap="round"/><path d="M11.2 5.4Q9.2 1.3 5.4 1.5M12.8 5.4Q14.8 1.3 18.6 1.5" fill="none" stroke="#8FD6FF" stroke-width="1" stroke-linecap="round"/><path class="hull" d="M12 3C14.2 4.7 15.2 6.7 15.2 8.3V20.6Q15.2 21.7 14.1 21.7H9.9Q8.8 21.7 8.8 20.6V8.3C8.8 6.7 9.8 4.7 12 3z" fill="#E5484D" stroke="#10161B" stroke-width="0.7"/><circle cx="12" cy="6.4" r="1.2" fill="#F2F4F6" stroke="#10161B" stroke-width=".35"/><rect x="10" y="9" width="4" height="5" rx="0.6" fill="#F2F4F6" stroke="#10161B" stroke-width=".35"/><rect x="10.4" y="9.4" width="3.2" height="0.8" rx="0.2" fill="#22303A"/><rect x="9.3" y="11" width="5.4" height="1.8" rx="0.5" fill="#10161B"/><rect x="9.6" y="11.3" width="2.2" height="1.2" rx="0.3" fill="#E5484D"/><rect x="12.2" y="11.3" width="2.2" height="1.2" rx="0.3" fill="#F2F4F6"/><rect x="9.15" y="15.5" width="5.7" height="1.7" fill="#FFD23A" stroke="#10161B" stroke-width=".3"/><circle cx="12" cy="19.4" r="1" fill="#F2F4F6" stroke="#10161B" stroke-width=".35"/>'};
SHIP_ICONS.law.bar = {y:11.6, a:'#FF3B3B', b:'#3D8BFF'};
function shipBar(v){
  if (!v.bar) return '';
  const an = `style="animation-delay:-${Date.now() % 1500}ms"`, y = v.bar.y;   // tied to the clock, so a redrawn icon carries on
  const side = (k, x, col) => `<g class="sbar ${k}" ${an}><circle cx="${x}" cy="${y}" r="3.4" fill="${col}" opacity=".3"/><circle cx="${x}" cy="${y}" r="2.1" fill="${col}" opacity=".6"/><rect x="${x-1.2}" y="${y-.7}" width="2.4" height="1.4" rx=".4" fill="${col}"/><rect x="${x-.6}" y="${y-.35}" width="1.2" height=".7" rx=".3" fill="#fff"/></g>`;
  return side('a', 10.7, v.bar.a) + side('b', 13.3, v.bar.b);
}
// Coast Guard ships by class (3.48.0), in their real colors: icebreakers red, buoy tenders black, cutters white (the 'cg' icon).
SHIP_ICONS.cgIce = {n:'Coast Guard icebreaker', fy:1.2, ry:22.8, hw:3.2, sail:false, b:"<path d=\"M12 1.2C14.24 3.18 15.2 5.6 15.2 7.1V21.8Q15.2 22.8 14.2 22.8H9.8Q8.8 22.8 8.8 21.8V7.1C8.8 5.6 9.76 3.18 12 1.2z\" fill=\"#C8202A\" stroke=\"#10161B\" stroke-width=\"0.7\"/><path d=\"M8.9 8.2L15.1 5.6V7.4L8.9 10z\" fill=\"#F2F4F6\"/><path d=\"M8.9 10.4L15.1 7.8V8.6L8.9 11.2z\" fill=\"#2E86C1\"/><rect x=\"10\" y=\"11.6\" width=\"4\" height=\"4.6\" rx=\"0.6\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.4\" y=\"12.1\" width=\"3.2\" height=\"0.8\" rx=\"0.2\" fill=\"#22303A\"/><circle cx=\"12\" cy=\"19.6\" r=\"1.8\" fill=\"none\" stroke=\"#F2F4F6\" stroke-width=\".4\"/>"};
SHIP_ICONS.cgBuoy = {n:'Coast Guard buoy tender', fy:1.2, ry:22.8, hw:3.2, sail:false, b:"<path d=\"M12 1.2C14.24 3.18 15.2 5.6 15.2 7.1V21.8Q15.2 22.8 14.2 22.8H9.8Q8.8 22.8 8.8 21.8V7.1C8.8 5.6 9.76 3.18 12 1.2z\" fill=\"#23282D\" stroke=\"#C9D5DC\" stroke-width=\"0.7\"/><path d=\"M8.9 8.2L15.1 5.6V7.4L8.9 10z\" fill=\"#E5484D\"/><path d=\"M8.9 10.4L15.1 7.8V8.6L8.9 11.2z\" fill=\"#2E86C1\"/><rect x=\"10\" y=\"11.4\" width=\"4\" height=\"3.8\" rx=\"0.6\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".35\"/><rect x=\"10.4\" y=\"11.9\" width=\"3.2\" height=\"0.8\" rx=\"0.2\" fill=\"#22303A\"/><path d=\"M12 15.8V20.4L13.6 19.6\" fill=\"none\" stroke=\"#F0B03C\" stroke-width=\".6\" stroke-linecap=\"round\"/><circle cx=\"10.6\" cy=\"20.2\" r=\".9\" fill=\"#E5484D\" stroke=\"#10161B\" stroke-width=\".3\"/>"};
// AIS has no Coast Guard type and doesn't say which kind of ship it is, so the known icebreakers and buoy tenders are
// listed by MMSI and by name (the name without CG, CGC or USCGC). Any other Coast Guard ship is drawn as a cutter.
// Ship tags can set it too: "NAME icebreaker", "NAME tender" or "NAME cutter".
const CG_MMSI = {'369493500':'cgIce'};
const CG_CLASS = {STORIS:'cgIce', HEALY:'cgIce', 'POLAR STAR':'cgIce', 'POLAR SEA':'cgIce', MACKINAW:'cgIce',
  JUNIPER:'cgBuoy', WILLOW:'cgBuoy', KUKUI:'cgBuoy', ELM:'cgBuoy', WALNUT:'cgBuoy', SPAR:'cgBuoy', MAPLE:'cgBuoy', ASPEN:'cgBuoy', SYCAMORE:'cgBuoy', CYPRESS:'cgBuoy',
  OAK:'cgBuoy', HICKORY:'cgBuoy', FIR:'cgBuoy', HOLLYHOCK:'cgBuoy', SEQUOIA:'cgBuoy', ALDER:'cgBuoy',
  'IDA LEWIS':'cgBuoy', 'KATHERINE WALKER':'cgBuoy', 'ABBIE BURGESS':'cgBuoy', 'MARCUS HANNA':'cgBuoy', 'JAMES RANKIN':'cgBuoy', 'JOSHUA APPLEBY':'cgBuoy', 'FRANK DREW':'cgBuoy',
  'ANTHONY PETIT':'cgBuoy', 'BARBARA MABRITY':'cgBuoy', 'WILLIAM TATE':'cgBuoy', 'HARRY CLAIBORNE':'cgBuoy', 'MARIA BRAY':'cgBuoy', 'HENRY BLAKE':'cgBuoy', 'GEORGE COBB':'cgBuoy'};
const CG_KIND_NAMES = {cg:'Cutter', cgIce:'Icebreaker', cgBuoy:'Buoy tender'};
function cgName(e){ return (e.name||'').toUpperCase().trim().replace(/\s+/g,' ').replace(/^((USCGC?|CGC?|COAST ?GUARD)\b[ .\/-]*)+/,'').trim(); }
// "USCG...", "COAST GUARD...", "CG 87342", a listed MMSI, or "CG STORIS" / "CGC STORIS" on a military, law enforcement or "other" ship (or one whose type isn't known yet). The HEALY sends "other" (3.95.2). A listed name counts with any type.
function isCg(e){
  if (e.mk) return /^cg/.test(e.mk);
  const n = (e.name||'').toUpperCase().trim();
  if (CG_MMSI[String(e.mmsi||'')] || /^USCG|COAST ?GUARD|^CG ?\d{3,}/.test(n)) return true;
  return /^CGC?\b[ .-]*[A-Z]/.test(n) && (e.type == null || e.type <= 0 || e.type === 35 || e.type === 55 || e.type >= 90 || !!CG_CLASS[cgName(e)]);
}
function cgKind(e, tag){ return tag === 'cgIce' || tag === 'cgBuoy' ? tag : CG_MMSI[String(e.mmsi||'')] || CG_CLASS[cgName(e)] || 'cg'; }
// WSF classes with two stacks (Issaquah, Super, Olympic); the rest have one.
Object.assign(SHIP_ICONS, KT_ICONS);
// 3.74.0: a wing in ground craft (an ekranoplan). Its lights and wake are its own (shipLights)
SHIP_ICONS.wig = {n:'Wing in ground craft', fy:.6, ry:23.2, hw:9, sail:false, wig:true, b:'<path d="M10.6 14.2V9.6L4.2 11.2Q3 11.5 3 12.6V16.2Q3 17 3.9 16.9L10.6 16.4zM13.4 14.2V9.6L19.8 11.2Q21 11.5 21 12.6V16.2Q21 17 20.1 16.9L13.4 16.4z" fill="#E4ECF0" stroke="#10161B" stroke-width=".7" stroke-linejoin="round"/><path d="M3.4 14.9L10.4 14.5M20.6 14.9L13.6 14.5" stroke="#F97316" stroke-width="1.1"/><g fill="#6B7C88" stroke="#10161B" stroke-width=".35"><rect x="2.3" y="10.9" width="1.3" height="6.8" rx=".6"/><rect x="20.4" y="10.9" width="1.3" height="6.8" rx=".6"/><rect x="7.6" y="5.9" width="8.8" height="1.5" rx=".5"/><rect x="6.5" y="4.7" width="1.35" height="3.4" rx=".6"/><rect x="8.2" y="4.7" width="1.35" height="3.4" rx=".6"/><rect x="14.45" y="4.7" width="1.35" height="3.4" rx=".6"/><rect x="16.15" y="4.7" width="1.35" height="3.4" rx=".6"/></g><path d="M12 .6C13.3 1.7 13.9 3.6 13.9 5.4V15.6L12.9 22.2H11.1L10.1 15.6V5.4C10.1 3.6 10.7 1.7 12 .6z" fill="#F2F4F6" stroke="#10161B" stroke-width=".7"/><path d="M10.8 3.9Q12 2.9 13.2 3.9L13 5.1H11z" fill="#22303A"/><path d="M12 19.2L17.6 21.4V23.2L12 22.6L6.4 23.2V21.4z" fill="#F97316" stroke="#10161B" stroke-width=".6" stroke-linejoin="round"/><path d="M12 17.4V22.8" stroke="#10161B" stroke-width=".8" stroke-linecap="round"/>'};
const WSF_TWO = new Set(['ISSAQUAH','KITTITAS','KITSAP','CATHLAMET','CHELAN','SEALTH','KALEETAN','YAKIMA','TOKITAE','SAMISH','CHIMACUM','SUQUAMISH']);
function shipKind(e, role){
  if (e.mk && e.mk !== 'wsfA') return e.mk;
  if (isWsf(e)) { const n = (e.name||'').toUpperCase().replace(/^((WSF|M\/?V)\b[ .\/-]*)+/,'').trim(); return WSF_TWO.has(n) ? 'wsfB' : 'wsfA'; }
  const t = e.type, n = (e.name||'').toUpperCase();
  const kn = n.replace(/^((M\/?V)\b[ .\/-]*)+/,'').trim();
  if (KT_MMSI[String(e.mmsi||'')] || KT_FERRY[kn]) return KT_MMSI[String(e.mmsi||'')] || KT_FERRY[kn];
  if (e.mk) return e.mk;
  if (role === 'cg' || role === 'cgIce' || role === 'cgBuoy' || isCg(e)) return cgKind(e, role);
  if (role === 'fire') return 'fire';
  if (role === 'law' || t === 55) return 'law';
  if (role === 'sar' || t === 51) return 'sar';
  if (role === 'med' || isHospShip(e)) return 'hosp';
  if (t === 36 || e.status === 8) return 'sail';
  if (t >= 70 && t < 80) return 'cargo'; if (t >= 80 && t < 90) return 'tanker'; if (t >= 60 && t < 70) return 'pass';
  if (t === 52 || t === 31 || t === 32) return 'tug'; if (t === 30) return 'fish'; if (t === 37) return 'pleasure';
  if (t >= 40 && t < 50) return 'hsc'; if (t === 50) return 'pilot'; if (t === 35) return 'mil'; if (t === 33) return 'dredge';
  if (t >= 20 && t < 30) return 'wig';
  return 'other';
}
// Ship lights (COLREGs), with the Running lights switch: under way = white masthead (forward; none under sail), red and green
// sidelights, white sternlight; towing (AIS 31, 32) adds a second masthead light and a yellow towing light. At anchor or
// stopped = white anchor lights, fore and aft on ships 50 m or longer. Moored = none. WSF ferries: red and green on the
// sides of the bridge at the front, a white light on the bridge at the back; anchored, white at both ends.
const ANCH = '#FFE08A';   // 3.46.3: anchor lights a little larger and warmer, so they show on a light hull
function shipLights(e, still, v){
  const lt = (x, y, col, r) => `<circle class="halo" cx="${x}" cy="${y}" r="${r*3.6}" fill="${col}" opacity=".22"/><circle class="halo" cx="${x}" cy="${y}" r="${r*2}" fill="${col}" opacity=".45"/><circle cx="${x}" cy="${y}" r="${r}" fill="${col}" stroke="#10161B" stroke-width=".3"/>`;
  if (e.status === 5) return '';
  const fy = v.fy, ry = v.ry, hw = v.hw;
  if (v.wsf) return `<g class="lt nv">${still || e.status === 1 ? lt(12, 5.4, ANCH, 1.3) + lt(12, 18.6, ANCH, 1.3) : lt(9.4, 5.4, '#ff3b3b', 1.1) + lt(14.6, 5.4, '#2bdc5a', 1.1) + lt(12, 18.6, '#fff', 1)}</g>`;
  if (still || e.status === 1) return `<g class="lt nv">${(e.len||0) >= 50 ? lt(12, fy+1.6, ANCH, 1.35) + lt(12, ry-.8, ANCH, 1.25) : lt(12, (fy+ry)/2, ANCH, 1.4)}</g>`;
  if (v.wig) return `<path class="wake" d="M3 18.5Q2.4 23 .8 27.5M21 18.5Q21.6 23 23.2 27.5M5 19.5Q4.8 23 4 26M19 19.5Q19.2 23 20 26" fill="none" stroke="#fff" stroke-width=".8" stroke-dasharray="2 1" opacity=".8"/><g class="lt nv">${lt(3, 11.2, '#ff3b3b', .85) + lt(21, 11.2, '#2bdc5a', .85) + lt(12, 3.4, '#fff', .85) + lt(12, 22.4, '#fff', .75)}</g>` + (e.sog > 30 ? `<g class="hb">${lt(12, 12, '#ff3b3b', 1.3)}</g>` : '');   // flying low, as far as its speed can tell: a flashing red light
  let o = lt(12-hw+.5, fy+5.4, '#ff3b3b', .85) + lt(12+hw-.5, fy+5.4, '#2bdc5a', .85) + lt(12, ry-.5, '#fff', .75);
  if (v.hosp) return `<g class="lt nv">${o + lt(12, fy+3, '#fff', .85)}</g><g class="hb">${lt(12, fy+9.6, '#3B82F6', 1.1)}</g>`;   // a hospital ship under way: flashing blue (Geneva Conventions signal)
  if (!v.sail && !(e.status === 8)) o += lt(12, fy+3, '#fff', .85);
  if (e.type === 31 || e.type === 32) o += lt(12, fy+4.6, '#fff', .8) + lt(12, ry-2, '#FFD23A', .75);
  return `<g class="lt nv">${o}</g>`;
}
$('#shKey').innerHTML = [['wsfB','Washington State Ferries'],['cg','Coast Guard cutter'],['cgIce','Coast Guard icebreaker'],['cgBuoy','Coast Guard buoy tender'],['law','Law enforcement'],['fire','Fireboat'],['hosp','Hospital ship'],['sar','Search and rescue'],['mil','Military'],['pass','Passenger'],['cargo','Cargo'],['tanker','Tanker'],['fish','Fishing'],['tug','Tug or towing'],['sail','Sailing'],['pleasure','Pleasure craft'],['hsc','High speed'],['pilot','Pilot'],['wig','Wing in ground craft'],['dredge','Dredging'],['other','Other or unknown']]
  .map(([k,n]) => `<span><svg viewBox="0 0 24 24" style="width:18px;height:18px;vertical-align:middle;margin-right:4px">${SHIP_ICONS[k].b}</svg>${n}</span>`).join('') + '<span>Ships turn to their heading; stopped ships keep the last one. Coast Guard ships show their real colors (icebreakers red, buoy tenders black, cutters white), search and rescue hulls flash orange and white, law enforcement red and blue, and fireboats red and amber; law enforcement and fireboats have a flashing light bar too. AIS has no fireboat type, so pick it under Name and type; hospital ships show a flashing blue light under way; ships you highlight get yellow rings.</span><span>With Running lights on: masthead, red and green sidelights and sternlight under way (WSF ferries: red and green on the leading bridge, white on the trailing one); white anchor lights at anchor or stopped; none when moored.</span>';
const SHIPS = {
  cfg:null,
  // 3.95.2: your name and type go on the map right away, also for a ship that isn't heard any more: the program has nothing to send about it
  mine(m){
    const e = MAP.ents['sh:' + m.mmsi]; if (!e || (typeof DEMO !== 'undefined' && DEMO.playing)) return; const an = m.aisName || e.aisName || '', at = m.aisType > 0 ? m.aisType : e.aisType > 0 ? e.aisType : -1;
    const n = m.name && (m.nameAlways || !an) ? m.name : an, k = m.kind && (m.kindAlways || !(at > 0)) ? m.kind : null; Object.assign(e, {name:n, label:n || e.call || e.mmsi, own:!!n && n !== an, mk:k, type:k ? m.kindType : at, aisName:an, aisType:at}); MAP.draw(e);
  },
  // The program's own list of ships, now and then: one it dropped while this window wasn't listening goes from the map
  async check(){
    if (typeof DEMO !== 'undefined' && DEMO.playing) return; let r; const t0 = Date.now(); try { r = await api('/api/ais?all=1'); } catch(e){ return; } if (!r || !r.ships || (typeof DEMO !== 'undefined' && DEMO.playing)) return;
    const have = new Set(r.ships.map(s => 'sh:' + s.mmsi)); Object.values(MAP.ents).forEach(e => { if (e.ship && !have.has(e.key) && e.at < t0 - 5000) this.drop(e.key); });
  },
  drop(key){ MAP.unmark(key); const l = MAP.lines[key]; if (l) { l.remove(); delete MAP.lines[key]; } delete MAP.ents[key]; if (MAP.follow===key) MAP.setFollow(key); },
  onEvent(ev){
    (ev.gone||[]).forEach(m => this.drop('sh:'+m));
    (ev.ships||[]).forEach(a => {
      const key = 'sh:'+a.mmsi;
      let e = MAP.ents[key];
      if (!e) e = MAP.ents[key] = {key, ship:true, mmsi:a.mmsi, track:[]};
      Object.assign(e, {at:Date.now(), label:a.name || a.call || a.mmsi, name:a.name, own:!!a.own, mk:a.mk || null, aisName:a.aisName || '', aisType:a.aisType, call:a.call, dest:a.dest, type:a.type, status:a.status, len:a.len || e.len, lat:a.lat, lon:a.lon, sog:a.sog, cog:a.cog, hdg:a.hdg, last:LH.of(ev, a)});
      const t = e.track, p = t[t.length-1];
      if (!p || distKm(p[0], p[1], a.lat, a.lon) > 0.03) { t.push([a.lat, a.lon, e.last]); if (t.length > 500) t.shift(); }
      MAP.draw(e);
      if (MAP.follow === key) MAP.trackInfo();
    });
  },
  status(ev){
    if (this.cfg && this.cfg.source === 'off' && ev.state !== 'off') ev = {state:'off'};   // a reader that was still trying when it was turned off
    const st = $('#shState');
    st.className = 'state' + (ev.state==='connected' ? ' ok' : ev.state==='error' ? ' bad' : '');
    st.textContent = ev.state==='connected' ? 'Receiving: '+ev.detail+'.' : ev.state==='connecting' ? 'Connecting to '+ev.detail+'…' : ev.state==='error' ? 'Not receiving: '+ev.detail+'. Trying again.' : (this.cfg && this.cfg.source==='off' ? 'Off.' : 'Not connected. Press Connect.');
  },
  async load(){
    try { this.cfg = await api('/api/ais'); } catch(e){ return; }
    if (!this.had) { this.had = true; api('/api/ais?all=1').then(r => { if (DEMO.playing) return; this.onEvent({ships:r.ships}); ATON.onEvent({atons:r.atons}); }).catch(QUIET); }   // 3.80.0: ships that haven't spoken since this window opened
    SHTAG.set(this.cfg.roles);
    $('#shHost').value = this.cfg.host; $('#shPort').value = this.cfg.port; $('#shProto').value = this.cfg.proto;
    try { if (!localStorage.getItem('dws.shView')) { localStorage.setItem('dws.shView', '1'); if (!this.cfg.show && this.cfg.source && this.cfg.source !== 'off') { $('#mapShips').checked = false; saveMapPrefs(); this.save({aisShow:'true'}); } } } catch(e){ QUIET(e); }
    this.status(this.cfg); AIRSRC.show();
    $('#shWebOn').checked = this.cfg.webOn !== false;
    if (document.activeElement !== $('#shWeb')) $('#shWeb').value = this.cfg.web || this.cfg.webDefault || '';
    $('#shWeb').placeholder = this.cfg.webDefault || 'http://127.0.0.1:8100';
    $('#shWeb').disabled = $('#shWebSave').disabled = $('#shWebReset').disabled = !$('#shWebOn').checked;
    $('#shWebBox').style.display = this.cfg.source === 'off' ? 'none' : '';
    this.webStatus(this.cfg.webState, this.cfg.webDetail);
  },
  webStatus(st, d){
    const el = $('#shWebState'); if (!el) return;
    el.className = 'state' + (st === 'ok' ? ' ok' : st === 'error' ? ' bad' : '');
    el.textContent = !$('#shWebOn').checked || st === 'off' ? 'Off. Ship names come only from the air (about every 6 minutes).'
      : st === 'ok' ? 'Names for ' + d + '.'
      : st === 'error' ? 'Not reading names: ' + d + '. In AIS-catcher, turn on the web view (-N 8100) or check the address.'
      : 'Reads the list once ships are connected.';
  },
  async save(extra){
    try { this.cfg = await api('/api/ais', Object.assign({aisHost:$('#shHost').value.trim()||'127.0.0.1', aisPort:+$('#shPort').value||10110, aisProto:$('#shProto').value}, extra||{})); this.status(this.cfg); AIRSRC.show(); }
    catch(e){ toast(e.message, true); }
  }
};
$('#mapShips').onchange = () => {   // show or hide only: ships keep being tracked
  if ($('#mapShips').checked && SHIPS.cfg && SHIPS.cfg.source === 'off') toast('Ships aren\'t set up yet. Choose where they come from on the Configuration page.');
  saveMapPrefs(); MAP.applyView(); MAP.redrawAll();
};
$('#shWebOn').onchange = () => SHIPS.save({aisWebOn: $('#shWebOn').checked ? 'true' : 'false'}).then(() => SHIPS.load());
$('#shWebSave').onclick = () => { const v = $('#shWeb').value.trim(); if (v && !/^https?:\/\/[^\s/]+/i.test(v)) { toast('Enter an address like http://192.168.1.20:8100', true); return; }
  SHIPS.save({aisWeb: v === (SHIPS.cfg && SHIPS.cfg.webDefault) ? '' : v}).then(() => { SHIPS.load(); toast('Saved. Reading ship names from ' + (v || 'the default address') + '.'); }); };
$('#shWebReset').onclick = () => SHIPS.save({aisWeb: ''}).then(() => { $('#shWeb').value = ''; SHIPS.load(); });
$('#shSave').onclick = () => SHIPS.save({aisSource:'remote', aisShow:'true'}).then(() => { $('#mapShips').checked = true; saveMapPrefs(); MAP.redrawAll(); });

/* ---- where aircraft and ships come from */
function srcVis(){
  const a = ($$('[name=acSrc]').find(r => r.checked) || {}).value || 'remote', sh = ($$('[name=shSrc]').find(r => r.checked) || {}).value || 'off';
  $('#acRemoteBox').style.display = a==='remote' ? '' : 'none'; $('#acSdrBox').style.display = a==='sdr' ? '' : 'none';
  $('#shRemoteBox').style.display = sh==='remote' ? '' : 'none'; $('#shSdrBox').style.display = sh==='sdr' ? '' : 'none';
  if (a==='sdr' || sh==='sdr') SDRUI.load();
}
// 3.76.0: one place that sets, removes and shows where aircraft and ships come from, so the page always shows what CommsUnit is doing.
const AIRSRC = {
  K:{ac:{panel:'Aircraft (ADS-B)', sdr:'adsb', box:'#mapAc', save:'#acSave', what:'aircraft'}, sh:{panel:'Ships (AIS)', sdr:'ais', box:'#mapShips', save:'#shSave', what:'ships'}},
  show(){
    if (ADSB.cfg) $$('[name=acSrc]').forEach(r => r.checked = r.value === (ADSB.cfg.source || 'remote'));
    if (SHIPS.cfg) $$('[name=shSrc]').forEach(r => r.checked = r.value === SHIPS.cfg.source);
    srcVis();
    try { if (CFM.ready) { CONN.render(); CFM.roll(); } } catch(e){ QUIET(e); }
  },
  put(k, v, feeds){
    if (k === 'sh') return api('/api/ais', {aisSource:v, aisShow: v === 'off' ? 'false' : 'true', aisHost:$('#shHost').value.trim()||'127.0.0.1', aisPort:+$('#shPort').value||10110, aisProto:$('#shProto').value});
    return api('/api/adsb', Object.assign({source:v, on: v !== 'off', host:$('#acHost').value.trim()||'127.0.0.1', port: $('#acPortSel').value==='custom' ? (+$('#acPort').value || stdPort()) : stdPort(), mode:$('#acMode').value}, feeds ? {feeds} : {}));
  },
  async set(k, v, feeds){
    const w = this.K[k], o = k === 'ac' ? ADSB : SHIPS; srcVis();
    PEND.done($(w.save));   // an address typed before picking another source isn't waiting for the Save at the top any more
    try {
      if (v === 'remote') await api('/api/sdr', {action:'stop', which:w.sdr});   // frees the port the decoder here was using
      o.cfg = await this.put(k, v, feeds);
      if (v === 'off') api('/api/sdr', {action:'stop', which:w.sdr}).catch(QUIET);   // Off is kept first: looking for SDRs can take a while
      if (v !== 'off') { $(w.box).checked = true; saveMapPrefs(); }
      if (v === 'sdr') SDRUI.autoStart(w.sdr);
      if (v === 'off' && k === 'ac') Object.keys(MAP.ents).filter(x => x.startsWith('ac:')).forEach(x => ADSB.drop(x));
      if (feeds) { ADSB.feeds = []; ADSB.renderFeeds(); PEND.done($('#acFeedSave')); }
      o.status(o.cfg); this.show(); MAP.applyView(); NET.load();
      return true;
    } catch(e){ toast(e.message, true); o.load(); return false; }
  },
  async remove(k){
    const w = this.K[k], n = k === 'ac' && ADSB.cfg ? (ADSB.cfg.feeds || []).length : 0;
    if (!await ASK.yes('Remove the ' + (k === 'ac' ? 'aircraft' : 'ship') + ' feed? CommsUnit stops collecting ' + w.what + (n ? ', and the ' + (n === 1 ? 'extra source is' : n + ' extra sources are') + ' removed too' : '') + '. Your tags are kept, and what linked stations share still shows. You can add the feed again any time.')) return;
    if (!await this.set(k, 'off', k === 'ac' ? [] : null)) return;
    CFM.opened.delete(w.panel); CFM.closed.delete(w.panel); this.show(); toast(k === 'ac' ? 'Aircraft feed removed.' : 'Ship feed removed.');
  }
};
$$('[name=acSrc]').forEach(r => r.onchange = () => AIRSRC.set('ac', r.value));
$$('[name=shSrc]').forEach(r => r.onchange = () => AIRSRC.set('sh', r.value));

/* ---- SDR receivers: list, drivers, decoders */
// 3.48.0: is this station's APRS receive only, from an SDR? (callable before SDRUI is set up)
function sdrRxOnly(){ try { return SDRUI.rxOnly(); } catch(e){ return false; } }
SAVE.rule('#shWebSave', () => { const v = $('#shWeb').value.trim(); return v && !/^https?:\/\/[^\s/]+/i.test(v) ? 'Enter an address like http://192.168.1.20:8100' : ''; });
