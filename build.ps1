param([switch]$UiPreview)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = (Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter '*.cs').FullName
$refs = '/r:System.Net.Http.dll','/r:System.Net.Http.WebRequest.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.ServiceProcess.dll','/r:System.Management.dll','/r:Microsoft.CSharp.dll',"/r:$env:windir/Microsoft.NET/Framework64/v4.0.30319/WPF/UIAutomationClient.dll","/r:$env:windir/Microsoft.NET/Framework64/v4.0.30319/WPF/UIAutomationTypes.dll","/r:$env:windir/Microsoft.NET/Framework64/v4.0.30319/WPF/WindowsBase.dll"
$target = "$PSScriptRoot\release\DoveDesk.exe"
$extra=@()
if ($UiPreview) {
    $folder=Join-Path $PSScriptRoot '.toolchain\ui-preview'
    New-Item -ItemType Directory -Force $folder | Out-Null
    $extra=@('/main:DeskPreview',(Join-Path $PSScriptRoot 'tests\DeskPreview.cs'))
    $target=Join-Path $folder 'DoveDesk-Preview.exe'
}
& $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$PSScriptRoot\brand\DoveDesk.ico" "/resource:$PSScriptRoot\brand\DoveDesk.ico,DoveDesk.ico" "/resource:$PSScriptRoot\brand\DoveDesk.png,DoveDesk.png" "/resource:$PSScriptRoot\release-notes.txt,DoveDesk.ReleaseNotes" "/resource:$PSScriptRoot\release-history.txt,DoveDesk.ReleaseHistory" "/out:$target" @refs @sources @extra
if ($LASTEXITCODE) { throw 'Build failed' }
