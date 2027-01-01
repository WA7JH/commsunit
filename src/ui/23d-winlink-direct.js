// 3.92.0: Winlink between two stations. Tabs on the Winlink page: Mail, Call a station, Let stations call me.
const WLD = {
  tab:'mail', d:null, who:null, cs:'', rd:'', fq:'', force:false, t:null, lfq:null, lrd:null, lh:null,
  init(){
    const w = $('section[data-page=winlink] .wlwrap'); w.insertAdjacentHTML('beforebegin', '<div class="tabs" id="wlTabs" role="tablist"><button class="tab on" type="button" role="tab" data-wltab="mail">Mail</button><button class="tab" type="button" role="tab" data-wltab="call">Call a station</button><button class="tab" type="button" role="tab" data-wltab="listen">Let stations call me <i id="wlLisDot" hidden>On</i></button></div>');
    w.insertAdjacentHTML('afterend', '<div id="wlDirect" hidden></div>');
    $('#wlTabs').onclick = e => { const b = e.target.closest('[data-wltab]'); if (b) this.show(b.dataset.wltab); };
    const p = $('#wlDirect'); p.addEventListener('click', e => this.click(e)); p.addEventListener('input', e => this.input(e)); p.addEventListener('change', e => this.input(e));
  },
  async show(t){
    if (WLM.compose && t !== 'mail' && !(await WLM.leaveCompose(true))) return;
    this.tab = t; $$('#wlTabs .tab').forEach(b => { const on = b.dataset.wltab === t; b.classList.toggle('on', on); b.setAttribute('aria-selected', String(on)); });
    $('section[data-page=winlink] .wlwrap').hidden = t !== 'mail'; $('#wlDirect').hidden = t === 'mail'; if (t === 'mail') { if (WLM.mode === 'sess') WLM.showSess(); return; }
    $('#wlDirect').innerHTML = '<div class="fempty">Loading…</div>'; await this.load();
  },
  on(){ return WLM.on() && this.tab !== 'mail'; },
  async load(){ try { this.d = await WLM.call('direct'); } catch(e){ $('#wlDirect').innerHTML = `<div class="fempty">${esc(e.message)}</div>`; return; } this.render(); },
  radio(id){ return ((this.d || {}).radios || []).find(r => r.id === id); },
  // who's picked: a station called before, a linked CommsUnit, or a typed callsign
  people(){ const d = this.d, l = d.linked.map(x => ({k:'l:' + x.id, n:x.name, s:'Linked CommsUnit', link:x})); return l.concat(d.list.map(x => ({k:'c:' + x.call, n:x.call, s:(x.ok ? 'Last called ' : 'Tried ') + WLM.when(x.at) + (x.mhz ? ', ' + (+x.mhz).toFixed(3) + ' MHz' : ''), c:x}))).concat([{k:'new', n:'Another…', s:'Type a callsign'}]); },
  cur(){ const p = this.people(); return p.find(x => x.k === this.who) || p[0]; },
  pick(k){ this.who = k; this.force = false; const c = this.cur(), r = c.c && this.radio(c.c.path) ? c.c.path : (this.radio(this.rd) || this.d.radios.find(x => x.ready !== false) || this.d.radios[0] || {}).id || ''; this.rd = r; this.fq = c.c && c.c.mhz ? String(c.c.mhz) : ''; },
  call(){ const c = this.cur(); return c.c ? c.n : c.link ? (c.link.addr || [])[0] || '' : this.cs; },
  waiting(){ const c = this.cur(), a = c.link ? c.link.addr.map(x => x.toUpperCase()) : [this.call().split('-')[0].toUpperCase()]; return this.d.waiting.filter(m => a.includes(m.to)); },
  why(){ const r = this.radio(this.rd); if (!/^[A-Z0-9]{3,7}(-\d{1,2})?$/.test(this.call())) return 'Type a callsign, like W7ABC or W7ABC-7.'; if (!r) return 'No radio is set up for Winlink. Add one under Configuration, Radios and feeds.'; if (r.ready === false) return r.name + ' isn\'t ready' + (r.note ? ': ' + r.note : '.'); if (this.fq && !(+this.fq > 1 && +this.fq < 3000)) return 'The frequency is in MHz, like 7.101.'; if (r.cat && !this.fq) return 'Type the frequency you agreed on.'; return ''; },
  render(){
    const p = $('#wlDirect'); if (!this.d || p.hidden) return; const dot = $('#wlLisDot'); if (dot) dot.hidden = !this.d.listen.on;
    if (p.contains(document.activeElement) && document.activeElement.matches('input,select') && p.dataset.tab === this.tab) { this.live(); return; }
    p.dataset.tab = this.tab; p.innerHTML = this.tab === 'call' ? this.callHtml() : this.listenHtml(); this.live();
  },
  size(n){ return n < 1024 ? n + ' bytes' : Math.round(n / 1024) + ' KB'; },
  callHtml(){
    if (this.who && this.who.startsWith('c:') && !this.d.list.some(x => 'c:' + x.call === this.who)) this.d.list.unshift({call:this.who.slice(2), path:this.rd, mhz:+this.fq || 0, at:Date.now(), ok:false});   // being called for the first time
    if (!this.who || !this.people().some(x => x.k === this.who)) this.pick(this.people()[0].k);
    const c = this.cur(), link = c.link && !this.force, r = this.radio(this.rd) || {}, name = c.k === 'new' ? 'this station' : c.n, hf = /^(varahf|ardop)$/.test(r.kind || '');
    return `<div class="wldgrid"><div class="panel"><h2>Call another station</h2><p class="hint" style="margin:-4px 0 12px">Straight to their radio, with no gateway and no internet. They have to be listening.</p>
      <div class="l">Station</div><div class="wldwho">${this.people().map(x => `<button type="button" data-wlwho="${esc(x.k)}" aria-pressed="${x.k === c.k}"><b>${esc(x.n)}</b><small>${esc(x.s)}</small></button>`).join('')}</div>
      ${c.k === 'new' ? `<div class="field" style="margin-top:12px"><label class="l" for="wldCs">Callsign</label><input id="wldCs" value="${esc(this.cs)}" maxlength="10" placeholder="W7ABC" style="max-width:220px"></div>` : ''}
      ${link ? `<p class="bzair">${esc(c.n)} is a linked CommsUnit, so the mail goes over the link into its Winlink Inbox. Nothing is transmitted.</p>`
        : `<div class="fields" style="margin-top:12px"><div class="field"><label class="l" for="wldRd">Radio</label><select id="wldRd">${this.d.radios.map(x => `<option value="${esc(x.id)}"${x.id === this.rd ? ' selected' : ''}>${esc(x.name)}${x.ready === false ? ' (not ready)' : ''}</option>`).join('') || '<option value="">None set up</option>'}</select></div>
          <div class="field"><label class="l" for="wldFq">Frequency, MHz</label><input id="wldFq" class="mono" inputmode="decimal" value="${esc(this.fq)}" placeholder="${hf ? '7.101' : '145.010'}"></div></div>
          <p class="hint" id="wldNote">${r.aprs ? 'This radio also does APRS. It goes back to the APRS frequency after the call.' : 'Agree on the frequency with them first. CommsUnit listens before it calls.'}${!r.cat && r.id ? ' Set the radio to it yourself: CommsUnit can\'t tune this one.' : ''}</p>`}
      <div class="row" style="margin-top:12px"><button class="btn primary" type="button" id="wldGo">${link ? 'Deliver over the link' : 'Call ' + esc(name)}</button><button class="btn danger" type="button" id="wldStop" hidden>Stop</button>${c.link ? `<button class="btn sm ghost" type="button" id="wldForce">${link ? 'Send by radio anyway' : 'Use the link'}</button>` : ''}<span class="small" id="wldWhy" role="status" style="color:var(--warn)"></span></div>
      <div id="wldLog" class="wldlog" role="log" aria-live="polite"></div></div>
      <div class="panel"><div id="wldMail"></div>
      <button class="btn sm" type="button" id="wldWrite" style="margin-top:12px">Write a message</button><p class="hint" style="margin-top:10px">A message can be marked <b>Send directly only</b>. Then it waits for this call and never goes out by a gateway or the internet. Only messages with this station as the one address are sent here.</p></div></div>`;
  },
  listenHtml(){
    const L = this.d.listen, rs = this.d.radios.filter(r => !r.aprs && !r.far && r.conn), id = this.lrd || (rs.some(r => r.id === L.path) ? L.path : (rs[0] || {}).id || ''), r = rs.find(x => x.id === id) || {}, hf = /^(varahf|varafm|ardop)$/.test(r.kind || ''), fq = this.lfq != null ? this.lfq : L.mhz ? String(L.mhz) : '', h = this.lh != null ? this.lh : String(L.hours);
    this.lrd = id;
    return `<div class="wldgrid"><div class="panel"><div class="row" style="justify-content:space-between;align-items:flex-start;flex-wrap:nowrap"><div><h2 style="margin:0 0 4px">Let other stations connect to me</h2><p class="hint" style="margin:0">They can leave mail for you and pick up what you have for them.</p></div><button class="wlsw" type="button" role="switch" id="wllOn" aria-checked="${!!L.on}" aria-label="Let other stations connect to me"><i></i></button></div>
      <div class="fields" style="margin-top:14px"><div class="field"><label class="l" for="wllRd">Radio</label><select id="wllRd"${L.on ? ' disabled' : ''}>${rs.map(x => `<option value="${esc(x.id)}"${x.id === id ? ' selected' : ''}>${esc(x.name)}${x.ready === false ? ' (not ready)' : ''}</option>`).join('') || '<option value="">None that can do this</option>'}</select></div>
        <div class="field"><label class="l" for="wllFq">Frequency, MHz</label><input id="wllFq" class="mono" inputmode="decimal" value="${esc(fq)}" placeholder="${/hf|ardop/.test(r.kind || '') ? '7.101' : '145.010'}"${L.on ? ' disabled' : ''}></div>
        <div class="field"><label class="l" for="wllH">Turn off by itself</label><select id="wllH"${L.on ? ' disabled' : ''}>${[['4', 'After 4 hours'], ['12', 'After 12 hours'], ['0', 'Never']].map(([v, t]) => `<option value="${v}"${v === h ? ' selected' : ''}>${t}</option>`).join('')}</select></div></div>
      <p class="hint">${!rs.length ? 'Needs a radio at this computer that\'s set up for Winlink, other than the APRS radio, which has to stay on its own frequency.' : hf ? 'The modem stays open and keeps the radio while you listen, so WSJT-X and other programs can\'t use it until you turn this off.' : 'This radio stays on this frequency while you listen.'}${r.id && !r.cat ? ' Set the radio to the frequency yourself: CommsUnit can\'t tune this one.' : ''}</p>
      <p class="bzair" id="wllSay" role="status"></p><p class="hint">Your station transmits to answer a call. You're the control operator while this is on, so stay where you can stop it. Only the operator at this computer can turn it on, and it turns off when they sign out. It pauses during your own Winlink sessions.</p></div>
      <div class="panel"><h2>Who connected</h2><div id="wllCalls"></div></div></div>`;
  },
  live(){
    if (this.tab === 'call') {
      const s = WLM.st || {}, c = this.cur(), link = c.link && !this.force, busy = !!s.busy, w = link ? (this.waiting().length ? '' : 'Nothing in the Outbox for ' + c.n + '.') : this.why(); const g = $('#wldGo'); if (!g) return;
      g.disabled = busy || !!w || this.sending; if (!link) g.textContent = 'Call ' + (this.call() || 'this station'); $('#wldStop').hidden = !busy; $('#wldWhy').textContent = busy ? '' : w;
      const m = this.waiting(), h = `<h2>Goes to ${esc(c.k === 'new' ? this.cs || 'this station' : c.n)}</h2>` + (m.map(x => `<div class="strow"><div><b>${esc(x.subject || '(no subject)')}</b><span>${this.size(x.size)}${x.direct ? ' · Directly only' : ''}</span></div></div>`).join('') || `<p class="muted">No messages for this station. ${link ? '' : 'You can still call to pick up theirs.'}</p>`), wm = $('#wldMail'); if (wm._h !== h) { wm._h = h; wm.innerHTML = h; }
      if (this.ran && !link) { const L = (s.sessLog || []).filter(l => /^(me|pat|ok|err)$/.test(l.k)); $('#wldLog').innerHTML = L.map(l => `<div class="${l.k}"><span class="mono">${new Date(l.t).toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'})}</span><span>${esc(l.x)}</span></div>`).join(''); }
      else $('#wldLog').innerHTML = (this.said || []).map(l => `<div class="${l[2] || ''}"><span class="mono">${l[0]}</span><span>${esc(l[1])}</span></div>`).join('');
    } else if (this.tab === 'listen' && $('#wllSay')) {
      const L = this.d.listen, left = L.until ? ' Turns off at ' + new Date(L.until).toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}) + '.' : '';
      $('#wllSay').textContent = !L.on ? 'Off. Nobody can connect.' : L.talking ? L.talking + ' is connected now.' : L.up ? 'Listening' + (L.mhz ? ' on ' + (+L.mhz).toFixed(3) + ' MHz' : '') + ' as ' + L.as + '.' + left : 'Not listening yet. ' + L.why;
      $('#wllCalls').innerHTML = (L.calls || []).map(c => `<div class="strow${c.bad ? ' bad' : ''}"><div><b>${esc(c.who)}</b><span>${esc(WLM.when(c.at))}: ${esc(c.text)}</span></div></div>`).join('') || '<p class="muted">Nobody yet.</p>';
    }
  },
  input(e){
    const t = e.target; if (t.id === 'wldCs') { const m = t.value.toUpperCase().replace(/[^A-Z0-9-]/g, ''); if (m !== t.value) t.value = m; this.cs = m; } else if (t.id === 'wldFq') this.fq = t.value.trim().replace(',', '.'); else if (t.id === 'wllFq') this.lfq = t.value.trim().replace(',', '.'); else if (t.id === 'wllH') this.lh = t.value;
    else if (t.id === 'wldRd' && e.type === 'change') { this.rd = t.value; t.blur(); this.render(); return; } else if (t.id === 'wllRd' && e.type === 'change') { this.lrd = t.value; t.blur(); this.render(); return; } this.live();
  },
  now(){ return new Date().toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}); },
  async click(e){
    const b = e.target.closest('button'); if (!b) return;
    if (b.dataset.wlwho) { this.pick(b.dataset.wlwho); this.ran = false; this.said = []; this.render(); if (b.dataset.wlwho === 'new') $('#wldCs').focus(); else { const n = $(`[data-wlwho="${CSS.escape(b.dataset.wlwho)}"]`); if (n) n.focus(); } return; }
    if (b.id === 'wldForce') { this.force = !this.force; if (this.force) { const c = this.cur(), old = this.d.list.find(x => x.call === this.call()); if (old && this.radio(old.path)) { this.rd = old.path; this.fq = old.mhz ? String(old.mhz) : ''; } } this.render(); return; }
    if (b.id === 'wldWrite') { const to = this.call().split('-')[0]; await this.show('mail'); WLM.startCompose({to, subject:'', body:'', direct:!(this.cur().link && !this.force)}); return; }
    if (b.id === 'wldStop') { b.disabled = true; try { await WLM.call('stop'); } catch(x){ toast(x.message, true); } b.disabled = false; return; }
    if (b.id === 'wldGo') {
      const c = this.cur();
      if (c.link && !this.force) { this.ran = false; this.sending = true; this.said = [[this.now(), 'Sending over the link']]; this.live(); try { const r = await WLM.call('linkMail', {station:c.link.id}); this.said.push([this.now(), 'Delivered ' + r.sent + ' message' + (r.sent === 1 ? '' : 's') + ' to ' + c.n + ', in its Winlink Inbox', 'ok']); } catch(x){ this.said.push([this.now(), x.message, 'err']); } this.sending = false; await this.load(); WLM.load(); return; }
      const r = this.radio(this.rd), k = r.kind === 'packet' ? 'ax25' : r.kind, url = k + ':///' + this.call() + (this.fq ? '?freq=' + +(+this.fq * 1000).toFixed(3) : '');
      try { const x = await WLM.call('connect', {path:this.rd, url, gw:this.call(), direct:true}); if (x && x.busy) { toast('A session is already running.'); return; } this.ran = true; if (WLM.st) { WLM.st.sessLog = []; WLM.st.busy = true; } this.who = 'c:' + this.call(); if (!this.d.list.some(y => y.call === this.call())) this.d.list.unshift({call:this.call(), path:this.rd, mhz:+this.fq || 0, at:Date.now(), ok:false}); this.render(); } catch(x){ toast(x.message, true); }
      return;
    }
    if (b.id === 'wllOn') {
      const L = this.d.listen; b.disabled = true;
      try { this.d.listen = await WLM.call('listen', L.on ? {on:false} : {on:true, path:this.lrd, mhz:+this.lfq || (this.lfq == null ? L.mhz : 0) || 0, hours:+(this.lh != null ? this.lh : L.hours)}); this.lfq = this.lh = null; b.blur(); this.render(); setTimeout(() => this.load(), 2500); } catch(x){ toast(x.message, true); } b.disabled = false;
    }
  },
  event(){ clearTimeout(this.t); this.t = setTimeout(() => { if (this.on()) this.load(); else if (WLM.st && WLM.st.listen) $('#wlLisDot').hidden = !WLM.st.listen.on; }, 300); }
};
document.addEventListener('click', e => { const r = e.target.closest('[data-wlroute]'); if (r) WLM.route(r.dataset.wlroute); const w = e.target.closest('[data-wlway]'); if (w) WLM.way(w); });
WLD.init(); setInterval(() => { if (WLD.on()) WLD.live(); }, 1000); setInterval(() => { if (WLD.on() && !document.hidden && !WLD.sending) WLD.load(); }, 10000);
