[CmdletBinding()]
param([string] $PreviousSetup)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$local = Join-Path $repo '.local'
$source = Split-Path -Parent $repo
if (Get-Process -Name Magicka -ErrorAction SilentlyContinue) { throw 'Close Magicka to run the isolated tests.' }
if (Test-Path -LiteralPath "$local\active.txt") {
    $id = [guid]::ParseExact([IO.File]::ReadAllText("$local\active.txt"), 'N').ToString('N')
    $source = Join-Path $local "backups\$id\original"
}
$dir = Join-Path $local ('gui-test-' + [guid]::NewGuid().ToString('N'))
Write-Host "GUI test folder $dir"
$library = Join-Path $dir 'Second library'
$game = Join-Path $library 'steamapps\common\Magicka'
$portable = Join-Path $dir 'Downloads'
foreach ($path in $game,$portable,"$dir\Steam\steamapps") { [void][IO.Directory]::CreateDirectory($path) }
[IO.File]::WriteAllText("$dir\Steam\steamapps\libraryfolders.vdf",'"libraryfolders" { "1" { "path" "' + $library.Replace('\','\\') + '" } }')
[IO.File]::WriteAllText("$library\steamapps\appmanifest_42910.acf",'"AppState" { "installdir" "Magicka" }')
[IO.File]::WriteAllText("$dir\Fake.msi", "invalid")
foreach ($name in 'Magicka.exe','GameSparks.dll','GameSparks.Api.dll','XNAnimation.dll','PolygonHead.dll') {
    Copy-Item -LiteralPath "$source\$name" -Destination $game
}
function Invoke-SetupTests([string] $Folder, [string] $Mode) {
    Push-Location -LiteralPath $Folder
    try {
        $suite = if ($Mode -eq 'prepare') { 'PreparePrevious.cs' } else { 'SetupTests.cs' }
        & "$env:windir\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /warnaserror+ /platform:x86 /r:MagickaFix-Setup.exe /out:SetupTests.exe "$PSScriptRoot\$suite"
        if ($LASTEXITCODE) { throw 'Setup test build failed.' }
        if ($Mode -eq 'prepare') { & .\SetupTests.exe $game }
        else { & .\SetupTests.exe $dir $source "$(Split-Path -Parent $repo)\Dependencies\xnafx31_redist.msi" $Mode }
        if ($LASTEXITCODE) { throw "Setup tests failed during $Mode." }
    } finally { Pop-Location }
}

$mode = 'clean'
if ($PreviousSetup) {
    # Run each installer in a separate process so each test uses its own embedded runtime.
    $previous = [IO.Directory]::CreateDirectory((Join-Path $dir 'Previous')).FullName
    $exe = Join-Path $previous 'MagickaFix-Setup.exe'
    Copy-Item -LiteralPath $PreviousSetup -Destination $exe
    switch ((Get-FileHash -LiteralPath $exe).Hash) {
        '334B89ECB2B87DE58619593087A94AFFEF294B2EF61B3A28C2DB9ECF9CF9EDA4' { $mode = 'upgrade' }
        '1261B58503B2AE9D21E259A73CD10EFAB0B5F750B012EC42FD88C9203A657B0B' { $mode = 'upgrade' }
        '196972CE19EF40FBE9A6CBC7BC6EA016BF7E756F0D0194BF9AE167FE118B8B81' { $mode = 'upgrade' }
        '263A724504A79AAD7E0A3E38A87E6C519FB80094F2E8ADF390D432CF6C307F09' { $mode = 'upgrade' }
        'CAD6302C0C5AEBA337C3D020988B42EFC268EF8E8C09094CD6076DD8FB19B5AE' { $mode = 'upgrade' }
        '092E74CBB98CE6CD2A679560F36EA4D7C3A3996CFB7D0B27BEA5EDCD5EC8113C' { $mode = 'upgrade' }
        '6966116BD2BEE0CD2A3DDC8820DC4638990520D11726EFFC7C8CEF32DF14A867' { $mode = 'upgrade' }
        '0DC36A13552A314068F3BC4B9A6C5E7586636FCF1A97812D92AB076F2EB15766' { $mode = 'upgrade' }
        '9554158B3B8B1F314E1E29D04CA769F44F44CE0DC62A81DC00277D8295B652DB' { $mode = 'upgrade' }
        default { throw 'Expected a published installer from v1.0.0 through v1.0.8.' }
    }
    Invoke-SetupTests $previous 'prepare'
}
Copy-Item -LiteralPath "$local\release\MagickaFix-Setup.exe" -Destination $portable
Invoke-SetupTests $portable $mode
