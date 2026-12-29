using Microsoft.Win32;

namespace PcDoctor.Windows.Interop;

internal static class Reg
{
    public static object? Get(RegistryKey hive, string path, string name)
    {
        try { using var key = hive.OpenSubKey(path); return key?.GetValue(name); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }
    public static string? Str(RegistryKey hive, string path, string name) => Get(hive, path, name)?.ToString()?.Trim() is { Length: > 0 } s ? s : null;
    public static int? Int(RegistryKey hive, string path, string name) => Get(hive, path, name) as int?;
    public static bool Exists(RegistryKey hive, string path)
    {
        try { using var key = hive.OpenSubKey(path); return key is not null; }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { return false; }
    }
    public static string[] Sub(RegistryKey hive, string path)
    {
        try { using var key = hive.OpenSubKey(path); return key?.GetSubKeyNames() ?? []; }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return []; }
    }
}
