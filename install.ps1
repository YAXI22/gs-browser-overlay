# GSBrowserOverlay 安装脚本（FufuLauncher 插件模式）
#
#   powershell -ExecutionPolicy Bypass -File .\install.ps1 -LauncherDir "E:\FufuLauncher"
#   powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
#
# 说明：便携版不需要本脚本，解压后直接双击 GSBrowserOverlay.exe 即可。
param(
    [string]$LauncherDir = "",
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$PluginName = 'GSBrowserOverlay'

function Get-Csc {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
    if (-not (Test-Path $csc)) { throw '未找到 .NET Framework 的 csc.exe' }
    return $csc
}

function Ensure-WebView2 {
    $lib = Join-Path $Root 'lib'
    if (-not (Test-Path (Join-Path $lib 'Microsoft.Web.WebView2.WinForms.dll'))) {
        Write-Host '  准备 WebView2 依赖…' -ForegroundColor Cyan
        & (Join-Path $Root 'tools\get-webview2.ps1')
    }
}

function Compile-Overlay([string]$OutDir) {
    $csc = Get-Csc
    $lib = Join-Path $Root 'lib'
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    & $csc /nologo /target:winexe /platform:anycpu /optimize+ /debug- /codepage:65001 /utf8output `
        /out:"$OutDir\GSBrowserOverlay.exe" `
        /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
        /reference:"$lib\Microsoft.Web.WebView2.WinForms.dll" `
        /reference:"$lib\Microsoft.Web.WebView2.Core.dll" `
        "$Root\src\Program.cs" "$Root\src\OverlayForm.cs" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw '编译悬浮窗失败' }
    Copy-Item "$lib\Microsoft.Web.WebView2.Core.dll" $OutDir -Force
    Copy-Item "$lib\Microsoft.Web.WebView2.WinForms.dll" $OutDir -Force
    Copy-Item "$lib\WebView2Loader.dll" $OutDir -Force
}

function Build-InjectDll([string]$OutFile, [string]$OverlayExe) {
    $pe = Join-Path $env:TEMP 'GSOverlayPeBuilder.exe'
    & (Get-Csc) /nologo /target:exe /codepage:65001 /out:"$pe" /reference:System.dll "$Root\tools\PeBuilder.cs" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw '编译 PeBuilder 失败' }
    & $pe "`"$OverlayExe`"" $OutFile | Out-Host
    if (-not (Test-Path $OutFile)) { throw '生成注入 DLL 失败' }
}

function Find-LauncherDir {
    foreach ($r in @('C:\', 'D:\', 'E:\', 'F:\', 'G:\')) {
        $hit = Get-ChildItem $r -Recurse -Depth 3 -Filter 'FufuLauncher.exe' -File -ErrorAction SilentlyContinue |
               Select-Object -First 1
        if ($hit) { return $hit.DirectoryName }
    }
    return ''
}

if ($Uninstall) {
    if (-not $LauncherDir) { $LauncherDir = Find-LauncherDir }
    $target = if ($LauncherDir) { Join-Path $LauncherDir "Plugins\$PluginName" } else { '' }
    if ($target -and (Test-Path $target)) {
        Remove-Item $target -Recurse -Force
        Write-Host "已删除 $target" -ForegroundColor Green
    } else {
        Write-Host '没有找到已安装的插件。' -ForegroundColor Yellow
    }
    return
}

if (-not $LauncherDir) {
    $LauncherDir = Find-LauncherDir
    if (-not $LauncherDir) {
        Write-Host ''
        Write-Host '没有自动找到 FufuLauncher。' -ForegroundColor Yellow
        $ans = Read-Host '请把 FufuLauncher 文件夹拖到本窗口后回车'
        $LauncherDir = $ans.Trim().Trim('"').Trim("'")
        if (-not $LauncherDir) { throw '没有提供路径，已取消' }
    }
}

if (-not (Test-Path (Join-Path $LauncherDir 'FufuLauncher.exe'))) {
    throw "$LauncherDir 里没有 FufuLauncher.exe，目录可能选错了"
}

$pluginDir = Join-Path $LauncherDir "Plugins\$PluginName"
$overlayDir = Join-Path $pluginDir 'Overlay'
Write-Host "安装到：$pluginDir" -ForegroundColor Cyan

Write-Host '1/3 编译悬浮窗…' -ForegroundColor Cyan
Get-Process GSBrowserOverlay -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path $overlayDir) { Remove-Item $overlayDir -Recurse -Force }
Ensure-WebView2
Compile-Overlay $overlayDir

Write-Host '2/3 生成注入 DLL…' -ForegroundColor Cyan
Build-InjectDll (Join-Path $pluginDir 'GSBrowserOverlay.dll') (Join-Path $overlayDir 'GSBrowserOverlay.exe')

Write-Host '3/3 写入插件清单…' -ForegroundColor Cyan
Copy-Item (Join-Path $Root 'plugin\config.ini') $pluginDir -Force
Copy-Item (Join-Path $Root 'plugin\README.txt') $pluginDir -Force

Write-Host '完成' -ForegroundColor Green
Write-Host @"

安装好了。接下来：
  1. 重启 FufuLauncher
  2. 插件管理里启用「游戏内悬浮浏览器」
  3. 用启动器启动原神，进游戏按 Ctrl+Alt+B

卸载：powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
"@ -ForegroundColor Gray