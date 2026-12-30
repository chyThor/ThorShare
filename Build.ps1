#requires -Version 7.2
# SPDX-License-Identifier: GPL-3.0-only
param([switch]$Test)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$finder=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $finder -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$vs){throw 'Install Visual Studio with C++ desktop development and Roslyn.'}
$compiler=Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
$vcVersion=(Get-Content "$vs\VC\Auxiliary\Build\Microsoft.VCToolsVersion.default.txt" -Raw).Trim()
$vc="$vs\VC\Tools\MSVC\$vcVersion"
$kits=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots').KitsRoot10
$ver=(Get-ChildItem "$kits\bin" -Directory -Filter '10.*' | Where-Object {Test-Path "$($_.FullName)\x64\rc.exe"} | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1).Name
$env:INCLUDE="$vc\include;$kits\Include\$ver\ucrt;$kits\Include\$ver\um;$kits\Include\$ver\shared"
$env:LIB="$vc\lib\x64;$kits\Lib\$ver\um\x64;$kits\Lib\$ver\ucrt\x64"
$env:PATH="$vc\bin\Hostx64\x64;$kits\bin\$ver\x64;$env:PATH"
if(!$env:CARGO_TARGET_DIR){$env:CARGO_TARGET_DIR="$PSScriptRoot\target"}
$env:CARGO_TARGET_DIR=[IO.Path]::GetFullPath($env:CARGO_TARGET_DIR,$PSScriptRoot)
$env:CARGO_PROFILE_RELEASE_LTO='false'
$env:CARGO_PROFILE_RELEASE_CODEGEN_UNITS='4'
$env:CARGO_PROFILE_RELEASE_OPT_LEVEL='1'
New-Item -ItemType Directory -Force -Path bin,staging,previews,records | Out-Null
Push-Location src/rust
try{
    cargo build --locked --release --bins --examples
    if($LASTEXITCODE){throw 'Rust build failed'}
    cargo test --locked --release -- --test-threads=1
    if($LASTEXITCODE){throw 'Rust tests failed'}
}finally{Pop-Location}
Copy-Item "$env:CARGO_TARGET_DIR\release\nekodrop-huaweishare.exe" staging/ThorReceiver.exe
& ./staging/ThorReceiver.exe --selftest
if($LASTEXITCODE){throw 'Loopback failed'}
$sha=(Get-FileHash staging/ThorReceiver.exe).Hash
('static class BuildHash{public const string Value="'+$sha+'";}')|Set-Content staging/BuildHash.cs
$flags=@('/resource:src/categories.txt,Thor.Categories','/nologo','/optimize+','/target:winexe','/platform:x64','/utf8output','/codepage:65001','/r:System.Management.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:Microsoft.CSharp.dll','/r:System.dll','/r:System.Core.dll')
$winmd=Join-Path $kits "UnionMetadata\$ver\Windows.winmd"
if(!(Test-Path -LiteralPath $winmd)){throw 'Windows SDK metadata missing. Install the Windows 10 or 11 SDK.'}
$flags+=@("/r:$winmd",'/r:System.Runtime.dll','/r:System.Runtime.WindowsRuntime.dll')
$src=@('staging/BuildHash.cs')+@(Get-ChildItem src/*.cs | ForEach-Object FullName)
& $compiler @flags /out:staging/ExportIcon.exe tests/Icons.cs src/ShareMark.cs
if($LASTEXITCODE){throw 'Icon build failed'}
$p=Start-Process "$pwd\staging\ExportIcon.exe" -WorkingDirectory $pwd.Path -WindowStyle Hidden -Wait -PassThru
if($p.ExitCode -or !(Test-Path previews/Thor.ico)){throw 'Icon export failed'}
& $compiler @flags /win32icon:previews/Thor.ico /out:staging/ThorPanel.exe @src
if($LASTEXITCODE){throw 'Panel build failed'}
Push-Location src
try{
    & "$kits\bin\$ver\x64\rc.exe" /nologo /c65001 /fo ../staging/Tray.res Tray.rc
    if($LASTEXITCODE){throw 'Resource build failed'}
}finally{Pop-Location}
& "$vc\bin\Hostx64\x64\cl.exe" /nologo /utf-8 /std:c++17 /EHsc /O2 /MT /W4 /guard:cf /Fostaging/Tray.obj /Festaging/ThorDesk.exe src/Tray.cpp staging/Tray.res /link /SUBSYSTEM:WINDOWS /DYNAMICBASE /NXCOMPAT /GUARD:CF user32.lib shell32.lib advapi32.lib
if($LASTEXITCODE){throw 'Tray build failed'}
if($Test){
    & $compiler @flags /main:CheckDesk /out:staging/CheckDesk.exe @src tests/PanelTest.cs
    if($LASTEXITCODE){throw 'Test build failed'}
    '' | Set-Content records/panel-send.txt
    Start-Process "$pwd\staging\CheckDesk.exe" -WindowStyle Hidden -Wait
    Get-Content records/panel-send.txt
    if((Get-Content records/panel-send.txt -Tail 1) -notmatch ' DONE'){throw 'Panel tests failed'}
}
Copy-Item staging/ThorDesk.exe,staging/ThorPanel.exe,staging/ThorReceiver.exe bin
$sha | Set-Content bin/worker.sha256 -Encoding ascii
