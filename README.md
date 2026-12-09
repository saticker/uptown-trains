# Uptown trains

A small page that shows:

- **57 St & 6 Av:** the next 2 uptown trains (stop `B10N`; currently M trains, which took over this stop from the F). Any line that stops there is shown.
- **57 St & 7 Av:** the next 2 uptown trains that also stop at **Lexington Av/63 St** (stop `R14N`, then `B08N`). In practice these are Q trains, plus the rush-hour N trains that run up Second Ave. N, R and W trains heading to Queens are left out.

Each train shows its route, destination, minutes away and clock time. There are two display styles, switched with the small LED / Screen control at the bottom; the choice is remembered on each device:

- **LED:** amber dot-matrix boards, like the older platform countdown clocks.
- **Screen:** white text and coloured route bullets on dark panels, like the newer platform screens.

Destination names come from `stations.js`, generated from the `stops.txt` file in the MTA's static GTFS data. For 7 Av it also shows when the train reaches Lex/63 St. The data refreshes every 30 s from the MTA's free real-time GTFS feeds, which need no API key.

## Run it

```bash
node server.js     # then open http://localhost:8080
```

The MTA feeds send `Access-Control-Allow-Origin: *`, so the browser can load them directly. That means `index.html` also works from any static host (GitHub Pages, Netlify, etc.) with no server. `server.js` is only a convenience for local use. If a direct request ever fails, the page falls back to its `/feed/...` proxy.

`node gtfs.test.js` checks the decoder and the filters against a hand-built feed.
