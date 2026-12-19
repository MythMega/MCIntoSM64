namespace MCintoSM64.Core.Models;

/// <summary>
/// One Minecraft block state: the namespaced id plus its properties.
/// Mirrors <c>sm64editor.structures.BlockState</c> (properties sorted by key).
/// </summary>
public sealed class BlockState : IEquatable<BlockState>
{
    public static readonly IReadOnlySet<string> AirNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "minecraft:air", "minecraft:cave_air", "minecraft:void_air",
        "minecraft:structure_void", "air", "cave_air",
    };

    public BlockState(string name, IEnumerable<KeyValuePair<string, string>>? props = null)
    {
        Name = name;
        var list = (props ?? Array.Empty<KeyValuePair<string, string>>())
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .ToList();
        Props = list;
        Key = list.Count == 0
            ? name
            : name + "[" + string.Join(",", list.Select(p => p.Key + "=" + p.Value)) + "]";
    }

    public string Name { get; }

    public IReadOnlyList<KeyValuePair<string, string>> Props { get; }

    /// <summary>Stable identity of name + properties, used for palette interning.</summary>
    public string Key { get; }

    public string Short
    {
        get
        {
            int colon = Name.LastIndexOf(':');
            return colon >= 0 ? Name[(colon + 1)..] : Name;
        }
    }

    public bool IsAir => AirNames.Contains(Name) || AirNames.Contains(Short);

    public string Prop(string key, string fallback = "")
    {
        foreach (var pair in Props)
        {
            if (pair.Key == key)
            {
                return pair.Value;
            }
        }

        return fallback;
    }

    /// <summary>Parse <c>minecraft:oak_stairs[facing=east,half=top]</c>.</summary>
    public static BlockState Parse(string text)
    {
        string source = (text ?? string.Empty).Trim();
        int bracket = source.IndexOf('[');
        if (bracket < 0)
        {
            return new BlockState(source);
        }

        string name = source[..bracket].Trim();
        string rest = source[(bracket + 1)..].TrimEnd(']');
        var props = new List<KeyValuePair<string, string>>();
        foreach (string item in rest.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = item.IndexOf('=');
            if (eq > 0)
            {
                props.Add(new KeyValuePair<string, string>(
                    item[..eq].Trim(), item[(eq + 1)..].Trim()));
            }
        }

        return new BlockState(name, props);
    }

    public bool Equals(BlockState? other) => other is not null && Key == other.Key;

    public override bool Equals(object? obj) => obj is BlockState other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Key);

    public override string ToString()
    {
        string shortName = Short;
        if (Props.Count == 0)
        {
            return shortName;
        }

        return shortName + "[" + string.Join(",", Props.Select(p => p.Key + "=" + p.Value)) + "]";
    }
}
