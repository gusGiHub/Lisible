using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Lisible;

public sealed record ReadingBlock(Box Area, int Flow, int Visual);
public sealed record ReadingPage(int Page, ReadingBlock[] Blocks, bool Estimated, bool Different, int Columns, string? Note = null);

internal static class PdfLayout
{
    internal static ReadingPage Read(Page page)
    {
        if (!page.Letters.Any(g => !string.IsNullOrWhiteSpace(g.Value)))
            return new(page.Number, [], false, false, 0, "Aucun texte repérable sur cette page. Lisible ne fait pas d’OCR.");
        if (page.Rotation.Value != 0)
            return new(page.Number, [], false, false, 0, "Page pivotée : repères non affichés pour éviter un décalage.");
        var distinct = Lines(page, horizontalOnly: true).Select(x => x.Area).Distinct().Take(201).ToArray();
        if (distinct.Length == 0)
            return new(page.Number, [], false, false, 0, "Aucun bloc de texte horizontal n’a pu être repéré.");
        if (distinct.Length > 200)
            return FlowOnly(page.Number, distinct.Take(200), "Page dense : seuls les 200 premiers blocs du flux sont repérés.");
        if (page.Letters.Any(g => !string.IsNullOrWhiteSpace(g.Value) && !Horizontal(g)))
            return FlowOnly(page.Number, distinct, "Texte non horizontal détecté : seuls les blocs horizontaux sont numérotés dans le flux.");
        return Estimate(page.Number, distinct);
    }

    private static bool Horizontal(Letter glyph) =>
        Math.Abs(glyph.EndBaseLine.Y - glyph.StartBaseLine.Y) <= Math.Max(1, glyph.PointSize * .2) &&
        glyph.EndBaseLine.X >= glyph.StartBaseLine.X - 1;

    internal static ReadingPage FlowOnly(int page, IEnumerable<Box> boxes, string note) =>
        new(page, boxes.Select((area, i) => new ReadingBlock(area, i + 1, 0)).ToArray(), false, false, 0, note);

    internal static (string Text, Box Area)[] Lines(Page page, bool horizontalOnly = false)
    {
        List<(string,Box)> raw = [];
        List<Letter> line = [];
        void Flush()
        {
            if (line.Count == 0) return;
            var bounds = PdfAudit.ToPercent(page.Number, page.Width, page.Height,
                line.Min(g => g.BoundingBox.Left), line.Min(g => g.BoundingBox.Bottom),
                line.Max(g => g.BoundingBox.Right), line.Max(g => g.BoundingBox.Top));
            if (bounds is not null)
            {
                var value = new System.Text.StringBuilder();
                Letter? prior = null;
                foreach (var glyph in line)
                {
                    if (prior is not null && glyph.StartBaseLine.X - prior.EndBaseLine.X > Math.Max(1, prior.PointSize * .2))
                        value.Append(' ');
                    value.Append(glyph.Value);
                    prior = glyph;
                }
                raw.Add((value.ToString(), bounds));
            }
            line.Clear();
        }
        foreach (var glyph in page.Letters)
        {
            if (string.IsNullOrWhiteSpace(glyph.Value)) continue;
            if (horizontalOnly && !Horizontal(glyph)) { Flush(); continue; }
            if (line.Count > 0)
            {
                var previous = line[^1];
                var em = Math.Max(3, previous.PointSize);
                if (Math.Abs(line[0].StartBaseLine.Y - glyph.StartBaseLine.Y) > em * .4 ||
                    glyph.StartBaseLine.X < previous.StartBaseLine.X - em * .45 ||
                    glyph.StartBaseLine.X - previous.EndBaseLine.X > em * 1.8)
                    Flush();
            }
            line.Add(glyph);
        }
        Flush();
        return raw.ToArray();
    }

    internal static ReadingPage Estimate(int page, Box[] boxes)
    {
        var items = boxes.Select((area, i) => new { Area = area, Flow = i + 1 }).ToArray();
        // Use the glyph box bottom as a baseline proxy: accented capitals and a
        // larger word can have an earlier top even on the same visual line.
        var byLine = items.OrderBy(x => x.Area.Y + x.Area.Height).ToArray();
        List<int> visualRows = [];
        for (var i = 0; i < byLine.Length;)
        {
            var end = i + 1;
            var baseline = byLine[i].Area.Y + byLine[i].Area.Height;
            while (end < byLine.Length && byLine[end].Area.Y + byLine[end].Area.Height - baseline <= .30) end++;
            visualRows.AddRange(byLine[i..end].OrderBy(x => x.Area.X).Select(x => x.Flow));
            i = end;
        }
        var ordered = visualRows.Select(flow => items[flow - 1]).ToArray();
        var columns = 1;
        var best = 0d;
        double? gutter = null;
        var ambiguous = false;
        for (var split = 30; split <= 70; split++)
        {
            var left = items.Where(x => x.Area.X + x.Area.Width <= split - 2).ToArray();
            var right = items.Where(x => x.Area.X >= split + 2).ToArray();
            if (left.Length < 3 || right.Length < 3 || items.Length - left.Length - right.Length > 2) continue;
            var overlap = Math.Min(left.Max(x => x.Area.Y), right.Max(x => x.Area.Y)) -
                Math.Max(left.Min(x => x.Area.Y), right.Min(x => x.Area.Y));
            if (overlap < 6) continue;
            var crossing = items.Except(left).Except(right).ToArray();
            var middleCrossings = crossing.Count(x => x.Area.Y >= Math.Max(left.Min(l => l.Area.Y), right.Min(r => r.Area.Y))
                && x.Area.Y <= Math.Min(left.Max(l => l.Area.Y), right.Max(r => r.Area.Y)));
            if (middleCrossings > 0) continue;
            var gap = right.Min(x => x.Area.X) - left.Max(x => x.Area.X + x.Area.Width);
            if (gap < 6) continue;
            var coreStart = Math.Max(left.Min(x => x.Area.Y), right.Min(x => x.Area.Y));
            var coreEnd = Math.Min(left.Max(x => x.Area.Y), right.Max(x => x.Area.Y));
            var leftRows = left.Where(x => x.Area.Y >= coreStart - 1 && x.Area.Y <= coreEnd + 1).ToArray();
            var rightRows = right.Where(x => x.Area.Y >= coreStart - 1 && x.Area.Y <= coreEnd + 1).ToArray();
            var paired = leftRows.Count(a => rightRows.Any(b =>
                Math.Abs(a.Area.Y + a.Area.Height - b.Area.Y - b.Area.Height) < .6));
            if (paired >= 3 && paired >= .75 * Math.Max(leftRows.Length, rightRows.Length))
            {
                ambiguous = true;
                continue;
            }
            var score = (left.Length + right.Length) * 100 + overlap + gap - Math.Abs(split - 50) * .01;
            if (score <= best) continue;
            best = score;
            gutter = split;
        }
        if (gutter is null && ambiguous)
            return FlowOnly(page, boxes, "Blocs alignés en vis-à-vis : la page peut se lire par rangées ou par colonnes. Le flux PDF reste affiché.");
        if (gutter is { } edge)
        {
            columns = 2;
            var left = ordered.Where(x => x.Area.X + x.Area.Width <= edge - 2).ToArray();
            var right = ordered.Where(x => x.Area.X >= edge + 2).ToArray();
            var spanning = ordered.Except(left).Except(right).ToArray();
            var contentStart = Math.Min(left[0].Area.Y, right[0].Area.Y);
            ordered = spanning.Where(x => x.Area.Y < contentStart).Concat(left).Concat(right)
                .Concat(spanning.Where(x => x.Area.Y >= contentStart)).ToArray();
        }
        return new(page, ordered.Select((item, index) => new ReadingBlock(item.Area, item.Flow, index + 1)).ToArray(),
            true, ordered.Where((item, index) => item.Flow != index + 1).Any(), columns);
    }

    internal static int OverlapGroups(Box[] boxes)
    {
        var parent = Enumerable.Range(0, boxes.Length).ToArray();
        int Root(int n)
        {
            while (parent[n] != n) n = parent[n];
            return n;
        }
        for (var i = 0; i < boxes.Length; i++)
        for (var j = i + 1; j < boxes.Length; j++)
        {
            var a = boxes[i]; var b = boxes[j];
            if (a.Page != b.Page) continue;
            var w = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
            var h = Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
            if (w * h >= .65 * Math.Max(a.Width * a.Height, b.Width * b.Height))
                parent[Root(j)] = Root(i);
        }
        return Enumerable.Range(0, boxes.Length).GroupBy(Root).Count(g => g.Count() >= 2);
    }

    internal static byte[] Demo()
    {
        var doc = new PdfDocumentBuilder();
        var page = doc.AddPage(595, 842);
        var regular = doc.AddStandard14Font(Standard14Font.Helvetica);
        var bold = doc.AddStandard14Font(Standard14Font.HelveticaBold);
        void Text(string content, double size, double y, bool strong = false) =>
            page.AddText(content, size, new PdfPoint(61, y), strong ? bold : regular);
        void Title(string text, double y)
        {
            page.SetTextAndFillColor(38, 61, 50);
            Text(text, 13, y, true);
            page.SetStrokeColor(205, 215, 207);
            page.DrawLine(new PdfPoint(61, y - 10), new PdfPoint(534, y - 10), 1);
            page.SetTextAndFillColor(35, 37, 31);
        }

        page.SetTextAndFillColor(38, 61, 50);
        Text("Alex Rivoire", 32, 752, true);
        Text("Ingenieur logiciel C# / .NET", 17, 717);
        page.SetTextAndFillColor(35, 37, 31);
        Text("Bretagne  |  alex.rivoire@example.test", 11, 687);

        // Write the lower "Formation" section first on purpose, while keeping
        // the intended visual order obvious: contact, experience, training, skills.
        Title("FORMATION", 326);
        Text("Diplome d'ingenieur - Informatique (2024)", 12, 286, true);
        Title("EXPERIENCE PROFESSIONNELLE", 660);
        Text("Developpeur logiciel - Atelier Horizon", 14, 618, true);
        Text("2024 - 2026  |  CDI", 10, 596);
        Text("Conception d'une API de suivi des interventions en ASP.NET Core.", 11, 569);
        Text("Ecriture de tests pour les regles metier et les accès concurrents.", 11, 550);
        Text("Stage de developpement - Studio Rivage", 14, 496, true);
        Text("Prototype de tableau de bord et automatisation de l'import CSV.", 11, 469);

        Title("COMPETENCES", 209);
        Text("C#, .NET, ASP.NET Core, SQL, Git", 12, 171);
        Text("MAINTENANCE LOGICIELLE", 10, 146);
        Text("MAINTENANCE LOGICIELLE", 10, 146);
        return doc.Build();
    }
}