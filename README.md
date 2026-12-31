# Precision Trackpad (Phone → Windows over Bluetooth)

Turns your Android phone into a full **Windows Precision Touchpad** connected directly via **Bluetooth Classic RFCOMM** — no Wi-Fi, no hotspot, no IP address, and works seamlessly with the Bluetooth pairing already set up by **Microsoft Phone Link**.

---

## Project Structure

- `windows-receiver/`
  - `PrecisionTrackpadReceiver.exe` — Ready-to-run, zero-dependency Windows x64 Bluetooth RFCOMM receiver with system tray icon, gesture remapping, and sensitivity controls.
  - `PrecisionTrackpadReceiver.cs` — Full C# source (WinForms + Winsock2 `AF_BTH` RFCOMM + SDP registration + Win32 `SendInput`).
  - `build.bat` — One-click recompile script using Windows' built-in `.NET Framework csc.exe`.
- `android-app/`
  - Native Kotlin Android Studio project (`minSdk 24`, `targetSdk 34`) with OLED dark trackpad UI, multi-touch Precision gesture engine, keyboard/shortcuts/media drawer, and customizable settings.
- `.github/workflows/build-apk.yml`
  - GitHub Actions workflow that builds `PrecisionTrackpad.apk`, publishes it alongside `PrecisionTrackpadReceiver.exe` to **GitHub Releases (`latest`)**, and automatically deploys the `docs/` download website to **GitHub Pages**.
- `docs/index.html`
  - Zero-dependency dark download website that auto-detects your GitHub username/repo and wires one-click download buttons for Android (`.apk`) and Windows (`.exe`).

---

## Step 1: Run the Windows Receiver

1. Make sure Bluetooth is **ON** on your laptop (already paired with your phone via Phone Link).
2. Double-click `windows-receiver\PrecisionTrackpadReceiver.exe`.
3. It opens a compact dark dashboard and listens on Bluetooth RFCOMM UUID:
   `7a4c2f10-9b3e-4d85-a16c-2e5f8b0c4d91`
4. Optional:
   - Open the **Gestures** tab to remap any tap/swipe gesture to your preferred Windows shortcut or action.
   - Open the **Settings** tab to tune cursor speed, pointer acceleration, scroll speed, natural scroll, pinch zoom speed, tray behavior, or auto-start with Windows.
   - You can verify the receiver engine anytime with:
     `PrecisionTrackpadReceiver.exe --self-test`

---

## Step 2: Get & Install the Android APK (No Local SDK Needed)

1. Push this entire `PrecisionTrackpad` folder to a new GitHub repository (public or private).
2. Go to your repo → **Actions** tab → **Build Android APK** → click **Run workflow** (it also runs automatically on push to `main`/`master`).
3. When the run finishes (~2–3 minutes), download the **`PrecisionTrackpad-APK`** artifact zip, unzip `app-debug.apk`, transfer it to your phone, and install it (allow "Install unknown apps" when prompted).

*(Alternatively, open `android-app/` directly in Android Studio and click **Run** or **Build → Build APK(s)**.)*

---

## Step 3: Connect via Bluetooth (Phone Link Pairing)

1. Ensure `PrecisionTrackpadReceiver.exe` is running on your Windows laptop and says **Waiting for phone on Bluetooth**.
2. Open **Precision Trackpad** on your Android phone.
3. Tap **Connect** and grant Bluetooth permission when prompted.
4. Choose your Windows laptop from the paired devices list (the same laptop already paired via Phone Link).
5. The status dot turns **green** — your phone is now a full Precision Trackpad! It also auto-reconnects next time you open the app.

---

## Supported Windows Precision Touchpad Controls

| Input | Default Action |
|---|---|
| **1-finger move** | Smooth subpixel cursor movement + Windows-style acceleration |
| **1-finger tap** | Left click |
| **1-finger double-tap** | Double click |
| **1-finger double-tap & hold** | Click & drag (select text, move files, resize windows) |
| **Bottom LEFT / RIGHT ClickPad zones** | Physical-style mouse buttons (hold with thumb + drag with 2nd finger!) |
| **2-finger drag (V / H)** | Smooth vertical & horizontal scrolling with momentum/inertia |
| **2-finger tap** | Right click |
| **2-finger pinch** | Smooth zoom (`Ctrl` + scroll wheel) |
| **3-finger tap** | Windows Search (`Win+S`, remappable) |
| **3-finger swipe UP** | Task View (`Win+Tab`, remappable) |
| **3-finger swipe DOWN** | Show Desktop (`Win+D`, remappable) |
| **3-finger swipe LEFT / RIGHT** | Live continuous `Alt+Tab` app switcher (hold & scrub windows, release to switch!) |
| **3-finger drag (toggle in app settings)** | Accessibility-style drag instead of 3-finger gestures |
| **4-finger tap** | Quick Settings (`Win+A`, remappable) |
| **4-finger swipe LEFT / RIGHT** | Switch Virtual Desktops (`Win+Ctrl+Left/Right`) |
| **4-finger swipe UP / DOWN** | Task View / Show Desktop (remappable) |
| **Edge swipe (Left / Right / Top)** | Back (`Alt+Left`) / Notifications (`Win+N`) / Maximize (`Win+Up`) |
| **Keyboard & Media drawer (`⌨`)** | Send typed text (Unicode), Esc/Tab/Enter/Backspace/Arrows, Cut/Copy/Paste/Undo/Tabs, Media Playback, Volume/Mute, Snipping Tool (`Win+Shift+S`), Emoji picker, Lock PC (`Win+L`) |
