using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace XsgApp;

/// <summary>
/// File dialogs with ordinary WPF code: opens a text file and adds a line to it, saves a new one, or picks a folder, and logs
/// the paths and what was read (XSG_FILE=open, openmany, save or folder).
/// </summary>
internal static class FileProbe
{
    internal static void Start(Window owner, string mode)
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try { Run(owner, mode); }
            catch (Exception e) { Log(e.GetType().Name + ": " + e.Message); }
        };
        timer.Start();
    }

    private static void Run(Window owner, string mode)
    {
        const string filter = "Text|*.txt";
        switch (mode)
        {
            case "folder":
                var folder = new OpenFolderDialog();
                Log("folder " + folder.ShowDialog(owner) + " " + folder.FolderName);
                if (Directory.Exists(folder.FolderName)) Log("entries " + Directory.GetFileSystemEntries(folder.FolderName).Length);
                break;
            case "save":
                var save = new SaveFileDialog { Filter = filter, FileName = "xsg-note" };
                Log("save " + save.ShowDialog(owner) + " " + save.FileName);
                if (save.FileName != "xsg-note") File.WriteAllText(save.FileName, "Saved by XSG\n");
                break;
            default:
                var open = new OpenFileDialog { Filter = filter, Multiselect = mode == "openmany" };
                Log("open " + open.ShowDialog(owner) + " " + string.Join(" | ", open.FileNames));
                foreach (string file in open.FileNames)
                {
                    Log("text " + File.ReadAllText(file).Replace("\n", "\\n"));
                    File.AppendAllText(file, "Edited by XSG\n");
                }
                break;
        }
        Log("done");
    }

    private static void Log(string message) => Console.WriteLine("[Xsg] file: " + message);
}
