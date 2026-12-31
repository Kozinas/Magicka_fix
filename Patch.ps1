[CmdletBinding()]
param(
    [ValidateSet('Build', 'Test', 'Install', 'Restore', 'Status')]
    [string] $Action = 'Status',
    [string] $CecilPath = $env:MAGICKA_CECIL
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$game = Split-Path -Parent $PSScriptRoot
$bin = Join-Path $PSScriptRoot '.local\bin-v8'
$installer = Join-Path $bin 'Installer.exe'
$runtime = Join-Path $bin 'MagickaFix.dll'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework\v3.5\csc.exe'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319'

function Build-MagickaFix {
    if (-not $CecilPath) {
        $pattern = "$env:ProgramFiles\Microsoft Visual Studio\*\*\Common7\IDE\Extensions\TestPlatform\Extensions\Mono.Cecil.dll"
        $CecilPath = Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    }
    if (-not $CecilPath -or -not (Test-Path -LiteralPath $CecilPath -PathType Leaf)) {
        throw 'Specify the local path to Mono.Cecil 0.11.5 with -CecilPath.'
    }
    $cecil = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath $CecilPath).Path)
    if ($cecil.Name -ne 'Mono.Cecil' -or $cecil.Version -ne [Version]'0.11.5.0') {
        throw 'Expected Mono.Cecil 0.11.5.'
    }
    $xna = Get-ChildItem -Path "$env:windir\assembly\GAC_32\Microsoft.Xna.Framework\3.1*\Microsoft.Xna.Framework.dll" -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
    $xnaGame = Get-ChildItem -Path "$env:windir\assembly\GAC_32\Microsoft.Xna.Framework.Game\3.1*\Microsoft.Xna.Framework.Game.dll" -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $xna -or -not $xnaGame) { throw 'Install the XNA 3.1 runtime supplied with Magicka.' }
    [void][IO.Directory]::CreateDirectory($bin)
    Copy-Item -LiteralPath $CecilPath -Destination "$bin\Mono.Cecil.dll" -Force
    & $compiler /nologo /warnaserror+ /platform:x86 /target:library /unsafe+ /optimize+ "/r:$xna" "/r:$xnaGame" "/out:$runtime" "$PSScriptRoot\src\Runtime.cs" "$PSScriptRoot\src\EffectFactory.cs" "$PSScriptRoot\src\ContentEffects.cs" "$PSScriptRoot\src\RendererEffects.cs" "$PSScriptRoot\src\Reconnect.cs" "$PSScriptRoot\src\Display.cs" "$PSScriptRoot\src\Taskbar.cs"
    if ($LASTEXITCODE) { throw 'Runtime compilation failed.' }
    & "$framework\csc.exe" /nologo /warnaserror+ /platform:x86 /optimize+ "/r:$framework\netstandard.dll" "/r:$bin\Mono.Cecil.dll" "/out:$installer" "$PSScriptRoot\src\Rewrite.cs" "$PSScriptRoot\src\Installer.cs"
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
    if ($Action -eq 'Test') {
        foreach ($suite in 'Avatars','Effects','Network','SocketLifetime','Window','ClientSync','Scenes','ChapterCaches','EffectRendering') {
            & $compiler /nologo /warnaserror+ /platform:x86 /unsafe+ /optimize+ "/r:$xna" "/r:$xnaGame" "/r:$runtime" "/out:$bin\$suite.exe" "$PSScriptRoot\tests\$suite.cs"
            if ($LASTEXITCODE) { throw "$suite compilation failed." }
        }
    }
    Write-Host 'Local build OK.'
}

if ($Action -in 'Build','Test' -or -not (Test-Path -LiteralPath $installer) -or
        -not (Test-Path -LiteralPath $runtime) -or -not (Test-Path -LiteralPath "$bin\Mono.Cecil.dll")) {
    Build-MagickaFix
}
if ($Action -eq 'Build') { return $runtime }
if ($Action -eq 'Test') {
    & "$PSScriptRoot\tests\Test.ps1" -Game $game -Bin $bin
    return
}
& $installer $Action $game
if ($LASTEXITCODE) { throw "Magicka fix $Action failed." }
