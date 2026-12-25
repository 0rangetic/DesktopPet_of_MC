param(
    [switch]$Sandbox
)

$ErrorActionPreference = "Stop"
$folderName = if ($Sandbox) { "DeskCraft_Debug" } else { "DeskCraft" }
$dataDir = Join-Path $env:LOCALAPPDATA $folderName
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

function Write-MockHomeSnapshot {
    $blocks = New-Object System.Collections.ArrayList
    # 9x7x9 樱花木地板 + 围栏 + 书架 + 灯笼小屋切片
    for ($x = 0; $x -lt 9; $x++) {
        for ($z = 0; $z -lt 9; $z++) {
            $isBorder = ($x -eq 0 -or $x -eq 8 -or $z -eq 0 -or $z -eq 8)
            $blockName = if ($isBorder) { "minecraft:spruce_planks" } else { "minecraft:cherry_planks" }
            $null = $blocks.Add(@{ x = $x; y = 1; z = $z; name = $blockName })
            if ($isBorder -and ($x -ne 4 -or $z -ne 8)) {
                if (($x -eq 0 -or $x -eq 8) -and ($z -eq 0 -or $z -eq 8)) {
                    $null = $blocks.Add(@{ x = $x; y = 2; z = $z; name = "minecraft:spruce_log"; props = @{ axis = "y" } })
                    $null = $blocks.Add(@{ x = $x; y = 3; z = $z; name = "minecraft:spruce_log"; props = @{ axis = "y" } })
                    $null = $blocks.Add(@{ x = $x; y = 4; z = $z; name = "minecraft:lantern"; props = @{ hanging = "false" } })
                } elseif ($z -eq 0) {
                    $null = $blocks.Add(@{ x = $x; y = 2; z = $z; name = "minecraft:bookshelf" })
                    $null = $blocks.Add(@{ x = $x; y = 3; z = $z; name = "minecraft:bookshelf" })
                } else {
                    $null = $blocks.Add(@{ x = $x; y = 2; z = $z; name = "minecraft:cherry_fence" })
                }
            }
        }
    }
    $null = $blocks.Add(@{ x = 2; y = 2; z = 2; name = "minecraft:crafting_table" })
    $null = $blocks.Add(@{ x = 6; y = 2; z = 2; name = "minecraft:lantern"; props = @{ hanging = "false" } })

    $snapshot = @{
        version = 1
        world = "MockArchive"
        dimension = "minecraft:overworld"
        maidUuid = "11111111-2222-3333-4444-555555555555"
        maidName = "酒狐"
        sizeX = 9
        sizeY = 7
        sizeZ = 9
        capturedAt = (Get-Date).ToUniversalTime().ToString("o")
        anchor = @{
            x = 4.5
            y = 2.0
            z = 4.5
            yawDeg = 0.0
            name = "酒狐"
        }
        blocks = $blocks
    }
    $snapPath = Join-Path $dataDir "home-snapshot.json"
    $json = $snapshot | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText($snapPath, $json, [System.Text.Encoding]::UTF8)
    return @{
        ok = $true
        message = "已拓印「酒狐」周围 9×7×9（$($blocks.Count) 块方块，耗时 3 ms）[Mock]"
        blockCount = $blocks.Count
        elapsedMs = 3
        maidName = "酒狐"
        size = "9×7×9"
        path = $snapPath
    }
}

$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add("http://127.0.0.1:28945/")
$listener.Start()
Write-Host "Mock MC Bridge listening on http://127.0.0.1:28945/ (DataDir: $dataDir)" -ForegroundColor Cyan

try {
    while ($listener.IsListening) {
        $ctx = $listener.GetContext()
        $req = $ctx.Request
        $resp = $ctx.Response
        $path = $req.Url.AbsolutePath.ToLowerInvariant()
        $method = $req.HttpMethod.ToUpperInvariant()

        $payload = @{}
        if ($path -eq "/status") {
            $payload = @{ online = $true; world = "MockArchive"; version = "1.2.0" }
        } elseif ($path -eq "/maids") {
            $payload = @{
                online = $true
                world = "MockArchive"
                maids = @(
                    @{
                        uuid = "11111111-2222-3333-4444-555555555555"
                        name = "酒狐"
                        modelId = "touhou_little_maid:wine_fox"
                        isYsm = $false
                        favorability = 180
                        favorabilityLevel = 1
                        hunger = 18
                        health = 20.0
                        maxHealth = 20.0
                        experience = 42
                        task = "idle"
                        sitting = $false
                        isHome = $true
                        dimension = "minecraft:overworld"
                    }
                )
            }
        } elseif ($path -eq "/home/snapshot" -and $method -eq "POST") {
            $payload = Write-MockHomeSnapshot
        } elseif ($path -eq "/home/snapshot" -and $method -eq "GET") {
            $snapPath = Join-Path $dataDir "home-snapshot.json"
            $payload = @{ exists = (Test-Path -LiteralPath $snapPath); path = $snapPath; maidName = "酒狐"; size = "9×7×9" }
        } elseif ($path -eq "/letters/send" -and $method -eq "POST") {
            $payload = @{ ok = $true; delivered = $true; count = 1 }
        } elseif ($path -eq "/letters") {
            $payload = @{ pendingToMcCount = 0; deliveredToMcCount = 1; fromMcToDesktopCount = 0 }
        } elseif ($path -eq "/diary") {
            $payload = @{ mcFootprints = @() }
        } elseif ($path -eq "/passport") {
            $payload = @{ exists = $false }
        } else {
            $payload = @{ ok = $true }
        }

        $jsonText = $payload | ConvertTo-Json -Depth 6
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($jsonText)
        $resp.ContentType = "application/json; charset=utf-8"
        $resp.StatusCode = 200
        $resp.ContentLength64 = $bytes.Length
        $resp.OutputStream.Write($bytes, 0, $bytes.Length)
        $resp.OutputStream.Close()
    }
} finally {
    $listener.Stop()
}
