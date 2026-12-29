param([string] $Game, [string] $Bin)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$installer = Join-Path $Bin 'Installer.exe'
$originals = 'Magicka.exe','PolygonHead.dll','XNAnimation.dll','GameSparks.Api.dll','GameSparks.dll'
$local = Split-Path -Parent $Bin
$source = $Game
if (Test-Path -LiteralPath "$local\active.txt") {
    $id = [guid]::ParseExact([IO.File]::ReadAllText("$local\active.txt"), 'N').ToString('N')
    $source = Join-Path $local "backups\$id\original"
}
$work = Join-Path $local ('test-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
Write-Host "Test copy $work"

function Assert-MagickaTest([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw $Message }
}

function Get-MagickaHashes {
    foreach ($name in ($originals + 'MagickaFix.dll')) {
        $path = Join-Path $work $name
        if (Test-Path -LiteralPath $path) { (Get-FileHash -LiteralPath $path).Hash }
        else { '-' }
    }
}

function Invoke-MagickaTest([string] $Mode, [bool] $ExpectFailure = $false) {
    & $installer $Mode $work
    if ($ExpectFailure) {
        Assert-MagickaTest ($LASTEXITCODE -eq 1) "Expected rejection of $Mode"
    } else {
        Assert-MagickaTest ($LASTEXITCODE -eq 0) "Test operation failed: $Mode"
    }
}

function Set-TestLaa([bool] $Enabled) {
    $file = Join-Path $work 'Magicka.exe'
    $data = [IO.File]::ReadAllBytes($file)
    $index = [BitConverter]::ToInt32($data, 60) + 22
    if ($Enabled) { $data[$index] = $data[$index] -bor 32 }
    else { $data[$index] = $data[$index] -band 223 }
    [IO.File]::WriteAllBytes($file, $data)
}

foreach ($name in $originals) {
    $file = Join-Path $source $name
    if ($name -in 'GameSparks.Api.dll','GameSparks.dll' -and -not (Test-Path -LiteralPath $file)) {
        # The memory-only release did not include the SDK in its backup.
        $file = Join-Path $Game $name
    }
    Copy-Item -LiteralPath $file -Destination $work
}
foreach ($name in 'SteamWrapper.dll','steam_api.dll','JigLibX.dll','BouncyCastle_GameSparks.dll',
        'XInputHelper.dll','PopsApiWrapper.dll','pops_api.dll') {
    Copy-Item -LiteralPath "$Game\$name" -Destination $work
}
Copy-Item -LiteralPath "$Bin\Effects.exe","$Bin\Avatars.exe","$Bin\Network.exe","$Bin\SocketLifetime.exe","$Bin\Window.exe","$Bin\ClientSync.exe","$Bin\Scenes.exe","$Bin\ChapterCaches.exe","$Bin\EffectRendering.exe" -Destination $work
Push-Location -LiteralPath $work
try {
    Invoke-MagickaTest Status
    Write-Host 'Original game effects'
    & .\Effects.exe game 140
    Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Original XNA test failed'

    Write-Host 'Expect rejection of a simulated Steam update'
    [IO.File]::AppendAllText("$work\Magicka.exe", 'changed')
    $changed = (Get-MagickaHashes) -join ','
    Invoke-MagickaTest Install $true
    Assert-MagickaTest (((Get-MagickaHashes) -join ',') -eq $changed) 'Unsupported build modified'
    Copy-Item -LiteralPath "$source\Magicka.exe" -Destination $work -Force

    foreach ($name in 'GameSparks.Api.dll','GameSparks.dll') {
        $saved = [IO.File]::ReadAllBytes("$work\$name")
        [IO.File]::AppendAllText("$work\$name", 'changed')
        $changed = (Get-MagickaHashes) -join ','
        Invoke-MagickaTest Install $true
        Assert-MagickaTest (((Get-MagickaHashes) -join ',') -eq $changed) "Unsupported $name modified"
        [IO.File]::WriteAllBytes("$work\$name", $saved)
    }

    Write-Host 'Expect a sharing violation after the first two files and automatic recovery'
    $before = (Get-MagickaHashes) -join ','
    $lock = [IO.File]::OpenRead("$work\PolygonHead.dll")
    try { Invoke-MagickaTest Install $true } finally { $lock.Dispose() }
    Assert-MagickaTest (((Get-MagickaHashes) -join ',') -eq $before) 'Transaction rollback failed'
    Assert-MagickaTest (-not (Test-Path -LiteralPath "$work\Magicka_fix\.local\active.txt")) 'Stale marker'
    Assert-MagickaTest ((Get-ChildItem -Path "$work\Magicka_fix\.local\backups\*\restored.txt").Length -gt 0) 'No recovery record'

    foreach ($laa in $false,$true) {
        Set-TestLaa $laa
        $before = (Get-MagickaHashes) -join ','
        Invoke-MagickaTest Install
        Invoke-MagickaTest Status
        $after = (Get-MagickaHashes) -join ','
        Invoke-MagickaTest Install
        Assert-MagickaTest (((Get-MagickaHashes) -join ',') -eq $after) 'Second install changed files'
        $exe = [IO.File]::ReadAllBytes("$work\Magicka.exe")
        Assert-MagickaTest (($exe[[BitConverter]::ToInt32($exe,60)+22] -band 32) -eq 32) 'LAA missing'
        & .\Avatars.exe
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Avatar regression'
        & .\ClientSync.exe
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Client sync regression'
        & .\Scenes.exe $Game
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Shared content regression'
        & .\EffectRendering.exe $Game
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Effect rendering regression'
        & .\ChapterCaches.exe $Game
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Chapter cache regression'
        & .\Network.exe
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Network regression'
        & .\SocketLifetime.exe
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Socket lifetime regression'
        & .\Window.exe
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Window or icon regression'
        & .\Window.exe -magicka-framed
        Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Framed window regression'
        if ($laa) {
            Write-Host 'Patched game effects'
            & .\Effects.exe game 140
            Assert-MagickaTest ($LASTEXITCODE -eq 0) 'Patched XNA test failed'
        }
        Write-Host 'Expect rejection of restore over a changed DLL'
        $saved = [IO.File]::ReadAllBytes("$work\XNAnimation.dll")
        [IO.File]::AppendAllText("$work\XNAnimation.dll", 'changed')
        $changed = (Get-MagickaHashes) -join ','
        Invoke-MagickaTest Restore $true
        Assert-MagickaTest (((Get-MagickaHashes) -join ',') -eq $changed) 'Changed DLL overwritten'
        [IO.File]::WriteAllBytes("$work\XNAnimation.dll", $saved)
        Invoke-MagickaTest Restore
        Assert-MagickaTest (((Get-MagickaHashes) -join ',') -eq $before) 'Wrong restored files'
        Invoke-MagickaTest Status
    }
    Write-Host 'ALL TESTS PASSED'
} finally {
    Pop-Location
}
