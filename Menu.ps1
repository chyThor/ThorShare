param([ValidateSet('Install','Remove','Check')][string]$Action='Check')
$ErrorActionPreference='Stop'
$menu=[Environment]::GetFolderPath('Programs')
$lnk=Join-Path $menu 'Thor 华为分享.lnk'
$app=Join-Path $PSScriptRoot 'bin\ThorDesk.exe'
$icon=Join-Path $PSScriptRoot 'previews\Thor.ico'
$w=New-Object -ComObject WScript.Shell
if((Test-Path -LiteralPath $lnk) -and $w.CreateShortcut($lnk).TargetPath -ne $app){throw '同名入口已存在，不覆盖。'}
if($Action -eq 'Remove'){
 if(Test-Path -LiteralPath $lnk){Remove-Item -LiteralPath $lnk}
 return
}
if($Action -eq 'Install'){
 if(!(Test-Path -LiteralPath $app)){throw '找不到主程序'}
 $s=$w.CreateShortcut($lnk)
 $s.TargetPath=$app
 $s.Arguments=''
 $s.WorkingDirectory=Split-Path $app -Parent
 $s.Description='Thor 接收助手 · 华为分享'
 $s.IconLocation=$icon+',0'
 $s.Save()
}
if(Test-Path -LiteralPath $lnk){
 $item=$w.CreateShortcut($lnk)
 [pscustomobject]@{Path=$lnk;Target=$item.TargetPath;Directory=$item.WorkingDirectory;Args=$item.Arguments;Icon=$item.IconLocation}
}
