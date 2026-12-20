# Singlight Studio

Free, open-source karaoke video maker and vocal recording studio for Windows.

[Website](https://antonbwxp-blip.github.io/Singlight/) · [Latest Windows download and release notes](https://github.com/antonbwxp-blip/Singlight/releases/latest) · [User guide](studio-guide.txt)

![Singlight Studio on Windows showing the karaoke video maker](studio-maker.png?v=22035)

## Tutorials

- [How to isolate vocals and practice a song on Windows](https://antonbwxp-blip.github.io/Singlight/practice-with-isolated-vocals.html)

- [Learn Singlight in 43 steps with a narrated video and English or Hebrew captions](https://antonbwxp-blip.github.io/Singlight/#learn)

- [How to make a karaoke video from an MP3 on Windows](https://antonbwxp-blip.github.io/Singlight/how-to-make-karaoke-video.html)
- [How to record and master karaoke vocals at home](https://antonbwxp-blip.github.io/Singlight/how-to-record-karaoke-vocals.html)
- [View site traffic and Studio downloads](https://antonbwxp-blip.github.io/Singlight/statistics.html)

## Features

- Two tabs in one app for making karaoke videos and recording vocals.
- Export Instrumental, With vocals and A cappella in any combination. A cappella also saves a vocal MP3.
- Ten app themes including six light modes, plus 14 independent video palettes with animated previews.
- Smart AI calibration, AI Vocal Director suggestions, automatic mic level and three-tone microphone delay calibration.
- Choose your singing key in Record and follow the lyrics in the embedded or detachable video player.
- Local lyric transcription, optional multi-source lyric matching, copied-text repair, LRC import, sync adjustment and suggested duet colors.
- 720p and 1080p karaoke video rendering with editable project files.
- Record with a karaoke video or backing audio, or record a solo take.
- AI Voice Fixer, Vocal Blend, Dry/Wet controls, custom presets, optional singer replacement for the mix and adjustable automatic trim.
- Manual export of original, mastered or mixed takes, with playback volume controls and optional song identification.

![Singlight Studio Record tab with waveform, trimming and vocal effects](studio-record.png?v=22035)

**Before you use the trash icon**, review the folder path. Confirming deletion permanently removes the entire dedicated project folder, including files you added.

## Getting started

Extract the complete Windows ZIP into a writable folder. Run SinglightStudio.exe. Keep its engine folder and DLLs alongside it. Windows 11 x64 with .NET Framework 4.8 and the Visual C++ x64 runtime is recommended. WebView2 is required for the optional link browser. Audio models are bundled; local processing needs no internet connection after extraction.

The app uses an optional online lyrics check. Other optional internet features include link import and song identification. Use material you have permission to process and share.

The Windows package retains its TEST labels. Its self-signed certificate is not trusted by default, so Windows may show an unknown publisher warning. No certificate installation is required. Check the release details for the matching archive checksum.

## Source and building

The Windows ZIP includes matching code in its Source folder. See the latest release for the source archive. Use the bundled engine and DLLs when building with Source/Build.ps1. The project code uses the MIT license. Third-party runtime components and models have separate terms; see the included licenses and credits. Earlier standalone source files remain in the repository for historical purposes.

## Legacy releases

[Singlight 1.0](https://antonbwxp-blip.github.io/Singlight/singlight-windows.zip) · [VoiceRoom 1.3](https://github.com/antonbwxp-blip/Singlight/releases/tag/voiceroom-v1.3)
