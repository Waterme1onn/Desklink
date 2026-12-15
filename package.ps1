param([string]$Go = 'go')
$ErrorActionPreference='Stop'
$release=Join-Path $PSScriptRoot 'release'
$assets=Join-Path $PSScriptRoot 'update-assets'
New-Item -ItemType Directory -Force $assets | Out-Null
& (Join-Path $PSScriptRoot 'build.ps1')
Push-Location (Join-Path $PSScriptRoot 'peer')
try {
    & $Go build -trimpath -ldflags '-s -w' -o "$release/DovePeer.exe" .
    if($LASTEXITCODE) {throw 'DovePeer build failed'}
    $modules=& $Go list -deps -f '{{with .Module}}{{.Path}}|{{.Version}}|{{.Dir}}{{end}}' . | Sort-Object -Unique
    if($LASTEXITCODE) {throw 'Cannot enumerate dependency licenses'}
    $notices=foreach($line in $modules) {
        $name,$ver,$dir=$line.Split('|')
        if(!$ver -or !$dir) {continue}
        Write-Output "$name $ver"
        Get-ChildItem -LiteralPath $dir -File | Where-Object Name -match '^(LICENSE|NOTICE)([._-].*)?$' | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Raw
        }
        Write-Output ''
    }
    $notices | Set-Content -LiteralPath "$release/Third-party-NOTICES.txt" -Encoding UTF8
} finally {Pop-Location}
$version=[regex]::Match((Get-Content "$PSScriptRoot/src/Updates.cs" -Raw),'Current = new Version\((\d+),(\d+),(\d+)\)').Groups
if($version.Count -ne 4) {throw 'Could not determine the current version'}
$label="$($version[1]).$($version[2]).$($version[3])"
$full=Join-Path $PSScriptRoot "Desklink-$label-Windows-x64.zip"
$delta=Join-Path $assets "$label.zip"
$notes=(Get-Content -LiteralPath "$PSScriptRoot/release-notes.txt" -Raw -Encoding UTF8).Trim()
if(-not $notes -or $notes.Length -gt 1000){throw 'Release notes must contain 1 to 1000 characters'}
$toUpdate='DoveDesk.exe','DovePeer.exe','wintun.dll','Wintun-LICENSE.txt','Third-party-NOTICES.txt','使用说明.txt' | ForEach-Object {Join-Path $release $_}
$windowsComponents='Apollo-0.4.6.exe','MoonlightPortable-x64-6.2.0.zip' | ForEach-Object {Join-Path $release $_}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream=[IO.File]::Create($full)
try {
    $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($path in ($toUpdate+$windowsComponents)){
            $name=Split-Path -Leaf $path
            if($name -eq 'DoveDesk.exe'){$name='Desklink.exe'}
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$path,$name,[IO.Compression.CompressionLevel]::Fastest)
        }
    } finally {$archive.Dispose()}
} finally {$stream.Dispose()}
Compress-Archive -LiteralPath $toUpdate -DestinationPath $delta -CompressionLevel Fastest -Force
$data=@{version=$label;sha256=(Get-FileHash -LiteralPath $delta).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $delta).Length;notes=$notes}
$data | ConvertTo-Json -Compress | Set-Content -LiteralPath "$assets/manifest.json" -Encoding utf8
Get-Item -LiteralPath $full,$delta,"$assets/manifest.json" | Select-Object Name,Length
