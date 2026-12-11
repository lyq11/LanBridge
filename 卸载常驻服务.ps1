#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
$serviceName = 'LanBridgeResident'
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne 'Stopped') { Stop-Service -Name $serviceName; $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20)) }
    & sc.exe delete $serviceName
    if ($LASTEXITCODE -ne 0) { throw '服务删除失败。' }
}
Write-Output '常驻服务已移除。当前托盘程序、用户配置和接收文件保留。需要停止桌面程序时，请从托盘菜单退出。'
