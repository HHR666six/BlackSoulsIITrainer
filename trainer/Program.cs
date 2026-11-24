namespace BlackSoulsTrainer;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length > 1)
        {
            MessageBox.Show("用法：BlackSoulsIITrainer.exe [游戏目录]", "BLACK SOULS II 修改器");
            return;
        }
        string? directory = args.Length == 1 ? args[0] : null;
        if (directory is null)
        {
            try { directory = GameDirectory.Find(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                ErrorLog.Write("查找游戏目录", ex);
            }
        }
        while (true)
        {
            string? validated = null;
            try
            {
                if (directory is not null && GameDirectory.IsSupported(directory) && !InventoryGame.IsStage(directory))
                    validated = Path.GetFullPath(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                ErrorLog.Write("检查游戏目录", ex);
            }
            if (validated is not null)
            {
                Application.Run(new MainForm(validated));
                return;
            }
            if (directory is not null)
                MessageBox.Show("所选目录没有可识别的 BLACK SOULS II 安装。", "BLACK SOULS II 修改器");
            using var picker = new FolderBrowserDialog { Description = "选择 BLACK SOULS II 的游戏目录" };
            if (picker.ShowDialog() != DialogResult.OK) return;
            directory = picker.SelectedPath;
            try
            {
                if (GameDirectory.IsSupported(directory) && !InventoryGame.IsStage(directory)) GameDirectory.Remember(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                ErrorLog.Write("保存游戏目录", ex);
            }
        }
    }
}
