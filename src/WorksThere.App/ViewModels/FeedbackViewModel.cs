using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WorksThere.App.ViewModels;

/// <summary>What the feedback page needs from the window.</summary>
public interface IFeedbackWindow
{
    /// <summary>The app's main screen as a picture. Nothing else on the PC's screen is in it.</summary>
    Bitmap? TakePicture();

    /// <summary>Asks for a picture file. Null if none was picked.</summary>
    Task<Stream?> ChoosePictureAsync();

    /// <summary>Says whether it's on the clipboard now.</summary>
    Task<bool> CopyAsync(Bitmap picture);

    /// <summary>Says whether it's on the clipboard now.</summary>
    Task<bool> CopyAsync(string text);
}

/// <summary>
/// Opens an email in the person's own email program. The app itself sends nothing. A link can't put a picture in an
/// email, so the screenshot is copied for them to paste, which also works for email in a browser.
/// </summary>
public sealed partial class FeedbackViewModel(string version) : ObservableObject
{
    public const string SupportAddress = "saxwesupport@proton.me";

    // Enough to read every word, and small enough for any email.
    private const int WidestPicture = 2560;

    private bool _isChosen;

    public IFeedbackWindow? Window { get; set; }

    /// <summary>Replaced by the tests, so they don't open a real email.</summary>
    public Func<string, bool> OpenLink { get; set; } = Links.Open;

    public string Address => SupportAddress;
    public string BrowserNote => $"Write to {SupportAddress} and mention that you have {version.Replace("Version", "version")}.";

    [ObservableProperty]
    public partial bool AddsScreenshot { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PictureNote))]
    [NotifyCanExecuteChangedFor(nameof(CopyScreenshotCommand))]
    public partial Bitmap? Screenshot { get; private set; }

    public bool IsChosen => _isChosen;

    public string PictureNote => _isChosen
        ? "This is the picture you chose."
        : "This is WorksThere's main screen. File names and folders in your list can be read in it.";

    /// <summary>What just happened, in full sentences.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    /// <summary>Called when the page opens. Files or colors can have changed since the last time.</summary>
    public void Refresh()
    {
        Status = null;
        if (AddsScreenshot && !_isChosen)
            UseWindow();
    }

    partial void OnAddsScreenshotChanged(bool value)
    {
        Status = null;
        if (value)
            UseWindow();
        else
            Show(null, isChosen: false);
    }

    [RelayCommand]
    private void UseWindow() => Show(Window?.TakePicture(), isChosen: false);

    private void Show(Bitmap? picture, bool isChosen)
    {
        _isChosen = isChosen;
        Screenshot = picture;
        OnPropertyChanged(nameof(IsChosen));
        OnPropertyChanged(nameof(PictureNote));
    }

    [RelayCommand]
    private async Task ChoosePictureAsync()
    {
        if (Window is null)
            return;
        Status = null;
        try
        {
            if (await Window.ChoosePictureAsync() is not { } file)
                return;
            await using (file)
            {
                var picture = await Task.Run(() => Read(file));
                if (AddsScreenshot)
                    Show(picture, isChosen: true);
            }
        }
        catch (Exception)
        {
            // A damaged file, one that isn't a picture, or one that can't be read.
            Status = "That picture couldn't be opened. Try a PNG or JPG.";
        }
    }

    private static Bitmap Read(Stream file)
    {
        var picture = new Bitmap(file);
        if (picture.PixelSize.Width <= WidestPicture)
            return picture;
        using (picture)
            return picture.CreateScaledBitmap(new(WidestPicture, Math.Max(1, (int)((long)picture.PixelSize.Height * WidestPicture / picture.PixelSize.Width))));
    }

    /// <summary>The email as a link, with everything filled in that it says on the page.</summary>
    public string EmailLink
    {
        get
        {
            var paste = Screenshot is null ? "" : "[Click here, press Ctrl+V to add the screenshot, and delete this line]\r\n\r\n";
            var text = $"\r\n\r\n\r\n{paste}WorksThere {version.Replace("Version", "version")}";
            return $"mailto:{SupportAddress}?subject={Uri.EscapeDataString("WorksThere feedback")}&body={Uri.EscapeDataString(text)}";
        }
    }

    [RelayCommand]
    private async Task WriteEmailAsync()
    {
        var isCopied = Screenshot is { } picture && Window is not null && await Window.CopyAsync(picture);
        if (!OpenLink(EmailLink))
            Status = "Windows couldn't open an email app. Write to the address below instead.";
        else if (isCopied)
            Status = "Your email is opening. Click in it and press Ctrl+V to add the screenshot. If nothing opens, write to the address below.";
        else if (Screenshot is not null)
            Status = "Your email is opening, but the screenshot couldn't be copied. Press Copy Screenshot, then Ctrl+V in the email.";
        else
            Status = "Your email is opening. If nothing opens, write to the address below.";
    }

    [RelayCommand]
    private async Task CopyAddressAsync() =>
        Status = Window is not null && await Window.CopyAsync(SupportAddress)
            ? "The address is copied."
            : NotCopied;

    [RelayCommand(CanExecute = nameof(HasScreenshot))]
    private async Task CopyScreenshotAsync() =>
        Status = Screenshot is { } picture && Window is not null && await Window.CopyAsync(picture)
            ? "The screenshot is copied. Press Ctrl+V in your email to add it."
            : NotCopied;

    private bool HasScreenshot => Screenshot is not null;

    private const string NotCopied = "Another program is using the clipboard. Try again in a moment.";
}
