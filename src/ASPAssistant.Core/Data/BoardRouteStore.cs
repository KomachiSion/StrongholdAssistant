using System.Text.Json;
using System.Text.RegularExpressions;
using ASPAssistant.Core.Models;

namespace ASPAssistant.Core.Data;

public sealed class BoardRouteStore
{
    private sealed record Battle(string? BossId, string Level);
    private sealed record Level(EnemyRoute[] Routes, RoutePoint[] BossSpots);
    private sealed record Map(Dictionary<string, Level> Levels, bool[][] Walkable, bool[][] BossWalkable);
    private sealed record Data(Dictionary<string, Dictionary<string, Battle[]>> Battles,
        Dictionary<string, string> BossIds, Dictionary<string, Map> Maps);
    private readonly Data _data;

    public BoardRouteStore(string directory) => _data = JsonSerializer.Deserialize<Data>(
        File.ReadAllText(Path.Combine(directory, "garrison_routes.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    private IEnumerable<Dictionary<string, Battle[]>> CatalogModes => _data.Battles
        .Where(p => Regex.IsMatch(p.Key, @"^mode_single_[0-9]+\z") ||
            (p.Key.StartsWith("mode_multi_", StringComparison.Ordinal) && !p.Key.EndsWith("_funny", StringComparison.Ordinal)))
        .Select(p => p.Value);

    public int[] BossRounds(string bossId) => CatalogModes.SelectMany(rounds => rounds)
        .Where(p => p.Value.Any(b => MatchesBoss(b, bossId)))
        .Select(p => int.Parse(p.Key)).Distinct().Order().ToArray();

    private bool MatchesBoss(Battle battle, string bossId) =>
        battle.BossId is not null && _data.BossIds.GetValueOrDefault(battle.BossId) == bossId;

    private string? FindBossLevel(IEnumerable<Dictionary<string, Battle[]>> modes, int round, bool solo, string bossId) =>
        modes.SelectMany(rounds => rounds.GetValueOrDefault(round.ToString()) ?? [])
            .FirstOrDefault(b => MatchesBoss(b, bossId) && b.Level.EndsWith("_s", StringComparison.Ordinal) == solo)?.Level;

    public BoardView? BossView(string bossId, string mapId, bool solo, int round)
    {
        if (!_data.Maps.TryGetValue(mapId, out var map) || FindBossLevel(CatalogModes, round, solo, bossId) is not { } level
            || !map.Levels.TryGetValue(level, out var battle)) return null;
        return new(mapId, round, true, solo, map.Walkable, map.BossWalkable, battle.Routes, battle.BossSpots, null);
    }

    public BoardView? View(string? mapId, int? round, bool solo, string? bossId, string? mode, string? side)
    {
        if (mapId is null || !_data.Maps.TryGetValue(mapId, out var map)) return null;
        bool boss = round is { } r && IsBossRound(r, solo, mode);
        // 小棋盘只取格坐标；复用覆盖层的关卡选择，不使用屏幕投影。
        var routes = round is { } n ? Find(new(mapId, BoardCamera.Collapsed, null!, 1), n, solo, bossId, mode) : null;
        return new(mapId, round, boss, solo, map.Walkable, map.BossWalkable,
            routes?.Routes ?? [], routes?.BossSpots ?? [], boss && !solo ? side : null);
    }

    public BoardRoutes? Find(BoardMatch board, int round, bool solo, string? bossId, string? mode)
        => Find(board, round, solo, bossId, mode, out _);

    // battles 由 activity_table 的模式回合列表生成。
    public int? LastRound(bool solo, string? mode) =>
        _data.Battles.TryGetValue(mode ?? (solo ? "mode_single_20" : "mode_multi_normal"), out var rounds)
            ? rounds.Keys.Select(int.Parse).Max() : null;

    public IEnumerable<(int Round, int SpawnRound, string[] Bosses)> Schedule(string mode)
    {
        if (!_data.Battles.TryGetValue(mode, out var rounds)) yield break;
        var stages = _data.Battles["mode_multi_normal"];
        foreach (var (key, battles) in rounds.OrderBy(p => int.Parse(p.Key)))
        {
            // 敌群表按常规关卡排列，极速第九回合已经使用第十四回合的首领关。
            string level = battles[0].Level.Replace("_s", "");
            var source = stages.FirstOrDefault(p => p.Value.Any(b => b.Level == level));
            if (source.Key != null)
                yield return (int.Parse(key), int.Parse(source.Key), battles.Where(b => b.BossId != null)
                    .Select(b => _data.BossIds[b.BossId!]).ToArray());
        }
    }

    public bool IsBossRound(int round, bool solo, string? mode) =>
        _data.Battles.TryGetValue(mode ?? (solo ? "mode_single_20" : "mode_multi_normal"), out var rounds)
        && rounds.TryGetValue(round.ToString(), out var battles) && battles.Any(b => !string.IsNullOrEmpty(b.BossId));

    public BoardRoutes? Find(BoardMatch board, int round, bool solo, string? bossId, string? mode, out string? reason)
    {
        reason = null;
        string key = mode ?? (solo ? "mode_single_20" : "mode_multi_normal");
        if (!_data.Battles.TryGetValue(key, out var rounds)) { reason = "缺模式"; return null; }
        if (!rounds.TryGetValue(round.ToString(), out var battles)) { reason = "关卡没找到"; return null; }
        string? level;
        if (battles.Any(b => !string.IsNullOrEmpty(b.BossId)))
        {
            if (bossId is null) { reason = "首领还没识别"; return null; }
            // 首领由识别的敌人 id 与单人/联机确定，不受默认模式的首领池限制。
            level = FindBossLevel(_data.Battles.Values, round, solo, bossId);
        }
        else level = battles.FirstOrDefault()?.Level;
        if (level is null || !_data.Maps.TryGetValue(board.MapId, out var map)
            || !map.Levels.TryGetValue(level, out var routes)) { reason = "关卡没找到"; return null; }
        return new(board.MapId, round, solo, bossId, routes.Routes, routes.BossSpots, board.Camera, board.Projection, board.PlayerSide);
    }
}
