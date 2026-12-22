/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaMotion.Services;

internal sealed class CapturedFrame
{
    public required byte[] Pixels { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required int Stride { get; init; }
}

/// <summary>
/// Захват клиентской области через PrintWindow (PW_CLIENTONLY) с запасным
/// BitBlt из клиентского DC. Кадр — BGRA сверху вниз, без рамки окна.
/// </summary>
internal sealed class ClientAreaCapture
{
    private const int MaxPixels = 16 * 1024 * 1024;

    public bool TryCapture(IntPtr handle, int targetWidth, int targetHeight, out CapturedFrame? frame, out string error)
    {
        frame = null;
        error = string.Empty;

        if (!NativeMethods.IsWindow(handle))
        {
            error = "окно уже закрыто";
            return false;
        }

        if (!NativeMethods.GetClientRect(handle, out var client) || client.Width <= 0 || client.Height <= 0)
        {
            error = "у окна нет клиентской области (свёрнуто?)";
            return false;
        }

        var sourceWidth = client.Width;
        var sourceHeight = client.Height;
        var width = targetWidth > 0 ? targetWidth : sourceWidth;
        var height = targetHeight > 0 ? targetHeight : sourceHeight;
        if (width <= 0 || height <= 0)
        {
            error = "нулевой размер кадра";
            return false;
        }

        if ((long)width * height > MaxPixels)
        {
            error = "размер кадра больше 16 мегапикселей";
            return false;
        }

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            error = "нет экранного DC";
            return false;
        }

        var sourceDc = IntPtr.Zero;
        var sourceBitmap = IntPtr.Zero;
        var oldSource = IntPtr.Zero;
        var targetDc = IntPtr.Zero;
        var targetBitmap = IntPtr.Zero;
        var oldTarget = IntPtr.Zero;
        var ownTarget = false;

        try
        {
            sourceDc = NativeMethods.CreateCompatibleDC(screenDc);
            sourceBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, sourceWidth, sourceHeight);
            if (sourceDc == IntPtr.Zero || sourceBitmap == IntPtr.Zero)
            {
                error = "не удалось создать GDI-буфер";
                return false;
            }

            oldSource = NativeMethods.SelectObject(sourceDc, sourceBitmap);
            var printed = NativeMethods.PrintWindow(handle, sourceDc,
                NativeMethods.PwClientOnly | NativeMethods.PwRenderFullContent);
            if (!printed)
            {
                var windowDc = NativeMethods.GetDC(handle);
                if (windowDc != IntPtr.Zero)
                {
                    NativeMethods.BitBlt(sourceDc, 0, 0, sourceWidth, sourceHeight, windowDc, 0, 0,
                        NativeMethods.Srccopy | NativeMethods.CaptureBlt);
                    NativeMethods.ReleaseDC(handle, windowDc);
                }
            }

            targetDc = sourceDc;
            targetBitmap = sourceBitmap;
            if (width != sourceWidth || height != sourceHeight)
            {
                targetDc = NativeMethods.CreateCompatibleDC(screenDc);
                targetBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
                if (targetDc == IntPtr.Zero || targetBitmap == IntPtr.Zero)
                {
                    error = "не удалось создать буфер нужного размера";
                    return false;
                }

                oldTarget = NativeMethods.SelectObject(targetDc, targetBitmap);
                ownTarget = true;
                NativeMethods.SetStretchBltMode(targetDc, NativeMethods.Halftone);
                if (!NativeMethods.StretchBlt(targetDc, 0, 0, width, height,
                        sourceDc, 0, 0, sourceWidth, sourceHeight, NativeMethods.Srccopy))
                {
                    error = "не удалось уменьшить кадр";
                    return false;
                }
            }

            var header = new NativeMethods.BitmapInfoHeader
            {
                BiSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                BiWidth = width,
                BiHeight = -height,
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = 0,
            };

            var pixels = new byte[width * height * 4];
            var lines = NativeMethods.GetDIBits(targetDc, targetBitmap, 0, (uint)height, pixels, ref header, 0);
            if (lines == 0)
            {
                error = "GetDIBits не отдал пиксели";
                return false;
            }

            // 32-битный DIB часто приходит с нулевой альфой. Запись окна должна быть непрозрачной.
            for (var index = 3; index < pixels.Length; index += 4)
            {
                pixels[index] = 255;
            }

            frame = new CapturedFrame
            {
                Pixels = pixels,
                Width = width,
                Height = height,
                Stride = width * 4,
            };
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            Log.Error("захват окна", exception);
            return false;
        }
        finally
        {
            if (ownTarget)
            {
                if (oldTarget != IntPtr.Zero) NativeMethods.SelectObject(targetDc, oldTarget);
                if (targetBitmap != IntPtr.Zero) NativeMethods.DeleteObject(targetBitmap);
                if (targetDc != IntPtr.Zero) NativeMethods.DeleteDC(targetDc);
            }

            if (oldSource != IntPtr.Zero) NativeMethods.SelectObject(sourceDc, oldSource);
            if (sourceBitmap != IntPtr.Zero) NativeMethods.DeleteObject(sourceBitmap);
            if (sourceDc != IntPtr.Zero) NativeMethods.DeleteDC(sourceDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
