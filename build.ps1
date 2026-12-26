# SPDX-License-Identifier: GPL-3.0-or-later
# Build bang csc.exe co san trong Windows (.NET Framework 4.8), khong can Visual Studio.
#   .\build.ps1          build bin\CleanHoloAI.exe
#   .\build.ps1 -Test    build va chay kiem thu
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw 'Khong thay csc.exe cua .NET Framework 4.x (64-bit)' }
$out = Join-Path $here 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
$core = 'Native', 'Guard', 'Junk', 'Scanner', 'Index', 'Windows', 'Update', 'Media', 'Move' | ForEach-Object { Join-Path $here "src\$_.cs" }

if ($Test) {
  & $csc /nologo /codepage:65001 /utf8output /platform:x64 /warnaserror+ /reference:System.Web.Extensions.dll /reference:System.Drawing.dll "/out:$out\tests.exe" $core "$here\tests\Tests.cs"
  if ($LASTEXITCODE -ne 0) { throw "csc loi ($LASTEXITCODE)" }
  [Console]::OutputEncoding = [Text.Encoding]::UTF8
  & "$out\tests.exe" $out
  if ($LASTEXITCODE -ne 0) { throw 'Kiem thu khong dat' }
  return
}

$ver = (Get-Content (Join-Path $here 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json).version
$info = Join-Path $out 'AssemblyVersion.cs'
Set-Content -Encoding utf8 $info "[assembly: System.Reflection.AssemblyVersion(`"$ver.0`")]`n[assembly: System.Reflection.AssemblyFileVersion(`"$ver.0`")]`n[assembly: System.Reflection.AssemblyProduct(`"HOLO Clean`")]`n[assembly: System.Reflection.AssemblyTitle(`"HOLO Clean`")]"
$web = Join-Path $here 'web'
$res = Get-ChildItem $web -Recurse -File | ForEach-Object { '/resource:' + $_.FullName + ',web/' + $_.FullName.Substring($web.Length + 1).Replace('\', '/') }
$lib = Join-Path $here 'lib\webview2'
Copy-Item "$lib\*.dll" $out -Force
& $csc /nologo /codepage:65001 /utf8output /target:winexe /optimize+ /platform:x64 /warnaserror+ "/out:$out\CleanHoloAI.exe" "/win32icon:$here\assets\app.ico" "/win32manifest:$here\assets\app.manifest" `
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/reference:$lib\Microsoft.Web.WebView2.Core.dll" "/reference:$lib\Microsoft.Web.WebView2.WinForms.dll" `
  $res $core "$here\src\App.cs" "$here\src\Bridge.cs" $info
if ($LASTEXITCODE -ne 0) { throw "csc loi ($LASTEXITCODE)" }
Write-Host "OK: $out\CleanHoloAI.exe ($ver)"
