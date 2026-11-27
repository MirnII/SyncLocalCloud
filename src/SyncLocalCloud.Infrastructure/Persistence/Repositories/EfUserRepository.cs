using Microsoft.EntityFrameworkCore;
using SyncLocalCloud.Application.Interfaces.Persistence;
using SyncLocalCloud.Domain.Entities;

namespace SyncLocalCloud.Infrastructure.Persistence.Repositories;

public sealed class EfUserRepository(SyncDbContext dbContext) : IUserRepository
{
    public Task<bool> ExistsAnyAsync(CancellationToken cancellationToken = default) =>
        dbContext.Users.AnyAsync(cancellationToken);

    public Task<bool> ExistsByUsernameAsync(string username, CancellationToken cancellationToken = default) =>
        dbContext.Users.AnyAsync(u => u.Username == username, cancellationToken);

    public Task<UserAccount?> GetByIdWithDetailsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        dbContext.Users
            .Include(u => u.Subspace)
            .Include(u => u.Subscription)
            .Include(u => u.Devices)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

    public Task<UserAccount?> GetByUsernameWithDetailsAsync(string username, CancellationToken cancellationToken = default) =>
        dbContext.Users
            .Include(u => u.Subspace)
            .Include(u => u.Subscription)
            .Include(u => u.Devices)
            .FirstOrDefaultAsync(u => u.Username == username, cancellationToken);
    public Task<UserAccount?> GetBySubspaceRootPathAsync(string rootRelativePath, CancellationToken cancellationToken = default) =>
    dbContext.Users
        .Include(u => u.Subspace)
        .FirstOrDefaultAsync(u => u.Subspace.RootRelativePath == rootRelativePath, cancellationToken);


    public Task<ClientDevice?> GetDeviceByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        dbContext.Devices
            .FirstOrDefaultAsync(d => d.DeviceTokenHash == tokenHash, cancellationToken);

    public async Task AddAsync(UserAccount user, CancellationToken cancellationToken = default) =>
        await dbContext.Users.AddAsync(user, cancellationToken);

    public async Task AddDeviceAsync(ClientDevice device, CancellationToken cancellationToken = default) =>
        await dbContext.Devices.AddAsync(device, cancellationToken);
}
