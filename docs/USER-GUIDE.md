# NexaDock user guide

A short tour for everyday use. [Hrvatska verzija](VODIC.md).

## 1. Install

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) if
   you don't have it.
2. Download `NexaDock-win-x64.zip` from the
   [latest release](https://github.com/Borna434/nexadock/releases/latest).
3. Right-click the downloaded file › **Extract All…**, then start `NexaDock.exe` from the extracted
   folder. Starting it inside the zip, without extracting, does not work.
4. NexaDock asks whether to install itself. Choose **Yes**: it gets a Start menu shortcut, starts, and
   keeps itself up to date from then on. You can delete the downloaded files afterwards.
   With **No** it runs from the extracted folder, without updates.

(From a copy of the source: `powershell -ExecutionPolicy Bypass -File tools\install.ps1`.)

**"Windows protected your PC"?** NexaDock has no paid code-signing certificate, so Windows does not
know its publisher and SmartScreen may warn, perhaps once more after installing. If you downloaded it
from the link above, choose **More info › Run anyway**. On a PC with **Smart App Control** switched on,
Windows may block NexaDock without offering that choice.

On the first start a **welcome** window asks for your language, the bar's edge and size, whether to
replace the Windows taskbar and whether to start with Windows. You can change all of it later.

## 2. Find your way around

| To… | Do this |
| --- | --- |
| Open a widget's details | Click its tile |
| Open Settings | Right-click an empty spot on the bar › **Settings** |
| Add or remove widgets | Right-click the bar › **Widgets…** |
| Reorder widgets | Drag a tile along the bar |
| Reorder pinned apps | Drag a pinned app left or right among the other pinned apps |
| Move the bar to the top, bottom or another display | Drag the bar by an empty spot |
| Pin an app | Right-click an empty part of the bar › **Pin an app…**, type its name (e.g. Discord) and press Enter. Also: right-click a running app › **Pin to bar**, or drag an app from the Start menu (or a shortcut from the desktop) onto the bar |
| See a window before switching | Hover a running app |
| Search apps and files | **Alt+Space** |
| Clipboard history | **Win+Alt+V** |
| Switch profile (Work, Gaming…) | Right-click the bar › **Profile** |
| Close NexaDock | Right-click the bar › **Exit NexaDock**, then confirm. Start it again from the Start menu |

In a full-screen game or video both shortcuts are off, so the keys go to the game.

### CPU, GPU & Memory

Settings › **Widgets** (or the gear in the widget's card) sets what the tile shows: processor, memory,
graphics card, graphics card temperature. The card always shows everything. The processor temperature
is missing on purpose: Windows does not give it to apps without a special driver.

### AI Usage

Shows how much of your AI plan is used and when it resets. It uses the apps you are already signed in to
on this PC: **Claude Code**, **Codex** (for ChatGPT), **GitHub Copilot**, **Cursor** and **Grok**. With more
than one, click the tab of the service the bar should show.

For ChatGPT, install Codex and sign in with your ChatGPT account; the widget shows the Codex limits of
your plan. If it says the sign-in expired, open Codex once.

### Background apps

Click **^** to see the icons of apps running in the background. A right-click opens the app's own
commands in NexaDock's look. A few apps draw menus that can't be read; those open as the app made them.

### Which devices show their battery

Add **Device Battery** in Settings › Widgets › **Manage widgets…**. It finds:

- any connected Bluetooth device with a percentage in Windows Settings › **Bluetooth & devices**
- Logitech wireless mice, keyboards and headsets that support its HID++ battery reading
- Razer wireless mice
- SteelSeries Arctis 1, 7, 7+, 7P, 7X, Nova 3, Nova 5, Nova 7 and Nova Pro Wireless
- HyperX Cloud II, Cloud III S, Cloud Alpha, Cloud Alpha 2 (Wireless versions) and Cloud Flight
- Corsair Void wireless headsets
- AirPods 1–3, Pro and Pro 2; Xbox-compatible wireless controllers (roughly)

Other devices with their own USB dongle need code per model; PlayStation controllers do not tell
Windows their level.

## 3. Pulse: when the bar asks for attention

A tile glows when something needs you: low battery, a full disk, a busy CPU, a meeting in
10 minutes, a finished timer, a new NexaDock version. Click the glowing tile or the Pulse capsule
to see the alert and dismiss it.

## 4. Connect your calendars

Settings › **Calendars**:
- **Google:** paste your own OAuth client, then **Sign in with Google** (steps in the
  [README](../README.md#google-calendar-setup)).
- **Outlook:** register a free app in Microsoft Entra, paste its ID, then **Sign in with Microsoft**
  (steps in the [README](../README.md#outlook-calendar-setup)).
- **iCal:** paste any calendar's iCal address.

Events show in the Clock card, in the Up Next widget and as a Pulse before meetings.

## 5. Look

Settings › **Appearance**: style (Liquid Glass, Onyx, Pearl, Midnight, Aurora), size, opacity,
spacing, edge gap and reduced motion.

Text and icons adapt to what is behind the bar: over a white window, Liquid Glass changes to dark text
a moment after the window stops moving. Each display's bar follows its own background.

The power button at the left end asks before it shuts the computer down. Settings › **Position &
behavior** › **Ask before shutting down** turns the question off.

Without the Windows blur (turned off, or a graphics driver that drops it) NexaDock paints its own
glass: your wallpaper, blurred, under the tint.

## 6. Keyboard and screen readers

Every tile and app is a button for Narrator, NVDA and Voice Access: its name says what it is, and
"needs attention" when it glows. Invoking it does the same as a click.

## 7. Updates, backup and help

- **Updates:** Settings › About › **Install and restart** when a new version is out. Settings and
  data are kept.
- **Backup:** Settings › About › **Export settings…** / **Import settings…**.
- **Something went wrong?** Settings › About › **Copy diagnostic report** and paste it into an
  [issue](https://github.com/Borna434/nexadock/issues). Links are shortened; no sign-ins or passwords
  are included.

## 8. Uninstall

Windows Settings › **Apps › Installed apps › NexaDock › Uninstall**. NexaDock asks whether to keep
your settings, to-dos and notes. The Windows taskbar is restored.
