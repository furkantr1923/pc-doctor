<p align="center"><img src="assets/logo.png" width="112" alt="PC Doctor icon"></p>
<h1 align="center">PC Doctor</h1>
<p align="center"><a href="https://github.com/furkantr1923/pc-doctor/actions/workflows/windows.yml"><img src="https://github.com/furkantr1923/pc-doctor/actions/workflows/windows.yml/badge.svg" alt="Windows build and test"></a></p>
<p align="center">Windows PC health, diagnostics, maintenance and live monitoring. Real measurements only.</p>

![Overview screen](docs/screenshots/genel-bakis.png)

PC Doctor is a native Windows 10/11 desktop application written in C# and WPF. It watches the hardware, runs 14 independent system checks, explains every finding in plain Turkish and performs maintenance only after showing exactly what will change.

Its main rule: **never invent a number.** A missing sensor is shown as “Desteklenmiyor” (unsupported), and estimates are always marked with “≈”.

> The interface is Turkish. Turkish user guide: [docs/KULLANIM.md](docs/KULLANIM.md)

## Features

| Area | What it does |
|---|---|
| **Overview** | Live CPU, GPU, RAM and disk traces, temperatures, health score, pending issues, quick actions |
| **Hardware monitor** | Interactive history chart, 1–30 s refresh, CSV export, mini always-on-top panel, hardware inventory |
| **Diagnostics** | 14 checks (storage, memory, events, devices, updates, security, network…) plus guided SFC and DISM tools |
| **Cleanup** | Temp files, browser caches, crash dumps, Recycle Bin, large/old/duplicate file analysis, installed apps |
| **Performance** | Startup manager, power plans, resource usage, one-click undo for every change |
| **Security** | Microsoft Defender status and scans, firewall, UAC, Secure Boot, safe file inspection, quarantine |
| **Drivers** | Driver list, problem devices, backup and restore with `pnputil`, official vendor links |
| **Disks** | NVMe SMART health log, wear, temperature, TRIM/defrag through Windows |
| **Gaming** | FPS, 1 % low and frame time through ETW, with no code injection |
| **Network** | Step-by-step connection diagnosis, ping, DNS, internet speed test |
| **Reports** | PDF, HTML and TXT |

<p align="center"><img src="docs/screenshots/tanilama.png" width="49%" alt="Diagnostics"> <img src="docs/screenshots/onay-penceresi.png" width="49%" alt="Confirmation dialog"></p>

## Safety by design

- Cleanup works from an **allow-list** of folders. Every file is re-checked right before deletion: inside the allowed root, no symlink or junction, unchanged since the preview.
- Risky actions always show an explanation, expected impact, risk level and how to undo.
- Runs as a **standard user**. Administrator rights are requested per task through UAC, from a closed list of tasks.
- External tools are started with their full path and separate arguments, never through a shell.
- No telemetry, no account, no uploads. See [privacy](docs/KULLANIM.md#gizlilik).
- It does not disable services or security features, does not “boost RAM” and does not promise FPS gains.

## Installation

The installer is shared on request, see [License](#license).

1. Get `PC-Doctor-Setup.exe` from the author.
2. Run it and follow the wizard. .NET is included, nothing else is needed.
3. The installer is not code-signed, so SmartScreen may warn. Compare the file with `SHA256SUMS.txt` if in doubt.

A portable zip is also provided: extract the folder and run `PCDoctor.exe`.

## Build

```bash
dotnet run --project tests/PcDoctor.Core.Tests      # core tests, any OS
dotnet run --project tests/PcDoctor.Windows.Tests   # Windows only
python build.py                                     # dist/PC-Doctor-Setup.exe + portable zip
```

Details: [docs/BUILD.md](docs/BUILD.md)

## Architecture

```
PcDoctor.Core      net10.0           Rules, cleanup engine, reports, settings. No Windows dependency.
PcDoctor.Windows   net10.0-windows   WMI, performance counters, NVML, ETW, Defender, registry, UAC helper
PcDoctor.App       net10.0-windows   WPF interface (MVVM), tray icon, self-test mode
```

More: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · [Test report](docs/TEST_REPORT.md) · [Known limitations](docs/KNOWN_LIMITATIONS.md) · [Changelog](CHANGELOG.md)

## License

Copyright © 2026 **Furkan Baykal**. All rights reserved. The source is public for review only; copying, modifying or redistributing it requires written permission. See [LICENSE](LICENSE). Bundled open-source components keep their own licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
