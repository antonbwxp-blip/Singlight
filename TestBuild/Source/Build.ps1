param([switch]$Check)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $opts=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/resource:VoiceMask.bin,VoiceMask.bin','/resource:Studio.xaml,Studio.xaml','/resource:Room.ico,Room.ico','/win32icon:Room.ico',
            "/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\WindowsBase.dll","/r:$framework\WPF\PresentationFramework.dll",'/r:System.Xaml.dll','/resource:Video.xaml,Video.xaml','/resource:Effects.xaml,Effects.xaml','Audio.cs','RecordingLevel.cs','VoiceMask.cs','MicLevel.cs','Calibration.cs','SmartMix.cs','StudioColors.cs','VideoColors.cs','Master.cs','Video.cs','App.cs','Effects.cs','EffectsPanel.cs','Workspace.cs','Smart.cs','Insights.cs','Live.cs','Performance.cs','Coach.cs','DirectorModel.cs','StartupCheck.cs','/resource:MicEq.bin,MicEq.bin')
    $opts+=@('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','Maker\App.cs','Maker\Studio.cs','Maker\Video.cs','Maker\Setup.cs','Pitch.cs','Links.cs','YouTube.cs','Sources.cs','HebrewProvider.cs','Hebrew.cs','ArtistNames.cs','IsraelCatalog.cs','RepetitionAudio.cs','RecordingMatch.cs','ArtistAlignment.cs','Acoustic.cs','Hurricane.cs','SessionTools.cs','MusicalKey.cs','VoiceRepair.cs','Updates.cs','Lyrics.cs','LyricRepair.cs','Online.cs','/resource:CueSheets.json,CueSheets.json','SafeFiles.cs','Timing.cs','Sync.cs')
    $opts+=@('/r:Microsoft.Web.WebView2.Core.dll','/r:Microsoft.Web.WebView2.WinForms.dll','Browser.cs','RecorderTools.cs','Melody.cs','/resource:Hum.js,Hum.js','Identify.cs','IdentifyWindow.cs')
    $opts+=@("/r:$framework\WPF\WindowsFormsIntegration.dll",'/resource:Maker.xaml,Maker.xaml','/resource:SpotiSaver.js,SpotiSaver.js','KaraokePane.cs')
    New-Item -ItemType Directory -Force -Path engine | Out-Null
    & "$framework\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 /out:engine\Separate.exe Maker\Separate.cs
    if($LASTEXITCODE){throw 'Audio worker build failed.'}
    & "$framework\csc.exe" /target:winexe /main:VoiceRoom.Program /out:SinglightStudio.exe @opts
    if($LASTEXITCODE){throw 'Singlight Studio build failed.'}
    if($Check){
        & "$framework\csc.exe" /target:exe /define:PREVIEW /main:VoiceRoom.CheckUI /out:Preview.exe @opts CheckUI.cs
        if($LASTEXITCODE){throw 'Preview build failed.'}
        & "$framework\csc.exe" /target:exe /define:VERIFYAUDIO /main:VoiceRoom.Tests /out:Tests.exe @opts Tests.cs StudioTests.cs
        if($LASTEXITCODE){throw 'Test build failed.'}
    }
} finally {Pop-Location}


