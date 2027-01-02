// ---- 3.97.0: the card of anything on the map. Its name, what it is, what it says and when it was last heard; three buttons; then Events, Actions and
// Details, each rolled up with a few words of what's in it. What's left open is remembered for each kind of thing, on this computer.
const CARDS = {
  open:(() => { try { return JSON.parse(localStorage.getItem('dws.cards') || '{}') || {}; } catch(e){ return {}; } })(),
  kind(e){ return e.ac ? 'ac' : e.ship ? 'sh' : e.drone ? 'dr' : e.aton ? 'at' : e.obj ? 'obj' : e.wx ? 'wx' : 'st'; },
  isOpen(kind, part){ const o = this.open[kind + ':' + part]; return o == null ? part === 'det' && (kind === 'dr' || kind === 'at') : !!o; },   // a drone's and a buoy's facts are what they're opened for
  // The three that stay: follow it, what's done most with this kind of thing, and its history
  split(actions){
    const all = actions.match(/<a [\s\S]*?<\/a>/g) || [], take = (...keys) => { for (const k of keys) { const i = all.findIndex(a => a.includes('data-' + k + '=')); if (i >= 0) return all.splice(i, 1)[0]; } return ''; };
    const main = [take('follow'), take('fedit', 'acsend', 'msgto', 'hlk', 'track'), take('hist', 'focus')].filter(Boolean), bad = [take('objkill', 'fremove')].filter(Boolean).map(a => a.replace('class="pp-b"', 'class="pp-b bad"'));
    return {main, rest:all.concat(bad)};
  },
  roll(kind, part, name, few, body){ return body ? `<details class="pp-r" data-ppr="${kind}:${part}"${this.isOpen(kind, part) ? ' open' : ''}><summary><b>${name}</b><span>${few}</span></summary><div class="pp-rb">${body}</div></details>` : ''; },
  html(e, c, o){
    const k = this.kind(e), a = this.split(c.actions), on = e.layer ? [] : EVT.of(EVT.norm(e.key));
    return `<div class="pp"><div class="pp-h"><span class="pp-i">${c.icon}</span><div class="pp-hd"><div class="pp-t">${c.title}${c.badge ? ` <span class="pp-badge ${c.badge[1]}">${c.badge[0]}</span>` : ''}</div>${c.sub ? `<div class="pp-s">${c.sub}</div>` : ''}</div></div>`
      + HL.banner(e.key) + (o.top || '') + `<div class="pp-top">${o.note ? `<div class="pp-c">${o.note}</div>` : ''}${o.say ? `<div class="pp-say">${o.say}</div>` : ''}${LH.html(e)}${c.dist && !e.approx ? `<span class="pp-u">${c.dist}</span>` : ''}</div>`
      + `<div class="pp-a main">${a.main.join('')}</div>`
      + (e.layer ? '' : this.roll(k, 'ev', 'Events', on.length ? on.map(x => `<i style="background:${esc(x.color)}"></i>${esc(x.name)}`).join(' ') : 'None', EVT.ticks(e.key)))
      + this.roll(k, 'act', 'Actions', a.rest.length + ' more', a.rest.length ? `<div class="pp-a more">${a.rest.join('')}</div>` : '')
      + this.roll(k, 'det', 'Details', o.det || '', (c.rows ? `<dl class="pp-g">${c.rows}</dl>` : '') + (c.muted ? `<div class="pp-m">${c.muted}</div>` : '')) + '</div>';
  }
};
// Opened or closed by hand: remembered, and the window fits itself again. Drawing a card that was left open says "toggle" too, and changes nothing.
document.addEventListener('toggle', ev => {
  const d = ev.target; if (!d.dataset || !d.dataset.ppr) return; const [kind, part] = d.dataset.ppr.split(':'); if (CARDS.isOpen(kind, part) === d.open) return;
  CARDS.open[d.dataset.ppr] = d.open ? 1 : 0; try { localStorage.setItem('dws.cards', JSON.stringify(CARDS.open)); } catch(e){ QUIET(e); }
  const p = MAP.map && MAP.map._popup; if (!p || !p._contentNode || !p._contentNode.contains(d)) return;
  const k = Object.keys(MAP.marks).find(x => MAP.marks[x].getPopup && MAP.marks[x].getPopup() === p); if (k && MAP.ents[k]) p._content = MAP.popup(MAP.ents[k]);   // drawn again later, it stays this way
  p._updateLayout(); p._updatePosition(); p._adjustPan();
}, true);
