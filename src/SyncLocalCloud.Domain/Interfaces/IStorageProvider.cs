namespace SyncLocalCloud.Domain.Interfaces;

public interface IStorageProvider
{
    string ProviderName { get; }

    Task WriteChunkAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        long offset,
        Stream chunkStream,
        CancellationToken cancellationToken = default);

    Task EnsureSubspaceExistsAsync(
        string subspaceRootRelativePath,
        CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default);

    Task DeleteFileAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default);

    Task<bool> FileExistsAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default);

    Task<long> GetFileSizeAsync(
        string subspaceRootRelativePath,
        string normalizedRelativePath,
        CancellationToken cancellationToken = default);
}
