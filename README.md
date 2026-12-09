# Uptown trains

A small page that shows:

- **57 St & 6 Av:** the next 2 uptown trains (stop `B10N`; currently M trains, which took over this stop from the F). Any line that stops there is shown.
- **57 St & 7 Av:** the next 2 uptown trains that also stop at **Lexington Av/63 St** (stop `R14N`, then `B08N`). In practice these are Q trains, plus the rush-hour N trains that run up Second Ave. N, R and W trains heading to Queens are left out.

Each train shows its route, destination, minutes away and clock time. There are two display styles, switched with the small LED / Screen control at the bottom; the choice is remembered on each device:

- **LED:** amber dot-matrix boards, like the older platform countdown clocks.
- **Screen:** white text and coloured route bullets on dark panels, like the newer platform screens.

Destination names come from `stations.js`, generated from the `stops.txt` file in the MTA's static GTFS data. The data refreshes every 30 s from the MTA's free real-time GTFS feeds, which need no API key.

## Run it

```bash
node server.js     # then open http://localhost:8080
```

The MTA feeds send `Access-Control-Allow-Origin: *`, so the browser can load them directly. That means `index.html` also works from any static host (GitHub Pages, Netlify, etc.) with no server. `server.js` is only a convenience for local use. If a direct request ever fails, the page falls back to its `/feed/...` proxy.

`node gtfs.test.js` checks the decoder and the filters against a hand-built feed.

## Windows tray app

`tray/` holds a small Windows app that puts two icons next to the clock:

- **Orange:** minutes to the next M at 57 St–6 Av.
- **Yellow:** minutes to the next Lex/63 St train at 57 St–7 Av.
- **0** means the train is arriving; **–** means no data yet, or no train scheduled.

Hover over an icon for both stations' next two trains. Click one for a pop-up board, which has Screen and LED styles. Right-click for options:

- Open full board
- Refresh now
- Pop-up style
- Show or hide each icon
- Start with Windows
- Quit

**Install:** download `UptownTrains.exe` from the [latest release](https://github.com/saticker/uptown-trains/releases/latest) and run it. It's unsigned, so Windows may say it "protected your PC": choose **More info**, then **Run anyway**. Settings are kept in `%APPDATA%\UptownTrains\settings.json`.

**Build:** every push to `main` that changes `tray/` makes GitHub Actions (`.github/workflows/tray.yml`) test and build the `.exe` on Windows. It then attaches the `.exe` to the release named after `tray/VERSION` (for example `tray-v1.0.0`); bump that file for a new release. It downloads the DotGothic16 LED font, released under the SIL Open Font License, during the build. To run from source on Windows:

```bash
pip install -r tray/requirements.txt
python tray/uptown_tray.py
```

`python tray/test_tray.py` checks the decoder and drawing code.
