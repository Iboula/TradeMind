using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TradeMind.Brokers.Infrastructure.Persistence;

#nullable disable

namespace TradeMind.Brokers.Infrastructure.Persistence.Migrations;

[Migration("20261221000000_RiskApprovals")]
[DbContext(typeof(BrokerDbContext))]
public partial class RiskApprovals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("broker_risk_approvals", table => new
        {
            tenant_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
            risk_assessment_id = table.Column<Guid>(type: "uuid", nullable: false),
            plan_id = table.Column<Guid>(type: "uuid", nullable: false),
            plan_decision_id = table.Column<Guid>(type: "uuid", nullable: false),
            risk_decision_id = table.Column<Guid>(type: "uuid", nullable: false),
            plan_risk_assessment_id = table.Column<Guid>(type: "uuid", nullable: false),
            plan_instrument = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
            risk_instrument = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
            plan_direction = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
            plan_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
            plan_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
            plan_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            risk_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
            risk_verdict = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
            approved_quantity = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: true),
            approved_entry = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: true),
            approved_stop = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: true),
            stop_direction = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
            risk_completed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
            consumed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            consumed_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
        }, constraints: table => table.PrimaryKey("pk_broker_risk_approvals", x => new { x.tenant_id, x.risk_assessment_id }));

        migrationBuilder.CreateIndex("ix_broker_risk_approvals_plan", "broker_risk_approvals", new[] { "tenant_id", "plan_id" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("broker_risk_approvals");
    }
}
