/* ---- 3.77.0: this station's radios, shared with linked CommsUnits */
const LENDR = {
  st:null,
  async load(){ if (this.aprs === undefined) try { this.aprs = (await api('/api/aprsnet')).share; } catch(e){ QUIET(e); } try { this.on(await api('/api/lend')); } catch(e){ QUIET(e); } },
  on(s){ this.st = s; this.bar(); this.cards(); },
  bar(){
    let b = $('#lendBar'); if (!b) { $('#heldBar').insertAdjacentHTML('afterend', '<div class="note warn" id="lendBar" role="alert" hidden style="margin:0;border-radius:0"></div>'); b = $('#lendBar'); b.onclick = async e => { const x = e.target.closest('[data-lend]'); if (x) try { this.on(await api('/api/lend', {action:x.dataset.lend})); } catch(q){ toast(q.message, true); } }; }
    const l = this.st && this.st.loan; b.hidden = !l; if (!l) return; const what = `${l.who ? esc(l.who) + '. ' : ''}${esc(WLM.kindName(l.kind))} on ${esc(Number(l.mhz).toFixed(3))} MHz.`;
    b.innerHTML = l.state === 'asking' ? `<b>${esc(l.to)} wants to use your ${esc(l.radio)}.</b> ${what} <button class="btn sm primary" type="button" data-lend="allow">Allow</button> <button class="btn sm" type="button" data-lend="deny">Not now</button>` : `<b>${esc(l.to)} is using your ${esc(l.radio)}.</b> ${what} It goes back to you when they finish. <button class="btn sm danger" type="button" data-lend="stop">Stop it now</button>`;
  },
  // on each radio's card under Connections
  cards(){
    const ap = $('#connList .conn-card[data-conn="aprs"] .cc-acts'); if (ap && !ap.parentNode.querySelector('[data-aprslink]')) { ap.insertAdjacentHTML('beforebegin', `<label class="check small" style="margin:8px 0"><input type="checkbox" data-aprslink data-nosave${this.aprs === false ? '' : ' checked'}> Linked CommsUnits can send APRS messages and objects through this radio</label>`); }
    ((this.st || {}).radios || []).forEach(r => {
      const c = $(`#connList .conn-card[data-conn="${CSS.escape(r.conn)}"] .cc-acts`); if (!c) return; let s = c.parentNode.querySelector('[data-lshare]'); if (s && s === document.activeElement) return;   // it's above .cc-acts, not in it; being picked from: left alone
     
      if (!s) { c.insertAdjacentHTML('beforebegin', `<label class="small lshare" style="display:flex;align-items:center;gap:8px;margin:8px 0;flex-wrap:wrap">Share with linked CommsUnits, for Winlink <select data-lshare="${esc(r.conn)}" style="width:auto" data-nosave><option value="off">Off</option><option value="ask">Ask me each time</option><option value="on">Allow</option></select>${r.can ? '' : '<span class="muted">Needs a radio that CommsUnit can tune (CAT).</span>'}</label>`); s = c.parentNode.querySelector('[data-lshare]'); }
      s.value = r.share; s.disabled = !r.can;
    });
  }
};
const CONNR0 = CONN.render; CONN.render = function(){ CONNR0.call(this); LENDR.cards(); };
$('#connList').addEventListener('change', async e => { const ax = e.target.closest('[data-aprslink]'); if (ax) { try { LENDR.aprs = (await api('/api/aprsnet', {share:ax.checked})).share; toast(LENDR.aprs ? 'Shared with linked CommsUnits.' : 'Not shared.'); } catch(x){ toast(x.message, true); } return; } const s = e.target.closest('[data-lshare]'); if (!s) return; try { s.blur(); LENDR.on(await api('/api/lend', {action:'share', conn:s.dataset.lshare, share:s.value})); toast(s.value === 'off' ? 'Not shared.' : 'Shared with linked CommsUnits.'); } catch(x){ toast(x.message, true); LENDR.load(); } });
LENDR.load(); setInterval(() => { if (LINK.d && LINK.d.on) LENDR.load(); }, 30000);
