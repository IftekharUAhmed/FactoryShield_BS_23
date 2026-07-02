using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactoryShield.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialIncidentSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "factoryshield");

            migrationBuilder.CreateTable(
                name: "cases",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    reference_token = table.Column<string>(type: "character(16)", unicode: false, fixedLength: true, maxLength: 16, nullable: true),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    short_description = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    long_description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    facility_id = table.Column<Guid>(type: "uuid", nullable: false),
                    department = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    section_id = table.Column<Guid>(type: "uuid", nullable: true),
                    line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    machine_id = table.Column<Guid>(type: "uuid", nullable: true),
                    location_text = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    local_draft_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    device_id = table.Column<Guid>(type: "uuid", nullable: true),
                    offline_payload_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    local_event_time = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    device_timestamp = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    sync_attempt_count = table.Column<int>(type: "integer", nullable: true),
                    last_sync_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    reporter_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reporting_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reporter_visibility = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    follow_up_allowed = table.Column<bool>(type: "boolean", nullable: false),
                    gps_lat = table.Column<decimal>(type: "numeric(9,6)", nullable: true),
                    gps_lng = table.Column<decimal>(type: "numeric(9,6)", nullable: true),
                    gps_accuracy_meters = table.Column<decimal>(type: "numeric(6,2)", nullable: true),
                    preferred_language = table.Column<string>(type: "character varying(5)", unicode: false, maxLength: 5, nullable: false),
                    qr_code_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reporter_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_fingerprint_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    affected_worker_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reported_by_label = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    report_on_behalf = table.Column<bool>(type: "boolean", nullable: false),
                    verbal_report_received_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    source_visibility = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    routed_to_level = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    routed_to_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    claimed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    claimed_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    triaged_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    assigned_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    last_updated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    triage_sla_due_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    assignment_sla_due_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    resolution_sla_due_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cases", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "business_impact",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    affected_quantity = table.Column<int>(type: "integer", nullable: true),
                    unit_of_measure = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    estimated_loss_usd = table.Column<decimal>(type: "numeric(15,2)", nullable: true),
                    currency_native = table.Column<string>(type: "character(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: true),
                    loss_native_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    fx_rate_snapshot = table.Column<decimal>(type: "numeric(10,6)", nullable: true),
                    fx_rate_snapshot_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    estimation_stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    estimated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    estimated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    confidence = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_business_impact", x => x.id);
                    table.ForeignKey(
                        name: "FK_business_impact_cases_case_id",
                        column: x => x.case_id,
                        principalSchema: "factoryshield",
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rmg_context",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    buyer_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    style_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    production_order_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    sub_category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    department = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    populated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    populated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    confidence_score = table.Column<decimal>(type: "numeric(3,2)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rmg_context", x => x.id);
                    table.ForeignKey(
                        name: "FK_rmg_context_cases_case_id",
                        column: x => x.case_id,
                        principalSchema: "factoryshield",
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_business_impact_estimated_by",
                schema: "factoryshield",
                table: "business_impact",
                column: "estimated_by",
                filter: "\"estimated_by\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_business_impact_estimated_loss_usd",
                schema: "factoryshield",
                table: "business_impact",
                column: "estimated_loss_usd",
                filter: "\"estimated_loss_usd\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_business_impact_estimation_stage",
                schema: "factoryshield",
                table: "business_impact",
                column: "estimation_stage");

            migrationBuilder.CreateIndex(
                name: "ux_business_impact_case_id",
                schema: "factoryshield",
                table: "business_impact",
                column: "case_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cases_claimed_by",
                schema: "factoryshield",
                table: "cases",
                column: "claimed_by");

            migrationBuilder.CreateIndex(
                name: "ix_cases_facility_id",
                schema: "factoryshield",
                table: "cases",
                column: "facility_id");

            migrationBuilder.CreateIndex(
                name: "ix_cases_routed_to_level",
                schema: "factoryshield",
                table: "cases",
                column: "routed_to_level");

            migrationBuilder.CreateIndex(
                name: "ix_cases_severity",
                schema: "factoryshield",
                table: "cases",
                column: "severity");

            migrationBuilder.CreateIndex(
                name: "ix_cases_state",
                schema: "factoryshield",
                table: "cases",
                column: "state");

            migrationBuilder.CreateIndex(
                name: "ix_cases_submitted_at",
                schema: "factoryshield",
                table: "cases",
                column: "submitted_at");

            migrationBuilder.CreateIndex(
                name: "ix_cases_tenant_id",
                schema: "factoryshield",
                table: "cases",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_cases_triage_sla_due_at",
                schema: "factoryshield",
                table: "cases",
                column: "triage_sla_due_at");

            migrationBuilder.CreateIndex(
                name: "ux_cases_idempotency_key",
                schema: "factoryshield",
                table: "cases",
                column: "idempotency_key",
                unique: true,
                filter: "\"idempotency_key\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_cases_reference_token",
                schema: "factoryshield",
                table: "cases",
                column: "reference_token",
                unique: true,
                filter: "\"reference_token\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_cases_tenant_offline_payload_hash",
                schema: "factoryshield",
                table: "cases",
                columns: new[] { "tenant_id", "offline_payload_hash" },
                unique: true,
                filter: "\"offline_payload_hash\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_cases_tenant_reporter_draft",
                schema: "factoryshield",
                table: "cases",
                columns: new[] { "tenant_id", "reporter_id", "local_draft_id" },
                unique: true,
                filter: "\"local_draft_id\" IS NOT NULL AND \"reporter_id\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_rmg_context_buyer_name",
                schema: "factoryshield",
                table: "rmg_context",
                column: "buyer_name");

            migrationBuilder.CreateIndex(
                name: "ix_rmg_context_production_order_id",
                schema: "factoryshield",
                table: "rmg_context",
                column: "production_order_id",
                filter: "\"production_order_id\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_rmg_context_style_number",
                schema: "factoryshield",
                table: "rmg_context",
                column: "style_number");

            migrationBuilder.CreateIndex(
                name: "ux_rmg_context_case_id",
                schema: "factoryshield",
                table: "rmg_context",
                column: "case_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "business_impact",
                schema: "factoryshield");

            migrationBuilder.DropTable(
                name: "rmg_context",
                schema: "factoryshield");

            migrationBuilder.DropTable(
                name: "cases",
                schema: "factoryshield");
        }
    }
}
