<#
.SYNOPSIS
Cross-worktree resource lock. Prevents parallel agents from touching the same
shared resource (release folder, backups, handoff.md, live install dir, etc.)
at the same time. Stores locks outside any worktree so every agent sees them.

USAGE
  powershell -NoProfile -ExecutionPolicy Bypass -File resource-lock.ps1 acquire -Name netease-release -Agent qoder -WaitSec 120
  powershell -NoProfile -ExecutionPolicy Bypass -File resource-lock.ps1 release -Name netease-release -Agent qoder
  powershell -NoProfile -ExecutionPolicy Bypass -File resource-lock.ps1 list
  powershell -NoProfile -ExecutionPolicy Bypass -File resource-lock.ps1 probe  -Name netease-release

NOTES
  - Source is pure ASCII on purpose (Windows PowerShell 5.1 ANSI decoding).
  - Exit code 0 = success / acquired / free, 1 = failure / still locked.
  - release only removes the lock if the requesting agent owns it.
#>
param(
    [Parameter(Mandatory=$true)][ValidateSet('acquire','release','list','probe')][string]$Action,
    [string]$Name,
    [string]$Agent,
    [int]$WaitSec = 120
)

$ErrorActionPreference = 'Stop'
$LockRoot = Join-Path $env:USERPROFILE '.agent-locks'

function Get-LockPath([string]$n) {
    $safe = $n -replace '[^A-Za-z0-9_.-]', '_'
    return (Join-Path $LockRoot "$safe.lock")
}

function Read-Lock([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    return (Get-Content -LiteralPath $path -Raw -ErrorAction SilentlyContinue)
}

function New-LockFile([string]$path, [string]$owner) {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $fs = [System.IO.File]::Open($path, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    try {
        $line = "agent=$owner`npid=$PID`nat=$((Get-Date).ToString('o'))`n"
        $bytes = $utf8.GetBytes($line)
        $fs.Write($bytes, 0, $bytes.Length)
    } finally { $fs.Close() }
}

if (-not (Test-Path -LiteralPath $LockRoot)) {
    New-Item -ItemType Directory -Path $LockRoot -Force | Out-Null
}

switch ($Action) {
    'acquire' {
        if (-not $Name -or -not $Agent) { Write-Error 'acquire needs -Name and -Agent'; exit 1 }
        $path = Get-LockPath $Name
        $deadline = (Get-Date).AddSeconds($WaitSec)
        while ((Get-Date) -lt $deadline) {
            try {
                New-LockFile $path $Agent
                Write-Host "ACQUIRED $Name by $Agent"
                exit 0
            } catch {
                Start-Sleep -Milliseconds 250
            }
        }
        $holder = Read-Lock $path
        Write-Host "BUSY $Name held by: $holder"
        exit 1
    }
    'release' {
        if (-not $Name -or -not $Agent) { Write-Error 'release needs -Name and -Agent'; exit 1 }
        $path = Get-LockPath $Name
        $owner = Read-Lock $path
        if ($null -eq $owner) { Write-Host "FREE $Name (nothing to release)"; exit 0 }
        if ($owner -notmatch "(?m)^agent=$([regex]::Escape($Agent))$") {
            Write-Host "DENIED $Name is held by another agent: $owner"
            exit 1
        }
        Remove-Item -LiteralPath $path -Force
        Write-Host "RELEASED $Name by $Agent"
        exit 0
    }
    'probe' {
        if (-not $Name) { Write-Error 'probe needs -Name'; exit 1 }
        $path = Get-LockPath $Name
        $owner = Read-Lock $path
        if ($null -eq $owner) { Write-Host "FREE $Name"; exit 0 }
        Write-Host "LOCKED $Name by: $owner"; exit 1
    }
    'list' {
        $locks = Get-ChildItem -LiteralPath $LockRoot -Filter '*.lock' -ErrorAction SilentlyContinue
        if (-not $locks) { Write-Host 'No active locks.'; exit 0 }
        foreach ($l in $locks) {
            Write-Host "=== $($l.BaseName) ==="
            Write-Host (Get-Content -LiteralPath $l.FullName -Raw)
        }
        exit 0
    }
}
