using ASPAssistant.Core.Models;
using ASPAssistant.Core.Services;
using ASPAssistant.Tests.Services;
using OpenCvSharp;
using StrongholdAssistant.Host;

namespace StrongholdAssistant.Tests.Services;

[Collection("Shop OCR")]
public sealed class SmallCaptureTests(EnemyRecognitionFixture recognition, ShopReaderFixture shop)
{
    private byte[] Sample(string name) => File.ReadAllBytes(shop.Sample(name));

    [Fact]
    public async Task RescanPublishesCompleteCovenantsAndLeader()
    {
        string data = Path.Combine(AppContext.BaseDirectory, "data");
        var frame = Sample("low-information-480.png");
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var api = await HostApi.CreateAsync(data, directory.FullName);
            await api.InitializeRecognitionAsync(data, recognition.Engine, () => Task.FromResult<byte[]?>(frame));
            var match = await api.RecordInformationAsync();
            Assert.Equal(26, match.Covenants.Length);
            string[] banned = ["egir", "iberia", "kazimierz", "sargon", "ursus",
                "preci", "swift", "skillful", "mira", "doc"];
            Assert.Equal(banned.Order(), match.Covenants.Where(c => c.Incomplete).Select(c => c.Id).Order());
            Assert.Equal("enemy_2124_dyjsfg", match.BossId);
            Assert.Equal(3, match.EnemyTypes.Length);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task ReadsRoundSixInRestWithoutReadyControl()
    {
        var frame = Sample("low-round-480.png");
        var main = await new BoardSurfaceReader(recognition.Engine).IsMainScreenAsync(frame, 720, 480);
        var reading = await new EconomyReader(recognition.Engine).ReadFieldAsync(frame, 720, 480, main);
        Assert.False(main);
        Assert.True(reading.IsRest);
        Assert.Equal(6, reading.Round);
        Assert.Equal(GameShopTheme.Closure, (await new GameThemeDetector(recognition.Engine).ReadAsync(frame, 720, 480))?.Theme);
    }

    [Fact]
    public async Task OpenShopReturnsEquipmentAndOperatorInObservedSlots()
    {
        var reader = new ShopReader(recognition.Engine, shop.Names) { Theme = GameShopTheme.Closure };
        var items = await reader.ReadAsync(Sample("low-shop-480.png"), 720, 480, shop.Names);
        Assert.True(reader.HasVisibleCards);
        Assert.Contains(items, i => i.SlotIndex == 2 && i.Name == "维式重锤");
        Assert.Contains(items, i => i.SlotIndex == 4 && i.Name == "褐果");
        Assert.All(items, i => Assert.Contains((i.SlotIndex, i.Name),
            new[] { (2, "维式重锤"), (3, "陨星"), (4, "褐果"), (5, "陨星") }));
    }

    [Theory]
    [InlineData(720)]
    [InlineData(800)]
    public async Task SmallEnemyPanelReadsOnlyTheThreeNames(int width)
    {
        // 标题按屏幕宽度缩放并贴顶；下方补齐客户区，不拉伸名字。
        using var source = Cv2.ImDecode(Sample("enemy-panel-ui100.jpg"), ImreadModes.Color);
        using var resized = source.Resize(new Size(width, (int)Math.Round(source.Rows * width / (double)source.Cols)),
            interpolation: InterpolationFlags.Area);
        using var frame = new Mat(480, width, MatType.CV_8UC3, Scalar.Black);
        using var top = new Mat(frame, new Rect(0, 0, width, resized.Rows));
        resized.CopyTo(top);
        var names = await new RoundEnemyReader(recognition.Engine).ReadAsync(frame.ImEncode(".png"));
        Assert.Equal(new[] { "潜伏者", "隐形弩手组长", "重弩突袭者" }, names);
    }
}
