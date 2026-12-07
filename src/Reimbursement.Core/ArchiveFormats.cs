public static class ArchiveFormats
{
    public static bool Supports(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".rar";
}
