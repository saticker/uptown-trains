# Uptown trains

A small page that shows:

- **57 St & 6 Av:** the next 4 uptown trains (stop `B10N`; currently M trains, which took over this stop from the F). Any line that stops there is shown.
- **57 St & 7 Av:** the next 4 uptown trains that also stop at **Lexington Av/63 St** (stop `R14N`, then `B08N`). In practice these are Q trains, plus the rush-hour N trains that run up Second Ave. N, R and W trains heading to Queens are left out.

Each train shows its route, destination, minutes away and clock time. There are two display styles, switched with the small LED / Screen control at the bottom; the choice is remembered on each device:

- **LED:** amber dot-matrix boards, like the older platform countdown clocks.
- **Screen:** white text and coloured route bullets on dark panels, like the newer platform screens.

## Uptown Trains-42

A second version of the board, for **42 St–Bryant Pk** (stop `D16N`) and **Times Sq–42 St** (stop `R16N`), at `/42/` (`42/index.html`). Both stations show only trains that go on to stop at Lexington Av/63 St (`B08N`): the M (and any F running via 63 St) from Bryant Park, and the Q from Times Square. It has its own Home Screen name ("Uptown 42") and icon.

## Downtown trains

A web-only board at `/downtown/` (`downtown/index.html`): the next 6 downtown trains from **Lexington Av/63 St** (stop `B08S`), merging both feeds, so it shows the M (and any F) and the Q (and any N). Home Screen name "Downtown", with a down-arrow icon.

All the pages are thin shells over the shared `board.js` and `board.css`; each passes its stations (and, for Downtown, its heading and train count) to `start()`. The Windows tray app has a 42 version too, `UptownTrains42.exe` (see below).

Destination names come from `stations.js`, generated from the `stops.txt` file in the MTA's static GTFS data. The data refreshes every 30 s from the MTA's free real-time GTFS feeds, which need no API key. Every station reads three feeds (A/C/E, B/D/F/M and N/Q/R/W), because a rerouted train shows up only in its own line's feed: an E running on the 6 Av line, for example, appears at 57 St only via the A/C/E feed. If one feed can't be downloaded, the board shows the rest and says which lines are missing.

## Run it

```bash
node server.js     # then open http://localhost:8080
```

The MTA feeds send `Access-Control-Allow-Origin: *`, so the browser can load them directly. That means `index.html` also works from any static host (GitHub Pages, Netlify, etc.) with no server. `server.js` is only a convenience for local use. If a direct request ever fails, the page falls back to its `/feed/...` proxy.

`node gtfs.test.js` checks the decoder and the filters against a hand-built feed.

## Windows tray app

There are two builds of the same code (`tray/Variant.cs` holds what differs): `UptownTrains.exe` for 57 St (`tray/UptownTrains.csproj`, releases `tray-v…`) and `UptownTrains42.exe` for 42 St (`tray42/UptownTrains42.csproj`, releases `tray42-v…`). They keep separate settings and startup entries, so both can run at once.

`tray/` holds a small Windows app, written in C# for .NET Framework 4.8 (built into Windows 10 and 11), that puts two icons next to the clock:

- **Orange:** minutes to the next M at 57 St–6 Av.
- **Yellow:** minutes to the next Lex/63 St train at 57 St–7 Av.
- **0** means the train is arriving; **–** means no data yet, or no train scheduled.
- **The train after:** when a station's next train is 5 minutes away or less, a second icon of the same colour appears beside it with the train after. You can change the cutoff (3, 5, 7 or 10 minutes, Always or Never) from the right-click menu. Windows 11 may put this extra icon in the hidden-icons area the first time; turn it on under Settings > Personalization > Taskbar > Other system tray icons.

Hover over an icon for both stations' next two trains. Click one for a pop-up board with the next four trains at each station, which has Screen and LED styles. Right-click for options:

- Open full board
- Refresh now
- Pop-up style
- Show the train after
- Show or hide each station's icons
- Start with Windows

On Windows 11 the icons pin themselves to the taskbar (rather than the ^ overflow) the first time each appears; hide one in Settings → Personalization → Taskbar and it stays hidden.
- Quit

**Install:** download `UptownTrains.exe` (under 100 KB) from the [latest release](https://github.com/saticker/uptown-trains/releases/latest) and run it; there's nothing to install. It's unsigned, so Windows may say it "protected your PC": choose **More info**, then **Run anyway**. Settings are kept in `%APPDATA%\UptownTrains\settings.txt`.

**Build:** every push to `main` that changes `tray/` makes GitHub Actions (`.github/workflows/tray.yml`) build and self-test the app on Windows. It then attaches the `.exe` to the release named after `tray/VERSION` (for example `tray-v2.0.0`); bump that file for a new release.

The build downloads the DotGothic16 LED font, released under the SIL Open Font License, and trims it to the characters the app uses. To build locally, run `dotnet build tray/UptownTrains.csproj -c Release`; it works on Linux too, and without `tray/fonts/led.ttf` the LED style falls back to Consolas.

`UptownTrains.exe --selftest <folder> [--live] [--check-led-font]` checks the decoder and drawing and writes sample images to `<folder>`.
