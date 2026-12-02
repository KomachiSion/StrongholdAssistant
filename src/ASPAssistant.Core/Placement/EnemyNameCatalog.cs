using System.Globalization;
using System.Text;

namespace ASPAssistant.Core.Placement;

internal sealed class EnemyNameCatalog
{
    internal sealed record Entry(string Id, string Name);
    private readonly Dictionary<string, string> _ids;
    private readonly Dictionary<string, string> _names;

    internal EnemyNameCatalog(Entry[] entries, IEnumerable<(string Alias, string Name)> aliases)
    {
        _ids = entries.GroupBy(e => e.Name).ToDictionary(g => g.Key, g => g.First().Id);
        _names = _ids.Keys.Select(n => (Alias: n, Name: n)).Concat(aliases)
            .Select(e => (Key: Key(e.Alias), e.Name)).Distinct().GroupBy(e => e.Key)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single().Name);
    }

    // 忽略排版字符并折合已知异体字，保留 α 等区分版本的字符。
    private static string Key(string name) => string.Concat(name.Normalize(NormalizationForm.FormKC)
        .Where(c => !char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format))
        .Replace('異', '异').Replace('變', '变').Replace('巖', '岩').Replace('茲', '兹');

    internal (string Name, string? Id) Resolve(string text)
    {
        var name = text.Trim();
        if (_ids.TryGetValue(name, out var id)) return (name, id);
        var key = Key(name);
        if (_names.TryGetValue(key, out var canonical)) return (canonical, _ids[canonical]);
        return (key.Length == 0 ? "" : name, null);
    }
}
