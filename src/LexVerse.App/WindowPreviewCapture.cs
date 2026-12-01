using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LexVerse.Core.Capture;
using LexVerse.Core.Imaging;
using LexVerse.Infrastructure.Capture;

namespace LexVerse.App;

internal sealed record WindowPreview(string Id, string Status, string? ImageDataUrl = null);

/// <summary>
/// Small, in-memory window previews. Never invokes OCR or translation.
/// Previews use PrintWindow (like Chromium's screen-share picker) so Windows never draws the
/// yellow capture border on the previewed apps. Windows Graphics Capture is only a one-time
/// fallback for GPU surfaces that PrintWindow returns blank, and its result is cached so the
/// border never flashes repeatedly while the picker refreshes.
/// </summary>
internal static class WindowPreviewCapture
{
    private const uint PwRenderFullContent = 0x00000002;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int MaxThumbnailWidth = 480;
    private const int MaxThumbnailHeight = 270;

    private static readonly ConcurrentDictionary<IntPtr, WindowPreview> FallbackCache = new();

    /// <summary>Forgets fallback previews; call when a picker session ends.</summary>
    internal static void ResetFallbackCache() => FallbackCache.Clear();

    internal static async Task<WindowPreview> CaptureAsync(string id, WindowCaptureTarget target, CancellationToken token)
    {
        if (!LexVerse.Infrastructure.Windows.WindowTargetRegistry.IsCurrent(target)) return new(id, "closed");
        if (IsIconic(target.Hwnd) || IsProtected(target.Hwnd)) return new(id, "unavailable");

        var printed = CaptureWithPrintWindow(id, target.Hwnd);
        if (printed.Status == "available") return printed;

        if (FallbackCache.TryGetValue(target.Hwnd, out var cached)) return cached with { Id = id };
        var fallback = await CaptureWithGraphicsCaptureAsync(id, target, token);
        if (fallback.Status != "closed") FallbackCache[target.Hwnd] = fallback;
        return fallback;
    }

    private static WindowPreview CaptureWithPrintWindow(string id, IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var windowRect)) return new(id, "unavailable");
        var width = windowRect.Right - windowRect.Left;
        var height = windowRect.Bottom - windowRect.Top;
        if (width <= 0 || height <= 0 || width > 16_384 || height > 16_384) return new(id, "unavailable");

        // Crop the invisible resize border/shadow that GetWindowRect includes on Windows 10/11.
        var crop = new Rect { Left = 0, Top = 0, Right = width, Bottom = height };
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var frame, Marshal.SizeOf<Rect>()) == 0)
        {
            crop = new Rect
            {
                Left = Math.Clamp(frame.Left - windowRect.Left, 0, width),
                Top = Math.Clamp(frame.Top - windowRect.Top, 0, height),
                Right = Math.Clamp(frame.Right - windowRect.Left, 0, width),
                Bottom = Math.Clamp(frame.Bottom - windowRect.Top, 0, height)
            };
            if (crop.Right - crop.Left <= 0 || crop.Bottom - crop.Top <= 0)
                crop = new Rect { Left = 0, Top = 0, Right = width, Bottom = height };
        }

        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return new(id, "unavailable");
        var memoryDc = CreateCompatibleDC(screenDc);
        var info = new BitmapInfo
        {
            Size = 40, // sizeof(BITMAPINFOHEADER); Colors is the trailing bmiColors slot
            Width = width,
            Height = -height, // top-down rows
            Planes = 1,
            BitCount = 32
        };
        var bitmap = CreateDIBSection(screenDc, ref info, 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (memoryDc == IntPtr.Zero || bitmap == IntPtr.Zero || bits == IntPtr.Zero) return new(id, "unavailable");
            var previous = SelectObject(memoryDc, bitmap);
            try
            {
                if (!PrintWindow(hwnd, memoryDc, PwRenderFullContent)) return new(id, "unavailable");
            }
            finally { SelectObject(memoryDc, previous); }

            var stride = width * 4;
            var cropWidth = crop.Right - crop.Left;
            var cropHeight = crop.Bottom - crop.Top;
            var cropStride = cropWidth * 4;
            var pixels = new byte[cropStride * cropHeight];
            for (var row = 0; row < cropHeight; row++)
                Marshal.Copy(bits + (crop.Top + row) * stride + crop.Left * 4, pixels, row * cropStride, cropStride);
            return Encode(id, pixels, cropWidth, cropHeight, cropStride, PixelFormats.Bgr32);
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static async Task<WindowPreview> CaptureWithGraphicsCaptureAsync(string id, WindowCaptureTarget target, CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(1));
            await using var capture = WindowsGraphicsCaptureSession.Create(GraphicsCaptureItemFactory.CreateForWindow(target.Hwnd));
            var frame = await capture.CaptureFrameAsync(timeout.Token);
            token.ThrowIfCancellationRequested();
            if (!LexVerse.Infrastructure.Windows.WindowTargetRegistry.IsCurrent(target)) return new(id, "closed");
            if (IsProtected(target.Hwnd)) return new(id, "unavailable");
            return EncodeFrame(id, frame);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return new(id, LexVerse.Infrastructure.Windows.WindowTargetRegistry.IsCurrent(target) ? "unavailable" : "closed"); }
    }

    internal static WindowPreview EncodeFrame(string id, CapturedFrame frame) =>
        Encode(id, frame.Pixels, frame.Width, frame.Height, frame.Stride, PixelFormats.Bgra32);

    private static WindowPreview Encode(string id, byte[] pixels, int width, int height, int stride, System.Windows.Media.PixelFormat format)
    {
        // Blank/protected surfaces should show a useful placeholder instead of a black tile.
        var visible = false;
        for (var y = 0; y < height && !visible; y++)
            for (var x = 0; x < width; x++)
            {
                var pixel = y * stride + x * 4;
                if ((pixels[pixel] | pixels[pixel + 1] | pixels[pixel + 2]) != 0) { visible = true; break; }
            }
        if (!visible) return new(id, "unavailable");
        var bitmap = BitmapSource.Create(width, height, 96, 96, format, null, pixels, stride);
        var scale = Math.Min(1d, Math.Min((double)MaxThumbnailWidth / width, (double)MaxThumbnailHeight / height));
        var thumbnail = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        var encoder = new JpegBitmapEncoder { QualityLevel = 75 };
        encoder.Frames.Add(BitmapFrame.Create(thumbnail));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new(id, "available", "data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray()));
    }

    private static bool IsProtected(IntPtr hwnd) => GetWindowDisplayAffinity(hwnd, out var affinity) && affinity != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
        public int Colors;
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
}
