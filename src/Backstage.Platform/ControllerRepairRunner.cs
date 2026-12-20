using System.Diagnostics;
using Backstage.Core;

namespace Backstage.Platform;

/// <summary>
/// Runs one Controller Center repair action. Actions that install, download the firmware, open
/// Windows Update or restart the PC are only called after the UI asks the user. Backstage makes no
/// registry writes and never installs anything silently.
/// </summary>
public static class ControllerRepairRunner
{
    public static string Execute(RepairActionKind kind, CloneHeroInstall? install = null)
    {
        switch (kind)
        {
            case RepairActionKind.OpenDeviceManager:
                Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true });
                return "Opened Device Manager. Backstage made no changes.";

            case RepairActionKind.OpenWindowsUpdate:
                Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true });
                return "Opened Windows Update settings. Nothing installs until you click it.";

            case RepairActionKind.OpenBluetoothSettings:
                Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
                return "Opened Bluetooth & other devices. Choose Add device > Everything else for the sync fallback.";

            case RepairActionKind.OpenJoyCpl:
                Process.Start(new ProcessStartInfo("joy.cpl") { UseShellExecute = true });
                return "Opened the Windows game controller test. Physical input is still unverified.";

            case RepairActionKind.OpenServices:
                Process.Start(new ProcessStartInfo("services.msc") { UseShellExecute = true });
                return "Opened Services. Xbox Accessory Management Service (XboxGipSvc) is commonly set to Manual (Trigger Start) if the adapter has issues on Windows 11; Backstage made no changes.";

            case RepairActionKind.InstallViGEmBus:
                OpenUrl(ControllerLinks.ViGEmBusInstaller);
                return "Opened the official ViGEmBus v1.22.0 installer download. Run it to install (UAC will appear).";

            case RepairActionKind.InstallRb4InstrumentMapper:
                OpenUrl(ControllerLinks.Rb4InstrumentMapperInstaller);
                return "Opened the official RB4InstrumentMapper v5.3.0 installer download. Run it, choose ViGEmBus mode and click Start.";

            case RepairActionKind.OpenFirmwareInstructions:
                OpenUrl(ControllerLinks.JaguarFirmwareInstructions);
                return "Opened the official Jaguar firmware instructions. Do not update if the guitar already pairs and works.";

            case RepairActionKind.OpenFirmwareDownload:
                OpenUrl(ControllerLinks.JaguarFirmwareDownload);
                return "Opened the official Jaguar firmware download. Run HmxGuitarFlashTool.exe on Windows only.";

            case RepairActionKind.OpenCloneHero:
                if (install is not null && File.Exists(install.ExePath))
                {
                    GameLauncher.Launch(install);
                    return "Started Clone Hero v" + install.Version + ".";
                }
                OpenUrl(ControllerLinks.CloneHeroSite);
                return "Opened clonehero.net. Clone Hero was not found on this PC.";

            case RepairActionKind.RestartPc:
                Process.Start(new ProcessStartInfo
                {
                    FileName = "shutdown",
                    Arguments = "/r /t 0",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                return "Restart requested. The PC will restart now.";

            case RepairActionKind.StartLiveInputTest:
                return "Use the live input test on the Controller Center page.";

            default:
                return "No action was run.";
        }
    }

    public static void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }
}
