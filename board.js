// The board shared by every version of the app; each page calls start() with its two stations.
// Versioned URLs: bump ?v= whenever a file changes, so a browser never pairs a page with a
// stale cached copy (GitHub Pages caches for 10 minutes).
import { FEEDS, decodeFeed, nextTrains, station } from './gtfs.js?v=3';
import { STATIONS } from './stations.js?v=3';

/** cfg.stations: [{ title, routes, feed: 'bdfm' | 'nqrw', stop, via? }] — trains at `stop`, only those later calling at `via`. */
export function start(cfg) {
  window.appStarted = true;

  const $ = (id) => document.getElementById(id);
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
  const clock = (t) => new Date(t * 1000).toLocaleTimeString('en-US',
    { hour: 'numeric', minute: '2-digit', timeZone: 'America/New_York' });
  const name = (stopId) => STATIONS[station(stopId)] ?? 'Uptown';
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
    const upcoming = (list) => (list ?? []).filter((t) => t.time >= now - 30).slice(0, 4)
      .map((t) => ({ ...t, mins: Math.max(0, Math.floor((t.time - now) / 60)) }));
    return cfg.stations.map((s, i) => ({ title: s.title, routes: s.routes, trains: upcoming(data?.trains[i]) }));
  }

  const emptyText = () => data ? 'No trains scheduled right now' : (error ? 'No data' : 'Loading…');

  function renderLed(secs, nowClock) {
    return `<div class="top"><span>Uptown <small class="via">to Lex/63 St</small></span><span class="time">${nowClock}</span></div>` +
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
    return `<div class="top"><h1>Uptown <small class="via">to Lex/63 St</small></h1><span class="time">${nowClock}</span></div>` +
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
      status.textContent = `Updated ${age < 5 ? 'just now' : `${age} s ago`}`;
    }
  }

  async function load() {
    try {
      const names = [...new Set(cfg.stations.map((s) => s.feed))];
      const feeds = Object.fromEntries(await Promise.all(names.map(async (f) => [f, await getFeed(f)])));
      const now = Date.now() / 1000;
      data = {
        trains: cfg.stations.map((s) => nextTrains(feeds[s.feed], s.stop, { viaStopId: s.via ?? null, now, count: 8 })),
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
