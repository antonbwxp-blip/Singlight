# Singlight 1.0

[Website and setup guide](https://antonbwxp-blip.github.io/Singlight/) · [Windows download](https://antonbwxp-blip.github.io/Singlight/singlight-windows.zip) · [Source ZIP](https://antonbwxp-blip.github.io/Singlight/singlight-source.zip)

Offline MP3 to karaoke video converter for Windows 11 x64.

Extract all files to a writable folder. Run Singlight.exe. First launch downloads approximately 595 MB of tools and models from PyPI and GitHub. Keep 2 GB free. Only use material you have permission to process and share. The personal build certificate is self-signed and does not establish public publisher trust.

Choose your MP3 and language. Preview the recording, then select Make karaoke. Enable Review lyrics to check the draft before export. Use LRC imports UTF-8 timed lyrics such as [00:07.40]My first line. Reopen Song.singlight with its companion files to edit and render again. An MP4 includes three seconds of lead-in. MP3 and lyric times follow the original recording.

## Building
An updated Windows 11 x64 PC with .NET Framework 4.8, Windows ONNX Runtime 1.14+ and the Visual C++ 2015–2022 x64 runtime is recommended. From PowerShell in the extracted project, run .\Build.ps1 (or .\source\Build.ps1 in the source ZIP). It builds the interface and separation worker without signing. No Python or GPU required.

App.cs handles the desktop UI, Setup.cs contains the pinned downloads and SHA-256 checks, Separate.cs performs the UVR separation, Studio.cs handles processing and projects, and Video.cs renders the graphics and timed highlights. Third-party tools are independent downloads governed by their own licenses. See credits.txt. To contribute, share a patch with reproduction steps and test against material you own.

