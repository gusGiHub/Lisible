using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Lisible.Pages;

public sealed class IndexModel(PdfAudit auditor, PreviewStore previews, ILogger<IndexModel> logger) : PageModel
{
    [BindProperty] public IFormFile? Document { get; set; }
    public Audit? Result { get; private set; }
    public Guid PreviewId { get; private set; }
    public string? Error { get; private set; }
    public string HighlightRules => Result is null ? "" : string.Join("\n", Result.Repetitions.Take(25)
        .Select((_, i) => $".workbench:has(#hit-{i}:checked) .mark-{i} {{ opacity:1; }}"));

    public IActionResult OnGetDemo()
    {
        var bytes = PdfLayout.Demo();
        using var buffer = new MemoryStream(bytes, writable: false);
        Result = auditor.Analyze(buffer, "CV fictif - Alex Rivoire.pdf");
        PreviewId = previews.Add(bytes, Result.PageCount);
        return Page();
    }

    public IActionResult OnPost()
    {
        if (Document is null) { Error = "Ajoute un fichier PDF."; return Page(); }
        try
        {
            if (Document.Length is < 5 or > PdfAudit.MaxFileBytes)
                throw new InvalidDataException("Le PDF doit faire moins de 10 Mo.");
            using var buffer = new MemoryStream((int)Document.Length);
            using var upload = Document.OpenReadStream();
            upload.CopyTo(buffer);
            buffer.Position = 0;
            Result = auditor.Analyze(buffer, Path.GetFileName(Document.FileName));
            PreviewId = previews.Add(buffer.ToArray(), Result.PageCount);
        }
        catch (InvalidDataException e) { Error = e.Message; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            logger.LogWarning("PDF non analysé ({ErrorType}).", e.GetType().Name);
            Error = "Impossible de lire ce PDF. Vérifie qu’il s’ouvre normalement et qu’il n’est pas protégé par un mot de passe.";
        }
        return Page();
    }
}