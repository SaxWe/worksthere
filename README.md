# WorksThere

Convert files by choosing where they're going, not which format they need.

WorksThere runs entirely on your PC. It never uploads anything, never changes your originals, and
has no accounts, ads or tracking.

**This is an early test version for Windows 10 and 11. It converts photos, videos, sound, PDFs, spreadsheets, text, ebooks, and Word and PowerPoint files.**

| Going to | What you get |
| --- | --- |
| Works Everywhere | JPG or MP4, for almost any device |
| Send on Social Media | A file that fits the site you pick, such as Discord, Instagram or X |
| Attach to an Email | Under 14 MB altogether, in one zip if you want |
| Format/Resize | JPG, PNG, WebP, AVIF, TIFF or BMP photos. MP4, MOV, MKV, WebM or GIF videos, with H.264, H.265 or AV1. Or only the sound as MP3, M4A, WAV or FLAC. With a size limit, width or height if you want. Other files are in the list below |

| Files | What Format/Resize makes |
| --- | --- |
| Photos and PDFs | Photos become PDFs, on their own or combined into one with other PDFs. PDF pages become pictures |
| Sound: MP3, M4A, WAV, FLAC, OGG, Opus, WMA, AIFF and more | MP3, M4A, WAV or FLAC, trimmed if you want |
| Spreadsheets: Excel, CSV and TSV | Excel or CSV. Only the values are kept, not colors, charts or formulas |
| Markdown, HTML, EPUB and plain text | Any of the four |
| Word, PowerPoint and OpenDocument | PDF. This needs Microsoft Office or [LibreOffice](https://www.libreoffice.org) on your PC, because only they know how those files should look |

The cog on each one changes its settings, such as a size limit or the photo quality. Each social media site has
its own, such as your Discord plan. Reddit doesn't publish a limit for photos, so none is applied there. The limits and where
they come from are in [`SocialSite.cs`](src/WorksThere.Core/SocialSite.cs).

Discord can turn videos into GIFs, and Telegram can make stickers. When X or Instagram would cut off a photo,
the list offers to crop it or add borders. Nothing is cropped unless you ask. You can also pick an aspect
ratio and a resolution yourself, for photos and videos. Nothing is enlarged past its original size. A crop can be moved and resized on the picture.
Videos can be trimmed by dragging two handles over a strip of frames, or by typing the times. **Preview** shows a file before and after converting, side by side, without saving anything.

The list shows each file's size and about how large it will be. The estimate comes from small parts of the file.

It opens HEIC, AVIF, JPG, PNG, WebP, TIFF, BMP, MP4, MOV, MKV, WebM, AVI, WMV, GIF, MPEG, 3GP and FLV, and the files in the list above. Files that already work at the destination are
left alone. New files keep details such as the date and place unless you tick
"Remove Metadata". Its advanced options choose which details go. Older files such as .xls, .doc and .ppt
become .xlsx, .docx and .pptx for that, with Microsoft Office or LibreOffice. Without them, .xls files keep only their values.

Names say what was done: `photo.heic` becomes `photo.jpg`, `photo_discord.jpg`, `photo_email.jpg` or
`photo_converted.jpg`. With Format/Resize it's `photo_resized.jpg` when the width or height of a photo or video changed. Every social media site has its own ending. `_nometa` is added when all metadata is removed, and `_lessmeta` when only some is. Settings can
make these shorter or turn them off.

New files go next to the originals, or to a WorksThere folder in Pictures if you choose that in Settings.

Some things are left out on purpose, because a harmful file could use them. Rare old video formats, enormous pictures and
endless spreadsheets aren't opened. Pictures that a document would get from the internet become links or are left out. In a CSV,
text that a spreadsheet app would run as a formula gets a ' in front. Documents that Windows marks as downloaded from the internet keep that mark.

Settings can also add "Open in WorksThere" to File Explorer's right-click menu for the files it opens. It's off
until you turn it on. On Windows 11 it's in the main menu if the version is signed, and under "Show more options"
otherwise. Uninstalling WorksThere removes it.

Settings has an Appearance page. The Standard theme has a light, dark and black mode and any accent color you
like, which is made lighter or darker where text would be hard to read. Eight more themes bring their own
colors, font and background: Midnight, Forest, Retro, Terminal, Sunset, Paper, Candy and Blueprint.

WorksThere looks for a new version on GitHub when it opens, and installs it after you close it. That's the only thing
it goes online for, and you can turn it off in Settings.

## Trying a test version safely

1. Download the test zip from Releases and extract it.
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
