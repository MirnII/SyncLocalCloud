using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using SyncLocalCloud.Application.Interfaces.Security;

namespace SyncLocalCloud.Infrastructure.Security;

public sealed class Sha256FileHasher : IFileHasher
{
    private const int BufferSize = 81920; // 80 КБ — оптимальный размер буфера для LOH (избегаем Large Object Heap)

    public async Task<string> ComputeSha256Async(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

        try
        {
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken)) > 0)
            {
                incrementalHash.AppendData(buffer.AsSpan(0, bytesRead));
            }

            Span<byte> hashBytes = stackalloc byte[32]; // SHA-256 = 256 бит = 32 байта
            incrementalHash.GetHashAndReset(hashBytes);

            return Convert.ToHexStringLower(hashBytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public string ComputeStringSha256(string input)
    {
        ArgumentException.ThrowIfNullOrEmpty(input);

        var maxByteCount = Encoding.UTF8.GetMaxByteCount(input.Length);
        byte[]? rentedArray = null;

        Span<byte> utf8Bytes = maxByteCount <= 512
            ? stackalloc byte[maxByteCount]
            : (rentedArray = ArrayPool<byte>.Shared.Rent(maxByteCount));

        try
        {
            var actualBytes = Encoding.UTF8.GetBytes(input, utf8Bytes);
            Span<byte> hashBytes = stackalloc byte[32];
            SHA256.HashData(utf8Bytes[..actualBytes], hashBytes);

            return Convert.ToHexStringLower(hashBytes);
        }
        finally
        {
            if (rentedArray is not null)
            {
                ArrayPool<byte>.Shared.Return(rentedArray);
            }
        }
    }
}
