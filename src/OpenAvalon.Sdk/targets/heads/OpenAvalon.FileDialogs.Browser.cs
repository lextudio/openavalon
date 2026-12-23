// File dialogs in a page: the browser's own pickers, in Chrome and Edge. browser/openavalon-files.js shows them, gives the
// application the path of a copy in the page's file system, and keeps the copy and the file on the computer the same.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using ProGPU.Wpf.Interop;

namespace LibreWPF.Hosting;

internal static partial class LibreWpfFileDialogs
{
    private static bool s_isOpen;

    private static partial PortableFileDialogResult? Show(PortableFileDialogRequest request)
    {
        string whyNot = WhyNot(request.Kind);
        if (whyNot.Length > 0) throw new PlatformNotSupportedException(whyNot);
        // Throws where the page cannot wait for an answer, before there is a picker on the screen.
        LibreWpfSurfaceHost.RunDialog(request, static () => false);
        if (s_isOpen) return null;

        s_isOpen = true;
        try
        {
            string folder = request.InitialDirectory.Length > 0 ? request.InitialDirectory : request.DefaultDirectory;
            string name = request.Kind == "SaveFile" ? GetSuggestedName(request) : string.Empty;
            // Before anything waits: the browser wants the user's click or key for a picker.
            Task<string> pick = Pick(request.Kind, request.Title, name, GetFilters(request), request.AllowMultipleSelection, folder);
            LibreWpfSurfaceHost.RunDialog(pick, () => !pick.IsCompleted);
            if (pick.Exception?.InnerException is { } e) throw new IOException("The files could not be read: " + e.Message, e);
            return pick.Result.Length == 0 ? null : new PortableFileDialogResult(pick.Result.Split('\0'));
        }
        finally
        {
            s_isOpen = false;
        }
    }

    // A line for each filter, the selected one first, as the picker starts with that one: "Text<tab>.txt .md". The picker has
    // an entry for all files itself, at the end, so there are no lines when that one is selected.
    private static string GetFilters(PortableFileDialogRequest request)
    {
        string[] parts = request.Filter.Split('|');
        var lines = new List<string>();
        int selected = Math.Max(1, request.FilterIndex) * 2 - 1;
        for (int i = 1; i < parts.Length; i += 2)
        {
            List<string>? extensions = ReadExtensions("|" + parts[i]);
            if (extensions == null && i == selected) return string.Empty;
            if (extensions == null) continue;
            string line = parts[i - 1].Replace('\t', ' ').Replace('\n', ' ') + "\t" + string.Join(' ', extensions.Select(e => "." + e));
            lines.Insert(i == selected ? 0 : lines.Count, line);
        }
        return string.Join('\n', lines);
    }

    [JSImport("whyNot", "openavalon-files")]
    private static partial string WhyNot(string kind);

    [JSImport("pick", "openavalon-files")]
    private static partial Task<string> Pick(string kind, string title, string name, string filters, bool multiple, string folder);
}
