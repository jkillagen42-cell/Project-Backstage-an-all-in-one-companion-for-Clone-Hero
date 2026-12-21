using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Backstage.App;
using Backstage.App.ViewModels;
using Xunit;

namespace Backstage.App.UiTests;

/// <summary>
/// Automated section validation at 1080p and 1440p. It creates the real MainWindow with the real
/// view model on an STA thread, walks every section, and checks that each template renders with a
/// non-zero size and that every control is reachable by screen readers. Windows display scaling
/// (100 %/125 %/150 %) and Narrator behaviour still need a physical check; rows 11–13 of
/// PHYSICAL_QUALIFICATION.md stay pending for that.
/// </summary>
public class MainWindowUiTests
{
    [Fact]
    public void All_sections_render_at_1080p_and_1440p_with_labelled_controls()
    {
        var failures = RunOnStaThread(RunValidation);
        Assert.True(failures.Length == 0,
            "Section validation problems:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void One_click_session_controls_render_on_home_and_performance_session()
    {
        var failures = RunOnStaThread(RunSessionControlValidation);
        Assert.True(failures.Length == 0, "Session control problems:\n" + string.Join("\n", failures));
    }

    private static string[] RunSessionControlValidation()
    {
        var failures = new List<string>();
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var vm = new MainViewModel();
        var window = new MainWindow
        {
            DataContext = vm,
            Width = 1920,
            Height = 1080,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 0,
            Top = 0,
        };
        app.MainWindow = window;
        try { window.Show(); Pump(); }
        catch { window.UpdateLayout(); }
        try
        {
            foreach (var section in new[] { "Home", "Performance Session" })
            {
                vm.SelectedSection = section;
                Pump();
                Pump();
                if (window.FindName("SectionHost") is not ContentControl host)
                {
                    failures.Add($"{section}: the SectionHost ContentControl was not found.");
                    continue;
                }
                var presenter = Descendants<ContentPresenter>(host).FirstOrDefault();
                if (presenter is null || VisualTreeHelper.GetChild(presenter, 0) is not FrameworkElement content)
                {
                    failures.Add($"{section}: no rendered content under SectionHost.");
                    continue;
                }
                var buttonTexts = Descendants<Button>(content).Select(b => b.Content as string ?? "").ToList();
                foreach (var expected in new[] { "Start Performance Session", "Stop Performance Session" })
                    if (!buttonTexts.Contains(expected))
                        failures.Add($"{section}: missing button '{expected}'.");
            }

            vm.SelectedSection = "Performance Session";
            Pump();
            Pump();
            if (window.FindName("SectionHost") is ContentControl sessionHost)
            {
                var presenter = Descendants<ContentPresenter>(sessionHost).FirstOrDefault();
                if (presenter is not null && VisualTreeHelper.GetChild(presenter, 0) is FrameworkElement content)
                {
                    var combos = Descendants<ComboBox>(content).Select(c => AutomationProperties.GetName(c)).ToList();
                    foreach (var name in new[] { "Clone Hero window placement", "Pocket Remix Studio window placement" })
                        if (!combos.Contains(name))
                            failures.Add($"Performance Session: missing ComboBox '{name}'.");
                    var checks = Descendants<CheckBox>(content).Select(c => c.Content as string ?? "").ToList();
                    foreach (var label in new[] { "Launch Clone Hero", "Launch Pocket Remix Studio", "Start read-only audio capture" })
                        if (!checks.Contains(label))
                            failures.Add($"Performance Session: missing CheckBox '{label}'.");
                    if (vm.WindowPlacementOptions.Length != 4)
                        failures.Add("Performance Session: window placement options are missing.");
                }
                else failures.Add("Performance Session: no rendered content for the preference controls.");
            }
        }
        finally
        {
            window.Close();
            Pump();
        }
        return failures.ToArray();
    }

    private static string[] RunValidation()
    {
        var failures = new List<string>();

        var app = new App();
        app.InitializeComponent();
        // The real app shuts down when its main window closes; the test walks several windows,
        // so shutdown must stay explicit.
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        foreach (var (width, height) in new[] { (1920.0, 1080.0), (2560.0, 1440.0) })
        {
            var vm = new MainViewModel();
            var window = new MainWindow
            {
                DataContext = vm,
                Width = width,
                Height = height,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
            };
            app.MainWindow = window;
            try
            {
                window.Show();
                Pump();
            }
            catch (Exception ex)
            {
                // A runner without an interactive desktop cannot Show(); fall back to a pure
                // layout pass so the templates are still built and measured.
                failures.Add($"Show() at {width}x{height} failed ({ex.Message}); using a layout-only pass.");
                window.UpdateLayout();
            }

            foreach (var section in vm.Sections)
            {
                vm.SelectedSection = section;
                Pump();
                Pump();
                ValidateSection(window, section, failures);
            }

            window.Close();
            Pump();
        }
        return failures.ToArray();
    }

    private static void ValidateSection(Window window, string section, List<string> failures)
    {
        if (window.FindName("SectionHost") is not ContentControl host)
        {
            failures.Add($"{section}: the SectionHost ContentControl was not found.");
            return;
        }
        var presenter = Descendants<ContentPresenter>(host).FirstOrDefault();
        if (presenter is null || VisualTreeHelper.GetChild(presenter, 0) is not FrameworkElement content)
        {
            failures.Add($"{section}: no rendered content under SectionHost.");
            return;
        }
        if (content.ActualWidth <= 0 || content.ActualHeight <= 0)
            failures.Add($"{section}: rendered content has zero size ({content.ActualWidth:0}x{content.ActualHeight:0}).");

        if (!Descendants<TextBlock>(content).Any(t => t.Text == section))
            failures.Add($"{section}: its title text was not found in the rendered template.");

        var buttons = Descendants<Button>(content).ToList();
        if (buttons.Count == 0)
            failures.Add($"{section}: no buttons were found; the section may not have rendered.");
        foreach (var button in buttons)
        {
            if (string.IsNullOrWhiteSpace(button.Content as string)
                && string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)))
                failures.Add($"{section}: a Button has neither visible text nor an automation name.");
        }
        foreach (var combo in Descendants<ComboBox>(content))
        {
            if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(combo)))
                failures.Add($"{section}: a ComboBox has no automation name.");
        }
        foreach (var box in Descendants<TextBox>(content))
        {
            if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(box)))
                failures.Add($"{section}: a TextBox has no automation name.");
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var sub in Descendants<T>(child)) yield return sub;
        }
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static string[] RunOnStaThread(Func<string[]> action)
    {
        string[]? result = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(5)))
            throw new TimeoutException("The UI validation did not finish within 5 minutes.");
        if (error is not null) throw error;
        return result!;
    }
}
