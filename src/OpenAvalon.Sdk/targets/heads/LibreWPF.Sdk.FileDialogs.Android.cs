// File dialogs on Android: the system's document picker. Android gives an app documents (content:// URIs), not files, and a WPF
// app expects a path. It gets the path of a copy of its own; what it writes there goes back to the document as soon as it
// has closed the file.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Webkit;
using ProGPU.Wpf.Interop;
using AndroidUri = Android.Net.Uri;

namespace LibreWPF.Hosting;

internal static partial class LibreWpfFileDialogs
{
    internal const int RequestCode = 0x4C57; // "LW"; an app that starts activities for a result itself uses other ones

    private const string Tag = "LibreWPF";
    // The dialog that is open. Static, as Android may recreate the activity while its picker is in front.
    private static Selection? s_selection;
    // The documents of this run, by URI: one that is opened again keeps its path.
    private static readonly Dictionary<string, Document> s_documents = new();
    private static string? s_root;

    private static partial PortableFileDialogResult? Show(PortableFileDialogRequest request)
    {
        if (Looper.MyLooper() != Looper.MainLooper) throw new InvalidOperationException("A file dialog can be shown only on the main thread of the app.");
        bool isFolder = request.Kind == "PickFolder", isSave = request.Kind == "SaveFile";
        if (isFolder && !CanUseFolders())
            throw new PlatformNotSupportedException(
                "Android gives an app no path to a folder the user picks, unless the app has access to all files (MANAGE_EXTERNAL_STORAGE).");
        if (s_selection != null || LibreWpfSurfaceActivity.Front is not { } activity) return null;

        string name = GetSuggestedName(request);
        var intent = new Intent(isFolder ? Intent.ActionOpenDocumentTree : isSave ? Intent.ActionCreateDocument : Intent.ActionOpenDocument);
        if (!isFolder)
        {
            intent.AddCategory(Intent.CategoryOpenable);
            if (isSave)
            {
                // A type that does not belong to the extension would add another extension.
                intent.SetType(GetMimeType(Path.GetExtension(name).TrimStart('.')) ?? "application/octet-stream");
                intent.PutExtra(Intent.ExtraTitle, name);
            }
            else
            {
                string?[]? types = ReadExtensions(request.Filter)?.Select(GetMimeType).Distinct().ToArray();
                // Android knows documents by their type: a filter it has no type for cannot be applied.
                if (types == null || types.Contains(null)) types = null;
                intent.SetType(types is { Length: 1 } ? types[0] : "*/*");
                if (types is { Length: > 1 }) intent.PutExtra(Intent.ExtraMimeTypes, types!);
                intent.PutExtra(Intent.ExtraAllowMultiple, request.AllowMultipleSelection);
            }
        }

        Selection selection = s_selection = new Selection(isFolder, isSave);
        try
        {
            activity.StartActivityForResult(intent, RequestCode);
            LibreWpfSurfaceHost.RunDialog(selection, () => !selection.IsDone);
        }
        catch (ActivityNotFoundException e)
        {
            Android.Util.Log.Error(Tag, "This device has no document picker: " + e.Message);
            return null;
        }
        finally
        {
            s_selection = null;
        }
        if (selection.Failure != null) throw new IOException("The document could not be read: " + selection.Failure.Message, selection.Failure);
        return selection.Paths.Count == 0 ? null : new PortableFileDialogResult(selection.Paths.ToArray());
    }

    // From the activity, before it is in front again.
    internal static void OnResult(Result result, Intent? data)
    {
        if (s_selection is not { } selection) return;
        var uris = new List<AndroidUri>();
        if (result == Result.Ok && data != null)
        {
            if (data.ClipData is { } clip)
                for (int i = 0; i < clip.ItemCount; i++)
                    if (clip.GetItemAt(i)?.Uri is { } item) uris.Add(item);
            if (uris.Count == 0 && data.Data is { } uri) uris.Add(uri);
        }
        // A document may come from the network: copy it on another thread, while WPF keeps drawing.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                foreach (AndroidUri uri in uris) selection.Paths.Add(selection.IsFolder ? GetFolder(uri) : Open(uri, selection.IsSave));
            }
            catch (Exception e)
            {
                selection.Failure = e;
            }
            new Handler(Looper.MainLooper!).Post(() =>
            {
                selection.IsDone = true;
                LibreWpfSurfaceHost.PumpDispatcher();
            });
        });
    }

    /// <summary>Writes back what the observers have not seen yet: the process is about to end.</summary>
    internal static void Flush()
    {
        Document[] documents;
        lock (s_documents) documents = s_documents.Values.ToArray();
        foreach (Document document in documents) document.WriteBack();
    }

    private static string? GetMimeType(string extension) =>
        extension.Length == 0 ? null : MimeTypeMap.Singleton!.GetMimeTypeFromExtension(extension.ToLowerInvariant());

    private static bool CanUseFolders() => OperatingSystem.IsAndroidVersionAtLeast(30)
        ? Android.OS.Environment.IsExternalStorageManager
        : Application.Context.CheckSelfPermission(Android.Manifest.Permission.WriteExternalStorage) == Android.Content.PM.Permission.Granted;

    // "primary:Documents/Work" of the device's own storage provider, "1A2B-3C4D:Work" on a card.
    private static string GetFolder(AndroidUri tree)
    {
        string id = DocumentsContract.GetTreeDocumentId(tree) ?? string.Empty;
        int colon = id.IndexOf(':');
        if (tree.Authority != "com.android.externalstorage.documents" || colon < 0)
            throw new PlatformNotSupportedException("This folder is not on the storage of the device: it has no path.");
        string volume = id[..colon] == "primary" ? Android.OS.Environment.ExternalStorageDirectory!.AbsolutePath : "/storage/" + id[..colon];
        return Path.Combine(volume, id[(colon + 1)..]).TrimEnd('/');
    }

    private static string Open(AndroidUri uri, bool isSave)
    {
        Document? document;
        lock (s_documents)
        {
            if (!s_documents.TryGetValue(uri.ToString()!, out document))
            {
                if (s_root == null)
                {
                    // Not the cache folder, which Android may empty while the app runs. The copies are of no use in another run: the
                    // access to their documents has ended with this one.
                    string root = Path.Combine(Application.Context.NoBackupFilesDir!.AbsolutePath, "librewpf-documents");
                    if (Directory.Exists(root)) Directory.Delete(root, true);
                    s_root = root;
                }
                document = new Document(uri, Path.Combine(s_root, (s_documents.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                s_documents.Add(uri.ToString()!, document);
            }
        }
        document.Read(isSave);
        return document.FilePath;
    }

    private sealed class Selection(bool isFolder, bool isSave)
    {
        internal bool IsFolder => isFolder;
        internal bool IsSave => isSave;
        internal List<string> Paths { get; } = [];
        internal Exception? Failure { get; set; }
        internal bool IsDone { get; set; }
    }

    /// <summary>A document and the app's copy of it, in a folder of its own, so that the copy has the document's name.</summary>
    private sealed class Document
    {
        private readonly AndroidUri _uri;
        private readonly string _folder;
        private readonly object _lock = new();
        private Observer? _observer;
        // The copy as it was when it was the same as the document.
        private (string Path, long Length, DateTime Written) _same;

        internal Document(AndroidUri uri, string folder)
        {
            _uri = uri;
            _folder = folder;
            (string? name, IsReadOnly) = Query();
            Directory.CreateDirectory(folder);
            FilePath = Path.Combine(folder, SanitizeName(name ?? uri.LastPathSegment));
        }

        internal string FilePath { get; }

        private bool IsReadOnly { get; }

        private static ContentResolver Resolver => Application.Context.ContentResolver!;

        internal void Read(bool isSave)
        {
            lock (_lock)
            {
                // Written by the app a moment ago, and not in the document yet.
                WriteBack();
                if (File.Exists(FilePath)) File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                using (Stream input = Resolver.OpenInputStream(_uri) ?? throw new FileNotFoundException("The content provider returned no stream.", _uri.ToString()))
                using (FileStream output = File.Create(FilePath))
                    input.CopyTo(output);
                // So that the app sees, as on the desktop, that it cannot write to it.
                if (IsReadOnly && !isSave) File.SetUnixFileMode(FilePath, UnixFileMode.UserRead);
                _same = GetState(FilePath);
                if (_observer != null) return;
                _observer = new Observer(this, _folder);
                _observer.StartWatching();
            }
        }

        internal void WriteBack()
        {
            lock (_lock)
            {
                if (_observer == null) return;
                // WPF adds an extension to a name the user has given without one, after the dialog has closed.
                string path = FilePath;
                if (!Path.HasExtension(path) && Directory.GetFiles(_folder, Path.GetFileName(path) + ".*") is { Length: > 0 } named) path = named[0];
                // Missing: the app replaces the file, and its new one will come; or it has deleted its copy, which is not the document.
                if (!File.Exists(path)) return;
                var state = GetState(path);
                if (state == _same) return;
                try
                {
                    using (FileStream input = File.OpenRead(path))
                    using (Stream output = OpenForWriting())
                        input.CopyTo(output);
                    _same = state;
                }
                catch (Exception e)
                {
                    Android.Util.Log.Error(Tag, $"'{Path.GetFileName(path)}' could not be written to its document: {e}");
                }
            }
        }

        private Stream OpenForWriting()
        {
            // "w" alone keeps the end of a longer document with some providers; others do not know "wt".
            try
            {
                if (Resolver.OpenOutputStream(_uri, "wt") is { } stream) return stream;
            }
            catch (Java.Lang.IllegalArgumentException) { }
            catch (Java.Lang.UnsupportedOperationException) { }
            return Resolver.OpenOutputStream(_uri, "rwt") ?? throw new IOException("The content provider returned no stream.");
        }

        private static (string, long, DateTime) GetState(string path)
        {
            var info = new FileInfo(path);
            return (path, info.Length, info.LastWriteTimeUtc);
        }

        private (string? Name, bool IsReadOnly) Query()
        {
            using Android.Database.ICursor? cursor = Resolver.Query(_uri,
                [IOpenableColumns.DisplayName, DocumentsContract.Document.ColumnFlags], null, null, null);
            if (cursor == null || !cursor.MoveToFirst()) return (null, false);
            int name = cursor.GetColumnIndex(IOpenableColumns.DisplayName), flags = cursor.GetColumnIndex(DocumentsContract.Document.ColumnFlags);
            return (name < 0 ? null : cursor.GetString(name),
                flags >= 0 && !cursor.IsNull(flags) && (cursor.GetInt(flags) & (int)DocumentContractFlags.SupportsWrite) == 0);
        }
    }

    // Android calls it on a thread of its own when the app has closed a file it wrote, or has put a new one in its place.
#pragma warning disable CA1422, CS0618 // The constructor for a File needs Android 10.
    private sealed class Observer(Document document, string folder) : FileObserver(folder, FileObserverEvents.CloseWrite | FileObserverEvents.MovedTo)
#pragma warning restore CA1422, CS0618
    {
        public override void OnEvent(FileObserverEvents e, string? path) => document.WriteBack();
    }
}
