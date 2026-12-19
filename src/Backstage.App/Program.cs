using System.Windows;
using Velopack;

namespace Backstage.App;

/// <summary>
/// Entry point. Calls VelopackApp.Build().Run() before WPF starts so Velopack can handle
/// install/update hooks. Referenced by &lt;StartupObject&gt; in the csproj.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
