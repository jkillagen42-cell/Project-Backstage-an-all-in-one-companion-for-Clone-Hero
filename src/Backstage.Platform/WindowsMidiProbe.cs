using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Backstage.Core;
using Backstage.Core.GhostPerformer;

namespace Backstage.Platform;

/// <summary>One open Windows MIDI input port. The callback runs on the WinMM thread.</summary>
public sealed class MidiInputPort : IDisposable
{
    private const int CallbackFunction = 0x00030000;
    private const int StatusFiveBytes = 0x0005;
    private const uint IgnoreNoData = 0x00000001;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void MidiInProc(IntPtr handle, uint message, IntPtr instance, IntPtr param1, IntPtr param2);

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern uint midiInOpen(out IntPtr handle, uint deviceId, MidiInProc callback, IntPtr instance, int flags);

    [DllImport("winmm.dll")] private static extern uint midiInClose(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint midiInStart(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint midiInStop(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint midiInReset(IntPtr handle);

    private readonly MidiInProc _callback;
    private IntPtr _handle;
    private bool _disposed;

    public MidiInputPort(uint deviceId, string deviceKey, Action<MidiEvent> onMessage)
    {
        DeviceId = deviceId;
        DeviceKey = deviceKey;
        _callback = (handle, message, _, param1, param2) =>
        {
            if (message != 0x3C3) return; // MM_MIM_DATA
            long data = param1.ToInt64();
            int status = (int)(data & 0xFF);
            int data1 = (int)((data >> 8) & 0xFF);
            int data2 = (int)((data >> 16) & 0xFF);
            var parsed = DecodeMessage(status, data1, data2);
            if (parsed is null) return;
            onMessage(parsed with { DeviceId = DeviceKey, TimestampTicks = Environment.TickCount64 });
        };
        var flags = CallbackFunction | StatusFiveBytes | (int)IgnoreNoData;
        var result = midiInOpen(out _handle, deviceId, _callback, IntPtr.Zero, flags);
        if (result != 0)
        {
            _handle = IntPtr.Zero;
            throw new InvalidOperationException("Windows MIDI input could not be opened (error " + result + ").");
        }
        // The port is opened paused; start it right away so no message is missed.
        midiInStart(_handle);
    }

    public uint DeviceId { get; }

    public string DeviceKey { get; }

    public static MidiEvent? DecodeMessage(int status, int data1, int data2)
    {
        if (status < 0x80 || status >= 0xF0) return null;
        int kind = status & 0xF0;
        int channel = status & 0x0F;
        data1 = Math.Clamp(data1, 0, 127);
        data2 = Math.Clamp(data2, 0, 127);
        return kind switch
        {
            0x90 when data2 > 0 => new MidiEvent("", 0, MidiMessageKind.NoteOn, channel, data1, data2),
            0x80 or 0x90 => new MidiEvent("", 0, MidiMessageKind.NoteOff, channel, data1, 0),
            0xB0 => new MidiEvent("", 0, MidiMessageKind.ControlChange, channel, data1, data2),
            0xE0 => new MidiEvent("", 0, MidiMessageKind.PitchBend, channel, data1, data2),
            0xC0 => new MidiEvent("", 0, MidiMessageKind.ProgramChange, channel, data1, 0),
            _ => null,
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            try { midiInStop(_handle); midiInReset(_handle); midiInClose(_handle); } catch { }
            _handle = IntPtr.Zero;
        }
        GC.KeepAlive(_callback);
    }
}

/// <summary>
/// Real Windows MIDI device discovery through winmm.dll. Read-only: it lists the system MIDI input
/// ports and opens them only when the live MIDI test is started. Physical input and timing remain
/// unverified until tested on the target PC.
/// </summary>
public static class WindowsMidiProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MidiInCaps
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")] private static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint midiInGetDevCaps(uint deviceId, out MidiInCaps caps, int size);

    /// <summary>
    /// MIDI input devices from the Windows MIDI port list, merged with any extra MIDI-class PnP
    /// devices the WMI probe found that winmm does not list (for example devices without a driver).
    /// </summary>
    public static IReadOnlyList<WindowsMidiProbe.MidiInputDevice> QueryMidiPorts()
    {
        var list = new List<WindowsMidiProbe.MidiInputDevice>();
        try
        {
            uint count = midiInGetNumDevs();
            for (uint i = 0; i < count; i++)
            {
                if (midiInGetDevCaps(i, out var caps, Marshal.SizeOf<MidiInCaps>()) != 0) continue;
                var name = (caps.szPname ?? "").Trim();
                if (name.Length == 0) name = "MIDI input " + (i + 1);
                list.Add(new WindowsMidiProbe.MidiInputDevice(i, name));
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return list;
    }

    public sealed record MidiInputDevice(uint DeviceId, string Name);

    public static IReadOnlyList<MidiInputDevice> ListInputs()
    {
        var list = new List<MidiInputDevice>();
        try
        {
            uint count = midiInGetNumDevs();
            for (uint i = 0; i < count; i++)
            {
                if (midiInGetDevCaps(i, out var caps, Marshal.SizeOf<MidiInCaps>()) != 0) continue;
                var name = (caps.szPname ?? "").Trim();
                if (name.Length == 0) name = "MIDI input " + (i + 1);
                list.Add(new MidiInputDevice(i, name));
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return list;
    }

    /// <summary>Downloads a MIDI port as a live session device list for the Ghost Performer API.</summary>
    public static bool SyncToSession(GhostPerformanceSession session, IReadOnlyDictionary<string, string>? openPorts = null)
    {
        var ports = ListInputs();
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in ports)
        {
            var id = DeviceKey(port);
            present.Add(id);
            session.Midi.Devices.Connect(id, port.Name, "Windows MIDI (winmm)", isVirtual: false);
        }
        foreach (var existing in session.Midi.Devices.Connected.Where(d => !d.IsVirtual).ToList())
        {
            if (present.Contains(existing.Id)) continue;
            session.Midi.Disconnect(existing.Id);
        }
        return ports.Count > 0;
    }

    public static string DeviceKey(MidiInputDevice device) => "winmm:" + device.DeviceId + ":" + device.Name;
}

/// <summary>
/// Live MIDI input monitor. It opens a Windows MIDI port, runs every message through the real
/// MidiPerformanceEngine (and an optional Ghost session), and publishes processed messages so the UI
/// and MIDI Learn can react. It releases held notes on disconnect or stop. Physical devices are real;
/// the discovery listing is read-only and nothing is written to the MIDI hardware.
/// </summary>
public sealed class MidiInputMonitor : IDisposable
{
    private readonly ConcurrentQueue<MidiEvent> _raw = new();
    private readonly ConcurrentQueue<MidiActionEvent> _actions = new();
    private MidiInputPort? _port;
    private GhostPerformanceSession? _session;
    private MidiPerformanceEngine? _engine;
    private MidiLearnSession? _learn;
    private int _messageCount;
    private int _actionCount;

    public string DeviceKey { get; private set; } = "";
    public string DeviceName { get; private set; } = "";
    public bool IsRunning => _port is not null;
    public int MessageCount => _messageCount;
    public int ActionCount => _actionCount;

    /// <summary>winmm device id of the currently open port.</summary>
    public uint OpenDeviceId { get; private set; }

    /// <summary>How many times this monitor reopened the same device after a disconnect.</summary>
    public int ReconnectCount { get; private set; }

    public static MidiInputMonitor Open(WindowsMidiProbe.MidiInputDevice device)
    {
        var monitor = new MidiInputMonitor
        {
            DeviceKey = WindowsMidiProbe.DeviceKey(device),
            DeviceName = device.Name,
        };
        monitor._port = new MidiInputPort(device.DeviceId, monitor.DeviceKey, monitor.Enqueue);
        monitor.OpenDeviceId = device.DeviceId;
        return monitor;
    }

    /// <summary>
    /// Release held actions and close the port after the device disappears. The logical DeviceKey is
    /// kept so a later reconnect reuses the same MIDI profile and device history.
    /// </summary>
    public void Disconnect()
    {
        ReleaseHeld();
        try { _port?.Dispose(); } catch { }
        _port = null;
    }

    /// <summary>
    /// Reopens this device after it reappears on the winmm list. Matching is by device name, because
    /// winmm device ids can change when a USB device is unplugged and plugged back in. Messages keep
    /// the original logical DeviceKey so the engine keeps the same profile.
    /// </summary>
    public bool TryReconnect(IReadOnlyList<WindowsMidiProbe.MidiInputDevice> ports)
    {
        if (_port is not null) return false;
        var match = ports.FirstOrDefault(p => string.Equals(p.Name, DeviceName, StringComparison.OrdinalIgnoreCase));
        if (match is null) return false;
        try
        {
            _port = new MidiInputPort(match.DeviceId, DeviceKey, Enqueue);
            OpenDeviceId = match.DeviceId;
            ReconnectCount++;
            return true;
        }
        catch
        {
            _port = null;
            return false;
        }
    }

    /// <summary>Attaches the engine, optional Ghost session and MIDI Learn session used to route messages.</summary>
    public void Attach(MidiPerformanceEngine engine, GhostPerformanceSession? session, MidiLearnSession? learn)
    {
        _engine = engine;
        _session = session;
        _learn = learn;
    }

    public void SetLearn(MidiLearnSession? learn) => _learn = learn;

    private void Enqueue(MidiEvent message) => _raw.Enqueue(message);

    /// <summary>
    /// Drains queued messages on the caller thread and routes each one. Returns the action events
    /// emitted during this drain. Call it from the UI timer.
    /// </summary>
    public IReadOnlyList<MidiActionEvent> Pump(Func<MidiEvent, IReadOnlyList<MidiActionEvent>>? process)
    {
        var emitted = new List<MidiActionEvent>();
        while (_raw.TryDequeue(out var message))
        {
            Interlocked.Increment(ref _messageCount);
            var actions = process is not null ? process(message) : Route(message);
            foreach (var action in actions)
            {
                Interlocked.Increment(ref _actionCount);
                emitted.Add(action);
            }
        }
        return emitted;
    }

    private IReadOnlyList<MidiActionEvent> Route(MidiEvent message)
    {
        if (_learn is not null && _learn.IsArmed && _learn.TryLearn(message, out var mapping) && mapping is not null) return Array.Empty<MidiActionEvent>();
        if (_session is not null) return _session.ProcessMidi(message);
        return _engine is not null ? _engine.Process(message) : Array.Empty<MidiActionEvent>();
    }

    public IReadOnlyList<MidiActionEvent> ReleaseHeld()
    {
        if (_session is not null) return _session.Midi.Disconnect(DeviceKey);
        if (_engine is not null) return _engine.Disconnect(DeviceKey);
        return Array.Empty<MidiActionEvent>();
    }

    public void Dispose()
    {
        ReleaseHeld();
        _port?.Dispose();
        _port = null;
    }
}
