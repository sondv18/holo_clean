# SPDX-License-Identifier: GPL-3.0-or-later
# Dong goi: release\CleanHoloAI-<ver>-portable.zip, va Setup.exe neu co NSIS (bien MAKENSIS hoac cho cai mac dinh)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
& "$root\build.ps1" -Test
& "$root\build.ps1"
$ver = (Get-Content "$root\package.json" -Raw -Encoding UTF8 | ConvertFrom-Json).version
$dir = "$root\release\CleanHoloAI"
if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item "$root\bin\CleanHoloAI.exe", "$root\bin\Microsoft.Web.WebView2.Core.dll", "$root\bin\Microsoft.Web.WebView2.WinForms.dll", "$root\bin\WebView2Loader.dll", "$root\MIEN-TRU-TRACH-NHIEM.md", "$root\DIEU-KHOAN-BO-SUNG.md", "$root\SECURITY.md", "$root\LICENSE" $dir
Copy-Item "$root\lib\webview2\LICENSE.txt" "$dir\WebView2-LICENSE.txt"
$text = ('MIEN-TRU-TRACH-NHIEM.md', 'DIEU-KHOAN-BO-SUNG.md', 'LICENSE' | ForEach-Object { [IO.File]::ReadAllText("$root\$_") }) -join "`r`n`r`n==========`r`n`r`n"
[IO.File]::WriteAllText("$dir\LICENSE.txt", $text, (New-Object Text.UTF8Encoding $true))
$zip = "$root\release\CleanHoloAI-$ver-portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive $dir $zip
Write-Host "OK: $zip"
$nsis = @($env:MAKENSIS, "${env:ProgramFiles(x86)}\NSIS\makensis.exe") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if ($nsis) {
  & $nsis /V2 "/DVERSION=$ver" "/DSRCDIR=$dir" "/DOUTFILE=$root\release\CleanHoloAI-$ver-Setup.exe" "$root\installer\CleanHoloAI.nsi"
  if ($LASTEXITCODE -ne 0) { throw 'makensis loi' }
  Write-Host "OK: $root\release\CleanHoloAI-$ver-Setup.exe"
} else { Write-Host 'Chua co NSIS nen chua tao Setup.exe' }
