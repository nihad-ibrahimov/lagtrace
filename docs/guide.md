# LagTrace user guide

When a Windows app freezes and then catches up, click the timeline to see which processes were busy at that moment.

## One-click mode suggestions in 0.15.0

Open a game or start a linked Blender render. A lower-right notification offers to start the matching mode for this session. Clicking the card or its start button dismisses it without opening the main window. **Not now**, **×**, or waiting 18 seconds leaves your settings alone. No configuration is required.

- **Gaming Mode** ends when that game exits. Suggestions use the existing detector, even if game reports are off. The suggestion itself does not start a recording.
- **Rendering Mode** follows the start and end of a linked render. Without a Blender link, an open Blender window offers an app session instead. That fallback ends when Blender closes. Connect Blender and restart it for render-specific timing.
- **Battery Saver** is offered once per unplugged period when the reported charge is at or below 25%. Reconnecting AC power ends the battery session. An ongoing game or rendering mode can remain active.
- **Quiet Mode** is offered when local quiet hours begin while LagTrace is running, outside a game or render. It ends at the end of the schedule.

Use **Smart Profiles → End session** to undo a suggestion early. A click never enables a permanent rule. If the preset already has a list, it controls only that list. Otherwise, the one-time policy applies to background processes named chrome, msedge, firefox, brave, opera, vivaldi, OneDrive, Dropbox or GoogleDriveFS. The foreground EXE is excluded. An active session can have zero eligible processes and will also detect apps opened later.

Clear **Suggest modes** on the Smart Profiles page to mute notifications. This setting is stored locally as `mute-profile-tips`. Previously accepted sessions can finish normally. Enabled automation for the same trigger takes precedence. Suggestions are checked approximately every two seconds. Exclusive full-screen games can hide desktop notifications.

## Smart Profiles in 0.14.0

Open **Smart Profiles**, choose **Choose apps** and add a background application using **Running apps** or **Add EXE**. Save the profile, then use **Run now** for one session or enable **Run automatically** in its editor. All four presets start off with no targets.

| Preset | Automatic trigger | Default policy |
| --- | --- | --- |
| Gaming Mode | A game detected by LagTrace, including Manage games rules | Below normal |
| Rendering Mode | A render in a connected Blender instance | Below normal |
| Battery Saver | Windows reports battery power | Low + EcoQoS |
| Quiet Mode | Local time from 22:00 through 07:59, editable | Low + EcoQoS |

**New rule** can use any preset trigger or watch a chosen EXE while it runs or holds focus. Times use the 24-hour clock and can cross midnight. Use a different EXE for the trigger and each background target. Up to 32 profiles including presets and 24 targets per profile are supported.

### Connect Blender

In **Rendering Mode**, select **Connect Blender** for the desired version. This writes a small startup script to `%APPDATA%\Blender Foundation\Blender\<version>\scripts\startup\lagtrace_render_signal.py`. Restart Blender after connecting or disconnecting. The link is separate from saving or enabling a profile. It signals only render start, completion and cancellation through a local Windows event scoped to the Blender process. No project data is sent. Custom user script paths and modes that skip startup scripts can prevent detection. For other renderers, use an app trigger or run the profile manually.

### What changes

The monitor checks about once a second. Very short renders may finish between checks. Matching uses the local executable path. Matching processes under your account and Windows session are adjusted together, including those started later. The foreground application's EXE is excluded. Windows components, critical processes, real-time priorities, inaccessible processes and LagTrace itself are skipped. Avoid choosing essential services or time-sensitive audio and recording tools.

**Below normal** and **Low** change Windows CPU scheduling priority. **Low + EcoQoS** also requests an energy-efficient scheduling policy where Windows supports it. It falls back to Low on unsupported devices. These settings do not cap CPU usage, change the power plan or control fan speeds. Results depend on workload and hardware.

The lowest requested priority wins when profiles overlap. The monitor never raises an already lower priority to start a profile. Ending a manual run returns control to automatic rules. **Turn all off** also disables saved triggers. **Pause** or locking Windows ends manual runs and releases settings until monitoring resumes. Closing the window hides LagTrace in the tray while tracking or profiles are enabled. Use **Exit** in the tray to stop it.

A local helper holds each process handle and restores the original priority and any EcoQoS setting it changed. If another tool changes the priority during a run, LagTrace leaves that priority alone. If the main app closes unexpectedly, the helper restores settings on loss of the connection. Forcibly terminating the helper itself or ending the whole process tree can prevent cleanup. Restart an affected background app if that occurs.

Profile names, EXE paths, actions, schedules and enabled states are stored locally in `%LOCALAPPDATA%\LagTrace\smart-profiles.json`. Manual overrides are temporary. The helper uses the same account as LagTrace and requests no elevation.

## Performance review in 0.17.3

**Why did I lose FPS?** needs 30 frames across 10 measured seconds. A dip is a hitch or FPS at least 20% below the session median. **Evidence** jumps to the dip. Each hardware sample within one second counts once. A clue needs 20% coverage among measured dip samples. With four or more steady observations, the signal must occur over ten percentage points more often at dips. Sampling can miss brief events.

- **CPU** shows the busiest logical processor. The highest current core reading supplies the hottest core. That core may differ from the busiest thread.
- **GPU** uses the first NVIDIA device available through NVML. Otherwise LagTrace tries AMD Radeon, preferring a Radeon RX over integrated Radeon graphics. It monitors one adapter at a time. If neither backend finds a device it can read GPU #0 from HWiNFO. The delta uses two readings from the same sample. VRAM pressure uses device-wide allocation of at least 92%, which can include caches.
- **Power** separates thermal and power flags. GPU loads below 20% are excluded from limit attribution. AC status cannot measure adapter wattage. DPC and interrupt CPU time can flag driver activity but cannot identify a specific driver or measure individual interrupt latency.
- **Check SSD** reads Windows storage counters on demand. Some drives expose only health. No elevation is requested. Separately, the live SSD row shows the highest current primary or composite SSD temperature and its peak over up to 60 recent samples. Controller readings and unrecognized disks are skipped. NVMe models can be matched locally against Windows device names. The SSD row does not identify a specific Windows disk number.
- **What changed on my PC?** compares the same game. GPU cooling uses similar power (±10%) and load (±5 percentage points). CPU cooling compares similar package power. Trends use 3–6 earlier sessions with at least 60 measured seconds each. Scene and settings can differ. **Keep on this PC** retains sessions across restarts including the GPU model and, for NVIDIA, the driver version. Changes require inventory checks between sessions.
- **Upgrading from 0.17.3 or earlier?** [Download 0.17.3.1 manually](../README.md#upgrade-from-an-older-version). The previous updater skipped four-part tags. The new updater checks all four parts of the Windows file version.
- **Settings → Daily check** contacts GitHub for stable versions outside game recordings. Requests include the app version. Reports stay local. Turn it off for manual checks. Choose **Later** for a day or **Skip version**. Confirm download and restart after saving sessions. Automatic replacement requires a standard user, writable folder and original LagTrace.exe filename. It verifies size, GitHub SHA-256, product and version. This check does not establish publisher identity. A .previous file allows recovery. A failure to start the replacement restores the old file.

## Thermal Detective in 0.13.0

Open **Thermal** for live readings. Open a completed game report and select **Thermal Detective** above the timeline for peak temperatures, clock speed, fan readings, power and thermal limits. Choose an event time to compare the frame and network data around that second.

LagTrace samples roughly every two seconds during a game recording or while the Thermal page is visible. It stops when paused or locked. Network-only recordings and imported frame CSVs have no hardware data. The live page keeps up to 60 recent samples. Each device graph shows temperature when available and clock speed otherwise. The report shows independent peaks, which can occur at different times. A dash means the channel was unavailable.

- **Windows** estimates CPU speed from the processor performance counter and nominal frequency. Hybrid cores and boost states can affect this estimate. A generic ACPI thermal zone is never treated as CPU package temperature.
- **NVIDIA** uses the driver’s NVML for the first NVIDIA GPU. Temperature, graphics clock, utilization, power and fan support vary. The first fan may report RPM or a percentage of its intended speed. Notebook firmware often hides fans.
- **AMD Radeon** uses [LibreHardwareMonitor 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Gpu/AmdGpu.cs) and the AMD display library on Windows x64. Start with **Thermal → GPU · Radeon**. Check GPU temperature and **Hot spot** against the GPU and junction readings in AMD Software at the same time. Compare on a single GPU and allow a few seconds for sampling. Load, core clock, GPU package power, fan RPM and VRAM appear when reported. Package power can differ from board power. Zero RPM is valid. Thermal limit status stays unknown without an explicit flag. This path needs no CPU service. The RX 6700 XT test uses simulated readings.
- **Thermal → Set up CPU** asks for one Windows administrator approval. Starting with the 0.17.3.1 portable build, setup installs the signed [PawnIO driver](https://pawnio.eu/) if missing, then configures the on-demand CPU reader for this account. Existing drivers are left in place. If prompted, restart Windows and return to Thermal. If setup is still offered, finish it there. No installation occurs at launch. Skipping or cancelling setup leaves GPU and SSD monitoring available.
- **Driver details.** The unmodified [PawnIO Setup 2.2.0](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0) installer is included in the EXE. The preparation script checks the publisher and SHA-256. Setup checks the embedded file and staged copy against that same hash, and runs the official edition offline. It never enables unrestricted mode. If Windows blocks the driver, keep the protections enabled and skip CPU setup.
- **CPU reader.** [LibreHardwareMonitor 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6) reads supported processors. The service runs as LocalSystem from Program Files on demand. The selected account can start it and query its status. Its local pipe returns the package and hottest-core temperatures. The app disconnects after about seven seconds without the Thermal view or a game recording, and immediately on pause, lock or exit. **Stop CPU** suspends readings for this session. **Settings → Remove CPU service** keeps the shared driver. You can uninstall PawnIO separately in Windows Settings if other apps no longer need it. With PawnIO installed, **Allow once** starts a temporary helper with a Windows prompt each time. See the [license and source notice](../third_party/LibreHardwareMonitor-LICENSE.txt).
- **GPU hot spot** uses the reported GPU junction on Radeon or paired NVAPI temperature channels on supported GeForce RTX 20, 30 and 40 series cards with an unambiguous model match. Driver interfaces can change. LagTrace skips unrecognized layouts, ambiguous devices and invalid pairs. It never substitutes memory junction or a fixed offset. NVIDIA die temperature remains available independently via NVML.
- **SSD** uses Windows read-only temperature queries on local NVMe devices and eligible ATA drives that report no seek penalty. The NVMe SMART composite temperature is a fallback. Primary readings refresh every ten seconds, with a longer retry interval if unavailable. Secondary controller readings are excluded. A cache entry can repeat across several two-second samples.
- **Optional fallback sensors** come from [HWiNFO](https://www.hwinfo.com/) on the same PC. Launch Sensors-only mode and enable **Shared Memory Support** in Settings. Keep the sensor window running. The free edition limits shared memory to 12 hours at a time. If sharing expires, enable it again. Direct CPU, paired GPU and SSD readings take priority. A unique GPU model match allows a shared temperature pair to fill in a missing hot spot. On multi-GPU systems the monitored adapter may differ from the game's rendering adapter. GPU monitoring does not install drivers, set fan speeds or change clock settings.
- **Thermal limits** count samples with an explicit thermal flag, including NVIDIA software or hardware thermal slowdown. Power limits and idle clocks alone do not qualify. The coverage count shows how often a flag was available. Sampling can miss brief events. A flag cannot by itself identify the cause of a hitch.
- **Clock drops** compare three consecutive samples against the median of five preceding stable samples. All three must be at least 15% lower. Load needs to stay at 20% or higher within a 15-point range. The report links to the largest qualifying drop per device.
- **Long sessions** compare median per-second FPS for the first and last five minutes. At least ten minutes and 240 seconds of frame data in each window are required. Loading screens, scene changes, background work and power policy can all affect this result.

**Export CSV** includes separate columns for available thermal data and leaves missing samples blank. Game reports stay in memory unless you enable **Keep on this PC**. Older reports remain readable.

## Freeze Autopsy in 0.12.0

### Game reports

Open **Game & ping**, choose a completed report and select **Freeze Autopsy** on the timeline. The example uses simulated measurements. The panel appears when frame timings include at least one hitch. With no frame data, CPU or ping measurements alone cannot establish a rendering freeze.

Consecutive seconds containing slow frames form a burst. The panel starts with the longest recorded frame. Choose **Earlier** or **Later** to move through bursts in chronological order. Select a hitch in the chart or event log to follow it. Selecting a second without a hitch restores the worst burst. **View peak** focuses the longest frame in the selected burst.

Each side uses the median of up to five consecutive seconds with frame data and no hitch. A gap or another burst ends that side. The middle column shows the highest recorded value per metric. A long frame can span multiple seconds and appear in a single bin. Counts describe samples, not time spent frozen. Ping uses successful replies only. A timeout can still appear in the evidence.

New game reports include system memory usage and disk busy percentages from the existing Windows sampler. Older captures and imports can omit these columns. The timeline CSV appends MemoryPercent and DiskBusyPercent. Background app names are excluded. The same optional history settings still apply.

### Desktop apps

**Incidents → Freeze Autopsy** opens the latest confirmed stall with replay data or a labeled example. Use **Why?** to open another stall. The table compares up to five adjacent responsive checks on each side with the peaks during missed checks. A change of foreground app is labeled. A gap or missing follow-up readings cannot establish recovery. Manual marks and snapshot-only records do not have an automatic freeze interval.

Values in a column can peak at different times. Timings and processes suggest what to test next. They cannot identify a cause on their own. **Export redacted report** includes the measurement table without process names.

## Internet Detective in 0.11.0

Choose **Internet → Run 30 s test** to send a ping each second to 1.1.1.1 and the initial IPv4 gateway if available. The live graph plots internet in blue and gateway in gold. The test continues in the tray. Cancel, pause, locking Windows, exiting or starting a game recording stops it. Only the latest completed standalone test is held in memory until you clear it or exit. **Export CSV** saves a separate copy. **Try example** uses simulated readings offline.

With ping enabled, **Game & ping** includes Internet Detective in each finished report with network readings. **Latest game ping** opens the most recent such game. These reports reuse recorded measurements, including in history. No extra game probes or permissions are needed.

After five replies on a path, a timeout or a reading at least 30 ms above that path’s median is flagged. P95 is the nearest-rank 95th percentile of successful replies, shown from 20 replies. Timeouts exclude local errors. **Inspect** selects the end of the longest internet timeout streak, otherwise the highest internet spike or a gateway event. Missing samples break streaks.

- **Both** means a gateway and internet spike fell in the same second. Test a wired connection to check the local link.
- **Internet only** requires a normal gateway response and enough gateway replies to compare. Without those it counts as unpaired.
- **Gateway only** can happen if the router deprioritizes ICMP. A stable baseline above 120 ms on the internet path is highlighted separately.

This comparison cannot establish an ISP fault or measure game server latency or packet loss. A VPN or network switch can change your route. Start a fresh check after switching networks.

## Background activity in 0.10.0

Select a hitch in **Event log** or use **Worst hitch** after a game. Under the timeline, **Background activity** shows changes that occurred in the same sampled second. Click a row to zoom or **Show overview** to return. In the overview up to three app and metric pairs are ranked by how often they appear among the retained matches. The timestamp for each pair opens its longest matching hitch. **Game & ping → Example** includes simulated matches. Imported CSV data and older sessions have no per-app data.

While capturing frames, LagTrace samples background processes at about one-second intervals. It groups readable processes by executable name and excludes the game, foreground application, LagTrace and PresentMon. Process membership changes and measurement gaps reset that application's comparison window. If an app just started or exited, the relevant increase may be missed. Intervals are aligned by midpoint to the same monotonic time base as frame times.

- **CPU** uses total machine capacity. LagTrace flags an increase of at least five percentage points and at least 50% over the previous five-sample mean. A rise from 10% to 15% is five percentage points.
- **I/O** covers process reads and writes. It must rise by at least 10 MiB/s and at least double its previous five-sample average. Transfers can include files, devices and the network. The disk busy percentage is system-wide.
- **RAM** means working set. LagTrace flags growth of at least 64 MiB since the prior reading after the five-sample baseline. Shared pages can count more than once across processes. The RAM percentage in the heading is system-wide.

Only hitch seconds with at least one stable application baseline count as sampled. If more than one app qualifies for a metric, the largest increase is shown. Details are kept for the 120 longest matched hitch seconds. Timing alone does not demonstrate that an app caused a hitch. Repeat the same scene with one optional workload paused to check whether the pattern repeats.

Reports include the names of flagged applications if **Keep on this PC** is enabled. CSV export does not include these names. Turning off game report storage does not change the separate Monitor history.

## Session history in 0.9.4

**Game & ping → Session history** shows the last three completed game reports. Once there are more, select **View all** to see up to 20 and filter by game. Choose a row or **Open latest** to inspect a report. Each report with comparable readings shows changes from the previous saved session with the same game name. Hover over a change to see both values. **Open previous** opens the earlier timeline.

Hitches per minute is the number of slow frames divided by recorded minutes. This normalizes session length, but different maps, frame caps, settings and background tasks still affect the comparison. Frame thresholds can differ between sessions. The comparison omits metrics missing in either recording. The ping is to a reference address and may differ from your in-game ping.

Sessions stay in memory by default. **Keep on this PC** saves the current list and future completed game reports as compressed JSON in `%LOCALAPPDATA%\LagTrace\game-sessions`. These files contain game names, dates, summary metrics, one-second timeline readings and any flagged app names and activity changes. They are local and unencrypted. No CSV imports, sample reports from **Example**, or standalone network tests are added automatically. Once 20 reports are stored, a new one replaces the oldest.

Use **×** on a row to delete that report. Turning off **Keep on this PC** removes saved copies after confirmation and retains the in-memory list until exit. **Settings → Clear history** removes the game list along with the other local history. CSV files you exported remain separate.

## Automatic game reports in 0.9.3

Use **Game & ping → Enable game reports**. On older CS2-only installations, choose **Enable all games** to expand coverage while keeping the current ping choice. You can pause, disable recording or toggle ping. Optional ping probes go to your gateway and 1.1.1.1 each second. This measures a reference route, which can differ from your game server.

Launch games as usual. With automatic reports enabled, closing the main window with × hides it in the tray. Use the tray's **Exit** command to quit. **Startup detective** offers optional launch at sign-in. Sign-in and launch are silent, including upgrades from ask-at-sign-in mode. **Allow once** starts a temporary FPS helper after a Windows prompt. It validates the session, game and process start time and exits with LagTrace. **One-time FPS setup** requests admin approval to add your Windows account to Performance Log Users. Other apps under that account gain tracing access too. Sign out and back in. **Remove FPS access** reverses the membership granted through setup. Sign out and back in after removal. Managed devices may restrict tracing. CPU and optional ping recording work without the permission.

Every two seconds while idle, LagTrace checks visible windows in your Windows session against common game names, game engine window classes and store folders. It skips common launchers, browsers and utilities. It can miss games and occasionally pick the wrong process. **Manage games → Add game EXE** includes the exact game file on subsequent launches. **Ignore EXE** excludes a path and **Remove** restores automatic behavior. Paths are stored locally in %LOCALAPPDATA%\LagTrace\game-rules.txt. The mode and ping preference are in game-mode.txt in that same folder.

One game is recorded at a time. Existing manual runs take priority. Alt+Tab and minimizing leave a recording running. The game process exiting ends it, even if its launcher stays open. Rounds in the same process share a report. Each run lasts up to six hours. Automatic capture uses 0.01 ms bins for lows and hitches. Manual stop, pause or screen lock interrupts the recording. Reopen the game to begin a new one.

Click the bottom-right alert within 20 seconds, right-click the tray icon and choose **Open last game report**, or use **Game & ping → Open latest**. See [Session history](#session-history-in-094) for retention and local storage. **Export CSV** saves a one-second summary, separate from raw PresentMon CSV input.

Run `dotnet run --project tests -c Release -- --game-auto` to check simulated game sessions, a real test process, detection rules and the non-elevated helper.

## Inspect a session in 0.9.2

Select **Worst hitch** or an **Event log** row to focus the chart on that second. Use **Frames** or **Network** to filter the log. Each row is one second and can contain multiple slow frames. **Details** explains what counts as a hitch or a ping spike.

Click the timeline to pin a reading and use the left and right arrow keys to move a second at a time. Switch between the full session, 60 seconds and 15 seconds when the recording is long enough. **Reset** clears the pin and zoom. On the frame chart, **Log scale** means large outliers are compressed vertically so smaller fluctuations remain visible. The readout and CSV retain the underlying values.

## Game & ping in 0.9

1. Choose **Game & ping**. **Example** shows simulated data and sends no probes. Start a game and choose its process from the **Network only** menu. Enable ping for a joint recording, or use **Start ping test** on its own.
2. Play for a few minutes. **Stop** ends the run. Pause, Windows session lock, and exit also stop it. Regular tests run for up to ten minutes. Recognized game processes use the game session limit. Hiding in the tray keeps it running. The first frames may take a moment to arrive.
3. Hover over either plot to compare the same second across both. Gaps mean no reading. A cross indicates a timeout. **Export timeline** saves one row per second, without process names or addresses. The current session stays in memory until replaced, cleared or closed. The normal monitor has its own history.

**Game Detective.** The bundled [Intel PresentMon 2.6.1](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1) console needs Windows ETW access (Performance Log Users or administrator). LagTrace starts the helper for the selected process only, with input tracking disabled. The first use extracts the helper and its licenses to %LOCALAPPDATA%\LagTrace\PresentMon-2.6.1. Its SHA-256 is checked before use. See [license](../third_party/PresentMon/LICENSE.txt) and [third-party notices](../third_party/PresentMon/THIRD_PARTY.txt). To build without downloading the helper, skip prepare-presentmon.ps1 in a clean checkout. If live tracing is unavailable, use **Import CSV** with PresentMon time in seconds and msBetweenPresents or FrameTime. Imports accept up to 128 MiB. Analysis uses the first 10 minutes, up to 600,000 samples and the busiest process and swap chain. Imported captures have no associated network run.

FPS describes presentation intervals. Displayed frames may differ. Average FPS equals 1000 divided by the mean frame interval in ms. The 1% and 0.1% lows use the slowest fraction of intervals rounded up, with minimum sample counts of 100 and 1000. From 30 intervals onward, a hitch exceeds both 33.33 ms and 2.5 times the median. These thresholds are heuristics. Loading screens, multiple swap chains or a change of focus can affect results.

**Internet Detective.** A network run sends an ICMP echo every second to 1.1.1.1 and, when available, the IPv4 gateway for that route at startup. Targets can see normal network metadata. No game data is sent. A timeout after 800 ms counts as unanswered, and probe errors are excluded. Jitter is the mean absolute difference between consecutive replies without gaps. With five or more replies, a timeout or a reading at least 30 ms above the median is flagged. A gateway or endpoint may deprioritize ICMP. The test cannot measure actual game packet loss.

**Lag correlation.** Frame timestamps use the Windows performance counter, ping uses the probe start, and CPU uses the monitor sample. The comparison uses one-second bins. A nearby spike may fall into an adjacent bin. Overlap alone cannot prove cause. A joint gateway and internet spike warrants a local link check. Repeat an isolated frame hitch with overlays or background tasks closed.

## Insights in 0.8

Open **Insights → Ask about this PC** to investigate recorded activity in plain English. A small local classifier uses normalized keywords, weighted text similarity and supported time filters to select a query. Responses come from the measurements on this PC. Questions are never stored or sent to a model. This tool supports a limited set of subjects and can misunderstand an unfamiliar phrase. Check the period and use **Inspect evidence** when available.

Try these questions

- Why was my PC slow yesterday evening?
- Which app freezes most?
- Is my RAM enough for my workload?
- Did the latest Windows update affect performance?
- Any memory leaks?

Time filters for events include today, yesterday, morning, evening and the last hour. Morning covers 06:00 to noon and evening starts at 18:00 local time. Event queries use retained automatic incidents. Longer-term totals can differ after older snapshots are pruned.

### Investigate a short freeze

**Insights → All tools** opens the following checks. The sidebar stays the same.

| Tool | What it measures |
| --- | --- |
| Hidden delays | Disk response, CPU time spent on deferred procedure calls and interrupts, queued work and paging reads. Also appears in new incident replays. |
| Memory leak hunter | Sustained growth in private committed memory within a stable process group. |
| Background activity | Apps using CPU outside the foreground for at least ten minutes. |
| Early warnings | Previously repeated lead-ups that match current conditions for the same foreground app. |
| Startup detective | First busy observations, estimated CPU demand and time until 20 consecutive steady checks during the first five minutes after boot. |
| Network | Adapter throughput, available Wi-Fi signal and established TCP connection counts by app. The optional external test is separate. |
| Change timeline | Detected software changes, reported Windows updates and errors, checkpoints, fix notes and observed stalls. |
| Weekly health report | A rolling seven-day view and an automatic aggregate for the last completed calendar week. |
| A/B performance lab | Two labeled runs with mean CPU, memory, disk response, stall counts and foreground app overlap. |

**Memory and background.** Process memory is sampled every 30 seconds with the existing process scan. Up to 361 observations per group and 160 groups remain in memory. The tracker skips groups below 20 MiB and starts a fresh sequence when the process membership changes. A candidate needs 15 minutes, growth of at least 100 MiB and 25%, mostly rising block medians and no major release. A cache or a workload change can produce the same signal. Compare a repeatable task with an idle interval before diagnosing a leak. Background CPU uses the top process list and is a lower bound. A task performing useful work can stay out of focus. LagTrace never terminates a process. Pause or a long sample gap resets session trackers.

**Driver latency.** Open **Thermal → Scan drivers · 15 s** or start the scan during a live game recording. Approve the temporary Windows prompt and reproduce the stutter. Cancel to stop early. The scan uses [TraceEvent](../third_party/TraceEvent-LICENSE.txt) to observe DPC and ISR callbacks in memory. It adds no permanent privileges and writes no ETL file. The list ranks up to 64 module and callback pairs by longest execution time. Hover for the peak time and cumulative duration. Unresolved callbacks and lost events reduce coverage.

A shared framework such as dxgkrnl.sys or ndis.sys may serve many devices. A callback measures execution time. It cannot measure the time waiting to run or prove which device caused a freeze. The latest scan keeps module peaks and short time windows in memory. Game reports can highlight a peak in the same second as a hitch. An incident can show nearby peaks within one second of the sampled interval. These hints require overlapping recordings and disappear after a restart.

**Hidden delays.** A clue is stronger if readings are sustained, unusual relative to the pre-stall period and lower after recovery. Disk latency is the peak of interval averages. DPC and interrupt counters measure the percentage of CPU time spent handling those tasks. They cannot measure individual interrupt duration or identify a driver. Paging reads can include file-backed data. Missing counters are left blank.

**Early warnings.** The local rule checks for elevated CPU, memory, disk, disk latency or DPC time in four of five recent samples. It requires at least three matching pre-stall traces, coverage of 70% or more of usable traces and lower rates in earlier control samples. It cannot predict the exact time or probability of a freeze. Notifications are off by default. Enable them in **Memory & background** with desktop alerts enabled. There is a 30-minute cooldown.

**Startup.** Launch at sign-in is optional and off by default. The button in Startup detective changes the current user's Windows Run entry for this exact EXE. Disable it there before moving the file. Launching after sign-in can miss earlier work. The first busy observation may follow the actual process launch. No reboot is required to use other tools.

**Network.** Viewing the page reads adapter and TCP counters locally. Wi-Fi signal may be unavailable if Windows restricts access. No network endpoints are saved. **Run internet test** requests a DNS lookup of example.com and sends five ICMP pings to 1.1.1.1. These services can see the usual network metadata. A DNS result can come from cache and some networks block ICMP. The results describe one path.

**A/B lab.** Start run A, switch to the task, finish A, make one change and start B. Repeat the same workload, then finish B. The lab excludes LagTrace itself and unknown window checks. It requires at least 120 checks per run, at least 70% foreground application overlap and similar run durations before describing the CPU difference. Different tasks within an app may still bias the comparison. A restart pauses an active run. Run labels and counters expire after seven days. Use **Discard** to remove them sooner.

## From a slowdown to a testable change

1. When something feels slow, press **Ctrl + Alt + L** or select **I felt lag** in Monitor or the tray menu. Open **Incidents → Review** for up to 60 recent samples. A manual mark never increments the measured stall count. The shortcut works while monitoring, including in the tray. Pause releases it. If another program uses the shortcut, the button still works. Disable the shortcut in Settings.
2. Open **Insights → Explore patterns**. Start with **Freeze fingerprints** to find other stalls in the same app with similar resource pressure, timing and duration. **View group** opens the individual records. A steady high load, a brief spike and a sustained rise have different profiles. Records without a replay form separate groups.
3. Check **Pattern detective**. A process busy during most stalls is more interesting if it rarely appears busy while the same foreground app responds normally. For example, if backup activity repeatedly overlaps with a freeze, try repeating the same task outside the backup window.
4. After changing one thing, open **Insights → Did my fix work?** or **I've applied a fix** below an incident. Choose the app and power source, optionally add a short note and start the comparison. Repeat similar work. The baseline stays fixed while new checks accumulate. Select **Refresh** for the latest result. **End test** removes the comparison and its note.

### Reading the evidence

- The activity comparison uses top processes with at least 2% of total CPU or 1 MiB/s of I/O. A candidate needs three overlaps, 120 responsive checks, activity at half or more of stall confirmations, at least twice its usual share and a gap of 25 percentage points or more. I/O may include network activity. Only visible processes can contribute.
- **App conflict detector** compares stalls per hour in the foreground app while a previously focused peer is present versus absent. Counting begins at the first observed overlap for that day. It requires at least 300 checks on each side, four stalls with the peer present across two or more five-minute blocks, a doubled rate and a statistical separation check. A running process could be idle. Workload and other apps can influence these results.
- **Did my fix work?** tracks one comparison for up to seven days. Both periods need at least 900 foreground checks across at least three five-minute intervals. The same app and power-source category must match. Unknown sources form their own category. LagTrace cannot verify that your task or workload stayed the same. A direction is shown only with five or more total stalls, at least two affected blocks in the higher-rate period and enough separation between rates. The filter uses a two-sided conditional binomial test up to 120 onsets and a normal approximation above that. Overlapping workloads, repeated checks and multiple comparisons can produce coincidences.
- **30-day trends** compares two adjacent 15-day periods. It shows stalls per observed hour, memory usage during responsive checks with CPU below 10% and mean first response after launch. Minimums per period are 900 checks, 60 light-load readings and three launches respectively. It excludes missing days. App mix and time until focus can influence the result.
- **Power & recovery** shows AC and battery rates, the reported processor frequency range, energy saver state and an on-demand reading of the busiest GPU engine. Counter support varies. A lower clock speed can be normal. Firmware limits and thermal shutdowns appear when Windows logs them. Open **Thermal** for separate live sensor readings.
- **Black box** checks recent System and Application event IDs on demand, including unexpected restarts, hardware errors, storage retries, graphics resets and app crashes. It compares the boot boundary to the last available reading from the previous boot. Windows may record an event well after a failure. A power loss may leave a gap since the last scheduled write. A previous reading alone cannot prove that the machine crashed.

## Why did my PC freeze?

Choose **Monitor → Why did my PC freeze?** for the latest stall or **Incidents → Why?** for a particular one. Before your first recorded stall, this opens a clearly labeled simulation. Older snapshots offer **Try sample replay**. The example runs in isolation and never enters your history.

- **Evidence and next steps** rank CPU, memory and disk activity by how unusual and sustained they were and whether they fell after recovery. Strong evidence requires a sustained rise, a usable baseline and a drop after the stall. Single spikes, previously high readings and incomplete recordings warrant caution. A busy process may be unrelated to the freeze.
- **Incident replay** lets you click, drag or play through the measurements. Up to 15 seconds before the first miss and 10 samples after the last miss are included when available. **Peak** jumps to the saved snapshot. Hover over the readings below the plot for process activity. Long stalls retain the onset, peak and tail with visible gaps.
- **Export redacted report** writes a text file with relative times, resource measurements, response states, evidence and a suggested next check. It omits app and process names, IDs, timestamps, checkpoint text and installed software. Review it before sharing.

## Look for patterns

- **Incidents** estimates time lost today and over the past seven days from recorded stalls. It cannot measure whether you were actually waiting for an app.
- **Incidents → App reliability** shows observed foreground time, stall counts, estimated time lost and stalls per observed hour. One checked sample approximates one second. Rates appear after 60 checks and can vary widely for short sessions.
- **Compare → Performance fingerprint** estimates the upper end of usual usage from responsive samples over seven days. Each counter needs 60 available readings. The 90th percentile is rounded to five percentage points. A stall retains the reference available at the time.
- **Compare → Change detective** tracks registered desktop app installs, removals, version changes and the Windows build. The first scan establishes a baseline. It compares up to 24 hours on each side of later changes, skipping the uncertain period between scans. Each side needs 60 checks. Portable apps, some Store apps and updates that leave versions unchanged can be missed.

## Try it on Windows x64

1. Open `LagTrace.exe` from [GitHub Releases](https://github.com/nihad-ibrahimov/lagtrace/releases/latest). The app includes its own runtime. The core monitor needs no installer or administrator access. Live game capture requires trace permissions. The first launch extracts runtime files to the .NET cache, typically under `%TEMP%\.net\LagTrace`. Allow about 215 MiB of disk space for this version in addition to the executable.
2. Leave it running while you work. **Hide in tray** keeps monitoring active. Click the tray icon or open the EXE again to return. Closing the window exits.
3. After a slowdown, use **Last stall** in **Monitor** to jump to the most recent recorded stall. Or choose **1 min** or **5 min**, hover for readings and click or drag to freeze the view. The one-minute chart expands from ten seconds as readings arrive. Use the arrow keys to step through time. **End** or **Return to live** resumes the display.
4. Select **CPU**, **Memory** or **Disk** above the chart to highlight that line. Select it again to restore all three. Compare the foreground app with the largest CPU or I/O users. **Save moment** keeps the selected snapshot in **Incidents**. The bars compare the visible processes with the busiest one in that list.
5. Open **Compare** after collecting a baseline. Set a checkpoint just before changing something, such as closing extra tabs. Repeat the same workload. CPU and memory changes are shown in percentage points. The stall rate needs at least 60 window checks on each side and can fluctuate sharply over short periods.

## What a stall means

A worker samples Windows counters about once per second. Red marks show missed 240 ms response checks at those samples. Two consecutive missed samples on the same continuously unresponsive window start one incident. A focus change, a long sampling gap or an unavailable response interrupts the sequence.

Between samples, LagTrace checks just the foreground window about every 100 ms. It estimates the onset between the last successful response and the first unanswered probe, then measures elapsed time with a monotonic clock. Duration is shown to a tenth of a second. Timing is approximate, especially when monitoring starts during a stall. Full process scans stay at one per second.

Each confirmed stall can show one six-second desktop alert with the app name and estimated duration. Use **Settings → Desktop alerts** to disable it. LagTrace queues a local write on confirmation, every five samples while the stall continues and immediately on recovery. Other routine history updates use a 30-sample interval.

LagTrace reports CPU, memory and disk pressure together when they occur in the same sample. The saved snapshot favors the most simultaneous warnings, breaking ties by total usage. Local rules compare CPU and disk counters with recent readings using a median and median absolute deviation after at least 20 eligible samples. High load during a stall is a clue. It does not prove which process caused it.

Short freezes can fall between samples. A full system freeze can suspend the sampler itself. Some windows and counters may be unavailable. I/O can include network traffic. First response time includes the delay before a newly launched app comes into focus. The comparison includes launches observed within 30 seconds on both sides of the checkpoint.

## Testing on Windows

Use PowerShell 7 with the .NET 10 SDK and the verified PresentMon resource prepared. From the repository root run **./tests/Run-EndToEnd.ps1** for local checks. **-Live** adds hardware readings, an FPS permission probe, a 30-second ping test and a live game and network scenario. **-Blender** accepts a Blender executable path for a short test render. **-Publish** creates a local build and tests its worker with an empty profile request. It does not install or upload the build.

Each run writes per-suite logs and results.csv into a timestamped folder in artifacts. LIMITED means an expected fallback was exercised and a device capability could not be verified. The game fixture uses a real window process with a controlled exit status. It does not run a commercial game. A dedicated Ctrl+Alt+F24 binding tests the shortcut path without taking the installed app's shortcut.

## Linked reports in 0.16.1

A nonzero game exit and its game report share a random session ID. Open Black Box from the report or open the game report from the event timeline. Links are available while both entries are retained. Saving game reports and recording Black Box are separate controls. Export redacted CSV only includes numeric readings, ping status and time relative to the event. A zero thermal flag means no flag was observed, which also covers missing support. A thermal flag alone does not establish overheating. Temperatures, clocks, utilization and explicit Windows thermal shutdown events help interpret it.

## Black Box in 0.16.0

**Black Box** keeps up to three minutes of compact readings while the monitor is active. Open **Try example** for a simulation. **Show all readings** lists each sample, including blank fields when a sensor was unavailable. Times in the timeline are local. Support for game data depends on an active game recording and the available permissions.

- **Stall** uses the same two missed checks as Incidents. The first miss links to the matching Incident Replay when it is still available. Switching focus can end the probe without confirming recovery.
- **Monitoring gap** marks at least eight seconds between samples while Windows was awake. It can reflect a delayed sampler or a system hang.
- **Game exit** checks the status of an observed game process using a limited query handle and its creation time. A known exception status suggests a crash. Other nonzero codes can be normal. Missing access, a zero exit code or a game that ends before capture starts can leave no report.
- **Interrupted recording** means a checkpoint was left behind. On next launch, LagTrace compares the last saved time with estimated boot time and checks recent Windows events for 41, 6008, 1001 or 86 near startup. A reboot alone does not establish a power failure. Windows logs may be unavailable.
- **Possible causes** use nearby readings from 15 seconds before the event through up to 3 seconds after. High memory use (90%), disk response (35 ms), disk busy time (95%), repeated high CPU use (95%) and a reported thermal limit are clues. A game frame of at least 50 ms can appear in the timeline. No root cause is guaranteed.

The rolling JSON file and its previous copy live under `%LOCALAPPDATA%\LagTrace\black-box\`. Each includes sample times, CPU, RAM, disk activity and latency plus available game names, frame peaks, temperatures, thermal limit flags and ping readings. No extra network probes are started. Saved reports can also include a stalled app name, exit status or Windows event ID. This storage is independent of the full game report library. A background writer flushes a new checkpoint roughly every five seconds. Busy disks, system hangs and sudden shutdown can leave a longer gap.

Normal exit, pause and session lock discard the rolling files. **Turn off** persists across restarts and leaves saved reports intact. Up to 12 reports are kept for seven days, pruned on startup and during recording. **Settings → Clear history** deletes the recordings as well. Pause before clearing to keep the folder empty.

## Privacy and controls

The five-minute monitor buffer lives in memory. Black Box saves the shorter summary described above separately. Selected readings from confirmed stalls and lag marks are saved with aggregates, app names, process activity, launch observations, checkpoints, power readings and incident snapshots in plain JSON at `%LOCALAPPDATA%\LagTrace\history.json`. Keep this file private. History is pruned on load and during sampling to roughly seven days, up to 300 incidents, 50 stall replays, 12 manual replays, 100 software changes and 3,000 launch observations.

Insights stores app overlap counters for seven calendar days, with up to 128 foreground apps per day, 32 candidate peers and 24 observed peers per app. Raw process rosters are discarded after counting. Daily totals without app names last 30 calendar days. One optional test note and its frozen counts stay until the test ends or expires. The previous boot reading contains resource values and timestamps. Windows log messages are never saved. A device check reads up to 256 matching ID candidates per log and shows up to 15 recent entries. Clear history removes the local learning data and preserves settings.

Change tracking is on by default. While monitoring, LagTrace reads registered app names and versions and the Windows build from the local registry at startup and every 15 minutes. The latest inventory and changes stay on this device. **Settings → Stop and clear change tracking** removes them and turns off these scans.

The app does not capture window titles, document contents, keystrokes or screenshots. It has no account or upload flow. **Pause** stops sampling. **Settings → Clear history** removes the stored data and resets the timeline. Pause first to keep it empty.

## Build and test

Use Windows x64 with the .NET 10 SDK.

```powershell
dotnet run --project tests -c Release
dotnet run --project tests -c Release -- --features
dotnet run --project tests -c Release -- --insights
dotnet run --project tests -c Release -- --tools
dotnet run --project tests -c Release -- --footprint --software
dotnet run --project tests -c Release -- --integration
dotnet run --project tests -c Release -- --bench
dotnet publish LagTrace.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

Use `dotnet run --project tests -c Release -- --profiles` to test real priority changes on isolated test processes. Append a path to blender.exe to exercise a small CPU render with temporary Blender settings.

Use `dotnet run --project tests -c Release -- --thermal-device` for three live sensor probes. The optional --game-device test requires a bundled PresentMon and sends live ICMP probes to the gateway and 1.1.1.1 for about six seconds. The standard test harness uses temporary history, renders sample screens to `artifacts/`, exercises the live sampler and pauses its own hidden test window to check stall detection and recovery. The integration test checks the saved follow-up readings after both visible and tray monitoring. The feature suite uses synthetic counter readings and software inventories.

The insights suite uses synthetic observations for trend, restart, pairing and intervention tests. It also queries the live local power, CPU and GPU counters and Windows event IDs. Close the main app before testing shortcut registration if it already owns Ctrl + Alt + L.

The tools suite also checks memory trajectories, hidden delays, early warnings, lab controls, startup, weekly aggregation and English queries. The live smoke test uses local counters, localhost and loopback ping. It does not start the external test. The packaged app uses software rendering to reduce the private working set on the development PC. Benchmark both visible and tray use on the target hardware.

## Background monitoring

Minimizing or hiding the window stops dashboard redraws while monitoring, storage and alerts continue. Returning to the window refreshes the dashboard. To measure the running app on Windows 11, choose **Hide in tray** and run `./tests/Measure-LagTrace.ps1 -Seconds 60` from PowerShell. Repeat with the monitor open for comparison. The script reads process counters only. CPU is normalized over all logical processors. Private working set counts resident memory exclusive to LagTrace. The total working set also includes shareable pages. Private committed memory can include nonresident pages. These measures overlap.
