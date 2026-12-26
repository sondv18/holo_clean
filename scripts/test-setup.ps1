# SPDX-License-Identifier: GPL-3.0-or-later
# Cai va go thu Setup.exe. Chi chay tren may ao CI, khong chay tren may dang dung HOLO Clean.
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'Chi chay tren CI' }
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$setup = (Get-ChildItem "$root\release\*-Setup.exe" | Select-Object -First 1).FullName
$dir = Join-Path $env:RUNNER_TEMP 'thu-cai'
New-Item -ItemType Directory -Force $dir | Out-Null
Set-Content "$dir\cua-nguoi-dung.txt" 'giu lai'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CleanHoloAI'
function Assert-That($ok, $what) { if (-not $ok) { throw "SAI: $what" }; Write-Host "OK: $what" }

$p = Start-Process $setup "/S /D=$dir" -PassThru; Assert-That ($p.WaitForExit(60000) -and $p.ExitCode -eq 0) 'cai im lang'
Assert-That (Test-Path $key) 'co muc go cai dat trong Windows'
foreach ($f in Get-ChildItem "$root\release\CleanHoloAI" -File) { Assert-That (Test-Path "$dir\$($f.Name)") "co file $($f.Name)" }

$app = Start-Process "$dir\CleanHoloAI.exe" -PassThru
Start-Sleep 10; $app.Refresh()
Assert-That (-not $app.HasExited) 'ung dung mo duoc va khong tu thoat'
Stop-Process -Id $app.Id -Force; $app.WaitForExit(10000) | Out-Null; Start-Sleep 3

$p = Start-Process "$dir\Uninstall.exe" "/S _?=$dir" -PassThru; Assert-That ($p.WaitForExit(60000) -and $p.ExitCode -eq 0) 'go im lang'
Assert-That (-not (Test-Path $key)) 'da xoa muc go cai dat'
Assert-That (Test-Path "$dir\cua-nguoi-dung.txt") 'file cua nguoi dung trong thu muc cai con nguyen'
$left = @(Get-ChildItem $dir | Where-Object { $_.Name -ne 'cua-nguoi-dung.txt' -and $_.Name -ne 'Uninstall.exe' })
Assert-That ($left.Count -eq 0) "khong con file thua ($($left.Name -join ', '))"
