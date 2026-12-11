# Step 1.1 — Battle.net User Persistence

## Goal

Add the first application table to the existing SQLite database so the login step can persist a pseudonymous Battle.net user key.

## Schema and Migration

- Add `BattleNetUser` under `Core/Data/Entities` and expose it as `AppDbContext.BattleNetUsers`.
- Map the entity to the `BattleNetUser` table. Its only column is `Id`, a required `string` stored as SQLite `TEXT`. Configure `Id` as the primary key with `ValueGeneratedNever()`. The caller supplies the hashed identification value. Hash derivation belongs to [Step 1.2](STEP1-2.md).
- Add an EF Core `AddBattleNetUser` migration after `InitialBaseline` and update the model snapshot. Apply it through the existing startup initializer. Keep the existing baseline and supported migration history. Startup must reject unsupported migration histories and leave those databases intact. [Database replacement policy](CONTEXT.md#database-replacement-policy)

## Constraints

- Use C# 14 primary constructors where constructor parameters are needed.
- Configure SQLite keys and indexes through the Fluent API in `OnModelCreating`. The primary key already enforces uniqueness, so the table needs no additional index.
- Keep timestamps in UTC. Restore `DateTime.Kind` to `DateTimeKind.Utc` when reading timestamps from SQLite and convert to the user's timezone only in the Blazor UI. This schema has no timestamps. [Timezone rules](CONTEXT.md#4-timezone--timestamp-handling-rule)

## Test Cases

### BattleNetUser Tests

1. Insert and save a user. Attempt to insert the same `Id` from a separate `AppDbContext` and assert that SQLite rejects it with a primary-key constraint violation. Query with a fresh context and verify that exactly one row remains.
2. Insert and save a user, delete it, and save the deletion. Query with a fresh context and verify that the row is gone.

### Integration Test Setup

- Add `AutoTest/Utils/TestDbContextFactory.cs`. Use the real SQLite provider with foreign keys enabled. Create a uniquely named, shared in-memory database for each test, apply the EF Core migrations with `Database.MigrateAsync()`, and keep one connection open until the test finishes. Contexts created within the test must use the same database. Dispose the connection at the end of the test.
- Define `[CollectionDefinition("DatabaseTests")]` with `ICollectionFixture<TestDbContextFactory>` to share the factory across test classes. Mark the classes that use it with `[Collection("DatabaseTests")]` and inject the fixture. The fixture shares factory setup while each test gets its own database.
- Update the file-backed startup test in `AutoTest/StartupHttpTests.cs` to expect the baseline followed by the new migration and `BattleNetUser` as the only application table. Keep the coverage for WAL mode, restart, and rejection of unsupported databases.

## Completion

Record the implemented schema and migration in [STATE.md](STATE.md) after the step passes its tests.
