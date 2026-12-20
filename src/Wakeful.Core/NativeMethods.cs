using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Wakeful.Core;

/// <summary>The two Win32 calls Wakeful needs, behind an interface so the service can be tested.</summary>
public interface IKeepAwakeNative
{
    /// <summary>Simulates pressing and releasing <paramref name="key"/>.</summary>
    /// <exception cref="Win32Exception">Windows refused the input.</exception>
    void SendKeyPress(VirtualKey key);

    /// <summary>Asks Windows to keep the system and display on (true) or clears that request (false).</summary>
    /// <exception cref="Win32Exception">The call failed.</exception>
    void SetKeepAwake(bool keepAwake);

    /// <summary>
    /// Tick count (ms since boot, wrapping) of the last input event Windows saw, real or simulated
    /// (<c>GetLastInputInfo</c>).
    /// </summary>
    uint GetLastInputTick();

    /// <summary>The current tick count on the same clock as <see cref="GetLastInputTick"/>.</summary>
    uint GetTickCount();
}

/// <summary>One key event of a simulated key press.</summary>
public readonly record struct KeyStroke(ushort VirtualKeyCode, bool KeyUp, bool Extended);

public static class KeyStrokeBuilder
{
    /// <summary>
    /// The events for one press: down then up. Lock keys (Scroll, Num, Caps) are pressed twice
    /// so their on/off state ends where it started.
    /// </summary>
    public static IReadOnlyList<KeyStroke> Build(VirtualKey key)
    {
        var extended = KeyCatalog.IsExtendedKey(key);
        var down = new KeyStroke(key.Code, KeyUp: false, extended);
        var up = new KeyStroke(key.Code, KeyUp: true, extended);
        return KeyCatalog.IsToggleKey(key) ? [down, up, down, up] : [down, up];
    }
}

/// <summary>P/Invoke implementation of <see cref="IKeepAwakeNative"/> for Windows.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsKeepAwakeNative : IKeepAwakeNative
{
    /// <summary>Tag placed in <c>dwExtraInfo</c> so Wakeful's own input can be recognised ("WAKE").</summary>
    public const nuint ExtraInfoTag = 0x57414B45;

    private const uint InputKeyboard = 1;
    private const uint KeyEventExtendedKey = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint MapVkToVsc = 0;

    [Flags]
    private enum ExecutionState : uint
    {
        SystemRequired = 0x0000_0001,
        DisplayRequired = 0x0000_0002,
        Continuous = 0x8000_0000,
    }

    public void SendKeyPress(VirtualKey key)
    {
        var strokes = KeyStrokeBuilder.Build(key);
        var inputs = new Input[strokes.Count];
        for (var i = 0; i < strokes.Count; i++)
        {
            var s = strokes[i];
            var flags = (s.KeyUp ? KeyEventKeyUp : 0) | (s.Extended ? KeyEventExtendedKey : 0);
            inputs[i] = new Input
            {
                Type = InputKeyboard,
                Union = new InputUnion
                {
                    Keyboard = new KeyboardInput
                    {
                        VirtualKey = s.VirtualKeyCode,
                        ScanCode = (ushort)MapVirtualKeyW(s.VirtualKeyCode, MapVkToVsc),
                        Flags = flags,
                        Time = 0,
                        ExtraInfo = ExtraInfoTag,
                    },
                },
            };
        }

        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent != inputs.Length)
        {
            // Blocked by UIPI (an elevated window has focus) or the secure desktop is showing.
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows blocked the simulated key press.");
        }
    }

    public void SetKeepAwake(bool keepAwake)
    {
        var state = keepAwake
            ? ExecutionState.Continuous | ExecutionState.SystemRequired | ExecutionState.DisplayRequired
            : ExecutionState.Continuous;
        // The return value is the previous state, which may legitimately be 0, so only a
        // non-zero last error means failure.
        if (SetThreadExecutionState(state) == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "SetThreadExecutionState failed.");
        }
    }

    public uint GetLastInputTick()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "GetLastInputInfo failed.");
        }

        return info.Time;
    }

    public uint GetTickCount() => unchecked((uint)Environment.TickCount);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo plii);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint cInputs, [In] Input[] pInputs, int cbSize);

    [LibraryImport("user32.dll")]
    private static partial uint MapVirtualKeyW(uint uCode, uint uMapType);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial ExecutionState SetThreadExecutionState(ExecutionState esFlags);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    // The union must be as large as its biggest member (MOUSEINPUT) or SendInput rejects cbSize.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }
}
