# Only reset this application's locally generated identifier. Never import account material.
$ErrorActionPreference='Stop'
if(Get-Process ThorDesk,ThorTests,ThorReceiver -ErrorAction SilentlyContinue){throw '请先从托盘退出 Thor。'}
$path=Join-Path $PSScriptRoot 'state\device.dpapi'
if(!(Test-Path -LiteralPath $path)){Write-Output '还没有创建本机身份。';return}
if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){throw '路径异常。'}
if((Read-Host '重置后，手机可能会把 Thor 识别为新设备。输入 RESET 确认') -ceq 'RESET'){
 Remove-Item -LiteralPath $path
 Write-Output '下次开启接收时会重新创建本机身份。'
}
