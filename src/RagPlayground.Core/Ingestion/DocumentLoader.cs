using RagPlayground.Core.Models;

namespace RagPlayground.Core.Ingestion;

/// <summary>
/// Klasördeki belgeleri yükler: her zaman *.md; ayrıca verilen çıkarıcıların uzantıları (örneğin .docx).
/// Gizlilik işareti: markdown'da kendi üst bilgi bloğunda; diğer türlerde yan dosyada (<c>x.docx.meta</c>, aynı blok biçimi).
/// Güvenli taraf (ADR-0005, ADR-0008): bozuk yan dosya, belgesi olmayan yan dosya ("salery.docx.meta") ve markdown'ın yanındaki yan dosya
/// yüklemeyi dosya adıyla durdurur; dosya adındaki yazım hatası gizli bir belgeyi sessizce herkese açık yapmamalıdır.
/// Office'in açık dosya kilitleri (<c>~$x.docx</c>) atlanır.
/// </summary>
public static class DocumentLoader
{
    private const string SidecarSuffix = ".meta";

    /// <summary>
    /// <paramref name="root"/> altındaki belgeleri kararlı (ordinal) sırayla yükler.
    /// <paramref name="onUnreadable"/> verilirse, çıkarıcının OKUYAMADIĞI dosya (taranmış PDF, bozuk dosya) atlanır ve (yol, neden) ile bildirilir;
    /// verilmezse yükleme durur (varsayılan). Gizlilik hataları (bozuk veya eşleşmeyen yan dosya, bozuk üst bilgi) her durumda yüklemeyi durdurur:
    /// "atla" yalnızca okuma hatası içindir, gizlilik kararı için değil.
    /// </summary>
    public static IReadOnlyList<SourceDocument> LoadDirectory(
        string root, IEnumerable<IDocumentExtractor>? extractors = null, Action<string, string>? onUnreadable = null)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Document folder not found: {root}");

        var byExtension = (extractors ?? []).ToDictionary(e => e.Extension.ToLowerInvariant());
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(relative => !Path.GetFileName(relative).StartsWith("~$", StringComparison.Ordinal))
            .OrderBy(relative => relative, StringComparer.Ordinal)
            .ToList();

        var sidecars = files.Where(IsSidecar).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var documents = new List<SourceDocument>();
        var withSidecar = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var relative in files.Where(f => !IsSidecar(f)))
        {
            var extension = Path.GetExtension(relative).ToLowerInvariant();
            var slash = relative.IndexOf('/');
            var category = slash < 0 ? "" : relative[..slash];
            var full = Path.Combine(root, relative);

            if (extension == ".md")
            {
                var (body, confidential) = FrontMatter.Parse(File.ReadAllText(full), relative);
                documents.Add(new SourceDocument(relative, category, body, confidential));
            }
            else if (byExtension.TryGetValue(extension, out var extractor))
            {
                var confidential = false;
                if (sidecars.Contains(relative + SidecarSuffix))
                {
                    withSidecar.Add(relative + SidecarSuffix);
                    confidential = FrontMatter.ParseSidecar(File.ReadAllText(full + SidecarSuffix), relative + SidecarSuffix);
                }
                string text;
                try { text = extractor.Extract(full); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (onUnreadable is null)
                        throw new InvalidOperationException($"{relative}: could not read this file ({ex.Message}).", ex);
                    onUnreadable(relative, ex.Message);
                    continue;
                }
                documents.Add(new SourceDocument(relative, category, text, confidential));
            }
        }

        var orphan = sidecars.Where(s => !withSidecar.Contains(s)).OrderBy(s => s, StringComparer.Ordinal).FirstOrDefault();
        if (orphan is not null)
            throw new InvalidOperationException(
                $"{orphan}: there is no supported document with this name to attach the marker to " +
                "(a typo in the file name, an unsupported file type, or a markdown file, which carries its marker in its own front matter).");

        return documents;
    }

    private static bool IsSidecar(string relative) => relative.EndsWith(SidecarSuffix, StringComparison.OrdinalIgnoreCase);
}
