# Test report

Date: 30 December 2026 · Version 1.0.0

## Environments

| Name | What it is |
|---|---|
| **Windows** | GitHub Actions virtual machine, Windows Server 2025 24H2, administrator account, no physical sensors or gaming GPU |
| **Wine** | Wine 11 on Linux, standard Windows API without WMI, Defender or sensors; good for testing missing services |
| **Linux** | Core rules only |

## Results

| Suite | Where | Total | Passed | Failed | Skipped |
|---|---|---|---|---|---|
| Core tests | Windows | 74 | 74 | 0 | 0 |
| Windows tests | Windows | 40 | 40 | 0 | 0 |
| Self-test of the **installed** app | Windows | 32 | 32 | 0 | 0 |
| Core tests | Wine | 74 | 74 | 0 | 0 |
| Windows tests | Wine | 40 | 40 | 0 | 0 |
| Self-test of the **installed** app | Wine | 32 | 32 | 0 | 0 |
| Core tests | Linux | 74 | 73 | 0 | 1 (file locking is Windows-only) |

On Windows the full 14-check scan took 7.8 s with no check left unread. The app used 226 MB of memory and about 2 % CPU at a 1-second refresh.

## Requested workflows

| # | Workflow | Status |
|---|---|---|
| 1 | Application startup | Passed (Windows) |
| 2 | Hardware detection | Passed (Windows, WMI) |
| 3 | CPU and RAM monitoring | Passed (Windows) |
| 4 | GPU information | Passed with a virtual adapter; NVML not run (no NVIDIA card) |
| 5 | Temperature sensor availability | Passed: missing sensor shows “Desteklenmiyor” |
| 6 | Disk health | Passed on virtual NVMe disks; no physical disk tested |
| 7 | Temporary file analysis | Passed (Windows) |
| 8 | Cleanup confirmation | Passed: rejecting deletes nothing |
| 9 | Startup management | Passed: disable, undo, entry kept |
| 10 | Performance analysis | Passed (Windows) |
| 11 | Defender status | Passed (Windows); no scan was started |
| 12 | Driver listing | Passed (Windows), found a device without a driver |
| 13 | Network connectivity | Passed; speed test not run |
| 14 | Report generation | Passed: PDF, HTML, TXT |
| 15 | Settings persistence | Passed |
| 16 | System tray | Icon creation passed; balloon notifications not checked |
| 17 | Administrator permission | Refusal of unknown tasks passed; UAC prompt not run |
| 18 | Error handling | Passed |

Also passed: missing sensors, permission errors, locked files, deep and wide folders, unreachable host, unavailable services, corrupted settings, journal and history files.

## Installer

| Step | Result |
|---|---|
| Silent install | Passed, 288 files, desktop and Start Menu shortcuts, uninstall entry |
| Installed app starts and passes self-test | Passed |
| Second launch brings the open window forward | Passed |
| Uninstall while running | Refused, files intact |
| Uninstall | Passed; a user file placed in the folder was left alone |

Silent install, the installed-app self-test and uninstall passed on Windows as well. The second-launch, running-app and leftover-file checks were done in Wine.

## Not tested

Windows 10 and 11 desktop editions, real NVIDIA/AMD/Intel sensors, FPS with a real game, SFC/DISM runs, Defender scans, driver backup and restore, restore point, drive optimisation, online driver query, UAC prompt, speed test, multi-monitor and high-DPI setups.
