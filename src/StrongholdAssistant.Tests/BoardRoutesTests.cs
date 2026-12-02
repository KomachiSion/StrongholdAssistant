using System.Text.Json;
using ASPAssistant.Core.Data;
using ASPAssistant.Core.Models;
using ASPAssistant.Core.Services;
using StrongholdAssistant.Host;

namespace StrongholdAssistant.Tests;

public sealed class BoardRoutesTests
{
    private static readonly string Data = Path.Combine(AppContext.BaseDirectory, "data");

    [Fact]
    public void GroundRoutesStayWalkableAndNormalRoundsConnectSpawnToDefense()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Data, "garrison_routes.json")));
        foreach (var map in doc.RootElement.GetProperty("maps").EnumerateObject())
            foreach (var level in map.Value.GetProperty("levels").EnumerateObject())
            {
                bool boss = level.Name.StartsWith("h07_") || level.Name.StartsWith("h08_");
                var grid = map.Value.GetProperty(boss ? "bossWalkable" : "walkable");
                foreach (var route in level.Value.GetProperty("routes").EnumerateArray().Where(r => r.GetProperty("motion").GetString() == "walk"))
                {
                    var segments = route.GetProperty("segments").Deserialize<RoutePoint[][]>(HostApi.JsonOptions)!;
                    foreach (var segment in segments)
                    {
                        foreach (var point in segment) Check(point, route);
                        // 共线合并后，每段必须是横线或竖线，中间的格子仍必须可走。
                        for (int i = 1; i < segment.Length; i++)
                        {
                            var a = segment[i - 1]; var b = segment[i];
                            Assert.True(a.Col == b.Col || a.Row == b.Row, $"{map.Name}/{level.Name}: {a} → {b}");
                            int dc = Math.Sign(b.Col - a.Col), dr = Math.Sign(b.Row - a.Row);
                            int steps = (int)Math.Max(Math.Abs(b.Col - a.Col), Math.Abs(b.Row - a.Row));
                            for (int n = 1; n <= steps; n++)
                            {
                                Check(new(a.Col + dc * n, a.Row + dr * n), route);
                            }
                        }
                    }
                    if (!boss)
                    {
                        Assert.Contains(segments[0][0], new[] { new RoutePoint(7.5, .5), new RoutePoint(7.5, 3.5) });
                        Assert.Equal(new RoutePoint(-.5, 3.5), segments[^1][^1]);
                    }
                }
                void Check(RoutePoint p, JsonElement route)
                {
                    int row = boss ? (int)(p.Row + .5) : (int)Math.Floor(p.Row);
                    int col = boss ? (int)(p.Col + .5) : (int)Math.Floor(p.Col) + 2;
                    // 右侧路线存储时镜像到左侧；校验时还原到真实棋盘格。
                    if (boss && route.GetProperty("side").GetString() == "right") col = 16 - col;
                    Assert.True(grid[row][col].GetBoolean(), $"{map.Name}/{level.Name}: {p}");
                }
            }
    }

    [Theory]
    [InlineData("m09", .5)]
    [InlineData("m02", .5)]
    [InlineData("m01", 3.5)]
    public void RoundFiveGroundRoutesUseUpdatedTerrainAndTieOrder(string mapId, double startRow)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Data, "garrison_routes.json")));
        var routes = doc.RootElement.GetProperty("maps").GetProperty(mapId).GetProperty("levels")
            .GetProperty("05").GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!;
        var route = Assert.Single(routes, r => r.Motion == "walk" && r.Segments[0][0] == new RoutePoint(7.5, startRow));
        RoutePoint[] expected = mapId == "m01"
            ? [new(7.5, 3.5), new(6.5, 3.5), new(6.5, .5), new(1.5, .5), new(1.5, 3.5), new(-.5, 3.5)]
            : [new(7.5, .5), new(.5, .5), new(.5, 3.5), new(-.5, 3.5)];
        Assert.Equal(expected, Assert.Single(route.Segments));
    }

    [Fact]
    public void MultiplayerBossPatrolsAndAllPatrolClosuresMatchCheckpointsOnEveryMap()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Data, "garrison_routes.json")));
        foreach (var map in doc.RootElement.GetProperty("maps").EnumerateObject())
        {
            var levels = map.Value.GetProperty("levels");
            foreach (string id in new[] { "h07_02", "h07_10", "h07_11", "h08_02", "h08_06" })
            {
                var routes = levels.GetProperty(id).GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!;
                var right = Assert.Single(routes, r => r.Boss && r.Side == "right");
                Assert.Equal("walk", right.Motion);
                Assert.True(right.Patrol);
            }
            foreach (var level in levels.EnumerateObject())
            {
                var patrols = level.Value.GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!
                    .Where(r => r.Patrol).ToArray();
                foreach (var route in patrols)
                {
                    var points = route.Segments.SelectMany(s => s).ToArray();
                    Assert.DoesNotContain(new RoutePoint(-.5, 3.5), points);
                    if (route.Boss)
                    {
                        // 2.8.01 的首领在两个巡逻点间折返。右侧已镜像，单人与多人使用同一组相对坐标。
                        Assert.Equal(new RoutePoint(6.5, 3.5), points[^1]);
                        Assert.Contains(new RoutePoint(.5, 3.5), points);
                    }
                }
                // 铳的三个随从也有巡逻路线，按模板出生动作顺序核对首个巡逻点。
                var escorts = patrols.Where(r => !r.Boss).ToArray();
                if (escorts.Length > 0)
                {
                    Assert.Contains(level.Name, new[] { "h08_02", "h08_02_s" });
                    RoutePoint[] first = level.Name.EndsWith("_s")
                        ? [new(6.5, 3.5), new(6.5, .5), new(.5, 3.5)]
                        : [new(.5, 3.5), new(7.5, 2.5), new(.5, 3.5)];
                    Assert.Equal(first, escorts.Select(r => r.Segments.Last().Last()).ToArray());
                }
            }
        }
    }


    // 新表中首领从 (8,3) 出生，在 (7,4)、(1,4) 间折返；保留各地形两侧的折点以检验等长路取向。
    // 旧录像的 114 个三点巡逻片段另由 scripts/test-garrison-patrols.mjs 对照同一寻路器。
    [Theory]
    [InlineData("m01", "7,1 2,1 2,4", "6,4 6,1 2,1 2,4", "2,4 2,1 7,1")]
    [InlineData("m02", "7,2 4,2 4,4", "7,2 4,2 4,4", "4,4 4,2 7,2")]
    [InlineData("m03", "", "", "")]
    [InlineData("m04", "7,3 2,3 2,4", "6,4 6,3 2,3 2,4", "2,4 2,3 7,3")]
    [InlineData("m05", "5,4 5,1 3,1 3,4", "5,4 5,1 3,1 3,4", "3,4 3,1 5,1 5,4")]
    [InlineData("m06", "", "", "")]
    [InlineData("m09", "5,4 5,2 3,2 3,4", "5,4 5,2 3,2 3,4", "3,4 3,2 5,2 5,4")]
    [InlineData("m10", "7,2 4,2 4,4", "7,3 6,3 6,2 4,2 4,4", "4,4 4,2 7,2")]
    [InlineData("m11", "7,3 4,3 4,4", "7,3 4,3 4,4", "4,4 4,3 7,3")]
    [InlineData("m12", "3,4 3,3 1,3", "3,4 3,3 1,3", "1,3 3,3 3,4")]
    public void CurrentBossPatrolsVisitBothCheckpointsOnEachSide(string mapId, string left, string right, string back)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Data, "garrison_routes.json")));
        var levels = doc.RootElement.GetProperty("maps").GetProperty(mapId).GetProperty("levels");
        foreach (var level in levels.EnumerateObject())
        {
            var routes = level.Value.GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!;
            foreach (var route in routes.Where(r => r.Boss && r.Patrol))
            {
                var outward = route.Side == "right" ? right : left;
                var corners = $"8,3 7,3 7,4 {outward} 1,4 {back} 7,4";
                var expected = ExpandCells(corners.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p =>
                {
                    var xy = p.Split(',').Select(int.Parse).ToArray();
                    return (xy[0], xy[1]);
                }));
                var actual = ExpandCells(Assert.Single(route.Segments).Select(p => ((int)(p.Col + .5), (int)(p.Row + .5))));
                Assert.Equal(expected, actual);
            }
        }
    }

    [Fact]
    public void PredefinedCrateIsBlockedAndNoGroundRouteCrossesIt()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Data, "garrison_routes.json")));
        var map = doc.RootElement.GetProperty("maps").GetProperty("m03");
        Assert.False(map.GetProperty("bossWalkable")[2][3].GetBoolean());
        foreach (var level in map.GetProperty("levels").EnumerateObject()
            .Where(l => l.Name.StartsWith("h07_") || l.Name.StartsWith("h08_")))
            foreach (var route in level.Value.GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!
                .Where(r => r.Motion == "walk"))
                foreach (var segment in route.Segments)
                    Assert.DoesNotContain((3, 2), ExpandCells(segment.Select(p =>
                        (route.Side == "right" ? 16 - (int)(p.Col + .5) : (int)(p.Col + .5), (int)(p.Row + .5)))));
    }

    private static List<(int Col, int Row)> ExpandCells(IEnumerable<(int Col, int Row)> corners)
    {
        var points = corners.ToArray();
        var cells = new List<(int Col, int Row)> { points[0] };
        foreach (var end in points.Skip(1))
        {
            var start = cells[^1];
            Assert.True(start.Col == end.Col || start.Row == end.Row);
            while (start != end)
            {
                start = (start.Col + Math.Sign(end.Col - start.Col), start.Row + Math.Sign(end.Row - start.Row));
                cells.Add(start);
            }
        }
        return cells;
    }

    [Fact]
    public void BossRouteMarkersMatchLevelAndMode()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Data, "garrison_routes.json")));
        var maps = doc.RootElement.GetProperty("maps");
        var levels = maps.GetProperty("m01").GetProperty("levels");
        var multi = levels.GetProperty("h07_02").GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!;
        Assert.True(Assert.Single(multi, r => r.Boss && r.Side == "left").Patrol);
        Assert.Single(multi, r => r.Boss && r.Side == "right");
        var solo = levels.GetProperty("h07_02_s").GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!;
        Assert.Null(Assert.Single(solo, r => r.Boss).Side);
        foreach (var map in maps.EnumerateObject())
            foreach (var level in map.Value.GetProperty("levels").EnumerateObject()
                .Where(l => !l.Name.StartsWith("h07_") && !l.Name.StartsWith("h08_")))
                foreach (var route in level.Value.GetProperty("routes").Deserialize<EnemyRoute[]>(HostApi.JsonOptions)!)
                {
                    Assert.Null(route.Side);
                    Assert.False(route.Patrol);
                }
    }

    [Fact]
    public void BossBranchesTeleportsSpotsAndRoundSelection()
    {
        var store = new BoardRouteStore(Data);
        var projection = new BoardProjection([((0, 0), (0, 0)), ((6, 0), (1, 0)), ((0, 4), (0, 1)), ((6, 4), (1, 1))]);
        var board = new BoardMatch("m01", BoardCamera.Expanded, projection, 0);
        var multi = store.Find(board, 14, false, "enemy_9017_achunt", null)!;
        Assert.Equal(2, multi.Routes.Count(r => r.Boss));
        Assert.True(Assert.Single(multi.Routes, r => r.Boss && r.Side == "left").Patrol);
        Assert.Single(multi.Routes, r => r.Boss && r.Side == "right");
        Assert.All(multi.Routes.Where(r => r.Boss), r => Assert.True(r.Patrol));
        Assert.Single(store.Find(board, 14, true, "enemy_9017_achunt", null)!.Routes, r => r.Boss);
        var stationary = store.Find(board, 14, false, "enemy_9013_acstmk", null)!;
        Assert.NotEmpty(stationary.BossSpots);
        Assert.DoesNotContain(stationary.Routes, r => r.Boss);
        Assert.NotNull(store.Find(board, 15, true, "enemy_9017_achunt", null));
        Assert.Null(store.Find(board, 14, true, null, null));
        Assert.NotNull(store.Find(board, 1, true, null, null));
        Assert.NotNull(store.Find(board, 1, false, null, "mode_multi_normal"));
    }

    [Fact]
    public async Task RecognitionContinuesWhileDisabledAndRoutesPublishChangesOnceWhenEnabled()
    {
        string directory = Path.Combine(Path.GetTempPath(), "StrongholdAssistant.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var api = await HostApi.CreateAsync(Data, directory);
            api.InitializeBoardRoutes(Data);
            int calls = 0;
            var projection = new BoardProjection([((0, 0), (0, 0)), ((6, 0), (1, 0)), ((0, 4), (0, 1)), ((6, 4), (1, 1))]);
            BoardMatch? board = new("m01", BoardCamera.Expanded, projection, 0);
            api.RecognizeBoard = (_, _, _) => { calls++; return board; };
            var events = new List<BoardRoutes?>();
            api.BoardRoutesChanged += events.Add;
            var frame = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "shop-ui100-2000x1125.png"));
            var rest = new EconomyReading(1, null, null, null, true);
            api.ObserveBoardFrame(frame, rest);
            Assert.Equal(1, calls);
            Assert.Empty(events);
            api.BoardRoutesEnabled = true;
            api.ObserveBoardFrame(frame, rest); api.ObserveBoardFrame(frame, rest);
            Assert.Single(events);
            board = board with { MapId = "m02" };
            api.ObserveBoardFrame(frame, rest); api.ObserveBoardFrame(frame, rest);
            Assert.Single(events);
            Assert.Equal(1, calls);
            rest = rest with { Round = 2 };
            api.ObserveBoardFrame(frame, rest); api.ObserveBoardFrame(frame, rest);
            Assert.Equal(2, events.Count);
            api.ApplyRecognizedMatch(api.Match with { BossId = "enemy_9017_achunt" }, []);
            rest = rest with { Round = 14 };
            api.ObserveBoardFrame(frame, rest); api.ObserveBoardFrame(frame, rest);
            Assert.Equal(4, events.Count); // 换局先清除旧路线。
            api.ApplyRecognizedMatch(api.Match with { BossId = "enemy_9013_acstmk" }, []);
            api.ObserveBoardFrame(frame, rest); api.ObserveBoardFrame(frame, rest);
            Assert.Equal(6, events.Count);
            board = null;
            rest = rest with { Round = 15 };
            api.ObserveBoardFrame(frame, rest); api.ObserveBoardFrame(frame, rest);
            Assert.Equal(7, events.Count); Assert.Null(events[^1]);
            int before = calls;
            api.ObserveBoardFrame(frame, rest with { IsRest = false });
            api.BoardRoutesEnabled = false;
            api.ObserveBoardFrame(frame, rest);
            Assert.Equal(before + 1, calls);
        }
        finally { Directory.Delete(directory, true); }
    }
}
