# LagTrace

**Your app froze. By the time you opened Task Manager, everything looked normal.**

LagTrace keeps a short history of Windows performance so you can replay a freeze, see what changed and check whether your fix helped.

[**Download for Windows x64**](https://github.com/nihad-ibrahimov/lagtrace/releases/latest/download/LagTrace.exe)  ·  [Release notes and checksum](https://github.com/nihad-ibrahimov/lagtrace/releases/latest)  ·  [User guide](docs/guide.md)  ·  [Report a bug](https://github.com/nihad-ibrahimov/lagtrace/issues/new)

![The incident replay shows disk activity rising from 9% to 99% during a four-second stall, then falling to 7%.](docs/images/why-disk.png)

*Simulated replay. File sync became active three seconds before the window stopped responding. Try the same task while sync is idle to test that lead.*

## Try it in a minute

1. Download and open **LagTrace.exe**. The portable build includes its .NET runtime. It is unsigned, so Windows may show a publisher warning. [Verify the download](#verify-the-download) before running it.
2. Select **Why did my PC freeze?** before your first incident to see the example above. The simulation stays out of your history.
3. Choose **Hide in tray** and work as usual. If something stutters, press **Ctrl + Alt + L** to save up to a minute of activity. Closing the window stops monitoring.
4. Open **Incidents → Why?** for an automatic recording or **Review** for a manual mark. Scrub the graph, inspect the peak and try the suggested check.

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

- History stays in plain JSON at `%LOCALAPPDATA%\LagTrace\history.json`. It can contain process names, app versions and your notes. **Keep it private.** Use **Export redacted report** for support and review the text before sharing.
- Change tracking is enabled by default. Turn it off and remove the inventory in **Settings**. Startup at sign-in and early notifications are optional.
- Monitoring works offline. The optional **Run internet test** button resolves `example.com` and sends five pings to `1.1.1.1`.
- A stall means the foreground window missed consecutive response checks. Short pauses can slip between samples. A system-wide lockup can stop collection entirely. Simultaneous activity is a clue, and a repeatable test helps establish cause.

[Read the measurement and retention details](docs/guide.md#privacy-and-controls) · [See how stall timing works](docs/guide.md#what-a-stall-means)

## Verify the download

Download `SHA256SUMS.txt` from the [same release](https://github.com/nihad-ibrahimov/lagtrace/releases/latest) and run this in PowerShell from the download folder.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\LagTrace.exe
```

Compare the entire hash with the published value. A checksum verifies file integrity. This build has no Authenticode signature.

## Build and test

Use Windows x64 and the .NET 10 SDK.

```powershell
dotnet run --project tests -c Release -- --features
dotnet run --project tests -c Release
dotnet run --project tests -c Release -- --integration
dotnet publish LagTrace.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

[More test scenarios and performance measurement](docs/guide.md#build-and-test)
