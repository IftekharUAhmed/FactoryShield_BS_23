using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactoryShield.Infrastructure.Migrations
{
    /// <summary>
    /// Adds database-level INSERT-only enforcement on the audit tables
    /// mandated by Monitoring &amp; Governance Spec §12.1 and NFR-AUD-*:
    /// <c>case_state_log</c>, <c>approval_event</c>, <c>escalation_event</c>,
    /// and <c>investigation_checklist_progress</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Why DB triggers (and not just app-level convention)?</strong>
    /// Audit immutability is a compliance invariant — once a
    /// <c>case_state_log</c> row is written, it MUST NOT be editable
    /// or deletable by anyone, including the application. Application
    /// convention is bypassable; a DB trigger is not. Triggers are
    /// owned by the migration role (typically a high-privilege role
    /// that owns the schema) so the application role cannot ALTER /
    /// DROP them at runtime.
    /// </para>
    /// <para>
    /// <strong>Implementation strategy.</strong> A security-definer
    /// function <c>factoryshield.fn_audit_immutable()</c> is created
    /// in the <c>factoryshield</c> schema and re-used by all four
    /// BEFORE UPDATE OR DELETE triggers. The function consults a
    /// session-local setting (<c>factoryshield.allow_audit_mutation</c>)
    /// so maintenance operations (data fixups, audit-export pruning,
    /// DBA-driven redaction) can opt in by issuing
    /// <c>SET LOCAL factoryshield.allow_audit_mutation = 'on';</c>
    /// inside a transaction. Outside that opt-in, any UPDATE or
    /// DELETE on an audit table raises <c>P0001</c> with a stable
    /// SQLSTATE + a structured detail message.
    /// </para>
    /// <para>
    /// <strong>Failure containment.</strong> The triggers run
    /// BEFORE UPDATE / DELETE — so the row is never visible in the
    /// <c>RETURNING</c> clause of a malicious transaction, and the
    /// statement aborts cleanly. The triggers do NOT block TRUNCATE
    /// (TRUNCATE bypasses BEFORE triggers in Postgres) — TRUNCATE
    /// is reserved to schema owners / DBA-grade roles; the
    /// application role does not have TRUNCATE permission on audit
    /// tables per the security tier of the §12.1 schema definition.
    /// </para>
    /// <para>
    /// <strong>Multi-tenant scope.</strong> Triggers are schema-scoped
    /// (the <c>factoryshield</c> schema only) — they enforce
    /// immutability across every tenant because the audit tables are
    /// not partitioned by tenant_id. Per-tenant partitioning lives
    /// at the application tier (every query carries a tenant filter).
    /// </para>
    /// </remarks>
    public partial class AddAuditImmutabilityTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ──────────────────────────────────────────────────────────
            //  1. Security-definer function — single source of truth for
            //     the immutability check. Owned by the migration role
            //     so the application role cannot ALTER or DROP it.
            // ──────────────────────────────────────────────────────────
            migrationBuilder.Sql(@"
                CREATE OR REPLACE FUNCTION factoryshield.fn_audit_immutable()
                RETURNS trigger
                LANGUAGE plpgsql
                SECURITY DEFINER
                SET search_path = pg_catalog, public
                AS $$
                DECLARE
                    allow_setting text;
                BEGIN
                    -- Read the opt-in session setting. NULL when the
                    -- caller has not issued SET LOCAL — equivalent to
                    -- 'off'.
                    allow_setting := current_setting(
                        'factoryshield.allow_audit_mutation', true);

                    IF coalesce(allow_setting, 'off') = 'on' THEN
                        -- Maintenance bypass — proceed with the
                        -- mutation. The trigger still records nothing;
                        -- audit immutability is lifted for this
                        -- transaction only.
                        IF (TG_OP = 'DELETE') THEN
                            RETURN OLD;
                        ELSE
                            RETURN NEW;
                        END IF;
                    END IF;

                    -- Hard rejection — immutable audit row.
                    RAISE EXCEPTION
                        'factoryshield: audit table ''%'' is immutable; % is not permitted (NFR-AUD-*)',
                        TG_TABLE_NAME,
                        TG_OP
                        USING ERRCODE = 'P0001',
                              HINT    = 'Maintenance operations must SET LOCAL factoryshield.allow_audit_mutation = ''on'' inside an explicit transaction.';
                END;
                $$;");

            // Force the function to be owned by the schema owner so
            // the application role cannot replace the body with a
            // permissive variant.
            migrationBuilder.Sql(@"
                ALTER FUNCTION factoryshield.fn_audit_immutable()
                OWNER TO CURRENT_USER;");

            // ──────────────────────────────────────────────────────────
            //  2. BEFORE UPDATE OR DELETE triggers on every audit table.
            //     The trigger name follows the §12.1 convention:
            //     <table>_immutable_trg.
            // ──────────────────────────────────────────────────────────
            migrationBuilder.Sql(@"
                CREATE TRIGGER trg_case_state_log_immutable
                BEFORE UPDATE OR DELETE ON factoryshield.case_state_log
                FOR EACH ROW
                EXECUTE FUNCTION factoryshield.fn_audit_immutable();");

            migrationBuilder.Sql(@"
                CREATE TRIGGER trg_approval_event_immutable
                BEFORE UPDATE OR DELETE ON factoryshield.approval_event
                FOR EACH ROW
                EXECUTE FUNCTION factoryshield.fn_audit_immutable();");

            migrationBuilder.Sql(@"
                CREATE TRIGGER trg_escalation_event_immutable
                BEFORE UPDATE OR DELETE ON factoryshield.escalation_event
                FOR EACH ROW
                EXECUTE FUNCTION factoryshield.fn_audit_immutable();");

            migrationBuilder.Sql(@"
                CREATE TRIGGER trg_investigation_checklist_progress_immutable
                BEFORE UPDATE OR DELETE ON factoryshield.investigation_checklist_progress
                FOR EACH ROW
                EXECUTE FUNCTION factoryshield.fn_audit_immutable();");
        }

        /// <inheritdoc />
        /// <remarks>
        /// The Down path drops the triggers in reverse order, then
        /// drops the security-definer function. Order matters — a
        /// trigger must be dropped before its underlying function or
        /// the DROP would fail with a dependency error.
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS trg_investigation_checklist_progress_immutable ON factoryshield.investigation_checklist_progress;");

            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS trg_escalation_event_immutable ON factoryshield.escalation_event;");

            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS trg_approval_event_immutable ON factoryshield.approval_event;");

            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS trg_case_state_log_immutable ON factoryshield.case_state_log;");

            migrationBuilder.Sql(
                "DROP FUNCTION IF EXISTS factoryshield.fn_audit_immutable();");
        }
    }
}