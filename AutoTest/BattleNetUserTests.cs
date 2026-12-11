using AutoTest.Utils;
using Core.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AutoTest;

[Collection("DatabaseTests")]
public sealed class BattleNetUserTests(TestDbContextFactory factory)
{
    private const string UserId = "test-hashed-user-id";

    [Fact]
    public async Task InsertingDuplicateIdViolatesPrimaryKey()
    {
        await using var database = await factory.CreateDatabaseAsync();
        await using (var context = database.CreateDbContext())
        {
            context.BattleNetUsers.Add(new BattleNetUser(UserId));
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            context.BattleNetUsers.Add(new BattleNetUser(UserId));
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            var sqliteError = Assert.IsType<SqliteException>(error.InnerException);
            Assert.Equal(SQLitePCL.raw.SQLITE_CONSTRAINT_PRIMARYKEY, sqliteError.SqliteExtendedErrorCode);
        }

        await using var verification = database.CreateDbContext();
        var user = Assert.Single(await verification.BattleNetUsers.ToListAsync());
        Assert.Equal(UserId, user.Id);
    }

    [Fact]
    public async Task DeletingUserRemovesPersistedRow()
    {
        await using var database = await factory.CreateDatabaseAsync();
        await using (var context = database.CreateDbContext())
        {
            context.BattleNetUsers.Add(new BattleNetUser(UserId));
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            var user = await context.BattleNetUsers.SingleAsync(user => user.Id == UserId);
            context.BattleNetUsers.Remove(user);
            await context.SaveChangesAsync();
        }

        await using var verification = database.CreateDbContext();
        Assert.Empty(await verification.BattleNetUsers.ToListAsync());
    }
}
