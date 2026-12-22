namespace Wakeful;

/// <summary>
/// Colours for the few places Wakeful picks its own text colour. Everything else comes from
/// WinForms, which follows the Windows app theme (light or dark) through
/// <see cref="Application.SetColorMode"/>.
/// </summary>
internal static class Theme
{
    private static bool Dark => Application.IsDarkModeEnabled;

    /// <summary>Secondary text such as hints under a control.</summary>
    public static Color HintText => SystemColors.GrayText;

    /// <summary>Something the user should act on now, e.g. "press a key".</summary>
    public static Color AccentText => Dark ? Color.FromArgb(0x6C, 0xB8, 0xFF) : SystemColors.HotTrack;

    public static Color WarningText => Dark ? Color.FromArgb(0xE8, 0xB8, 0x4A) : Color.FromArgb(0x9A, 0x67, 0x00);

    public static Color ErrorText => Dark ? Color.FromArgb(0xFF, 0x8A, 0x80) : Color.Firebrick;

    /// <summary>The default link blue is hard to read on a dark background.</summary>
    public static void StyleLink(LinkLabel link)
    {
        // Color.Empty goes back to the default colours, for a window that was dark before.
        link.LinkColor = Dark ? Color.FromArgb(0x6C, 0xB8, 0xFF) : Color.Empty;
        link.ActiveLinkColor = Dark ? Color.FromArgb(0x99, 0xEB, 0xFF) : Color.Empty;
        link.VisitedLinkColor = Dark ? Color.FromArgb(0x6C, 0xB8, 0xFF) : Color.Empty;
    }
}
