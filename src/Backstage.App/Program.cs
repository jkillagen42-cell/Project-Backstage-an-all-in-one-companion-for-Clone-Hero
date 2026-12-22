using System.Reflection;
using System.Windows;
using Backstage.Core;
using Backstage.Platform;
using Velopack;

namespace Backstage.App;

/// <summary>The startup recovery result, read by the Update Centre when the app has started.</summary>
public static class UpdateStartupReport
{
    public static UpdateRecoveryResult? Last { get; set; }
}

/// <summary>
/// Entry point. Calls VelopackApp.Build().Run() before WPF starts so Velopack can handle
/// install/update hooks, then consults the update journal so an interrupted update, rollback
/// or unverified version is reported on startup instead of being silently ignored.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        // One Backstage window per user session. A second launch exits instead of opening a duplicate.
        using var singleInstance = SingleInstanceGuard.TryAcquire(@"Local\ProjectBackstage.App.SingleInstance");
        if (singleInstance is null)
        {
            // A second launch exits quietly: no duplicate window and no blocking dialog, so a
            // one-click launcher can be pressed again while Backstage is already open.
            return;
        }
        try
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0";
            UpdateStartupReport.Last = UpdateRecovery.CompleteStartup(BackstagePaths.DataRoot, version);
        }
        catch
        {
            // A journaling problem must never stop the app from starting.
            UpdateStartupReport.Last = null;
        }
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
