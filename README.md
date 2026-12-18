# Singlight Studio 2.19

Free, open-source karaoke video maker and vocal recording studio for Windows.

[Website](https://antonbwxp-blip.github.io/Singlight/) · [Download Windows x64](https://github.com/antonbwxp-blip/Singlight/releases/download/v2.19/Singlight-Studio-2.19-Windows-x64.zip) · [Release details](https://github.com/antonbwxp-blip/Singlight/releases/tag/v2.19) · [2.19 source archive](Singlight-Studio-2.19-Source.zip) · [User guide](studio-guide.txt)

![Singlight Studio on Windows showing the karaoke video maker](studio-maker.png?v=212)

## Tutorials

- [How to make a karaoke video from an MP3 on Windows](https://antonbwxp-blip.github.io/Singlight/how-to-make-karaoke-video.html)
- [How to record and master karaoke vocals at home](https://antonbwxp-blip.github.io/Singlight/how-to-record-karaoke-vocals.html)
- [View site traffic and Studio downloads](https://antonbwxp-blip.github.io/Singlight/statistics.html)

## Features

- Two tabs in one app for making karaoke videos and recording vocals.
- Automatic instrumental and original-vocal MP4s, a synchronized song preview and an embedded or detachable video player.
- Local lyric transcription, optional multi-source lyric matching, copied-text repair, LRC import, sync adjustment and suggested duet colors.
- 720p and 1080p karaoke video rendering with editable project files.
- Record with a karaoke video or backing audio, or record a solo take.
- AI Voice Fixer, Vocal Blend, Dry/Wet controls, custom presets, optional singer replacement for the mix and adjustable automatic trim.
- Manual export of original, mastered or mixed takes, with playback volume controls and optional song identification.

![Singlight Studio Record tab with waveform, trimming and vocal effects](studio-record.png?v=212)

## Getting started

Extract the complete Windows ZIP into a writable folder. Run SinglightStudio.exe. Keep its engine folder and DLLs alongside it. Windows 11 x64 with .NET Framework 4.8 and the Visual C++ x64 runtime is recommended. WebView2 is required for the optional link browser. Audio models are bundled; local processing needs no internet connection after extraction.

The app uses an optional online lyrics check. Other optional internet features include link import and song identification. Use material you have permission to process and share.

The Windows package is self-signed. SHA-256:

`441775ca53a5bf7b0bd45032446664868e258706c42973cad90a0d2cad77c8ed`

## Source and building

The Windows ZIP has the matching 2.19 source in its Source folder. The separate 2.19 source archive is provided for convenient inspection. Use the bundled engine and DLLs when building with Source/Build.ps1. The project code uses the MIT license. Third-party runtime components and models have separate terms; see the included licenses and credits. Earlier standalone source files remain in the repository for historical purposes.

## Legacy releases

[Singlight 1.0](https://antonbwxp-blip.github.io/Singlight/singlight-windows.zip) · [VoiceRoom 1.3](https://github.com/antonbwxp-blip/Singlight/releases/tag/voiceroom-v1.3)
