using System.Text.Json.Serialization;

namespace ASPAssistant.Core.Models;

public record EquipmentDraw(string Pool, int Count);

public class TraitEntry
{
    [JsonPropertyName("traitType")]
    public string TraitType { get; set; } = "";

    [JsonPropertyName("traitDescription")]
    public string TraitDescription { get; set; } = "";

    // 获得棋子时从上游指定的装备池抽取；站位模拟只读取已经穿戴的装备。
    [JsonPropertyName("equipmentDraw")]
    public EquipmentDraw? EquipmentDraw { get; set; }
}

public class OperatorVariant
{
    [JsonPropertyName("traits")]
    public List<TraitEntry> Traits { get; set; } = [];
}

public class Operator
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("tier")]
    public int Tier { get; set; }

    [JsonPropertyName("obtain")]
    public string? Obtain { get; set; }

    [JsonPropertyName("inShopPool")]
    public bool InShopPool { get; set; } = true;

    [JsonPropertyName("previousCovenants")]
    public List<string> PreviousCovenants { get; set; } = [];

    // 旧录像仍可能读到已出池的棋子。
    [JsonIgnore]
    public bool HasShopAppearance => Obtain is null || !InShopPool;

    [JsonPropertyName("diy")]
    public bool Diy { get; set; }

    [JsonPropertyName("coreCovenants")]
    public List<string> CoreCovenants { get; set; } = [];

    /// <summary>Primary core covenant (first entry), empty string if none.</summary>
    [JsonIgnore]
    public string CoreCovenant => CoreCovenants.FirstOrDefault() ?? "";

    [JsonPropertyName("additionalCovenants")]
    public List<string> AdditionalCovenants { get; set; } = [];

    [JsonPropertyName("normal")]
    public OperatorVariant Normal { get; set; } = new();

    [JsonPropertyName("elite")]
    public OperatorVariant Elite { get; set; } = new();

    [JsonPropertyName("iconPath")]
    public string IconPath { get; set; } = "";
}
