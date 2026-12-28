using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.MarketHistory.Infrastructure;

/// <summary>
/// Imports a verified dataset in one transaction: bars are bulk-copied into a staging table, compared with
/// the stored bars, and inserted only when no stored bar differs. A per-series advisory lock serialises
/// concurrent imports of the same instrument and timeframe.
/// </summary>
public sealed class PostgreSqlMarketHistoryStore(MarketHistoryDbContext context) : IMarketHistoryStore
{
    public async Task<MarketDatasetImportResult> SaveBarsAsync(HistoricalBarDataset dataset, DateTimeOffset importedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var manifest = dataset.Manifest;
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, transaction, "SELECT pg_advisory_xact_lock(hashtext(@series))", cancellationToken, ("series", $"{manifest.Instrument}|{manifest.Timeframe}")).ConfigureAwait(false);
        var existing = await ScalarAsync(connection, transaction, "SELECT count(*) FROM market_history_datasets WHERE sha256 = @sha", cancellationToken, ("sha", manifest.Sha256.ToLowerInvariant())).ConfigureAwait(false);
        if (existing > 0)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new MarketDatasetImportResult(MarketDatasetImportStatus.AlreadyImported, manifest.Sha256, manifest.Rows, 0, manifest.Rows, 0);
        }

        await ExecuteAsync(connection, transaction, """
            CREATE TEMP TABLE market_history_staging (
                time bigint PRIMARY KEY, open bigint, high bigint, low bigint, close bigint,
                tick_volume bigint, spread integer, real_volume bigint) ON COMMIT DROP
            """, cancellationToken).ConfigureAwait(false);
        await using (var writer = await connection.BeginBinaryImportAsync(
            "COPY market_history_staging (time, open, high, low, close, tick_volume, spread, real_volume) FROM STDIN (FORMAT BINARY)", cancellationToken).ConfigureAwait(false))
        {
            foreach (var bar in dataset.Bars)
            {
                await writer.StartRowAsync(cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.Time, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.Open, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.High, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.Low, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.Close, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.TickVolume, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.Spread, NpgsqlDbType.Integer, cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(bar.RealVolume, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
            }

            await writer.CompleteAsync(cancellationToken).ConfigureAwait(false);
        }

        const string join = "FROM market_history_staging s JOIN market_history_bars b ON b.instrument = @instrument AND b.timeframe = @timeframe AND b.time = s.time";
        var series = new (string, object)[] { ("instrument", manifest.Instrument), ("timeframe", manifest.Timeframe!) };
        var conflicts = (int)await ScalarAsync(connection, transaction,
            $"SELECT count(*) {join} WHERE (b.open, b.high, b.low, b.close, b.tick_volume, b.spread, b.real_volume) IS DISTINCT FROM (s.open, s.high, s.low, s.close, s.tick_volume, s.spread, s.real_volume)",
            cancellationToken, series).ConfigureAwait(false);
        var present = (int)await ScalarAsync(connection, transaction, $"SELECT count(*) {join}", cancellationToken, series).ConfigureAwait(false) - conflicts;
        if (conflicts > 0)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new MarketDatasetImportResult(MarketDatasetImportStatus.Conflict, manifest.Sha256, manifest.Rows, 0, present, conflicts);
        }

        await ExecuteAsync(connection, transaction, """
            INSERT INTO market_history_datasets (sha256, instrument, timeframe, broker_symbol, source_server, requested_from, requested_to, rows, bars_inserted, point, imported_at)
            VALUES (@sha, @instrument, @timeframe, @symbol, @server, @from, @to, @rows, @inserted, @point, @importedAt)
            """, cancellationToken,
            ("sha", manifest.Sha256.ToLowerInvariant()), ("instrument", manifest.Instrument), ("timeframe", manifest.Timeframe!),
            ("symbol", manifest.BrokerSymbol), ("server", manifest.SourceServer), ("from", manifest.RequestedFrom.ToUniversalTime()),
            ("to", manifest.RequestedTo.ToUniversalTime()), ("rows", manifest.Rows), ("inserted", manifest.Rows - present),
            ("point", manifest.Point), ("importedAt", importedAt.ToUniversalTime())).ConfigureAwait(false);
        var inserted = await ExecuteAsync(connection, transaction, """
            INSERT INTO market_history_bars (instrument, timeframe, time, open, high, low, close, tick_volume, spread, real_volume, dataset_sha256)
            SELECT @instrument, @timeframe, time, open, high, low, close, tick_volume, spread, real_volume, @sha FROM market_history_staging
            ON CONFLICT (instrument, timeframe, time) DO NOTHING
            """, cancellationToken, ("instrument", manifest.Instrument), ("timeframe", manifest.Timeframe!), ("sha", manifest.Sha256.ToLowerInvariant())).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new MarketDatasetImportResult(MarketDatasetImportStatus.Imported, manifest.Sha256, manifest.Rows, inserted, present, 0);
    }

    public async Task<IReadOnlyList<HistoricalBar>> GetBarsAsync(string instrument, string timeframe, long fromInclusive, long toExclusive, CancellationToken cancellationToken)
    {
        var rows = await context.Bars.AsNoTracking()
            .Where(bar => bar.Instrument == instrument && bar.Timeframe == timeframe && bar.Time >= fromInclusive && bar.Time < toExclusive)
            .OrderBy(bar => bar.Time)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(bar => new HistoricalBar(bar.Time, bar.Open, bar.High, bar.Low, bar.Close, bar.TickVolume, bar.Spread, bar.RealVolume)).ToArray();
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = Create(connection, transaction, sql, parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<long> ScalarAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = Create(connection, transaction, sql, parameters);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static NpgsqlCommand Create(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }
}
