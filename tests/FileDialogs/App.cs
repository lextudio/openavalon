using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace FileDialogs;

/// <summary>Opens each kind of file dialog in a page, uses what it gives as any WPF application does, and looks at the disk.</summary>
public sealed partial class App : Application
{
    private int _failures;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new Window { Title = "FileDialogs", Content = new TextBlock { Text = "File dialogs", Margin = new Thickness(24) } };
        window.ContentRendered += async (_, _) =>
        {
            try
            {
                await JSHost.ImportAsync("disk", "../disk.js");
                await Run();
            }
            catch (Exception exception)
            {
                Check(false, exception.ToString());
            }
            Console.WriteLine(_failures == 0 ? "FILEDIALOGS ALL PASSED" : $"FILEDIALOGS {_failures} FAILED");
        };
        window.Show();
    }

    private void Check(bool condition, string what)
    {
        Console.WriteLine($"FILEDIALOGS {(condition ? "PASS" : "FAIL")} {what}");
        if (!condition) _failures++;
    }

    // Longer than a change takes to get to the disk: it has to keep still for half a second first.
    private static Task Settle() => Task.Delay(2500);

    private async Task Run()
    {
        await Format();
        await Write("notes.txt", "one");
        await Write("other.md", "two");

        var open = new OpenFileDialog { Filter = "All|*.*|Text|*.txt;*.md", FilterIndex = 2 };
        Choose(null);
        Check(open.ShowDialog() == false, "a cancelled dialog gives false");

        Choose("notes.txt");
        Check(open.ShowDialog() == true && File.ReadAllText(open.FileName) == "one" && Path.GetFileName(open.FileName) == "notes.txt", "an opened file has its name and its text");
        Check(LastRequest().Contains("\".txt\",\".md\""), "the picker offers the filter's files: " + LastRequest());
        string notes = open.FileName;
        File.WriteAllText(notes, "changed here");
        await Settle();
        Check(await Read("notes.txt") == "changed here", "what is written to the file gets to the disk");
        Check(open.ShowDialog() == true && open.FileName == notes, "the same file keeps its path");

        await Write("notes.txt", "changed outside");
        ComeBack();
        await Settle();
        Check(File.ReadAllText(notes) == "changed outside", "a change on the disk comes back");

        // In one go, so that neither side has seen the other's change.
        await Write("notes.txt", "outside again");
        File.WriteAllText(notes, "here again");
        await Settle();
        Check(await Read("notes.txt") == "outside again" && File.ReadAllText(notes) == "here again" && Signs().Contains("notes.txt"), "a file that changed on both sides is left alone, with a question");
        Click("Keep mine");
        await Settle();
        Check(await Read("notes.txt") == "here again" && Signs().Length == 0, "the answer is followed");

        Choose("notes.txt|other.md");
        var several = new OpenFileDialog { Multiselect = true };
        Check(several.ShowDialog() == true && several.FileNames.Length == 2 && File.ReadAllText(several.FileNames[1]) == "two", "several files");

        RefuseOnce("Choose…");
        Choose("other.md");
        Check(new OpenFileDialog().ShowDialog() == true, "where the browser wants a click, a button asks for it");
        RefuseOnce("Cancel");
        Check(new OpenFileDialog().ShowDialog() == false, "and can be cancelled");

        Choose("new.txt");
        var save = new SaveFileDialog { FileName = "new", DefaultExt = "txt", Filter = "Text|*.txt" };
        Check(save.ShowDialog() == true && !File.Exists(save.FileName), "a new file is not there before it is written");
        Check(LastRequest().Contains("\"suggestedName\":\"new.txt\""), "the picker suggests its name: " + LastRequest());
        File.WriteAllText(save.FileName, "saved");
        await Settle();
        Check(await Read("new.txt") == "saved", "a saved file is on the disk");

        Choose("plain");
        save = new SaveFileDialog { DefaultExt = "txt", Filter = "Text|*.txt" };
        Check(save.ShowDialog() == true, "a name without an extension: " + save.FileName);
        File.WriteAllText(save.FileName, "plain text");
        await Settle();
        Check(await Read("plain") == "plain text", "is written to the file that was chosen");

        await Write("work/a.txt", "a");
        await Write("work/sub/b.txt", "b");
        await Write("work/sub/deep/c.txt", "c");
        Choose("work");
        var folder = new OpenFolderDialog();
        Check(folder.ShowDialog() == true && Path.GetFileName(folder.FolderName) == "work", "a folder has its name");
        string work = folder.FolderName;
        Check(Directory.GetFiles(work, "*", SearchOption.AllDirectories).Length == 3 && File.ReadAllText(Path.Combine(work, "sub/deep/c.txt")) == "c", "and its files");
        File.WriteAllText(Path.Combine(work, "a.txt"), "a2");
        Directory.CreateDirectory(Path.Combine(work, "new"));
        File.WriteAllText(Path.Combine(work, "new/d.txt"), "d");
        Directory.Delete(Path.Combine(work, "sub/deep"), true);
        await Settle();
        Check(await Read("work/a.txt") == "a2" && await Read("work/new/d.txt") == "d" && await Read("work/sub/deep/c.txt") == null && await Read("work/sub/b.txt") == "b",
            "changed, new and deleted files get to the disk, the others stay");
        await Write("work/e.txt", "e");
        await Remove("work/sub/b.txt");
        ComeBack();
        await Settle();
        Check(File.Exists(Path.Combine(work, "e.txt")) && !File.Exists(Path.Combine(work, "sub/b.txt")), "new and deleted files on the disk come back");

        Choose("work/a.txt");
        open = new OpenFileDialog();
        Check(open.ShowDialog() == true && open.FileName == Path.Combine(work, "a.txt"), "a file of an open folder has its path there: " + open.FileName);

        for (int i = 0; i < 12; i++) await Write($"many/{i}.txt", "x");
        Choose("many");
        Check(folder.ShowDialog() == true, "a second folder");
        foreach (string file in Directory.GetFiles(folder.FolderName)) File.Delete(file);
        await Settle();
        Check(await Read("many/0.txt") == "x" && Signs().Contains("12 files"), "many deleted files are asked about first");
        Click("Bring them back");
        await Settle();
        Check(Directory.GetFiles(folder.FolderName).Length == 12 && Signs().Length == 0, "and can be brought back");
    }

    [JSImport("format", "disk")] private static partial Task Format();
    [JSImport("choose", "disk")] private static partial void Choose(string? paths);
    [JSImport("refuseOnce", "disk")] private static partial void RefuseOnce(string label);
    [JSImport("lastRequest", "disk")] private static partial string LastRequest();
    [JSImport("click", "disk")] private static partial void Click(string label);
    [JSImport("write", "disk")] private static partial Task Write(string path, string text);
    [JSImport("read", "disk")] private static partial Task<string?> Read(string path);
    [JSImport("remove", "disk")] private static partial Task Remove(string path);
    [JSImport("comeBack", "disk")] private static partial void ComeBack();
    [JSImport("signs", "disk")] private static partial string Signs();
}
