using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;

namespace RAG.Services;

public class FileTextExtractor : IFileTextExtractor
{
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".csv", ".log" };

    public bool SupportsExtension(string extension)
    {
        var ext = extension.StartsWith('.') ? extension : "." + extension;
        return TextExtensions.Contains(ext)
               || ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".docx", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> ExtractAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(fullPath);
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return await Task.Run(() => ExtractPdf(fullPath), cancellationToken).ConfigureAwait(false);

        if (ext.Equals(".docx", StringComparison.OrdinalIgnoreCase))
            return await Task.Run(() => ExtractDocx(fullPath), cancellationToken).ConfigureAwait(false);

        if (TextExtensions.Contains(ext))
        {
            await using var stream = File.OpenRead(fullPath);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        throw new NotSupportedException($"File type '{ext}' is not supported.");
    }

    private static string ExtractPdf(string fullPath)
    {
        var sb = new StringBuilder();
        using var document = PdfDocument.Open(fullPath);
        foreach (var page in document.GetPages())
        {
            sb.AppendLine($"--- Page {page.Number} ---");
            sb.AppendLine(page.Text);
        }

        return sb.ToString();
    }

    private static string ExtractDocx(string fullPath)
    {
        using var doc = WordprocessingDocument.Open(fullPath, false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body == null)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var para in body.Descendants<Paragraph>())
        {
            var line = para.InnerText;
            if (line.Length > 0)
                sb.AppendLine(line);
        }

        return sb.ToString();
    }
}
