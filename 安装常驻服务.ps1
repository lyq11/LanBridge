#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
$serviceName = 'LanBridgeResident'
$installDirectory = Join-Path $env:ProgramFiles 'LanBridge'
$destination = Join-Path $installDirectory 'LanBridge.exe'
$source = Join-Path $PSScriptRoot 'LanBridge.exe'
if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw '请先解压完整包；同目录需要 LanBridge.exe。' }
if ([System.IO.Path]::GetFullPath($source) -eq [System.IO.Path]::GetFullPath($destination)) { throw '请从解压目录运行安装脚本，不要从安装目录运行。' }
# Never copy a privileged executable through a user-controlled link/junction.
for ($ancestor = $installDirectory; $ancestor; $ancestor = Split-Path -Parent $ancestor) {
    if ((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw '安装路径不能经过联接点或符号链接。' }
}
if (Test-Path -LiteralPath $destination) {
    if ((Get-Item -LiteralPath $destination -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw '目标文件不能是链接。' }
}
$existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($existing) { Stop-Service -Name $serviceName; $existing.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20)) }
Get-Process -Name LanBridge -ErrorAction SilentlyContinue | ForEach-Object {
    try { $processPath = $_.Path } catch { $processPath = $null }
    if ($processPath -and ([IO.Path]::GetFullPath($processPath) -eq [IO.Path]::GetFullPath($destination))) { throw '请先从托盘退出已安装的邻屏，再更新服务。' }
}
New-Item -ItemType Directory -Path $installDirectory -Force | Out-Null
$acl = New-Object System.Security.AccessControl.DirectorySecurity
$acl.SetAccessRuleProtection($true, $false)
$inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
$propagate = [System.Security.AccessControl.PropagationFlags]::None
foreach ($entry in @(@('S-1-5-18', 'FullControl'), @('S-1-5-32-544', 'FullControl'), @('S-1-5-32-545', 'ReadAndExecute'))) {
    $sid = New-Object System.Security.Principal.SecurityIdentifier($entry[0])
    $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, $entry[1], $inherit, $propagate, 'Allow')
    $acl.AddAccessRule($rule)
}
$acl.SetOwner((New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')))
Set-Acl -LiteralPath $installDirectory -AclObject $acl
Copy-Item -LiteralPath $source -Destination $destination -Force
foreach ($supportFile in @('安装常驻服务.ps1', '卸载常驻服务.ps1', '使用说明.md')) {
    $supportSource = Join-Path $PSScriptRoot $supportFile
    if (Test-Path -LiteralPath $supportSource -PathType Leaf) {
        $supportDestination = Join-Path $installDirectory $supportFile
        if ((Test-Path -LiteralPath $supportDestination) -and ((Get-Item -LiteralPath $supportDestination -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw '安装目标不能是链接。' }
        Copy-Item -LiteralPath $supportSource -Destination $supportDestination -Force
        & icacls.exe $supportDestination /reset | Out-Null
        if ($LASTEXITCODE -ne 0) { throw '无法设置安装文件权限。' }
    }
}
# Reset explicit file permissions to the protected Program Files directory's rules.
& icacls.exe $destination /reset | Out-Null
if ($LASTEXITCODE -ne 0) { throw '无法设置服务程序权限。' }
$binaryPath = '"' + $destination + '" --service'
if (-not $existing) {
    New-Service -Name $serviceName -BinaryPathName $binaryPath -DisplayName '邻屏 LanBridge 常驻服务' -StartupType Automatic -Description '启动和守护当前已登录用户的邻屏桌面代理；不访问剪贴板、不注入输入。' | Out-Null
} else {
    & sc.exe config $serviceName binPath= $binaryPath start= auto obj= LocalSystem | Out-Null
    if ($LASTEXITCODE -ne 0) { throw '服务配置失败。' }
}
& sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/15000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw '服务恢复设置失败。' }
Start-Service -Name $serviceName
Write-Output "已安装并启动：$destination"
Write-Output '首次使用请从托盘打开邻屏，填写配对信息，勾选启动自动连接，保存配置。便携版请从托盘退出。'
Write-Output '服务已负责登录启动，无需再勾选界面中的登录自启。'
