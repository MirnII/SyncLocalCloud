using SyncLocalCloud.Domain.Enums;

namespace SyncLocalCloud.Application.Features.Sync;

public sealed record UploadChunkCommand(
    Guid UserId,
    string RelativePath,
    long Offset,
    Stream ChunkStream);

public sealed record CommitUploadCommand(
    Guid UserId,
    Guid DeviceId,
    string RelativePath,
    string ExpectedSha256Hash,
    DateTimeOffset LastModifiedUtc);

public sealed record CommitUploadResult(
    Guid FileEntryId,
    string NormalizedRelativePath,
    string Sha256Hash,
    long SizeBytes,
    long Version,
    long SequenceNumber);

public sealed record DeleteFileCommand(
    Guid UserId,
    Guid DeviceId,
    string RelativePath);

public sealed record FileDownloadDescriptor(
    Stream ContentStream,
    string NormalizedRelativePath,
    string Sha256Hash,
    long SizeBytes,
    long Version,
    DateTimeOffset LastModifiedUtc);

public sealed record DeltaItemDto(
    long SequenceNumber,
    Guid FileEntryId,
    string RelativePath,
    SyncOperationType Operation,
    long FileVersion,
    Guid? SourceDeviceId,
    DateTimeOffset OccurredAtUtc,
    string? Sha256Hash,
    long SizeBytes,
    bool IsDeleted);

public sealed record DeltaFeedResponse(
    long CurrentMaxSequenceNumber,
    bool HasMore,
    IReadOnlyList<DeltaItemDto> Items);
