using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Lisible;

public sealed record Box(int Page, double X, double Y, double Width, double Height);
public sealed record Repetition(string Line, int Count, int[] Pages, Box[] Locations)
{
    public int OverlapGroups { get; init; }
}
public sealed record Audit(string FileName, int PageCount, int WordCount, string Text, Repetition[] Repetitions, string[] Warnings)
{
    public ReadingPage[] Reading { get; init; } = [];
}


public sealed partial class PdfAudit
{
    public const int MaxFileBytes = 10 * 1024 * 1024;
    private const int MaxPages = 25;
    private const int MaxCharacters = 150_000;

    public Audit Analyze(Stream pdf, string fileName, bool includeLocations = true)
    {
        if (!pdf.CanSeek || pdf.Length < 5 || pdf.Length > MaxFileBytes)
            throw new InvalidDataException("Choisis un PDF de 10 Mo maximum.");
        Span<byte> header = stackalloc byte[5];
        pdf.ReadExactly(header);
        if (!header.SequenceEqual("%PDF-"u8))
            throw new InvalidDataException("Ce fichier ne ressemble pas à un PDF.");
        pdf.Position = 0;
        using var document = PdfDocument.Open(pdf);
        if (document.NumberOfPages is < 1 or > MaxPages)
            throw new InvalidDataException("Choisis un PDF de 1 à 25 pages.");
        var pages = new List<string>();
        var indexedPages = new List<Page>();
        var length = 0;
        foreach (var page in document.GetPages())
        {
            var text = ContentOrderTextExtractor.GetText(page);
            if (text.Length > MaxCharacters - length)
                throw new InvalidDataException("Ce document contient trop de texte pour cette première version.");
            pages.Add(text);
            if (includeLocations) indexedPages.Add(page);
            length += text.Length;
        }
        var result = Build(fileName, pages);
        if (!includeLocations) return result;
        var index = indexedPages.Select(p => new PageIndex(p)).ToArray();
        var known = result.Repetitions.Select(r => Normalize(r.Line)).ToHashSet(StringComparer.Ordinal);
        // The text extractor can concatenate glyphs drawn at the exact same position.
        // Discover these strictly by repeated glyph runs with coincident geometry.
        var extra = indexedPages.SelectMany(p => PdfLayout.Lines(p))
            .Where(item => IsCandidate(item.Text))
            .GroupBy(item => Normalize(item.Text), StringComparer.Ordinal)
            .Where(g => !known.Contains(g.Key))
            .Select(g => (Group: g, Areas: g.Select(item => item.Area).Take(150).ToArray()))
            .Select(x => (x.Group, x.Areas, Overlaps: PdfLayout.OverlapGroups(x.Areas)))
            .Where(x => x.Overlaps > 0)
            .Select(x => new Repetition(x.Group.First().Text, x.Group.Count(),
                x.Areas.Select(a => a.Page).Distinct().ToArray(), x.Areas.Distinct().Take(50).ToArray())
                { OverlapGroups = x.Overlaps }).ToArray();
        var repetitions = result.Repetitions.Take(25)
            .Select(r =>
            {
                var raw = r.Pages.SelectMany(p => index[p - 1].Locate(r.Line, p)).Take(150).ToArray();
                return r with { Locations = raw.Distinct().Take(50).ToArray(), OverlapGroups = PdfLayout.OverlapGroups(raw) };
            })
            .Concat(result.Repetitions.Skip(25)).Concat(extra)
            .OrderByDescending(r => r.OverlapGroups > 0).ThenByDescending(r => r.Count)
            .ThenBy(r => r.Line, StringComparer.OrdinalIgnoreCase).ToArray();
        return result with { Repetitions = repetitions, Reading = indexedPages.Select(PdfLayout.Read).ToArray() };
    }

    internal static Audit Build(string name, IReadOnlyList<string> pages)
    {
        var warnings = new List<string>();
        var noText = pages.Select((text, index) => (text, index))
            .Where(x => !x.text.Any(char.IsLetterOrDigit)).Select(x => x.index + 1).ToArray();
        if (noText.Length > 0) warnings.Add($"Aucun texte lisible sur les pages {string.Join(", ", noText)}. Le PDF peut contenir des images ou des pages vides ; cette version ne fait pas d’OCR.");
        var lines = pages.SelectMany((text, index) => SplitLines(text)
            .Select(line => (Value: line.Trim(), Page: index + 1)))
            .Where(x => IsCandidate(x.Value));
        var repetitions = lines.GroupBy(x => Normalize(x.Value), StringComparer.Ordinal)
            .Where(g => g.Count() >= 2)
            .Select(g => new Repetition(g.First().Value, g.Count(), g.Select(x => x.Page).Distinct().ToArray(), []))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Line, StringComparer.OrdinalIgnoreCase).ToArray();
        if (repetitions.Any(x => x.Pages.Length == 1))
            warnings.Add("Des lignes se répètent sur une même page. Vérifie si elles sont effectivement visibles : une répétition seule ne prouve pas qu’un texte est masqué.");
        var text = string.Join("\n\n", pages.Select((page, i) => $"--- Page {i + 1} ---\n{DisplayText(page)}"));
        return new Audit(name, pages.Count, pages.Sum(x => Words().Count(x)), text, repetitions, warnings.ToArray());
    }

    private static string DisplayText(string text) => text.Trim().ReplaceLineEndings("\n");

    public Box[] LocateSelection(Stream pdf, int start, int end)
    {
        if (start < 0 || end <= start || end > MaxCharacters + 1000) return [];
        using var document = PdfDocument.Open(pdf);
        var boxes = new List<Box>();
        var offset = 0;
        foreach (var page in document.GetPages())
        {
            var text = DisplayText(ContentOrderTextExtractor.GetText(page));
            offset += $"--- Page {page.Number} ---\n".Length;
            if (end > offset && start < offset + text.Length)
                boxes.AddRange(new PageIndex(page).LocateOffsets(text, Math.Max(0, start - offset),
                    Math.Min(text.Length, end - offset)));
            offset += text.Length + 2;
            if (offset >= end) break;
        }
        return boxes.ToArray();
    }

    // The string follows glyph paint order. Keep a character-to-glyph index instead of
    // trying to reconstruct visual reading order by sorting columns.
    private sealed class PageIndex
    {
        private readonly Page page;
        private readonly string sequence;
        private readonly List<Letter> byCharacter = [];
        internal PageIndex(Page page)
        {
            this.page = page;
            var builder = new StringBuilder();
            foreach (var glyph in page.Letters)
            {
                if (builder.Length >= MaxCharacters) break;
                var value = Compact(glyph.Value);
                builder.Append(value);
                foreach (var _ in value) byCharacter.Add(glyph);
            }
            sequence = builder.ToString();
        }

        internal IEnumerable<Box> LocateOffsets(string text, int start, int end)
        {
            // ContentOrderTextExtractor only inserts whitespace on ordinary text pages.
            // Verify the whole sequence before trusting ordinal positions, including repeated text.
            if (Compact(text) != sequence) yield break;
            var from = Compact(text[..start]).Length;
            var to = Compact(text[..end]).Length;
            if (to <= from || to > byCharacter.Count) yield break;
            var selected = byCharacter.GetRange(from, to - from).Distinct().ToArray();
            List<Letter> line = [];
            foreach (var letter in selected)
            {
                if (line.Count > 0)
                {
                    var first = line[0];
                    var previous = line[^1].BoundingBox;
                    var bounds = letter.BoundingBox;
                    var tolerance = Math.Max(3, first.PointSize * 0.6);
                    if (Math.Abs(first.BoundingBox.Bottom - bounds.Bottom) > tolerance ||
                        bounds.Right < previous.Left - tolerance ||
                        bounds.Left - previous.Right > Math.Max(10, first.PointSize * 2))
                    {
                        if (LineBox(line) is { } box) yield return box;
                        line.Clear();
                    }
                }
                line.Add(letter);
            }
            if (line.Count > 0 && LineBox(line) is { } lastBox) yield return lastBox;
        }

        private Box? LineBox(List<Letter> letters) => ToPercent(page.Number, page.Width, page.Height,
            letters.Min(g => g.BoundingBox.Left), letters.Min(g => g.BoundingBox.Bottom),
            letters.Max(g => g.BoundingBox.Right), letters.Max(g => g.BoundingBox.Top));

        internal IEnumerable<Box> Locate(string text, int pageNumber)
        {
            var key = Compact(text);
            if (key.Length < 5 || page.Width <= 0 || page.Height <= 0) yield break;
            var start = 0;
            var prior = -1;
            for (var hit = 0; hit < 60 && start < sequence.Length; hit++)
            {
                prior = sequence.IndexOf(key, start, StringComparison.Ordinal);
                if (prior < 0) yield break;
                start = prior + key.Length;
                // Geometry rejects matches that jump between different baselines.
                var letters = byCharacter.GetRange(prior, key.Length);
                var first = letters[0].BoundingBox;
                var last = letters[^1].BoundingBox;
                var tolerance = Math.Max(3, letters[0].PointSize * 0.6);
                if (Math.Abs(first.Bottom - last.Bottom) > tolerance) continue;
                if (letters.Any(g => Math.Abs(g.BoundingBox.Bottom - first.Bottom) > tolerance * 1.5)) continue;
                var left = letters.Min(g => g.BoundingBox.Left);
                var right = letters.Max(g => g.BoundingBox.Right);
                var bottom = letters.Min(g => g.BoundingBox.Bottom);
                var top = letters.Max(g => g.BoundingBox.Top);
                var box = ToPercent(pageNumber, page.Width, page.Height, left, bottom, right, top);
                if (box is not null) yield return box;
            }
        }
        private static string Compact(string value) =>
            string.Concat(value.Normalize(NormalizationForm.FormKC).ToUpperInvariant().Where(c => !char.IsWhiteSpace(c)));
    }
    internal static Box? ToPercent(int page, double width, double height, double left, double bottom, double right, double top)
    {
        if (width <= 0 || height <= 0 || !new[] {left, bottom, right, top}.All(double.IsFinite)) return null;
        var x = Math.Clamp(left, 0, width);
        var y = Math.Clamp(top, 0, height);
        var w = Math.Clamp(right, 0, width) - x;
        var h = y - Math.Clamp(bottom, 0, height);
        if (w <= 0 || h <= 0) return null;
        return new Box(page, x / width * 100, (height - y) / height * 100, w / width * 100, h / height * 100);
    }

    private static bool IsCandidate(string line) =>
        line.Length <= 550 && line.Count(char.IsLetter) >= 5 && !PageMarker().IsMatch(line);
    private static string[] SplitLines(string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    private static string Normalize(string line) => Spaces().Replace(line.Normalize(NormalizationForm.FormKC).Trim(), " ").ToUpperInvariant();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[\p{L}\p{Nd}]+(?:['’\-][\p{L}\p{Nd}]+)*")] private static partial Regex Words();
    [GeneratedRegex(@"^\s*--- Page \d+ ---\s*$")] private static partial Regex PageMarker();
}