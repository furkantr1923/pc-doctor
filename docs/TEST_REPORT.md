# Test report

Date: 29 December 2026 · Version 1.0.0

## Environment

Tests ran on Linux and on **Wine 11** (a Windows API compatibility layer reporting Windows 10 Pro 19045). Wine runs the real `PCDoctor.exe`, but it has no WMI, Defender, Windows Update, SFC/DISM or hardware sensors. Those parts were therefore only tested for *correct handling when unavailable*. The workflow in `.github/workflows/windows.yml` runs the same tests on real Windows.

## Results

| Suite | Where | Total | Passed | Failed | Skipped |
|---|---|---|---|---|---|
| Core tests | Linux | 74 | 73 | 0 | 1 (file locking is Windows-only) |
| Core tests | Wine | 74 | 74 | 0 | 0 |
| Windows tests | Wine | 40 | 40 | 0 | 0 |
| Self-test of the **installed** app | Wine | 32 | 32 | 0 | 0 |

## Requested workflows

| # | Workflow | Status |
|---|---|---|
| 1 | Application startup | Passed (Wine) |
| 2 | Hardware detection | Passed through registry fallback; WMI path not run |
| 3 | CPU and RAM monitoring | Passed |
| 4 | GPU information | Name and memory passed; NVML not run (no NVIDIA card) |
| 5 | Temperature sensor availability | Passed: missing sensor shows “Desteklenmiyor” |
| 6 | Disk health | NVMe parser passed with sample data; no real SMART disk |
| 7 | Temporary file analysis | Passed |
| 8 | Cleanup confirmation | Passed: rejecting deletes nothing |
| 9 | Startup management | Passed: disable, undo, entry kept |
| 10 | Performance analysis | Passed |
| 11 | Defender status | Rules passed; live Defender not run |
| 12 | Driver listing | Error handling passed; live list not run |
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

## Not tested

Real NVIDIA/AMD/Intel sensors, FPS with a real game, SFC/DISM, Defender scans, driver backup and restore, restore point, drive optimisation, Windows Update query, UAC prompt, speed test, multi-monitor and high-DPI setups, and memory use on real Windows.
