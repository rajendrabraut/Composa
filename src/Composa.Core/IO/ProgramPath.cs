namespace Composa.IO;

/// <summary>
/// Finds an installed program. Started by its bare name, one of the same name in the current folder would be run
/// first, and the current folder can be the one a downloaded picture was opened from.
/// </summary>
public static class ProgramPath
{
    /// <summary>The program's full path from the PATH, or null when no absolute folder on it has one.</summary>
    /// <param name="path">Stands in for the PATH in tests.</param>
    public static string? Find(string name, string? path = null) =>
        (path ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(folder => folder.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? name + ".exe" : name))
            .FirstOrDefault(File.Exists);
}
