using System.Diagnostics;
using System.Runtime.InteropServices;
using Backstage.Core;

namespace Backstage.Platform;

/// <summary>A process Backstage started for a Performance Session. Only these may be asked to close.</summary>
public sealed record OwnedProcess(int Pid, DateTime StartTimeUtc, string ExePath, string DisplayName);

/// <summary>
/// Graceful close for session-owned applications. It asks the app's main window to close
/// (WM_CLOSE), waits for the app to exit, and never force-terminates a process. A close prompt or
/// unsaved work keeps the process alive and is reported as a warning.
/// </summary>
public static class SessionProcesses
{
    public static OwnedProcess? Capture(Process? process, string exePath, string displayName)
    {
        if (process is null) return null;
        try
        {
            return new OwnedProcess(process.Id, process.StartTime.ToUniversalTime(), Path.GetFullPath(exePath), displayName);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<SessionAppCloseResult> CloseGracefullyAsync(OwnedProcess owned, TimeSpan timeout, CancellationToken ct = default)
    {
        var key = Path.GetFileNameWithoutExtension(owned.ExePath).ToLowerInvariant().Replace(" ", "-");
        Process process;
        try { process = Process.GetProcessById(owned.Pid); }
        catch (ArgumentException)
        {
            return new SessionAppCloseResult(key, owned.DisplayName, true, true, "Already closed.");
        }

        using (process)
        {
            if (HasExited(process))
                return new SessionAppCloseResult(key, owned.DisplayName, true, true, "Already closed.");
            if (!StillOwned(process, owned))
                return new SessionAppCloseResult(key, owned.DisplayName, false, false,
                    "The process no longer matches the one Backstage launched (PID or start time changed). It was left running.");

            bool requested;
            try { requested = process.CloseMainWindow(); }
            catch { requested = false; }
            if (!requested)
                return new SessionAppCloseResult(key, owned.DisplayName, true, false,
                    "The app has no main window to ask to close. It was left running; Backstage never force-closes an app.");

            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (HasExited(process))
                    return new SessionAppCloseResult(key, owned.DisplayName, true, true, "Closed after a graceful close request. Nothing was force-closed.");
                try { await Task.Delay(200, ct); }
                catch (OperationCanceledException) { break; }
            }
            return new SessionAppCloseResult(key, owned.DisplayName, true, false,
                "A close request was sent, but the app is still open after " + (int)Math.Max(1, timeout.TotalSeconds) +
                " s. It may be showing a save or close prompt. Finish it manually; Backstage never force-closes an app.");
        }
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch { return true; }
    }

    /// <summary>Checks PID, start time and (when readable) the executable path of the process.</summary>
    private static bool StillOwned(Process process, OwnedProcess owned)
    {
        try
        {
            if (process.HasExited) return false;
            var start = process.StartTime.ToUniversalTime();
            if (Math.Abs((start - owned.StartTimeUtc).TotalSeconds) > 2) return false;
            string? module = null;
            try { module = process.MainModule?.FileName; }
            catch { }
            if (module is null) return true; // PID and start time still match
            return string.Equals(Path.GetFullPath(module), Path.GetFullPath(owned.ExePath), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}

public sealed record WindowPlacementResult(bool Moved, string Detail);

/// <summary>
/// Optional best-effort window placement for apps launched by a Performance Session: maximize, or
/// move to a second monitor (with or without maximizing). With one monitor the window stays on the
/// main monitor. It only moves a window; it never changes app settings, drivers or audio endpoints.
/// </summary>
public static class WindowPlacement
{
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int SW_MAXIMIZE = 3;
    private const uint MONITORINFOF_PRIMARY = 0x0001;

    public static async Task<WindowPlacementResult> ApplyAsync(Process? process, SessionWindowPlacement placement, TimeSpan waitForWindow, CancellationToken ct = default)
    {
        if (placement == SessionWindowPlacement.LeaveAsOpened)
            return new WindowPlacementResult(false, "Window placement: leave as opened.");
        if (!OperatingSystem.IsWindows())
            return new WindowPlacementResult(false, "Window placement is supported on Windows only.");
        if (process is null)
            return new WindowPlacementResult(false, "Window placement was skipped: the process handle was not available.");

        IntPtr hwnd = IntPtr.Zero;
        var deadline = DateTime.UtcNow + waitForWindow;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (process.HasExited) return new WindowPlacementResult(false, "Window placement was skipped: the app exited before its window appeared.");
                process.Refresh();
                hwnd = process.MainWindowHandle;
            }
            catch { }
            if (hwnd != IntPtr.Zero) break;
            try { await Task.Delay(200, ct); }
            catch (OperationCanceledException) { return new WindowPlacementResult(false, "Window placement was cancelled."); }
        }
        if (hwnd == IntPtr.Zero)
            return new WindowPlacementResult(false, "No main window appeared within " + (int)Math.Max(1, waitForWindow.TotalSeconds) + " s; window placement was skipped.");

        try
        {
            var monitors = EnumerateMonitors();
            bool wantSecond = placement is SessionWindowPlacement.SecondMonitor or SessionWindowPlacement.SecondMonitorMaximized;
            bool maximize = placement is SessionWindowPlacement.Maximize or SessionWindowPlacement.SecondMonitorMaximized;
            MonitorInfo? target = null;
            if (wantSecond)
            {
                target = monitors.FirstOrDefault(m => !m.Primary);
                if (target is null)
                    return new WindowPlacementResult(false, "No second monitor was detected; the window was left on the main monitor.");
            }
            if (target is not null)
            {
                var work = target.Work;
                int width = Math.Max(200, work.Right - work.Left);
                int height = Math.Max(200, work.Bottom - work.Top);
                SetWindowPos(hwnd, IntPtr.Zero, work.Left, work.Top, width, height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            if (maximize) ShowWindow(hwnd, SW_MAXIMIZE);
            var detail = target is not null ? "Window moved to the second monitor" : "Window placed on the main monitor";
            if (maximize) detail += " and maximized";
            return new WindowPlacementResult(true, detail + " (best effort).");
        }
        catch (Exception ex)
        {
            return new WindowPlacementResult(false, "Window placement failed: " + ex.Message);
        }
    }

    private sealed record MonitorInfo(bool Primary, RECT Work);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private static List<MonitorInfo> EnumerateMonitors()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref info))
                list.Add(new MonitorInfo((info.dwFlags & MONITORINFOF_PRIMARY) != 0, info.rcWork));
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
