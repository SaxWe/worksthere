<div align="center">

<img src="docs/images/icon.png" width="96" alt="">

# WorksThere

**Tell it where your file is going, and it makes it work there. Nothing gets uploaded.**

<a href="https://apps.microsoft.com/detail/9MVHX95S9JV1"><img src="docs/images/download.png" width="320" alt="Download for Windows from the Microsoft Store"></a>

Free and open source, for Windows 10 and 11. From the Microsoft Store, or as an
[installer from GitHub](https://github.com/SaxWe/worksthere/releases/latest)

</div>

> **Your files never leave your PC.** WorksThere converts everything on your own computer. It has no accounts, ads or
> tracking, and it doesn't change your originals unless you ask it to. The only thing it goes online for is to check for a new version, and you can
> turn that off.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-dark.png">
  <img src="docs/images/window-light.png" alt="WorksThere with four files in the list, getting them ready for Discord">
</picture>

An iPhone photo that won't open, a video that's too big for Discord, a form that only takes JPG: drop the file in, pick where
it's going, and press Convert. You don't have to know which format or size it needs.

<img src="docs/images/demo.gif" alt="An iPhone photo and a video are dropped into WorksThere, Discord is picked, and both are converted to fit">

## Pick where it's going

| Going to | What you get |
| --- | --- |
| Works Everywhere | JPG or MP4, for almost any device |
| Ready for Social Media | A file that fits the site you pick, such as Discord, Instagram or X |
| Ready for Email | Under 14 MB altogether, in one zip if you want. Photos and videos can keep their format, or become JPG and MP4 |
| Format/Resize | JPG, PNG, WebP, AVIF, TIFF or BMP photos. MP4, MOV, MKV, WebM or GIF videos, with H.264, H.265 or AV1. Or only the sound as MP3, M4A, WAV or FLAC. With a size limit, width or height if you want. Other files are in the list below |

## See it before you save it

| Before and after, side by side | Trim videos and sound |
| --- | --- |
| ![A photo before and after converting, with both sizes](docs/images/preview.png) | ![Two handles over a strip of video frames](docs/images/trim.png) |

- Press Ctrl+V to add a screenshot or copied files. A finished file has a Copy button, so you can paste it straight into Discord or an email.
- The list shows each file's size and about how large it will be.
- When X or Instagram would cut off a photo, you can crop it or add borders. Nothing is cropped unless you ask.
- Sideways photos and videos can be rotated, and "Remove Sound" saves a video without its sound.
- "Remove Metadata" takes out hidden details, such as where a photo was taken.
- Discord can turn videos into GIFs, and Telegram can make stickers.

## Make it yours

Light, dark or black with any accent color you like, or one of eight full themes. Six of them are below: Midnight, Forest, Retro,
Candy, Sunset and Blueprint. The other two are Terminal and Paper.

![Six of the themes](docs/images/themes.png)

## What it opens

It opens HEIC, AVIF, JPG, PNG, WebP, TIFF, BMP, MP4, MOV, MKV, WebM, AVI, WMV, GIF, MPEG, 3GP and FLV, and these:

| Files | What Format/Resize makes |
| --- | --- |
| Photos and PDFs | Photos become PDFs, on their own or combined into one with other PDFs. PDF pages become pictures |
| Sound: MP3, M4A, WAV, FLAC, OGG, Opus, WMA, AIFF and more | MP3, M4A, WAV or FLAC, trimmed if you want |
| Spreadsheets: Excel, CSV and TSV | Excel or CSV. Only the values are kept, not colors, charts or formulas |
| Markdown, HTML, EPUB and plain text | Any of the four |
| Word, PowerPoint and OpenDocument | PDF. This needs Microsoft Office or [LibreOffice](https://www.libreoffice.org) on your PC, because only they know how those files should look |

## How to get it

Get it from the [Microsoft Store](https://apps.microsoft.com/detail/9MVHX95S9JV1), which keeps it up to date. Or type this in Windows' Terminal, which installs
the same Store version:

```
winget install worksthere
```

The [installer from GitHub](https://github.com/SaxWe/worksthere/releases/latest) is the same app, and updates itself. It isn't signed yet, so Windows warns
you when you open it: click "More info", then "Run anyway". PCs with Smart App Control on refuse it, so use the Store there.

## The details

<details>
<summary>Settings, file names, what is left out for safety, and updates</summary>

Format/Resize shows a list of formats for each kind of file you added. The cog on each destination changes its settings, such as a size limit or the photo quality. Each social media site has
its own, such as your Discord plan. Reddit doesn't publish a limit for photos, so none is applied there. The limits and where
they come from are in [`SocialSite.cs`](src/WorksThere.Core/SocialSite.cs).

Discord can turn videos into GIFs, and Telegram can make stickers. When X or Instagram would cut off a photo,
the list offers to crop it or add borders. Nothing is cropped unless you ask. You can also pick an aspect
ratio and a resolution yourself, for photos and videos. Nothing is enlarged past its original size. A crop can be moved and resized on the picture.
Videos can be trimmed by dragging two handles over a strip of frames, or by typing the times. **Preview** shows a file before and after converting, side by side, without saving anything.

The estimated size in the list comes from converting small parts of the file.

Files that already work at the destination are
left alone. New files keep details such as the date and place unless you tick
"Remove Metadata". Its advanced options choose which details go. Older files such as .xls, .doc and .ppt
become .xlsx, .docx and .pptx for that, with Microsoft Office or LibreOffice. Without them, .xls files keep only their values.

Names say what was done: `photo.heic` becomes `photo.jpg`, `photo_discord.jpg`, `photo_email.jpg` or
`photo_converted.jpg`. With Format/Resize it's `photo_resized.jpg` when the width or height of a photo or video changed. Every social media site has its own ending. `_nometa` is added when all metadata is removed, and `_lessmeta` when only some is. A rotated file gets `_rotated`, and a video without its sound `_nosound`. Settings can
make these shorter or turn them off.

Click a name in the file list to type your own for the new file. It's used exactly as typed, without those endings.
If the name is taken, a number is added. The original keeps its name, unless you replace it.

New files go next to the originals, or to a WorksThere folder in Pictures if you choose that in Settings. Pasted screenshots always go to that folder.
With "Choose a Folder for Each File" on in Settings, the list shows where each new file goes, and you can pick another folder for just that one. It's off
at first. A zip or combined PDF goes to the folder of its first file. With "Replace the Original" ticked, the new file goes to the folder you picked and the
original still goes to the Recycle Bin.

"Replace the Original" moves the original to the Recycle Bin and gives the new file its name. `beach.mov`
becomes `beach.mp4`, with nothing added. It's off until you tick it. The original stays, with a note that says why, when the drive has no Recycle Bin
or when something would be lost, such as the picture of a video that becomes an MP3, or the other pages of a TIFF.

Some things are left out on purpose, because a harmful file could use them. Rare old video formats, enormous pictures and
endless spreadsheets aren't opened. Pictures that a document would get from the internet become links or are left out. In a CSV,
text that a spreadsheet app would run as a formula gets a ' in front. Documents that Windows marks as downloaded from the internet keep that mark.

File Explorer's right-click menu has "Open in WorksThere" for the files it opens. You can turn that off in
Settings, under System. On Windows 11 it's in the main menu if the version is signed, and under "Show more options"
otherwise. Uninstalling WorksThere removes it.

Settings has an Appearance page. The Standard theme has a light, dark and black mode and any accent color you
like, which is made lighter or darker where text would be hard to read. Eight more themes bring their own
colors, font and background: Midnight, Forest, Retro, Terminal, Sunset, Paper, Candy and Blueprint.

The Microsoft Store updates WorksThere by itself. A version installed from GitHub looks for a new version there when it opens, and installs it after you close it. That's the only thing
it goes online for, and you can turn it off in Settings.

</details>

## Trying a test version safely

1. Download the zip of a [release marked "Pre-release"](https://github.com/SaxWe/worksthere/releases) and extract it.
2. `test-photos` has a made-up sample in every format. Add copies of your own files if you like.
3. Double-click `Try in Windows Sandbox`. It offers to download LibreOffice, for testing Word and PowerPoint files, and
   installs it in the sandbox only. The app is installed in a temporary Windows with no internet
   (this needs Windows Pro).

`Test Every Feature in Windows Sandbox` does it all by itself: it installs the app, uses every feature on the samples,
updates it, uninstalls it and opens a report.

## For developers

You need the .NET SDK version in [`global.json`](global.json).

```
dotnet test                      # all tests (needs FFmpeg on the PATH, or its path in WORKSTHERE_FFMPEG)
dotnet run --project src/WorksThere.App
pwsh packaging/pack.ps1          # the installer and the test package, in artifacts/ (on Windows, with the Windows SDK)
pwsh packaging/pack.ps1 -Public  # the same for a public release, which only takes updates from GitHub
pwsh packaging/pack.ps1 -Store   # the package for the Microsoft Store, which updates the app itself
```

- `src/WorksThere.Core` converts photos. Destinations and their limits are in `Destination.cs`.
- `src/WorksThere.App` is the window. Every theme's colors, fonts and corners are in `Theme/Themes.cs`, and
  text sizes and spacing in `Theme/Styles.axaml`.
- `src/WorksThere.Menu` is the entry in the main right-click menu of Windows 11. It's described in
  `packaging/menu/AppxManifest.xml`.
- `FeatureTest.cs` in the app is the test that uses every feature. `dotnet test` runs it too, without Windows' own parts.
- [Velopack](https://velopack.io) makes the installer and the updates. `packaging/pack.ps1` says how to sign them.
- `tools/PhotoViewer` is a small viewer for the sandbox test package. It isn't part of the app.
- Every package has a fixed version and a recorded checksum in `packages.lock.json`. After changing
  a version on purpose, run `dotnet restore` and commit the updated lock files.

## Credits

WorksThere is made by SaxWe and built on other people's open source work:

- [libheif](https://github.com/strukturag/libheif) and
  [libde265](https://github.com/strukturag/libde265), by Dirk Farin and struktur AG, open HEIC photos (LGPL 3)
- [ImageMagick](https://imagemagick.org), by ImageMagick Studio LLC, converts and resizes (ImageMagick License)
- [Magick.NET](https://github.com/dlemstra/Magick.NET), by Dirk Lemstra, connects ImageMagick to .NET (Apache 2.0)
- [FFmpeg](https://ffmpeg.org), by the FFmpeg developers, built by Gyan Doshi, converts videos and sound, with x264, x265,
  libaom, libvpx, Opus and LAME (GPL 3)
- [PDFium](https://pdfium.googlesource.com/pdfium/), by the PDFium authors, built by Benoît Blanchon, opens and makes PDFs (Apache 2.0, BSD 3-Clause)
- [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader), by its developers, opens spreadsheets (MIT)
- [Markdig](https://github.com/xoofx/markdig), by Alexandre Mutel, reads Markdown (BSD 2-Clause)
- [ReverseMarkdown](https://github.com/mysticmind/reversemarkdown-net), by Babu Annamalai, writes Markdown (MIT)
- [AngleSharp](https://anglesharp.github.io), by Florian Rappl and contributors, reads web pages and ebooks (MIT)
- [Avalonia](https://github.com/AvaloniaUI/Avalonia), by AvaloniaUI OÜ, draws the window (MIT)
- The themes use the fonts Arimo, Bitter, Figtree, Fredoka, IBM Plex, Nunito, Nunito Sans, Sora and Source Serif 4, by
  their authors (SIL Open Font License 1.1)
- [Velopack](https://github.com/velopack/velopack), by Velopack Ltd. and contributors, installs and updates the app (MIT)
- [.NET](https://github.com/dotnet/runtime), by the .NET Foundation and contributors (MIT)

Each build has a `licenses` folder with the full list and every license text.

## License

Copyright (C) 2026 SaxWe

WorksThere is free software: you can redistribute it and/or modify it under the terms of the GNU
General Public License as published by the Free Software Foundation, either version 3 of the License,
or (at your option) any later version. It comes with no warranty. See [LICENSE](LICENSE).
