using System.Buffers;
using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Domain.Interfaces;

namespace SyncLocalCloud.Infrastructure.Storage;

public sealed class LocalSubspaceStorageProvider : IStorageProvider
{
    private const int StreamBufferSize = 81920; 
    private readonly string _canonicalStorageRoot;

    public string ProviderName => "LocalDisk";

    public LocalSubspaceStorageProvider(LocalStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.StorageRootPath))
            throw new ArgumentException("Корневой путь хранилища не может быть пустым.", nameof(options));

        Directory.CreateDirectory(options.StorageRootPath);
        _canonicalStorageRoot = EnsureTrailingSeparator(Path.GetFullPath(options.StorageRootPath));
    }

    public async Task WriteChunkAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        long offset,
        Stream chunkStream,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentNullException.ThrowIfNull(chunkStream);

        var targetFilePath = ResolveSafePhysicalPath(subspaceRootRelativePath, normalizedRelativePath);
        var targetDirectory = Path.GetDirectoryName(targetFilePath)
            ?? throw new DomainException("STORAGE_INVALID_DIRECTORY", "Не удалось определить целевую директорию файла.");

        Directory.CreateDirectory(targetDirectory);

        FileStream? fileStream = null;
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            try
            {
                fileStream = new FileStream(
                    targetFilePath,
                    FileMode.OpenOrCreate,
                    FileAccess.Write,
                    FileShare.Read,
                    bufferSize: StreamBufferSize,
                    useAsync: true);
                break;
            }
            catch (IOException) when (attempt < 10)
            {
                await Task.Delay(250 * attempt, cancellationToken);
            }
        }

        if (fileStream is null)
            throw new DomainException("STORAGE_FILE_BUSY", "Файл временно проверяется системой или занят другим процессом.");

        await using (fileStream)
        {
            if (offset > fileStream.Length)
            {
                throw new DomainException(
                    "STORAGE_INVALID_CHUNK_OFFSET",
                    $"Смещение чанка ({offset}) превышает текущий размер файла ({fileStream.Length}).");
            }

            fileStream.Seek(offset, SeekOrigin.Begin);

            var buffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
            try
            {
                int bytesRead;
                while ((bytesRead = await chunkStream.ReadAsync(buffer.AsMemory(0, StreamBufferSize), cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                }

                await fileStream.FlushAsync(cancellationToken);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    public async Task<Stream> OpenReadAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default)
    {
        var targetFilePath = ResolveSafePhysicalPath(subspaceRootRelativePath, normalizedRelativePath);
        if (!File.Exists(targetFilePath))
            throw new DomainException("FILE_NOT_FOUND_ON_STORAGE", "Файл не найден в хранилище.");

        for (int attempt = 1; attempt <= 10; attempt++)
        {
            try
            {
                Stream stream = new FileStream(
                    targetFilePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    bufferSize: StreamBufferSize,
                    useAsync: true);
                return stream;
            }
            catch (IOException) when (attempt < 10)
            {
                await Task.Delay(250 * attempt, cancellationToken);
            }
        }

        throw new DomainException("STORAGE_FILE_BUSY", "Файл временно проверяется антивирусом.");
    }


    

    public Task DeleteFileAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var targetFilePath = ResolveSafePhysicalPath(subspaceRootRelativePath, normalizedRelativePath);
        if (File.Exists(targetFilePath))
        {
            File.Delete(targetFilePath);
            CleanupEmptyParentDirectories(Path.GetDirectoryName(targetFilePath), subspaceRootRelativePath);
        }

        return Task.CompletedTask;
    }

    public Task<bool> FileExistsAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var targetFilePath = ResolveSafePhysicalPath(subspaceRootRelativePath, normalizedRelativePath);
        return Task.FromResult(File.Exists(targetFilePath));
    }

    public Task<long> GetFileSizeAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var targetFilePath = ResolveSafePhysicalPath(subspaceRootRelativePath, normalizedRelativePath);
        var fileInfo = new FileInfo(targetFilePath);

        if (!fileInfo.Exists)
            throw new FileNotFoundException("Файл не найден при определении размера.", normalizedRelativePath);

        return Task.FromResult(fileInfo.Length);
    }

    public Task EnsureSubspaceExistsAsync(string subspaceRootRelativePath, CancellationToken cancellationToken = default)
    {
        var sampleSafeFile = ResolveSafePhysicalPath(subspaceRootRelativePath, ".keep");
        var fullRoot = Path.GetDirectoryName(sampleSafeFile)!;

        Directory.CreateDirectory(fullRoot);
        return Task.CompletedTask;
    }



    public string ResolveSafePhysicalPath(string subspaceRootRelativePath, string normalizedRelativePath)
    {
        if (string.IsNullOrWhiteSpace(subspaceRootRelativePath))
            throw new DomainException("STORAGE_EMPTY_SUBSPACE", "Путь подпространства пользователя не задан.");

        if (string.IsNullOrWhiteSpace(normalizedRelativePath))
            throw new DomainException("STORAGE_EMPTY_FILE_PATH", "Относительный путь файла не задан.");

        var osSubspaceSegment = subspaceRootRelativePath.Replace('/', Path.DirectorySeparatorChar);
        var canonicalSubspaceRoot = EnsureTrailingSeparator(
            Path.GetFullPath(Path.Combine(_canonicalStorageRoot, osSubspaceSegment)));

        
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!canonicalSubspaceRoot.StartsWith(_canonicalStorageRoot, pathComparison))
            throw new DomainException("PATH_TRAVERSAL_SUBSPACE", "Попытка выхода подпространства за пределы корневого хранилища.");
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitizedSegments = normalizedRelativePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(seg => new string(seg.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray()));

        var osFileSegment = string.Join(Path.DirectorySeparatorChar, sanitizedSegments);
        var canonicalFullFilePath = Path.GetFullPath(Path.Combine(canonicalSubspaceRoot, osFileSegment));


        if (!canonicalFullFilePath.StartsWith(canonicalSubspaceRoot, pathComparison))
            throw new DomainException("PATH_TRAVERSAL_BLOCKED", "Доступ к файлу за пределами подпространства пользователя заблокирован.");

        return canonicalFullFilePath;
    }

    private void CleanupEmptyParentDirectories(string? directoryPath, string subspaceRootRelativePath)
    {
        var osSubspaceSegment = subspaceRootRelativePath.Replace('/', Path.DirectorySeparatorChar);
        var canonicalSubspaceRoot = Path.GetFullPath(Path.Combine(_canonicalStorageRoot, osSubspaceSegment))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        while (!string.IsNullOrEmpty(directoryPath))
        {
            var currentCanonical = Path.GetFullPath(directoryPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

           
            if (string.Equals(currentCanonical, canonicalSubspaceRoot, pathComparison) ||
                !currentCanonical.StartsWith(canonicalSubspaceRoot, pathComparison))
            {
                break;
            }

            if (Directory.Exists(currentCanonical) && !Directory.EnumerateFileSystemEntries(currentCanonical).Any())
            {
                Directory.Delete(currentCanonical);
                directoryPath = Path.GetDirectoryName(currentCanonical);
            }
            else
            {
                break;
            }
        }
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;
}
