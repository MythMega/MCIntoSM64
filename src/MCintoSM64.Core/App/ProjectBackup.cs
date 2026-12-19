using System.Globalization;
using System.Text;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.App;

/// <summary>What a backup remembers about the project it came from.</summary>
public sealed record BackupInfo(string BackupPath, string ProjectPath, string Name, DateTime SavedAt);

/// <summary>
/// Last-resort copy of the open project. The editor writes it to the profile
/// folder every three modifications and when a modified project is closed
/// without being saved, so a crash never loses the work. The previous backup
/// stays on disk until an explicit save (or an unreadable file is dropped).
/// </summary>
public sealed class ProjectBackup
{
    public const string ProjectFile = "backup.sm64proj";
    public const string InfoFile = "backup.info";

    public ProjectBackup(string? directory = null)
    {
        Dir = directory ?? Path.Combine(AppPaths.ConfigDir(), "backup");
    }

    public string Dir { get; }

    public string FilePath => Path.Combine(Dir, ProjectFile);

    public string InfoPath => Path.Combine(Dir, InfoFile);

    public bool Exists => File.Exists(FilePath);

    /// <summary>Write the project and its origin, replacing the previous backup atomically.</summary>
    public BackupInfo Save(Project project, string? projectPath)
    {
        Directory.CreateDirectory(Dir);
        string json = project.Serialize();
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, FilePath, true);

        var info = new BackupInfo(FilePath, projectPath ?? "", project.Name, DateTime.Now);
        string infoTmp = InfoPath + ".tmp";
        var text = new StringBuilder();
        text.AppendLine("project=" + info.ProjectPath);
        text.AppendLine("name=" + info.Name.Replace("\r", " ").Replace("\n", " "));
        text.AppendLine("saved=" + info.SavedAt.ToString("O", CultureInfo.InvariantCulture));
        File.WriteAllText(infoTmp, text.ToString(), new UTF8Encoding(false));
        File.Move(infoTmp, InfoPath, true);
        return info;
    }

    /// <summary>The backup of an earlier session, or null when there is none.</summary>
    public BackupInfo? Read()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        string projectPath = "";
        string name = "";
        DateTime savedAt = File.GetLastWriteTime(FilePath);
        try
        {
            if (File.Exists(InfoPath))
            {
                foreach (string raw in File.ReadAllLines(InfoPath, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = raw[..eq].Trim();
                    string value = raw[(eq + 1)..].Trim();
                    if (key == "project")
                    {
                        projectPath = value;
                    }
                    else if (key == "name")
                    {
                        name = value;
                    }
                    else if (key == "saved"
                             && DateTime.TryParse(value, CultureInfo.InvariantCulture,
                                 DateTimeStyles.RoundtripKind, out DateTime parsed))
                    {
                        savedAt = parsed;
                    }
                }
            }
        }
        catch (Exception)
        {
            // the sidecar is optional: the project file alone is enough
        }

        if (name.Length == 0)
        {
            try
            {
                name = Project.Load(FilePath).Name;
            }
            catch (Exception)
            {
                name = "projet";
            }
        }

        return new BackupInfo(FilePath, projectPath, name, savedAt);
    }

    /// <summary>Forget the backup: explicit save, new project, or the user declined it.</summary>
    public void Clear()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                File.Delete(FilePath);
            }
        }
        catch (Exception)
        {
            // a locked file must not stop the editor
        }

        try
        {
            if (File.Exists(InfoPath))
            {
                File.Delete(InfoPath);
            }
        }
        catch (Exception)
        {
            // a locked file must not stop the editor
        }
    }
}
