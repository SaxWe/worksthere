using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace WorksThere.App;

/// <summary>
/// Keeps WorksThere to one window. File Explorer starts the app once for every selected
/// photo, so later copies hand their photos to the first one and close. This uses a named
/// pipe, which stays on this PC and is open only to the same Windows user.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const byte Confirmed = 1;

    private readonly string _name;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private readonly List<string[]> _early = [];
    private Mutex? _mutex;
    private Action<string[]>? _received;

    public SingleInstance(string name = "WorksThere") => _name = $"{name}-{Environment.UserName}";

    /// <summary>
    /// Returns true if this copy should open a window, or false if another copy took the paths.
    /// </summary>
    public bool Start(string[] paths)
    {
        paths = [.. paths.Select(Path.GetFullPath)];
        try
        {
            _mutex = new Mutex(false, _name, out var isFirst);
            if (!isFirst)
                return !HandOver(paths);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return true; // A window of its own is better than no window.
        }

        _ = Task.Run(ListenAsync);
        return true;
    }

    /// <summary>Says what to do with paths from other copies, including any that came before now.</summary>
    public void OnReceived(Action<string[]> action)
    {
        List<string[]> early;
        lock (_lock)
        {
            _received = action;
            early = [.. _early];
            _early.Clear();
        }
        early.ForEach(action);
    }

    private bool HandOver(string[] paths)
    {
        if (OperatingSystem.IsWindows())
            AllowSetForegroundWindow(-1); // Lets the open window come to the front.

        // Many copies can start at once, so try again until the first one confirms.
        var giveUp = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < giveUp)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
                pipe.Connect(1_000);
                pipe.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(paths, PlainJson.Default.StringArray) + "\n"));
                if (pipe.ReadByte() == Confirmed)
                    return true;
            }
            catch (Exception e) when (e is TimeoutException or IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            Thread.Sleep(20);
        }
        return false;
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_name, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                if (await reader.ReadLineAsync(_stop.Token) is { } line
                    && JsonSerializer.Deserialize(line, PlainJson.Default.StringArray) is { } paths)
                {
                    Deliver(paths);
                    pipe.WriteByte(Confirmed);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                await Task.Delay(50); // A copy that closed halfway. Keep listening.
            }
        }
    }

    private void Deliver(string[] paths)
    {
        Action<string[]>? received;
        lock (_lock)
        {
            received = _received;
            if (received is null)
                _early.Add(paths);
        }
        received?.Invoke(paths);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _mutex?.Dispose();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
