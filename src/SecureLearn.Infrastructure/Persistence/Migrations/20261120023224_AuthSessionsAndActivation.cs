using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecureLearn.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// S4: adds <c>user_sessions.ticket_data</c> (the encrypted ticket, D26) and the <c>activation_tokens</c> table (D27).
    /// Per D13 a new table needs its own GRANT: the Grants migration only covered tables that existed then.
    /// Runs as <c>lms_owner</c>; the role <c>lms_app</c> must already exist (deploy/db-init-local.sql).
    /// </summary>
    public partial class AuthSessionsAndActivation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "ticket_data",
                table: "user_sessions",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "activation_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activation_tokens", x => x.id);
                    table.CheckConstraint("ck_activation_tokens_expiry", "expires_at > created_at");
                    table.CheckConstraint("ck_activation_tokens_hash", "token_hash ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "fk_activation_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_activation_tokens_token_hash",
                table: "activation_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_activation_tokens_user_id",
                table: "activation_tokens",
                column: "user_id");

            // D13: lms_app has no default privileges, so the new table must be granted explicitly (row access only).
            // The new column on user_sessions needs nothing: its table-level grant already covers every column.
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE activation_tokens TO lms_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "activation_tokens");

            migrationBuilder.DropColumn(
                name: "ticket_data",
                table: "user_sessions");
        }
    }
}
