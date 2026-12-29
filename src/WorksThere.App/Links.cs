using System.ComponentModel;
using System.Diagnostics;

namespace WorksThere.App;

/// <summary>Hands web pages and emails to the program that Windows uses for them.</summary>
public static class Links
{
    /// <summary>Says whether Windows could open the address. Only called when the person presses a button.</summary>
    public static bool Open(string address)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
