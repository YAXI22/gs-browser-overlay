# 准备 WebView2 托管 SDK（编译悬浮窗需要）
#
# 优先从本机已安装的程序里找现成的 Microsoft.Web.WebView2.WinForms.dll（完全离线），
# 找不到再尝试从 NuGet 下载。
param([string]$From = "")

$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Lib = Join-Path $Root 'lib'
New-Item -ItemType Directory -Force -Path $Lib | Out-Null

function Ok {
    (Test-Path (Join-Path $Lib 'Microsoft.Web.WebView2.WinForms.dll')) -and
    (Test-Path (Join-Path $Lib 'Microsoft.Web.WebView2.Core.dll')) -and
    (Test-Path (Join-Path $Lib 'WebView2Loader.dll'))
}

if (Ok) { Write-Host 'lib 已就绪。' -ForegroundColor Green; return }

function Copy-From([string]$dir) {
    $wf = Join-Path $dir 'Microsoft.Web.WebView2.WinForms.dll'
    $core = Join-Path $dir 'Microsoft.Web.WebView2.Core.dll'
    if (-not (Test-Path $wf) -or -not (Test-Path $core)) { return $false }

    # 定位 x64 loader：先看包的 runtimes 目录，再看同级
    $loader = $null
    $probe = Get-ChildItem $dir -Filter 'WebView2Loader.dll' -Recurse -ErrorAction SilentlyContinue |
             Where-Object { $_.FullName -match 'win-x64|x64' } | Select-Object -First 1
    if ($probe) { $loader = $probe.FullName }
    if (-not $loader) {
        $probe2 = Get-ChildItem $dir -Filter 'WebView2Loader.dll' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($probe2) { $loader = $probe2.FullName }
    }

    Copy-Item $wf $Lib -Force
    Copy-Item $core $Lib -Force
    if ($loader) { Copy-Item $loader $Lib -Force }
    Write-Host "已从 $dir 复制 WebView2 依赖" -ForegroundColor Green
    return $true
}

if ($From) {
    if (Copy-From $From) { return }
    throw "在 $From 里没找到 WebView2 依赖"
}

Write-Host '正在本机搜索 Microsoft.Web.WebView2.WinForms.dll …' -ForegroundColor Cyan
$roots = @('C:\Program Files', 'C:\Program Files (x86)', "$env:LOCALAPPDATA\Programs")
$found = $null
foreach ($r in $roots) {
    $hit = Get-ChildItem $r -Recurse -Depth 5 -Filter 'Microsoft.Web.WebView2.WinForms.dll' -File -ErrorAction SilentlyContinue |
           Sort-Object { $_.VersionInfo.FileVersion } -Descending | Select-Object -First 1
    if ($hit) { $found = $hit.DirectoryName; break }
}
if ($found -and (Copy-From $found)) { return }

Write-Host '本机没找到，尝试从 NuGet 下载…' -ForegroundColor Cyan
$ver = '1.0.3179.45'
$zip = Join-Path $env:TEMP "webview2-$ver.zip"
$pkg = Join-Path $env:TEMP "webview2-$ver"
Invoke-WebRequest -Uri "https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2/$ver" -OutFile $zip -UseBasicParsing
Remove-Item $pkg -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive $zip -DestinationPath $pkg -Force
Copy-Item (Join-Path $pkg 'lib\net45\Microsoft.Web.WebView2.WinForms.dll') $Lib -Force
Copy-Item (Join-Path $pkg 'lib\net45\Microsoft.Web.WebView2.Core.dll') $Lib -Force
Copy-Item (Join-Path $pkg 'runtimes\win-x64\native\WebView2Loader.dll') $Lib -Force

if (-not (Ok)) { throw '准备 WebView2 依赖失败' }
Write-Host '完成。' -ForegroundColor Green
