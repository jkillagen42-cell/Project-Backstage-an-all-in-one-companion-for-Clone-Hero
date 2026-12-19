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
