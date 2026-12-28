using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildingEngine.Documents.Pictures;
using BuildingEngine.Documents.Vectors;

namespace BuildingEngine.Documents.Storage;

public sealed class StorageOptions
{
    /// <summary>Folder for uploaded files and their extracted pages.</summary>
    public string Path { get; set; } = "data/documents";

    public long MaxUploadBytes { get; set; } = 100L * 1024 * 1024;

    public int MaxPages { get; set; } = 500;
}

/// <param name="ScaleRatio">For a page made from a picture, the N of the 1:N it is drawn at; a PDF's scale is read from the page.</param>
public sealed record DocumentInfo(Guid Id, string FileName, string Sha256, long Bytes, int PageCount, DateTimeOffset UploadedAt, int? ScaleRatio = null);

public sealed record StoredDocument(DocumentInfo Document, bool Duplicate);

public sealed class DocumentRejectedException(string message) : Exception(message);

/// <summary>
/// Keeps uploaded PDFs and pictures on disk with their pages already read: <c>{id}/source.pdf</c> (or <c>source.picture</c>), <c>{id}/document.json</c> and
/// <c>{id}/pages/{n}.json</c> in the vector-page v1 contract. A file uploaded again (same SHA-256, and for a picture the same measure) returns the
/// document already stored. Swap this class for object storage (S3, Azure Blob) when the service is deployed.
/// </summary>
public sealed partial class DocumentStore(StorageOptions options, TimeProvider clock, ILogger<DocumentStore> logger) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly SemaphoreSlim writeLock = new(1, 1);

    public async Task<StoredDocument> SaveAsync(Stream content, string fileName, CancellationToken ct, double? areaSquareMeters = null, double? widthMeters = null)
    {
        Directory.CreateDirectory(options.Path);
        var temp = System.IO.Path.Combine(options.Path, $".upload-{Guid.NewGuid():N}.tmp");
        try
        {
            long bytes;
            string sha;
            bool picture;
            await using (var file = File.Create(temp))
            {
                await content.CopyToAsync(file, ct);
                bytes = file.Length;
                if (bytes > options.MaxUploadBytes)
                {
                    throw new DocumentRejectedException($"The file is larger than {options.MaxUploadBytes / 1024d / 1024:0.##} MB.");
                }

                file.Position = 0;
                var header = new byte[5];
                var read = await file.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
                picture = read == 5 && Picture.IsPicture(header);
                if (!picture && (read < 5 || !header.AsSpan().SequenceEqual("%PDF-"u8)))
                {
                    throw new DocumentRejectedException("The file is not a PDF, a JPEG or a PNG.");
                }

                file.Position = 0;
                sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
                if (picture)
                {
                    // The page made from a picture depends on the measure given with it: another one is another document.
                    sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{sha} {areaSquareMeters} {widthMeters}"))));
                }
            }

            await writeLock.WaitAsync(ct);
            try
            {
                if (await FindBySha256Async(sha, ct) is { } existing)
                {
                    return new StoredDocument(existing, Duplicate: true);
                }

                IReadOnlyList<VectorPage> pages;
                try
                {
                    await using var source = File.OpenRead(temp);
                    pages = picture ? [PicturePage.Read(source, areaSquareMeters, widthMeters)] : PdfPigVectorExtractor.Extract(source);
                }
                catch (PictureRejectedException e)
                {
                    throw new DocumentRejectedException(e.Message);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    LogUnreadable(logger, e, fileName);
                    throw new DocumentRejectedException("The PDF could not be read.");
                }

                if (pages.Count > options.MaxPages)
                {
                    throw new DocumentRejectedException($"The PDF has {pages.Count} pages; at most {options.MaxPages} are accepted.");
                }

                var info = new DocumentInfo(Guid.NewGuid(), SafeName(fileName), sha, bytes, pages.Count, clock.GetUtcNow(), picture ? PicturePage.Ratio : null);
                var folder = FolderOf(info.Id);
                Directory.CreateDirectory(System.IO.Path.Combine(folder, "pages"));
                foreach (var page in pages)
                {
                    await using var output = File.Create(PagePath(info.Id, page.Number));
                    await VectorPageJson.WriteAsync(page, output, ct);
                }

                File.Move(temp, System.IO.Path.Combine(folder, picture ? "source.picture" : "source.pdf"));

                // Written last: a document without document.json was not stored completely and is never served.
                await File.WriteAllTextAsync(System.IO.Path.Combine(folder, "document.json"), JsonSerializer.Serialize(info, Json), ct);
                return new StoredDocument(info, Duplicate: false);
            }
            finally
            {
                writeLock.Release();
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public async Task<DocumentInfo?> GetAsync(Guid id, CancellationToken ct)
    {
        var path = System.IO.Path.Combine(FolderOf(id), "document.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<DocumentInfo>(await File.ReadAllTextAsync(path, ct), Json) : null;
    }

    /// <summary>The stored vector-page v1 JSON of a page, or null when the document or page does not exist.</summary>
    public async Task<Stream?> OpenPageAsync(Guid id, int number, CancellationToken ct)
    {
        if (await GetAsync(id, ct) is not { } info || number < 1 || number > info.PageCount)
        {
            return null;
        }

        return File.OpenRead(PagePath(id, number));
    }

    private async Task<DocumentInfo?> FindBySha256Async(string sha, CancellationToken ct)
    {
        foreach (var folder in Directory.EnumerateDirectories(options.Path))
        {
            if (Guid.TryParse(System.IO.Path.GetFileName(folder), out var id) && await GetAsync(id, ct) is { } info && info.Sha256 == sha)
            {
                return info;
            }
        }

        return null;
    }

    public void Dispose() => writeLock.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read uploaded PDF {FileName}")]
    private static partial void LogUnreadable(ILogger logger, Exception exception, string fileName);

    private string FolderOf(Guid id) => System.IO.Path.Combine(options.Path, id.ToString("N"));

    private string PagePath(Guid id, int number) => System.IO.Path.Combine(FolderOf(id), "pages", $"{number}.json");

    private static string SafeName(string fileName)
    {
        var name = System.IO.Path.GetFileName(fileName ?? string.Empty).Trim();
        return name.Length == 0 ? "document.pdf" : name.Length > 200 ? name[..200] : name;
    }
}
