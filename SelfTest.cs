namespace Lisible;

internal static class SelfTest
{
    internal static void Run()
    {
        var checks = 0;
        void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            checks++;
            Console.WriteLine($"OK {name}");
        }
        var a = PdfAudit.Build("ancien.pdf", ["Profil\nPremière expérience\nPREMIÈRE   expérience\nSanofi\nSanofi\n2026\n2026"]);
        var b = PdfAudit.Build("corrigé.pdf", ["Profil\nPremière expérience\nSanofi"]);
        Require(a.Repetitions.Single(x => x.Line.StartsWith("Première")).Count == 2, "casse et espaces");
        Require(a.Repetitions.Length == 2, "ignorer les dates seules");
        Require(b.Repetitions.Length == 0, "pas de doublon après correction");
        Require(a.Text.Contains("Première expérience") && a.Text.IndexOf("Profil") < a.Text.IndexOf("Sanofi"), "accents et ordre");
        Require(PdfAudit.Build("scan.pdf", ["", "avec texte"]).Warnings.Any(w => w.Contains("OCR")), "page sans texte");
        var c = PdfAudit.Build("entetes.pdf", ["Titre valable", "Titre valable"]);
        Require(c.Repetitions[0].Pages.SequenceEqual([1, 2]) && c.Warnings.Length == 0, "en-têtes multipages localisés sans faux signal de masquage");
        try { new PdfAudit().Analyze(new MemoryStream("not a PDF"u8.ToArray()), "faux.pdf"); throw new Exception("Fichier invalide accepté"); }
        catch (InvalidDataException) { Require(true, "fichier invalide rejeté"); }
        var box = PdfAudit.ToPercent(1, 200, 400, 20, 320, 100, 360);
        Require(box is { X: 10, Y: 10, Width: 40, Height: 10 }, "conversion des coordonnées PDF en coordonnées d’écran");
        Require(PdfAudit.ToPercent(1, 200, 400, -10, -20, -1, -3) is null, "zone hors de la page ignorée");
        var simple = PdfLayout.Estimate(1, [new(1, 10, 10, 20, 2), new(1, 10, 20, 20, 2)]);
        Require(simple.Columns == 1 && !simple.Different, "ordre stable sur une colonne");
        Require(PdfLayout.OverlapGroups([new(1, 10, 10, 20, 2), new(1, 10, 10, 20, 2), new(1, 10, 20, 20, 2), new(2, 10, 10, 20, 2)]) == 1,
            "superposition sur la même page uniquement");
        using var demo = new MemoryStream(PdfLayout.Demo());
        var example = new PdfAudit().Analyze(demo, "exemple.pdf");
        var cv = example.Reading.Single();
        Require(cv is { Columns: 1, Estimated: true, Different: true } && cv.Blocks.Length == 15
            && cv.Blocks[0].Area.Y < 12 && cv.Blocks[3] is { Flow: 6, Visual: 4 }
            && cv.Blocks[3].Area.Y is > 19 and < 23 && cv.Blocks[10] is { Flow: 4, Visual: 11 }
            && cv.Blocks[10].Area.Y is > 59 and < 63 && cv.Blocks[12].Area.Y is > 73 and < 76
            && cv.Blocks.Select(b => b.Flow).SequenceEqual([1, 2, 3, 6, 7, 8, 9, 10, 11, 12, 4, 5, 13, 14, 15]),
            "CV fictif : ordre visuel attendu distinct du flux qui place la formation avant l’expérience");
        Require(example.Repetitions.Any(r => r.Line == "MAINTENANCE LOGICIELLE" && r.Count == 2 && r.Locations.Length == 1 && r.OverlapGroups == 1),
            "deux occurrences exactement superposées détectées et un seul repère");
        Box[] lanes = [new(1,8,7,82,2), new(1,8,24,28,2), new(1,62,27,25,2), new(1,8,36,28,2),
            new(1,62,40,25,2), new(1,8,48,28,2), new(1,62,55,25,2), new(1,8,75,82,2)];
        var two = PdfLayout.Estimate(1, lanes);
        Require(two.Columns == 2 && two.Estimated && two.Blocks.Select(b => b.Flow).SequenceEqual([1, 2, 4, 6, 3, 5, 7, 8]),
            "deux colonnes décalées : en-tête puis gauche, droite et pied de page");
        Box[] aligned = [new(1,8,20,28,2), new(1,62,20,25,2), new(1,8,35,28,2),
            new(1,62,35,25,2), new(1,8,50,28,2), new(1,62,50,25,2)];
        var ambiguous = PdfLayout.Estimate(1, aligned);
        Require(!ambiguous.Estimated && ambiguous.Blocks.Select(b => b.Flow).SequenceEqual([1,2,3,4,5,6]),
            "rangées ou colonnes ambiguës : conservation du flux");
        var flowOnly = PdfLayout.FlowOnly(1, [new(1, 10, 10, 20, 2)], "Pas de visuel estimé");
        Require(!flowOnly.Estimated && flowOnly.Blocks is [{ Flow: 1 }] && flowOnly.Note is not null,
            "flux affichable même sans ordre visuel estimé");
        var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        builder.AddPage(595, 842);
        using var noText = new MemoryStream(builder.Build());
        Require(new PdfAudit().Analyze(noText, "sans texte.pdf").Reading is [{ Blocks.Length: 0, Note: not null }],
            "page sans texte avec motif explicite et sans repère");
        Console.WriteLine($"{checks} contrôles réussis.");
    }
}