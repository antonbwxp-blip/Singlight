# Run from the root folder of an extracted copy with the engine files in place.
$ErrorActionPreference = "Stop"
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path engine | Out-Null
    $opts = @("/nologo","/platform:x64","/codepage:65001","/optimize+")
    & $compiler @opts /out:engine\Separate.exe Separate.cs
    if($LASTEXITCODE -ne 0){throw 'Separation worker build failed'}
    & $compiler @opts /target:winexe /win32icon:Singlight.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /out:Singlight.exe /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll Setup.cs App.cs Studio.cs Video.cs
    if($LASTEXITCODE -ne 0){throw 'App build failed'}
} finally {
    Pop-Location
}



