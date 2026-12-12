$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
dotnet build DesktopPet.csproj -c Release -p:Platform=x64
if ($LASTEXITCODE -ne 0) {
    throw "DesktopPet build failed with exit code $LASTEXITCODE"
}

$buildOutDir = Join-Path $PSScriptRoot "bin\x64\Release"
$builtExe = Join-Path $buildOutDir "DeskCraft.exe"
$rootExe = Join-Path $PSScriptRoot "DeskCraft.exe"

Stop-Process -Name "DeskCraft", "DesktopPet" -Force -ErrorAction SilentlyContinue
for ($i = 0; $i -lt 20 -and (Get-Process -Name "DeskCraft" -ErrorAction SilentlyContinue); $i++) {
    Start-Sleep -Milliseconds 200
}

Copy-Item -LiteralPath $builtExe -Destination $rootExe -Force
@("DeskCraft.exe.config", "ModernWpf.dll", "ModernWpf.Controls.dll", "System.ValueTuple.dll", "NAudio.Core.dll", "NAudio.Wasapi.dll") | ForEach-Object {
    $src = Join-Path $buildOutDir $_
    if (Test-Path -LiteralPath $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $PSScriptRoot $_) -Force
    }
}

foreach ($target in @($rootExe, $builtExe)) {
    if (Test-Path -LiteralPath $target) {
        & icacls $target /setintegritylevel Medium | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "Failed to set Medium integrity on $target"
        }
    }
}

Write-Host "Build succeeded: $rootExe" -ForegroundColor Green
