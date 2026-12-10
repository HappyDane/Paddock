using System.Windows;
using System.Windows.Interop;
using Paddock.Shell;

namespace Paddock.App.Helpers;

/// <summary>
/// Makes one of Paddock's ordinary windows (Settings, Auto-Organize, the
/// dialogs) match the theme all the way up: a dark window gets a dark title
/// bar instead of a white strip across its top, and switches with the theme
/// while it is open.
/// </summary>
internal static class WindowTheme
{
    internal static void Follow(Window window)
    {
        if (Application.Current is not App app)
            return;

        void Apply()
        {
            var handle = new WindowInteropHelper(window).Handle;
            WindowStyles.UseDarkTitleBar(handle, app.IsDarkTheme);
        }

        window.SourceInitialized += (_, _) => Apply();
        app.ThemeChanged += Apply;
        window.Closed += (_, _) => app.ThemeChanged -= Apply;
    }
}
