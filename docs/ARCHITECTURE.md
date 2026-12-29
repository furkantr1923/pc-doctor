# Architecture

## Why C#, .NET 10 and WPF

| Option | Result |
|---|---|
| **WPF on .NET 10 LTS** | Chosen. Mature, full Win32/WMI/COM access, custom drawing, works on Windows 10 and 11, simple self-contained deployment |
| WinUI 3 | Modern look, but heavier packaging and no built-in tray support |
| Electron / web | High memory use and weak access to hardware APIs |

## Layers

```
PcDoctor.App ──► PcDoctor.Windows ──► PcDoctor.Core
 (views, VMs)     (Windows APIs)       (pure rules)
```

- **Core** has no Windows dependency, so every safety rule is testable on any OS: `PathGuard`, `CleanupEngine`, `StorageAnalyzer`, `HealthCalculator`, `AlertEvaluator`, `MaintenanceSchedule`, `QuarantineStore`, `FileInspector`, report renderers, settings.
- **Windows** wraps the operating system. Services return data plus an error text instead of throwing, so one broken Windows service cannot stop a scan.
- **App** contains views and view models. `Shell/Host.cs` is the single composition root.

## Data sources

| Value | Source | Kind |
|---|---|---|
| CPU, disk, network load | PDH performance counters (English names, locale independent) | Measured |
| RAM | `GlobalMemoryStatusEx` | Measured |
| CPU frequency | Base clock × `% Processor Performance` | Estimated (≈) |
| NVIDIA GPU load, temperature, memory, fan | NVML from the NVIDIA driver | Measured |
| Other GPUs | `GPU Engine` counters, LibreHardwareMonitor | Measured |
| CPU temperature, fan rpm | LibreHardwareMonitor + PawnIO (admin, optional driver) | Measured |
| CPU temperature fallback | ACPI thermal zone | Estimated (≈), never triggers an alert |
| NVMe health | `IOCTL_STORAGE_QUERY_PROPERTY`, log page 0x02 | Reported by drive |
| SATA health | `MSFT_StorageReliabilityCounter` (admin) | Reported by drive |
| FPS | ETW events from `Microsoft-Windows-DXGI` and `D3D9` | Measured |

`Reading` carries the value together with its kind (`Measured`, `Estimated`, `Unsupported`), so the UI cannot confuse them.

## Elevation

The application manifest is `asInvoker`. For an administrator task the app starts itself with `--elevated <task> <folder>` through UAC. `AdminTask` is a closed enum; arguments are validated again inside the elevated process; the process exits when the task ends.

## Deleting files

1. `Scan` lists files under allow-listed roots, skipping links and recent files.
2. The user sees count, size and reason, then confirms.
3. `Delete` checks each file again (root, link, size, date, read-only) and skips anything locked or changed.
4. The result goes to the log and history.

Files picked by the user (large, old, duplicate) go to the Recycle Bin, never straight to deletion.

## Performance choices

- One background loop feeds every screen; the UI is not updated while hidden.
- History is a fixed ring buffer of 1 800 samples.
- `TraceChart` draws with `StreamGeometry` in one visual instead of creating elements.
- Expensive queries (drivers, updates) run only when their page is opened.
- ReadyToRun compilation shortens startup.

## Files on disk

Everything lives in `%LOCALAPPDATA%\PC Doctor`: `ayarlar.json`, `gecmis.jsonl`, `degisiklikler.json`, `son-tarama.json`, `Gunlukler`, `Karantina`. Settings are written atomically; a corrupted file is backed up and defaults are loaded.
