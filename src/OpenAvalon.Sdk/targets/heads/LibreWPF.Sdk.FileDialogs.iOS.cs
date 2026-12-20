// File dialogs on iOS: the system's document picker. Documents are opened where they are, and the app keeps its access to
// them until it ends, so that the paths work as on the desktop: reading, and saving to the same path later.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Foundation;
using ProGPU.Wpf.Interop;
using UIKit;
using UniformTypeIdentifiers;

namespace LibreWPF.Hosting;

internal static partial class LibreWpfFileDialogs
{
    // The documents and folders the app has been given access to. iOS counts each start, so one for each path.
    private static readonly Dictionary<string, NSUrl> s_access = new();

    private static partial PortableFileDialogResult? Show(PortableFileDialogRequest request)
    {
        if (!NSThread.IsMain) throw new InvalidOperationException("A file dialog can be shown only on the main thread of the app.");
        if (FindPresenter() is not { } presenter) return null;

        string? temporary = null;
        UIDocumentPickerViewController picker;
        if (request.Kind == "SaveFile")
        {
            // iOS has no dialog that only asks for a place: it puts an existing file there. That is an empty one, which the app
            // writes to when the dialog has closed.
            temporary = Path.Combine(Path.GetTempPath(), "librewpf-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            string file = Path.Combine(temporary, GetSuggestedName(request));
            File.WriteAllBytes(file, []);
            picker = new UIDocumentPickerViewController([NSUrl.FromFilename(file)], asCopy: true);
        }
        else
        {
            UTType[] types = request.Kind == "PickFolder" ? [UTTypes.Folder] : GetTypes(request.Filter);
            picker = new UIDocumentPickerViewController(types, asCopy: false) { AllowsMultipleSelection = request.AllowMultipleSelection };
        }

        using var selection = new Selection();
        try
        {
            string directory = request.InitialDirectory.Length > 0 ? request.InitialDirectory : request.DefaultDirectory;
            if (directory.Length > 0 && Directory.Exists(directory)) picker.DirectoryUrl = NSUrl.CreateFileUrl(directory, true, null);
            picker.Delegate = selection;
            presenter.PresentViewController(picker, true, () => selection.IsPresented = true);
            LibreWpfSurfaceHost.RunDialog(picker, () => !selection.IsDone(picker));
            if (selection.Urls is not { Length: > 0 } urls) return null;

            foreach (NSUrl url in urls) Access(url);
            if (request.Kind == "OpenFile") Download(urls);
            return new PortableFileDialogResult(urls.Select(static url => url.Path!).ToArray());
        }
        finally
        {
            picker.Delegate = null!;
            picker.Dispose();
            if (temporary != null) Directory.Delete(temporary, true);
        }
    }

    private static UTType[] GetTypes(string filter)
    {
        UTType[]? types = ReadExtensions(filter)?.Select(static extension => UTType.CreateFromExtension(extension)).OfType<UTType>().ToArray();
        return types is { Length: > 0 } ? types : [UTTypes.Data];
    }

    private static void Access(NSUrl url)
    {
        if (s_access.ContainsKey(url.Path!) || !url.StartAccessingSecurityScopedResource()) return;
        s_access.Add(url.Path!, url);
    }

    // A document of iCloud Drive or of another provider may not be on the device yet: a coordinated read brings it here. Not on
    // the main thread, which keeps drawing meanwhile.
    private static void Download(NSUrl[] urls)
    {
        int isDone = 0;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                foreach (NSUrl url in urls)
                {
                    using var coordinator = new NSFileCoordinator();
                    coordinator.CoordinateRead(url, 0, out NSError? error, static _ => { });
                    // The app gets the error when it opens the file.
                    if (error != null) Console.Error.WriteLine("[LibreWPF] document: " + error.LocalizedDescription);
                }
            }
            finally
            {
                Volatile.Write(ref isDone, 1);
            }
        });
        LibreWpfSurfaceHost.RunDialog(urls, () => Volatile.Read(ref isDone) == 0);
    }

    // The scene the user works in, and what it already presents on top of WPF.
    internal static UIViewController? FindPresenter()
    {
        UIWindow[] windows = UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>()
            .Where(static scene => scene.ActivationState is UISceneActivationState.ForegroundActive or UISceneActivationState.ForegroundInactive)
            .OrderBy(static scene => scene.ActivationState == UISceneActivationState.ForegroundActive ? 0 : 1)
            .SelectMany(static scene => scene.Windows).ToArray();
        UIViewController? controller = windows.Where(static window => window.RootViewController is LibreWpfViewController)
            .OrderByDescending(static window => LibreWpfScenes.GetOrder((LibreWpfViewController)window.RootViewController!)).FirstOrDefault()?.RootViewController;
        while (controller?.PresentedViewController is { IsBeingDismissed: false } presented) controller = presented;
        return controller;
    }

    private sealed class Selection : UIDocumentPickerDelegate
    {
        private bool _isDone;
        private DateTime _gone;

        internal NSUrl[]? Urls { get; private set; }

        internal bool IsPresented { get; set; }

        // Also when the picker has gone without a word, as with the scene that showed it.
        internal bool IsDone(UIViewController picker)
        {
            if (_isDone) return true;
            if (!IsPresented || picker.PresentingViewController != null) _gone = default;
            else if (_gone == default) _gone = DateTime.UtcNow;
            else if (DateTime.UtcNow - _gone > TimeSpan.FromSeconds(1)) _isDone = true;
            return _isDone;
        }

        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            Urls = urls;
            _isDone = true;
        }

        public override void WasCancelled(UIDocumentPickerViewController controller) => _isDone = true;
    }
}
