using Microsoft.Extensions.Caching.Memory;
using PDFtoImage;
using SkiaSharp;

namespace Lisible;

public sealed class PreviewStore(ILogger<PreviewStore> logger) : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 40 * 1024 * 1024 });
    private sealed record Entry(byte[] Pdf, int Pages);
    public Guid Add(byte[] bytes, int pageCount)
    {
        var key = Guid.NewGuid();
        cache.Set(key, new Entry(bytes, pageCount), new MemoryCacheEntryOptions().SetSize(bytes.Length)
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(15)));
        return key;
    }
    public Box[]? LocateSelection(Guid key, int start, int end, PdfAudit auditor)
    {
        if (!cache.TryGetValue<Entry>(key, out var document) || document is null) return null;
        try
        {
            using var stream = new MemoryStream(document.Pdf, writable: false);
            return auditor.LocateSelection(stream, start, end);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning("Repérage PDF indisponible ({ErrorType}).", ex.GetType().Name);
            return [];
        }
    }

    public byte[]? Render(Guid key, int page)
    {
        if (!cache.TryGetValue<Entry>(key, out var document) || document is null || page < 1 || page > document.Pages)
            return null;
        try
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return null;
            using var stream = new MemoryStream(document.Pdf, writable: false);
            using var bitmap = Conversion.ToImage(pdfStream: stream, page: page - 1,
                options: new RenderOptions(Dpi: 95));
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning("Aperçu PDF indisponible ({ErrorType}).", ex.GetType().Name);
            return null;
        }
    }
    public void Dispose() => cache.Dispose();
}