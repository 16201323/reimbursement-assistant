using System.IO;
using System.Windows.Media.Imaging;

namespace Reimbursement.Desktop.Services;

// Owned by one task on the Dispatcher thread; frozen images can be decoded off-thread.
internal sealed class PreviewImageCache(long byteBudget = 64L * 1024 * 1024)
{
    internal readonly record struct CacheKey(string Path, long Length, long ModifiedTicks, int Page);
    private sealed record Entry(CacheKey Key, BitmapSource Image, long Bytes);
    private readonly Dictionary<CacheKey, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _recent = [];
    private long _bytes;

    public static CacheKey Key(string path, int page)
    {
        var file = new FileInfo(path);
        return new(file.FullName.ToUpperInvariant(), file.Length, file.LastWriteTimeUtc.Ticks, page);
    }

    public bool TryGet(CacheKey key, out BitmapSource? image)
    {
        if (!_entries.TryGetValue(key, out var node)) { image = null; return false; }
        _recent.Remove(node); _recent.AddFirst(node); image = node.Value.Image; return true;
    }

    public void Put(CacheKey key, BitmapSource image)
    {
        if (!image.IsFrozen) throw new ArgumentException("预览缓存只接受冻结图像", nameof(image));
        long bytes = checked((long)image.PixelWidth * image.PixelHeight * Math.Max(4, (image.Format.BitsPerPixel + 7) / 8));
        if (bytes > byteBudget) return;
        if (_entries.Remove(key, out var prior)) { _bytes -= prior.Value.Bytes; _recent.Remove(prior); }
        while (_bytes + bytes > byteBudget && _recent.Last is { } last)
        { _entries.Remove(last.Value.Key); _bytes -= last.Value.Bytes; _recent.RemoveLast(); }
        _entries.Add(key, _recent.AddFirst(new Entry(key, image, bytes))); _bytes += bytes;
    }

    public void Clear() { _entries.Clear(); _recent.Clear(); _bytes = 0; }
}
