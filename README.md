# GCM-90

Formerly Toku Control. The internal application ID, settings folder and release launcher name are unchanged for compatibility with existing installations.

**A portable Windows utility with a dual-pane file manager, disk visualization and a retro CRT control panel.**

[日本語](README.ja.md) · [Download for Windows x64](https://github.com/tokumaru-labs/toku-control/releases/latest) · [Product guide](https://tokumaru-labs.github.io/toku-control/) · [GPL-3.0](LICENSE)

**New in GCM-90 v0.10.0** · [BYTE CITY LIVE](#disk-deck) builds homes as you add files and frees up space as you remove them. Arrange the clock, CRT controls and other panels on one home screen.

![GCM-90 home with the clock, audio meters and CRT settings](docs/overview.png)

*Actual WPF rendering in preview mode. The screenshot uses illustrative system data and simulated audio.*

GCM-90 puts playback volume, output switching, a digital clock, peak
meters, and Windows system/display information into a compact local console.
Blue title bars, green LCD digits and adjustable CRT effects are part of the interface.

**Display language** — Click **日本語 / EN** at the top of the console and choose **English** or **日本語**. Choose **今すぐ再起動** (Restart now) or **次回起動時** (Next launch). Japanese is the initial language. Your choice is saved locally. When a timer, terminal or file operation is active, save the preference for the next launch. File names, feed content, system messages and diagnostic logs keep their original text.

**Updating GCM-90** · From v0.3.0 onward, select **+ updates → CHECK NOW → YES / UPDATE**.

Version 0.4.0 introduced Security Radar, local Defender history, optional Autorunsc comparisons, Intel Stream, detachable modules and three rest-clock themes with a 20/5 timer.

### DISK DECK

| 6 files | 90 more files in the same six districts |
| --- | --- |
| ![Six riverside districts](docs/live-river-start.png) | ![The new housing appears automatically](docs/live-river-grown.png) |

*The same test folder in the riverside map before and after adding files. LIVE updated the view without a manual rescan.*

Open **+ disk deck**, **QUICK LAUNCH → DISK DECK** or the **DISK USED** graph in SYSTEM PULSE. These share one window. The launch option is `--disk-deck`. Choose a local folder to scan, or try **EXPLORE DEMO**. `--disk-deck-demo` opens just the sample. From FILE DECK, **DISK DECK** scans the active folder. Drive roots require an explicit choice.

**LIVE ON** follows the chosen folder and its subfolders while DISK DECK is open. Additions, deletions, moves, renames and size changes update the city, folder map, file list and radar automatically. The timestamp and net change refer to the whole scan. On a narrow window hover over LIVE to see them. Notifications are grouped during copies. Large directories and writes in progress can take longer. The view waits for open confirmation dialogs and file actions to finish.

Click **LIVE ON** to pause or **LIVE OFF** to resume and catch up. Normal updates keep your selection. Resuming after a pause or lost notifications clears the selection to avoid acting on a different file with the same name. **LIVE !** means the previous results are still shown and monitoring has stopped. Check the folder or drive and click to retry. **RESCAN** reads the whole scope again. Switching to DEMO or closing DISK DECK ends monitoring. No file history is saved.

In the **CITY** view of **BYTE CITY**, each building represents one file. The city and sky index show up to 8,192 of the largest files across the scan. All other scanned files count towards totals and remain selectable in the left list. Buildings, sidewalk numbers, address plates and the file list all select the same entry. Each block holds up to 16 files from one top-level folder, with up to six blocks on screen. Rescanning the same root reserves addresses for surviving paths in memory. Changing roots or closing the window resets the map. Use the wheel to zoom, drag to pan and **1:1** to fit the map.

Double-click to preview an image, play a video using its default application or open a folder in **FILE DECK**. You can also use the default application for images that cannot be decoded. Right-click to locate an item in Explorer, copy or cut. Menu entries depend on Windows and installed handlers. Standard deletion asks for confirmation before sending the item to the Recycle Bin on a fixed drive. Actions affect real files and are disabled for sample data.

**Multiple selection** supports Ctrl-click to toggle, Shift-click for a range and Ctrl+Shift-click to add a range. The list and tree use their own row order. Buildings and plates use address order. The sky index uses size rank. Single-click a folder in the contents list to select it or double-click to open it in FILE DECK. Ctrl+A selects the current folder contents, current address block, visible tree page or visible sky page. Esc clears the selection.

The bottom bar shows a count and total size. Use **LIST** to review every path, including other blocks. Right-click a selected item for common batch actions. Right-clicking outside the selection targets only that item. Use Ctrl+C or Ctrl+X, then Ctrl+V at your destination in Explorer. Delete opens a review with Cancel selected. Moved or deleted items drop out of the selection on refresh. The FILE DECK list also supports Ctrl+C and Ctrl+X.

**KEY** opens the building guide. Each block gives its largest file of each type a landmark. A game becomes an amusement park, with kart tracks, arcades and circus tents for the other games. Videos get a cinema, images an art museum, audio a concert hall and documents a library. Hover over a building to highlight its family in the guide. **BACK** restores the address plates or radar.

**RADAR** shows six folders per page, largest first. The main building and inner **DISK RADAR** sector represent the same folder. Colored outer segments represent its six largest subfolders. **River**, **Harbor** and **Night** scale the two levels separately. **Towers** uses one square-root scale for both. Use `--disk-deck-demo --districts` to start on the folder map.

A landmark and the shops attached to its sides form a single block. The shops show up to two more file types by size and select that same folder. **Separate shops with colored underlines** open individual subfolders.

**Town growth** in River, Harbor and Night follows the folder shown next to **MAP**. Files directly inside that folder, other pages and nested folders all count. The first 64 files each add a home. Larger collections add homes more gradually. Logical bytes add businesses and raise part of the skyline. Background buildings illustrate scale, up to 136 homes and 48 businesses. They have no file actions.

The town grows and shrinks with the files in the same area. **FX OFF** leaves LIVE updates active. **▶ Grow town** (or **▶** in a narrow window) simulates construction from open land to the current map. No file history is stored. **Show current** or **FX OFF** ends the animation. Hover over the building count for a breakdown. Click it to switch to **Fixed town** and click again to resume automatic growth.

Use **Signs** to cycle through names, sizes and a view without signs. Point at a building for details even when signs are hidden. **FX** also pauses the river boat or the commuter train at the harbor.

![Riverside neighborhoods with sample data](docs/byte-city-venues.png)

Types are estimates based on extensions. Packages such as `.pak` and `.bin` count as games in folders such as Games, SteamApps and sqpack. Classification uses no file contents. A folder takes the type with the highest total logical bytes across all its scanned descendants, including files beyond the street limit. Ties become mixed-use blocks. Empty or unrecognized folders become houses. District signs show each folder’s share of its parent. **Mix** shows the leading type’s share within that folder.

![Folder capacity view in v0.7.1 with simulated data](docs/disk-deck.png)

Hover over either map to locate the folder on both maps and see its path, size, rank and share within its parent. A dark outer remainder represents direct files and further subfolders and selects the parent. Empty folders have no arc. The list includes all scanned folders.

Click to view contents in **DOS COMMANDER**. Double-click a real folder or use **FILE DECK** to open it with preview. Use **UP** or Backspace for the parent and **BACK** for selection history. **FX** toggles the beacons and radar sweep. Both pause when minimized.

The map uses a local, read-only snapshot of logical file lengths in decimal units. Use **STOP** to cancel a manual scan. Offline entries, reparse points and inaccessible paths may be skipped. There is no fixed item or depth cutoff. The footer distinguishes unreadable entries from links and offline entries. The radar shows a share of the parent folder, with the root at 100% of the scan. The Windows usage line refers to the entire drive. Hover for exact bytes and free space. Logical size can differ from disk space used.

**Empty the Recycle Bin.** After a local scan, choose the drive-labeled **EMPTY BIN…** button to review the item count and size reported by Windows. Cancel is the default. **DELETE PERMANENTLY** removes everything in your Recycle Bin on that drive, including items from outside the selected folder. This cannot be undone. GCM-90 checks the volume identity, count and total size again before proceeding. It does not check individual filenames. The same folder is scanned again afterward. The action is unavailable in demo and preview modes.

### FILE DECK

![FILE DECK with two folders of sample files](docs/file-deck.png)

Open **QUICK LAUNCH → FILE DECK** or **+ file deck** to show or restore the same window, or start with `--file-deck`. Choose one, two or four panes.
Tab changes the active pane. In four-pane mode click the route (e.g. **A → B**) to cycle destinations.
Use Ctrl+L for the address, Ctrl+F to filter names in the current folder, Ctrl+R to refresh,
Ctrl+T/W for tabs and the star to toggle a locally stored favorite. The dropdown lists drives and favorites.

Drag up or down from a row, or up from the empty space below the last row, to select a range. Release the mouse, check the selection count and destination, then click **F5 Copy** or **F6 Move**.

![Dragging from empty space to select two files in the Windows dual-pane file manager, with sample folders](docs/file-deck-drag.png)

If a name already exists, **Skip** leaves that item in place. **Save as** keeps both items and lets you edit the suggested name, such as `photo (2).png`. Apply your choice to the remaining conflicts to skip them all or automatically number each new name. **Cancel batch** stops the whole operation before any transfers begin.

![FILE DECK offers a numbered filename to keep both copies in a sample folder](docs/file-deck-conflict.png)

The right preview pane starts open every time. Select a PDF, image, text or Markdown file in the active pane. Drag the divider to resize the preview or click **PREVIEW** to hide or show it.

- Press Space or F3 in the file list for a larger view. Esc closes it. Use this explicit preview for network shares, online-only files, link targets (including linked parent folders), and PDFs larger than 64 MiB.
- Use the PDF page buttons or the left/right arrow keys in the larger viewer. Use + and − to zoom images and PDFs, or FIT to reset.
- Markdown supports headings, bullets, bold, quotes and code. External images and links stay inactive. Text is limited to the first 64K characters.

F2 renames, F5 copies, F6 moves, F7 creates a folder,
and Delete requests recycling on fixed drives. Cancel any Windows warning about permanent deletion.
Double-click or press Enter to open common images, PDFs, plain text, audio and video directly in the default viewer. The app asks before launching other formats, including executables, scripts and shortcuts. Windows prompts still apply.
**>_ PS** opens a separate Windows PowerShell at the current location. Preview mode disables external launches and writes.
Hidden and system entries are not listed but are included in folder copies. Existing targets are never merged or overwritten.
Use Explorer for cross-drive moves or copying trees with reparse points. An interrupted batch can leave completed or partial copies.

### Choose monitors

Open **+ monitor deck** to jump to the switches. Each panel has its own ON/OFF checkbox, and **Show deck** switches the entire deck. Choices and CPU/RAM sorting are saved automatically. Network, processes and GPU start enabled; sensors, terminal, Globe and Pipes start disabled.

| Panel | Display |
| --- | --- |
| Network | Receive/send rates and a rolling 120-second graph; sum of active non-loopback adapters, including virtual adapters. VPN traffic may appear on more than one adapter. |
| Processes | Top five accessible processes, sorted by CPU or RAM. CPU is normalized to the whole PC; RAM is working set. |
| GPU | Busiest GPU engine and dedicated/shared memory usage summed across adapters. Availability depends on the Windows graphics driver. Missing counters show N/A. |
| Sensors | GPU temperature, fan RPM, power, average CPU package power and optional CPU temperature where available. Unsupported readings are omitted. |
| Terminal | Interactive Windows PowerShell with ANSI colors, scrollback, copy/paste, Ctrl+C and resizing. |
| Globe | Switch between current TCP connections and Windows records of blocked inbound connections and failed logons. Both modes support offline IP geolocation. |
| Pipes | Decorative growing circuit animation; not connected to traffic or system metrics. |

The performance metrics sample every two seconds (sensors every six). Globe updates when you switch modes or refresh manually. You can also enable a 30-second refresh while the detail view is open. Disabled panels stop collecting and drawing. Minimizing the console or selecting another section pauses monitoring. Returning establishes fresh counter baselines. The shell continues while minimized or viewing another section. Turning its panel or the entire deck OFF, or closing the app, asks before ending an open shell. Stop the shell before installing an update.

Turn on **Sensors** to read Windows and the installed GPU driver. No extra software, administrator access or web server setup is required. GCM-90 never changes fan speeds.

Windows can report GPU temperature and fan RPM. Supported AMD GPUs can also report hotspot temperature and board power. If only chip power is available, the row is labeled **ASIC**. When the Windows Energy Meter exposes RAPL package counters, average CPU package power appears after the first sampling interval (about six seconds). Case fan speeds are outside the basic readings.

**Optional CPU temperature.** Select **Enable CPU temp** and approve the Windows administrator prompt and the service registration. You can continue running GCM-90 normally. No separate application is required. If you decline, basic monitoring remains available.

- The setup places the on-demand `GCM90CpuReader` service under Program Files for the selected Windows account. It runs as LocalSystem while sampling, uses the bundled signed HAWK driver, reports only a temperature over a local read-only channel and exits after about 15 seconds without a request.
- The reading is AMD Tctl/Tdie or Intel Package on supported CPUs, using the highest temperature across multiple CPUs. Unsupported hardware, Windows policy or an existing HAWK registration can prevent readings. Keep Windows protections enabled.
- If a preview stops reporting temperatures after an idle interval, select **Update reader** when offered. The fix requires administrator approval and preserves the account and driver.
- **Remove CPU temp** removes the registered service and its files with administrator approval. Use it before deleting the extracted application. Removal also verifies and cleans up any retained backup from the preview update.

If you already use LibreHardwareMonitor on this PC, GCM-90 labels additional readings from `http://127.0.0.1:8085/data.json` as **LHM**. This integration is optional. Leave **Run** off if the listener cannot be restricted to `127.0.0.1`, including when it shows `0.0.0.0` or `+`.

Enable Terminal, then press **START POWERSHELL**. Saved visibility never starts a shell automatically. It opens in your home folder, without a PowerShell profile, with the same privileges as GCM-90. Use Quick Launch's administrator option for a separate elevated shell. Commands you type can modify files and access the network like normal PowerShell. OSC clipboard requests from command output are disabled; manual copy/paste remains available.

![All seven lower panels, using simulated data](docs/monitor-deck.png)

*Actual WPF layout; all values in this image are demonstration data and the shell has not been launched.*

### Switch between current connections and recorded events in Globe

Turn on **Globe** and open **Details / Mode**. Globe remembers the selected mode. It does not save IP addresses or connection history.

- **Connections (TCP)** works as a standard user without Security log access. Cyan dots and the list group established TCP connections by remote IP at refresh time. Select a peer to see its connection count and remote ports. Connections to this PC itself, loopback, UDP and QUIC are excluded. Globe does not identify apps or websites.
- **Blocks / Failures** checks up to 1,000 Windows Security events from the last 24 hours. Yellow dots mark [blocked inbound connections (5157)](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-5157). Red dots mark [failed network logons (4625)](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-4625) of types 3, 8 and 10. Select a source to see reasons, timestamps and event record IDs. Successful logons, outbound blocks and loopback are excluded. These records do not identify attackers.

Choose **Get location data** to download the free [DB-IP City Lite database](https://db-ip.com/db/download/ip-to-city-lite) for both modes, about 60 MB compressed and 120 MB on disk. Downloading requires confirmation. IP lookups happen on this PC without uploading addresses. Select a point or list entry to see the approximate country or region. Private LAN addresses, reserved IPs and unresolved addresses appear only in the list. Geolocation cannot reveal a person's street address.

**Standard-user log access.** The log and offline database have independent indicators. If access is denied, select **Details / Mode → Blocks / Failures → Read log → Set up reader…**. Approve the Windows administrator prompt and verify the account shown in the setup dialog. Once installed, use **Read log** normally. Downloading the database again does not change permissions.

The optional GCM90GlobeReader service starts on demand under LocalService and exits after about eight idle seconds. Its service SID receives read access to the Security channel. User group memberships stay unchanged. Local applications running under the chosen account can read the filtered summaries (address, time, record ID, reason, ports or status codes). They receive no account names or raw records. One account per machine is supported. Windows policy may prevent access.

**Removal.** Before deleting the app, use **Details / Mode → Blocks / Failures → Remove reader…** as the same user and approve Windows elevation. This removes the service, its read grant and the installed executable. Deleting a portable folder alone leaves the service registered.

An empty event list may mean auditing was disabled, records expired, or a router blocked traffic before it reached Windows. The app does not enable auditing, change firewall rules or infer safety from an empty result. Closing, hiding or disabling the detail view stops the optional 30-second refresh. Observations remain in memory only. The public geolocation database is stored in the `geo` folder beside the app settings, outside `current/`.

![Globe evidence view with clearly marked fictional records](docs/globe-evidence.png)

### Compare startup entries with Autorunsc

Open **Security Radar → Autorunsc**. Choose **CSV読込** to read an existing local Autorunsc CSV, or **EXEを選んで取得** to select the Microsoft-supplied Autorunsc 14.3 x64 or x86 executable and collect once. Get it separately from [Microsoft Sysinternals](https://learn.microsoft.com/en-us/sysinternals/downloads/autoruns) and review Microsoft's first-run license prompt yourself. Each executable is checked against a known SHA-256 locally. Collection uses your normal account and the fixed options `-nobanner -a * -c`. It requests no VirusTotal lookup, upload, signature lookup or repair. Windows may resolve a network path already present in a registration during collection. CSV import only reads the selected file and treats all entry paths as text. A temporary verified executable copy is removed after the process exits.

Choose **比較基準にする** to retain the current rows, then read a second snapshot from the same machine, account and collection scope. Added, removed and changed registrations appear with their observed values. Access restrictions can limit the inventory. Cancelling or failing a read keeps the last result and reference. Closing this window discards both. The standard Radar refresh does not run Autorunsc. Saved CSV files remain under your control.

## Run

1. Download the Windows x64 ZIP from [Releases](https://github.com/tokumaru-labs/toku-control/releases/latest).
2. Extract the **entire** ZIP into a folder.
3. Run the **top-level `TokuControl.exe`**. Keep `Update.exe`, `current/` and the other extracted files together.

Windows x64; tested on Windows 11. The portable build includes .NET, so no
separate runtime installation, account or administrator privileges are needed.
This early release is **unsigned** and needs no installer.
Windows may show an unknown-publisher warning. Only run a download whose source
you trust; release assets include a SHA-256 checksum file.

## Controls

| Area | What it does |
| --- | --- |
| Audio | Master playback volume, mute and output peak meters (L/R on stereo devices). Select a device and press **SET OUTPUT** to switch. |
| Clock | LCD time/date, a 5-minute-step duration wheel, countdown bar and a growing Nemumaru hacker room. |
| System pulse | CPU/RAM history, system-drive capacity use, Windows/build, CPU, RAM, graphics and active monitor details. |
| Monitor deck | Seven monitors with individual and master visibility switches; selections persist. |
| Edit Home | Drag headers or use the arrows to reorder panels. The app saves their order and visibility. |
| CRT | Live scanlines, bloom, RGB edge, noise and vignette. `RAW` disables effects; `RESTORE` restores their defaults. |
| Drives | Optical-drive eject; tray close only where supported by the hardware. |
| Launcher | Explorer, Notepad, Calculator, Task Manager, all classic Control Panel items, Task Scheduler, Startup Apps settings, Command Prompt and Windows PowerShell. The two shells are new in 0.2.3. |
| Event log | Operation results, with explicit export using `SAVE`. |
| Updates | Startup checks for new stable versions; `+ updates` opens manual checking and the startup-check preference. `YES / UPDATE` downloads, verifies, updates and restarts. |

In the Clock Module, use the selector above the artwork to switch among **部屋** (room), **TRACE 端末** (terminal), and **宵環曼荼羅** (mandala). STAGE reflects earned rest days at 0, 1, 7 and 30 days. The clock’s Radar panel shows the last manual observation of protection, persistence, authentication and network sources. Select a group to inspect the underlying evidence and verification steps. Switching keeps the running timer and the earned days. Open **DETAIL** to compare the last six timer attempts in this app session: time used versus time planned, outcome, and matching numbered console entries. Use **← CLOCK** to return. Only the first start can type out. Reopening, cancellation and completion show immediate results.

The optional **20/5 ▶** button starts silent 20-minute focus and 5-minute rest periods that automatically alternate until RESET or exit. A completed break earns a local-day round; only the first completed rest of the day reveals another section of the museum painting. A missed entire subsequent phase stops the cycle without backfilling.

### Arrange the home screen

The clock and CRT settings share the main grid. The audio panel includes live output meters. Select a panel in the left menu to expand it, then use **+ local options** to return home.

- Drag a blue header onto the target panel. Hold near the top or bottom edge to scroll, or press Esc to cancel. **EDIT HOME** also provides ↑ and ↓ buttons for moving a panel earlier or later.
- Select any of the six main panels in **EDIT HOME** and press **DONE**. To place temperature readings at the top, enable Sensors under **+ monitor deck** and drag its header onto the first panel.
- The order and visibility persist across launches. **RESET ORDER** restores only the order. **PIN** keeps the console on top. The grid adapts to one, two or three columns.
- FILE DECK, DISK DECK and detailed Globe views open in separate windows when requested.

### Break timer

Choose 5–120 minutes with the wheel, a vertical swipe or drag, the arrow keys, or a tap above or below the selected time.
**START** begins a silent break and **RESET** cancels it. The timer continues if the clock is hidden or moved.
Completing a break earns at most one growth day per local finish date. The generated room art changes at days 1, 7 and 30.
Growth is stored locally up to day 365. Exiting the app ends an unfinished timer.
Closing the main window exits the application.

Click a Quick Launch button to open its tool normally. For **Command Prompt,
Windows PowerShell, Notepad, Task Manager and Task Scheduler**, right-click the
button (or focus it and press `Shift+F10`) and choose **Run as administrator**.
Windows handles UAC consent or administrator credentials; cancelling leaves the
console running. This choice applies to that launch only. The console itself
does not request elevation. Explorer, Calculator, Control Panel and Startup Apps
keep their normal Windows launch behavior and have no administrator menu.
PowerShell opens the built-in **Windows PowerShell**, not a separately installed
PowerShell 7. Both shells start in your user folder. Preview mode disables all launches.

![System and display details using demo data](docs/system.png)

*Demo values. Real use reads Windows and the active display configuration.*

## Local behavior and settings

GCM-90 has no accounts, remote-control server or application analytics.
Starting with 0.3.0, update checks contact the public GitHub repository over HTTPS.
Checks run on startup by default and can be switched off in `+ updates`.
Downloads happen only after `YES / UPDATE`. GitHub receives normal connection
information such as your IP address; device/audio data and settings are not uploaded.
Windows/.NET services such as OS error reporting remain governed by the operating
system's settings and vendor terms.

Settings are stored in `%LOCALAPPDATA%\TokumaruLabs\TokuControl\settings.json`.
These include panel order and visibility, window size and position, pin state, appearance and update preferences.
Operation logs remain in memory unless you export them; the updater also writes
local diagnostic logs. Exported logs or screenshots can
contain device/system information; review them before sharing.

To reset appearance and window settings, exit the app and move `settings.json`
aside. To remove the app, exit and remove its extracted folder. Windows volume,
mute and default-output changes persist independently; switch them back in the
app or Windows if desired.

## Limits

- **First upgrade:** 0.2.3 and earlier do not contain the updater. Extract 0.3.0 or
  later into a new folder once, then start its top-level EXE. Existing settings
  carry over. Future updates use the in-app prompt. Keep personal files outside
  `current/`, which is replaced during updates. Do not extract over an older flat ZIP.
- Update packages are checked with SHA-256 before installation. This checks
  integrity against the official release feed; it is not a publisher code signature.
  A writable local folder and enough disk space are required. Close other copies
  of GCM-90 before updating. Offline/rate-limited checks and cancelled or
  failed downloads leave the running version usable. File-lock problems may cause
  the updater to display an error and reopen the old version.
- Output switching changes the Console and Multimedia playback defaults, not
  the Communications default, microphone settings or per-app output overrides.
  It uses the undocumented Windows `IPolicyConfig` COM interface. Compatibility
  can change with Windows updates. Failures and unsuccessful rollback checks
  are reported in the UI.
- Audio peaks can be measured before master volume/mute attenuation; movement
  while muted is not necessarily an error.
- `DISK USED` is capacity use, not disk I/O activity. System graphs update every
  second. Detailed PC/display information is a snapshot; use `REFRESH INFO`
  after changing monitors or display settings.
- Optical tray commands do not prove physical tray position. Finish disc I/O
  before ejecting. Closing a tray is hardware-dependent.
- Mixed-DPI monitor transitions, Windows snap/maximize dragging, long-running
  sessions and all hardware combinations have not been exhaustively tested.

## Build and verify

Requires Windows and the .NET SDK pinned in `global.json` (10.0.405 or a later patch in the same feature band). Building the native PDF preview also requires Visual Studio 2022 or newer Build Tools with Desktop development with C++ and a Windows SDK including C++/WinRT.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1
```

The portable build is written to `artifacts/portable`. Tests need an interactive
Windows desktop. Native checks read OS state; audio writes, routing and drive
actions are tested using the simulated backend. See [verification scope](VERIFICATION.md).

`package.ps1` uses pinned Velopack 1.2.161 to build the update-enabled portable ZIP,
full update package, release feed and checksums in `artifacts/release-v<version>`.
It requires fresh output directories. See [release/update instructions](UPDATING.md).

`--preview --data-dir "<temporary-folder>"` opens a simulated audio/device
console. Its clock and system panel normally still read live data.
`--gallery-dir "<output-folder>"`, together with those two arguments, renders
documentation screenshots with demo values and exits.

The CRT shader source and compiled shader are both included. After editing it:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Compile-CrtShader.ps1
```

This uses the Windows `d3dcompiler_47.dll`; no extra shader compiler package is required.

## Security Radar

Intel Stream, below, fetches news only when enabled. The built-in Radar reads Windows data locally.

The **security radar** navigation opens a read-only, manual Windows inspection
window with an ATT&CK map, protection state, persistence comparisons,
authentication events and TCP/UDP snapshots. It needs no paid service or elevation.
See [coverage, limits, provenance and checks](docs/SECURITY-RADAR.md).

## Intel Stream

Open **+ intel stream**, check the sources you want, then enable **オンライン取得**.
The window starts offline each time. It fetches only checked feeds: [Hacker News](https://github.com/HackerNews/API)
top stories, [JPCERT/CC](https://www.jpcert.or.jp/rss/) advisories and weekly reports, and the
[Hugging Face Blog](https://huggingface.co/blog/feed.xml) including community authors.
Checking feeds needs no API key or subscription. Headlines advance independently of fetching;
click one to pause, inspect the destination, open the original in your browser, or save it.

While enabled and open, each checked source refreshes every 15 minutes. Turning a source off,
disabling the reader, or closing the window cancels its requests. **CACHE** and **あとで読む**
work offline with locally stored headline metadata (up to 32 per source and 64 bookmarks).
Full articles open only on request; no article bodies, telemetry or PC diagnostics are transmitted
by the reader. News is not a finding about this computer. Failed fetches show their status and
the last successful fetch time separately. HN timestamps describe the submission, not necessarily publication.

## License

Copyright (c) 2026 Tokumaru Labs. GNU GPL version 3 only, with a narrow
[.NET runtime linking permission](LICENSE-NET-EXCEPTION). Bundled Microsoft
runtime components keep their own licenses; see [third-party notices](THIRD-PARTY.md).

Please report reproducible problems through [Issues](https://github.com/tokumaru-labs/toku-control/issues),
including the app/Windows version and steps, with private device information removed.
