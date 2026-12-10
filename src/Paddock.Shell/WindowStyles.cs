using System.Runtime.InteropServices;
using Paddock.Core.Services;

namespace Paddock.Shell;

/// <summary>Small window-style adjustments the WPF layer cannot make itself.</summary>
public static class WindowStyles
{
    /// <summary>
    /// Passes this process's right to put a window in front of the user on to
    /// whoever shows one next. Windows only lets the program the user just
    /// started (or is working in) come to the front; a second Paddock.exe has
    /// that right, the running Paddock it wakes does not — and its window
    /// would open behind everything.
    /// </summary>
    public static void LetAnotherProcessTakeForeground()
        => NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);

    /// <summary>
    /// Turns a window into a pure visual: the mouse goes straight through it,
    /// it is never activated, and it has no Alt-Tab entry. Used for the
    /// rectangle shown while a paddock is drawn on the desktop.
    /// </summary>
    public static void MakeClickThroughOverlay(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero)
            return;

        var exStyle = (long)NativeMethods.GetWindowLongPtr(windowHandle, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(
            windowHandle,
            NativeMethods.GWL_EXSTYLE,
            (IntPtr)(exStyle
                     | NativeMethods.WS_EX_TRANSPARENT
                     | NativeMethods.WS_EX_NOACTIVATE
                     | NativeMethods.WS_EX_TOOLWINDOW));
    }

    /// <summary>
    /// Frosted glass: asks the desktop compositor to draw a blurred copy of
    /// whatever is behind the window (the wallpaper, for a paddock) underneath
    /// it. The window's own see-through pixels then show the blur, so its
    /// background colour becomes a tint over frosted glass.
    ///
    /// The blur fills the window's whole rectangle; pair it with
    /// <see cref="SetRoundedRegion"/> so it follows rounded corners. Returns
    /// false where Windows does not offer it (the paddock then stays plain).
    /// </summary>
    public static bool SetBlurBehind(IntPtr windowHandle, bool enabled)
    {
        if (windowHandle == IntPtr.Zero)
            return false;

        var accent = new NativeMethods.AccentPolicy
        {
            AccentState = enabled ? NativeMethods.ACCENT_ENABLE_BLURBEHIND : NativeMethods.ACCENT_DISABLED,
        };

        var size = Marshal.SizeOf<NativeMethods.AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.StructureToPtr(accent, buffer, fDeleteOld: false);

            var data = new NativeMethods.WindowCompositionAttributeData
            {
                Attribute = NativeMethods.WCA_ACCENT_POLICY,
                Data = buffer,
                SizeOfData = size,
            };

            if (NativeMethods.SetWindowCompositionAttribute(windowHandle, ref data))
                return true;

            Log.Warn($"Windows declined the frosted-glass effect (error {Marshal.GetLastWin32Error()}).");
            return false;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            Log.Warn("This version of Windows has no frosted-glass effect; paddocks stay plain.");
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Clips the window to a rounded rectangle (physical pixels). Everything
    /// outside — including the compositor's blur — is cut away and clicks
    /// there fall through to the desktop. Pass a radius of zero or less to
    /// remove the clip again.
    /// </summary>
    public static void SetRoundedRegion(IntPtr windowHandle, int width, int height, int radius)
    {
        if (windowHandle == IntPtr.Zero)
            return;

        if (radius <= 0 || width <= 0 || height <= 0)
        {
            NativeMethods.SetWindowRgn(windowHandle, IntPtr.Zero, true);
            return;
        }

        // The ellipse size is the corner's diameter; the +1s cover the
        // exclusive right and bottom edges of a GDI region.
        var region = NativeMethods.CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        if (region == IntPtr.Zero)
            return;

        if (NativeMethods.SetWindowRgn(windowHandle, region, true) == 0)
            NativeMethods.DeleteObject(region);
    }

    /// <summary>
    /// Moves and resizes a window in one step (physical pixels), leaving its
    /// z-order and activation alone. Setting a WPF window's Left and Width
    /// one after the other moves it twice, which shows as a wobble on the
    /// far edge while a paddock is resized from its left or top.
    /// </summary>
    public static bool SetBounds(IntPtr windowHandle, int x, int y, int width, int height)
    {
        if (windowHandle == IntPtr.Zero || width <= 0 || height <= 0)
            return false;

        return NativeMethods.SetWindowPos(
            windowHandle,
            IntPtr.Zero,
            x,
            y,
            width,
            height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Gives a window a dark (or the standard light) title bar, so a dark
    /// dialog is not topped by a white strip. Does nothing on versions of
    /// Windows without dark title bars.
    /// </summary>
    public static void UseDarkTitleBar(IntPtr windowHandle, bool dark)
    {
        if (windowHandle == IntPtr.Zero)
            return;

        try
        {
            var value = dark ? 1 : 0;

            if (NativeMethods.DwmSetWindowAttribute(windowHandle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int)) != 0)
                NativeMethods.DwmSetWindowAttribute(windowHandle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref value, sizeof(int));
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            // No compositor API: the title bar stays as Windows draws it.
        }
    }

    /// <summary>
    /// Asks Windows 11 to round a window's corners, as it does for its own
    /// menus. Ignored on Windows 10, where the window stays square.
    /// </summary>
    public static void RoundCorners(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero)
            return;

        try
        {
            var value = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(windowHandle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int));
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            // Not available: square corners.
        }
    }
}
