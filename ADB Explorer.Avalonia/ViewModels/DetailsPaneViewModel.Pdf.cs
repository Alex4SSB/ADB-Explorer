using System.Collections.ObjectModel;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PDFtoImage;
using PDFtoImage.Exceptions;
using SkiaSharp;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>One rendered page of a previewed PDF, labeled "page/total" once all are rendered.</summary>
public partial class PdfPageItem(Bitmap image, int index) : ObservableObject
{
    public Bitmap Image { get; } = image;

    [ObservableProperty]
    public partial string Label { get; set; } = $"{index}/…";
}

/// <summary>The PDF preview, as the Windows app's: every page in a column, and a prompt for a protected file.</summary>
public partial class DetailsPaneViewModel
{
    private byte[]? _pdfBytes;

    public ObservableCollection<PdfPageItem> PdfPages { get; } = [];

    [ObservableProperty]
    public partial bool IsPdfPasswordWrong { get; set; }

    [ObservableProperty]
    public partial string PdfPassword { get; set; } = "";

    private static bool IsPdf(FileClassBase file) => file.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    private async Task LoadPdfAsync(LogicalDeviceViewModel device, FileClassBase file, CancellationTokenSource cts)
    {
        using var stream = await Task.Run(() => DeviceFileContent.ReadAsync(device, file.FullPath, cts.Token), cts.Token);
        if (stream is null || cts.IsCancellationRequested)
            return;

        _pdfBytes = stream.ToArray();
        await RenderPdfAsync(_pdfBytes, null, cts);
    }

    [RelayCommand]
    private void UnlockPdf()
    {
        if (_pdfBytes is not { } bytes)
            return;

        _previewCts?.Cancel();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        IsPdfPasswordWrong = false;
        _ = RenderPdfAsync(bytes, PdfPassword, cts);
    }

    private async Task RenderPdfAsync(byte[] bytes, string? password, CancellationTokenSource cts)
    {
        PdfPages.Clear();

        // Rendered wider than the pane, as the Windows app does, so pages stay sharp when it's widened
        var options = new RenderOptions { Width = (int)(CoreData.Settings.DetailsPaneWidth / 0.75), WithAspectRatio = true, WithAnnotations = true };

        try
        {
            await Task.Run(() =>
            {
                foreach (var page in Conversion.ToImages(bytes, password, options))
                {
                    using (page)
                    {
                        if (cts.IsCancellationRequested)
                            return;

                        var image = ToBitmap(page);
                        Dispatcher.UIThread.Post(() => AddPdfPage(image, cts));
                    }
                }
            }, cts.Token);
        }
        catch (PdfPasswordProtectedException)
        {
            if (cts.IsCancellationRequested)
                return;

            IsPdfPasswordWrong = password is not null;
            Preview = PreviewKind.PdfPassword;
            return;
        }
        catch (Exception e) when (e is PdfException or OperationCanceledException)
        {
            return;
        }

        // Posted after the pages, so the labels see them all
        Dispatcher.UIThread.Post(() =>
        {
            if (cts.IsCancellationRequested)
                return;

            for (int i = 0; i < PdfPages.Count; i++)
            {
                PdfPages[i].Label = $"{i + 1}/{PdfPages.Count}";
            }
        });
    }

    private void AddPdfPage(Bitmap image, CancellationTokenSource cts)
    {
        if (cts.IsCancellationRequested)
            return;

        PdfPages.Add(new PdfPageItem(image, PdfPages.Count + 1));
        Preview = PreviewKind.Pdf;
        PdfPassword = "";
    }

    private static Bitmap ToBitmap(SKBitmap page)
    {
        using var data = page.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = data.AsStream();

        return new Bitmap(stream);
    }

    private void ResetPdf()
    {
        _pdfBytes = null;
        PdfPages.Clear();
        PdfPassword = "";
        IsPdfPasswordWrong = false;
    }
}
