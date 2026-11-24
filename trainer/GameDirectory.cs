using System.Diagnostics;
using Microsoft.Win32;

namespace BlackSoulsTrainer;

internal static class GameDirectory
{
    private static readonly string PreferencePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BlackSoulsIITrainer", "game-directory.txt");

    internal static bool IsSupported(string directory)
    {
        if (!File.Exists(Path.Combine(directory, "Game.exe")) ||
            !File.Exists(Path.Combine(directory, "Game.rgss3a")) ||
            !File.Exists(Path.Combine(directory, "System", "RGSS300.dll"))) return false;

        string ini = Path.Combine(directory, "Game.ini");
        if (!File.Exists(ini)) return false;
        return File.ReadLines(ini).Select(line => line.Split('=', 2, StringSplitOptions.TrimEntries))
            .Any(parts => parts.Length == 2 && parts[0].Equals("Title", StringComparison.OrdinalIgnoreCase) &&
                (parts[1].Equals("BLACK SOULS II Full Ver.", StringComparison.OrdinalIgnoreCase) ||
                 parts[1].Equals("BLACK SOULS II", StringComparison.OrdinalIgnoreCase)));
    }

    internal static string? Find()
    {
        var processes = Process.GetProcessesByName("Game");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    var path = Path.GetDirectoryName(process.MainModule?.FileName);
                    if (path is not null && !InventoryGame.IsStage(path) && IsSupported(path)) return path;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    ErrorLog.Write("读取运行中的游戏目录", ex);
                }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }

        string? preferred = File.Exists(PreferencePath) ? File.ReadAllText(PreferencePath).Trim() : null;
        string? steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam") is { } key
            ? ReadSteamPath(key) : null;
        var candidates = new[] { preferred, AppContext.BaseDirectory, Environment.CurrentDirectory,
            steam is null ? null : Path.Combine(steam, "steamapps", "common", "BLACK SOULS II") };
        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) &&
            !InventoryGame.IsStage(path) && IsSupported(path));
    }

    private static string? ReadSteamPath(RegistryKey key)
    {
        using (key) return key.GetValue("SteamPath") as string;
    }

    internal static void Remember(string directory)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
        File.WriteAllText(PreferencePath, directory);
    }
}
