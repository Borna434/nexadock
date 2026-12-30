# NexaDock

A smart Liquid Glass bar for Windows 11, built with .NET 10 and WPF: Start, your pinned and running
apps, and live widgets in one glass strip, optionally replacing the Windows taskbar.

![NexaDock bar](docs/images/bar-liquid-glass.jpg)

![NexaDock bar in Croatian with Phase 3 widgets](docs/images/bar-phase3-hr.jpg)

> **Status:** 0.11, on the way to 1.0. A real taskbar replacement: apps centred like Windows 11,
> notification icons, a bar on every display, Google and Outlook calendars, liquid glass, search
> (Alt+Space), clipboard history (Win+Alt+V), backup, crash reports and automatic updates.
> New here? Read the **[user guide](docs/USER-GUIDE.md)** ([hrvatski](docs/VODIC.md)).
> See [ROADMAP.md](ROADMAP.md) for what comes next and [ARCHITECTURE.md](ARCHITECTURE.md) for the
> design.

## Install

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
2. Download `NexaDock-win-x64.zip` from the
   [latest release](https://github.com/Borna434/nexadock/releases/latest), right-click it ›
   **Extract All…** and start `NexaDock.exe` from the extracted folder.
3. NexaDock is not code-signed, so SmartScreen may say the publisher is unknown: **More info ›
   Run anyway**.
4. Answer **Yes** when NexaDock offers to install itself. It copies itself to
   `%LOCALAPPDATA%\Programs\NexaDock`, adds a Start menu shortcut and starts from there. You can then
   delete the download.

It then updates itself (Settings › About), appears in Windows Settings › **Apps › Installed apps**,
and can be uninstalled from there like any other app. With **No** it runs from the extracted folder,
without updates, and does not ask again for that version in that folder.

## What it does

- **Centred like Windows 11, edge to edge:**
  - Start and your apps stay in the middle of the bar, however many you pin.
  - Widgets before them start at the left edge; widgets after them end at the right edge.
  - New widgets land in a logical place. Rearrange them by dragging.
  - The bar sits flush on the screen edge like the Windows taskbar, and maximised windows stop
    exactly at the glass. Set an edge gap above 0 for a floating, rounded bar.
- **Apps widget:** a Start button, pinned apps and every open window, merged like a taskbar.
  - A pinned app lights up while it runs; other running apps appear after the pinned ones.
  - Click to launch, switch to, minimize or cycle through an app's windows.
  - **Hover a running app for live window previews** (DWM thumbnails); click a preview to switch
    to that window, or press × to close it.
  - Right-click an app to pin or unpin it, open a new window, or close its windows.
- **Live widgets.** Each widget is a glass tile on the bar; clicking a tile opens a card with
  details.

  | Widget | Tile | Card |
  | --- | --- | --- |
  | Clock | Time and date (12/24 h) | Seconds, week number, month calendar with event dots, your agenda |
  | Day Number | Calendar page | Month calendar with navigation |
  | Day Progress | Ring with today's progress | Day, week, month and year progress |
  | CPU, GPU & Memory | Rings for what you choose: CPU, memory, graphics card, its temperature | All three rings, busiest apps by CPU, graphics card and memory, uptime, Task Manager |
  | Weather | Icon and temperature | Conditions, feels-like, humidity, wind, 4-day forecast |
  | Now Playing | Cover art, title, play/pause | Large art, progress, previous/play/next |
  | Control Center | Network, sound, and battery on a laptop | Each icon opens its own panel: Wi-Fi networks and connections, output device and app mixer, battery and power mode; scroll for volume; the gear opens Quick Settings, the bell notifications |
  | Show Desktop | — | Hides or restores all windows |
  | Shut Down | Power icon at the left end | "Shut down the computer?" (Settings › Position & behavior can turn the question off) |
  | Flexible Space | — | Pushes the following widgets to the far end of the bar |
  | **Pulse** | Appears only when something needs you | All alerts, with Dismiss |
  | **Focus** | Pomodoro ring, time left, start/pause | Big ring, skip, reset, focus and break length |
  | **Timer** | Countdown | Presets (1–60 min), +1/+5 min, start/pause, reset |
  | **Stopwatch** | Elapsed time | Hundredths of a second, laps |
  | **To-dos** | Next open task, progress ring | Add (type + Enter), tick off, delete, clear completed |
  | **Notes** | First line of the open note (+N for more) | Up to 12 coloured sticky notes as tabs; Ctrl+V pastes a screenshot, image files can be dropped in; × on a picture deletes it, with Undo |
  | **Volume** | Level; scroll the mouse wheel to change it | Slider, mute, microphone mute, device name |
  | **Microphone** | Mic state; click to mute or unmute | — |
  | **Network Activity** | What the PC downloads and uploads right now | **Test speed** measures the real download and upload in MB/s; 60-second live chart of current use |
  | **Storage** | Free space on the system drive | All drives with usage bars, Open This PC |
  | **Keyboard Layout** | Current layout (HR, EN…); click to switch | — |
  | **Quick Toggles** | Wi-Fi and Bluetooth on/off, Quick Settings | — |
  | **Brightness** | Level; scroll the mouse wheel to change it | Slider per display (laptop panel or DDC/CI monitor) |
  | **Device Battery** | Battery % of wireless mice, headsets, controllers and other Bluetooth devices side by side, ⚡ while charging, red when low | Every device found, Check now; AirPods left/right/case; works without the makers' software ([supported devices](docs/USER-GUIDE.md#which-devices-show-their-battery)) |
  | **AI Usage** | How much of your AI plan is used and when it resets | One tab per service found on this PC (Claude, ChatGPT, GitHub Copilot, Cursor, Grok); limits, today, 7-day chart and models where the service has them |
  | **Notification Icons** | Pinned icons of background apps (Discord, Steam…) and a ^ button | Every icon; clicks go to the app, and its menu opens in the bar's look; choose which are pinned |
  | **Up Next** | Your next calendar event and when it starts | The coming week in calendar colours |

- **Profiles:** separate widget layouts such as Work, Gaming and Study (built-in templates).
  - Switch from the bar's right-click menu › **Profile**.
  - Or switch automatically: an app in front (e.g. `steam.exe`) wins, then a schedule (time window
    and weekdays, overnight windows supported), otherwise the profile you picked last.
  - A switch waits until the result has been stable for 3 seconds, so a quick Alt+Tab past a
    trigger app does not reshuffle the bar.
- **Pulse:** the bar asks for attention only when needed.
  - Triggers: battery at or below 15% (critical at 7%), the system drive almost full, CPU busy for
    half a minute, or a finished Focus round or timer (with a sound and a notification).
  - The owning tile glows (steady with Reduced motion), and the Pulse capsule shows the alert.
  - A dismissed alert stays quiet until its condition clears and comes back.
- **AI usage** shows how much of your plan is used and when it resets. It finds the AI apps you are
  already signed in to on this PC; there is nothing to set up.

  | Service | What has to be on this PC | What you see |
  | --- | --- | --- |
  | Claude | Claude Code | Plan limits, tokens per 5-hour session, today, 7 days, models |
  | ChatGPT | Codex, signed in with your ChatGPT account | Codex limits of your plan (5 hours, week), tokens, 7 days, models |
  | GitHub Copilot | Copilot in an editor, or the GitHub CLI | Monthly premium requests |
  | Cursor | Cursor | Monthly usage of the plan |
  | Grok | Grok's command-line app | Usage of the plan |

  - Click the tab of the service the bar should show. Only that one is read.
  - Each sign-in is sent only to the service it belongs to. Pulse tells you when you pass 90%.
- **Overflow:** widgets that don't fit on the bar move behind a "›" button at its end. They stay
  live in that card.
- **Calendars** (Settings › **Calendars**):
  - **Google account:** sign in once and every calendar appears in its own colour. Tick the
    calendars the bar should show. See [Google Calendar setup](#google-calendar-setup).
  - **Outlook / Microsoft 365:** the same for a Microsoft account. See
    [Outlook calendar setup](#outlook-calendar-setup).
  - **iCal addresses** of any other calendar. You can paste several at once.
  - The Clock card shows the coming week. The Up Next widget shows the next event, and Pulse
    lights up 10 minutes before a meeting.
- **Notification icons:** the icons of apps running in the background, hosted on the bar.
  - Pinned icons sit on the bar; the rest are one click away.
  - Clicks and double clicks go straight to the app.
  - Menus look the same for every app: NexaDock reads the app's menu and shows its texts in the
    bar's own look. A menu it can't read completely opens as the app made it.
- **A bar on every display:** each display gets its own bar with its own widgets.
  - Its Apps widget shows the windows open on that display.
  - Each extra bar can have its own edge (top or bottom) and size, or follow the main bar.
  - Or show the same widgets and every open app on each display.
  - Switch it off in Settings › Position & behavior › **Show a bar on every display**.
- **Liquid glass:** a specular edge, lens depth, light on tile edges and a soft light that follows
  the pointer. None of this costs anything while the bar is idle.
  - **Liquid refraction** (opt-in, Settings › Appearance) bends what is just above the bar into
    the glass edge.
  - It reads a thin screen strip only while the bar is visible, and only redraws when that strip
    changes (about 0.2 % CPU).
- **Readable text:** text and icons adapt to what is behind the bar. Liquid Glass changes to dark text
  over a white window; the coloured styles get a little denser there; icons in the wallpaper's colour
  get lighter or darker until they stand out.
  - When windows move or change, and every 3 seconds at most otherwise, NexaDock reads one
    row of pixels of its own glass. It keeps only 16 average colours, in memory.
- **Painted glass:** when the Windows blur is off (or a graphics driver drops it), NexaDock paints
  the wallpaper behind the bar, blurred, under its tint. It is captured once per move or wallpaper
  change, so it costs nothing while idle.
- **Accessible:** every tile and app is a named button for Narrator, NVDA and Voice Access, with
  "needs attention" while it glows.
- **Crash reports:** errors are saved locally; Settings › About › **Copy diagnostic report** puts
  the details on the clipboard with links shortened and no sign-ins.
- **Backup:** Settings › About › **Export settings…** and **Import settings…** save or restore
  the layout, profiles, pinned apps, look, to-dos, notes and calendar links. Sign-ins and the
  clipboard history are not included.
- **Updates:** NexaDock looks for a newer release on GitHub. Pulse tells you when one is out, and
  Settings › About › **Install and restart** updates it after checking the download's SHA-256.
- **Language:** English or Croatian (Hrvatski), or follow Windows. Switches live everywhere: the
  bar, cards, menus, Settings, the picker and the tray.

- **Widget picker:** right-click the bar › **Widgets…** to browse by category or search, and add or
  remove widgets. Changes apply instantly.
- **Arrange:**
  - Drag a tile along the bar to reorder it.
  - Right-click a tile › **Remove**.
  - Drag the bar by an empty spot to the top or bottom edge, or onto another display.
- **Styles:** Liquid Glass, Onyx, Pearl, Midnight and Aurora, on a native acrylic blur.
- **Sizes and layout:** S, M or L sizes. Full width (like a taskbar) or compact (fits the widgets).
  Adjustable spacing, opacity and edge gap, plus reduced motion.
- **Behavior:**
  - **Replace the Windows taskbar** (opt-in).
  - Hide during full-screen apps.
  - Start with Windows.

## Requirements

- Windows 11 build 22621 (22H2) or newer for the native acrylic backdrop. Older builds get a
  translucent fallback.
- .NET SDK 10.0 (verified with 10.0.404) on x64.

## Build, test, run

From the repository root:

```powershell
dotnet build NexaDock.slnx
```

```powershell
dotnet test tests/NexaDock.Tests/NexaDock.Tests.csproj
```

```powershell
dotnet run --project src/NexaDock.App
```

Or start the built executable:

```powershell
.\src\NexaDock.App\bin\Debug\net10.0-windows10.0.19041.0\NexaDock.exe
```

Release build (framework-dependent, needs the .NET 10 Desktop Runtime):

```powershell
dotnet publish src/NexaDock.App -c Release -r win-x64 --self-contained false -o publish
```

### Install for everyday use

`tools\install.ps1` installs NexaDock for the current user:
- builds a Release version into `%LOCALAPPDATA%\Programs\NexaDock`
- closes a running copy cleanly
- adds a Start menu shortcut
- starts it

```powershell
powershell -ExecutionPolicy Bypass -File tools\install.ps1
```

An installed copy registers itself under Windows Settings › Apps › Installed apps; uninstalling it
there (or `NexaDock.exe --uninstall`) asks whether to keep your data.

`tools\uninstall.ps1` also removes the program, the shortcut and the startup entry. Settings, to-dos and
notes are kept unless you add `-RemoveData`.

```powershell
powershell -ExecutionPolicy Bypass -File tools\uninstall.ps1
```

### Releases and updates

`tools\package.ps1` builds `dist\NexaDock-win-x64.zip` and `dist\NexaDock-win-x64.zip.sha256`. The zip
holds `NexaDock.files.txt`, the list of files the app copies when it installs itself; builds without
it never offer that:

```powershell
powershell -ExecutionPolicy Bypass -File tools\package.ps1
```

Releases are automated: push a tag `v<version>` (for example `v0.4.1`) that matches
`<Version>` in `Directory.Build.props` (the only place the version is written; the app reads it
from its own assembly). The **Release** workflow
(`.github/workflows/release.yml`) tests, packages and publishes it, with notes from
`docs/release-notes/v<version>.md`. Installed copies find the release, verify the SHA-256 and update
themselves.


### Options

| Option | Effect |
| --- | --- |
| `NexaDock.exe --exit` | Closes a running NexaDock cleanly (restores the taskbar if it was replaced). |
| `NexaDock.exe --wait-for <pid>` | Starts once process `<pid>` has exited (used by restart and updates). |
| `NexaDock.exe --uninstall [--quiet]` | Removes the installed copy (asks whether to keep settings and data). |
| `NexaDock.exe --settings` | Opens Settings. Also works while NexaDock is running: the running instance opens it. |
| `NEXADOCK_BACKDROP=fallback` | Forces the translucent (no-blur) surface, for testing. |
| `NEXADOCK_DATA_DIR=<path>` | Stores the database and logs in `<path>` instead of `%LOCALAPPDATA%\NexaDock`. |
| `NEXADOCK_LOG=debug` | Writes verbose diagnostics to the log. |

Starting NexaDock again while it runs only brings its bar back.

## Replacing the Windows taskbar

Settings › Behavior › **Replace the Windows taskbar**. While it is on:

- The Windows taskbar is set to auto-hide and its windows are hidden.
- NexaDock registers as an *app bar*, so maximized windows stop above it.
- The Windows key still opens Start.

When you turn it off or quit NexaDock, the taskbar's previous state is restored exactly. That state
is saved before anything changes, so the taskbar is also restored after a crash: on the next start,
or from the crash handler. NexaDock never modifies Windows files.

## Google Calendar setup

Google requires every app that reads calendars to have an OAuth client. Create your own client
once in [Google Cloud Console](https://console.cloud.google.com/apis/credentials):

1. Create a project, for example "NexaDock".
2. Enable the **Google Calendar API**.
3. Open **OAuth consent screen** (Google Auth Platform) › **Get started**.
   - App name: NexaDock. Use your address for support and contact.
   - Audience: **External**.
   - Don't upload a logo: an app with a logo has to be verified.
4. Under **Audience** › **Test users**, add your Google address.
5. Under **Clients** › **Create client**, choose **Desktop app**.
   - Copy its client ID and client secret into NexaDock › Settings › Calendars › **Save**.
6. Click **Sign in with Google**. On "Google hasn't verified this app", choose **Advanced** › **Go
   to NexaDock**. The app is yours, so this is expected.

While the Google project is in **Testing**, Google asks you to sign in again every 7 days. Pulse
reminds you when that happens. Publishing the app (Audience › Publish app) removes the limit, but
Google may then ask for a home page and a privacy policy.

## Outlook calendar setup

Microsoft needs an app registration for any app that reads Outlook calendars. It is free and takes
two minutes in the [Microsoft Entra admin center](https://entra.microsoft.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade)
(sign in with the same Microsoft account):

1. **New registration**, name it "NexaDock".
2. Supported account types: **Accounts in any organizational directory and personal Microsoft
   accounts**.
3. Redirect URI: platform **Public client/native (mobile & desktop)**, address `http://localhost`.
4. **Register**, then copy the **Application (client) ID** into NexaDock › Settings › Calendars ›
   Outlook › **Save**.
5. Click **Sign in with Microsoft** and allow reading your calendars.

No client secret is needed; NexaDock uses PKCE.

## Privacy

- **Weather:** only the city name you enter, and its coordinates, are sent to
  [Open-Meteo](https://open-meteo.com) (free, no account).
- **Speed test:** only when you click **Test speed**. It downloads and uploads meaningless data with
  Cloudflare's public test server (speed.cloudflare.com), which sees your IP address like any website.
- **Google Calendar:** read-only access (`calendar.readonly`) through your own OAuth client.
  - Sign-in happens in your browser; NexaDock never sees your password.
  - The sign-in token and client secret are stored encrypted for your Windows account.
  - **Sign out** also revokes NexaDock's access.
- **Outlook:** read-only access (`Calendars.Read`) through your own app registration, signed in
  in your browser. The token is stored encrypted for your Windows account.
- **iCal links** are fetched directly from their address. Treat a secret address like a password.
- **Updates:** NexaDock asks GitHub's public API for the latest release. Nothing about you is sent.
- **Everything else is read locally:** the window list, media sessions, CPU, memory, battery,
  audio devices, network counters, drives and brightness.
- **To-dos and notes** are stored only in the local database; pictures pasted into notes are
  PNG files in `%LOCALAPPDATA%\NexaDock\notes\` (not part of settings backups).
- No telemetry and no account. Settings live in
  `%LOCALAPPDATA%\NexaDock\nexadock.db` (SQLite) and logs in `%LOCALAPPDATA%\NexaDock\logs\`.

## Known limitations

- **AI usage:**
  - The services have no official way to read these limits, so any of them can stop working when
    the service changes. The widget then says so.
  - The limits of ordinary chats (chatgpt.com, claude.ai) are not separate numbers it can read. Gemini,
    Microsoft Copilot and Perplexity offer no sign-in on the PC that could be used; NexaDock does not
    read browser cookies.
  - Token counts cover only this PC. An expired ChatGPT sign-in is renewed by opening Codex.
- **Google sign-in** expires every 7 days while your Google project is in Testing (see
  [Google Calendar setup](#google-calendar-setup)).
- **Audio output device:** the Volume widget changes the default device but cannot switch to
  another device. Windows has no documented API for that.
- **Brightness:**
  - External monitors need DDC/CI switched on in their own on-screen menu.
  - Some monitors answer slowly.
- **Untested on this machine:**
  - Brightness changes: the widget lists displays, but I did not move the sliders on your monitor.
  - Toggling the Wi-Fi/Bluetooth radios.
  - AI usage of Copilot, Cursor and Grok, and live ChatGPT limits: no signed-in app here. They are
    tested with made-up answers only.
  - Pulse alerts for battery and disk: there is no battery here and the disk is not full. The rules
    are unit-tested.

- **App and notification icons** keep the colours their apps gave them, so a white icon can still be
  hard to see while the glass is light.
- **Native corners:** with the native blur, the bar uses the DWM corner radius (~8 px). The fully
  rounded pill shape exists only in the painted glass.
- **Painted glass** shows the wallpaper, not the windows behind the bar (Windows offers no way to
  blur them without its own blur).
- **Not code-signed:** SmartScreen may warn on first start.
- **Menus of background apps:** some apps draw a menu that can't be read; it keeps the app's look. Steam's
  menu may need a second click after Steam starts. Windows that open on a left click belong to the app and are not changed.
- **Notification icons:** the system's own icons (network, volume, battery) are part of Windows 11's
  Quick Settings, not of the notification area. The Control Center widget has its own panels for them.
- **Wi-Fi names need location access:** since Windows 11 24H2, Windows shows network names to apps
  only when they may use location. The network panel offers a button to allow it. Networks that need
  a sign-in (eduroam, company Wi-Fi) are joined through Windows' own list.
- **Untested on hardware:**
  - mixed-DPI and high-DPI displays (both test displays were at 100%)
  - unplugging a monitor while the bar runs
  - touch and pen input
  - battery display (no battery on the test machine)
  - the **Replace the Windows taskbar** switch itself: it changes a Windows setting, so it was left
    for you to try
- **Store apps:** they are pinned through their Start menu shortcut, or by right-clicking a running
  app › **Pin to bar**.
