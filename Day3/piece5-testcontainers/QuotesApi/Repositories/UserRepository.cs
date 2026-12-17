using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public class UserRepository(QuotesDbContext db) : IUserRepository
{
    public async Task<User?> GetByEmailAsync(
        string email, CancellationToken cancellationToken)
    {
        return await db.Users
            .FirstOrDefaultAsync(u => u.Email == email, cancellationToken);
    }

    public async Task<User?> GetByIdAsync(
        int id, CancellationToken cancellationToken)
    {
        return await db.Users
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    public async Task<User> AddAsync(
        User user, CancellationToken cancellationToken)
    {
        db.Users.Add(user);

        await db.SaveChangesAsync(cancellationToken);

        return user;
    }
}
