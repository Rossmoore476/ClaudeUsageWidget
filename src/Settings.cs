using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace ClaudeUsageWidget;

public static class AppPaths
{
    public static string Data { get; } = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeUsageWidget")).FullName;
}

public static class Log
{
    public static string File { get; } = Path.Combine(AppPaths.Data, "log.txt");

    public static void Write(string message)
    {
        try
        {
            if (System.IO.File.Exists(File) && new FileInfo(File).Length > 200_000) System.IO.File.Delete(File);
            System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

public sealed class Settings
{
    /// <summary>Use Claude's terracotta for the bars instead of the blue in the iOS widget.</summary>
    public bool TerracottaBars { get; set; }

    /// <summary>Always show rings, even when there is room for bars.</summary>
    public bool Compact { get; set; }

    /// <summary>Draw the box behind the widget. When off, it sits directly on the taskbar.</summary>
    public bool ShowBackground { get; set; } = true;

    /// <summary>Also put the widget on the taller taskbar a 2-in-1 has while it's used as a tablet.</summary>
    public bool ShowOnTabletTaskbar { get; set; }

    /// <summary>Always show the system tray icon. When off, it only shows while the widget doesn't.</summary>
    public bool ShowTrayIcon { get; set; }

    /// <summary>Show the system tray icon and never the widget, whatever the other settings say.</summary>
    public bool TrayIconOnly { get; set; }

    /// <summary>Full path to claude.exe or claude.cmd. Only needed when the widget can't find it.</summary>
    public string? ClaudePath { get; set; }

    public int RefreshMinutes { get; set; } = 5;

    private static string FilePath => Path.Combine(AppPaths.Data, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { Log.Write($"Couldn't read settings: {ex.Message}"); }
        return new Settings();
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Couldn't save settings: {ex.Message}"); }
    }
}

public static class StartWithWindows
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "ClaudeUsageWidget";

    public static bool IsOn
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue(Name) is not null; }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
