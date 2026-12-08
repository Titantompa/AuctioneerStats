using System.Data.Common;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AuctioneerStats.Data;

internal static class SqliteBatchInsert
{
    // Keep named parameter lookups cheap while writing several rows per execution.
    private const int RowsPerStatement = 32;

    public static async Task ExecuteAsync<T>(AppDbContext context, string insertSql, int columnCount,
        IEnumerable<T> rows, Func<T, object?[]> getValues, CancellationToken cancellationToken)
    {
        using var command = context.Database.GetDbConnection().CreateCommand();
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("Batch inserts require an active transaction.");
        if (context.Database.GetCommandTimeout() is { } timeout)
        {
            command.CommandTimeout = timeout;
        }

        try
        {
            foreach (var batch in rows.Chunk(RowsPerStatement))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (command.Parameters.Count != batch.Length * columnCount)
                {
                    Prepare(command, insertSql, batch.Length, columnCount);
                }

                var parameterIndex = 0;
                foreach (var row in batch)
                {
                    foreach (var value in getValues(row))
                    {
                        command.Parameters[parameterIndex++].Value = value ?? DBNull.Value;
                    }
                }

                await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (SqliteException exception)
        {
            throw new DbUpdateException("An error occurred while inserting an import batch.", exception);
        }
    }

    private static void Prepare(DbCommand command, string insertSql, int rowCount, int columnCount)
    {
        command.Parameters.Clear();
        var sql = new StringBuilder(insertSql).Append(' ');
        for (var row = 0; row < rowCount; row++)
        {
            if (row > 0)
            {
                sql.Append(", ");
            }

            sql.Append('(');
            for (var column = 0; column < columnCount; column++)
            {
                if (column > 0)
                {
                    sql.Append(", ");
                }

                var parameter = command.CreateParameter();
                parameter.ParameterName = $"$p{command.Parameters.Count}";
                command.Parameters.Add(parameter);
                sql.Append(parameter.ParameterName);
            }

            sql.Append(')');
        }

        command.CommandText = sql.ToString();
        command.Prepare();
    }
}
