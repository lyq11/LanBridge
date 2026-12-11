param([switch]$Test)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$iconPath = Join-Path $PSScriptRoot 'LanBridge.ico'
$iconOption = @()
if (Test-Path -LiteralPath $iconPath) { $iconOption = @("/win32icon:$iconPath") }
if (-not (Test-Path -LiteralPath $compiler)) { throw '需要 Windows x64 的 .NET Framework 编译工具。' }
if ($Test) {
    $testOutput = Join-Path ([System.IO.Path]::GetTempPath()) ('LanBridge.Tests.' + [Guid]::NewGuid().ToString('N') + '.exe')
    try {
        & $compiler /nologo /target:exe /platform:x64 /optimize+ "/out:$testOutput" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Security.dll /reference:System.ServiceProcess.dll $iconOption $source
        if ($LASTEXITCODE -ne 0) { throw '测试程序编译失败。' }
        & $testOutput --self-test
        if ($LASTEXITCODE -ne 0) { throw '测试失败。' }
    } finally {
        if (Test-Path -LiteralPath $testOutput) { Remove-Item -LiteralPath $testOutput }
    }
} else {
    $output = Join-Path $PSScriptRoot 'LanBridge.exe'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ "/out:$output" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Security.dll /reference:System.ServiceProcess.dll $iconOption $source
    if ($LASTEXITCODE -ne 0) { throw '编译失败。请先关闭正在运行的邻屏。' }
    Write-Output "已生成：$output"
}
