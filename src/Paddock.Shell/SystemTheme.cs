using Microsoft.Win32;
using Paddock.Core.Services;

namespace Paddock.Shell;

/// <summary>
/// What Windows itself is set to: light or dark apps (Settings →
/// Personalisation → Colours). Paddock's "system" theme follows it.
/// </summary>
public static class SystemTheme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>True when Windows is set to light apps. Dark when it cannot be read.</summary>
    public static bool AppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: false);
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not read the Windows app theme: {ex.Message}");
            return false;
        }
    }
}
