using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Wakeful;

/// <summary>
/// A window that follows Windows between light and dark while it is open. WinForms swaps its
/// palette then, but it themes buttons, boxes and the title bar only when their handles are
/// created, so the window recreates its handles. What the user has typed or ticked is kept.
/// </summary>
internal abstract class ThemedForm : Form
{
    private const int UseImmersiveDarkMode = 20; // DWMWA_USE_IMMERSIVE_DARK_MODE

    private bool _dark = Application.IsDarkModeEnabled;

    protected ThemedForm()
    {
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    /// <summary>
    /// Sets the icon and the colours Wakeful picks itself. Each window calls this at the end of its
    /// constructor; it runs again after every theme change.
    /// </summary>
    protected void ApplyTheme()
    {
        Icon = TrayIcons.WindowIcon();
        ApplyThemeColours();
    }

    /// <summary>Sets the window's own colours and pictures for the current theme.</summary>
    protected abstract void ApplyThemeColours();

    /// <summary>Rebuilds the window when the theme is no longer the one it was built for.</summary>
    internal void FollowTheme()
    {
        if (IsDisposed || Disposing || _dark == Application.IsDarkModeEnabled)
        {
            return;
        }

        _dark = Application.IsDarkModeEnabled;
        Rebuild();
    }

    internal void RebuildForTests() => Rebuild();

    private void Rebuild()
    {
        ApplyTheme();
        DropOldLook(this);
        if (IsHandleCreated)
        {
            RecreateHandle();
        }
    }

    /// <summary>
    /// Buttons remember how they were drawn and text boxes their background, both from the old
    /// theme. They forget it only when the style or colour changes, so change it and set it back.
    /// </summary>
    private static void DropOldLook(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            if (control is Button button)
            {
                var style = button.FlatStyle;
                button.FlatStyle = FlatStyle.Popup;
                button.GetPreferredSize(Size.Empty); // measuring picks up the new style
                button.FlatStyle = style;
            }
            else if (control is TextBoxBase box)
            {
                box.BackColor = Color.Gray;
                box.ResetBackColor();
            }

            DropOldLook(control);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // WinForms darkens the title bar only when a window is first shown, not when it is rebuilt.
        var dark = Application.IsDarkModeEnabled ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, UseImmersiveDarkMode, ref dark, sizeof(int));
    }

    protected override void Dispose(bool disposing)
    {
        // A static event: without this it would keep the closed window alive.
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        base.Dispose(disposing);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Switching between light and dark mode raises the General category.
        if (IsHandleCreated && e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            BeginInvoke(() =>
            {
                Application.SetColorMode(SystemColorMode.System); // swaps the palette
                FollowTheme();
            });
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
