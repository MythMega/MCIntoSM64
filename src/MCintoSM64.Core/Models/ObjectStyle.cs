namespace MCintoSM64.Core.Models;

/// <summary>Marker label, colour and radius used by both previews and the legend.</summary>
public static class ObjectStyle
{
    public sealed record Style(string Label, (byte R, byte G, byte B) Colour, int Radius, string Group = "");

    private static readonly Dictionary<string, Style> Styles = new(StringComparer.Ordinal)
    {
        ["spawn"] = new("S", (76, 175, 80), 9),
        ["coin"] = new("C", (255, 193, 7), 7),
        ["coincircle"] = new("C", (255, 214, 64), 7),
        ["coinline"] = new("C", (255, 214, 64), 7),
        ["redcoin"] = new("R", (229, 57, 53), 7),
        ["bluecoin"] = new("B", (66, 165, 245), 7),
        [ProjectNames.BlueCoinTrueKind] = new("B", (30, 136, 229), 7),
        ["star"] = new("*", (255, 235, 59), 9),
        ["oneup"] = new("1", (139, 195, 74), 8),
        ["heart"] = new("H", (239, 83, 80), 8),
        ["starbox"] = new("*", (255, 241, 118), 9),
        ["coinbox"] = new("10", (255, 183, 77), 8),
        ["shellbox"] = new("K", (161, 136, 127), 8),
        ["lifebox"] = new("1", (165, 214, 167), 8),
        ["redstar"] = new("*", (255, 112, 67), 9),
        [ProjectNames.RedstarSpotKind] = new("r", (255, 138, 101), 7),
        [ProjectNames.SecretKind] = new("?", (186, 104, 200), 9),
        [ProjectNames.SecretSpotKind] = new("s", (206, 147, 216), 7),
        ["shell"] = new("K", (121, 85, 72), 8),
        ["blueswitch"] = new("S", (2, 132, 199), 8),
        ["goomba"] = new("G", (121, 85, 72), 8),
        ["koopa"] = new("K", (102, 187, 106), 8),
        ["bobomb"] = new("O", (69, 90, 100), 8),
        ["spindrift"] = new("S", (129, 212, 250), 8),
        ["scuttlebug"] = new("S", (255, 138, 101), 8),
        ["snufit"] = new("S", (149, 117, 205), 8),
        ["thwomp"] = new("T", (120, 144, 156), 8),
        ["heaveho"] = new("H", (77, 182, 172), 8),
        ["flyguy"] = new("F", (240, 98, 146), 8),
        ["piranha"] = new("P", (198, 40, 40), 8),
        ["boo"] = new("B", (236, 239, 241), 8),
        ["amp"] = new("A", (255, 167, 38), 8),
        ["bulletbill"] = new("B", (84, 110, 122), 8),
        ["chuckya"] = new("C", (210, 150, 80), 8),
        ["spiny"] = new("S", (255, 171, 145), 8),
        ["montymole"] = new("M", (205, 170, 140), 8),
        ["flame"] = new("F", (255, 87, 34), 7),
        ["blueflame"] = new("F", (41, 121, 255), 7),
        [ProjectNames.SignKind] = new("P", (255, 224, 178), 8),
        ["teleporter"] = new("T", (0, 229, 255), 11),
        [ProjectNames.WarpPipeKind] = new("U", (46, 196, 132), 11),
        [ProjectNames.SecretTpKind] = new("t", (168, 85, 247), 9),
        ["whomp"] = new("W", (120, 113, 108), 9),
        ["giantgoomba"] = new("G", (124, 45, 18), 10),
        ["snowman"] = new("S", (186, 230, 253), 9),
        ["mri"] = new("i", (248, 250, 252), 9),
        ["swoop"] = new("v", (129, 140, 248), 8),
        ["bully"] = new("U", (30, 64, 175), 9),
        ["pokey"] = new("Y", (202, 138, 4), 9),
        ["moneybag"] = new("$", (180, 83, 9), 8),
        ["skeeter"] = new("k", (2, 132, 199), 8),
        ["bigbobomb"] = new("B", (31, 41, 55), 11),
        ["whompking"] = new("K", (87, 83, 78), 12),
        ["bigboo"] = new("O", (241, 245, 249), 11),
        ["bigmri"] = new("I", (226, 232, 240), 11),
        ["bigbully"] = new("L", (29, 78, 216), 11),
        ["eyerok"] = new("E", (214, 188, 250), 11),
        ["bigchillbully"] = new("C", (125, 211, 252), 11),
        ["blizzard"] = new("M", (147, 197, 253), 9),
        ["chillbully"] = new("c", (56, 189, 248), 9),
        ["fireball"] = new("o", (255, 87, 34), 7),
        ["crate"] = new("#", (161, 98, 7), 8),
        ["stake"] = new("|", (113, 63, 18), 8),
        ["tree"] = new("T", (22, 101, 52), 10),
        ["redblock"] = new("R", (220, 38, 38), 9),
        ["greenblock"] = new("G", (22, 163, 74), 9),
        ["blueblock"] = new("B", (37, 99, 235), 9),
    };

    /// <summary>Every object kind the editor can place, in catalogue order.</summary>
    public static IReadOnlyCollection<string> Kinds => Styles.Keys;

    public static Style For(string kind) =>
        Styles.TryGetValue(kind, out Style? style)
            ? style
            : new Style(kind.Length > 0 ? kind[..1].ToUpperInvariant() : "?", (200, 200, 200), 7);
}
