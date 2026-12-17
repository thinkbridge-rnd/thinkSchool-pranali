using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IUserRepository
{
    Task<User?> GetByEmailAsync(
        string email, CancellationToken cancellationToken);

    Task<User?> GetByIdAsync(
        int id, CancellationToken cancellationToken);

    Task<User> AddAsync(
        User user, CancellationToken cancellationToken);
}
