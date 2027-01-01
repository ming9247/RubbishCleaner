# 磁盘空间清理沙盒端到端验证脚本
# 用法：powershell -ExecutionPolicy Bypass -File scripts/e2e-disk-cleanup.ps1
#
# 安全性：
#   * 每次运行都在 %TEMP% 下自建独立沙盒目录（rc-e2e-<GUID>），传给探针并在 finally 强制清理；
#   * 探针自身会二次校验路径必须以 %TEMP%\rc-e2e- 开头，拒绝任何真实系统路径；
#   * 回收站移动使用假委托记录路径（不碰真实回收站），计划任务禁用/恢复全部走 Fake IProcessRunner
#     （绝不调用真实 schtasks 的 /DISABLE、/ENABLE 或 /Delete），只有临时目录文件删除是真实执行器逻辑；
#   * 无需管理员权限即可运行。

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tools\RubbishCleaner.DiskCleanupE2E\RubbishCleaner.DiskCleanupE2E.csproj'
$exe = Join-Path $root 'tools\RubbishCleaner.DiskCleanupE2E\bin\Debug\net8.0-windows\RubbishCleaner.DiskCleanupE2E.exe'
$sandbox = Join-Path $env:TEMP ('rc-e2e-' + [guid]::NewGuid().ToString('N'))

Push-Location $root
try {
    Write-Host '==> 构建磁盘清理沙盒 E2E 探针' -ForegroundColor Cyan
    dotnet build $project -c Debug -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw "构建失败（exit $LASTEXITCODE）" }

    New-Item -ItemType Directory -Path $sandbox -Force | Out-Null
    Write-Host "==> 在独立沙盒运行：$sandbox" -ForegroundColor Cyan
    & $exe --sandbox $sandbox
    $code = $LASTEXITCODE

    if ($code -ne 0) {
        Write-Host "==> 沙盒 E2E 失败（exit $code）" -ForegroundColor Red
        exit $code
    }

    Write-Host '==> 磁盘清理沙盒 E2E 全部通过' -ForegroundColor Green
}
finally {
    if (Test-Path $sandbox) {
        try {
            Remove-Item $sandbox -Recurse -Force -ErrorAction SilentlyContinue
        } catch {
            Write-Host "沙盒清理提示：$($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
    Pop-Location
}
