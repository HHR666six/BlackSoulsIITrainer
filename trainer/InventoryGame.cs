using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BlackSoulsTrainer;

internal sealed class InventoryGame : IDisposable
{
    private const int ActivateGameDelayMs = 500;
    private const int ClaimTimeoutMs = 5000;
    private const int ManualActivationTimeoutMs = 10000;
    private const int ResultTimeoutMs = 15000;
    private const int RequestLifetimeSeconds = 12;
    private const int RestoreWindow = 9;
    private const string StageMarker = ".BlackSoulsIITrainer.inventory";

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(nint window, int command);

    private readonly Process _process;
    private PendingAdd? _pending;
    private readonly record struct PendingAdd(string Id, int Quantity, long StartedAt, bool ActivationAttempted = false,
        bool WaitingForGameWindow = false);

    internal string DirectoryPath { get; }
    internal bool IsRunning => !_process.HasExited;
    internal bool Pending => _pending.HasValue;
    private string RequestPath => Path.Combine(DirectoryPath, "request.txt");

    private InventoryGame(Process process, string directory)
    {
        _process = process;
        DirectoryPath = directory;
    }

    internal static InventoryGame Start(string gameDirectory, string? stagingRoot = null)
    {
        gameDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDirectory));
        stagingRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
            stagingRoot ?? Path.Combine(Path.GetTempPath(), "BlackSoulsIITrainer")));
        if (IsStage(gameDirectory) || !GameDirectory.IsSupported(gameDirectory))
            throw new InvalidOperationException("请选择 BLACK SOULS II 的安装目录");
        if (!RgssRuntime.IsSupportedLibrary(Path.Combine(gameDirectory, "System", "RGSS300.dll")))
            throw new InvalidOperationException("此 RGSS300.dll 版本尚未适配");
        using var launchLock = new Mutex(false, @"Local\BlackSoulsIITrainer.InventoryGame");
        try
        {
            if (!launchLock.WaitOne(0))
                throw new InvalidOperationException("另一个修改器窗口正在启动游戏");
        }
        catch (AbandonedMutexException)
        {
            // The other launcher exited before releasing the lock.
        }
        try
        {
            return StartGame(gameDirectory, stagingRoot);
        }
        finally { launchLock.ReleaseMutex(); }
    }

    private static InventoryGame StartGame(string gameDirectory, string stagingRoot)
    {
        if (IsGameOpen(gameDirectory, stagingRoot, out bool unknownProcess))
            throw new InvalidOperationException("请在游戏中保存并退出，再从这里启动");
        if (unknownProcess) throw new InvalidOperationException("无法确认有无运行中的游戏，请先退出游戏");

        Directory.CreateDirectory(stagingRoot);
        if (File.GetAttributes(stagingRoot).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("游戏临时目录不能是目录链接");
        foreach (string old in Directory.EnumerateDirectories(stagingRoot))
            DeleteStage(old);
        string stage = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        File.WriteAllText(Path.Combine(stage, StageMarker), "BlackSoulsIITrainer inventory stage");
        Process? process = null;
        try
        {
            string exe = Path.Combine(stage, "Game.exe");
            File.Copy(Path.Combine(gameDirectory, "Game.exe"), exe);
            File.Copy(Path.Combine(gameDirectory, "Game.ini"), Path.Combine(stage, "Game.ini"));
            CopyLibrary(gameDirectory, stage);
            foreach (string dll in Directory.EnumerateFiles(gameDirectory, "*.dll"))
                File.Copy(dll, Path.Combine(stage, Path.GetFileName(dll)));
            GameScripts.PrepareArchive(Path.Combine(gameDirectory, "Game.rgss3a"),
                Path.Combine(stage, "Game.rgss3a"), BridgeScript);

            if (IsGameOpen(gameDirectory, stagingRoot, out unknownProcess))
                throw new InvalidOperationException("请在游戏中保存并退出，再从这里启动");
            if (unknownProcess) throw new InvalidOperationException("无法确认有无运行中的游戏，请先退出游戏");
            var info = new ProcessStartInfo(exe) { WorkingDirectory = stage, UseShellExecute = false };
            info.Environment["BS2_TRAINER_GAME_DIRECTORY"] = gameDirectory;
            info.Environment["BS2_TRAINER_INVENTORY_DIRECTORY"] = stage;
            process = Process.Start(info) ?? throw new InvalidOperationException("游戏启动失败");
            process.Exited += (_, _) => Task.Run(() => DeleteStage(stage, retry: true));
            process.EnableRaisingEvents = true;
            return new InventoryGame(process, stage);
        }
        catch
        {
            if (process is null) DeleteStage(stage);
            else process.Dispose();
            throw;
        }
    }

    private static void CopyLibrary(string gameDirectory, string stage)
    {
        string system = Path.Combine(stage, "System");
        Directory.CreateDirectory(system);
        File.Copy(Path.Combine(gameDirectory, "System", "RGSS300.dll"), Path.Combine(system, "RGSS300.dll"));
    }

    private static bool IsGameOpen(string original, string stagingRoot, out bool unknownProcess)
    {
        unknownProcess = false;
        var processes = Process.GetProcessesByName("Game");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    string? path = process.MainModule?.FileName;
                    if (path is null) unknownProcess = true;
                    if (string.Equals(path, Path.Combine(original, "Game.exe"), StringComparison.OrdinalIgnoreCase) ||
                        path?.StartsWith(stagingRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == true)
                        return true;
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    unknownProcess = true;
                    ErrorLog.Write("检查游戏进程", exception);
                }
            }
            return false;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    internal static bool IsStage(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return Guid.TryParseExact(name, "N", out _) && File.Exists(Path.Combine(path, StageMarker));
    }

    private static void DeleteStage(string path, bool retry = false)
    {
        string marker = Path.Combine(path, StageMarker);
        int attempts = retry ? 5 : 1;
        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                if (!IsStage(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return;
                foreach (string entry in Directory.EnumerateFileSystemEntries(path))
                {
                    if (string.Equals(entry, marker, StringComparison.OrdinalIgnoreCase)) continue;
                    var attributes = File.GetAttributes(entry);
                    if (attributes.HasFlag(FileAttributes.Directory))
                        Directory.Delete(entry, recursive: !attributes.HasFlag(FileAttributes.ReparsePoint));
                    else
                        File.Delete(entry);
                }
                File.Delete(marker);
                Directory.Delete(path);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == attempts) ErrorLog.Write("清理游戏临时目录", exception);
                else Thread.Sleep(200);
            }
        }
    }

    public void Dispose() => _process.Dispose();

    internal void Add(LiveActorReader.Identity owner, LivePartyEditor.CatalogItem item, int quantity)
    {
        if (!IsRunning || Pending || quantity < 1 || quantity > Math.Min(item.Limit, LivePartyEditor.MaxQuantity))
            throw new InvalidOperationException("请检查添加数量或等待上一次操作完成");
        var request = new PendingAdd(Guid.NewGuid().ToString("N"), quantity, Environment.TickCount64);
        long expires = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + RequestLifetimeSeconds;
        string temporary = Path.Combine(DirectoryPath, "request.tmp");
        string command = FormattableString.Invariant(
            $"{request.Id} {expires} {owner.Party} {owner.System} {(int)item.Key.Kind} {item.Key.Id} {quantity}");
        File.WriteAllText(temporary, command);
        // Any unclaimed file left by an earlier request has already expired.
        File.Move(temporary, RequestPath, overwrite: true);
        _pending = request;
    }

    internal string? ResumeGameForPendingAdd(nint trainerWindow)
    {
        if (_pending is not { ActivationAttempted: false } request ||
            Environment.TickCount64 - request.StartedAt < ActivateGameDelayMs)
            return null;
        nint foreground = GetForegroundWindow();
        if ((foreground != 0 && foreground != trainerWindow) || !File.Exists(RequestPath)) return null;

        // RGSS stops updating while inactive. Leave any other foreground application alone.
        _pending = request with { ActivationAttempted = true, WaitingForGameWindow = true };
        _process.Refresh();
        if (_process.HasExited) return null;
        nint window = _process.MainWindowHandle;
        if (window != 0)
        {
            if (IsIconic(window)) ShowWindowAsync(window, RestoreWindow);
            if (SetForegroundWindow(window))
            {
                _pending = request with { ActivationAttempted = true };
                return "已切换到游戏窗口，正在添加道具…";
            }
        }

        return "请切换到游戏窗口，添加请求仍在等待处理";
    }

    internal string? Poll()
    {
        if (_pending is not { } request) return null;
        long elapsed = Environment.TickCount64 - request.StartedAt;
        string response = Path.Combine(DirectoryPath, $"response-{request.Id}.txt");
        try
        {
            if (File.Exists(response))
            {
                string result = File.ReadAllText(response);
                _pending = null;
                try { File.Delete(response); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    ErrorLog.Write("清理道具添加结果", exception);
                }
                return FormatResult(result, request.Quantity);
            }

            int claimTimeout = request.WaitingForGameWindow ? ManualActivationTimeoutMs : ClaimTimeoutMs;
            if (elapsed >= claimTimeout)
            {
                try
                {
                    File.Move(RequestPath, Path.Combine(DirectoryPath, "request.cancelled"), overwrite: true);
                    _pending = null;
                    return request.WaitingForGameWindow ? "游戏窗口未处理请求，添加已取消，可重试" :
                        "游戏暂未回应，添加已取消，可重试";
                }
                catch (FileNotFoundException)
                {
                    // The game has already claimed the request.
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (elapsed >= ResultTimeoutMs) ErrorLog.Write("读取道具添加结果", exception);
        }

        if (elapsed < ResultTimeoutMs) return null;
        _pending = null;
        return "等待结果超时，请先查看背包";
    }

    private static string FormatResult(string result, int requested)
    {
        string[] fields = result.Trim().Split(' ');
        return fields[0] switch
        {
            "ok" when fields.Length == 3 &&
                int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int added) &&
                int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int total) &&
                added > 0 && added <= requested && total >= added =>
                added == requested ? $"已添加 {added} 件，背包现有 {total} 件" :
                    $"已添加 {added}/{requested} 件，背包现有 {total} 件",
            "scene" => "请在游戏地图或主菜单中添加",
            "party" => "存档已切换，请重新选择道具",
            "limit" => "该道具已达到数量上限",
            "expired" => "添加请求已过期，可重试",
            _ => "游戏未确认添加结果，请查看背包"
        };
    }

    private const string BridgeScript = """
        # encoding: UTF-8
        module TrainerInventory
          DIRECTORY = ENV.fetch('BS2_TRAINER_INVENTORY_DIRECTORY')
          REQUEST = File.join(DIRECTORY, 'request.txt')
          CLAIM = File.join(DIRECTORY, 'request.processing')

          def self.update(scene)
            return unless Graphics.frame_count % 6 == 0 && File.file?(REQUEST)
            File.rename(REQUEST, CLAIM)
            begin
              command = File.read(CLAIM)
              fields = /\A([0-9a-f]{32}) (\d+) (\d+) (\d+) ([0-2]) (\d{1,5}) (\d{1,2})\z/.match(command)
              return unless fields
              request_id, expires, party, system, kind, item_id, quantity = fields.captures
              result = apply(scene, expires.to_i, party.to_i, system.to_i, kind.to_i, item_id.to_i, quantity.to_i)
              response = File.join(DIRECTORY, "response-#{request_id}.txt")
              temporary = response + '.tmp'
              File.open(temporary, 'w') { |file| file.puts result }
              File.rename(temporary, response)
            ensure
              File.delete(CLAIM)
            end
          rescue SystemCallError
            # Closing the trainer or cancelling a pending command must not interrupt the game.
          end

          def self.apply(scene, expires, owner, system, kind, id, quantity)
            return 'expired' if Time.now.to_i >= expires
            return 'scene' unless SceneManager.scene.equal?(scene) && (scene.is_a?(Scene_Map) || scene.is_a?(Scene_Menu))
            party = $game_party
            return 'party' unless party && party.object_id * 2 == owner &&
              $game_system && $game_system.object_id * 2 == system
            return 'error' unless id > 0 && quantity > 0
            item = [$data_items, $data_weapons, $data_armors][kind][id]
            return 'error' unless item && item.id == id && !item.name.strip.empty?
            return 'error' if kind == 0 && id == 193

            limited = item.note.include?('<保存禁止>')
            if kind == 0
              limited ||= item.itype_id == 2 || [1, 2, 47, 71].include?(id)
              limited ||= !item.consumable && item.effects.any? { |effect| effect.code == 44 }
            end
            previous = party.item_number(item)
            available = [party.max_item_number(item), 99].min - previous
            if limited
              elsewhere = party.respond_to?(:item_keep_number) ? party.item_keep_number(item) : 0
              elsewhere += party.all_members.inject(0) { |total, actor| total + actor.equips.count(item) } if kind != 0
              available = [available, 1 - previous - elsewhere].min
            end
            return 'limit' if available <= 0

            party.gain_item(item, [available, quantity].min)
            total = party.item_number(item)
            total > previous ? "ok #{total - previous} #{total}" : 'error'
          rescue StandardError
            'error'
          end
        end

        class Scene_Base
          alias trainer_inventory_update_basic update_basic
          def update_basic
            trainer_inventory_update_basic
            TrainerInventory.update(self)
          end
        end
        """;
}
