[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$cache = Join-Path $PSScriptRoot '.local\packages'
$release = Join-Path $PSScriptRoot '.local\release'
foreach ($folder in $cache,$release) { [void][IO.Directory]::CreateDirectory($folder) }

# Only maintainers need a compiler and the NuGet package.
$package = Join-Path $cache 'mono.cecil.0.11.5.zip'
if (-not (Test-Path -LiteralPath $package -PathType Leaf)) {
    $url = 'https://api.nuget.org/v3-flatcontainer/mono.cecil/0.11.5/mono.cecil.0.11.5.nupkg'
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $package
}
if ((Get-FileHash -LiteralPath $package).Hash -ne '9CF1706F35B4F209C28DA7417608BED7A307621B0F0179C52258AF78BC4668D0') {
    throw 'Unexpected Mono.Cecil package. Check the cached NuGet file.'
}
$cecil = Join-Path $cache 'Mono.Cecil.dll'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('lib/net40/Mono.Cecil.dll'),$cecil,$true)
} finally { $archive.Dispose() }
if ((Get-FileHash -LiteralPath $cecil).Hash -ne '71C8B01208AB37A5164F5BACD69054899DB9FC00F2DA87DBD07DC1EE40FC06A8') {
    throw 'Unexpected Mono.Cecil binary.'
}
$runtime = & "$PSScriptRoot\Patch.ps1" Build -CecilPath $cecil
if ($LASTEXITCODE) { throw 'Runtime build failed.' }

# Original setup artwork, independent of the game icon.
Add-Type -AssemblyName System.Drawing
$icon = Join-Path $cache 'Setup.ico'
$images = foreach ($size in 16,24,32,48,64,128,256) {
    $bitmap = [Drawing.Bitmap]::new($size,$size)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $stream = [IO.MemoryStream]::new()
    $pen = [Drawing.Pen]::new([Drawing.Color]::White,6)
    $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(101,62,189))
    $gold = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,209,112))
    try {
        $g.SmoothingMode = 'AntiAlias'
        $g.ScaleTransform(($size/64.0),($size/64.0))
        $g.FillPolygon($brush,[Drawing.Point[]]@('32,0','61,15','61,49','32,64','3,49','3,15'))
        $g.DrawLines($pen,[Drawing.Point[]]@('16,44','16,22','32,38','48,22','48,44'))
        $g.FillPolygon($gold,[Drawing.Point[]]@('32,9','38,17','32,25','26,17'))
        $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
        [PSCustomObject]@{ Size=$size; Data=$stream.ToArray() }
    } finally { $pen.Dispose(); $brush.Dispose(); $gold.Dispose(); $g.Dispose(); $bitmap.Dispose(); $stream.Dispose() }
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create($icon))
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
    $offset = 6 + 16*$images.Count
    foreach ($img in $images) {
        $writer.Write([byte]($img.Size % 256)); $writer.Write([byte]($img.Size % 256))
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([int]$img.Data.Length); $writer.Write([int]$offset)
        $offset += $img.Data.Length
    }
    foreach ($img in $images) { $writer.Write([byte[]]$img.Data) }
} finally { $writer.Dispose() }

$compiler = "$env:windir\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if ($runtime -isnot [string] -or -not (Test-Path -LiteralPath $runtime -PathType Leaf)) {
    throw 'Missing runtime output from Patch.ps1.'
}
$output = Join-Path $release 'MagickaFix-Setup.exe'
$resources = @("/resource:$cecil,Mono.Cecil.dll", "/resource:$runtime,MagickaFix.dll",
    "/resource:$PSScriptRoot\LICENSE,LICENSE",
    "/resource:$PSScriptRoot\THIRD-PARTY-NOTICES.txt,THIRD-PARTY-NOTICES.txt")
$source = foreach ($file in 'Rewrite','Installer','SetupSupport','Setup') { "$PSScriptRoot\src\$file.cs" }
& $compiler /nologo /warnaserror+ /platform:x86 /target:winexe /main:MagickaFix.Build.Setup /optimize+ "/win32icon:$icon" "/r:$cecil" "/out:$output" @resources @source
if ($LASTEXITCODE) { throw 'Setup build failed.' }
$hash = (Get-FileHash -LiteralPath $output).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$output.sha256", "$hash  MagickaFix-Setup.exe"+[char]10)
Write-Host "Created $output"
Write-Host "SHA256 $hash"
