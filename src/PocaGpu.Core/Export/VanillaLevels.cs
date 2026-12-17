namespace PocaGpu.Core.Export;

/// <summary>
/// A vanilla level that a zone can replace. The folder is the built-in
/// <c>levels/&lt;folder&gt;/</c> source name; the engine compiles the mod's
/// <c>levels/&lt;folder&gt;/script.c</c> into <c>level_&lt;folder&gt;_entry</c>
/// and DynOS overrides the vanilla script of the same name.
/// </summary>
/// <param name="Folder">Vanilla source folder, for example <c>bob</c>.</param>
/// <param name="LevelConst">Engine constant, for example <c>LEVEL_BOB</c>.</param>
/// <param name="Course">Course slot 1..15, or 0 for the hub.</param>
public sealed record VanillaLevel(string Folder, string LevelConst, int Course);

/// <summary>
/// Option B: a zone does not create a new level, it replaces a vanilla entry.
/// The 15 course zones replace BOB..RR; the hub replaces the castle grounds.
/// The engine then handles death, Exit level, Exit to Castle, stars, coins,
/// game over and the save file with the vanilla numbers, without Lua hooks.
/// </summary>
public static class VanillaLevels
{
    /// <summary>The hub zone replaces the castle grounds (the game's entry level).</summary>
    public static readonly VanillaLevel Hub =
        new("castle_grounds", "LEVEL_CASTLE_GROUNDS", 0);

    // Course slot -> vanilla level. The order is COURSE_BOB..COURSE_RR;
    // the folder and the constant must match levels/level_defines.h.
    private static readonly VanillaLevel[] CourseTable =
    {
        new("bob", "LEVEL_BOB", 1),
        new("wf", "LEVEL_WF", 2),
        new("jrb", "LEVEL_JRB", 3),
        new("ccm", "LEVEL_CCM", 4),
        new("bbh", "LEVEL_BBH", 5),
        new("hmc", "LEVEL_HMC", 6),
        new("lll", "LEVEL_LLL", 7),
        new("ssl", "LEVEL_SSL", 8),
        new("ddd", "LEVEL_DDD", 9),
        new("sl", "LEVEL_SL", 10),
        new("wdw", "LEVEL_WDW", 11),
        new("ttm", "LEVEL_TTM", 12),
        new("thi", "LEVEL_THI", 13),
        new("ttc", "LEVEL_TTC", 14),
        new("rr", "LEVEL_RR", 15),
    };

    /// <summary>All 15 replaced courses, in save-slot order.</summary>
    public static IReadOnlyList<VanillaLevel> Courses => CourseTable;

    /// <summary>The vanilla level for a course slot (1..15), or null.</summary>
    public static VanillaLevel? ForCourse(int course) =>
        course >= 1 && course <= CourseTable.Length ? CourseTable[course - 1] : null;

    /// <summary>True for a folder this exporter can have written.</summary>
    public static bool IsKnownFolder(string folder) =>
        folder == Hub.Folder
        || CourseTable.Any(level => string.Equals(level.Folder, folder, StringComparison.Ordinal));
}
