using System.Text;
using System.Text.RegularExpressions;

namespace RagPlayground.Infrastructure.Review;

/// <param name="Label">Ekranda gösterilecek, temizlenmiş ad (yol parçası yok, en çok 80 karakter). Diskteki ada hiç girmez.</param>
public sealed record StagedUpload(Guid Id, string Label, string StagedPath, string Extension);

public class UploadRejectedException(string reason) : Exception(reason);

/// <summary>Boyut sınırı aşıldı (web katmanı bunu 413 yapar).</summary>
public sealed class UploadTooLargeException(long maxBytes) : UploadRejectedException($"The file is larger than the limit of {maxBytes} bytes.");

/// <summary>
/// Yüklenen dosyayı güvenle <c>&lt;root&gt;/staging/</c> altına koyar (ADR-0011). Kullanıcının verdiği ad yola hiç girmez:
/// dosya adı sunucuda üretilir (GUID + izinli uzantı), özgün ad yalnızca temizlenmiş bir etiket olarak saklanır.
/// İzinli uzantılar: .md, .docx, .pdf. Boyut sınırı aşılırsa yarım dosya silinir.
/// </summary>
public sealed class UploadStaging(string root, long maxBytes)
{
    private const int MaxLabel = 80;
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase) { ".md", ".docx", ".pdf" };
    private static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public async Task<StagedUpload> StageAsync(Stream content, string originalName, CancellationToken ct)
    {
        // Hem / hem \ ayırıcıları kes: istemci hangi işletim sisteminden gönderirse göndersin yalnızca son parça kalır.
        var lastPart = (originalName ?? "").Split('/', '\\').Last().Trim();
        var extension = Path.GetExtension(lastPart).ToLowerInvariant();
        if (!Allowed.Contains(extension))
            throw new UploadRejectedException("Only .md, .docx and .pdf files are accepted.");

        var id = Guid.NewGuid();
        var directory = Path.Combine(root, "staging");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, id.ToString("N") + extension);

        long total = 0;
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    total += read;
                    if (total > maxBytes) throw new UploadTooLargeException(maxBytes);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            if (total == 0) throw new UploadRejectedException("The file is empty.");
        }
        catch
        {
            TryDelete(path);
            throw;
        }

        return new StagedUpload(id, Label(Path.GetFileNameWithoutExtension(lastPart)), path, extension);
    }

    public void Delete(StagedUpload upload) => TryDelete(upload.StagedPath);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { /* best effort */ } catch (UnauthorizedAccessException) { /* best effort */ }
    }

    private static string Label(string baseName)
    {
        var cleaned = new StringBuilder();
        foreach (var c in baseName.Where(c => !char.IsControl(c))) cleaned.Append(c);
        var label = cleaned.ToString().Trim();
        if (label.Length == 0 || Reserved.IsMatch(label)) return "document";
        return label.Length <= MaxLabel ? label : label[..MaxLabel];
    }
}
