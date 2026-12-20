using System.Management;
using Backstage.Core;
using Microsoft.Win32;

namespace Backstage.Platform;

/// <summary>
/// Read-only Windows probe for the Controller Center: adapter, driver, services, paired controllers,
/// legacy RB4InstrumentMapper/ViGEmBus installation, MIDI devices and Clone Hero. It never changes a
/// device, driver, service or registry value. Physical input and firmware state remain unverified.
/// </summary>
public static class WindowsControllerProbe
{
    public const string AdapterServiceName = "mt7612US";
    public const string GameInputServiceName = "xboxgip";
    public const string AccessoryServiceName = "XboxGipSvc";

    public static ControllerProbeSnapshot Probe(CloneHeroInstall? install = null)
    {
        var adapter = WindowsDeviceProbe.CheckAdapter();
        var adapterEntity = ReadAdapterEntity();
        var driver = ReadAdapterDriver(adapterEntity);
        return new ControllerProbeSnapshot
        {
            Adapter = adapter,
            AdapterDriver = driver,
            AdapterService = ReadService(AdapterServiceName, "Xbox Wireless Adapter driver service"),
            GameInputService = ReadService(GameInputServiceName, "Xbox Game Input Protocol Driver"),
            AccessoryService = ReadWin32Service(AccessoryServiceName, "Xbox Accessory Management Service"),
            PairedControllers = ReadPairedControllers(),
            Rb4InstrumentMapper = ReadUninstallTool("RB4InstrumentMapper", "RB4InstrumentMapper"),
            ViGEmBus = ReadUninstallTool("ViGEm", "ViGEmBus"),
            MidiDevices = ReadMidiDevices(),
            Install = install,
            IsSimulated = false,
            Note = "Read-only Windows probe (PnP/WMI and uninstall registry). Physical controller input and firmware state are unverified.",
        };
    }

    private sealed record AdapterEntity(string? ServiceName, int ProblemCode, bool Present);

    private static AdapterEntity ReadAdapterEntity()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, Status, ConfigManagerErrorCode, Service FROM Win32_PnPEntity WHERE " + WindowsDeviceProbe.AdapterWhereClause);
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                int errorCode = mo["ConfigManagerErrorCode"] is { } e ? Convert.ToInt32(e) : 0;
                // A device whose problem code is 45 is not present right now. A healthy adapter
                // reports ConfigManagerErrorCode 0 and Status OK. Report the Windows error code
                // itself when there is one (for example 10, 28, 43).
                bool present = errorCode != 45;
                if (!present) continue;
                var status = mo["Status"] as string;
                var code = errorCode != 0 ? errorCode : (string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase) ? 0 : 1);
                return new AdapterEntity(mo["Service"] as string, code, true);
            }
            return new AdapterEntity(null, -1, false);
        }
        catch
        {
            return new AdapterEntity(null, -1, false);
        }
    }

    private static AdapterDriverSnapshot? ReadAdapterDriver(AdapterEntity entity)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, DriverVersion, DriverProviderName, DriverDate, InfName FROM Win32_PnPSignedDriver WHERE " + WindowsDeviceProbe.AdapterWhereClause);
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                var version = mo["DriverVersion"] as string;
                var provider = mo["DriverProviderName"] as string;
                var inf = mo["InfName"] as string;
                string? date = null;
                if (mo["DriverDate"] is DateTime dt) date = dt.ToString("yyyy-MM-dd");
                else if (mo["DriverDate"] is string s && !string.IsNullOrWhiteSpace(s)) date = s;
                if (string.IsNullOrWhiteSpace(version) && string.IsNullOrWhiteSpace(provider)) continue;
                // A driver record stays in Windows after the adapter is unplugged. When the
                // adapter device is not present, the driver must not be reported as healthy.
                var code = entity.Present ? entity.ProblemCode : -1;
                return new AdapterDriverSnapshot(Blank(provider), Blank(version), code, date, Blank(inf));
            }
        }
        catch
        {
            // WMI unavailable: report no driver details rather than throwing.
        }
        return null;
    }

    private static ServiceSnapshot? ReadService(string name, string displayName)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT Name, DisplayName, State FROM Win32_SystemDriver WHERE Name = '{name}'");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                var state = mo["State"] as string ?? "Unknown";
                var display = mo["DisplayName"] as string;
                return new ServiceSnapshot(name, string.IsNullOrWhiteSpace(display) ? displayName : Blank(display)!, state, true);
            }
            return new ServiceSnapshot(name, displayName, "Not installed", false);
        }
        catch
        {
            return null;
        }
    }

    private static ServiceSnapshot? ReadWin32Service(string name, string displayName)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT Name, DisplayName, State, StartMode FROM Win32_Service WHERE Name = '{name}'");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                var state = mo["State"] as string ?? "Unknown";
                var mode = mo["StartMode"] as string ?? "";
                var display = mo["DisplayName"] as string;
                return new ServiceSnapshot(name, string.IsNullOrWhiteSpace(display) ? displayName : Blank(display)!, state, true)
                {
                    StartMode = mode,
                };
            }
            return new ServiceSnapshot(name, displayName, "Not installed", false);
        }
        catch
        {
            return null;
        }
    }

    private static List<PairedControllerSnapshot> ReadPairedControllers()
    {
        var list = new List<PairedControllerSnapshot>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, Status, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Name LIKE '%Xbox compatible game controller%' OR Name LIKE '%Xbox Wireless Controller%'");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                var name = mo["Name"] as string;
                if (string.IsNullOrWhiteSpace(name)) continue;
                int errorCode = mo["ConfigManagerErrorCode"] is { } e ? Convert.ToInt32(e) : 0;
                bool present = errorCode != 45;
                list.Add(new PairedControllerSnapshot(Blank(name)!, Blank(mo["PNPDeviceID"] as string),
                    present ? Blank(mo["Status"] as string) ?? "Unknown" : "Not present", present));
            }
        }
        catch
        {
            // WMI unavailable: report no paired controllers rather than throwing.
        }
        return list;
    }

    private static LegacyToolSnapshot ReadUninstallTool(string displayNameNeedle, string label)
    {
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    try
                    {
                        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                        using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                        if (key is null) continue;
                        foreach (var sub in key.GetSubKeyNames())
                        {
                            try
                            {
                                using var sk = key.OpenSubKey(sub);
                                var display = sk?.GetValue("DisplayName") as string;
                                if (display is null || !display.Contains(displayNameNeedle, StringComparison.OrdinalIgnoreCase)) continue;
                                var version = sk!.GetValue("DisplayVersion") as string;
                                var location = sk.GetValue("InstallLocation") as string;
                                return new LegacyToolSnapshot(label, true, Blank(version), Blank(location));
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }
        return new LegacyToolSnapshot(label, false, null, null);
    }

    private static List<MidiDeviceSnapshot> ReadMidiDevices()
    {
        var list = new List<MidiDeviceSnapshot>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, Manufacturer, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass = 'MIDI' OR Name LIKE '%LX25%' OR Name LIKE '%Nektar%'");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                var name = mo["Name"] as string;
                if (string.IsNullOrWhiteSpace(name)) continue;
                int errorCode = mo["ConfigManagerErrorCode"] is { } e ? Convert.ToInt32(e) : 0;
                bool present = errorCode != 45;
                if (!present) continue;
                var id = Blank(mo["PNPDeviceID"] as string) ?? "windows-midi-" + list.Count;
                var manufacturer = Blank(mo["Manufacturer"] as string) ?? "";
                list.Add(new MidiDeviceSnapshot(id, Blank(name)!, manufacturer, false));
            }
        }
        catch
        {
            // WMI unavailable: report no MIDI devices rather than throwing.
        }

        // Real Windows MIDI ports (winmm) come first and carry their device key; WMI-only entries
        // are kept after them so a MIDI-class device without a driver is still visible.
        try
        {
            var ports = WindowsMidiProbe.QueryMidiPorts();
            var portNames = new HashSet<string>(ports.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            var portList = ports
                .Select(p => new MidiDeviceSnapshot(WindowsMidiProbe.DeviceKey(p), p.Name, "", false))
                .ToList();
            foreach (var extra in list)
            {
                if (portNames.Contains(extra.Name)) continue;
                portList.Add(extra);
            }
            list = portList;
        }
        catch { }
        return list;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
