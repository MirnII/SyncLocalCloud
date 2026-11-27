using SyncLocalCloud.Domain.Entities;

namespace SyncLocalCloud.Application.Interfaces.Persistence;

public interface IUserRepository
{
    Task<bool> ExistsAnyAsync(CancellationToken cancellationToken = default);
    Task<bool> ExistsByUsernameAsync(string username, CancellationToken cancellationToken = default);
    Task<UserAccount?> GetByIdWithDetailsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserAccount?> GetByUsernameWithDetailsAsync(string username, CancellationToken cancellationToken = default);
    Task<ClientDevice?> GetDeviceByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task AddAsync(UserAccount user, CancellationToken cancellationToken = default);
    Task<UserAccount?> GetBySubspaceRootPathAsync(string rootRelativePath, CancellationToken cancellationToken = default);

    Task AddDeviceAsync(ClientDevice device, CancellationToken cancellationToken = default);
}
