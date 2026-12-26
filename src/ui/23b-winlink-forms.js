// 3.72.0: Winlink's standard forms (src/host/WinlinkForms.cs). Each form is a web page of its own, shown in a sandboxed
// frame; when it's submitted, its answers come back as a Winlink message, ready to send.
const WLF = {
  st:null, key:'', from:null, title:'',
  async load(){ try { this.st = await api('/api/wlforms'); this.render(); } catch(e){ QUIET(e); } },
  onEvent(ev){ if (ev.error) toast(ev.error, true); this.load(); },
  recent(){ try { return JSON.parse(localStorage.getItem('dws.wfRecent') || '[]'); } catch(e){ return []; } },
  render(){
    const s = this.st; if (!s) return; const q = $('#wfFind').value.trim().toLowerCase().split(/\s+/).filter(Boolean), by = new Map();
    const row = f => `<button type="button" data-wfid="${esc(f.id)}"${f.id === this.id ? ' class="on"' : ''}>${esc(f.name)}</button>`;
    s.list.filter(f => q.every(w => (f.name + ' ' + f.cat).toLowerCase().includes(w))).forEach(f => { if (!by.has(f.cat)) by.set(f.cat, []); by.get(f.cat).push(f); });
    const was = new Set($$('#wfList details[open]').map(d => d.dataset.cat)), rec = q.length ? [] : this.recent().map(id => s.list.find(f => f.id === id)).filter(Boolean);
    const box = (name, l, open) => `<details data-cat="${esc(name)}"${open ? ' open' : ''}><summary>${esc(name)} <i>${l.length}</i></summary>${l.map(row).join('')}</details>`;
    $('#wfList').innerHTML = (rec.length ? box('Recent', rec, true) : '') + [...by].sort((a, b) => a[0].localeCompare(b[0])).map(([c, l]) => box(c, l, q.length > 0 || was.has(c))).join('') || `<div class="fempty" style="padding:18px">${s.list.length ? 'No form matches.' : 'No forms yet.'}</div>`;
    const newer = s.express && s.expressVersion && s.expressVersion !== s.version;
    $('#wfSrc').innerHTML = s.busy ? esc(s.busy) + '…' : s.list.length ? `${s.list.length} forms${s.version ? ', version ' + esc(s.version) : ''}, from ${esc(s.source || 'Winlink')}.${newer ? ` Winlink Express has ${esc(s.expressVersion)}.` : ''}<div class="row">${s.express ? `<button class="btn sm${newer ? ' primary' : ' ghost'}" type="button" data-wfget="import">Copy from Winlink Express again</button>` : ''}<button class="btn sm ghost" type="button" data-wfget="download">Download the newest</button></div>` : '';
    if (!this.key) this.empty();
  },
  empty(){
    const s = this.st; if (!s) return;
    $('#wfPane').innerHTML = s.list.length ? '<div class="fempty">Choose a form on the left.</div>' : `<div class="wfget"><h2>Get Winlink's forms</h2><p>These are the forms Winlink Express uses: ICS, Red Cross, hospital, weather, radiograms and the states' own. They aren't part of CommsUnit, so get them once. After that they work without internet.</p>
      <div class="row">${s.express ? `<button class="btn primary" type="button" data-wfget="import"${s.busy ? ' disabled' : ''}>Copy from Winlink Express</button>` : ''}<button class="btn${s.express ? '' : ' primary'}" type="button" data-wfget="download"${s.busy ? ' disabled' : ''}>Download them</button></div>
      <p class="hint">${s.express ? 'Found in ' + esc(s.expressDir) + (s.expressVersion ? ', version ' + esc(s.expressVersion) : '') + '. Your own templates come along.' : 'Winlink Express is on this computer, somewhere other than C:\\RMS Express? <a href="#" data-wfget="folder">Choose its folder</a>.'}</p></div>`;
  },
  frame(r, what, reply){
    this.key = r.key; this.title = r.title;
    $('.wfwrap').classList.add('open');
    $('#wfPane').innerHTML = `<div class="fhead"><button class="btn sm" type="button" data-wfclose>← All forms</button><h2>${esc(r.title)}</h2><span class="st">${esc(what)}</span><span style="margin-left:auto" class="wlacts">${reply || ''}</span></div><iframe title="${esc(r.title)}" sandbox="allow-scripts allow-forms allow-modals allow-popups allow-downloads" src="/wlf/${r.key}/form"></iframe>`;
  },
  async start(id){
    try { const r = await api('/api/wlforms', {action:'start', id, incident:INC.parse(INC.cur).name, mission:(INC.get(INC.cur) || {}).mission || ''}); this.id = id; this.from = null; this.viewing = false; try { localStorage.setItem('dws.wfRecent', JSON.stringify([id].concat(this.recent().filter(x => x !== id)).slice(0, 6))); } catch(e){ QUIET(e); }
      this.frame(r, 'Fill it in, then use the form\'s own Submit button. Nothing is sent until you send the message.'); this.render(); } catch(e){ toast(e.message, true); }
  },
  async view(b64, m){
    if (this.key && !this.viewing && !await ASK.yes('Close ' + this.title + '? What you filled in is lost.')) return;
    const r = await api('/api/wlforms', {action:'view', b64}); this.id = ''; this.viewing = true; this.from = {b64, m};
    this.frame(r, 'From ' + m.from + ', ' + new Date(m.ts).toLocaleString(), r.reply && (m.box === 'in' || m.box === 'archive') ? '<button class="btn sm primary" type="button" data-wfreply>Reply with the form</button>' : ''); this.render();
  },
  async reply(){
    const {b64, m} = this.from;
    try { WLM.pres = await WLM.call('claim', {mid:m.mid}); const r = await api('/api/wlforms', {action:'reply', b64, body:m.body || '', subject:m.subject || '', from:m.from || ''}); this.viewing = false; this.replyTo = m; this.frame(r, 'Reply to ' + m.from + '. Use the form\'s own Submit button.'); } catch(e){ toast(e.message, true); }
  },
  async leave(){ if (this.key && !this.viewing && !await ASK.yes('Close ' + this.title + '? What you filled in is lost.')) return; this.close(); },
  close(){ $('.wfwrap').classList.remove('open'); if (this.replyTo) WLM.call('release', {mid:this.replyTo.mid}).catch(() => {}); this.key = ''; this.id = ''; this.viewing = false; this.replyTo = null; this.render(); },
  async done(){
    try {
      const r = await api('/api/wlforms', {action:'result', key:this.key}), m = this.replyTo;
      if (WLM.compose && !(await WLM.leaveCompose())) return;
      this.replyTo = null; this.close(); go('winlink');
      WLM.startCompose({to:r.to || (m ? m.from : ''), cc:r.cc, subject:r.subject || (m ? 'Re: ' + (m.subject || '') : ''), body:r.body, ro:r.readonly, files:r.files, replyTo:m ? m.mid : null});
    } catch(e){ toast(e.message, true); }
  },
  async get(how){
    let folder = ''; if (how === 'folder') { folder = await ASK.text('Winlink Express\'s folder:', 'C:\\RMS Express'); if (!folder) return; how = 'import'; }
    try { if (this.st) { this.st.busy = how === 'import' ? 'Copying' : 'Downloading'; this.render(); } this.st = await api('/api/wlforms', {action:how, folder}); this.render(); if (how === 'import') toast(this.st.list.length + ' Winlink forms are ready.'); } catch(e){ toast(e.message, true); this.load(); }
  }
};
$('#wfFind').oninput = () => WLF.render();
document.querySelector('section[data-page=wlforms]').addEventListener('click', e => {
  const t = e.target.closest('[data-wfid],[data-wfget],[data-wfclose],[data-wfreply]'); if (!t) return; e.preventDefault();
  if (t.dataset.wfid) WLF.start(t.dataset.wfid); else if (t.dataset.wfget) WLF.get(t.dataset.wfget); else if ('wfreply' in t.dataset) WLF.reply(); else WLF.leave();
});
// Only the form that's open may say something, and only these two things
window.addEventListener('message', e => {
  const f = $('#wfPane iframe'), d = e.data; if (!f || e.source !== f.contentWindow || !d) return;
  if (d.wlform === 'done') WLF.done(); else if (d.wlform === 'say') toast(String(d.text || '').slice(0, 600));
});
WLF.load();
