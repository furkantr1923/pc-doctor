# Known limitations

- **CPU temperature** needs administrator rights and the separately installed, signed [PawnIO](https://pawnio.eu) driver. Without them the app shows “Desteklenmiyor” or an ACPI value marked “≈”. PC Doctor does not install the driver.
- **Fan speed** is hidden by most laptops.
- **FPS** needs administrator rights and works with DirectX 9–12. Vulkan and OpenGL games may not produce the required events; no value is shown then.
- **SATA SMART** details need administrator rights. USB enclosures and RAID controllers often hide them.
- **Optimus laptops:** reading NVIDIA values can keep the discrete GPU awake and shorten battery life. Raise the refresh interval or pause monitoring on battery.
- **SFC result text** is recognised in Turkish and English. In other languages the original output is shown without a verdict.
- **Driver updates** come from Windows Update only. A newer version on a vendor site is not detected.
- **Duplicate finder** treats hard links as separate files, so the reported savings can be too high.
- **Scheduled maintenance** runs while PC Doctor is open or in the tray; a missed run happens at the next start.
- **Startup manager** covers Run keys and Startup folders, not Task Scheduler entries or Store apps.
- **Installer is not code-signed**; SmartScreen may warn.
- **Language:** Turkish only. **Architecture:** x64 only.
