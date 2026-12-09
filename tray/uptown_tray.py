"""Uptown trains: a Windows tray app.

Two tray icons show the minutes to the next uptown train at 57 St-6 Av (orange) and the
next Lex/63 St train at 57 St-7 Av (yellow). Hover for a summary, click for a pop-up
board, right-click for options.
"""
import base64
import ctypes
import io
import json
import os
import queue
import sys
import threading
import time
import tkinter as tk
import webbrowser

import pystray

import gtfs
import render

APP = "UptownTrains"
BOARD_URL = "https://saticker.github.io/uptown-trains/"
REFRESH_S = 30
TICK_S = 5
IS_WIN = sys.platform == "win32"

SETTINGS_PATH = os.path.join(os.environ.get("APPDATA", os.path.expanduser("~")), APP, "settings.json")
DEFAULTS = {"style": "screen", "show_sixth": True, "show_seventh": True}


def load_settings():
    try:
        with open(SETTINGS_PATH, encoding="utf-8") as f:
            return {**DEFAULTS, **json.load(f)}
    except (OSError, ValueError):
        return dict(DEFAULTS)


def save_settings(s):
    try:
        os.makedirs(os.path.dirname(SETTINGS_PATH), exist_ok=True)
        with open(SETTINGS_PATH, "w", encoding="utf-8") as f:
            json.dump(s, f, indent=2)
    except OSError:
        pass


# ---------------------------------------------------------------- Start with Windows

RUN_KEY = r"Software\Microsoft\Windows\CurrentVersion\Run"


def _launch_command():
    if getattr(sys, "frozen", False):
        return f'"{sys.executable}"'
    pyw = os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
    return f'"{pyw if os.path.exists(pyw) else sys.executable}" "{os.path.abspath(__file__)}"'


def autostart_enabled():
    if not IS_WIN:
        return False
    import winreg
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY) as k:
            return bool(winreg.QueryValueEx(k, APP)[0])
    except OSError:
        return False


def set_autostart(on):
    if not IS_WIN:
        return
    import winreg
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY, 0, winreg.KEY_SET_VALUE) as k:
        if on:
            winreg.SetValueEx(k, APP, 0, winreg.REG_SZ, _launch_command())
        else:
            try:
                winreg.DeleteValue(k, APP)
            except OSError:
                pass


# ---------------------------------------------------------------- Windows helpers

def single_instance():
    """True if no other copy is running (named mutex)."""
    if not IS_WIN:
        return True
    ctypes.windll.kernel32.CreateMutexW(None, False, "Local\\UptownTrainsTray")
    return ctypes.windll.kernel32.GetLastError() != 183  # ERROR_ALREADY_EXISTS


def make_dpi_aware():
    if IS_WIN:
        try:
            ctypes.windll.shcore.SetProcessDpiAwareness(2)
        except (AttributeError, OSError):
            try:
                ctypes.windll.user32.SetProcessDPIAware()
            except (AttributeError, OSError):
                pass


def work_area(root):
    """(left, top, right, bottom) of the desktop minus the taskbar."""
    if IS_WIN:
        class RECT(ctypes.Structure):
            _fields_ = [("l", ctypes.c_long), ("t", ctypes.c_long), ("r", ctypes.c_long), ("b", ctypes.c_long)]
        rc = RECT()
        if ctypes.windll.user32.SystemParametersInfoW(0x30, 0, ctypes.byref(rc), 0):  # SPI_GETWORKAREA
            return rc.l, rc.t, rc.r, rc.b
    return 0, 0, root.winfo_screenwidth(), root.winfo_screenheight() - 48


# ---------------------------------------------------------------- app

class App:
    def __init__(self):
        self.settings = load_settings()
        with open(os.path.join(render.BASE_DIR, "stations.json"), encoding="utf-8") as f:
            self.names = json.load(f)
        self.data, self.error = None, None
        self.jobs = queue.Queue()          # work for the Tk thread
        self.wake = threading.Event()      # "refresh now"
        self.root = tk.Tk()
        self.root.withdraw()
        self.scale = max(1.0, self.root.winfo_fpixels("1i") / 96)
        self.popup, self.popup_hits, self.popup_shown_at = None, {}, 0
        self.icon_sigs = {}

        menu = pystray.Menu(
            pystray.MenuItem("Show board", lambda: self.post(self.toggle_popup), default=True, visible=False),
            pystray.MenuItem("Open full board", lambda: webbrowser.open(BOARD_URL)),
            pystray.MenuItem("Refresh now", lambda: self.wake.set()),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("Pop-up style", pystray.Menu(
                pystray.MenuItem("Screen", lambda: self.set_style("screen"),
                                 checked=lambda _: self.settings["style"] == "screen", radio=True),
                pystray.MenuItem("LED", lambda: self.set_style("led"),
                                 checked=lambda _: self.settings["style"] == "led", radio=True),
            )),
            pystray.MenuItem("Show 6 Av icon", lambda: self.toggle_icon("show_sixth"),
                             checked=lambda _: self.settings["show_sixth"],
                             enabled=lambda _: not self.settings["show_sixth"] or self.settings["show_seventh"]),
            pystray.MenuItem("Show 7 Av icon", lambda: self.toggle_icon("show_seventh"),
                             checked=lambda _: self.settings["show_seventh"],
                             enabled=lambda _: not self.settings["show_seventh"] or self.settings["show_sixth"]),
            pystray.MenuItem("Start with Windows", self.toggle_autostart,
                             checked=lambda _: autostart_enabled(), visible=IS_WIN),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("Quit", lambda: self.post(self.quit)),
        )
        self.icons = {
            "sixth": pystray.Icon("uptown-6av", self.icon_image("sixth"), "Uptown trains", menu),
            "seventh": pystray.Icon("uptown-7av", self.icon_image("seventh"), "Uptown trains", menu),
        }

    # -- threading: pystray callbacks run on its own thread; Tk work goes through this queue
    def post(self, fn):
        self.jobs.put(fn)

    def pump(self):
        while True:
            try:
                self.jobs.get_nowait()()
            except queue.Empty:
                break
        self.root.after(100, self.pump)

    # -- data
    def fetch_loop(self):
        while True:
            try:
                self.data, self.error = gtfs.load_all(), None
            except Exception as e:  # network errors, bad data
                self.error = str(e) or e.__class__.__name__
            self.post(self.refresh_views)
            self.wake.wait(REFRESH_S)
            self.wake.clear()

    def tick(self):
        self.refresh_views()
        self.root.after(TICK_S * 1000, self.tick)

    def next_train(self, key, now):
        trains = render.upcoming(self.data and self.data.get(key), now, 1)
        return trains[0] if trains else None

    def icon_signature(self, key):
        t = self.next_train(key, time.time())
        if t is None:
            return (None, bool(self.error or not self.data))
        return (t["route_id"], render.minutes(t["time"], time.time()))

    def icon_image(self, key):
        now = time.time()
        t = self.next_train(key, now)
        if t is None:
            colour, text = (render.ORANGE, "#ffffff") if key == "sixth" else (render.YELLOW, "#000000")
            if self.error or not self.data:
                colour, text = render.GREY, "#ffffff"
            return render.tray_icon(colour, text, "–")
        bg, fg = render.route_colours(t["route_id"])
        return render.tray_icon(bg, fg, render.minutes(t["time"], now))

    def tooltip(self):
        if self.error and not self.data:
            return "Uptown trains: couldn't update"
        if not self.data:
            return "Uptown trains: loading…"
        now = time.time()
        lines = []
        for title, key, _ in render.SECTIONS:
            ts = render.upcoming(self.data.get(key), now)
            parts = [f"{t['route_id']} {'now' if render.minutes(t['time'], now) == 0 else render.minutes(t['time'], now)}"
                     for t in ts]
            lines.append(f"{title}: " + (", ".join(parts) + " min" if parts else "no trains"))
        return "\n".join(lines)[:127]

    def status_text(self):
        if self.error:
            return "Couldn't update"
        if not self.data:
            return "Loading…"
        age = int(time.time() - self.data["fetched_at"])
        return "Updated just now" if age < 5 else f"Updated {age} s ago"

    def refresh_views(self):
        tip = self.tooltip()
        for key, icon in self.icons.items():
            sig = self.icon_signature(key)
            if self.icon_sigs.get(key) != sig:  # redraw only when the number or colour changes
                self.icon_sigs[key] = sig
                icon.icon = self.icon_image(key)
            if icon.title != tip:
                icon.title = tip
            want = bool(self.settings["show_" + key])
            if icon.visible != want:
                icon.visible = want
        if self.popup is not None:
            self.draw_popup()

    # -- pop-up
    def toggle_popup(self):
        # A click on the icon also takes focus from the pop-up (closing it); don't reopen at once.
        if self.popup is not None:
            self.close_popup()
        elif time.time() - self.popup_shown_at > 0.4:
            self.open_popup()

    def open_popup(self):
        p = tk.Toplevel(self.root)
        p.overrideredirect(True)
        p.attributes("-topmost", True)
        p.configure(bg="#000000")
        self.popup_label = tk.Label(p, bd=0, highlightthickness=0, cursor="arrow")
        self.popup_label.pack()
        self.popup_label.bind("<Button-1>", self.popup_click)
        self.popup_label.bind("<Motion>", self.popup_motion)
        p.bind("<Escape>", lambda e: self.close_popup())
        p.bind("<FocusOut>", lambda e: self.close_popup())
        self.popup = p
        self.draw_popup()
        p.deiconify()
        p.lift()
        p.focus_force()

    def draw_popup(self):
        img, self.popup_hits = render.board(self.data, self.settings["style"], self.status_text(),
                                            scale=self.scale, names=self.names)
        buf = io.BytesIO()
        img.save(buf, "PNG")
        self.popup_photo = tk.PhotoImage(data=base64.b64encode(buf.getvalue()))
        self.popup_label.configure(image=self.popup_photo)
        l, t, r, b = work_area(self.root)
        m = int(12 * self.scale)
        self.popup.geometry(f"{img.width}x{img.height}+{r - img.width - m}+{b - img.height - m}")

    def _hit(self, name, e):
        box = self.popup_hits.get(name)
        return box and box[0] <= e.x <= box[2] and box[1] <= e.y <= box[3]

    def popup_click(self, e):
        if self._hit("open", e):
            webbrowser.open(BOARD_URL)
            self.close_popup()

    def popup_motion(self, e):
        self.popup_label.configure(cursor="hand2" if self._hit("open", e) else "arrow")

    def close_popup(self):
        if self.popup is not None:
            self.popup.destroy()
            self.popup = None
            self.popup_shown_at = time.time()

    # -- menu actions
    def set_style(self, style):
        self.settings["style"] = style
        save_settings(self.settings)
        self.post(self.refresh_views)

    def toggle_icon(self, key):
        self.settings[key] = not self.settings[key]
        save_settings(self.settings)
        self.post(self.refresh_views)

    def toggle_autostart(self):
        set_autostart(not autostart_enabled())

    def quit(self):
        for icon in self.icons.values():
            icon.stop()
        self.root.destroy()

    def run(self):
        for key, icon in self.icons.items():
            show = bool(self.settings["show_" + key])
            icon.run_detached(setup=lambda i, show=show: setattr(i, "visible", show))
        threading.Thread(target=self.fetch_loop, daemon=True).start()
        self.root.after(100, self.pump)
        self.root.after(TICK_S * 1000, self.tick)
        self.root.mainloop()


def main():
    if not single_instance():
        return
    make_dpi_aware()
    App().run()


if __name__ == "__main__":
    main()
