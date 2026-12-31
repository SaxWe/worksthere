namespace WorksThere.Core;

/// <summary>Choices the person made for one run.</summary>
/// <param name="LimitBytes">Replaces the destination's own size limit, or null to keep it.</param>
/// <param name="SaveFolder">Where new files go, or null for each original's folder.</param>
/// <param name="Format">The format photos become, apart from stickers.</param>
/// <param name="Border">The color used when a photo gets borders.</param>
/// <param name="Zip">Whether the new files go into one zip instead of the folder.</param>
/// <param name="Encoding">How videos are stored, or null for the usual way.</param>
/// <param name="VideoRate">Bits per second for the picture of a video, or null to follow the quality.</param>
/// <param name="Pdf">Turns photos into PDFs instead of <paramref name="Format"/>, or null.</param>
/// <param name="SoundFormat">What sound files become.</param>
/// <param name="SheetFormat">What spreadsheets become when the person picks the format.</param>
/// <param name="TextFormat">The same for text files and ebooks.</param>
/// <param name="Resolution">A picture limit that comes on top of the destination's own.</param>
/// <param name="Replace">
/// Whether originals go to the Recycle Bin and new files get their names. Only counts when <see cref="Replaces"/> says so.
/// </param>
/// <param name="KeepsPhotoFormat">Whether photos keep their own format, where the app can save it, instead of getting <paramref name="Format"/>.</param>
/// <param name="KeepsVideoFormat">The same for videos.</param>
/// <param name="RemovesSound">Whether every video is saved without its sound, also when that wasn't asked for one file.</param>
/// <param name="MaxPicture">Replaces the destination's own picture limit, or null to keep it.</param>
public sealed record BatchOptions(
    Destination Destination,
    long? LimitBytes = null,
    PhotoFormat Format = PhotoFormat.Jpeg,
    MetadataKinds Remove = MetadataKinds.None,
    NameStyle NameStyle = NameStyle.Full,
    string? SaveFolder = null,
    PhotoQuality Quality = PhotoQuality.High,
    PictureLimit? MaxPicture = null,
    VideoFormat VideoFormat = VideoFormat.Mp4,
    BorderColor Border = BorderColor.White,
    bool Zip = false,
    PictureLimit? Resolution = null,
    VideoEncoding? Encoding = null,
    double? MaxFrameRate = null,
    long? VideoRate = null,
    PdfOptions? Pdf = null,
    VideoFormat SoundFormat = VideoFormat.Mp3,
    SheetFormat SheetFormat = SheetFormat.Excel,
    TextFormat TextFormat = TextFormat.Html,
    bool Replace = false,
    bool KeepsPhotoFormat = false,
    bool KeepsVideoFormat = false,
    bool RemovesSound = false)
{
    /// <summary>True when originals get replaced. A zip or a combined PDF has no place of one original to take.</summary>
    public bool Replaces => Replace && !Zip;

    /// <summary>True when new files can look or sound worse than their originals.</summary>
    public bool CanLowerQuality =>
        Destination.MakesStickers || Compresses || VideoRate is not null || MaxFrameRate is not null
        || PhotoLimit is not null || MovieLimit is not null || PhotoPicture is not null || MoviePicture is not null;

    /// <summary>True for "Format/Resize", where the person picks the format.</summary>
    internal bool IsPicked => Destination.Kind == DestinationKind.FormatResize;

    // Stickers keep see-through parts, which JPG can't.
    internal PhotoFormat PhotoFormatInUse => Destination.MakesStickers ? PhotoFormat.WebP : Format;

    /// <summary>What a video becomes. A GIF stays one where those play by themselves.</summary>
    internal VideoFormat VideoFormatFor(string path) =>
        SoundFormats.HasSoundExtension(path) ? SoundFormat
        : Destination.MakesStickers ? VideoFormat.Sticker
        : VideoFormat == VideoFormat.Mp4 && Destination.KeepsGifs && Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase)
            ? VideoFormat.Gif
        : KeepsVideoFormat ? VideoFormats.Of(path) ?? VideoFormat
        : VideoFormat;

    /// <summary>True when this file becomes part of one PDF.</summary>
    public bool Combines(string path) => Pdf is { Combine: true } && FileKinds.Of(path) is FileKind.Photo or FileKind.Pdf;

    /// <summary>True when a PDF stays one instead of becoming pictures.</summary>
    internal bool KeepsPdfs => IsPicked ? Pdf is not null : Destination.TakesDocuments;

    /// <summary>
    /// What a spreadsheet, text file or office file becomes, such as ".pdf". Null keeps it as it is.
    /// Only for destinations that <see cref="Takes"/> it.
    /// </summary>
    internal string? DocumentExtensionFor(string path)
    {
        var extension = (FileKinds.Of(path), IsPicked) switch
        {
            (FileKind.Sheet, true) => DocumentFormats.ExtensionFor(SheetFormat),
            (FileKind.Text, true) => DocumentFormats.ExtensionFor(TextFormat),
            (FileKind.Office, true) => PdfFormat.Extension,
            // These need an app that many devices don't have. A web page and a PDF open on all of them.
            (FileKind.Text, _) when Destination.Kind == DestinationKind.Everywhere && Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".epub" => ".html",
            (FileKind.Office, _) when Destination.Kind == DestinationKind.Everywhere => PdfFormat.Extension,
            // Names can't be taken out of the older kinds, so those become the newer kind.
            (FileKind.Sheet or FileKind.Office, _) when DocumentRecipe.RemovesNamesWith(Remove) => DocumentFormats.NewerKindOf(path),
            _ => null,
        };
        return extension is null || DocumentFormats.IsKind(path, extension) ? null : extension;
    }

    /// <summary>True when a spreadsheet, text file or office file can go there. Some sites only show the kinds everyone knows.</summary>
    internal bool Takes(string path) => IsPicked || (Destination.TakesDocuments
        && (Destination.TakesSound || Path.GetExtension(path).ToLowerInvariant() is ".docx" or ".doc" or ".pptx" or ".ppt"));

    /// <summary>
    /// Why this file can't go there, going by its kind only, or null when nothing is known to be in the way.
    /// The list shows it before converting, and converting gives the same answer.
    /// </summary>
    public string? ProblemWith(string path) => FileKinds.Of(path) switch
    {
        _ when Combines(path) => null,
        FileKind.Sound when Destination.MakesStickers => "Sound can't become a sticker.",
        FileKind.Sound when !Destination.TakesSound => $"{Destination.Title} doesn't take sound files, only photos and videos.",
        FileKind.Pdf when Destination.MakesStickers => "A PDF can't become a sticker.",
        FileKind.Sheet or FileKind.Text or FileKind.Office when Destination.MakesStickers => "A document can't become a sticker.",
        FileKind.Office when !Takes(path) => $"{Destination.Title} doesn't take this kind of file. Save it as a PDF with Format/Resize first, and add that.",
        FileKind.Sheet or FileKind.Text when !Takes(path) => $"{Destination.Title} doesn't take this kind of file.",
        _ => null,
    };

    /// <summary>True when only Word, PowerPoint or LibreOffice can make what this file becomes.</summary>
    internal bool NeedsOffice(string path) => FileKinds.Of(path) == FileKind.Office && Takes(path) && DocumentExtensionFor(path) is not null;

    internal long? DocumentLimit => Destination.LargestDocument ?? PhotoLimit;

    /// <summary>What converting a video with these choices means, apart from its name and place.</summary>
    internal VideoRecipe RecipeFor(string path, long? maxBytes, ShapeFix fix, Trim? trim, CropPlace? crop, Turn turn = Turn.None) => new(
        VideoFormatFor(path),
        maxBytes,
        MoviePicture,
        Remove,
        Destination.Video?.MaxLength,
        Quality,
        Trim: trim,
        Shape: Destination.ShapeFor(isVideo: true),
        Fix: fix,
        Border: Border,
        Compresses: Compresses || VideoRate is not null,
        Crop: crop,
        Encoding: Encoding,
        MaxFrameRate: Destination.Video?.MaxFrameRate is { } most ? Math.Min(most, MaxFrameRate ?? most) : MaxFrameRate,
        HasSteadyFrames: Destination.Kind == DestinationKind.Social, // Facebook asks for this, and it suits every site.
        VideoRate: VideoRate,
        KeepsCommonSound: !IsPicked,
        KeepsFormat: KeepsVideoFormat,
        Turn: turn,
        RemovesSound: RemovesSound);

    internal IReadOnlySet<PhotoFormat> AcceptedAsIs =>
        IsPicked ? new HashSet<PhotoFormat> { Format }
        : Destination.MakesStickers ? new HashSet<PhotoFormat>()
        : Destination.AcceptedAsIs;

    /// <summary>
    /// True when even files that already work should get smaller. The higher qualities can't
    /// improve a file that is finished, so with those it stays as it is.
    /// </summary>
    internal bool Compresses => Quality is PhotoQuality.Low or PhotoQuality.Medium;

    internal long? PhotoLimit => LimitBytes ?? Destination.LimitBytes;
    internal PictureLimit? PhotoPicture => PictureLimit.Both(MaxPicture ?? Destination.MaxPicture, Resolution);
    internal long? MovieLimit => Destination.Video is { } video ? video.Bytes : PhotoLimit;
    internal PictureLimit? MoviePicture =>
        Destination.Video is { } video ? PictureLimit.Both(video.MaxPicture, Resolution) : PhotoPicture;
}

public static class BatchConverter
{
    /// <summary>
    /// Converts files in order. <paramref name="fixes"/>,
    /// <paramref name="trims"/>, <paramref name="crops"/>, <paramref name="names"/>,
    /// <paramref name="folders"/>, <paramref name="turns"/> and <paramref name="silences"/> have one for each path.
    /// A name is used exactly as it is, from <see cref="FileNames.Clean"/>, and null means the usual one. The same goes for a folder.
    /// A zip goes to the folder of the first file, and a combined PDF to that of the first file in it. One failure doesn't stop the rest.
    /// </summary>
    /// <returns>The zip or combined PDF if one was asked for and there was something to put in it.</returns>
    public static ConversionResult? Run(
        IReadOnlyList<string> paths,
        BatchOptions options,
        Action<int> started,
        Action<int, ConversionResult> finished,
        CancellationToken cancel = default,
        Action<int, double>? progress = null,
        IReadOnlyList<ShapeFix>? fixes = null,
        IReadOnlyList<Trim?>? trims = null,
        IReadOnlyList<CropPlace?>? crops = null,
        IReadOnlyList<string?>? names = null,
        IReadOnlyList<string?>? folders = null,
        IReadOnlyList<Turn>? turns = null,
        IReadOnlyList<bool>? silences = null)
    {
        var destination = options.Destination;
        var limit = options.PhotoLimit;
        var maxPicture = options.PhotoPicture;
        using var zipper = options.Zip ? new Zipper() : null;
        using var maker = options.Pdf is { Combine: true } pdf && paths.Any(options.Combines) ? new PdfMaker(pdf, limit) : null;
        maker?.Reserve(paths.Where(p => FileKinds.Of(p) == FileKind.Pdf && File.Exists(p)).Sum(p => new FileInfo(p).Length));
        string? FolderFor(int i) => zipper?.Folder ?? folders?[i] ?? options.SaveFolder;
        var left = zipper is null ? limit : limit - Zipper.Overhead(paths);

        var picked = options.IsPicked;
        var resizes = maxPicture is not null || destination.Shape is { IsFree: false } || limit is not null;
        var endings = NameEndings.For(destination, options.Remove, options.NameStyle);
        // A smaller copy in the same format says so.
        var compressed = options.Compresses && destination.Kind is DestinationKind.Everywhere or DestinationKind.FormatResize
            ? NameEndings.For(destination with { Ending = "_compressed", ShortEnding = "_cm" }, options.Remove, options.NameStyle)
            : endings;
        NameEndings Named(int i, NameEndings usual) => names?[i] is { } name ? NameEndings.Exactly(name) : usual;
        NameEndings EndingsFor(int i, string extension) =>
            Named(i, Path.GetExtension(paths[i]).Equals(extension, StringComparison.OrdinalIgnoreCase) ? compressed : endings);

        // Videos and sound need far more room than photos, so a shared limit is divided by size when there are any.
        var hasLarge = paths.Any(p => FileKinds.Of(p) is not (null or FileKind.Photo));
        var shares = paths.Select(p => hasLarge && File.Exists(p) ? Math.Max(1.0, new FileInfo(p).Length) : 1.0).ToArray();

        for (var i = 0; i < paths.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            started(i);

            // With a shared limit, small files leave more room for the ones after them.
            var maxBytes = destination.LimitCoversAllFiles ? (long?)(left * (shares[i] / shares[i..].Sum())) : limit;
            var original = options.Replaces && !options.Combines(paths[i]) ? OriginalFile.At(paths[i]) : null;
            if (original is not null)
                original = original with { NewFolder = folders?[i] };
            var isApart = zipper is null && !options.Combines(paths[i]);
            if (destination.MakesStickers && original is not null)
                original = original with { Loss = "a sticker is only a small copy" };
            var result = FileKinds.Of(paths[i]) switch
            {
                _ when options.ProblemWith(paths[i]) is { } problem => ConversionResult.Fail(problem),
                // Making it again could put the file where nobody looks, such as on another drive with the same letter.
                _ when isApart && folders?[i] is { } folder && !Directory.Exists(folder) =>
                    ConversionResult.Fail("The folder you chose for this file isn't there anymore. Choose another one."),
                _ when options.Combines(paths[i]) =>
                    maker!.Add(paths[i], RecipeFor(i, null), 1.0 / paths.Skip(i).Count(p => FileKinds.Of(p) == FileKind.Photo), cancel),
                FileKind.Video => ConvertVideo(i, destination.Video is null ? maxBytes : options.MovieLimit, original),
                FileKind.Sound => ConvertVideo(i, destination.LimitCoversAllFiles ? maxBytes : options.DocumentLimit, original),
                FileKind.Pdf => ConvertPdf(i, maxBytes, original),
                FileKind.Sheet or FileKind.Text or FileKind.Office => ConvertDocument(i, destination.LimitCoversAllFiles ? maxBytes : options.DocumentLimit, original),
                _ when options.Pdf is { } alone => PdfConverter.FromPhoto(paths[i], RecipeFor(i, maxBytes), alone.Paper, cancel),
                _ => PhotoConverter.Convert(paths[i], RecipeFor(i, maxBytes) with { Replaces = original }, cancel),
            };
            // A file that already works needs no copy, unless it should get another name or place.
            if (result.Outcome == Outcome.AlreadyWorks && (names?[i] is not null || (isApart && folders?[i] is { } other && !IsIn(paths[i], other))))
                result = FileSaver.Copy(paths[i], Named(i, NameEndings.None), FolderFor(i), cancel, original);
            // Every other reason to keep it is in the message already.
            if (original is not null && result is { Outcome: Outcome.Converted, OutputPath: { } made } && !OriginalFile.CanBecome(paths[i], Path.GetExtension(made)))
                result = result with { Message = $"{result.Message} The original is still there, because the new file is another kind.".TrimStart() };
            if (destination.LimitCoversAllFiles)
                left -= result.OutputBytes;
            if (zipper is not null && result.OutputPath is { } output)
            {
                zipper.Add(output);
                result = result with { OutputPath = null }; // It has no place of its own.
            }
            finished(i, result);
        }
        if (maker is not null)
        {
            var together = options.NameStyle == NameStyle.Original ? NameEndings.None
                : new(options.NameStyle == NameStyle.Short ? "_cb" : "_combined", "");
            var start = paths.ToList().FindIndex(options.Combines);
            return maker.Save(RecipeFor(0, limit) with { SaveFolder = folders?[start] ?? options.SaveFolder, Endings = maker.First is { } first ? Named(paths.ToList().IndexOf(first), together) : together }, cancel);
        }
        return paths.Count == 0 ? null : zipper?.Save(paths[0], Named(0, endings), folders?[0] ?? options.SaveFolder, cancel);

        static bool IsIn(string path, string folder) =>
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Path.GetFullPath(path))!), StringComparison.OrdinalIgnoreCase);

        ConversionResult ConvertPdf(int i, long? maxBytes, OriginalFile? original)
        {
            if (!options.KeepsPdfs)
                return PdfConverter.ToPictures(paths[i], RecipeFor(i, maxBytes), share => progress?.Invoke(i, share), cancel);
            var endings = EndingsFor(i, PdfFormat.Extension);
            return PdfConverter.Keep(
                paths[i], RecipeFor(i, destination.LimitCoversAllFiles ? maxBytes : options.DocumentLimit) with { Endings = endings, Replaces = original }, cancel);
        }

        ConversionResult ConvertDocument(int i, long? maxBytes, OriginalFile? original) =>
            DocumentConverter.Convert(paths[i], new(options.DocumentExtensionFor(paths[i]), maxBytes, options.Remove, Named(i, endings), FolderFor(i), Replaces: original), cancel);

        PhotoRecipe RecipeFor(int i, long? maxBytes) => new(
                options.PhotoFormatInUse,
                options.AcceptedAsIs,
                maxBytes,
                options.Remove,
                picked && resizes, // Upload forms often ignore the tag that turns a photo upright.
                EndingsFor(i, PhotoFormats.ExtensionFor(options.PhotoFormatInUse)),
                FolderFor(i),
                options.Quality,
                MaxPicture: maxPicture,
                Shape: destination.ShapeFor(isVideo: false),
                Fix: fixes?[i] ?? ShapeFix.LeaveAsIs,
                Border: options.Border,
                IsSticker: destination.MakesStickers,
                LargestPng: destination.LargestPng,
                KeepsTransparency: destination.KeepsTransparency,
                Compresses: options.Compresses,
                Crop: crops?[i],
                KeepsFormat: options.KeepsPhotoFormat,
                Turn: turns?[i] ?? Turn.None);

        ConversionResult ConvertVideo(int i, long? maxBytes, OriginalFile? original) => VideoConverter.Convert(
            paths[i],
            options.RecipeFor(
                paths[i], maxBytes, fixes?[i] ?? ShapeFix.LeaveAsIs, trims?[i], crops?[i], turns?[i] ?? Turn.None) with
            {
                Endings = EndingsFor(i, VideoFormats.ExtensionFor(options.VideoFormatFor(paths[i]))),
                SaveFolder = FolderFor(i),
                Replaces = original,
                RemovesSound = options.RemovesSound || (silences?[i] ?? false),
            },
            share => progress?.Invoke(i, share),
            cancel);
    }
}
