# Uptown trains

A small page that shows:

- **57 St & 6 Av:** the next 2 uptown trains (stop `B10N`, F line).
- **57 St & 7 Av:** the next 2 uptown trains that also stop at **Lexington Av/63 St** (stop `R14N`, then `B08N`). In practice these are Q trains, plus the rush-hour N trains that run up Second Ave. N, R and W trains heading to Queens are left out.

Each train shows its route, minutes away and clock time. For 7 Av it also shows when the train reaches Lex/63 St. The data refreshes every 30 s from the MTA's free real-time GTFS feeds, which need no API key.

## Run it

```bash
node server.js     # then open http://localhost:8080
```

You can also open `index.html` from any static host, such as GitHub Pages. The page tries the MTA feed directly first. If the browser blocks that (CORS), it falls back to the `/feed/...` proxy that `server.js` provides.

`node gtfs.test.js` checks the decoder and the filters against a hand-built feed.
