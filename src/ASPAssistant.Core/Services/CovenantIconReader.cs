using System.Text.Json;
using OpenCvSharp;

namespace ASPAssistant.Core.Services;

// 低分辨率文字缺失时，独立核对该槽中的盟约图案。模板与物资调配页共用。
internal static class CovenantIconReader
{
    private static readonly Lazy<Dictionary<string, byte[]>> Icons = new(() =>
    {
        var data = Path.Combine(PackageLayout.Root, "data");
        var ids = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(data, "covenant_ids.json")))!;
        return ids.ToDictionary(pair => pair.Key,
            pair => File.ReadAllBytes(Path.Combine(data, "prototype-bonds", pair.Value + ".png")));
    });

    internal static string? Match(BanScreenPixels pixels, BanIconSlot slot, double pitch,
        IReadOnlyList<string> names, double greenThreshold)
    {
        int side = (int)Math.Round(pitch * .80);
        int left = (int)Math.Round(slot.CenterX - side / 2d), top = (int)Math.Round(slot.CenterY - side / 2d);
        if (side < 8 || left < 0 || top < 0 || left + side > pixels.Width || top + side > pixels.Height)
            return null;
        var values = new byte[side * side];
        bool active = slot.GreenFraction >= greenThreshold;
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            int green = pixels.ColorAt(left + x, top + y).G;
            values[y * side + x] = (byte)(active ? 255 - green : green);
        }
        using var crop = Mat.FromPixelData(side, side, MatType.CV_8UC1, values);
        var scores = new List<(string Name, double Score)>();
        foreach (var name in names)
        {
            if (!Icons.Value.TryGetValue(name, out var bytes)) continue;
            using var icon = Cv2.ImDecode(bytes, ImreadModes.Unchanged);
            using var alpha = icon.ExtractChannel(3);
            double best = 0;
            for (int percent = 40; percent <= 56; percent += 4)
            {
                int size = (int)Math.Round(pitch * percent / 100);
                using var template = alpha.Resize(new Size(size, size), interpolation: InterpolationFlags.Area);
                using var match = crop.MatchTemplate(template, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(match, out _, out double score);
                best = Math.Max(best, score);
            }
            scores.Add((name, best));
        }
        var ranked = scores.OrderByDescending(s => s.Score).Take(2).ToArray();
        return ranked.Length == 2 && ranked[0].Score >= .70 && ranked[0].Score - ranked[1].Score >= .10
            ? ranked[0].Name : null;
    }
}
