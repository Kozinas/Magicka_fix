[CmdletBinding()]
param()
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
Copy-Item -LiteralPath "$local\release\MagickaFix-Setup.exe" -Destination $portable
Push-Location -LiteralPath $portable
try {
    & "$env:windir\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /warnaserror+ /platform:x86 /r:MagickaFix-Setup.exe /out:SetupTests.exe "$PSScriptRoot\SetupTests.cs"
    if ($LASTEXITCODE) {throw 'Setup test build failed.'}
    & .\SetupTests.exe $dir $source "$(Split-Path -Parent $repo)\Dependencies\xnafx31_redist.msi"
    if ($LASTEXITCODE) {throw 'Setup tests failed.'}
} finally { Pop-Location }
