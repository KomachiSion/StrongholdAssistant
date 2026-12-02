using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ASPAssistant.Core.Services;

internal static class SmallHudText
{
    // 低于半尺寸时，「回合」原字高只有约 6 px，整片顶栏的文本检测会漏掉标签。
    internal static bool NeedsEnlargement(int width, int height) => Math.Min(width / 1920d, height / 1080d) < .5;

    internal static async Task<string> ReadLineAsync(IOcrEngine ocr, Bitmap image, Rectangle box)
    {
        box.Intersect(new Rectangle(0, 0, image.Width, image.Height));
        if (box.Width < 1 || box.Height < 1) return "";
        int factor = Math.Clamp((int)Math.Ceiling(64d / box.Height), 2, 6);
        using var line = new Bitmap(box.Width * factor, box.Height * factor);
        using (var g = Graphics.FromImage(line))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(image, new Rectangle(0, 0, line.Width, line.Height), box, GraphicsUnit.Pixel);
        }
        using var stream = new MemoryStream();
        line.Save(stream, ImageFormat.Png);
        var words = await ocr.RecognizeLineAsync(stream.ToArray(), 0, 0, line.Width, line.Height);
        return string.Concat(words.Select(t => t.Text)).Trim();
    }

    internal static async Task<(string Digits, string Phase)> ReadRoundAsync(IOcrEngine ocr, Bitmap image)
    {
        // 青色数字牌在顶栏中心左侧；先按实际色块定位，再用左侧的「回合」确认。
        double s = Math.Min(image.Width / 1920d, image.Height / 1080d);
        int center = image.Width / 2;
        int left = image.Width, right = -1, top = image.Height, bottom = -1;
        for (int y = (int)(22 * s); y < (int)(66 * s); y++)
        for (int x = center - (int)(250 * s); x < center - (int)(145 * s); x++)
        {
            var c = image.GetPixel(x, y);
            if (c.G < 150 || c.B < 140 || c.G - c.R < 70) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        int width = right - left + 1, height = bottom - top + 1;
        if (width < 32 * s || width > 58 * s || height < 17 * s || height > 42 * s) return ("", "");
        double unit = width / 42d;
        Rectangle Area(int x, int y, int w, int h) => new(left + (int)Math.Round(x * unit),
            top + (int)Math.Round(y * unit), (int)Math.Round(w * unit), (int)Math.Round(h * unit));
        if (await ReadLineAsync(ocr, image, Area(-70, -10, 70, 50)) is not ("回合" or "回台")) return ("", "");
        return (await ReadLineAsync(ocr, image, Area(0, -3, 42, 34)),
            await ReadLineAsync(ocr, image, Area(194, -8, 104, 39)));
    }
}
