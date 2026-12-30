# Verification scope

This project has automated checks plus local Windows desktop checks. Passing
them is not a claim that every audio device, display layout or Windows build is supported.

The language check starts two preview processes with an isolated profile. It tests the selector at the minimum window size, cancel, saved choices, and the main console, guide and FILE DECK in Japanese and English. The service checks cover legacy settings, failed saves and restart arguments.

`verify.ps1` checks the PowerShell probe fixtures and the following fifteen reports in addition to the two language reports.

1. Service checks: settings, bounded log, simulated audio, output-routing behavior and launcher requests/cancellation.
2. Native UI capture: real audio/system reads without changing OS audio or drive state.
3. Preview UI capture: operations against a simulated backend.
4. Module checks: visibility, closing/recreation, pinning and module buttons.
5. CRT checks: individual rendered pixel changes, RAW/restore/dim, state persistence.
6. Layout checks: vertical-stack geometry, restore/persistence, and title drags with attached and detached modules.
7. Update dialog: offer/Yes button layout, Later without downloading, explicit Yes wiring and persisted startup-check preference.
8. Security Radar: manual navigation, evidence and reference snapshots, Defender history and local Autorunsc CSV comparisons.
9. Intel Stream: opt-in retrieval, fixture headlines, offline history and bookmarks.
10. Rest clock: duration controls, themes, earned growth and the silent 20/5 timer.
11. Monitor metrics: adapter resets/hotplug, elapsed-time rates, PID reuse, whole-PC CPU normalization, per-engine GPU aggregation, sensor JSON fixtures, old settings, native network/process/GPU reads and disabled collection.
12. Monitor UI: each checkbox, master switch, persisted selections, pause while inactive, two window widths, actual WPF captures and a real isolated PowerShell command/Unicode/ANSI/Ctrl+C/resize/stop/restart/exit check. Shell testing requires both `--preview --data-dir ... --monitor-check-dir ...` and `--terminal-smoke`; preview alone never starts it.
13. Globe: incoming/outgoing direction, failed/successful/network/local logon filtering, IPv4-mapped IPv6, private/reserved exclusions, deduplication, unavailable coordinates, XML bounds and native log access. UI checks use visibly marked fictional records. `--globe-self-test --globe-download-check --data-dir <isolated-folder> --result <file>` additionally downloads the official public database and tests offline decoding of a public test address. It never uploads collected addresses.

14. FILE DECK checks in temporary folders cover window reuse, pane layouts, tabs, filtering, previews, favorites, viewer confirmation rules, copy and move guards, and launch restrictions in preview mode. Range tests cover dragging from blank space, reversing direction and selecting across virtualized rows. Transfer tests cover skip, edited and automatically numbered names, mixed batches, late cancellation and destinations created during a prompt. The two public FILE DECK examples show simulated paths. Sending real files to the Recycle Bin and opening external apps are not exercised.
15. DISK DECK checks cover BYTE CITY addresses, sky rankings, hover and selection, Ctrl and Shift ranges, right-click targeting, batch guards, demo restrictions, synchronized tower and ring targets, motion, local totals, scan limits, cancellation and the handoff to FILE DECK. Recycle Bin checks use a test double for cancellation, volume substitution, changed totals, failure and rescan. The checks do not empty a real Recycle Bin.

The local standard-user test reported Security log access denied. Parsing was verified with event fixtures; this does not claim that actual incoming attacks were observed. The optional live database download and local lookup passed with DB-IP City Lite's December 2026 database.

Sensor parsing is tested against the upstream `/data.json` shape; this is not a claim that every hardware sensor or a physical fan was tested. GPU availability depends on the driver. Captures under `artifacts/` may contain local process/user information and are not published. `docs/monitor-deck.png` contains only simulated data.

For the 0.9.0 release, use the public 0.8.0 user ZIP as the input to
`verify-update.ps1`. Run against the final local candidate feed in an empty
test directory and check the resulting version, native restart and retained settings.

The service checks also exercise the production update session with controlled
backends: explicit consent, duplicate requests, cancellation, network failure,
settings-save failure, shutdown prevention and the save/apply/restart order.
A real Velopack local feed verifies newer-version discovery, package SHA-256,
corruption rejection and no downgrade. Invalid identity/path/hash/size metadata
is rejected. UI screenshots use a simulated future offer, not a published release.

For 0.3.0, `verify-update.ps1` also applied the candidate package over a disposable
0.2.99 portable fixture on the development Windows PC. The runner links the
production updater source and supplies a local feed only in the test project.
The native Update.exe waited for the runner to exit, replaced current/, and
restarted the real candidate app, which rendered its gallery and exited.
The installed manifest and binary version changed to 0.3.0; the startup-check
preference, CRT mode, bloom and text-size settings were retained outside current/.
No user's existing installation or settings are used by this test.

This is not a claim of validation for power loss during replacement, every
antivirus/file-lock combination or every Windows installation. Download failures
and corrupt packages are covered; native failure recovery for all environmental
conditions has not been exhaustively exercised.

Native and preview UI captures also check that all ten Quick Launch buttons
fit without overlap in the home/launcher views, scaled rendering and the small window.
Button/menu wiring is exercised with a recording process starter: normal clicks,
context-menu Open, administrator requests, preview blocking and UAC cancellation.
Service checks also cover fixed Windows paths, shell working directories,
unsupported elevation, access-denied failures and no automatic retries.
These automated checks do not launch programs or approve UAC; native shell
launches and actual UAC consent/credentials require a separate desktop check.

For 0.2.3, both shell executable requests were also started on the development PC
with temporary commands that recorded their working directory and exited. Both
reported the user's home folder. The context menus were rendered and inspected.
Actual UAC consent/credential entry and an elevated shell token were not exercised;
administrator request construction and cancellation were checked with simulated starters.

For 0.2.2, actual Quick Launch button clicks opened Task Manager, the classic
All Control Panel Items view, Task Scheduler, and Settings > Apps > Startup on
the development PC. No task or startup configuration was changed during this check.

All require a Windows interactive desktop. The rendering tests are not intended
for a headless Linux runner. `--preview` does not make the normal system panel's
values fictional; only the explicit gallery capture replaces displayed values with demo data.

The module check uses actual window frames for toggle, detach and reattach behavior.
In a separate Windows preview, dragging the main title by (+112, +46) physical pixels
moved the adjacent clock by the same displacement while the detached meter stayed at
its original coordinates. Two clicks on METER hid it and showed it again.
The WPF checks also cover a reachable title at the work-area boundary on hide/show
and close/reopen, and recovery when a module is completely off screen. A known
limitation in the existing settings path is that closing a minimized module can
save minimized coordinates for the next launch.
Actual default-output switching and rollback were checked on the development
PC; optical eject worked there, while tray close was unsupported on that drive.

Not verified exhaustively: hardware hot-plug during operations, optical-drive
access-denied/timeouts under real hardware faults, mixed-DPI Windows monitor
transitions, snap/maximize dragging, long-running sessions and other machines.

Raw verification reports and captures are generated under `artifacts/verification`
and ignored by Git because they can contain machine/device information.

Intel Stream is included in `verify.ps1` and Windows PR CI using deterministic
HTTP responses. The WPF check covers opt-in, source isolation, RSS/RDF and HN parsing,
paused playback, safe links, saved headlines after reopening offline, and a late response
after cancellation. It waits for WPF timer ticks to advance and pause the stream
and checks that two readers updating the same profile retain both bookmarks and feeds.
CI does not depend on external news services. For a manual live
check, run the built EXE with `--preview --data-dir <isolated-test-folder> --intel-live-check-dir <report-folder>`.
This explicit check uses the three real public feeds with simulated audio and writes its own JSON report and screenshot.
