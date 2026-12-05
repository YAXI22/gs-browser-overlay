# FufuBrowserOverlay 安装脚本
#
# 支持两种安装方式：
#   1) 丢进原神目录（不需要任何启动器）
#        powershell -ExecutionPolicy Bypass -File .\install.ps1
#        powershell -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "D:\Genshin Impact\Genshin Impact Game"
#
#   2) 作为 FufuLauncher 插件（用启动器启动游戏时自动注入）
#        powershell -ExecutionPolicy Bypass -File .\install.ps1 -LauncherDir "E:\FufuLauncher"
#
# 卸载（自动识别已安装的位置）：
#        powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
param(
    [string]$GameDir = "",
    [string]$LauncherDir = "",
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$ProxyName = 'VERSION.dll'
$PluginName = 'GenshinOverlay'
$LauncherPluginName = 'FufuBrowserOverlay'

function Get-Csc {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
    if (-not (Test-Path $csc)) { throw '未找到 .NET Framework 的 csc.exe（Windows 自带，请确认系统完整）' }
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
        /out:"$OutDir\FufuBrowserOverlay.exe" `
        /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
        /reference:"$lib\Microsoft.Web.WebView2.WinForms.dll" `
        /reference:"$lib\Microsoft.Web.WebView2.Core.dll" `
        "$Root\src\Program.cs" "$Root\src\OverlayForm.cs" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw '编译悬浮窗失败' }

    Copy-Item "$lib\Microsoft.Web.WebView2.Core.dll" $OutDir -Force
    Copy-Item "$lib\Microsoft.Web.WebView2.WinForms.dll" $OutDir -Force
    Copy-Item "$lib\WebView2Loader.dll" $OutDir -Force
}

function Build-PeBuilder {
    $tmp = Join-Path $env:TEMP 'FufuOverlayPeBuilder.exe'
    & (Get-Csc) /nologo /target:exe /codepage:65001 /out:"$tmp" /reference:System.dll "$Root\tools\PeBuilder.cs" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw '编译 PeBuilder 失败' }
    return $tmp
}

function Build-InjectDll([string]$OutFile, [string]$OverlayExe) {
    $pe = Build-PeBuilder
    & $pe "`"$OverlayExe`"" $OutFile | Out-Host
    if (-not (Test-Path $OutFile)) { throw '生成注入 DLL 失败' }
}

function Build-ProxyDll([string]$OutFile, [string]$OverlayExe) {
    $pe = Build-PeBuilder
    $exports = 'GetFileVersionInfoA,GetFileVersionInfoSizeA,GetFileVersionInfoSizeW,GetFileVersionInfoW,VerQueryValueA'
    $sysdll = Join-Path $env:SystemRoot 'System32\version.dll'
    if (-not (Test-Path $sysdll)) { throw "找不到系统 version.dll：$sysdll" }
    & $pe "`"$OverlayExe`"" $OutFile --proxy $sysdll 'VERSION.dll' $exports | Out-Host
    if (-not (Test-Path $OutFile)) { throw '生成代理 DLL 失败' }
}

function Find-GameDir {
    $names = @('YuanShen.exe', 'GenshinImpact.exe')
    foreach ($r in @('C:\', 'D:\', 'E:\', 'F:\', 'G:\')) {
        foreach ($n in $names) {
            $hit = Get-ChildItem $r -Recurse -Depth 3 -Filter $n -File -ErrorAction SilentlyContinue |
                   Select-Object -First 1
            if ($hit) { return $hit.DirectoryName }
        }
    }
    return ''
}

function Find-LauncherDir {
    foreach ($r in @('C:\', 'D:\', 'E:\', 'F:\', 'G:\')) {
        $hit = Get-ChildItem $r -Recurse -Depth 3 -Filter 'FufuLauncher.exe' -File -ErrorAction SilentlyContinue |
               Select-Object -First 1
        if ($hit) { return $hit.DirectoryName }
    }
    return ''
}

# ==================== 卸载 ====================
if ($Uninstall) {
    $removed = $false
    if (-not $GameDir) { $GameDir = Find-GameDir }
    if ($GameDir -and (Test-Path (Join-Path $GameDir $PluginName))) {
        Get-Process FufuBrowserOverlay -ErrorAction SilentlyContinue | Stop-Process -Force
        $proxy = Join-Path $GameDir $ProxyName
        if (Test-Path $proxy) { Remove-Item $proxy -Force; Write-Host "已删除 $proxy" }
        Remove-Item (Join-Path $GameDir $PluginName) -Recurse -Force
        Write-Host "已删除游戏目录模式（$GameDir）" -ForegroundColor Green
        $removed = $true
    }
    if (-not $LauncherDir) { $LauncherDir = Find-LauncherDir }
    if ($LauncherDir -and (Test-Path (Join-Path $LauncherDir "Plugins\$LauncherPluginName"))) {
        Remove-Item (Join-Path $LauncherDir "Plugins\$LauncherPluginName") -Recurse -Force
        Write-Host "已删除启动器插件（$LauncherDir\Plugins\$LauncherPluginName）" -ForegroundColor Green
        $removed = $true
    }
    if (-not $removed) { Write-Host '没有找到已安装的副本。' -ForegroundColor Yellow }
    return
}

# ==================== 模式判断 ====================
$mode = ''
if ($LauncherDir) { $mode = 'launcher' }
elseif ($GameDir) { $mode = 'game' }
else {
    Write-Host '正在自动识别安装方式…'
    $g = Find-GameDir
    $l = Find-LauncherDir
    if ($g) { $mode = 'game'; $GameDir = $g }
    elseif ($l) { $mode = 'launcher'; $LauncherDir = $l }
    else { throw '没找到原神目录，也没找到 FufuLauncher。请用 -GameDir 或 -LauncherDir 手动指定' }
}

Ensure-WebView2

# ==================== 模式一：丢进游戏目录 ====================
if ($mode -eq 'game') {
    if (-not (Test-Path (Join-Path $GameDir 'YuanShen.exe')) -and
        -not (Test-Path (Join-Path $GameDir 'GenshinImpact.exe'))) {
        throw "$GameDir 里没有 YuanShen.exe / GenshinImpact.exe，目录可能选错了"
    }
    Write-Host "安装方式：游戏目录（$GameDir）" -ForegroundColor Cyan

    $overlayDir = Join-Path $GameDir "$PluginName\Overlay"
    $overlayExe = Join-Path $overlayDir 'FufuBrowserOverlay.exe'

    Write-Host '1/3 编译悬浮窗…' -ForegroundColor Cyan
    Get-Process FufuBrowserOverlay -ErrorAction SilentlyContinue | Stop-Process -Force
    Compile-Overlay $overlayDir
    Copy-Item (Join-Path $Root 'plugin\README.txt') (Join-Path $GameDir $PluginName) -Force

    Write-Host '2/3 生成代理 DLL（VERSION.dll）…' -ForegroundColor Cyan
    $proxyPath = Join-Path $GameDir $ProxyName
    if (Test-Path $proxyPath) {
        Write-Host "  注意：$ProxyName 已存在，备份为 $ProxyName.bak" -ForegroundColor Yellow
        Copy-Item $proxyPath "$proxyPath.bak" -Force
    }
    Build-ProxyDll $proxyPath $overlayExe

    Write-Host '3/3 完成' -ForegroundColor Green
    Write-Host @"

装好了。以后直接启动原神即可：
  · 进游戏按 Ctrl+Alt+B 呼出浏览器（默认隐藏，不打扰游戏）
  · Ctrl+Alt+P 播放/暂停，Ctrl+Alt+= / - 调倍速，Ctrl+Alt+V 移动窗口
  · 关掉原神，悬浮窗自动退出
卸载：powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
"@ -ForegroundColor Gray
    return
}

# ==================== 模式二：FufuLauncher 插件 ====================
if ($mode -eq 'launcher') {
    if (-not (Test-Path (Join-Path $LauncherDir 'FufuLauncher.exe'))) {
        throw "$LauncherDir 里没有 FufuLauncher.exe，目录可能选错了"
    }
    $pluginDir = Join-Path $LauncherDir "Plugins\$LauncherPluginName"
    $overlayDir = Join-Path $pluginDir 'Overlay'
    $overlayExe = Join-Path $overlayDir 'FufuBrowserOverlay.exe'

    Write-Host "安装方式：FufuLauncher 插件（$pluginDir）" -ForegroundColor Cyan

    Write-Host '1/3 编译悬浮窗…' -ForegroundColor Cyan
    Get-Process FufuBrowserOverlay -ErrorAction SilentlyContinue | Stop-Process -Force
    Compile-Overlay $overlayDir

    Write-Host '2/3 生成注入 DLL（FufuBrowserOverlay.dll）…' -ForegroundColor Cyan
    Build-InjectDll (Join-Path $pluginDir 'FufuBrowserOverlay.dll') $overlayExe

    Write-Host '3/3 写入插件清单…' -ForegroundColor Cyan
    Copy-Item (Join-Path $Root 'plugin\config.ini') $pluginDir -Force
    Copy-Item (Join-Path $Root 'plugin\README.txt') $pluginDir -Force

    Write-Host '完成' -ForegroundColor Green
    Write-Host @"

装好了。接下来：
  1. 重启 FufuLauncher
  2. 插件管理里启用「游戏内悬浮浏览器」
  3. 用启动器启动原神，进游戏按 Ctrl+Alt+B
卸载：powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
"@ -ForegroundColor Gray
    return
}
