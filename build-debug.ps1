param(
    [switch]$Run,
    [switch]$Sandbox
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$buildOutDir = Join-Path $PSScriptRoot "bin\x64\Debug"
$builtExe = Join-Path $buildOutDir "DeskCraft.exe"

# 先关闭 bin\x64\Debug 下仍在运行的旧调试进程（否则 exe 被锁定，构建复制步骤会失败）
# 只按完整路径匹配，绝不误杀根目录正式版 DeskCraft.exe
$debugProcs = Get-CimInstance Win32_Process -Filter "Name='DeskCraft.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($buildOutDir, [System.StringComparison]::OrdinalIgnoreCase) }
foreach ($proc in $debugProcs) {
    Stop-Process -Id $proc.ProcessId -Force -ErrorAction SilentlyContinue
}
for ($i = 0; $i -lt 15; $i++) {
    $stillRunning = Get-CimInstance Win32_Process -Filter "Name='DeskCraft.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($buildOutDir, [System.StringComparison]::OrdinalIgnoreCase) }
    if (-not $stillRunning) { break }
    Start-Sleep -Milliseconds 150
}

dotnet build DesktopPet.csproj -c Debug -p:Platform=x64
if ($LASTEXITCODE -ne 0) {
    throw "DesktopPet Debug build failed with exit code $LASTEXITCODE"
}

if (Test-Path -LiteralPath $builtExe) {
    & icacls $builtExe /setintegritylevel Medium | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Failed to set Medium integrity on $builtExe"
    }
}

# 同步末影珍珠贴图与传送音效到 Debug 输出目录（避免离场动画缺少资源）
foreach ($sub in @("assets\item", "assets\sound")) {
    $srcSub = Join-Path $PSScriptRoot $sub
    if (Test-Path -LiteralPath $srcSub) {
        $dstSub = Join-Path $buildOutDir $sub
        New-Item -ItemType Directory -Path $dstSub -Force | Out-Null
        Copy-Item -Path (Join-Path $srcSub "*") -Destination $dstSub -Recurse -Force
    }
}
$blocksZipSrc = Join-Path $PSScriptRoot "assets\blocks.zip"
if (Test-Path -LiteralPath $blocksZipSrc) {
    $assetsDst = Join-Path $buildOutDir "assets"
    New-Item -ItemType Directory -Path $assetsDst -Force | Out-Null
    Copy-Item -LiteralPath $blocksZipSrc -Destination (Join-Path $assetsDst "blocks.zip") -Force
}

Write-Host "Debug build succeeded: $builtExe" -ForegroundColor Cyan

if ($Run) {
    $argList = @("--debug")
    if ($Sandbox) {
        $argList += "--debug-sandbox"
    }
    Start-Process -FilePath $builtExe -ArgumentList $argList -WorkingDirectory $buildOutDir
    Write-Host "Launched Debug instance ($($argList -join ' '))." -ForegroundColor Green
}
