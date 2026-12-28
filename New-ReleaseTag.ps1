[CmdletBinding()]
param([Parameter(Mandatory=$true)][ValidatePattern('^v\d+\.\d+\.\d+$')][string] $Tag)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-MagickaGit {
    $lines = & git -C $PSScriptRoot @args
    if ($LASTEXITCODE -ne 0) { throw "Git failed while preparing $Tag." }
    return $lines
}

if ($env:GIT_INDEX_FILE) { throw 'Start in a normal Git session without an alternate index.' }
if (Invoke-MagickaGit status --porcelain) { throw 'Commit the tested sources before creating a release tag.' }
if (Invoke-MagickaGit tag --list $Tag) { throw 'The tag already exists.' }
$folder = Join-Path $PSScriptRoot '.local\release'
$exe = Join-Path $folder 'MagickaFix-Setup.exe'
$hash = (Get-FileHash -LiteralPath $exe).Hash.ToLowerInvariant()
if ([IO.File]::ReadAllText("$exe.sha256").Trim() -cne "$hash  MagickaFix-Setup.exe") { throw 'Checksum mismatch.' }
if ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -ne ($Tag.Substring(1) + '.0')) { throw 'Version mismatch.' }

# Package the tested bytes only in the tag. Leave main and the working index untouched.
$source = Invoke-MagickaGit rev-parse HEAD
$env:GIT_INDEX_FILE = Join-Path $folder ('index-' + [guid]::NewGuid().ToString('N'))
try {
    Invoke-MagickaGit read-tree $source
    foreach ($name in 'MagickaFix-Setup.exe','MagickaFix-Setup.exe.sha256') {
        $blob = Invoke-MagickaGit hash-object -w --no-filters (Join-Path $folder $name)
        Invoke-MagickaGit update-index --add --cacheinfo "100644,$blob,$name"
    }
    $tree = Invoke-MagickaGit write-tree
    $release = Invoke-MagickaGit commit-tree $tree -p $source -m "Package Magicka Fix $Tag for Windows"
    Invoke-MagickaGit tag -a $Tag $release -m "Magicka Fix $Tag"
    Write-Host "Prepared $Tag at $release from $source"
} finally {
    $index = $env:GIT_INDEX_FILE
    $env:GIT_INDEX_FILE = $null
    if (Test-Path -LiteralPath $index) { [IO.File]::Delete($index) }
}
