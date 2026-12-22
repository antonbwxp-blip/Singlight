# Singlight Studio

Create editable karaoke, rehearse a duet and record your part on Windows. Singlight Studio is free and open source.

[Website](https://antonbwxp-blip.github.io/Singlight/) · [Latest Windows download and release notes](https://github.com/antonbwxp-blip/Singlight/releases/latest) · [Illustrated tutorial](https://antonbwxp-blip.github.io/Singlight/tutorial.html) · [Plain text guide](studio-guide.txt)

![Singlight Studio on Windows showing Live lyrics](studio348-live.webp)

## Tutorials

- [How to isolate vocals and practice a song on Windows](https://antonbwxp-blip.github.io/Singlight/practice-with-isolated-vocals.html)

- [Watch the fully narrated 2:28 duet guide with English captions and a searchable transcript](https://antonbwxp-blip.github.io/Singlight/#learn)

- [How to make a karaoke video from an MP3 on Windows](https://antonbwxp-blip.github.io/Singlight/how-to-make-karaoke-video.html)
- [How to record and master karaoke vocals at home](https://antonbwxp-blip.github.io/Singlight/how-to-record-karaoke-vocals.html)
- [View site traffic and Studio downloads](https://antonbwxp-blip.github.io/Singlight/statistics.html)

## Features

- Create karaoke, Live lyrics and Record in one app.
- Search by song or artist in Create karaoke, or open an MP3 or WAV. Choose Standard, Enhanced or Ultra vocal separation.
- Assign words to Me or Second singer. Use Swap singers for a whole duet or Shift-click to switch just the selected words. Shared tracks may include more than one voice.
- Preview a recording in Live lyrics. In Record, compare automatically combined takes in the same project and key. Export recordings before closing.
- Click a word to rehearse from there or double-click to correct the text. Press Enter on the first word of a new paragraph.
- Create live lyrics first. In Record, choose Create video for an MP4 using your recorded mix, original mix, instrumental, isolated vocals or arrangement.
- Customize the studio theme and combine stage backgrounds and lyric effects.
- Smart AI calibration, AI Vocal Director suggestions, automatic mic level and three-tone microphone delay calibration.
- Choose your singing key in Record and follow the lyrics in the embedded or detachable video player.
- Local lyric transcription, optional multi-source lyric matching, copied-text repair, LRC import, sync adjustment and suggested duet colors.
- 720p and 1080p karaoke video rendering with editable project files.
- Record with a karaoke video or backing audio, or record a solo take.
- Vocal repair, Vocal Blend, Dry/Wet controls, custom presets, vocal and instrumental levels and adjustable automatic trim.
- Manual export of original, mastered or mixed takes, with playback volume controls and optional song identification.

![Singlight Studio Record tab with duet countdowns and vocal effects](studio348-record.webp)

**Before you use the trash icon**, review the folder path. Confirming deletion permanently removes the entire dedicated project folder, including files you added.

## Getting started

Extract the complete Windows ZIP into a writable folder. Run SinglightStudio.exe. Keep its engine folder and DLLs alongside it. Windows 11 x64 with .NET Framework 4.8 and the Visual C++ x64 runtime is recommended. WebView2 is required for the optional link browser. Audio models are bundled; local processing needs no internet connection after extraction.

Song and artist searches send your query to YouTube. Optional online features also include lyrics checks, link import and song identification. Use material you have permission to process and share.

The Windows package retains its TEST labels. Its self-signed certificate is not trusted by default, so Windows may show an unknown publisher warning. No certificate installation is required. Check the release details for the matching archive checksum.

## Source and building

The Windows ZIP includes matching code in its Source folder. See the latest release for the source archive. Use the bundled engine and DLLs when building with Source/Build.ps1. The project code uses the MIT license. Third-party runtime components and models have separate terms; see the included licenses and credits. Earlier standalone source files remain in the repository for historical purposes.

## Publishing a Windows release

Maintainers can use [Ship-Singlight.ps1](.github/Ship-Singlight.ps1) with a versioned Windows app folder containing its source. Run from a Git-enabled PowerShell session signed in to the repository. The app, source and START-HERE version must match.

~~~powershell
.\.github\Ship-Singlight.ps1 -AppFolder 'D:\Build\SinglightStudio' -Notes 'Describe the changes for singers.' -Publish
~~~

Omit the final switch for a test build. Add `-PrepareOnly` to inspect the staged files without pushing. The script stages source and notices in a fresh checkout. Personal projects, recordings and settings stay local. Windows Actions downloads the pinned timing models, checks their hashes, builds and signs the app and runs the tests.

Only a successful push build with the explicit `Ship Singlight X.Y.Z` subject and release notes can start automatic publication. The publisher checks the commit, version and archive, verifies both downloads and checks the website. See [Windows builds](https://github.com/antonbwxp-blip/Singlight/actions/workflows/studio-test.yml) and [publication](https://github.com/antonbwxp-blip/Singlight/actions/workflows/publish.yml) for progress. If a build fails, correct the issue before requesting another release. The manual workflow remains available for an already tested build.

## Legacy releases

[Singlight 1.0](https://antonbwxp-blip.github.io/Singlight/singlight-windows.zip) · [VoiceRoom 1.3](https://github.com/antonbwxp-blip/Singlight/releases/tag/voiceroom-v1.3)
