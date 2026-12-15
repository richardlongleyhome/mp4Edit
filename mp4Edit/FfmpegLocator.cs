namespace mp4Edit;

/// <summary>
/// Provides ffmpeg.exe. The app carries its own copy inside itself (an embedded resource), which is unpacked once
/// to %LocalAppData%\mp4Edit\ffmpeg and reused. If a build has no copy inside, it falls back to looking for an
/// installed ffmpeg (next to the app, on PATH, or where winget installs it).
/// </summary>
public static class FfmpegLocator
{
    private const string ResourcePrefix = "mp4Edit.ffmpeg.";
    private const string ExeResource = ResourcePrefix + "ffmpeg.exe";
    private static readonly string[] TextResources = ["LICENSE.txt", "SOURCE.txt"];

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Returns the path to a usable ffmpeg.exe, or null if there isn't one.</summary>
    public static async Task<string?> FindAsync() =>
        await Task.Run(UnpackBundled) ?? Search();

    /// <summary>Where the bundled copy is unpacked, and its licence files beside it.</summary>
    public static string BundleRoot => Path.Combine(LocalAppData, "mp4Edit", "ffmpeg");

    private static string? UnpackBundled()
    {
        var assembly = typeof(FfmpegLocator).Assembly;
        using var stream = assembly.GetManifestResourceStream(ExeResource);
        if (stream is null) return null;

        // One folder per bundled copy (named by its size), so a newer app version with a different ffmpeg
        // unpacks its own instead of using an old one.
        string dir = Path.Combine(BundleRoot, stream.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string exe = Path.Combine(dir, "ffmpeg.exe");
        try
        {
            if (File.Exists(exe) && new FileInfo(exe).Length == stream.Length)
                return exe;

            Directory.CreateDirectory(dir);
            // Unpack to a temporary name first, so a half-written file is never used.
            string temp = Path.Combine(dir, $"ffmpeg-{Guid.NewGuid():N}.tmp");
            using (var file = File.Create(temp))
                stream.CopyTo(file);
            try
            {
                File.Move(temp, exe, overwrite: true);
            }
            catch (IOException) when (File.Exists(exe) && new FileInfo(exe).Length == stream.Length)
            {
                // Another copy of the app unpacked it at the same moment.
                File.Delete(temp);
            }

            foreach (var name in TextResources)
            {
                using var text = assembly.GetManifestResourceStream(ResourcePrefix + name);
                if (text is null) continue;
                using var file = File.Create(Path.Combine(dir, name));
                text.CopyTo(file);
            }

            RemoveOtherVersions(dir);
            return exe;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void RemoveOtherVersions(string keep)
    {
        foreach (var dir in SafeDirectories(BundleRoot, "*"))
        {
            if (string.Equals(dir, keep, StringComparison.OrdinalIgnoreCase)) continue;
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Fallback for builds without a copy inside: look for an installed ffmpeg.</summary>
    private static string? Search()
    {
        foreach (var candidate in Candidates())
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static IEnumerable<string?> Candidates()
    {
        string appDir = AppContext.BaseDirectory;
        yield return Path.Combine(appDir, "ffmpeg.exe");
        yield return Path.Combine(appDir, "ffmpeg", "ffmpeg.exe");

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string trimmed = dir.Trim().Trim('"');
            if (trimmed.Length > 0)
                yield return SafeCombine(trimmed, "ffmpeg.exe");
        }

        yield return Path.Combine(LocalAppData, "Microsoft", "WinGet", "Links", "ffmpeg.exe");

        // winget installs Gyan's build under Packages\Gyan.FFmpeg_*\ffmpeg-*\bin\ffmpeg.exe
        string packages = Path.Combine(LocalAppData, "Microsoft", "WinGet", "Packages");
        foreach (var pkg in SafeDirectories(packages, "*FFmpeg*"))
            foreach (var inner in SafeDirectories(pkg, "*"))
                yield return Path.Combine(inner, "bin", "ffmpeg.exe");
    }

    private static string? SafeCombine(string dir, string file)
    {
        try { return Path.Combine(dir, file); }
        catch (ArgumentException) { return null; }
    }

    private static IEnumerable<string> SafeDirectories(string path, string pattern)
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path, pattern) : []; }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
}
