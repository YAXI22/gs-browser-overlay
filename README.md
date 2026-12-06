# GSBrowserOverlay · 原神游戏内悬浮浏览器

在《原神》画面上按一个快捷键，呼出一个**置顶的小浏览器**看视频：边打游戏边看番、看直播，
支持暂停、倍速、拖动、四边缩放。

- **不注入游戏、不改游戏文件、不需要管理员权限**（便携版）
- 游戏退出时悬浮窗自动关闭，启动时不弹窗打扰你
- 界面极简：细边框 + 一条扁平工具条，尽量不挡视野

![界面](docs/screenshot.png)

---

## 快速开始（便携版，推荐）

1. 到 [Releases](../../releases/latest) 下载 **`GSBrowserOverlay-portable.zip`**
2. 解压到任意位置（不要放在压缩包里直接运行），双击 **`GSBrowserOverlay.exe`**
3. 启动原神，进游戏后按 **`Ctrl+Alt+B`**

就这样。悬浮窗是**独立进程**，不往游戏里塞任何东西，反作弊看不到它。

- 关闭游戏后悬浮窗会自动退出
- 想开机就准备好？把 `GSBrowserOverlay.exe` 的快捷方式丢进
  `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup` 即可（程序本身不写注册表）
- 位置、大小、上次网址自动记住；右键工具条有「窗口尺寸」和「贴合 16:9」

> 系统要求：Windows 10/11 + WebView2 运行时（Win11 自带，Win10 一般也有）。
> 缺的话程序会提示，装一下 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 即可。

---

## 方式二：FufuLauncher 插件（用启动器启动游戏时自动出现）

适合已经在用 FufuLauncher、希望"开游戏就自动带上"的人。

1. 下载源码包（`Code → Download ZIP` 或 Release 里的 source 包）并解压
2. **双击 `一键安装.bat`** → 输 `1` → 回车（脚本会自动找 FufuLauncher；找不到会让你拖文件夹进来）
3. 重启 FufuLauncher，在插件管理里启用「游戏内悬浮浏览器」
4. 用启动器启动原神，进游戏按 `Ctrl+Alt+B`

也可以命令行安装：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -LauncherDir "E:\FufuLauncher"
```

卸载：双击 `一键安装.bat` → `2`，或 `install.ps1 -Uninstall`。

---

## 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl+Alt+B` | 呼出 / 隐藏浏览器（主键） |
| `Ctrl+Alt+P` | 播放 / 暂停 |
| `Ctrl+Alt+=` / `Ctrl+Alt+-` | 倍速 +0.25× / −0.25×（0.25× ~ 4×） |
| `Ctrl+Alt+V` | 移动窗口模式：鼠标移到哪窗口跟到哪，左键落位 |
| `Esc` | 隐藏窗口 / 结束移动 |
| `Ctrl+L` | 选中地址栏 |

工具条按钮：拖动抓手、后退、刷新、地址栏、播放/暂停、减速、当前倍速（点它循环 0.5/0.75/1/1.25/1.5/2/2.5/3）、加速、隐藏、关闭。

## 窗口操作

- **移动**：按住左上角「⠿」拖；或 `Ctrl+Alt+V`
- **缩放**：鼠标移到任意一条边/角（边框 4 像素，指针会变双向箭头）拖动
- **快捷尺寸**：右键工具条 → 窗口尺寸 → 小 640×360 / 中 960×540 / 大 1280×720 / 铺满屏幕
- **去黑边**：右键 → 贴合 16:9（视频上下不再留黑边）
- **右键菜单还有**：
  - 「退出时清理缓存（保留登录）」默认开启 —— 关闭时清网页缓存，但登录状态保留
  - 「清除登录状态（退出所有网站账号）」—— 想换账号时用
  - 「兼容渲染（软件合成，重启生效）」默认开启 —— 见下面「玩游戏时视频卡顿」那条

## 常见问题

**玩游戏时视频卡顿，点一下悬浮窗就顺了？**

这是 Windows 的调度行为：游戏在前台时，后台窗口的合成会被降频、内存工作集会被修剪，
所以视频掉帧；点一下悬浮窗它变成前台，立刻恢复。

1.4.6 已默认处理：**软件合成**（`--disable-gpu-compositing`）+ 渲染进程优先级提升 +
内存优先级保护。右键菜单里的「兼容渲染（软件合成）」可以关掉它（个别机器上软件合成更慢）。

如果还卡，先看日志 `%LOCALAPPDATA%\GSBrowserOverlay\overlay.log` 里的三行：
`渲染帧率=…`、`视频丢帧 … 近10秒新增=…`、`内存 工作集=…`。
如果卡的时候工作集骤降，说明是**内存不足**（原神本身就要 4~5 GB），关掉些后台程序，或者加内存。

**为什么不支持"把 DLL 丢进游戏目录、开游戏自动带上"？**

试过，不可行：Genshin 的反作弊会扫描已加载模块，发现第三方 `version.dll` 后直接把游戏
打崩（`0xc0000005` / `ntdll.dll`）。已经把它移除了，别用那类方案，也别拿账号冒险。
需要"自动出现"就用上面的 FufuLauncher 插件方式。

**登录状态会丢吗？**

不会。登录 cookie 存在 `%LOCALAPPDATA%\GSBrowserOverlay\WebView2`，退出时会先释放浏览器内核、
把 cookie 写回磁盘再关闭。同时「退出时清理缓存」只清网页缓存（DiskCache / CacheStorage），
**不碰 cookie**，所以下次打开还是登录状态。

想确认的话看日志 `%LOCALAPPDATA%\GSBrowserOverlay\overlay.log`，启动时会打印 `bilibili cookie 数=N`。

**按快捷键没反应？**

快捷键被别的软件占用时会自动重试一次；仍失败请改 `plugin\config.ini` 里的 `HotkeyShow`（虚拟键码）。
日志在 `%LOCALAPPDATA%\GSBrowserOverlay\overlay.log`。

**游戏里看不到窗口？**

游戏显示模式请用「无边框窗口」或「窗口」。独占全屏时任何叠加窗口都可能显示不出来（Windows 限制）。

**视频两边/上下有黑边？**

视频是 16:9，窗口比例不一致就会留黑边。右键 → 贴合 16:9。

**双击 exe 没反应 / 被杀软删了？**

.exe 没有数字签名，个别杀软会误报；加信任即可。也可以改用源码包自己编译。

**会被封号吗？**

便携版全程不碰游戏进程、不改游戏文件，只是另外开了个浏览器窗口，风险极低。
FufuLauncher 插件模式属于注入类工具，风险与启动器本身一致，自行权衡。

## 自己编译

需要 Windows 自带 .NET Framework 4.x（`csc.exe`），不用装 Visual Studio。

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\get-webview2.ps1   # 准备 WebView2 依赖
powershell -ExecutionPolicy Bypass -File .\install.ps1 -LauncherDir "E:\FufuLauncher"
```

### 技术细节

- `src/`：C# WinForms + WebView2 的悬浮窗（.NET Framework 4.8）
- `tools/PeBuilder.cs`：**手写 PE 生成器**，输出 2 KB 原生 x64 DLL（用于启动器插件注入；
  本机没有 C/C++ 编译器也能生成）
- `tools/PeInfo.cs`、`LoadTest.cs`、`ProxyTest.cs`、`ImportsDump.cs`：PE 解析 / 注入 / 代理验证工具

## 作者

**YAXI**

## 许可与免责

代码以 MIT 协议开源，见 [LICENSE](LICENSE)。

本项目与米哈游、FufuLauncher 均无关联。仅供学习交流，使用风险自负。
