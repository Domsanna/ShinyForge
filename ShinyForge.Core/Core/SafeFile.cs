using System.Text;

namespace ShinyForge.Core;

/// <summary>
/// Writes a file so that it's always either the old one or the whole new one: the text goes to "name.tmp" first, which then
/// replaces the file in one step. A crash, a full disk or the PC switching off in the middle can't leave half a settings file,
/// hunt list or bot config behind. The one way ShinyForge saves its own data files.
/// </summary>
public static class SafeFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>A data file that couldn't be read: a copy is kept beside it, because the next save replaces it with the defaults.</summary>
    public static void KeepUnreadable(string path)
    {
        var keep = $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
        try { File.Copy(path, keep, overwrite: true); AppPaths.Log($"{Path.GetFileName(path)} couldn't be read: kept as {Path.GetFileName(keep)}"); }
        catch (Exception e) { AppPaths.Log($"Keeping a copy of {Path.GetFileName(path)}: {e.Message}"); }
    }

    public static void WriteAllText(string path, string text, Encoding? encoding = null)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, encoding ?? Utf8NoBom);
        // a virus scanner or the search index may hold a file open for a moment right after it was written
        for (var i = 0; ; i++)
            try { File.Move(tmp, path, overwrite: true); return; }
            catch (Exception e) when (i < 20 && (e is IOException or UnauthorizedAccessException) && File.Exists(tmp)) { Thread.Sleep(50); }
    }
}
