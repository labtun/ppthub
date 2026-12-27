using System.Drawing.Imaging;

namespace PptClient;

public static class ScreenCapture
{
    public static string CaptureJpeg()
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        var dir = Path.Combine(AppConfig.DataDir, "screenshots");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "shot.jpg");
        using var bmp = new Bitmap(bounds.Width, bounds.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        }
        var encoder = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, 70L);
        bmp.Save(path, encoder, parameters);
        return path;
    }
}
