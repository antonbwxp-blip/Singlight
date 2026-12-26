param([switch]$Check)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    & "$fx\csc.exe" "/lib:$fx\WPF" '@Studio.rsp'
    if($LASTEXITCODE){throw 'Studio build failed'}
    & "$fx\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 /out:..\engine\Separate.exe Maker\Separate.cs
    if($LASTEXITCODE){throw 'Audio worker build failed'}
    if($Check){
        $job=Start-Process -FilePath (Resolve-Path ..\SinglightStudio.exe).Path -WorkingDirectory (Resolve-Path ..).Path -WindowStyle Hidden -ArgumentList '--verify-build' -PassThru -Wait
        if($job.ExitCode -ne 0){throw 'Desktop check failed'}
        Get-Content ..\Check.log
        $opts=(Get-Content Studio.rsp) -replace 'SinglightStudio\.g\.resources','PartTests.g.resources' -replace '^/out:.*','/out:..\PartTests.exe' -replace '^/target:.*','/target:exe' -replace '^/main:.*','/main:VoiceRoom.PartChecks'
        Set-Content PartTests.rsp -Value ($opts+@('/define:PARTCHECK','TestParts.cs','Test31.cs')) -Encoding ASCII
        & "$fx\csc.exe" "/lib:$fx\WPF" '@PartTests.rsp'
        if($LASTEXITCODE){throw 'Test build failed'}
        Push-Location ..
        try {
            & .\PartTests.exe Source signals
            if($LASTEXITCODE){throw 'Live audio and timing checks failed'}
        } finally { Pop-Location }
    }
} finally {Pop-Location}
