using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SyncLocalCloud.Domain.Entities;

namespace SyncLocalCloud.Infrastructure.Persistence.Configurations;

public sealed class UserAccountConfiguration : IEntityTypeConfiguration<UserAccount>
{
    public void Configure(EntityTypeBuilder<UserAccount> builder)
    {
        builder.ToTable("users");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Username)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation("NOCASE"); 

        builder.HasIndex(x => x.Username).IsUnique();

        builder.Property(x => x.PasswordHash)
            .IsRequired()
            .HasMaxLength(512);

        builder.Property(x => x.IsAdmin).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.CreatedAtUtc).IsRequired();
        builder.Property(x => x.UpdatedAtUtc).IsRequired();

        
        builder.HasOne(x => x.Subspace)
            .WithOne()
            .HasForeignKey<UserSubspace>(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        
        builder.HasOne(x => x.Subscription)
            .WithOne()
            .HasForeignKey<SubscriptionPlan>(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Devices)
            .WithOne()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Devices)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class UserSubspaceConfiguration : IEntityTypeConfiguration<UserSubspace>
{
    public void Configure(EntityTypeBuilder<UserSubspace> builder)
    {
        builder.ToTable("user_subspaces");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.UserId).IsUnique();
        builder.Property(x => x.RootRelativePath)
            .IsRequired()
            .HasMaxLength(256);
        builder.HasIndex(x => x.RootRelativePath).IsUnique();
        builder.Property(x => x.AllocatedQuotaBytes).IsRequired();
        builder.Property(x => x.UsedBytes).IsRequired();
        builder.Property(x => x.UpdatedAtUtc).IsConcurrencyToken();
    }
}

public sealed class ClientDeviceConfiguration : IEntityTypeConfiguration<ClientDevice>
{
    public void Configure(EntityTypeBuilder<ClientDevice> builder)
    {
        builder.ToTable("client_devices");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.UserId);

        builder.Property(x => x.DeviceName)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(x => x.Platform)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.DeviceTokenHash)
            .IsRequired()
            .HasMaxLength(128);

        builder.HasIndex(x => x.DeviceTokenHash).IsUnique();
        builder.Property(x => x.IsRevoked).IsRequired();
    }
}

public sealed class SubscriptionPlanConfiguration : IEntityTypeConfiguration<SubscriptionPlan>
{
    public void Configure(EntityTypeBuilder<SubscriptionPlan> builder)
    {
        builder.ToTable("subscription_plans");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.UserId).IsUnique();

        builder.Property(x => x.Tier)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.CloudAddonLimitBytes).IsRequired();
    }
}

public sealed class SyncedFileEntryConfiguration : IEntityTypeConfiguration<SyncedFileEntry>
{
    public void Configure(EntityTypeBuilder<SyncedFileEntry> builder)
    {
        builder.ToTable("synced_file_entries");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.RelativePath)
            .IsRequired()
            .HasMaxLength(1024);

        builder.HasIndex(x => new { x.SubspaceId, x.RelativePath }).IsUnique();

        builder.Property(x => x.Sha256Hash)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(x => x.SizeBytes).IsRequired();
        builder.Property(x => x.Version).IsRequired().IsConcurrencyToken();
        builder.Property(x => x.LastModifiedUtc).IsRequired();
        builder.Property(x => x.IsDeleted).IsRequired();

        builder.HasOne<UserSubspace>()
            .WithMany()
            .HasForeignKey(x => x.SubspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SyncDeltaLogConfiguration : IEntityTypeConfiguration<SyncDeltaLog>
{
    public void Configure(EntityTypeBuilder<SyncDeltaLog> builder)
    {
        builder.ToTable("sync_delta_logs");

        builder.HasKey(x => x.SequenceNumber);

        builder.Property(x => x.SequenceNumber)
            .ValueGeneratedOnAdd();

        builder.Property(x => x.Id)
            .ValueGeneratedNever()
            .IsRequired();

        builder.HasIndex(x => x.Id).IsUnique();

       
        builder.HasIndex(x => new { x.SubspaceId, x.SequenceNumber });

        builder.Property(x => x.RelativePath)
            .IsRequired()
            .HasMaxLength(1024);

        builder.Property(x => x.Operation)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.FileVersion).IsRequired();
        builder.Property(x => x.OccurredAtUtc).IsRequired();

        builder.HasOne<UserSubspace>()
            .WithMany()
            .HasForeignKey(x => x.SubspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
