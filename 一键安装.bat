@echo off
cd /d "%~dp0"
color 0F
title GSBrowserOverlay 安装程序
echo.
echo  ============================================================
echo            GSBrowserOverlay  -  原神游戏内悬浮浏览器
echo  ============================================================
echo.
echo   如果你下的是【便携版】：什么都不用装。
echo   解压后直接双击 GSBrowserOverlay.exe 就能用。
echo.
echo  ------------------------------------------------------------
echo   本脚本是给【FufuLauncher 插件模式】用的：
echo.
echo     [1] 安装到 FufuLauncher
echo     [2] 卸载
echo     [0] 退出
echo  ------------------------------------------------------------
echo.
set /p CH= 输入数字后按回车：
if "%CH%"=="1" goto install
if "%CH%"=="2" goto uninstall
if "%CH%"=="0" exit /b 0
echo.
echo  输入无效，请重新运行并输入 1 / 2 / 0
pause
exit /b 1

:install
echo.
echo  正在安装到 FufuLauncher，请稍候（首次会下载约 6MB 依赖）...
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
if errorlevel 1 goto failed
goto done

:uninstall
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Uninstall
goto done

:failed
echo.
echo  ============================================================
echo   安装失败。常见原因：
echo     1) 没找到 FufuLauncher -^> 安装时会让你把它的文件夹拖进来
echo     2) 没有写入权限     -^> 关掉窗口，右键本文件选「以管理员身份运行」
echo     3) 没联网           -^> 首次安装需要下载约 6MB 组件
echo  ============================================================
echo.
pause
exit /b 1

:done
echo.
echo  ============================================================
echo   完成。重启 FufuLauncher，在插件管理里启用「游戏内悬浮浏览器」
echo ============================================================
echo.
pause