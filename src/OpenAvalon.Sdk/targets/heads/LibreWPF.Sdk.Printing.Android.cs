// PrintDialog on Android: what the application prints arrives as a PDF and is shown in the system's print screen, which previews it
// and lets the user choose printer, pages and copies, or save the PDF.
#nullable enable
using System;
using System.Threading;
using Android.Content;
using Android.OS;
using Android.Print;
using ProGPU.Wpf.Interop;

namespace LibreWPF.Hosting;

internal sealed class LibreWpfPrintService : IPortablePrintService
{
    internal static void EnsureRegistered() => PortableWpfServiceRegistry.PrintService ??= new LibreWpfPrintService();

    public bool IsAvailable =>
        Android.App.Application.Context.PackageManager?.HasSystemFeature(Android.Content.PM.PackageManager.FeaturePrinting) == true;

    public void Print(PortablePrintDocument document)
    {
        // The manager of an activity: the print screen belongs to its task.
        if (LibreWpfSurfaceActivity.Front is not { } activity) throw new InvalidOperationException("The application has no activity to print from.");
        activity.RunOnUiThread(() =>
        {
            if (activity.GetSystemService(Context.PrintService) is not PrintManager manager) return;
            // In thousandths of an inch.
            int width = (int)Math.Round(document.PageWidth * 1000 / 72), height = (int)Math.Round(document.PageHeight * 1000 / 72);
            using var attributes = new PrintAttributes.Builder();
            attributes.SetMediaSize(GetMediaSize(width, height))!
                .SetColorMode(document.IsGrayscale ? PrintColorMode.Monochrome : PrintColorMode.Color);
            manager.Print(document.JobName, new DocumentAdapter(document), attributes.Build());
        });
    }

    // Android knows its own sizes by name; the sizes in points are rounded, so a little off.
    private static PrintAttributes.MediaSize GetMediaSize(int width, int height)
    {
        int narrow = Math.Min(width, height), wide = Math.Max(width, height);
        PrintAttributes.MediaSize? known = null;
        foreach (PrintAttributes.MediaSize? size in new[]
        {
            PrintAttributes.MediaSize.IsoA4, PrintAttributes.MediaSize.NaLetter, PrintAttributes.MediaSize.NaLegal,
            PrintAttributes.MediaSize.IsoA5, PrintAttributes.MediaSize.IsoA3, PrintAttributes.MediaSize.NaTabloid,
        })
        {
            if (size != null && Math.Abs(size.WidthMils - narrow) < 20 && Math.Abs(size.HeightMils - wide) < 20) known = size;
        }
        known ??= new PrintAttributes.MediaSize("librewpf", "Custom", narrow, wide);
        return width > height ? known.AsLandscape()! : known.AsPortrait()!;
    }

    // Android asks for the document again for each paper and range of pages; it is always the whole finished one, from which
    // Android takes the pages.
    private sealed class DocumentAdapter(PortablePrintDocument document) : PrintDocumentAdapter
    {
        private bool _isLaidOut;

        public override void OnLayout(PrintAttributes? oldAttributes, PrintAttributes? newAttributes, CancellationSignal? cancellationSignal,
            LayoutResultCallback? callback, Bundle? extras)
        {
            string name = document.JobName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? document.JobName : document.JobName + ".pdf";
            using var info = new PrintDocumentInfo.Builder(name);
            info.SetContentType(PrintContentType.Document)!.SetPageCount(document.PageCount);
            callback?.OnLayoutFinished(info.Build(), !_isLaidOut);
            _isLaidOut = true;
        }

        public override void OnWrite(PageRange[]? pages, ParcelFileDescriptor? destination, CancellationSignal? cancellationSignal,
            WriteResultCallback? callback)
        {
            // The other end is a pipe that the print screen empties: not on the main thread.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    using (var stream = new ParcelFileDescriptor.AutoCloseOutputStream(destination)) stream.Write(document.Pdf);
                    Finish(() => callback?.OnWriteFinished([PageRange.AllPages!]));
                }
                catch (Java.IO.IOException e)
                {
                    Finish(() => callback?.OnWriteFailed(e.Message));
                }
            });
        }

        private static void Finish(Action action) => new Handler(Looper.MainLooper!).Post(action);
    }
}
