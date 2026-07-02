using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactoryShield.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkflowEntities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "approval_event",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approval_stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cosigner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    comment = table.Column<string>(type: "text", nullable: true),
                    source_artifact_ref = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    validated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_timestamp = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    server_timestamp = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    ip_session_hash = table.Column<string>(type: "character varying(64)", unicode: false, maxLength: 64, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_approval_event", x => x.id);
                    table.ForeignKey(
                        name: "FK_approval_event_cases_case_id",
                        column: x => x.case_id,
                        principalSchema: "factoryshield",
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "case_state_log",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    to_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    device_timestamp = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    server_timestamp = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_case_state_log", x => x.id);
                    table.ForeignKey(
                        name: "FK_case_state_log_cases_case_id",
                        column: x => x.case_id,
                        principalSchema: "factoryshield",
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "corrective_action",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    action_title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    action_description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    capa_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    assigned_owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_owner_display_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    delegated_approver_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    delegated_approver_display_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    due_date = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    completion_percentage = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    action_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    completion_date = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    capa_sla_due_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    closure_reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    last_updated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_corrective_action", x => x.id);
                    table.ForeignKey(
                        name: "FK_corrective_action_cases_case_id",
                        column: x => x.case_id,
                        principalSchema: "factoryshield",
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "escalation_event",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<string>(type: "character varying(8)", unicode: false, maxLength: 8, nullable: false),
                    fired_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    notified_user_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    resolution = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_escalation_event", x => x.id);
                    table.ForeignKey(
                        name: "FK_escalation_event_cases_case_id",
                        column: x => x.case_id,
                        principalSchema: "factoryshield",
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "investigation_checklist_progress",
                schema: "factoryshield",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checklist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_index = table.Column<int>(type: "integer", nullable: false),
                    item_label = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    completed = table.Column<bool>(type: "boolean", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_timestamp = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    server_timestamp = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    comment = table.Column<string>(type: "text", nullable: true),
                    investigation_methodology_used = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    methodology_rationale = table.Column<string>(type: "text", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_investigation_checklist_progress", x => x.id);
                    table.ForeignKey(
                        name: "FK_investigation_checklist_progress_cases_case_id",
                        column: x => x.case_id,
                        principalSchema: "factoryshield",
                        principalTable: "cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_approval_event_actor_id",
                schema: "factoryshield",
                table: "approval_event",
                column: "actor_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_event_case_id_approval_stage",
                schema: "factoryshield",
                table: "approval_event",
                columns: new[] { "case_id", "approval_stage" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_event_case_id_server_timestamp",
                schema: "factoryshield",
                table: "approval_event",
                columns: new[] { "case_id", "server_timestamp" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_event_cosigner_id",
                schema: "factoryshield",
                table: "approval_event",
                column: "cosigner_id",
                filter: "\"cosigner_id\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_approval_event_stage_action",
                schema: "factoryshield",
                table: "approval_event",
                columns: new[] { "approval_stage", "action" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_event_validated_by_user_id",
                schema: "factoryshield",
                table: "approval_event",
                column: "validated_by_user_id",
                filter: "\"validated_by_user_id\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_case_state_log_actor_id",
                schema: "factoryshield",
                table: "case_state_log",
                column: "actor_id",
                filter: "\"actor_id\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_case_state_log_case_id_server_timestamp",
                schema: "factoryshield",
                table: "case_state_log",
                columns: new[] { "case_id", "server_timestamp" });

            migrationBuilder.CreateIndex(
                name: "ix_case_state_log_reason_code",
                schema: "factoryshield",
                table: "case_state_log",
                column: "reason_code",
                filter: "\"reason_code\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_case_state_log_server_timestamp",
                schema: "factoryshield",
                table: "case_state_log",
                column: "server_timestamp");

            migrationBuilder.CreateIndex(
                name: "ix_case_state_log_to_state",
                schema: "factoryshield",
                table: "case_state_log",
                column: "to_state");

            migrationBuilder.CreateIndex(
                name: "ix_corrective_action_assigned_owner_user_id",
                schema: "factoryshield",
                table: "corrective_action",
                column: "assigned_owner_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_corrective_action_capa_sla_due_at",
                schema: "factoryshield",
                table: "corrective_action",
                column: "capa_sla_due_at");

            migrationBuilder.CreateIndex(
                name: "ix_corrective_action_case_id_action_status",
                schema: "factoryshield",
                table: "corrective_action",
                columns: new[] { "case_id", "action_status" });

            migrationBuilder.CreateIndex(
                name: "ix_corrective_action_case_id_created_at",
                schema: "factoryshield",
                table: "corrective_action",
                columns: new[] { "case_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_corrective_action_closure_reason",
                schema: "factoryshield",
                table: "corrective_action",
                column: "closure_reason",
                filter: "\"closure_reason\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_corrective_action_created_by_user_id",
                schema: "factoryshield",
                table: "corrective_action",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_corrective_action_owner_action_status",
                schema: "factoryshield",
                table: "corrective_action",
                columns: new[] { "assigned_owner_user_id", "action_status" });

            migrationBuilder.CreateIndex(
                name: "ix_escalation_event_case_id_fired_at",
                schema: "factoryshield",
                table: "escalation_event",
                columns: new[] { "case_id", "fired_at" });

            migrationBuilder.CreateIndex(
                name: "ix_escalation_event_fired_at",
                schema: "factoryshield",
                table: "escalation_event",
                column: "fired_at");

            migrationBuilder.CreateIndex(
                name: "ix_escalation_event_resolution",
                schema: "factoryshield",
                table: "escalation_event",
                column: "resolution");

            migrationBuilder.CreateIndex(
                name: "ix_escalation_event_rule_id",
                schema: "factoryshield",
                table: "escalation_event",
                column: "rule_id");

            migrationBuilder.CreateIndex(
                name: "ix_investigation_checklist_progress_actor_id",
                schema: "factoryshield",
                table: "investigation_checklist_progress",
                column: "actor_id",
                filter: "\"actor_id\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_investigation_checklist_progress_case_id_item_index",
                schema: "factoryshield",
                table: "investigation_checklist_progress",
                columns: new[] { "case_id", "item_index" });

            migrationBuilder.CreateIndex(
                name: "ix_investigation_checklist_progress_case_id_server_timestamp",
                schema: "factoryshield",
                table: "investigation_checklist_progress",
                columns: new[] { "case_id", "server_timestamp" });

            migrationBuilder.CreateIndex(
                name: "ix_investigation_checklist_progress_checklist_id",
                schema: "factoryshield",
                table: "investigation_checklist_progress",
                column: "checklist_id");

            migrationBuilder.CreateIndex(
                name: "ix_investigation_checklist_progress_methodology",
                schema: "factoryshield",
                table: "investigation_checklist_progress",
                column: "investigation_methodology_used",
                filter: "\"investigation_methodology_used\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_event",
                schema: "factoryshield");

            migrationBuilder.DropTable(
                name: "case_state_log",
                schema: "factoryshield");

            migrationBuilder.DropTable(
                name: "corrective_action",
                schema: "factoryshield");

            migrationBuilder.DropTable(
                name: "escalation_event",
                schema: "factoryshield");

            migrationBuilder.DropTable(
                name: "investigation_checklist_progress",
                schema: "factoryshield");
        }
    }
}
