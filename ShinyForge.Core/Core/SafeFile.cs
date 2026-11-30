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

    public static void WriteAllText(string path, string text, Encoding? encoding = null)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, encoding ?? Utf8NoBom);
        File.Move(tmp, path, overwrite: true);
    }
}
