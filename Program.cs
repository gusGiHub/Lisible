using System.Text;
using System.Text.Json;
using Lisible;
using Microsoft.AspNetCore.Http.Features;

if (args is ["--self-test"])
{
    SelfTest.Run();
    return;
}
if (args is ["--inspect", var path])
{
    using var file = File.OpenRead(path);
    var result = new PdfAudit().Analyze(file, Path.GetFileName(path));
    Console.OutputEncoding = Encoding.UTF8;
    Console.WriteLine(JsonSerializer.Serialize(new { result.PageCount, result.WordCount, result.Repetitions, result.Warnings }));
    return;
}
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(server =>
{
    server.ListenLocalhost(int.TryParse(Environment.GetEnvironmentVariable("LISIBLE_PORT"), out var port) && port is >= 1024 and <= 65535 ? port : 5187);
    server.Limits.MaxRequestBodySize = 22 * 1024 * 1024;
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = PdfAudit.MaxFileBytes;
    options.MemoryBufferThreshold = 22 * 1024 * 1024;
});
builder.Configuration["AllowedHosts"] = "localhost;127.0.0.1;[::1]";
builder.Services.AddRazorPages();
builder.Services.AddSingleton<PreviewStore>();
builder.Services.AddSingleton<PdfAudit>();
var app = builder.Build();
app.UseStaticFiles();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
app.MapGet("/apercu/{token:guid}/{page:int}", (Guid token, int page, PreviewStore previews) =>
{
    var png = previews.Render(token, page);
    return png is null ? Results.NotFound() : Results.File(png, "image/png");
});
app.MapPost("/selection", (PdfSelection selection, PreviewStore previews, PdfAudit auditor) =>
{
    var locations = previews.LocateSelection(selection.Token, selection.Start, selection.End, auditor);
    return locations is null ? Results.NotFound() : Results.Ok(locations);
});
app.MapRazorPages();
app.Run();

internal sealed record PdfSelection(Guid Token, int Start, int End);