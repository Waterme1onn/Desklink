param([string]$Site = (Join-Path $PSScriptRoot '../../Workbuddy/personal-html'), [string]$Preview, [switch]$ClientOnly)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$runDir = Join-Path ([IO.Path]::GetTempPath()) ('dovedesk-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $runDir,"$runDir/scripts","$runDir/assets" | Out-Null
try {
    $refs = '/r:System.Net.Http.dll','/r:System.Net.Http.WebRequest.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.ServiceProcess.dll','/r:System.Management.dll','/r:Microsoft.CSharp.dll',"/r:$env:windir/Microsoft.NET/Framework64/v4.0.30319/WPF/UIAutomationClient.dll","/r:$env:windir/Microsoft.NET/Framework64/v4.0.30319/WPF/UIAutomationTypes.dll","/r:$env:windir/Microsoft.NET/Framework64/v4.0.30319/WPF/WindowsBase.dll"
    $src = (Get-ChildItem "$project/src/*.cs").FullName
    $testFile = (Get-Item (Join-Path $PSScriptRoot 'Smoke.cs')).FullName
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /codepage:65001 /main:Smoke "/win32manifest:$project/app.manifest" "/win32icon:$project/brand/DoveDesk.ico" "/resource:$project/brand/DoveDesk.ico,DoveDesk.ico" "/resource:$project/brand/DoveDesk.png,DoveDesk.png" "/resource:$project/release-notes.txt,DoveDesk.ReleaseNotes" "/resource:$project/release-history.txt,DoveDesk.ReleaseHistory" "/out:$runDir/smoke.exe" @refs @src $testFile
    if ($LASTEXITCODE) { throw 'Smoke build failed' }
    if ($ClientOnly) {
        & "$runDir/smoke.exe"
        if ($LASTEXITCODE) { throw 'Client smoke failed' }
        return
    }
    Copy-Item "$Site/*.mjs" $runDir
    Copy-Item "$Site/assets/account-policy.mjs" "$runDir/assets"
    Copy-Item "$Site/scripts/preview-public-account.mjs" "$runDir/scripts"
    $portProbe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $portProbe.Start()
    $port = $portProbe.LocalEndpoint.Port
    $portProbe.Stop()
    $origin = "http://127.0.0.1:$port"
    $server = Start-Process (Get-Command node).Source -WorkingDirectory $runDir -ArgumentList @('scripts/preview-public-account.mjs',"$port",'--memory') -WindowStyle Hidden -PassThru -RedirectStandardError "$runDir/stderr.log"
    for ($i=0; $i -lt 50; $i++) {
        if ($server.HasExited) { throw (Get-Content "$runDir/stderr.log" -Raw) }
        try { Invoke-RestMethod "$origin/api/account/session" -TimeoutSec 1 | Out-Null; break }
        catch { Start-Sleep -Milliseconds 100 }
    }
    $payload = @{username='desk-smoke';password='local-demo-only';policy=@{termsAccepted=$true;privacyAcknowledged=$true;termsVersion='2026-10-25-v1';privacyVersion='2026-10-25-v1'}} | ConvertTo-Json
    Invoke-RestMethod "$origin/api/account/register" -Method Post -Headers @{Origin=$origin} -ContentType application/json -Body $payload | Out-Null
    Invoke-RestMethod "$origin/api/account/register" -Method Post -Headers @{Origin=$origin} -ContentType application/json -Body ($payload.Replace('desk-smoke','desk-other')) | Out-Null
    if ($Preview) { & "$runDir/smoke.exe" $origin $Preview } else { & "$runDir/smoke.exe" $origin }
    if ($LASTEXITCODE) { throw 'Smoke failed' }
} finally {
    if ($server -and !$server.HasExited) { $server.Kill(); $server.WaitForExit() }
    $resolved = [IO.Path]::GetFullPath($runDir)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if ($resolved.StartsWith($tempRoot,[StringComparison]::OrdinalIgnoreCase) -and (Split-Path $resolved -Leaf) -match '^dovedesk-smoke-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
