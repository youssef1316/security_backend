using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecureLearn.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hand-written (no model change). Gives the runtime role <c>lms_app</c> data access only: it can read and write rows
    /// but cannot create, alter or drop anything. The two log tables are append-only for it (no UPDATE, DELETE or
    /// TRUNCATE), so a hacked API cannot rewrite the audit trail. Runs as <c>lms_owner</c>; the role <c>lms_app</c> must
    /// already exist (see deploy/db-init-local.sql). A migration that adds a table must repeat the GRANT for it.
    /// </summary>
    public partial class Grants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Start from nothing, then grant exactly what is needed.
            migrationBuilder.Sql("REVOKE ALL ON ALL TABLES IN SCHEMA public FROM lms_app;");
            migrationBuilder.Sql("REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM lms_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO lms_app;");

            // EF's own bookkeeping table: only the owner (migrations) may touch it.
            migrationBuilder.Sql("REVOKE ALL ON TABLE \"__EFMigrationsHistory\" FROM lms_app;");

            // Append-only tables (design: nobody updates or deletes audit_logs / login_attempts).
            migrationBuilder.Sql("REVOKE UPDATE, DELETE, TRUNCATE ON TABLE audit_logs FROM lms_app;");
            migrationBuilder.Sql("REVOKE UPDATE, DELETE, TRUNCATE ON TABLE login_attempts FROM lms_app;");

            // Needed so INSERT can draw the next id for the identity columns (audit_logs, login_attempts).
            migrationBuilder.Sql("GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO lms_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE ALL ON ALL TABLES IN SCHEMA public FROM lms_app;");
            migrationBuilder.Sql("REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM lms_app;");
        }
    }
}
