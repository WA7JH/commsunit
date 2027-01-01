// 3.72.0: Winlink's standard forms (src/host/WinlinkForms.cs). Each one is a web page of its own, shown in a sandboxed frame; when
// it's submitted, its answers come back as a Winlink message, ready to send. 3.73.0: on the Forms page, with the ICS forms.
const WLF = {
  st:null, key:'', from:null, title:'', viewing:false, full:false,
  async load(){ try { this.st = await api('/api/wlforms'); if (FMPICK.on) FMPICK.render(); } catch(e){ QUIET(e); } },
  onEvent(ev){ if (ev.error) toast(ev.error, true); this.load(); },
  dark(){ return localStorage.getItem('dws.wfPaper') !== '1'; },
  look(){ const f = $('#fmPane iframe'); if (f) f.contentWindow.postMessage({wllook:1, full:this.full, dark:this.dark()}, '*'); const a = $('[data-wfpaper]'), b = $('[data-wffull]'); if (a) a.textContent = this.dark() ? 'White paper' : 'Dark'; if (b) b.textContent = this.full ? 'Fit the width' : 'Full size'; },
  frame(r, what, reply){
    this.key = r.key; this.title = r.title; this.full = false; FMPICK.on = false; FORMS.cur = null; FORMS.draft = null; $('.formwrap').classList.add('open'); const p = $('#fmPane'); p.classList.add('wide');
    p.innerHTML = `<div class="fhead"><button class="btn sm" type="button" data-wfclose>← All forms</button><h2>${esc(r.title)}</h2><span class="st">${what}</span><span style="margin-left:auto" class="wlacts">${reply || ''}<button class="btn sm ghost" type="button" data-wffull>Full size</button><button class="btn sm ghost" type="button" data-wfpaper>White paper</button><button class="btn sm" type="button" data-wfclose>${this.viewing ? 'Close' : 'Cancel'}</button></span></div><iframe title="${esc(r.title)}" sandbox="allow-scripts allow-forms allow-modals allow-popups allow-downloads" src="/wlf/${r.key}/form"></iframe>`;
  },
  async start(id){
    if (!await this.leave()) return; const t = (this.st.list.find(f => f.id === id) || {});
    try { const x = INC.get(INC.cur) || {}, r = await api('/api/wlforms', {action:'start', id, incident:INC.parse(INC.cur).name, mission:x.mission || ''}); this.id = id; this.from = null; this.viewing = false; this.replyTo = null; FMPICK.used('w:' + id); this.frame(r, 'Fill it in, then use the form\'s own Submit button. Nothing goes out until you click Send after that.'); this.name = t.name; } catch(e){ toast(e.message, true); }
  },
  // A Winlink form that came in: on our own page when we have that form, otherwise on Winlink's
  async receive(b64, m){
    const x = await api('/api/wlforms', {action:'parse', b64}), u = WLX.unpack(x.display, x.vars), id = 'wl-' + m.mid;
    const old = FORMS.list.find(f => f.id === id), keep = {action:'keep', id, ts:m.ts, fromName:m.from, wlMid:m.mid}; let f;
    if (m.box === 'sent' || m.box === 'out' || m.box === 'review') { const own = FORMS.list.find(y => y.wlMid === m.mid); if (own) { FORMS.open(own.id, true); return; } await this.view(b64, m); return; }
    if (u) { const data = u.data; data._xml = b64; if (u.extra.length) data._more = u.extra.length + ' more answer' + (u.extra.length === 1 ? '' : 's'); f = old || await api('/api/forms', {...keep, inc:INC.of({type:u.type, data}), type:u.type, data, subject:FORMS.subject(u.type, data), reply:u.reply, replyBy:u.reply ? m.from : ''}); }
    else { const inc = Object.entries(x.vars).find(([k, v]) => /^(inc(ident)?_?name|mis(sion)?_?name|incident)$/i.test(k) && v); f = old || await api('/api/forms', {...keep, inc:INC.parse(inc ? inc[1] : '').name, type:'WINLNK', subject:m.subject || '', data:{'1':inc ? inc[1] : '', name:x.display.replace(/\.html?$/i, '').replace(/_/g, ' ').replace(/( initial)? viewer$/i, ''), body:m.body || '', xml:b64}}); }
    FORMS.onEvent(f); FORMS.box = 'in'; await FORMS.open(f.id);
  },
  async view(b64, m){
    const r = await api('/api/wlforms', {action:'view', b64}); this.id = ''; this.viewing = true; this.from = {b64, m};
    this.frame(r, 'From ' + esc(m.from) + ', ' + localDay(new Date(m.ts)) + ' ' + T24.at(new Date(m.ts)), r.reply && m.mid && m.in ? '<button class="btn sm primary" type="button" data-wfreply>Reply with the form</button>' : '');
  },
  // a kept form, on Winlink's page
  async show(f){ const d = f.data || {}; await this.view(d.xml || d._xml, {from:f.dir === 'in' ? f.fromName : 'this station', ts:f.ts, mid:f.wlMid, in:f.dir === 'in', body:d.body || '', subject:f.subject || ''}); },
  async reply(){
    const {b64, m} = this.from;
    try { WLM.pres = await WLM.call('claim', {mid:m.mid}); const r = await api('/api/wlforms', {action:'reply', b64, body:m.body || '', subject:m.subject || '', from:m.from || ''}); this.viewing = false; this.replyTo = m; this.name = r.title; this.frame(r, 'Reply to ' + esc(m.from) + '. Use the form\'s own Submit button.'); } catch(e){ toast(e.message, true); }
  },
  // leaves a form that's open here; false when the operator stays
  async leave(){ if (this.key && !this.viewing && !await ASK.yes('Close ' + this.title + '? What you filled in is lost.', 'Close the form')) return false; const was = !!this.key; this.drop(); if (was) FORMS.blank(); return true; },
  drop(){ if (this.replyTo) WLM.call('release', {mid:this.replyTo.mid}).catch(() => {}); this.key = ''; this.id = ''; this.viewing = false; this.replyTo = null; $('.formwrap').classList.remove('open'); $('#fmPane').classList.remove('wide'); },
  async done(){
    try {
      const r = await api('/api/wlforms', {action:'result', key:this.key}), m = this.replyTo, name = this.name || this.title;
      if (WLM.compose && !(await WLM.leaveCompose())) return;
      this.replyTo = null; this.drop(); FORMS.blank(); go('winlink');
      const x = (r.files || []).find(f => /^RMS_Express_Form_/.test(f.name));
      WLM.startCompose({to:r.to || (m ? m.from : ''), cc:r.cc, subject:r.subject || (m ? 'Re: ' + (m.subject || '') : ''), body:r.body, ro:r.readonly, files:r.files, replyTo:m ? m.mid : null,
        sent:async (c, to) => { try { FORMS.onEvent(await api('/api/forms', {action:'winlink', type:'WINLNK', inc:INC.parse(r.incident || INC.cur).name, subject:r.subject || '', to, mid:c.mid, box:c.review ? 'review' : 'out', data:{'1':r.incident || INC.full(INC.cur), name, body:r.body, xml:x ? x.b64 : ''}})); } catch(e){ QUIET(e); } }});
    } catch(e){ toast(e.message, true); }
  },
  async get(how){
    let folder = ''; if (how === 'folder') { folder = await ASK.text('Winlink Express\'s folder:', 'C:\\RMS Express'); if (!folder) return; how = 'import'; }
    try { if (this.st) { this.st.busy = how === 'import' ? 'Copying' : 'Downloading'; FMPICK.render(); } this.st = await api('/api/wlforms', {action:how, folder}); FMPICK.render(); if (how === 'import') toast(this.st.list.length + ' Winlink forms are ready.'); } catch(e){ toast(e.message, true); this.load(); }
  }
};
// 3.73.0: the list to start a form from: favorites, recent ones, ours, and Winlink's. Shows whenever no form is open.
const FMPICK = {
  on:false, q:'', favs:[], held:'',
  sync(j){ try { const v = JSON.parse(j || '[]'); if (Array.isArray(v)) this.favs = v.filter(x => typeof x === 'string').slice(0, 100); } catch(e){ QUIET(e); } if (this.on) this.render(); },
  save(){ api('/api/settings', {formFavs:JSON.stringify(this.favs)}).catch(e => toast(e.message, true)); },
  recent(){ try { return JSON.parse(localStorage.getItem('dws.fmRecent') || '[]'); } catch(e){ return []; } },
  used(k){ try { localStorage.setItem('dws.fmRecent', JSON.stringify([k].concat(this.recent().filter(x => x !== k)).slice(0, 6))); } catch(e){ QUIET(e); } },
  all(){   // Winlink's version of a form we have isn't listed twice, unless asked for
    const twice = new Set(Object.values(WLMAP).flatMap(m => m.t.map(x => x.toLowerCase()))), both = localStorage.getItem('dws.fmBoth') === '1';
    return FORMORDER().map(t => ({k:'i:' + t, tag:formTag(t) === FORMDEFS[t].title ? '' : formTag(t), name:formTag(t) === FORMDEFS[t].title ? FORMDEFS[t].title : FORMDEFS[t].name, cat:FORMDEFS[t].group ? 'Nets and Washington State' : 'ICS forms', ours:true}))
      .concat(((WLF.st || {}).list || []).filter(f => both || !twice.has(f.name.toLowerCase()) || !/^(ICS USA Forms|General Forms|WA State Forms)$/.test(f.cat)).map(f => ({k:'w:' + f.id, tag:'', name:f.name, cat:f.cat})));
  },
  // 3.74.0: our own groups roll up too, and stay that way; all of Winlink's together since 3.76.0
  shut(){ try { return JSON.parse(localStorage.getItem('dws.fmShut') || '[]'); } catch(e){ return []; } },
  show(){ this.on = true; this.render(true); },
  render(fresh){
    if (!this.on) return; const p = $('#fmPane'); p.classList.remove('wide'); if (!$('#wfFind') || fresh && !$('.fpick')) p.innerHTML = '<div class="fpick"><div class="fq"><input id="wfFind" type="text" placeholder="Find a form" aria-label="Find a form"></div><div id="wfList" style="display:grid;gap:12px"></div><div id="wfSrc" class="wfsrc"></div></div>';
    const s = WLF.st || {list:[]}, all = this.all(), by = new Map(all.map(f => [f.k, f])), q = $('#wfFind').value.trim().toLowerCase().split(/\s+/).filter(Boolean), was = new Set($$('#wfList details[open]').map(d => d.dataset.cat));
    const row = (f, drag) => `<div class="fpr"${drag ? ` draggable="true" data-fk="${esc(f.k)}"` : ''}><button class="fs${this.favs.includes(f.k) ? ' on' : ''}" type="button" data-fav="${esc(f.k)}" aria-pressed="${this.favs.includes(f.k)}" title="${this.favs.includes(f.k) ? 'Take it out of Favorites' : 'Add to Favorites'}" aria-label="Favorite: ${esc(f.name)}">${this.favs.includes(f.k) ? '★' : '☆'}</button><button class="fg" type="button" data-start="${esc(f.k)}">${f.tag ? `<b>${esc(f.tag)}</b>` : ''}${esc(f.name)}</button></div>`;
    const flat = (n, l, drag) => l.length ? `<div><h3>${n}</h3><div class="fpl">${l.map(f => row(f, drag)).join('')}</div></div>` : '', grp = (n, l, open) => `<details data-cat="${esc(n)}"${open ? ' open' : ''}><summary>${esc(n)} <i>${l.length}</i></summary><div class="fpl">${l.map(f => row(f)).join('')}</div></details>`;
    const hit = all.filter(f => q.every(w => (f.tag + ' ' + f.name + ' ' + f.cat).toLowerCase().includes(w))), cats = new Map(); hit.forEach(f => { if (!cats.has(f.cat)) cats.set(f.cat, []); cats.get(f.cat).push(f); });
    const favs = q.length ? [] : this.favs.map(k => by.get(k)).filter(Boolean), rec = q.length ? [] : this.recent().filter(k => !this.favs.includes(k)).map(k => by.get(k)).filter(Boolean), own = [...cats].filter(([, l]) => l[0].ours), wl = [...cats].filter(([, l]) => !l[0].ours).sort((a, b) => a[0].localeCompare(b[0]));
    $('#wfList').innerHTML = flat('Favorites', favs, true) + flat('Recent', rec) + (own.length ? `<div style="display:grid;gap:6px">${own.map(([c, l]) => grp(c, l, q.length > 0 || !this.shut().includes(c))).join('')}</div>` : '') + (wl.length ? `<details data-cat="Winlink's forms"${q.length > 0 || !this.shut().includes("Winlink's forms") ? ' open' : ''}><summary>Winlink's forms <i>${wl.reduce((n, [, l]) => n + l.length, 0)}</i></summary><div style="display:grid;gap:6px;padding:0 8px 8px">${wl.map(([c, l]) => grp(c, l, q.length > 0 || was.has(c))).join('')}</div></details>` : '') || '<div class="fempty" style="padding:18px">No form matches.</div>';
    const newer = s.express && s.expressVersion && s.expressVersion !== s.version, tick = `<label class="check small" style="margin-top:8px"><input type="checkbox" id="fmBoth"${localStorage.getItem('dws.fmBoth') === '1' ? ' checked' : ''}> Also list Winlink's version of the forms above</label>`;
    $('#wfSrc').innerHTML = s.busy ? esc(s.busy) + '…' : s.list.length ? `Winlink's forms: ${s.list.length}${s.version ? ', version ' + esc(s.version) : ''}, from ${esc(s.source || 'Winlink')}.${newer ? ` Winlink Express has ${esc(s.expressVersion)}.` : ''}<div class="row">${s.express ? `<button class="btn sm${newer ? ' primary' : ' ghost'}" type="button" data-wfget="import">Copy from Winlink Express again</button>` : ''}<button class="btn sm ghost" type="button" data-wfget="download">Download the newest</button></div>${tick}`
      : `<div class="wfget"><h2>Winlink's forms</h2><p style="margin:0">Add the forms Winlink Express uses: Red Cross, hospital, weather, radiograms and the states' own. They aren't part of CommsUnit, so get them once. After that they work without internet.</p>
      <div class="row">${s.express ? '<button class="btn primary" type="button" data-wfget="import">Copy from Winlink Express</button>' : ''}<button class="btn${s.express ? '' : ' primary'}" type="button" data-wfget="download">Download them</button></div>${s.express ? 'Found in ' + esc(s.expressDir) + (s.expressVersion ? ', version ' + esc(s.expressVersion) : '') + '. Your own templates come along.' : 'Winlink Express is on this computer, somewhere other than C:\\RMS Express? <a href="#" data-wfget="folder">Choose its folder</a>.'}</div>`;
  },
  fav(k){ this.favs = this.favs.includes(k) ? this.favs.filter(x => x !== k) : this.favs.concat(k); this.save(); this.render(); const b = $(`[data-fav="${CSS.escape(k)}"]`); if (b) b.focus({preventScroll:true}); },
  start(k){ if (k.startsWith('i:')) { this.used(k); FORMS.newForm(k.slice(2)); $('#fmPane').scrollTop = 0; } else WLF.start(k.slice(2)); },
  // a small question with a button for each answer
  ask(title, text, l){
    return new Promise(ok => { const d = document.createElement('dialog'); d.className = 'askdlg'; d.style.cssText = 'max-width:460px;border:1px solid var(--line2);border-radius:12px;background:var(--panel);color:var(--ink);padding:20px'; d.innerHTML = `<h3 style="margin:0 0 8px;font-size:16px">${esc(title)}</h3><p style="margin:0 0 14px;color:var(--muted)">${esc(text)}</p><div style="display:flex;gap:8px;flex-wrap:wrap;justify-content:flex-end"><button class="btn ghost" type="button" data-v="">Cancel</button>${l.map(([v, n], i) => `<button class="btn${i ? '' : ' primary'}" type="button" data-v="${v}">${esc(n)}</button>`).join('')}</div>`;
      document.body.appendChild(d); d.onclick = e => { const b = e.target.closest('[data-v]'); if (b) { d.returnValue = b.dataset.v; d.close(b.dataset.v); } }; d.onclose = () => { d.remove(); ok(d.returnValue || ''); }; d.showModal(); });
  }
};
$('#fmPane').addEventListener('input', e => { if (e.target.id === 'wfFind') FMPICK.render(); });
$('#fmPane').addEventListener('click', e => { const s = e.target.closest('summary'), g = s && s.parentElement, c = g && g.dataset.cat; if (!c || !/^(ICS forms|Nets and Washington State|Winlink's forms)$/.test(c) || !$('#wfFind') || $('#wfFind').value.trim()) return; try { localStorage.setItem('dws.fmShut', JSON.stringify(FMPICK.shut().filter(x => x !== c).concat(g.open ? c : []))); } catch(x){ QUIET(x); } });   // before the browser rolls it, so open means it's about to close
$('#fmPane').addEventListener('change', e => { if (e.target.id === 'fmBoth') { localStorage.setItem('dws.fmBoth', e.target.checked ? '1' : '0'); FMPICK.render(); } });
$('#fmPane').addEventListener('click', e => {
  const t = e.target.closest('[data-start],[data-fav],[data-wfget],[data-wfclose],[data-wfreply],[data-wffull],[data-wfpaper]'); if (!t) return; e.preventDefault(); const d = t.dataset;
  if (d.start) FMPICK.start(d.start); else if (d.fav) FMPICK.fav(d.fav); else if (d.wfget) WLF.get(d.wfget); else if ('wfreply' in d) WLF.reply(); else if ('wffull' in d) { WLF.full = !WLF.full; WLF.look(); } else if ('wfpaper' in d) { localStorage.setItem('dws.wfPaper', WLF.dark() ? '1' : '0'); WLF.look(); } else WLF.leave();
});
{ const p = $('#fmPane'), at = e => { const r = e.target.closest && e.target.closest('.fpr[draggable]'); return r && FMPICK.held ? r : null; };
  p.addEventListener('dragstart', e => { const r = e.target.closest && e.target.closest('.fpr[draggable]'); if (!r) return; FMPICK.held = r.dataset.fk; e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', r.textContent); });
  p.addEventListener('dragover', e => { $$('.fpr.above').forEach(x => x.classList.remove('above')); const r = at(e); if (r) { e.preventDefault(); r.classList.add('above'); } });
  p.addEventListener('drop', e => { const r = at(e); if (!r) return; e.preventDefault(); const k = FMPICK.held, to = r.dataset.fk; if (k !== to) { const l = FMPICK.favs.filter(x => x !== k); l.splice(l.indexOf(to), 0, k); FMPICK.favs = l; FMPICK.save(); } FMPICK.held = ''; FMPICK.render(); });
  p.addEventListener('dragend', () => { FMPICK.held = ''; $$('.fpr.above').forEach(x => x.classList.remove('above')); }); }
// Only the form that's open may say something, and only these three things
window.addEventListener('message', e => {
  const f = $('#fmPane iframe'), d = e.data; if (!f || e.source !== f.contentWindow || !d) return;
  if (d.wlform === 'done') WLF.done(); else if (d.wlform === 'here') WLF.look(); else if (d.wlform === 'say') toast(String(d.text || '').slice(0, 600));
});
WLF.load(); FORMS.pane();
