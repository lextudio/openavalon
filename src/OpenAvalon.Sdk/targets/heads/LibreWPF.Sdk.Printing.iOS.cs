// PrintDialog on iOS: what the application prints arrives as a PDF and is shown in the system's print sheet, which previews it and
// lets the user choose printer, pages and copies, or save or share the PDF.
#nullable enable
using System;
using System.Collections.Generic;
using CoreGraphics;
using Foundation;
using ProGPU.Wpf.Interop;
using UIKit;

namespace LibreWPF.Hosting;

internal sealed class LibreWpfPrintService : UIPrintInteractionControllerDelegate, IPortablePrintService
{
    // iOS shows one print sheet at a time.
    private readonly Queue<PortablePrintDocument> _waiting = new();
    private PortablePrintDocument? _shown;

    internal static void EnsureRegistered() => PortableWpfServiceRegistry.PrintService ??= new LibreWpfPrintService();

    public bool IsAvailable => UIPrintInteractionController.PrintingAvailable;

    public void Print(PortablePrintDocument document) => UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
    {
        _waiting.Enqueue(document);
        ShowNext();
    });

    private void ShowNext()
    {
        if (_shown != null || !_waiting.TryDequeue(out PortablePrintDocument? document)) return;
        UIPrintInteractionController controller = UIPrintInteractionController.SharedPrintController;
        using UIPrintInfo info = UIPrintInfo.PrintInfo;
        info.JobName = document.JobName;
        info.OutputType = document.IsGrayscale ? UIPrintInfoOutputType.Grayscale : UIPrintInfoOutputType.General;
        info.Orientation = document.PageWidth > document.PageHeight ? UIPrintInfoOrientation.Landscape : UIPrintInfoOrientation.Portrait;
        controller.PrintInfo = info;
        controller.PrintingItem = NSData.FromArray(document.Pdf);
        controller.Delegate = this;
        _shown = document;
        UIView? view = LibreWpfFileDialogs.FindPresenter()?.View;
        // On an iPad the sheet is a popover and needs a place: the middle of the page.
        bool isShown = view != null && (view.TraitCollection.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad
            ? controller.PresentFromRectInView(new CGRect(view.Bounds.GetMidX(), view.Bounds.GetMidY(), 1, 1), view, true, OnClosed)
            : controller.Present(true, OnClosed));
        if (isShown) return;
        Console.Error.WriteLine("[LibreWPF] print: the system did not show its print sheet.");
        Close();
    }

    private void OnClosed(UIPrintInteractionController controller, bool completed, NSError? error)
    {
        if (error != null) Console.Error.WriteLine("[LibreWPF] print: " + error.LocalizedDescription);
        Close();
    }

    private void Close()
    {
        _shown = null;
        if (_waiting.Count > 0) UIApplication.SharedApplication.BeginInvokeOnMainThread(ShowNext);
    }

    // The scene the user works in, and above what it already presents.
    public override UIViewController GetViewController(UIPrintInteractionController printInteractionController) => LibreWpfFileDialogs.FindPresenter()!;

    // Paper of the size the application laid its pages out for, if the printer has it.
    public override UIPrintPaper ChoosePaper(UIPrintInteractionController printInteractionController, UIPrintPaper[] paperList)
    {
        double width = _shown?.PageWidth ?? 0, height = _shown?.PageHeight ?? 0;
        return UIPrintPaper.ForPageSize(new CGSize(Math.Min(width, height), Math.Max(width, height)), paperList);
    }
}
