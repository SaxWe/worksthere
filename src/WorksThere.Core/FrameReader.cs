using System.ComponentModel;

namespace WorksThere.Core;

/// <summary>Gets single pictures out of a video, to look at while trimming or comparing.</summary>
public static class FrameReader
{
    /// <summary>Draws how loud a part of a sound is, as a PNG without a background. Null if it can't be read.</summary>
    public static byte[]? ReadLoudness(string path, TimeSpan start, TimeSpan length, uint width, uint height, CancellationToken cancel = default)
    {
        var file = Path.GetTempFileName();
        try
        {
            if (VideoTool.Read(path, cancel) is not { AudioCodec: not null } sound)
                return null;
            var (worked, _) = VideoTool.Run(
            [
                "-y", "-ss", VideoConverter.Exact(start.TotalSeconds), "-t", VideoConverter.Exact(length.TotalSeconds), .. VideoTool.Input(path),
                "-filter_complex", $"[0:{sound.AudioStream}]aformat=channel_layouts=mono,showwavespic=s={width}x{height}:colors=0x2E9C86:scale=sqrt",
                "-frames:v", "1", "-c:v", "png", "-f", "image2pipe", file,
            ], cancel);
            return worked && new FileInfo(file).Length > 0 ? File.ReadAllBytes(file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return null;
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Returns a JPG or, for comparing, a PNG. Null if there is no picture there.</summary>
    /// <param name="width">Widest picture to make, or null for full size.</param>
    /// <param name="quick">Takes the nearest picture that is fast to get instead of the exact one.</param>
    /// <param name="turn">Turns the picture. The width is the one before that.</param>
    public static byte[]? Read(
        string path, TimeSpan time, uint? width, bool quick = false, bool exactColors = false, Turn turn = Turn.None, CancellationToken cancel = default)
    {
        var file = Path.GetTempFileName();
        try
        {
            var isHdr = VideoTool.Read(path, cancel)?.IsHdr ?? false;
            string[] seek = quick ? ["-noaccurate_seek"] : [];
            var scale = width is null ? "scale=iw*sar:ih" : $"scale='min({width},iw*sar)':ow/dar";
            var (worked, _) = VideoTool.Run(
            [
                "-y", .. seek, "-ss", VideoConverter.Exact(Math.Max(0, time.TotalSeconds)), .. VideoTool.Input(path),
                "-map", "0:V:0", "-frames:v", "1", "-vf", $"{VideoConverter.Upright(isHdr)}{scale},{turn.Filter()}setsar=1",
                .. exactColors ? ["-c:v", "png"] : (string[])["-c:v", "mjpeg", "-q:v", "3"], "-f", "image2pipe", file,
            ], cancel);
            return worked && new FileInfo(file).Length > 0 ? File.ReadAllBytes(file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return null;
        }
        finally
        {
            File.Delete(file);
        }
    }
}
