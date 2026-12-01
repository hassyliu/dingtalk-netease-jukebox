# Push the desktop app's settings and NetEase login to the Android app over USB debugging,
# so nothing has to be typed or scanned on the phone.
#
#   powershell -ExecutionPolicy Bypass -File tools\push-to-phone.ps1
#
# Client Secret / NetEase cookies are decrypted with this Windows account's DPAPI key, written to a
# temp file only for the duration of `adb push`, and the phone app deletes its copy right after import.
# (ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security

$pkg = 'com.diangeji.jukebox'
$adb = Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe'
if (-not (Test-Path $adb)) { $adb = 'adb' }

$appName = -join [char[]](0x70B9, 0x6B4C, 0x673A)   # the app's data folder name
$dir = Join-Path $env:APPDATA $appName
$utf8 = New-Object Text.UTF8Encoding $false
$entropy = [Text.Encoding]::UTF8.GetBytes('DianGeJi/v1')

function Unprotect([string]$b64) {
    if ([string]::IsNullOrWhiteSpace($b64)) { return '' }
    $bytes = [Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($b64.Trim()), $entropy, 'CurrentUser')
    return [Text.Encoding]::UTF8.GetString($bytes)
}

$settingsPath = Join-Path $dir 'settings.json'
if (-not (Test-Path $settingsPath)) { throw "Desktop settings not found: $settingsPath" }
$settings = [IO.File]::ReadAllText($settingsPath, $utf8) | ConvertFrom-Json
$secret = Unprotect $settings.clientSecretProtected
$settings.PSObject.Properties.Remove('clientSecretProtected')
$settings.PSObject.Properties.Remove('device')          # output devices differ between PC and phone
$settings.PSObject.Properties.Remove('closeToTray')
$settings | Add-Member -NotePropertyName clientSecret -NotePropertyValue $secret -Force

$cookies = $null
$session = Join-Path $dir 'netease.dat'
if (Test-Path $session) {
    $cookies = (Unprotect ([IO.File]::ReadAllText($session, $utf8))) | ConvertFrom-Json | Select-Object -ExpandProperty Cookies
}

$json = @{ settings = $settings; neteaseCookies = $cookies } | ConvertTo-Json -Depth 6

$state = (& $adb get-state 2>&1) -join ' '
if ($state -notmatch '^device') { throw "No phone found over USB debugging (adb get-state: $state)" }

# Start the app once so its external files folder exists.
& $adb shell am start -n "$pkg/$pkg.MainActivity" | Out-Null
Start-Sleep -Seconds 3

$tmp = Join-Path $env:TEMP ('dgj-' + [guid]::NewGuid().ToString('N') + '.json')
try {
    [IO.File]::WriteAllText($tmp, $json, $utf8)
    & $adb push $tmp "/sdcard/Android/data/$pkg/files/import.json" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'adb push failed' }
} finally {
    Remove-Item $tmp -Force -ErrorAction SilentlyContinue
}

$what = @('settings')
if ($cookies) { $what += 'NetEase login' }
Write-Host ("Pushed {0}. The phone imports it within a few seconds (see the app's activity log)." -f ($what -join ' + '))
