namespace MCintoSM64.Core.Models;

/// <summary>
/// Coins one zone can give, like the Python "infos pièces" panel.
/// A coin line holds 5 coins, a coin circle 8, a coin box 10. The panel
/// counts one per red coin and five per blue or switch coin, so the line
/// "50 + 8 + 0 (15 IP)" adds up to 133; every enemy has its own value
/// (<see cref="ProjectNames.MobCoinValues"/>).
/// </summary>
public sealed record CoinReport(
    int Yellow,
    int Red,
    int Blue,
    int BlueSwitch,
    int Enemy,
    int FreeValue,
    int Total)
{
    /// <summary>A value is green from 100, yellow when the level reaches 100 with it, red below.</summary>
    public int FreeRank => Rank(FreeValue, Total);

    public int EnemyRank => Rank(Enemy, Total);

    public int TotalRank => Rank(Total, Total);

    public static CoinReport Of(Zone zone)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (PlacedObject obj in zone.Objects)
        {
            counts[obj.Kind] = counts.TryGetValue(obj.Kind, out int n) ? n + 1 : 1;
        }

        int Count(string kind) => counts.TryGetValue(kind, out int n) ? n : 0;

        // a broken crate spawns one yellow coin, like the engine's breakable box
        int yellow = Count("coin") + (Count("coinline") * 5)
                     + (Count("coincircle") * 8) + (Count("coinbox") * 10)
                     + Count("crate");
        int red = Count("redcoin");
        int blue = Count(ProjectNames.BlueCoinTrueKind);
        int blueSwitch = Count("bluecoin");
        int enemy = ProjectNames.MobCoinValues.Sum(pair => pair.Value * Count(pair.Key));
        // one per red coin, five per blue coin, the switch coins included:
        // 50 yellow + 8 red + 15 switch = 133, like the panel shows
        int free = yellow + red + ((blue + blueSwitch) * 5);
        return new CoinReport(yellow, red, blue, blueSwitch, enemy, free, free + enemy);
    }

    /// <summary>0 = red, 1 = yellow, 2 = green.</summary>
    public static int Rank(int value, int sum) => value >= 100 ? 2 : sum >= 100 ? 1 : 0;
}
