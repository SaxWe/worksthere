using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

public sealed class SoundTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-sound-test-").FullName;

    static SoundTests() => VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string name) => Path.Combine(_folder, name);

    private string Make(string name, double seconds = 3, params string[] extra)
    {
        var (worked, text) = VideoTool.Run(
            ["-v", "error", "-f", "lavfi", "-i", FormattableString.Invariant($"sine=d={seconds}"), .. extra, At(name)], TestContext.Current.CancellationToken);
        Assert.True(worked, text);
        return At(name);
    }

    /// <summary>An MP3 with a title, an artist and a cover.</summary>
    private string Song(string name)
    {
        using (var cover = new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, 64, 64))
            cover.Write(At("cover.jpg"));
        var (worked, text) = VideoTool.Run(
            [
                "-v", "error", "-f", "lavfi", "-i", "sine=d=3", "-i", At("cover.jpg"), "-map", "0", "-map", "1",
                "-c:v", "copy", "-disposition:v", "attached_pic", "-metadata", "title=My Song", "-metadata", "artist=Someone", At(name),
            ], TestContext.Current.CancellationToken);
        Assert.True(worked, text);
        return At(name);
    }

    private static VideoInfo Read(string path) => VideoTool.Read(path, TestContext.Current.CancellationToken)!;
    private static Destination Place(DestinationKind kind) => Destination.All.Single(d => d.Kind == kind);
    private static Destination On(SocialSiteKind site, int choice = 0) => SocialSite.Get(site).For(SocialSite.Get(site).Choices[choice]);
    private static BatchOptions Picked(VideoFormat format) => new(Place(DestinationKind.FormatResize), SoundFormat: format);

    private static ConversionResult Run(BatchOptions options, string path, Trim? trim = null)
    {
        ConversionResult? result = null;
        BatchConverter.Run([path], options, _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken, trims: [trim]);
        return result!;
    }

    [Theory]
    [InlineData("a.wav")]
    [InlineData("a.flac")]
    [InlineData("a.m4a")]
    [InlineData("a.aac")]
    [InlineData("a.ogg", "-c:a", "libvorbis")]
    [InlineData("a.opus", "-c:a", "libopus")]
    [InlineData("a.wma")]
    [InlineData("a.aiff")]
    [InlineData("a.caf")]
    [InlineData("a.mka")]
    [InlineData("a.weba", "-c:a", "libopus", "-f", "webm")]
    public void Every_kind_of_sound_becomes_an_mp3(string name, params string[] extra)
    {
        var input = Make(name, extra: extra);
        Assert.Equal(FileKind.Sound, FileKinds.Of(input));
        var result = Run(Picked(VideoFormat.Mp3), input);
        Assert.True(result.Outcome == Outcome.Converted, result.Message + result.Details);
        Assert.Equal(At("a_converted.mp3"), result.OutputPath);
        Assert.InRange(Read(At("a_converted.mp3")).Duration.TotalSeconds, 2.8, 3.2);

        var estimate = FileSample.Take(input, TestContext.Current.CancellationToken)!.EstimateFor(Picked(VideoFormat.Mp3))!;
        Assert.InRange(estimate.Bytes, result.OutputBytes * 0.8, result.OutputBytes * 1.2);
    }

    [Theory]
    [InlineData(VideoFormat.M4a)]
    [InlineData(VideoFormat.Wav)]
    [InlineData(VideoFormat.Flac)]
    public void A_song_keeps_its_name_and_cover(VideoFormat format)
    {
        var result = Run(Picked(format), Song("song.mp3"));
        Assert.True(result.Outcome == Outcome.Converted, result.Message + result.Details);
        var song = Read(result.OutputPath!);
        Assert.Equal(("My Song", format != VideoFormat.Wav), (song.Tags.GetValueOrDefault("title"), song.HasCover));
        Assert.Equal(Outcome.AlreadyWorks, Run(Picked(format), result.OutputPath!).Outcome);
    }

    [Fact]
    public void Hidden_details_can_go_without_losing_sound()
    {
        var input = Song("song.mp3");
        Assert.Equal(Outcome.AlreadyWorks, Run(new(Place(DestinationKind.Everywhere)), input).Outcome);
        var result = Run(new(Place(DestinationKind.Everywhere), Remove: MetadataKinds.All), input);
        Assert.Equal((Outcome.Converted, At("song_nometa.mp3")), (result.Outcome, result.OutputPath));
        var song = Read(result.OutputPath!);
        Assert.False(song.HasCover);
        Assert.False(song.Tags.ContainsKey("title") || song.Tags.ContainsKey("artist"));
        string Sound(string path)
        {
            var (_, text) = VideoTool.Run(["-i", path, "-map", "0:a", "-c", "copy", "-f", "md5", At("sum.txt"), "-y"], TestContext.Current.CancellationToken);
            Assert.NotEmpty(text);
            return File.ReadAllText(At("sum.txt"));
        }
        Assert.Equal(Sound(input), Sound(result.OutputPath!));
    }

    [Fact]
    public void Sound_goes_only_where_it_can_be_sent()
    {
        var m4a = Make("memo.m4a");
        foreach (var place in (Destination[])[Place(DestinationKind.Everywhere), Place(DestinationKind.Email), On(SocialSiteKind.Discord), On(SocialSiteKind.WhatsApp)])
            Assert.Equal(Outcome.AlreadyWorks, Run(new(place), m4a).Outcome);
        Assert.Equal("Instagram doesn't take sound files, only photos and videos.", Run(new(On(SocialSiteKind.Instagram)), m4a).Message);
        Assert.Equal("Sound can't become a sticker.", Run(new(On(SocialSiteKind.Telegram, 2)), m4a).Message);
        Assert.Equal(At("long_email.mp3"), Run(new(Place(DestinationKind.Email), LimitBytes: 100_000), Make("long.wav", 10)).OutputPath);
        Assert.InRange(new FileInfo(At("long_email.mp3")).Length, 50_000, 100_000);
    }

    [Fact]
    public void Sound_can_be_trimmed_and_drawn()
    {
        var input = Make("a.wav", 10);
        var result = Run(Picked(VideoFormat.Wav), input, new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)));
        Assert.InRange(Read(result.OutputPath!).Duration.TotalSeconds, 2.95, 3.05);
        var picture = FrameReader.ReadLoudness(input, TimeSpan.Zero, TimeSpan.FromSeconds(10), 200, 50, TestContext.Current.CancellationToken);
        using var image = new ImageMagick.MagickImage(picture!);
        Assert.Equal((200u, 50u), (image.Width, image.Height));
    }

    [Fact]
    public void Files_without_sound_are_explained()
    {
        File.WriteAllText(At("notes.mp3"), "not a song");
        Assert.Equal("This isn't a sound file WorksThere can open.", Run(Picked(VideoFormat.Mp3), At("notes.mp3")).Message);
        Assert.Null(FileSample.Take(At("notes.mp3"), TestContext.Current.CancellationToken));
    }
}
