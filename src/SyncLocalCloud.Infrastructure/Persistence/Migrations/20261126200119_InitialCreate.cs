using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SyncLocalCloud.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261126200119_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "users",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Username = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false, collation: "NOCASE"),
                PasswordHash = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                IsAdmin = table.Column<bool>(type: "INTEGER", nullable: false),
                IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_users", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "client_devices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                DeviceName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                Platform = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                DeviceTokenHash = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                LastSyncAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                IsRevoked = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_client_devices", x => x.Id);
                table.ForeignKey(
                    name: "FK_client_devices_users_UserId",
                    column: x => x.UserId,
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "subscription_plans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                Tier = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                CloudAddonLimitBytes = table.Column<long>(type: "INTEGER", nullable: false),
                ExpiresAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_subscription_plans", x => x.Id);
                table.ForeignKey(
                    name: "FK_subscription_plans_users_UserId",
                    column: x => x.UserId,
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "user_subspaces",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                RootRelativePath = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                AllocatedQuotaBytes = table.Column<long>(type: "INTEGER", nullable: false),
                UsedBytes = table.Column<long>(type: "INTEGER", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_subspaces", x => x.Id);
                table.ForeignKey(
                    name: "FK_user_subspaces_users_UserId",
                    column: x => x.UserId,
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "sync_delta_logs",
            columns: table => new
            {
                SequenceNumber = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SubspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                FileEntryId = table.Column<Guid>(type: "TEXT", nullable: false),
                SourceDeviceId = table.Column<Guid>(type: "TEXT", nullable: true),
                RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                Operation = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                FileVersion = table.Column<long>(type: "INTEGER", nullable: false),
                OccurredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sync_delta_logs", x => x.SequenceNumber);
                table.ForeignKey(
                    name: "FK_sync_delta_logs_user_subspaces_SubspaceId",
                    column: x => x.SubspaceId,
                    principalTable: "user_subspaces",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "synced_file_entries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                SubspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                Sha256Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                LastModifiedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_synced_file_entries", x => x.Id);
                table.ForeignKey(
                    name: "FK_synced_file_entries_user_subspaces_SubspaceId",
                    column: x => x.SubspaceId,
                    principalTable: "user_subspaces",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_client_devices_DeviceTokenHash",
            table: "client_devices",
            column: "DeviceTokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_client_devices_UserId",
            table: "client_devices",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_subscription_plans_UserId",
            table: "subscription_plans",
            column: "UserId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_sync_delta_logs_Id",
            table: "sync_delta_logs",
            column: "Id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_sync_delta_logs_SubspaceId_SequenceNumber",
            table: "sync_delta_logs",
            columns: new[] { "SubspaceId", "SequenceNumber" });

        migrationBuilder.CreateIndex(
            name: "IX_synced_file_entries_SubspaceId_RelativePath",
            table: "synced_file_entries",
            columns: new[] { "SubspaceId", "RelativePath" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_user_subspaces_RootRelativePath",
            table: "user_subspaces",
            column: "RootRelativePath",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_user_subspaces_UserId",
            table: "user_subspaces",
            column: "UserId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_users_Username",
            table: "users",
            column: "Username",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "client_devices");

        migrationBuilder.DropTable(
            name: "subscription_plans");

        migrationBuilder.DropTable(
            name: "sync_delta_logs");

        migrationBuilder.DropTable(
            name: "synced_file_entries");

        migrationBuilder.DropTable(
            name: "user_subspaces");

        migrationBuilder.DropTable(
            name: "users");
    }
}
