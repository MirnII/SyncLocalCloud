using SyncLocalCloud.Domain.Common;
using SyncLocalCloud.Domain.Enum;
using SyncLocalCloud.Domain.Enums;

namespace SyncLocalCloud.Domain.Entities;

public sealed class SyncDeltaLog : BaseEntity
{
    public long SequenceNumber { get; private set; }
    public Guid SubspaceId { get; private set; }
    public Guid FileEntryId { get; private set; }
    public Guid? SourceDeviceId { get; private set; }
    public string RelativePath { get; private set; } = string.Empty;
    public SyncOperationType Operation { get; private set; }
    public long FileVersion { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }

    private SyncDeltaLog() { }

    public static SyncDeltaLog Record(
        Guid subspaceId,
        SyncedFileEntry fileEntry,
        SyncOperationType operation,
        Guid? sourceDeviceId = null)
    {
        return new SyncDeltaLog
        {
            SubspaceId = subspaceId,
            FileEntryId = fileEntry.Id,
            SourceDeviceId = sourceDeviceId,
            RelativePath = fileEntry.RelativePath,
            Operation = operation,
            FileVersion = fileEntry.Version,
            OccurredAtUtc = DateTimeOffset.UtcNow
        };
    }
}
