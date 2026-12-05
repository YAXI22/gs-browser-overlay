# FufuBrowserOverlay · 原神游戏内悬浮浏览器

在《原神》画面上按一个快捷键，呼出一个**置顶的小浏览器**看视频：边打游戏边看番、看直播，
支持暂停、倍速、拖动、四边缩放。浏览器跑在独立进程，**不碰游戏内存、不挂钩子**。

- 把文件丢进原神目录即可，**不需要安装任何启动器**
- 不需要开机自启：游戏一开，插件就在；**游戏退出，悬浮窗自动关闭**
- 界面极简：细边框 + 一条扁平工具条，尽量不挡视野
- 版权/免责见文末

![界面](docs/screenshot.png)

---

## 一、没有 FufuLauncher 也能用（推荐，丢进游戏目录）

原理：原神启动时会从**游戏目录**加载 `VERSION.dll`（查文件版本用的系统库）。
我们放一个同名 DLL 进去，把它的导出函数原样转发给系统库，游戏照常运行，
我们只借用"被加载"这一瞬间启动悬浮窗。

1. 下载本项目（`Code → Download ZIP`）并解压
2. 找到原神安装目录：里面应该有 `YuanShen.exe` / `GenshinImpact.exe`
   （常见路径：`D:\Genshin Impact\Genshin Impact Game`、`E:\Genshin Impact\Genshin Impact Game`）
3. 在解压出来的目录里，右键 `install.ps1` → **使用 PowerShell 运行**
   （或在 PowerShell 里执行）
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```
   脚本会自动找游戏目录、编译、生成 `VERSION.dll`；也可以手动指定：
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "D:\Genshin Impact\Genshin Impact Game"
   ```
4. 启动原神，进游戏后按 **Ctrl+Alt+B**

安装后游戏目录里会多出：

```
Genshin Impact Game\
├─ YuanShen.exe
├─ VERSION.dll          ← 代理 DLL（新增）
└─ GenshinOverlay\      ← 悬浮窗本体（新增）
   ├─ Overlay\FufuBrowserOverlay.exe
   └─ README.txt
```

卸载：`powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall`

> 如果游戏目录里**原本就有** `VERSION.dll`，脚本会先备份成 `VERSION.dll.bak`，请留意。

---

## 二、有 FufuLauncher（当插件用）

FufuLauncher 的插件机制是"把 DLL 注入游戏进程"。本项目已适配：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -LauncherDir "E:\FufuLauncher"
```

脚本会自动编译悬浮窗、生成注入用的 `FufuBrowserOverlay.dll`、写入 `config.ini`：

```
FufuLauncher\
└─ Plugins\FufuBrowserOverlay\
   ├─ config.ini                 ← 插件清单（名称/描述/快捷键配置）
   ├─ FufuBrowserOverlay.dll     ← 注入用（2 KB）
   └─ Overlay\                   ← 悬浮窗本体
```

然后：重启 FufuLauncher → 插件管理里启用「游戏内悬浮浏览器」→ 用它启动原神。

插件模式下同样是**启动不弹窗、游戏退出即退出**，快捷键完全一样。

> 两种安装方式可以同时存在，不会冲突（悬浮窗是单实例，只会开一个）。

卸载：`powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall`
（脚本会自动识别这两种安装位置）

---
## 三、快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl+Alt+B` | 呼出 / 隐藏浏览器（主键） |
| `Ctrl+Alt+P` | 播放 / 暂停 |
| `Ctrl+Alt+=` / `Ctrl+Alt+-` | 倍速 +0.25× / −0.25×（0.25× ~ 4×） |
| `Ctrl+Alt+V` | 移动窗口模式：鼠标移到哪窗口跟到哪，左键落位 |
| `Esc` | 隐藏窗口 / 结束移动 |
| `Ctrl+L` | 选中地址栏 |

工具条按钮：拖动抓手、后退、刷新、地址栏、播放/暂停、减速、当前倍速（点它循环 0.5/0.75/1/1.25/1.5/2/2.5/3）、加速、隐藏、关闭。

## 四、窗口操作

- **移动**：按住左上角「⠿」拖；或 `Ctrl+Alt+V`
- **缩放**：鼠标移到任意一条边/角（边框 4 像素，指针会变双向箭头）拖动
- **快捷尺寸**：右键工具条 → 窗口尺寸 → 小 640×360 / 中 960×540 / 大 1280×720 / 铺满屏幕
- **去黑边**：右键 → 贴合 16:9（视频上下不再留黑边）
- 位置、大小、上次网址会自动记住

## 五、常见问题

**按快捷键没反应？**
快捷键被别的软件占用时会自动重试一次；仍失败请改 `config.ini` 里的 `HotkeyShow`（虚拟键码）。
日志在 `%LOCALAPPDATA%\FufuBrowserOverlay\overlay.log`。

**游戏里看不到窗口？**
游戏显示模式请用「无边框窗口」或「窗口」。独占全屏时任何叠加窗口都可能显示不出来（Windows 限制）。

**视频两边/上下有黑边？**
视频是 16:9，窗口比例不一致就会留黑边。右键 → 贴合 16:9。

**会被封号吗？**
本项目只加载一个 DLL 来启动**独立进程**，不读写游戏内存、不改游戏逻辑。
但注入类工具本身违反游戏用户协议，风险自担；不想承担风险请不要使用。

**要 WebView2 运行时吗？**
Win10/11 一般自带（Edge 的内核）。缺失时程序会提示，装一下
[WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 即可。

## 六、自己编译

需要 Windows 自带 .NET Framework 4.x（`csc.exe`），不需要装 Visual Studio。

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\get-webview2.ps1   # 准备 WebView2 依赖
powershell -ExecutionPolicy Bypass -File .\install.ps1              # 编译 + 安装
```

`install.ps1` 会自动编译 `src\` 下的源码、生成代理 DLL 并复制到游戏目录。

### 技术细节

- `src\`：C# WinForms + WebView2 的悬浮窗（.NET Framework 4.8）
- `tools\PeBuilder.cs`：**手写 PE 生成器**，输出 2~3 KB 的原生 x64 DLL
  （本机没有 C/C++ 编译器也能生成；含导出转发功能，用来做 `VERSION.dll` 代理）
- `tools\PeInfo.cs`、`tools\LoadTest.cs`、`tools\ProxyTest.cs`：PE 解析 / 注入测试 / 代理验证

## 七、作者

**YAXI**

## 八、许可与免责

代码以 MIT 协议开源，见 [LICENSE](LICENSE)。

本项目与米哈游、FufuLauncher 均无关联。仅供学习交流，使用风险自负。
