namespace SyncLocalCloud.Application.Interfaces.Security;

public interface IFileHasher
{

    Task<string> ComputeSha256Async(Stream stream, CancellationToken cancellationToken = default);

    string ComputeStringSha256(string input);
}
