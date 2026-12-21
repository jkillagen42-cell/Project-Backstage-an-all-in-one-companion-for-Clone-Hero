namespace Backstage.Core.GhostPerformer;

/// <summary>Presence state of one MIDI input device watched across polls.</summary>
public enum MidiLinkState
{
    Connected,
    WaitingForReconnect,
    Reconnecting,
    Reconnected,
}

/// <summary>
/// Software watch for one MIDI input device. It turns repeated device-presence polls into
/// disconnect and reconnect transitions. It reads names only; it never opens a device and never
/// sends MIDI. The platform monitor owns the real port and calls <see cref="MarkReconnected"/>
/// after it opens the device again.
/// </summary>
public sealed class MidiReconnectWatch
{
    private readonly string _deviceName;

    public MidiReconnectWatch(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) throw new ArgumentException("A device name is required.", nameof(deviceName));
        _deviceName = deviceName.Trim();
    }

    public string DeviceName => _deviceName;

    public MidiLinkState State { get; private set; } = MidiLinkState.Connected;

    /// <summary>True while the port is open (first connection or after a reconnect).</summary>
    public bool IsConnected => State is MidiLinkState.Connected or MidiLinkState.Reconnected;

    /// <summary>True when the device is present again and the caller must reopen the port.</summary>
    public bool NeedsReopen => State == MidiLinkState.Reconnecting;

    public int DisconnectCount { get; private set; }

    public int ReconnectCount { get; private set; }

    /// <summary>Feed the names of the MIDI inputs the platform currently lists.</summary>
    public MidiLinkState Update(IEnumerable<string> presentPortNames)
    {
        ArgumentNullException.ThrowIfNull(presentPortNames);
        return Update(presentPortNames.Any(name =>
            !string.IsNullOrWhiteSpace(name)
            && string.Equals(name.Trim(), _deviceName, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Feed whether the watched device is present right now.</summary>
    public MidiLinkState Update(bool isPresent)
    {
        if (!isPresent)
        {
            if (IsConnected)
            {
                State = MidiLinkState.WaitingForReconnect;
                DisconnectCount++;
            }
            return State;
        }

        if (State == MidiLinkState.WaitingForReconnect)
            State = MidiLinkState.Reconnecting;
        return State;
    }

    /// <summary>Called after the platform reopened the device. Ignored unless a reopen was pending.</summary>
    public bool MarkReconnected()
    {
        if (State != MidiLinkState.Reconnecting) return false;
        State = MidiLinkState.Reconnected;
        ReconnectCount++;
        return true;
    }
}
