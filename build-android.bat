@echo off
chcp 65001 >nul
rem 编译 Android 版并安装到 USB 连接的手机（需要 .NET 10 SDK + android workload；首次会自动下载 Android SDK）
cd /d "%~dp0android"
set "DOTNET=dotnet"
if exist "%USERPROFILE%\.dotnet\dotnet.exe" set "DOTNET=%USERPROFILE%\.dotnet\dotnet.exe"
set "SDK=%LOCALAPPDATA%\Android\Sdk"
set "JDK=%LOCALAPPDATA%\Android\jdk-21"
"%DOTNET%" build -c Release -p:AndroidSdkDirectory="%SDK%" -p:JavaSdkDirectory="%JDK%" || goto :fail
copy /y "%~dp0android\bin\Release\net10.0-android\com.diangeji.jukebox-Signed.apk" "%~dp0点歌机.apk" >nul || goto :fail
echo.
echo 已生成 点歌机.apk
"%SDK%\platform-tools\adb.exe" get-state >nul 2>&1 || (echo 没有检测到 USB 调试的手机，可以把 点歌机.apk 拷到手机上手动安装 & pause & exit /b 0)
"%SDK%\platform-tools\adb.exe" install -r "%~dp0点歌机.apk" || goto :fail
echo 已安装到手机
pause
exit /b 0
:fail
echo 失败，请检查上面的错误信息。
pause
exit /b 1
