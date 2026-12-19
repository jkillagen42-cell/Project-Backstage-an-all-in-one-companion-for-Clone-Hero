using System.Diagnostics;
using System.Management;
using Backstage.Core;

namespace Backstage.Platform;

/// <summary>
/// Read-only Plug and Play probe for the Xbox Wireless Adapter for Windows. Both official adapter
/// versions are accepted: original (model 1713, VID_045E&amp;PID_02E6) and slim (model 1790, VID_045E&amp;PID_02FE).
/// No admin rights are needed for these reads.
/// </summary>
public static class WindowsDeviceProbe
{
    public const string AdapterHardwareId = "USB\\VID_045E&PID_02FE";
    public const string AdapterHardwareIdOriginal = "USB\\VID_045E&PID_02E6";
    public const string AdapterHardwareIdSlim = "USB\\VID_045E&PID_02FE";

    public const string AdapterWhereClause =
        "(PNPDeviceID LIKE '%VID_045E&PID_02E6%' OR PNPDeviceID LIKE '%VID_045E&PID_02FE%')";

    public sealed record PnpDevice(string? FriendlyName, string? InstanceId, string? Status, string? PnpClass, bool Present);

    public static AdapterStatus CheckAdapter()
    {
        var devices = FindAdapterDevices();
        if (devices.Count == 0)
        {
            return new AdapterStatus(DeviceStates.AdapterMissing, null, null, null,
                "Xbox Wireless Adapter was not found. Plug it into a USB port and try again.");
        }

        var present = devices.Where(d => d.Present).ToList();
        if (present.Count == 0)
        {
            var d = devices[0];
            return new AdapterStatus(DeviceStates.AdapterNotReady, d.FriendlyName, d.InstanceId, d.Status,
                $"Adapter record found ({d.FriendlyName ?? "unknown name"}), but it is not active right now. The adapter may be unplugged (last status: {d.Status ?? "Unknown"}).");
        }
        var ok = present.FirstOrDefault(d => string.Equals(d.Status, "OK", StringComparison.OrdinalIgnoreCase));
        if (ok is not null)
        {
            return new AdapterStatus(DeviceStates.AdapterOk, ok.FriendlyName, ok.InstanceId, ok.Status,
                $"Adapter is present and OK: {ok.FriendlyName ?? "Xbox Wireless Adapter"}.");
        }
        var bad = present[0];
        return new AdapterStatus(DeviceStates.AdapterNotReady, bad.FriendlyName, bad.InstanceId, bad.Status,
            $"Adapter is present but its driver status is '{bad.Status}'. Check Device Manager for driver errors (entry may show as 'XBOX ACC').");
    }

    /// <summary>Return PnP devices whose InstanceId mentions the adapter. Uses Win32_PnPEntity.</summary>
    public static List<PnpDevice> FindAdapterDevices()
    {
        var list = new List<PnpDevice>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, Status, PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE " + AdapterWhereClause);
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                var id = mo["PNPDeviceID"] as string;
                var name = mo["Name"] as string;
                var status = mo["Status"] as string;
                var cls = mo["PNPClass"] as string;
                var err = mo["ConfigManagerErrorCode"] is { } e ? Convert.ToInt32(e) : 0;
                // ConfigManagerErrorCode 45 is "not present" (device unplugged but recorded).
                bool present = err != 45;
                list.Add(new PnpDevice(name, id, present ? status : "Unknown", cls, present));
            }
        }
        catch
        {
            // WMI unavailable: report as missing rather than throwing.
        }
        return list;
    }

    /// <summary>Read-only: processes named "Clone Hero.exe" (or the game path) that are running.</summary>
    public static bool IsGameRunning(string exePath)
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(exePath);
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    var full = p.MainModule?.FileName;
                    if (full is null || string.Equals(Path.GetFullPath(full), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { return true; }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return false;
    }

    public static bool IsAnyGameRunning()
    {
        foreach (var p in Process.GetProcessesByName("Clone Hero"))
        {
            p.Dispose();
            return true;
        }
        return false;
    }
}
