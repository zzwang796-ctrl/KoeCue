using System.IO;
using System.Text.Json;

namespace SubtitleForge;

public sealed record ProjectDocument(int Version, string? Video, long DurationMs, long PositionMs, string PreviewMode, SubtitleData[] Cues);

public static class ProjectFiles
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static ProjectDocument Load(string path)
    {
        var state = JsonSerializer.Deserialize<ProjectDocument>(File.ReadAllText(path));
        if (state is null || state.Version != 1 || state.Cues is null || state.DurationMs < 0 || state.PositionMs < 0 ||
            state.Cues.Any(row => row is null || row.Id == Guid.Empty || row.Original is null || row.Translation is null ||
                row.StartMs < 0 || row.EndMs <= row.StartMs) ||
            state.Cues.Select(row => row.Id).Distinct().Count() != state.Cues.Length)
        {
            throw new InvalidDataException("项目文件内容无效或版本不受支持。");
        }
        return state;
    }

    public static void Save(string path, ProjectDocument state)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, state, JsonOptions);
                output.Flush(true);
            }
            if (File.Exists(path))
                File.Replace(temporary, path, path + ".bak");
            else
                File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static string? MakeVideoReference(string projectPath, string? videoPath) =>
        videoPath is null ? null : Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, videoPath);

    public static string? ResolveVideoReference(string projectPath, string? videoReference) =>
        string.IsNullOrWhiteSpace(videoReference) ? null :
            Path.GetFullPath(videoReference, Path.GetDirectoryName(Path.GetFullPath(projectPath))!);
}
