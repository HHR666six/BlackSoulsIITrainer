# BlackSoulsIITrainer

适用于 Windows 上的《BLACK SOULS II》的单机修改器，支持 Steam Full Ver. 中经验证的 32 位 RGSS300.dll。

## 使用

1. 从 Releases 下载 `BlackSoulsIITrainer.exe` 并启动。首次运行会尝试识别已启动的游戏和默认 Steam 库，也可以选择 `Game.exe` 所在的安装目录。
2. 启动游戏并开始新游戏或读档，然后选择「连接游戏」。角色页显示等级、经验、HP/MP、基础属性和战斗属性，可锁定 HP/MP，修改六项基础属性、SEN 和灵魂。「背包」页可调整持有道具、武器和防具的数量。
3. 添加目录中的道具时，先在游戏中保存并退出，再到「背包」页选择「启动游戏」。读档后在地图或主菜单中添加。添加通过游戏自身的背包逻辑处理，受数量上限约束。

也可显式传入安装目录，例如 `BlackSoulsIITrainer.exe "D:\SteamLibrary\steamapps\common\BLACK SOULS II"`。只读连接可以查询角色和背包，内存写入需要与游戏进程匹配的访问权限。

「启动游戏」会在临时目录中生成带道具编辑支持的游戏副本。游戏会从原安装目录读写存档。数值改动随游戏内存档持久化，建议先备份存档。

## 构建

需要 Windows 和 .NET 8 SDK。运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1`，脚本先执行单元回归，再生成自包含的 `dist\BlackSoulsIITrainer.exe`，并输出 SHA-256。构建和测试无需游戏数据。发布资产只需要该 EXE。

已缓存 win-x86 运行时包时，可传入 `-Offline` 使用本地包缓存。该模式跳过联网漏洞审计。
