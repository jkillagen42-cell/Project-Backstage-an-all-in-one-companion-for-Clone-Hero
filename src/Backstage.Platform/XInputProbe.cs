using System.Runtime.InteropServices;
using Backstage.Core;

namespace Backstage.Platform;

/// <summary>
/// Read-only XInput poll. It reads the virtual Xbox 360 controller that RB4InstrumentMapper creates
/// in ViGEmBus guitar mode. It does not read the guitar directly and it is untested on physical hardware.
/// </summary>
public static class XInputProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint dwPacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern int XInputGetState(uint dwUserIndex, out XInputState pState);

    /// <summary>
    /// Decodes the raw XInput buttons/thumbs of a slot that <see cref="PollAll"/> reported connected.
    /// Returns false when the slot is no longer connected. Used by the live input test to find the
    /// virtual controller's triggers (the pickup switch) that the guitar summary does not carry.
    /// </summary>
    public static bool TryReadRaw(uint slot, out uint buttons, out byte leftTrigger, out byte rightTrigger,
        out short thumbRX, out short thumbRY)
    {
        buttons = 0; leftTrigger = 0; rightTrigger = 0; thumbRX = 0; thumbRY = 0;
        try
        {
            if (XInputGetState(slot, out var state) != 0) return false;
            var pad = state.Gamepad;
            buttons = pad.wButtons;
            leftTrigger = pad.bLeftTrigger;
            rightTrigger = pad.bRightTrigger;
            thumbRX = pad.sThumbRX;
            thumbRY = pad.sThumbRY;
            return true;
        }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
    }

    /// <summary>Returns every connected XInput slot (0..3), decoded into guitar controls.</summary>
    public static IReadOnlyList<LiveControllerState> PollAll()
    {
        var list = new List<LiveControllerState>();
        for (uint i = 0; i < 4; i++)
        {
            try
            {
                if (XInputGetState(i, out var state) != 0) continue;
                var pad = state.Gamepad;
                list.Add(XInputDecoder.Decode((int)i, state.dwPacketNumber, pad.wButtons,
                    pad.bLeftTrigger, pad.bRightTrigger, pad.sThumbLX, pad.sThumbLY, pad.sThumbRX, pad.sThumbRY));
            }
            catch (DllNotFoundException)
            {
                return list;
            }
            catch (EntryPointNotFoundException)
            {
                return list;
            }
        }
        return list;
    }
}
