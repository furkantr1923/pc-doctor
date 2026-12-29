# Build

Requirements: .NET 10 SDK, NSIS 3 (for the installer), Python 3.9+.

```bash
python build.py                  # publish, portable zip, installer, checksums
python build.py --no-installer   # skip NSIS
```

| Output | Path |
|---|---|
| Installer | `dist/PC-Doctor-Setup.exe` |
| Portable | `dist/PC-Doctor-Portable.zip` |
| Unpacked app | `dist/PC-Doctor/PCDoctor.exe` |
| Checksums | `dist/SHA256SUMS.txt` |

The app is published self-contained for `win-x64` with ReadyToRun. Cross-building from Linux works (`EnableWindowsTargeting`).

## Command line

| Argument | Purpose |
|---|---|
| `--tray` | Start hidden in the notification area |
| `--page <key>` | Open a page (`cleanup`, `gaming`, …) |
| `--self-test <folder>` | Open every page, run the main workflows, write screenshots and `sonuc.json`, exit 0 or 1. All confirmations are rejected |
| `--elevated <task> <folder>` | Internal UAC helper |

## Regenerating icons

`python tools/icons.py <lucide-static>/icon-nodes.json src/PcDoctor.App/Themes/Icons.xaml`

## Continuous integration

`.github/workflows/windows.yml` runs on a real Windows machine: tests, build, silent install, self-test of the installed app, uninstall.
