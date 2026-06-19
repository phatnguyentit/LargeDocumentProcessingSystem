using Npgsql;

namespace PdfProcessing.Core.Data;

/// <summary>Owns the Npgsql data source (connection pool) for the process.</summary>
public sealed class Db : IDisposable
{
    private readonly NpgsqlDataSource _dataSource;

    public Db(string connectionString)
    {
        // Map snake_case columns to PascalCase record properties.
        Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
        _dataSource = new NpgsqlDataSourceBuilder(connectionString).Build();
    }

    public NpgsqlConnection OpenConnection() => _dataSource.OpenConnection();

    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default)
        => await _dataSource.OpenConnectionAsync(ct);

    public void Dispose() => _dataSource.Dispose();
}
