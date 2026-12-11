using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Core.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<BattleNetUser> BattleNetUsers => Set<BattleNetUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var users = modelBuilder.Entity<BattleNetUser>();
        users.ToTable("BattleNetUser");
        users.HasKey(user => user.Id);
        users.Property(user => user.Id).IsRequired().HasColumnType("TEXT").ValueGeneratedNever();
    }
}
