using GanttStudio.App.Infrastructure;
using System.Windows;
using GanttStudio.Core.Settings;
using GanttStudio.ViewModels.Services;
using Microsoft.Win32;

namespace GanttStudio.App.Services;

/// <summary>Switches between the light and dark colour dictionaries at runtime.</summary>
public sealed class ThemeService : IThemeService
{
    private static readonly Uri LightUri = new("/Themes/Colors.Light.xaml", UriKind.Relative);
    private static readonly Uri DarkUri = new("/Themes/Colors.Dark.xaml", UriKind.Relative);

    public bool IsDark { get; private set; }

    public bool Apply(AppThemeMode mode)
    {
        var dark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => SystemPrefersDark(),
        };
        var app = Application.Current;
        if (app is null) return dark;
        var dictionaries = app.Resources.MergedDictionaries;
        var colors = new ResourceDictionary { Source = dark ? DarkUri : LightUri };
        var index = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var src = dictionaries[i].Source?.OriginalString ?? string.Empty;
            if (src.Contains("Colors.", StringComparison.OrdinalIgnoreCase)) index = i;
        }
        if (index >= 0) dictionaries[index] = colors;
        else dictionaries.Insert(0, colors);
        IsDark = dark;
        return dark;
    }

    /// <summary>Reads the Windows "app mode" setting (light or dark).</summary>
    public static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception ex)
        {
            Log.Error("Reading the Windows light/dark setting failed; using light", ex);
            return false;
        }
    }
}
