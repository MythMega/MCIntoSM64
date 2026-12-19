using System.Globalization;
using System.Text;

namespace MCintoSM64.Core.Models;

/// <summary>Zone naming and object-kind tables shared by the editor and the exporter.</summary>
public static class ProjectNames
{
    public const int ZoneNameMax = 24;
    public const string ZoneNameFallback = "zone";
    public const string RedstarSpotKind = "redstarspot";
    public const string SecretKind = "secret";
    public const string SecretSpotKind = "secretspot";
    public const string SignKind = "sign";
    public const string BlueCoinTrueKind = "bluecoin_true";
    public const string BlueCoinHiddenKind = "bluecoin";

    public const string WarpPipeKind = "warppipe";

    /// <summary>Base-game style pad: standing still on it warps inside the zone.</summary>
    public const string SecretTpKind = "secrettp";

    public static readonly string[] ObjectKinds =
    {
        "spawn", "coin", "coincircle", "coinline", "redcoin",
        BlueCoinHiddenKind, BlueCoinTrueKind,
        "star", "oneup",
        "heart", "starbox", "coinbox", "shellbox", "lifebox",
        "redstar", RedstarSpotKind, SecretKind, SecretSpotKind,
        "shell", "goomba", "koopa", "bobomb", "spindrift",
        "scuttlebug", "snufit", "thwomp", "heaveho", "blueswitch",
        "flyguy", "piranha", "boo", "amp", "bulletbill", "chuckya",
        "spiny", "montymole",
        // decor props: Décor palette and icon menu category (snowman is decor)
        "flame", "blueflame", "tree", "crate", "fireball", "stake", "snowman",
        // enemies added from the vanilla actor list
        "whomp", "giantgoomba", "mri", "swoop", "bully",
        "pokey", "moneybag", "skeeter", "blizzard", "chillbully",
        // bosses
        "bigbobomb", "whompking", "bigboo", "bigmri", "bigbully", "eyerok",
        "bigchillbully",
        // objects
        "redblock", "greenblock", "blueblock", WarpPipeKind,
        SignKind, "teleporter", SecretTpKind,
    };

    public static readonly string[] GoalKinds =
    {
        "coin", "coincircle", "coinline", "coinbox", "redcoin",
        BlueCoinTrueKind, "bluecoin", "blueswitch", "star", "starbox",
        "redstar", RedstarSpotKind, SecretKind, SecretSpotKind,
    };

    public static readonly string[] MarkerKinds =
    {
        "spawn", "teleporter", WarpPipeKind, SecretTpKind, RedstarSpotKind, SecretSpotKind,
    };

    /// <summary>The kinds that warp a player into another zone.</summary>
    public static bool IsWarp(string kind) =>
        kind is "teleporter" or WarpPipeKind;

    /// <summary>Channel name forced to lowercase ASCII, as stored in the project.</summary>
    public static string NormalizeChannel(string channel)
    {
        var builder = new StringBuilder();
        bool lastUnderscore = false;
        foreach (char c in (channel ?? string.Empty).ToLowerInvariant())
        {
            if (c < 128 && char.IsLetterOrDigit(c))
            {
                builder.Append(c);
                lastUnderscore = false;
            }
            else if (!lastUnderscore)
            {
                builder.Append('_');
                lastUnderscore = true;
            }
        }

        string text = builder.ToString().Trim('_');
        return text.Length > 24 ? text[..24].TrimEnd('_') : text;
    }

    public static readonly string[] RotatableKinds =
    {
        "spawn", "teleporter", WarpPipeKind, "coinline", SignKind,
        "goomba", "koopa", "bobomb", "spindrift", "scuttlebug", "snufit",
        "thwomp", "heaveho", "flyguy", "piranha", "boo", "amp",
        "bulletbill", "chuckya", "spiny", "montymole",
        "whomp", "giantgoomba", "snowman", "mri", "swoop", "bully",
        "pokey", "moneybag", "skeeter", "blizzard", "chillbully",
        "bigbobomb", "whompking", "bigboo", "bigmri", "bigbully", "eyerok",
        "bigchillbully",
    };

    public static readonly string[] EnemyKinds =
    {
        "goomba", "koopa", "bobomb", "spindrift", "scuttlebug",
        "snufit", "thwomp", "heaveho", "flyguy", "piranha", "boo",
        "amp", "bulletbill", "chuckya", "spiny", "montymole",
        "whomp", "giantgoomba", "mri", "swoop", "bully",
        "pokey", "moneybag", "skeeter", "blizzard", "chillbully",
    };

    public static readonly string[] BossKinds =
    {
        "bigbobomb", "whompking", "bigboo", "bigmri", "bigbully", "eyerok",
        "bigchillbully",
    };

    private static readonly IReadOnlySet<string> EnemyAndBossKinds =
        new HashSet<string>(EnemyKinds.Concat(BossKinds), StringComparer.Ordinal);

    /// <summary>True for an enemy kind or a boss kind.</summary>
    public static bool IsEnemy(string kind) => EnemyAndBossKinds.Contains(kind);

    /// <summary>True for markers that drop to the floor on import: enemies, bosses and the snowman.</summary>
    public static bool DropsToFloor(string kind) => IsEnemy(kind) || kind == "snowman";

    public static readonly string[] DecorKinds =
    {
        "flame", "blueflame", "tree", "crate", "fireball", "stake", "snowman",
    };

    /// <summary>Kinds of the Objets picker: every kind that is not in another picker.</summary>
    public static readonly string[] ItemKinds = ObjectKinds
        .Where(kind => !EnemyKinds.Contains(kind)
                       && !DecorKinds.Contains(kind)
                       && !BossKinds.Contains(kind)
                       && !GoalKinds.Contains(kind))
        .ToArray();

    /// <summary>
    /// Coins one defeated enemy gives, checked against the SM64CoopDX C source
    /// (<c>numLootCoins</c> of each hitbox or <c>SET_INT(oNumLootCoins, …)</c>):
    /// goomba 1, bob-omb 1 (<c>bobomb.inc.c</c>), spindrift 3, scuttlebug 3,
    /// snufit 2, fly guy 2, chuckya 5, piranha 5 (blue coin), boo 1 (a Boo
    /// carries a coin inside it, <c>behavior_data.c</c>). Thwomp, heave-ho, amp,
    /// bullet bill, spiny and monty mole give none. The koopa is set to 5 for
    /// the blue coin it gives in play; the C code only shows a 1-coin shell.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> MobCoinValues =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["goomba"] = 1, ["koopa"] = 5, ["bobomb"] = 1, ["spindrift"] = 3,
            ["scuttlebug"] = 3, ["snufit"] = 2, ["thwomp"] = 0, ["heaveho"] = 0,
            ["flyguy"] = 2, ["piranha"] = 5, ["boo"] = 1, ["amp"] = 0,
            ["bulletbill"] = 0, ["chuckya"] = 5, ["spiny"] = 0, ["montymole"] = 0,
            // values given by the user for the second enemy batch; a boss drops
            // a key or a star, not coins
            ["whomp"] = 10, ["giantgoomba"] = 5, ["snowman"] = 3, ["mri"] = 5,
            ["swoop"] = 1, ["bully"] = 1, ["pokey"] = 5, ["moneybag"] = 5,
            ["skeeter"] = 3,
            // Mr. Blizzard drops 3 coins (numLootCoins); the small chill bully
            // drops 1 like the small bully (bully_act_level_death)
            ["blizzard"] = 3, ["chillbully"] = 1,
            ["bigbobomb"] = 0, ["whompking"] = 0, ["bigboo"] = 0, ["bigmri"] = 0,
            ["bigbully"] = 0, ["eyerok"] = 0, ["bigchillbully"] = 0,
        };

    /// <summary>Lowercase ASCII zone name usable as a chat-command argument.</summary>
    public static string SanitizeZoneName(string name, string fallback = ZoneNameFallback)
    {
        string decomposed = (name ?? string.Empty).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        string ascii = new string(builder.ToString()
            .Where(c => c < 128)
            .Select(char.ToLowerInvariant)
            .ToArray());
        var cleaned = new StringBuilder();
        bool lastUnderscore = false;
        foreach (char c in ascii)
        {
            if (char.IsLetterOrDigit(c))
            {
                cleaned.Append(c);
                lastUnderscore = false;
            }
            else if (!lastUnderscore)
            {
                cleaned.Append('_');
                lastUnderscore = true;
            }
        }

        string text = cleaned.ToString().Trim('_');
        if (text.Length == 0)
        {
            text = fallback;
        }

        if (!char.IsLetter(text[0]))
        {
            text = "z_" + text;
        }

        if (text.Length <= ZoneNameMax)
        {
            return text;
        }

        string cut = text[..ZoneNameMax].TrimEnd('_');
        return cut.Length > 0 ? cut : fallback;
    }

    public static string UniqueZoneName(string name, IReadOnlyCollection<string> taken)
    {
        var set = new HashSet<string>(taken, StringComparer.Ordinal);
        string baseName = SanitizeZoneName(name);
        if (!set.Contains(baseName))
        {
            return baseName;
        }

        for (int index = 2; index < 1000; index++)
        {
            string suffix = "_" + index;
            int keep = Math.Max(1, ZoneNameMax - suffix.Length);
            string candidate = baseName[..Math.Min(baseName.Length, keep)].TrimEnd('_') + suffix;
            if (!set.Contains(candidate))
            {
                return candidate;
            }
        }

        return baseName;
    }
}
