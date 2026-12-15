param([string]$Cache = (Join-Path $PSScriptRoot '.toolchain/downloads'))
$ErrorActionPreference = 'Stop'
$release = Join-Path $PSScriptRoot 'release'
New-Item -ItemType Directory -Force -Path $Cache,$release | Out-Null

function Get-VerifiedComponent([string]$Url, [string]$Hash) {
    $name = [IO.Path]::GetFileName($Url)
    $file = Join-Path $Cache $name
    if (!(Test-Path -LiteralPath $file)) {
        $temporary = "$file.$([guid]::NewGuid()).part"
        try {
            Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $temporary -TimeoutSec 180
            if ((Get-FileHash -LiteralPath $temporary).Hash -ne $Hash) { throw "Invalid SHA-256 for $name" }
            Move-Item -LiteralPath $temporary -Destination $file
        } finally {
            if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
        }
    }
    if ((Get-FileHash -LiteralPath $file).Hash -ne $Hash) { throw "Invalid SHA-256 for $file" }
    return $file
}

$apollo = Get-VerifiedComponent 'https://github.com/ClassicOldSong/Apollo/releases/download/v0.4.6/Apollo-0.4.6.exe' '42b2aefaacb3474511517a56b96ee9f0517f30ac38b5dd2fda9fd5b478f5021a'
$moonlight = Get-VerifiedComponent 'https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightPortable-x64-6.2.0.zip' '6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf'
$wintun = Get-VerifiedComponent 'https://www.wintun.net/builds/wintun-0.14.1.zip' '07c256185d6ee3652e09fa55c0b673e2624b565e02c4b9091c79ca7d2f24ef51'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($wintun)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('wintun/bin/amd64/wintun.dll'), "$release/wintun.dll", $true)
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('wintun/LICENSE.txt'), "$release/Wintun-LICENSE.txt", $true)
} finally { $archive.Dispose() }
Copy-Item -LiteralPath $apollo,$moonlight -Destination $release -Force
Write-Output 'Verified Apollo, Moonlight and Wintun for Windows x64.'
