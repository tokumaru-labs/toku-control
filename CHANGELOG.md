# Changelog

## 0.10.0 - 2027-01-02

- **BYTE CITY LIVE** follows files added, removed, moved, renamed or resized under the selected local folder. The city, folder map, list and radar update together. Pause and resume with LIVE. Closing DISK DECK or switching to the demo stops monitoring.
- File types shape each district. Watch homes and businesses grow or shrink with file counts and sizes in the riverside, harbor and night views. Replay growth from an empty landscape at any time.
- Arrange the clock, CRT settings and other panels on one home screen. Drag headers to reorder them or use the arrows in Edit Home. The Audio panel includes left and right meters. The TRACE clock has more space for its status text.
- Switch Globe between current TCP connections and recorded inbound blocks and logon failures. A separate optional reader lets the app read the filtered events after initial administrator approval.
- Show supported GPU sensors and CPU package power without an extra app. Optional CPU temperature uses a bundled on-demand reader and driver, with administrator approval for setup and removal.

## 0.9.0 - 2026-12-30

- Drag across FILE DECK rows or upward from the space below the list to select multiple files. Use the bottom buttons or press F5 to copy or F6 to move within a drive.
- Choose **Skip** or **Save as** for duplicate names. Edit the suggested name or apply automatic numbering to the remaining conflicts. Existing files stay intact and folders are never merged.
- Review every conflict before the first transfer. Cancel the batch to leave everything in place, or check the completed, renamed and skipped counts in the status bar.

## 0.8.0 - 2026-12-23

- Explore files as buildings in BYTE CITY. Pick a size-ranked entry in the sky index to find its street address. A rescan of the same folder keeps addresses for surviving paths while the window stays open. RADAR still shows folder totals.
- Double-click an image to preview it, a video to play it in its default app, or a folder to browse it in FILE DECK. Right-click for Explorer and file actions.
- Select files with Ctrl, Shift and Ctrl+Shift across the map, plates and lists. Review paths, count and combined size before copying, cutting or moving items to the Recycle Bin. Delete opens a confirmation with Cancel selected. Demo and preview modes disable file actions.
- Copy or cut selections in the FILE DECK file list with Ctrl+C or Ctrl+X, then paste into Explorer.

## 0.7.1 - 2026-12-18

- Link individual BYTE CITY towers and DISK RADAR sectors to folders and their largest subfolders. Hover for rank and size, click for contents and double-click to browse in FILE DECK.
- Scale towers by folder size and add an FX switch for low-frame-rate beacons and radar motion.
- Rename the desktop interface to GCM-90 while retaining the TokuControl settings and update identity.
- Use the console scroll bar theme in DOS COMMANDER, respecting Windows high contrast.
- Review the scanned drive's Recycle Bin count and size before choosing to empty it. Cancel is the default. Recheck the volume identity and totals before proceeding.
- Reject update packages when the filename and advertised version do not match.

## 0.7.0 - 2026-12-17

- Explore local folder sizes in DISK DECK. Click a BYTE CITY building to update DOS COMMANDER and DISK RADAR, then open the folder in FILE DECK.
- Preview PDF pages, images, Markdown and text alongside the file list by default. Space or F3 opens a larger view. Shared paths, links, online-only files and PDFs over 64 MiB require an explicit preview.
- Match the console scroll bars to the CRT palette and keep system bars when Windows high contrast is active at startup.
- Check pixel buffer bounds and row pitch in the native PDF renderer. Require .NET 10.0.16 or later for portable builds and enable dependency auditing in CI.

## 0.6.0 - 2026-12-13

- Switch the interface between Japanese and English from the top of the console. Save for the next launch or restart now when idle.
- Open FILE DECK from Quick Launch or the sidebar. Browse one, two or four panes with tabs, favorites, filters and image or text previews. The transfer indicator shows the destination for copy and move operations.
- Common images, PDFs, plain text, audio and video open directly in their associated apps. Other file types, including programs, scripts and shortcuts, still require confirmation.
- The clock and audio meter remember individual moves and restore their attachment to the main window at startup. Improved positioning on displays with different scale factors.

## 0.5.0 - 2026-12-03

- A lower Monitor Deck adds network history, top processes, GPU engine/memory monitoring, optional local temperature/fan/power sensors, an interactive PowerShell terminal, a wireframe globe and a circuit animation. Existing SYSTEM PULSE remains available.
- Individual and master switches persist. Disabled/minimized/hidden monitoring stops; active shell sessions survive minimizing or navigation and require confirmation before closing.
- The terminal uses Windows ConPTY and VirtualTerminal 1.12.0. It starts only on an explicit button press, supports ANSI/Unicode, Ctrl+C, copy/paste and resizing, and blocks automatic OSC clipboard access.
- Added counter reset/PID reuse/GPU aggregation fixtures, native metric reads, WPF toggle/persistence/layout checks and a real PowerShell lifecycle check. Sensors use an optional LibreHardwareMonitor loopback connection; unsupported data stays unavailable.
- Globe maps existing inbound connection blocks and failed network logons, with IP, count, reason, time and record IDs. A separately downloaded DB-IP City Lite database provides offline approximate locations; observed IPs are never sent to a geolocation service. Missing access and absent evidence remain explicit. Pipes stays decorative and OFF by default.

## 0.4.1 - 2026-11-24

- The main console's About window (このアプリについて) identifies Tokumaru Labs as the developer, shows the application version and GPL-3.0-only license, and links to the official website.

## 0.4.0 - 2026-11-24

- Security Radar shows manually collected Windows protection, startup, authentication, network and recent Defender evidence. The optional Autorunsc view compares local startup inventories from CSV or a separately obtained Microsoft Autorunsc 14.3 executable.
- Intel Stream offers opt-in news feeds with offline history and bookmarks.
- The rest clock adds the Nemumaru room, TRACE, a mandala and an optional silent 20/5 Pomodoro cycle. Detached modules stay in place when the console moves.
- Users of 0.3.0 can install the update from **+ updates**. The portable Windows x64 ZIP also supports fresh installations.

## 0.3.0 - 2026-10-27

- New version available notification with Yes / Update, Later, download progress and cancellation. Accepted updates are verified, applied and restarted with settings preserved.
- Startup checks for stable GitHub releases, a manual updates window and a persistent startup-check toggle. No download or update occurs without Yes; preview and verification modes do not check online.
- Portable ZIPs now include a stable launcher, `Update.exe` and `current/`, using pinned Velopack 1.2.161. Users of 0.2.3 or earlier must extract this new ZIP into a fresh folder once.
- Added consent/cancellation/failure, real local feed/checksum, update-dialog and packaging checks. Updated network/privacy and release documentation.

## 0.2.3 - 2026-10-27

- Quick Launch adds Command Prompt and the built-in Windows PowerShell, starting in the user's home folder.
- Right-click or Shift+F10 opens an Open / Run as administrator menu for those shells, Notepad, Task Manager and Task Scheduler. Administrator launches use the Windows UAC flow; cancelling is logged without retrying.
- All nine shortcuts fit the existing panel. Preview mode blocks normal and administrator launches.

## 0.2.2 - 2026-10-25

- Quick Launch now opens Task Manager, all classic Control Panel items, Task Scheduler and Windows Startup Apps settings.
- Compact shortcut rows keep all seven targets inside the existing panel; preview mode still disables launching.

## 0.2.1 - 2026-10-21

First public release of TOKU CONTROL.

- Native Windows console with a CRT-inspired theme and original icon.
- Playback volume/mute, explicit default-output switching and peak meters.
- LCD-style digital clock with silent timers.
- Three equal-width modules stacked beside the main console; grouped dragging.
- Windows system information and active monitor details.
- Live CRT controls, saved window layout and appearance settings.
- Optical-drive controls and fixed local application shortcuts.
- English/Japanese documentation, GPLv3 licensing and a self-contained Windows x64 download.

See README for compatibility limits and unsigned-binary information.
