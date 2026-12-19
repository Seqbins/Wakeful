using System.Globalization;

namespace Wakeful.Core;

/// <summary>A Windows virtual-key code with its canonical Wakeful name.</summary>
public readonly record struct VirtualKey(ushort Code, string Name)
{
    /// <summary>Friendly text for menus and tooltips, e.g. "Scroll Lock".</summary>
    public string DisplayName => KeyCatalog.GetDisplayName(this);

    public override string ToString() => Name;
}

/// <summary>
/// Knows which keys Wakeful can press, how they are named in settings and on the
/// command line, and which keys are refused because pressing them has side effects.
/// </summary>
public static class KeyCatalog
{
    // Canonical names, in the order they are listed. Values are Win32 VK_* codes.
    private static readonly (string Name, ushort Code)[] Named =
    [
        ("Backspace", 0x08), ("Tab", 0x09), ("Clear", 0x0C), ("Enter", 0x0D),
        ("Shift", 0x10), ("Control", 0x11), ("Alt", 0x12), ("Pause", 0x13), ("CapsLock", 0x14),
        ("Escape", 0x1B), ("Space", 0x20), ("PageUp", 0x21), ("PageDown", 0x22),
        ("End", 0x23), ("Home", 0x24), ("Left", 0x25), ("Up", 0x26), ("Right", 0x27), ("Down", 0x28),
        ("Select", 0x29), ("Print", 0x2A), ("Execute", 0x2B), ("PrintScreen", 0x2C),
        ("Insert", 0x2D), ("Delete", 0x2E), ("Help", 0x2F),
        ("Apps", 0x5D),
        ("Multiply", 0x6A), ("Add", 0x6B), ("Separator", 0x6C), ("Subtract", 0x6D),
        ("Decimal", 0x6E), ("Divide", 0x6F),
        ("NumLock", 0x90), ("ScrollLock", 0x91),
        ("LShift", 0xA0), ("RShift", 0xA1), ("LControl", 0xA2), ("RControl", 0xA3),
        ("LAlt", 0xA4), ("RAlt", 0xA5),
        ("Attn", 0xF6), ("CrSel", 0xF7), ("ExSel", 0xF8), ("EraseEof", 0xF9),
        ("Play", 0xFA), ("Zoom", 0xFB), ("Pa1", 0xFD), ("OemClear", 0xFE),
        ("LWin", 0x5B), ("RWin", 0x5C), ("Sleep", 0x5F),
        ("LButton", 0x01), ("RButton", 0x02), ("Cancel", 0x03), ("MButton", 0x04),
        ("XButton1", 0x05), ("XButton2", 0x06),
    ];

    private static readonly Dictionary<string, ushort> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ShiftKey"] = 0x10, ["Ctrl"] = 0x11, ["ControlKey"] = 0x11, ["Menu"] = 0x12,
        ["Return"] = 0x0D, ["Esc"] = 0x1B, ["Back"] = 0x08, ["Capital"] = 0x14, ["Caps"] = 0x14,
        ["Scroll"] = 0x91, ["ScrLk"] = 0x91, ["Prior"] = 0x21, ["Next"] = 0x22,
        ["Snapshot"] = 0x2C, ["PrtSc"] = 0x2C, ["Ins"] = 0x2D, ["Del"] = 0x2E,
        ["LShiftKey"] = 0xA0, ["RShiftKey"] = 0xA1, ["LControlKey"] = 0xA2, ["RControlKey"] = 0xA3,
        ["LCtrl"] = 0xA2, ["RCtrl"] = 0xA3, ["LMenu"] = 0xA4, ["RMenu"] = 0xA5,
        ["ArrowLeft"] = 0x25, ["ArrowUp"] = 0x26, ["ArrowRight"] = 0x27, ["ArrowDown"] = 0x28,
    };

    private static readonly Dictionary<string, ushort> ByName = BuildByName();
    private static readonly Dictionary<ushort, string> ByCode = BuildByCode();

    private static readonly Dictionary<ushort, string> DisplayNames = new()
    {
        [0x91] = "Scroll Lock", [0x90] = "Num Lock", [0x14] = "Caps Lock",
        [0x21] = "Page Up", [0x22] = "Page Down", [0x2C] = "Print Screen",
        [0xA0] = "Left Shift", [0xA1] = "Right Shift", [0xA2] = "Left Ctrl", [0xA3] = "Right Ctrl",
        [0x11] = "Ctrl", [0xA4] = "Left Alt", [0xA5] = "Right Alt",
    };

    private static readonly HashSet<ushort> ToggleKeys = [0x14, 0x90, 0x91];

    // Keys that need KEYEVENTF_EXTENDEDKEY so Windows does not read them as their numpad twins.
    private static readonly HashSet<ushort> ExtendedKeys =
    [
        0x03, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E,
        0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5,
    ];

    /// <summary>Keys offered in the settings dropdown: they do nothing visible in normal apps.</summary>
    public static IReadOnlyList<VirtualKey> SafeKeys { get; } =
    [
        .. Enumerable.Range(13, 12).Select(n => FromCode((ushort)(0x70 + n - 1))),
        FromCode(0x10),
        FromCode(0x91),
    ];

    public static VirtualKey Default => FromCode(0x7E); // F15

    /// <summary>Returns the key for a virtual-key code, naming unknown codes as hex (<c>0xNN</c>).</summary>
    public static VirtualKey FromCode(ushort code) =>
        new(code, ByCode.TryGetValue(code, out var name) ? name : $"0x{code:X2}");

    /// <summary>
    /// Parses a key name (<c>F15</c>, <c>shift</c>, <c>Scroll</c>, <c>VK_F16</c>) or a hex code
    /// (<c>0x7E</c>). Does not check whether the key is allowed; see <see cref="TryResolve"/>.
    /// </summary>
    public static bool TryParse(string? text, out VirtualKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim();
        if (s.StartsWith("VK_", StringComparison.OrdinalIgnoreCase))
        {
            s = s[3..];
        }

        if (ByName.TryGetValue(s, out var code) || Aliases.TryGetValue(s, out code))
        {
            key = FromCode(code);
            return true;
        }

        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && s.Length is > 2 and <= 4
            && ushort.TryParse(s.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)
            && code is > 0 and < 0xFF)
        {
            key = FromCode(code);
            return true;
        }

        return false;
    }

    /// <summary>Parses <paramref name="text"/> and checks that Wakeful may press that key.</summary>
    public static bool TryResolve(string? text, out VirtualKey key, out string? error)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            key = default;
            error = "A key is required.";
            return false;
        }

        if (!TryParse(text, out key))
        {
            error = $"\"{text.Trim()}\" is not a key Wakeful knows. Use a name such as F15 or Shift, or a hex code such as 0x7E.";
            return false;
        }

        error = GetRejectionReason(key);
        return error is null;
    }

    /// <summary>Explains why a key may not be used, or returns null when it is allowed.</summary>
    public static string? GetRejectionReason(VirtualKey key) => key.Code switch
    {
        0x01 or 0x02 or 0x04 or 0x05 or 0x06 => $"{key.Name} is a mouse button, not a key.",
        0x5B or 0x5C => "The Windows key opens the Start menu, so it cannot be used.",
        0x5F => "The Sleep key would put the PC to sleep, so it cannot be used.",
        >= 0xA6 and <= 0xB7 => "Browser, media and volume keys change what the PC is doing, so they cannot be used.",
        0 or >= 0xFF => "That is not a valid virtual-key code.",
        _ => null,
    };

    /// <summary>True for keys from <see cref="SafeKeys"/>, which have no visible effect.</summary>
    public static bool IsSafe(VirtualKey key) => SafeKeys.Any(k => k.Code == key.Code);

    /// <summary>Lock keys flip a state, so Wakeful presses them twice to leave the state unchanged.</summary>
    public static bool IsToggleKey(VirtualKey key) => ToggleKeys.Contains(key.Code);

    public static bool IsExtendedKey(VirtualKey key) => ExtendedKeys.Contains(key.Code);

    internal static string GetDisplayName(VirtualKey key) =>
        DisplayNames.TryGetValue(key.Code, out var display) ? display : key.Name;

    private static Dictionary<string, ushort> BuildByName()
    {
        var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, code) in AllNamed())
        {
            map.TryAdd(name, code);
        }

        return map;
    }

    private static Dictionary<ushort, string> BuildByCode()
    {
        var map = new Dictionary<ushort, string>();
        foreach (var (name, code) in AllNamed())
        {
            map.TryAdd(code, name);
        }

        return map;
    }

    private static IEnumerable<(string Name, ushort Code)> AllNamed()
    {
        for (var n = 1; n <= 24; n++)
        {
            yield return ($"F{n}", (ushort)(0x70 + n - 1));
        }

        for (var c = 'A'; c <= 'Z'; c++)
        {
            yield return (c.ToString(), c);
        }

        for (var d = 0; d <= 9; d++)
        {
            yield return (d.ToString(CultureInfo.InvariantCulture), (ushort)('0' + d));
        }

        for (var d = 0; d <= 9; d++)
        {
            yield return ($"NumPad{d}", (ushort)(0x60 + d));
        }

        foreach (var entry in Named)
        {
            yield return entry;
        }

        // WinForms-style digit names ("D5"); listed last so "5" stays canonical.
        for (var d = 0; d <= 9; d++)
        {
            yield return ($"D{d}", (ushort)('0' + d));
        }
    }
}
