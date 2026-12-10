// The board shared by every version of the app; each page calls start() with its two stations.
// Versioned URLs: bump ?v= whenever a file changes, so a browser never pairs a page with a
// stale cached copy (GitHub Pages caches for 10 minutes).
import { FEEDS, decodeFeed, nextTrains, station } from './gtfs.js?v=4';
import { STATIONS } from './stations.js?v=3';

/**
 * cfg.stations: [{ title, routes, stop, via? }]: trains at `stop`, only those later calling at `via`.
 *   Trains come from every feed in FEEDS, so rerouted trains (e.g. an E on the 6 Av line) show up too.
 *   routes: the station's usual lines, for its sign; any other line with a train shown is added.
 * cfg.heading / cfg.sub: the header ("Uptown" / "to Lex/63 St" by default; sub: null for none).
 * cfg.show: trains shown per station (default 4).
 */
export function start(cfg) {
  const heading = cfg.heading ?? 'Uptown';
  const sub = cfg.sub === undefined ? 'to Lex/63 St' : cfg.sub;
  const show = cfg.show ?? 4;
  const header = (tag) => `<${tag}>${esc(heading)}${sub ? ` <small class="via">${esc(sub)}</small>` : ''}</${tag}>`;
  window.appStarted = true;

  const $ = (id) => document.getElementById(id);
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
  const clock = (t) => new Date(t * 1000).toLocaleTimeString('en-US',
    { hour: 'numeric', minute: '2-digit', timeZone: 'America/New_York' });
  // Platform-sign short forms for destinations too long for a phone row.
  const SHORT = { D43: 'Coney Island', M01: 'Middle Village', G05: 'Jamaica Center' };
  const name = (stopId) => SHORT[station(stopId)] ?? STATIONS[station(stopId)] ?? heading;
  const colour = (r = '') => 'BDFM'.includes(r) ? 'c-o' : 'NQRW'.includes(r) ? 'c-y' : 'ACE'.includes(r) ? 'c-b' : 'c-g';

  // ---- style toggle (remembered on this device) ----
  let style = 'screen';
  try { style = localStorage.getItem('uptown-style') || style; } catch {}
  function setStyle(s) {
    style = s === 'led' ? 'led' : 'screen';
    document.body.className = style;
    document.querySelector('meta[name=theme-color]').content = style === 'led' ? '#1a1a1a' : '#0d0d0d';
    for (const b of document.querySelectorAll('.toggle button')) b.setAttribute('aria-pressed', b.dataset.style === style);
    try { localStorage.setItem('uptown-style', style); } catch {}
    render();
  }
  document.querySelector('.toggle').addEventListener('click', (e) => {
    const b = e.target.closest('button'); if (b) setStyle(b.dataset.style);
  });

  // ---- data ----
  async function getFeed(feed) {
    // Direct from the MTA (it allows browser requests); fall back to server.js's proxy if that fails.
    let lastErr;
    for (const url of [FEEDS[feed], new URL(`./feed/${feed}`, import.meta.url)]) { // proxy path is next to board.js
      try {
        const res = await fetch(url, { cache: 'no-store' });
        if (!res.ok) throw new Error(`${res.status} from ${url}`);
        return decodeFeed(await res.arrayBuffer());
      } catch (e) { lastErr = e; }
    }
    throw lastErr;
  }

  // A few extra trains are kept so the board stays full as trains leave between downloads.
  let data = null, error = null;

  function sections() {
    const now = Date.now() / 1000;
    const upcoming = (list) => (list ?? []).filter((t) => t.time >= now - 30).slice(0, show)
      .map((t) => ({ ...t, mins: Math.max(0, Math.floor((t.time - now) / 60)) }));
    return cfg.stations.map((s, i) => ({ title: s.title, routes: s.routes, trains: upcoming(data?.trains[i]) }));
  }

  const emptyText = () => data ? 'No trains scheduled right now' : (error ? 'No data' : 'Loading…');

  function renderLed(secs, nowClock) {
    return `<div class="top">${header('span')}<span class="time">${nowClock}</span></div>` +
      secs.map((s) => `
        <div class="label">${esc(s.title)}</div>
        <div class="board">
          ${s.trains.length ? s.trains.map((t, i) => `
            <div class="row">${i + 1}. <span class="bul">${esc(t.routeId)}</span>
              <span class="dest">${esc(name(t.destStopId))}</span>
              <span class="min${t.mins === 0 ? ' now' : ''}">${t.mins === 0 ? 'Now' : `${t.mins} min`}</span></div>`).join('')
            : `<div class="empty">${emptyText()}</div>`}
        </div>`).join('');
  }

  function renderScreen(secs, nowClock) {
    return `<div class="top">${header('h1')}<span class="time">${nowClock}</span></div>` +
      secs.map((s) => {
        const routes = [...new Set([...s.routes, ...s.trains.map((t) => t.routeId)])].sort();
        return `<div class="panel">
          <div class="sign">${routes.map((r) => `<span class="bul s ${colour(r)}">${esc(r)}</span>`).join('')}
            <span class="st">${esc(s.title)}</span></div>
          ${s.trains.length ? s.trains.map((t) => `
            <div class="row"><div class="bul ${colour(t.routeId)}">${esc(t.routeId)}</div>
              <div class="dest"><b>${esc(name(t.destStopId))}</b><span>${esc(clock(t.time))}</span></div>
              ${t.mins === 0 ? '<div class="m arr"><b>Now</b><span>Arriving</span></div>'
                             : `<div class="m"><b>${t.mins}</b><span>min</span></div>`}</div>`).join('')
            : `<div class="row empty">${emptyText()}</div>`}
        </div>`;
      }).join('');
  }

  function render() {
    $('board').innerHTML = (style === 'led' ? renderLed : renderScreen)(sections(), clock(Date.now() / 1000));
    const status = $('status');
    if (error) {
      status.className = 'err';
      status.textContent = `Couldn't update (${error})`;
    } else if (data) {
      const age = Math.round(Date.now() / 1000 - data.fetchedAt);
      status.className = '';
      status.textContent = `Updated ${age < 5 ? 'just now' : `${age} s ago`}` +
        (data.missing.length ? ` · ${data.missing.join(', ')} lines unavailable` : '');
    }
  }

  async function load() {
    try {
      // One feed failing shouldn't blank the board: show what loaded and say which lines are missing.
      const names = Object.keys(FEEDS);
      const got = await Promise.allSettled(names.map(getFeed));
      const feeds = got.filter((r) => r.status === 'fulfilled').map((r) => r.value);
      if (!feeds.length) throw got[0].reason;
      const now = Date.now() / 1000;
      data = {
        trains: cfg.stations.map((s) => feeds
          .flatMap((f) => nextTrains(f, s.stop, { viaStopId: s.via ?? null, now, count: show + 4 }))
          .sort((a, b) => a.time - b.time)),
        missing: names.filter((_, i) => got[i].status === 'rejected').map((n) => n.toUpperCase()),
        fetchedAt: now,
      };
      error = null;
    } catch (e) {
      error = e.message;
    }
    render();
  }

  setStyle(style);
  load();
  setInterval(load, 30000);  // fresh predictions every 30 s
  setInterval(render, 5000); // keep the countdown and clock ticking
  document.addEventListener('visibilitychange', () => { if (!document.hidden) load(); });
}
