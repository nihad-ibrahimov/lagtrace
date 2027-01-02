# LagTrace

[![LagTrace EXE downloads across all releases](https://img.shields.io/github/downloads/nihad-ibrahimov/lagtrace/LagTrace.exe?displayAssetName=false&label=EXE%20downloads&color=087f70)](https://github.com/nihad-ibrahimov/lagtrace/releases)

**Find out what happened when your Windows PC froze or your game stuttered.**

Pick a bad second on the timeline. Compare frame times, ping, background activity and hardware readings with the smooth seconds around it. LagTrace runs in the Windows tray and keeps your reports on your PC.

[**Download LagTrace 0.17.3.1 for Windows x64**](https://github.com/nihad-ibrahimov/lagtrace/releases/download/v0.17.3.1/LagTrace.exe) · [Release notes and SHA-256](https://github.com/nihad-ibrahimov/lagtrace/releases/tag/v0.17.3.1) · [User guide](docs/guide.md) · [Report a bug](https://github.com/nihad-ibrahimov/lagtrace/issues/new)

Portable EXE with .NET included. No account required. Windows may show an unknown publisher warning because this build is unsigned. [Verify your download](#verify-the-download).

> **Manual update required from 0.17.3 and earlier.** [Replace the EXE once](#upgrade-from-an-older-version). The 0.17.3 updater skips four-part version tags. Version 0.17.3.1 recognizes both three- and four-part releases.

## CPU setup and AMD Radeon support · 0.17.3.1

Upgrade to **0.17.3.1** for built-in CPU setup and direct AMD Radeon readings. Existing CPU setups keep working. GPU and SSD monitoring remain available if you skip CPU setup.

| What you need | Where to look | Verification |
| --- | --- | --- |
| CPU package and hottest core | **Thermal → Set up CPU** once, then open **Thermal** | Tested on an Intel Core i7-13620H with PawnIO and the service already installed. Both readings appeared on two separate visits without another admin prompt. |
| Radeon GPU and junction temperatures | **Thermal → GPU · Radeon** | Simulated RX 6700 XT readings passed normal, missing, inverted and recovered sensor tests. Physical RX 6700 XT verification is still pending. |

The Windows EXE bundles the signed [PawnIO 2.2.0 installer](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0). CPU setup asks for Windows approval and reuses an existing driver. The reader stops when idle. First-time installation on a clean PC was simulated.

Radeon monitoring works independently of CPU setup and HWiNFO. The AMD driver determines which readings are available. A missing or inconsistent pair leaves the gap blank (**—**). [Sensor support and adapter selection](docs/guide.md#thermal-detective-in-0130)

## Thermal monitoring

**Read temperatures without HWiNFO.** Open **Thermal** for CPU package and hottest-core temperatures, GPU temperature and hot spot, and the warmest detected SSD. Hardware and driver support vary. Missing readings appear as **—**.

![The Thermal view with simulated CPU and GPU trends, hot spot delta, SSD temperature and the driver scan control.](docs/images/thermal.png)

*Simulated readings. The GPU is at 67 °C and its hot spot is at 76 °C. The 9 °C difference is measured at the same moment.*

| If you want to… | Try this |
| --- | --- |
| Read CPU temperatures without repeated prompts | Choose **Thermal → Set up CPU**. The optional reader starts for live readings or game recordings and exits when idle. **Allow once** is available when the driver is already installed. |
| Check whether a driver was busy during a hitch | Select **Scan drivers · 15 s** and reproduce the stutter. The scan ranks DPC and ISR callbacks by duration and requires separate Windows approval. Shared Windows modules can serve several devices, so a peak alone cannot identify the cause. |
| Investigate an FPS drop | Open **Why did I lose FPS? → Evidence** in a game report. Jump to a dip and compare the readings with smooth play. **What changed on my PC?** compares sessions of the same game. |
| Capture frames without repeated prompts | Choose **Game & ping → One-time FPS setup**, then sign out and back in. This grants your Windows account tracing access. |

[Sensor compatibility and permissions](docs/guide.md#thermal-detective-in-0130) · [How FPS dips are scored](docs/guide.md#performance-review-in-0173)

## Upgrade from an older version

1. Save any reports you want to keep. Choose **Hide in tray**, right-click the LagTrace icon near the clock and select **Exit**.
2. Replace the old `LagTrace.exe` with the [new EXE](https://github.com/nihad-ibrahimov/lagtrace/releases/download/v0.17.3.1/LagTrace.exe). Keep the same name and location so your shortcuts still work.
3. Open LagTrace and check the version in **Settings**. **Daily check** is enabled by default and looks for stable releases on GitHub. You decide when to download and restart.

## Get your first report

1. Open **Game & ping → Example** for an offline demo, or choose **Enable game reports** to record a session. Choose an FPS option before playing.
2. Choose **Hide in tray** and launch your game normally. If detection misses it, use **Manage games → Add game EXE**.
3. Quit the game and click the notification, or select **Game & ping → Open latest**. Choose **Keep on this PC** to retain up to 20 reports across restarts. Otherwise they stay in memory until you exit LagTrace.

![A simulated CS2 report with FPS, frame time, ping and gateway latency aligned on a single timeline.](docs/images/game-report.png)

*In this simulated match, slow frames occurred in 107 seconds and ping spikes in 13. None overlapped. Select **Worst hitch** to see what was happening on the PC at 01:15.*

## Investigate a bad second

| What you noticed | What to check |
| --- | --- |
| High FPS but visible stutters | [Freeze Autopsy](docs/guide.md#freeze-autopsy-in-0120) compares CPU, memory, disk and ping before, during and after a hitch. [Background activity](docs/guide.md#background-activity-in-0100) shows which apps got busier. |
| Lag while playing online | [Internet Detective](docs/guide.md#internet-detective-in-0110) compares gateway and internet latency. Both tests use reference destinations. Your game server may take a different route. |
| Performance drops during a long session | [Thermal Detective](docs/guide.md#thermal-detective-in-0130) shows available temperatures, clocks, power, fan speeds and thermal limits. Sensor support varies by device. |
| An app competes with a game or render | [Smart Profiles](docs/guide.md#smart-profiles-in-0140) can temporarily lower background process priority. Try Gaming, Rendering, Battery Saver or Quiet Mode. [One-click suggestions](docs/guide.md#one-click-mode-suggestions-in-0150) are optional. |
| You changed a setting | [Session history](docs/guide.md#session-history-in-094) compares consecutive reports for the same game. Repeat the same workload for a fair comparison. |

## Recover the moments before a freeze

**Black Box** saves up to three minutes of recent readings locally while monitoring. Open **Black Box → Try example** to see the timeline, a possible explanation and a check to try. You can move between a recorded game error and its matching session while both are available, or export a redacted CSV.

![A simulated Black Box timeline shows rising disk latency and memory use before an app stops responding.](docs/images/black-box.png)

Checkpoints are enabled by default. **Black Box → Turn off** stops recording them. An abrupt shutdown can cut off the last samples. [How recovery works](docs/guide.md#black-box-in-0160)

## Replay desktop stalls

Press **Ctrl + Alt + L** to mark a slowdown. In **Incidents**, choose **Why?** on an automatic recording or **Review** on a saved moment. Scrub the graph to see what changed around the stall.

## Follow the evidence

| Question | Where to look |
| --- | --- |
| What happened just before the freeze? | **Incident replay** shows up to 15 seconds before the first missed check and 10 samples after the last. |
| CPU looked fine. What else was busy? | **Hidden delays** checks disk response, interrupts, DPC time, the CPU queue and paging reads. |
| Why does the same app keep freezing? | **Patterns** groups similar incidents and compares background activity with times the app responded normally. |
| Is an app slowly using more memory? | **Memory leak hunter** tracks sustained growth across a stable group of processes. A growing cache can look similar. |
| Did my change help? | **Did my fix work?** compares the same foreground app on the same power source. **A/B performance lab** lets you run a controlled comparison. |

![A simulated editor workload with six similar stalls. The backup task was active in all six and idle during responsive checks.](docs/images/patterns.png)

## Ask about your PC

Open **Insights → Ask about this PC** and try *“Why was my PC slow yesterday evening?”* or *“Which app freezes most?”* Choose **Inspect evidence** to open the underlying incident when available.

The on-device question matcher supports a limited set of English topics. It uses local counters and recorded incidents. No model download, API key or account is needed.

<details>
<summary>See a sample answer</summary>

![A local answer with an Inspect evidence button, using simulated incidents.](docs/images/answer.png)

</details>

## Privacy and limits

- Desktop history stays in plain JSON at `%LOCALAPPDATA%\LagTrace\history.json`. It can contain process names, app versions and your notes. **Keep it private.** Use **Export redacted report** for support and review the text before sharing.
- Black Box stores up to 12 reports for seven days. Optional game session files may include game and background app names. Local records are unencrypted. [Storage and deletion](docs/guide.md#session-history-in-094)
- Change tracking is enabled by default. Turn it off and remove the inventory in **Settings**. Startup at sign-in and early notifications are optional.
- **Daily check** contacts GitHub for release metadata. Reports stay local. Disable it in **Settings** for offline use.
- **CPU access** is optional. The on-demand service runs as LocalSystem and returns CPU temperatures to the selected account. Uninstall it from **Settings → Remove CPU service**. PawnIO is a system-wide driver that other applications can use. Remove it separately in Windows **Settings → Apps** if no longer needed.
- Monitoring works offline. The optional **Run internet test** button resolves `example.com` and sends five pings to 1.1.1.1. Game & ping contacts your gateway and 1.1.1.1 during manual network tests and automatic game recordings with ping selected. Live frame capture uses [Intel PresentMon 2.6.1](docs/guide.md#game--ping-in-09) and requires Windows trace permissions. No permissions are changed automatically.
- A stall means the foreground window missed consecutive response checks. Short pauses can slip between samples. A system-wide lockup can stop collection entirely. Simultaneous activity is a clue, and a repeatable test helps establish cause.

[Read the measurement and retention details](docs/guide.md#privacy-and-controls) · [See how stall timing works](docs/guide.md#what-a-stall-means)

## Verify the download

Download `SHA256SUMS.txt` from the [same release](https://github.com/nihad-ibrahimov/lagtrace/releases/latest) and run this in PowerShell from the download folder.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\LagTrace.exe
```

Compare the entire hash with the published value. A checksum verifies file integrity. This build has no Authenticode signature.

## Build and test

Use Windows x64 and the .NET 10 SDK. Publishing the single-file build also builds and embeds the CPU service. Building and running the default tests do not install it.

```powershell
./prepare-presentmon.ps1  # skip for offline builds with CSV import only
./prepare-pawnio.ps1      # required for portable builds, verifies the signed installer without running it
dotnet run --project tests -c Release -- --features
dotnet run --project tests -c Release -- --radeon-sim  # simulated RX 6700 XT in the Thermal UI
dotnet run --project tests -c Release
dotnet run --project tests -c Release -- --integration
./tests/Run-EndToEnd.ps1  # full local regression suite with PresentMon prepared
dotnet publish LagTrace.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

For physical checks, close other Thermal views and stop any game recording first. Run these separately on matching hardware. These tests bypass shared sensor data and do not install drivers.

```powershell
dotnet run --project tests -c Release -- --service-live  # two ordinary-user sessions, three readings each
dotnet run --project tests -c Release -- --cpu-ui        # installed CPU service, two open/idle cycles
dotnet run --project tests -c Release -- --radeon-ui     # requires three direct Radeon temperature pairs
```

[More test scenarios and performance measurement](docs/guide.md#build-and-test)
