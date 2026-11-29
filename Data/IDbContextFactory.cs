using Microsoft.EntityFrameworkCore;

namespace AuctioneerStats.Data;

/// <summary>
/// Interface for creating DbContext instances in Blazor components.
/// Use this to avoid scoped DbContext lifetime issues.
/// </summary>
public interface IDbContextFactory<TDbContext> where TDbContext : DbContext
{
    Task<TDbContext> CreateAsync();
}
