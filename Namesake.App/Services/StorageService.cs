using Namesake.App.Capture;
using Namesake.Core;

namespace Namesake.App.Services;

/// <summary>
/// Writes captures to disk. A capture is saved the moment it is taken — the card
/// and AI renaming only ever rename the file afterwards, never gate its existence.
/// </summary>
public static class StorageService
{
    public sealed class SaveResult
    {
        public required string Path { get; init; }
        public required string BaseName { get; set; }
    }

    public static async Task<SaveResult> SaveAsync(ScreenImage image, string baseName)
    {
        var folder = SettingsService.Instance.Current.SaveFolder;
        Directory.CreateDirectory(folder);

        var fileName = UniqueName.EnsureUnique(baseName, ".png", candidate => File.Exists(Path.Combine(folder, candidate)));
        var path = Path.Combine(folder, fileName);

        using var stream = await image.EncodePngAsync();
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        await stream.AsStream().CopyToAsync(file);

        return new SaveResult { Path = path, BaseName = Path.GetFileNameWithoutExtension(fileName) };
    }

    /// <summary>Rename a saved capture in place. Returns the new path, or the old one if the rename failed.</summary>
    public static string Rename(string path, string newBaseName)
    {
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            var slug = Slugger.Slugify(newBaseName);
            if (slug.Length == 0) return path;

            var fileName = UniqueName.EnsureUnique(slug, ".png", candidate =>
                File.Exists(Path.Combine(folder, candidate)) &&
                !string.Equals(Path.Combine(folder, candidate), path, StringComparison.OrdinalIgnoreCase));

            var newPath = Path.Combine(folder, fileName);
            if (string.Equals(newPath, path, StringComparison.OrdinalIgnoreCase)) return path;
            File.Move(path, newPath);
            return newPath;
        }
        catch
        {
            return path;
        }
    }
}
