using System.Runtime.InteropServices;
#pragma warning disable
void Say(string s) { Console.WriteLine(s); Console.Out.Flush(); }
void Run()
{
    var file = Path.GetTempFileName();
    dynamic files = Activator.CreateInstance(Type.GetTypeFromProgID("Scripting.FileSystemObject", true)!)!;
    Say("made");
    Say("exists " + files.FileExists(file));
    dynamic text = files.CreateTextFile(file, true); Say("positional"); text.Close();
    text = files.CreateTextFile(FileName: file, Overwrite: true); Say("named");
    text.Write("It works"); text.Close(); Say("written");
    dynamic words = Activator.CreateInstance(Type.GetTypeFromProgID("Scripting.Dictionary", true)!)!;
    words.CompareMode = 1; Say("set");
    words.Add("Word", 1); Say("add");
    Say("get " + (words.CompareMode == 1 && words.Count == 1));
    Say("exists " + words.Exists("WORD"));
    Marshal.FinalReleaseComObject(words); Marshal.FinalReleaseComObject(files); Say("released");
}
if (args.Length > 0) { var t = new Thread(Run); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); } else Run();
Say("ALL DONE");
