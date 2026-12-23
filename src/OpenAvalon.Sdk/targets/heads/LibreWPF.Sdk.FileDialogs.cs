// OpenFileDialog, SaveFileDialog and OpenFolderDialog on phones and in a page, compiled with the entry points: what the iOS,
// Android and browser pickers (LibreWPF.Sdk.FileDialogs.iOS.cs, LibreWPF.Sdk.FileDialogs.Android.cs,
// OpenAvalon.FileDialogs.Browser.cs) have in common.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProGPU.Wpf.Interop;

namespace LibreWPF.Hosting;

internal static partial class LibreWpfFileDialogs
{
    private static bool s_registered;

    // Called once WPF is loaded, before Application.Run.
    internal static void EnsureRegistered()
    {
        if (s_registered ||
            !PortableWpfServiceRegistry.TryGetFileDialogService(PortableWpfServiceKey.PresentationFramework, out var service)) return;
        service.RegisterResult(Show);
        s_registered = true;
    }

    // ShowDialog blocks its caller, as on the desktop. Null: the user has cancelled.
    private static partial PortableFileDialogResult? Show(PortableFileDialogRequest request);

    // The extensions of the filter ("Text|*.txt;*.md|All|*.*"), without the dot. The pickers have no list of filters to choose
    // from, so they offer the files of all of them. Null when one of these is for any file.
    internal static List<string>? ReadExtensions(string filter)
    {
        string[] parts = filter.Split('|');
        var extensions = new List<string>();
        for (int i = 1; i < parts.Length; i += 2)
        {
            foreach (string part in parts[i].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string extension = part[(part.LastIndexOf('.') + 1)..];
                if (!part.StartsWith("*.", StringComparison.Ordinal) || extension.Length == 0 || extension.AsSpan().ContainsAny('*', '?')) return null;
                if (!extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) extensions.Add(extension);
            }
        }
        return extensions.Count == 0 ? null : extensions;
    }

    // The name a new file is offered under. It gets its extension here, as the system creates the file under that name before
    // WPF could add one (FileDialog.AddExtension).
    internal static string GetSuggestedName(PortableFileDialogRequest request)
    {
        string name = SanitizeName(Path.GetFileName(request.SuggestedItemName));
        if (Path.HasExtension(name)) return name;
        string extension = request.DefaultExtension.TrimStart('.');
        if (extension.Length == 0)
        {
            // Of the selected filter (its index starts with 1), when that is for certain files.
            string[] parts = request.Filter.Split('|');
            int index = request.FilterIndex * 2 - 1;
            if (index > 0 && index < parts.Length && ReadExtensions("|" + parts[index]) is { } extensions) extension = extensions[0];
        }
        return extension.Length == 0 ? name : name + "." + extension;
    }

    // A name that stays in its folder: it may come from another app.
    internal static string SanitizeName(string? name)
    {
        name = (name ?? string.Empty).Replace('/', '_').Replace('\\', '_').Replace('\0', '_').Trim();
        return name is "" or "." or ".." ? "Untitled" : name;
    }
}
