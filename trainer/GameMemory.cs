using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BlackSoulsTrainer;

internal interface IGameMemory
{
    bool TryRead(long address, int length, out byte[] buffer);
    int? ReadRawInt32(long address);
    bool WriteRawInt32(long address, int raw);
}

internal sealed class GameMemory : IGameMemory, IDisposable
{
    internal const int MinFixnum = -1_073_741_824, MaxFixnum = 1_073_741_823;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(IntPtr handle, out uint exitCode);
    [DllImport("kernel32.dll")]
    private static extern bool ReadProcessMemory(IntPtr handle, IntPtr address, byte[] data, IntPtr size, out IntPtr read);
    [DllImport("kernel32.dll", EntryPoint = "ReadProcessMemory")]
    private static extern bool ReadInt32(IntPtr handle, IntPtr address, out int data, IntPtr size, out IntPtr read);
    [DllImport("kernel32.dll")]
    private static extern bool WriteProcessMemory(IntPtr handle, IntPtr address, ref int data, IntPtr size, out IntPtr written);

    private IntPtr _handle;
    internal long ModuleBase { get; }
    internal bool CanWrite { get; }
    internal bool IsAlive => _handle != IntPtr.Zero && GetExitCodeProcess(_handle, out uint code) && code == 259;

    private GameMemory(IntPtr handle, long moduleBase, bool canWrite)
    {
        _handle = handle;
        ModuleBase = moduleBase;
        CanWrite = canWrite;
    }

    internal static (GameMemory? Memory, string Status) Attach(string directory, bool readOnly = false)
    {
        string executable = Path.Combine(Path.GetFullPath(directory), "Game.exe");
        var processes = Process.GetProcessesByName("Game");
        string status = "等待启动 BLACK SOULS II";
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (!string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var module = process.Modules.Cast<ProcessModule>()
                        .FirstOrDefault(m => m.ModuleName.Equals("RGSS300.dll", StringComparison.OrdinalIgnoreCase));
                    if (module is null)
                    {
                        status = "等待游戏加载 RGSS300.dll";
                        continue;
                    }
                    long moduleBase = RgssRuntime.FindModuleBase(module);
                    if (moduleBase == 0) return (null, "此 RGSS300.dll 版本尚未适配");
                    const uint readAccess = 0x0410;
                    const uint writeAccess = 0x0028;
                    var handle = readOnly ? IntPtr.Zero : OpenProcess(readAccess | writeAccess, false, process.Id);
                    bool canWrite = handle != IntPtr.Zero;
                    if (!canWrite) handle = OpenProcess(readAccess, false, process.Id);
                    if (handle != IntPtr.Zero)
                        return (new GameMemory(handle, moduleBase, canWrite), "");
                    status = "游戏已运行，进程读取权限不足";
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
                    or IOException or UnauthorizedAccessException)
                {
                    ErrorLog.Write("连接 BLACK SOULS II", ex);
                }
            }
            return (null, status);
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static bool ValidRange(long address, int size)
        => size > 0 && address >= 0x10000 && address <= 0x80000000L - size;

    public bool TryRead(long address, int length, out byte[] buffer)
    {
        buffer = [];
        if (_handle == IntPtr.Zero || !ValidRange(address, length)) return false;
        var data = new byte[length];
        if (!ReadProcessMemory(_handle, (IntPtr)address, data, (IntPtr)length, out var read) || read.ToInt64() != length)
            return false;
        buffer = data;
        return true;
    }

    public int? ReadRawInt32(long address)
        => _handle != IntPtr.Zero && ValidRange(address, 4) &&
            ReadInt32(_handle, (IntPtr)address, out int data, (IntPtr)4, out var read) && read.ToInt64() == 4
            ? data : null;

    public bool WriteRawInt32(long address, int raw)
        => CanWrite && _handle != IntPtr.Zero && ValidRange(address, 4) &&
            WriteProcessMemory(_handle, (IntPtr)address, ref raw, (IntPtr)4, out var written) && written.ToInt64() == 4;

    internal static int EncodeFixnum(int value)
    {
        if (value is < MinFixnum or > MaxFixnum)
            throw new ArgumentOutOfRangeException(nameof(value));
        return (value << 1) | 1;
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        CloseHandle(_handle);
        _handle = IntPtr.Zero;
    }
}
