# LagTrace user guide

When a Windows app freezes and then catches up, click the timeline to see which processes were busy at that moment.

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

**Hidden delays.** A clue is stronger if readings are sustained, unusual relative to the pre-stall period and lower after recovery. Disk latency is the peak of interval averages. DPC and interrupt counters measure the percentage of CPU time spent handling those tasks. They cannot measure individual interrupt duration or identify a driver. Paging reads can include file-backed data. Missing counters are left blank.

**Early warnings.** The local rule checks for elevated CPU, memory, disk, disk latency or DPC time in four of five recent samples. It requires at least three matching pre-stall traces, coverage of 70% or more of usable traces and lower rates in earlier control samples. It cannot predict the exact time or probability of a freeze. Notifications are off by default. Enable them in **Memory & background** with desktop alerts enabled. There is a 30-minute cooldown.

**Startup.** Launch at sign-in is optional and off by default. The button in Startup detective changes the current user's Windows Run entry for this exact EXE. Disable it there before moving the file. Launching after sign-in can miss earlier work. The first busy observation may follow the actual process launch. No reboot is required to use other tools.

**Network.** Viewing the page reads adapter and TCP counters locally. Wi-Fi signal may be unavailable if Windows restricts access. No network endpoints are saved. Only **Run internet test** requests a DNS lookup of example.com and sends five ICMP pings to 1.1.1.1. These services can see the usual network metadata. A DNS result can come from cache and some networks block ICMP. The results describe one path.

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
- **Power & recovery** shows AC and battery rates, the reported processor frequency range, energy saver state and an on-demand reading of the busiest GPU engine. Counter support varies. A lower clock speed can be normal. Firmware limits and thermal shutdowns appear when Windows logs them. LagTrace does not read a temperature sensor.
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

1. Open `LagTrace.exe` from [GitHub Releases](https://github.com/nihad-ibrahimov/lagtrace/releases/latest). The app includes its own runtime. No installer or administrator access is required. The first launch extracts runtime files to the .NET cache, typically under `%TEMP%\.net\LagTrace`. Allow about 155 MiB of disk space for this version in addition to the executable.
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

## Privacy and controls

The five-minute monitor buffer lives in memory. Selected readings from confirmed stalls and lag marks are saved with aggregates, app names, process activity, launch observations, checkpoints, power readings and incident snapshots in plain JSON at `%LOCALAPPDATA%\LagTrace\history.json`. Keep this file private. History is pruned on load and during sampling to roughly seven days, up to 300 incidents, 50 stall replays, 12 manual replays, 100 software changes and 3,000 launch observations.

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

The test harness uses temporary history, renders sample screens to `artifacts/`, exercises the live sampler and pauses its own hidden test window to check stall detection and recovery. The integration test checks the saved follow-up readings after both visible and tray monitoring. The feature suite uses synthetic counter readings and software inventories.

The insights suite uses synthetic observations for trend, restart, pairing and intervention tests. It also queries the live local power, CPU and GPU counters and Windows event IDs. Close the main app before testing shortcut registration if it already owns Ctrl + Alt + L.

The tools suite also checks memory trajectories, hidden delays, early warnings, lab controls, startup, weekly aggregation and English queries. The live smoke test uses local counters, localhost and loopback ping. It does not start the external test. The packaged app uses software rendering to reduce the private working set on the development PC. Benchmark both visible and tray use on the target hardware.

## Background monitoring

Minimizing or hiding the window stops dashboard redraws while monitoring, storage and alerts continue. Returning to the window refreshes the dashboard. To measure the running app on Windows 11, choose **Hide in tray** and run `./tests/Measure-LagTrace.ps1 -Seconds 60` from PowerShell. Repeat with the monitor open for comparison. The script reads process counters only. CPU is normalized over all logical processors. Private working set counts resident memory exclusive to LagTrace. The total working set also includes shareable pages. Private committed memory can include nonresident pages. These measures overlap.
