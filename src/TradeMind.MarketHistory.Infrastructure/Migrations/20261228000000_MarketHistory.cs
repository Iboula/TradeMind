using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradeMind.MarketHistory.Infrastructure.Migrations;

[DbContext(typeof(MarketHistoryDbContext))]
[Migration("20261228000000_MarketHistory")]
public partial class MarketHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "market_history_datasets",
            columns: table => new
            {
                sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                instrument = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                timeframe = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                broker_symbol = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                source_server = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                requested_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                requested_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                rows = table.Column<int>(type: "integer", nullable: false),
                bars_inserted = table.Column<int>(type: "integer", nullable: false),
                point = table.Column<decimal>(type: "numeric(20,10)", precision: 20, scale: 10, nullable: false),
                imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_market_history_datasets", x => x.sha256);
                table.CheckConstraint("ck_market_history_datasets_sha256", "char_length(sha256) = 64");
            });

        migrationBuilder.CreateTable(
            name: "market_history_bars",
            columns: table => new
            {
                instrument = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                timeframe = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                time = table.Column<long>(type: "bigint", nullable: false),
                open = table.Column<long>(type: "bigint", nullable: false),
                high = table.Column<long>(type: "bigint", nullable: false),
                low = table.Column<long>(type: "bigint", nullable: false),
                close = table.Column<long>(type: "bigint", nullable: false),
                tick_volume = table.Column<long>(type: "bigint", nullable: false),
                spread = table.Column<int>(type: "integer", nullable: false),
                real_volume = table.Column<long>(type: "bigint", nullable: false),
                dataset_sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_market_history_bars", x => new { x.instrument, x.timeframe, x.time });
                table.CheckConstraint("ck_market_history_bars_ohlc", "low > 0 AND high >= low AND open BETWEEN low AND high AND close BETWEEN low AND high");
                table.CheckConstraint("ck_market_history_bars_spread", "spread >= 0");
                table.ForeignKey(
                    name: "FK_market_history_bars_market_history_datasets_dataset_sha256",
                    column: x => x.dataset_sha256,
                    principalTable: "market_history_datasets",
                    principalColumn: "sha256",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_market_history_bars_dataset_sha256",
            table: "market_history_bars",
            column: "dataset_sha256");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "market_history_bars");
        migrationBuilder.DropTable(name: "market_history_datasets");
    }
}
