using Microsoft.EntityFrameworkCore;

namespace TradeMind.MarketHistory.Infrastructure;

public sealed class MarketHistoryDatasetEntity
{
    public string Sha256 { get; set; } = string.Empty;
    public string Instrument { get; set; } = string.Empty;
    public string Timeframe { get; set; } = string.Empty;
    public string BrokerSymbol { get; set; } = string.Empty;
    public string SourceServer { get; set; } = string.Empty;
    public DateTimeOffset RequestedFrom { get; set; }
    public DateTimeOffset RequestedTo { get; set; }
    public int Rows { get; set; }
    public int BarsInserted { get; set; }
    public decimal Point { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
}

public sealed class MarketHistoryBarEntity
{
    public string Instrument { get; set; } = string.Empty;
    public string Timeframe { get; set; } = string.Empty;
    public long Time { get; set; }
    public long Open { get; set; }
    public long High { get; set; }
    public long Low { get; set; }
    public long Close { get; set; }
    public long TickVolume { get; set; }
    public int Spread { get; set; }
    public long RealVolume { get; set; }
    public string DatasetSha256 { get; set; } = string.Empty;
}

public sealed class MarketHistoryDbContext(DbContextOptions<MarketHistoryDbContext> options) : DbContext(options)
{
    public DbSet<MarketHistoryDatasetEntity> Datasets => Set<MarketHistoryDatasetEntity>();
    public DbSet<MarketHistoryBarEntity> Bars => Set<MarketHistoryBarEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MarketHistoryDatasetEntity>(entity =>
        {
            entity.ToTable("market_history_datasets");
            entity.HasKey(item => item.Sha256);
            entity.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64).IsFixedLength();
            entity.Property(item => item.Instrument).HasColumnName("instrument").HasMaxLength(32).IsRequired();
            entity.Property(item => item.Timeframe).HasColumnName("timeframe").HasMaxLength(8).IsRequired();
            entity.Property(item => item.BrokerSymbol).HasColumnName("broker_symbol").HasMaxLength(64).IsRequired();
            entity.Property(item => item.SourceServer).HasColumnName("source_server").HasMaxLength(128).IsRequired();
            entity.Property(item => item.RequestedFrom).HasColumnName("requested_from");
            entity.Property(item => item.RequestedTo).HasColumnName("requested_to");
            entity.Property(item => item.Rows).HasColumnName("rows");
            entity.Property(item => item.BarsInserted).HasColumnName("bars_inserted");
            entity.Property(item => item.Point).HasColumnName("point").HasPrecision(20, 10);
            entity.Property(item => item.ImportedAt).HasColumnName("imported_at");
        });
        modelBuilder.Entity<MarketHistoryBarEntity>(entity =>
        {
            entity.ToTable("market_history_bars");
            entity.HasKey(item => new { item.Instrument, item.Timeframe, item.Time });
            entity.Property(item => item.Instrument).HasColumnName("instrument").HasMaxLength(32);
            entity.Property(item => item.Timeframe).HasColumnName("timeframe").HasMaxLength(8);
            entity.Property(item => item.Time).HasColumnName("time");
            entity.Property(item => item.Open).HasColumnName("open");
            entity.Property(item => item.High).HasColumnName("high");
            entity.Property(item => item.Low).HasColumnName("low");
            entity.Property(item => item.Close).HasColumnName("close");
            entity.Property(item => item.TickVolume).HasColumnName("tick_volume");
            entity.Property(item => item.Spread).HasColumnName("spread");
            entity.Property(item => item.RealVolume).HasColumnName("real_volume");
            entity.Property(item => item.DatasetSha256).HasColumnName("dataset_sha256").HasMaxLength(64).IsFixedLength();
            entity.HasOne<MarketHistoryDatasetEntity>().WithMany().HasForeignKey(item => item.DatasetSha256);
        });
    }
}
