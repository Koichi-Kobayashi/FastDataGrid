using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace FastDataGrid.Gallery;

internal sealed record GalleryColumnLayouts(
    int DatasetIndex, int ColumnCount, Dictionary<string, FastDataGridColumnState[]> Profiles)
{
    internal static GalleryColumnLayouts Load(string? path)
    {
        if (path is not null && File.Exists(path))
            try
            {
                using var stream = File.OpenRead(path);
                if (JsonSerializer.Deserialize<GalleryColumnLayouts>(stream) is { Profiles: not null } layouts)
                    return layouts;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                Trace.WriteLine(error);
            }
        return new(0, 7, []);
    }

    internal void Save(string? path)
    {
        if (path is null) return;
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Finish writing before replacing the previous settings file so a failed write leaves it readable.
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, this);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine(error);
            try { File.Delete(temporary); }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine(cleanupError);
            }
        }
    }
}
