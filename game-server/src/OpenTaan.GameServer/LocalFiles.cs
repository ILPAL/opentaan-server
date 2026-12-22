namespace OpenTaan.GameServer;

/// <summary>Finds the files a setting names that whoever runs the server keeps beside it, never in the repository.</summary>
internal static class LocalFiles
{
    /// <summary>
    /// The full path of <paramref name="file"/>, or null when there is no such file. A
    /// relative path is looked for in <paramref name="contentRoot"/> and then in each folder
    /// above it, so it is found whichever folder the server is started from.
    /// </summary>
    public static string? Locate(string file, string contentRoot) => Find(file, contentRoot, File.Exists);

    /// <summary>
    /// The full path of the file or the folder <paramref name="path"/> names, found as
    /// <see cref="Locate"/> finds a file, or null when there is neither.
    /// </summary>
    public static string? LocateFileOrFolder(string path, string contentRoot) =>
        Find(path, contentRoot, candidate => File.Exists(candidate) || Directory.Exists(candidate));

    private static string? Find(string path, string contentRoot, Func<string, bool> exists)
    {
        if (Path.IsPathRooted(path))
        {
            return exists(path) ? path : null;
        }

        for (var folder = new DirectoryInfo(contentRoot); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, path);
            if (exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
