using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace Clicky.Services;

internal static class ScreenCaptureService
{
    private const int MaxDimension = 1280;
    private const long JpegQuality = 70;

    public static (byte[] JpegBytes, string Base64, int Width, int Height) CapturePrimaryScreen()
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        return CaptureRegion(bounds);
    }

    public static (byte[] JpegBytes, string Base64, int Width, int Height) CaptureAllScreens()
    {
        var bounds = SystemInformation.VirtualScreen;
        return CaptureRegion(bounds);
    }

    private static (byte[] JpegBytes, string Base64, int Width, int Height) CaptureRegion(Rectangle bounds)
    {
        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        using var scaled = ScaleToFit(bitmap, MaxDimension);
        var jpegBytes = EncodeJpeg(scaled, JpegQuality);
        var base64 = Convert.ToBase64String(jpegBytes);

        return (jpegBytes, base64, scaled.Width, scaled.Height);
    }

    private static Bitmap ScaleToFit(Bitmap source, int maxDimension)
    {
        int originalWidth = source.Width;
        int originalHeight = source.Height;

        if (originalWidth <= maxDimension && originalHeight <= maxDimension)
        {
            return new Bitmap(source);
        }

        double scaleFactor = Math.Min(
            (double)maxDimension / originalWidth,
            (double)maxDimension / originalHeight);

        int newWidth = (int)(originalWidth * scaleFactor);
        int newHeight = (int)(originalHeight * scaleFactor);

        var scaled = new Bitmap(newWidth, newHeight, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(scaled))
        {
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, 0, 0, newWidth, newHeight);
        }

        return scaled;
    }

    private static byte[] EncodeJpeg(Bitmap bitmap, long quality)
    {
        var jpegEncoder = GetJpegEncoder();
        var encoderParams = new EncoderParameters(1);
        encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, quality);

        using var stream = new MemoryStream();
        if (jpegEncoder != null)
        {
            bitmap.Save(stream, jpegEncoder, encoderParams);
        }
        else
        {
            bitmap.Save(stream, ImageFormat.Jpeg);
        }

        return stream.ToArray();
    }

    private static ImageCodecInfo? GetJpegEncoder()
    {
        foreach (var codec in ImageCodecInfo.GetImageEncoders())
        {
            if (codec.FormatID == ImageFormat.Jpeg.Guid)
                return codec;
        }
        return null;
    }
}
