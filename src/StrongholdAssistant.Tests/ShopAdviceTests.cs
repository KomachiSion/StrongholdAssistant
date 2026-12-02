using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ASPAssistant.Core.Models;
using ASPAssistant.Core.Services;
using Microsoft.ML.OnnxRuntime.Tensors;
using StrongholdAssistant.Host;
using Xunit.Abstractions;

namespace StrongholdAssistant.Tests;

public sealed class ShopAdviceTests(ITestOutputHelper output)
{
    private static string Data => Path.Combine(AppContext.BaseDirectory, "data");
    private sealed record Example(MatchState State, ShopContext Context, Dictionary<string, string> Hashes, int Top);

    [Fact]
    public void MatchesPythonTensorsAndTopAction()
    {
        var path = Environment.GetEnvironmentVariable("SHOP_PARITY_FIXTURE")
            ?? Path.Combine(AppContext.BaseDirectory, "TestData", "shop-policy.json");
        var cases = JsonSerializer.Deserialize<Example[]>(File.ReadAllText(path), HostApi.JsonOptions)!;
        using var policy = new ShopPolicy(Path.Combine(Data, "models", "garrison-sp3"));
        var times = new List<double>();
        foreach (var example in cases)
        {
            var obs = policy.Encoder.Encode(example.State, example.Context);
            Assert.True(obs.Available, string.Join(",", obs.Missing));
            Assert.Equal(example.Hashes.Keys.Order(), obs.Inputs.Select(t => t.Name).Order());
            foreach (var t in obs.Inputs)
            {
                byte[] bytes = t.Value switch
                {
                    Tensor<float> floats => MemoryMarshal.AsBytes(floats.ToArray().AsSpan()).ToArray(),
                    Tensor<long> longs => MemoryMarshal.AsBytes(longs.ToArray().AsSpan()).ToArray(),
                    _ => MemoryMarshal.AsBytes(t.AsTensor<bool>().ToArray().AsSpan()).ToArray()
                };
                Assert.True(Convert.ToHexString(SHA256.HashData(bytes)).Equals(example.Hashes[t.Name], StringComparison.OrdinalIgnoreCase),
                    $"规程 {example.State.ModeId.Value} 回合 {example.State.Round.Value} 张量 {t.Name}");
            }
            var start = Stopwatch.GetTimestamp();
            var logits = policy.Logits(obs);
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Assert.Equal(example.Top, Array.IndexOf(logits, logits.Max()));
            Assert.Contains("hand", obs.Missing);
            if (example.Context.RoundActionsComplete)
                foreach (string known in new[] { "preview", "disabledCovenants", "secondaryCovenant", "battleHpHistory", "roundActionHistory" })
                    Assert.DoesNotContain(known, obs.Missing);
        }
        var sorted = times.Skip(1).Order().ToArray();
        output.WriteLine($"{cases.Length} 帧逐项一致，首选一致。去首帧 C# ORT 中位 {sorted[sorted.Length / 2]:F2} ms，P95 {sorted[(int)Math.Ceiling(sorted.Length * .95) - 1]:F2} ms。");
        var first = cases[0];
        var unavailable = policy.Predict(1, first.State with { Units = MatchFact<MatchUnit[]?>.Unknown }, first.Context);
        Assert.Equal("unavailable", unavailable.Status);
        Assert.Contains("units", unavailable.MissingInputs);
        Assert.Null(unavailable.Action);
    }

    [Fact]
    public async Task CurrentSeasonUsesTrainedRowForRenumberedOperatorAndRejectsUnknownIdentities()
    {
        var directory = Directory.CreateTempSubdirectory();
        var api = await HostApi.CreateAsync(Data, directory.FullName);
        try
        {
            var policy = ((Lazy<ShopPolicy>)typeof(HostApi).GetField("_shopPolicy",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(api)!).Value;
            var version = api.GetMatchState().GameDataVersion;
            Assert.Equal("act3autochess@V3_1_1", version.Value);
            var samples = JsonSerializer.Deserialize<Example[]>(File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "shop-policy.json")), HostApi.JsonOptions)!;
            bool ready = false;
            foreach (var e in samples)
            {
                var cards = e.State.Shop.ToArray();
                int slot = Array.FindIndex(cards, c => c.Kind.Value == "operator" && c.Bought.Value == false);
                int token = slot - e.Context.EquipmentSlot!.Value - 1;
                var known = new MatchEntity { Id = MatchFact<string?>.Of("char_1036_fang2") };
                cards[slot] = cards[slot] with { Card = MatchFact<MatchEntity?>.Of(known), Tier = MatchFact<int?>.Of(3) };
                var state = e.State with { GameDataVersion = version, Shop = cards };
                var encoded = policy.Encoder.Encode(state, e.Context);
                Assert.True(encoded.Available, string.Join(",", encoded.Missing));
                // 模型行 63 的训练棋子是 chess_char_3_21_a；本版角色占用 chess_char_3_20_a。
                Assert.Equal(63L, encoded.Inputs.Single(t => t.Name == "shop").AsTensor<long>()[0, token]);
                var advice = policy.Predict(1, state, e.Context);
                ready |= advice.Status == "ready";
                output.WriteLine($"第 {state.Round.Value} 回合，历阵锐枪芬：{advice.Status} {advice.Action}");
                foreach (var id in new[] { "char_308_swire", "char_4078_bdhkgt", "char_4169_caledo" })
                {
                    var unknown = new MatchEntity { Id = MatchFact<string?>.Of(id) };
                    cards[slot] = cards[slot] with { Card = MatchFact<MatchEntity?>.Of(unknown) };
                    var unavailable = policy.Predict(2, state, e.Context);
                    Assert.Equal("unavailable", unavailable.Status);
                    Assert.Contains("shopCard", unavailable.MissingInputs);
                    Assert.Null(unavailable.Action);
                    cards[slot] = cards[slot] with { Card = MatchFact<MatchEntity?>.Of(known) };
                    var units = state.Units.Value!.ToArray();
                    units[0] = units[0] with { Operator = MatchFact<MatchEntity?>.Of(unknown) };
                    Assert.Contains("unitIdentity", policy.Predict(3, state with { Units = MatchFact<MatchUnit[]?>.Of(units) }, e.Context).MissingInputs);
                }
            }
            Assert.True(ready);
        }
        finally { api.CloseShopAdvice(); directory.Delete(true); }
    }

    [Fact]
    public void IncompleteOpeningAndAmbiguousWaveKeepMissingFlags()
    {
        var examples = JsonSerializer.Deserialize<Example[]>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "shop-policy.json")), HostApi.JsonOptions)!;
        var e = examples.First(x => x.Context.RoundActionsComplete);
        var encoder = new ShopEncoder(Path.Combine(Data, "models", "garrison-sp3"));
        var secondary = e.State.Covenants.Value!.Single(c => c.Id.Value == e.Context.Second);
        var partial = e.State with
        {
            Covenants = MatchFact<MatchCovenant[]?>.Of([secondary with { Incomplete = MatchFact<bool?>.Of(true),
                Count = MatchFact<int?>.Of(5), Level = MatchFact<int?>.Unknown }]),
            Enemies = MatchFact<MatchEntity[]?>.Of([new()])
        };
        var obs = encoder.Encode(partial, e.Context with { RoundActionsComplete = false });
        foreach (string missing in new[] { "preview", "disabledCovenants", "secondaryCovenant", "roundActionHistory" })
            Assert.Contains(missing, obs.Missing);
        Assert.All(obs.Inputs.Single(t => t.Name == "preview").AsTensor<float>(), x => Assert.Equal(0, x));
        Assert.DoesNotContain(0.5f, obs.Inputs.Single(t => t.Name == "plan_cov").AsTensor<float>());
        int index = Array.IndexOf(encoder.Encode(e.State, e.Context).Inputs.Single(t => t.Name == "plan_cov").AsTensor<float>().ToArray(), 0.5f);
        var cov = obs.Inputs.Single(t => t.Name == "cov").AsTensor<float>();
        Assert.Equal(1f, cov[0, index, 4]);
        Assert.Equal(1f, cov[0, index, 2]);
        // 低规程第 4 波，这两个敌人也可能属于更长的名单。
        var ambiguous = e.State with
        {
            ModeId = MatchFact<string?>.Of("mode_single_6"), Round = MatchFact<int?>.Of(4),
            Enemies = MatchFact<MatchEntity[]?>.Of(new[] { "enemy_1195_sfyin", "enemy_1197_sfshu" }.Select(
                id => new MatchEntity { Id = MatchFact<string?>.Of(id) }).ToArray())
        };
        Assert.Contains("preview", encoder.Encode(ambiguous, e.Context).Missing);
    }

    [Fact]
    public async Task OnlyRecordedOpeningAndExplicitTrackedGoalsReachPolicy()
    {
        var dir = Directory.CreateTempSubdirectory();
        var api = await HostApi.CreateAsync(Data, dir.FullName);
        try
        {
            var state = JsonSerializer.Deserialize<Example[]>(File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "shop-policy.json")), HostApi.JsonOptions)![^1].State;
            api.SetOperatorBanned("折光", true);
            Assert.Null(api.GetMatchState().Covenants.Value);
            api.SetCovenantIncomplete("yan", true);
            var selected = Assert.Single(api.GetMatchState().Covenants.Value!);
            Assert.Equal("confirmed", selected.Incomplete.Source);
            Assert.True(selected.Incomplete.Value);
            api.ApplyRecognizedMatch(api.Match with { Covenants = [new("arcane", false)] }, []);
            var read = api.GetMatchState().Covenants.Value!;
            Assert.Equal(2, read.Length);
            Assert.Equal("read", read.Single(c => c.Id.Value == "arcane").Incomplete.Source);

            var old = new Lineup { Id = "legacy", Name = "旧阵容", Goals = null,
                Slots = new[] { "折光", "车尔尼", "黑键", "卡涅利安" }.Select(n => new LineupSlot { OperatorName = n }).ToList(),
                Stages = [new("中期", 3, 7, [new("lethania", 1), new("arcane", 1)], [], [])] };
            await new ASPAssistant.Core.Data.LineupStore(Path.Combine(dir.FullName, "lineups")).SaveAsync(old);
            Assert.NotEmpty((await api.LineupsAsync()).Single(l => l.Id == old.Id).Goals);
            var session = new SessionDto(old.Id, [], []) { Stage = 1 };
            await api.SaveSessionAsync(session);
            Assert.Null(api.ShopInputs(state).Main);
            Assert.Null(api.ShopInputs(state).Second);
            await api.SaveSessionAsync(session with { Stage = 0 });
            Assert.Equal("lethania", api.ShopInputs(state).Main);
            Assert.Equal("arcane", api.ShopInputs(state).Second);
            api.SetCovenantIncomplete("arcane", true);
            Assert.Null(api.ShopInputs(state).Second);
        }
        finally { api.CloseShopAdvice(); dir.Delete(true); }
    }

    [Fact]
    public async Task HistoryPreservesKnownEventsAcrossGapsAndOnlyCountsAdjacentRounds()
    {
        var dir = Directory.CreateTempSubdirectory();
        var api = await HostApi.CreateAsync(Data, dir.FullName);
        try
        {
            var samples = JsonSerializer.Deserialize<Example[]>(File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "shop-policy.json")), HostApi.JsonOptions)!;
            var start = samples[0].State with { Round = MatchFact<int?>.Of(2) };
            api.RecordAdviceHp(1, 27);
            api.RecordAdviceHp(2, 23);
            var first = api.ShopInputs(start);
            Assert.Equal(27, first.InitialHp);
            Assert.Equal(4, first.Losses![0]);
            Assert.False(first.RoundActionsComplete);
            int slot = Array.FindIndex(start.Shop, c => c.Kind.Value == "operator");
            var cards = start.Shop.ToArray();
            cards[slot] = new() { Bought = MatchFact<bool?>.Of(true) };
            var bought = start with { Shop = cards };
            Assert.Equal(1, api.ShopInputs(bought).Buys);
            Assert.Equal(1, api.ShopInputs(bought).Actions);
            api.LeaveAdviceShop();
            var resumed = api.ShopInputs(start);
            Assert.Equal(1, resumed.Actions);
            Assert.Equal(0, resumed.Refreshes);
            Assert.False(resumed.RoundActionsComplete);
            api.RecordAdviceHp(4, 17);
            var next = api.ShopInputs(start with { Round = MatchFact<int?>.Of(4) });
            Assert.Equal(0, next.Actions);
            Assert.Equal(new int?[] { null, null, 4 }, next.Losses);

            api.SaveSettings(api.Settings with { ShopAdvice = true });
            api.ApplyRecognizedMatch(api.Match with { Mode = new("mode_single_12", "规程12") }, []);
            var economy = new EconomyReading(5, 8, 4, 4, true) { RefreshCost = 1, Frozen = false };
            var visibleCards = Enumerable.Range(0, 6).Select(i => new ShopItem
                { SlotIndex = i, Id = i.ToString(), Name = $"卡{i}", Price = 2 }).ToArray();
            await api.ObserveBoardTurn([], DateTimeOffset.UtcNow, economy with { Round = 4, IsRest = false }, true, false, []);
            await api.ObserveBoardTurn([], DateTimeOffset.UtcNow, economy, true, true, visibleCards);
            await api.ObserveBoardTurn([], DateTimeOffset.UtcNow, economy, true, true, visibleCards);
            var fullRack = start.Shop.Select(c => c with { Bought = MatchFact<bool?>.Of(false) }).ToArray();
            Assert.True(api.ShopInputs(start with { Round = MatchFact<int?>.Of(5), Shop = fullRack }).RoundActionsComplete);
        }
        finally { api.CloseShopAdvice(); dir.Delete(true); }
    }

    [Fact]
    public async Task OnlyEnabledStableSoloShopPublishesAndLeavingClears()
    {
        var dir = Directory.CreateTempSubdirectory();
        var api = await HostApi.CreateAsync(Data, dir.FullName);
        try
        {
            Assert.False(api.Settings.ShopAdvice);
            List<ShopAdvice> messages = [];
            api.Changed += (name, value) => { if (name == "shopAdvice") messages.Add((ShopAdvice)value); };
            void Mode(string id) => api.ApplyRecognizedMatch(api.Match with { Mode = new(id, id) }, []);
            var cards = new[] { "维式重锤", "杰克", "卡达", "烈夏", "慕斯", "霜叶" }.Select((s, i) =>
                new ShopItem { SlotIndex = i, Id = $"{i}:{s}", Name = s, Price = 2 }).ToArray();
            async Task Frame(bool rest = true, bool visible = true)
            {
                await api.ObserveBoardTurn([], DateTimeOffset.UtcNow, new EconomyReading(4, 8, 4, 4, rest) { RefreshCost = 1, Frozen = false }, true, visible, cards);
                await api.UpdateShopAdviceAsync();
            }
            Mode("mode_single_12");
            await Frame(); await Frame();
            Assert.Empty(messages);
            api.SaveSettings(api.Settings with { ShopAdvice = true });
            Assert.True(api.SettingsStore.LoadSettings().ShopAdvice);
            Mode("mode_multi_hard");
            await Frame();
            Assert.Empty(messages);
            Mode("mode_single_12");
            await Frame(false);
            await Frame();
            Assert.Empty(messages);
            await Frame();
            Assert.Contains("targetCovenant", Assert.Single(messages).MissingInputs);
            await Frame();
            Assert.Single(messages);
            await Frame(visible: false);
            Assert.Equal(2, messages.Count);
            Assert.True(messages[1].StateRevision > messages[0].StateRevision);
            Assert.Null(messages[1].Action);
            await Frame(); await Frame();
            api.CoverMatchHud();
            Assert.Empty(messages[^1].MissingInputs);
            await Frame(); await Frame();
            api.SaveSettings(api.Settings with { ShopAdvice = false });
            Assert.Null(messages[^1].Action);
            int count = messages.Count;
            await Frame();
            Assert.Equal(count, messages.Count);
        }
        finally { api.CloseShopAdvice(); dir.Delete(true); }
    }
}

