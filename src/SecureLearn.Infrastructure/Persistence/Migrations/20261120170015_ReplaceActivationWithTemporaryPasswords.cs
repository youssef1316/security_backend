using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecureLearn.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Replaces the activation-code flow with random temporary passwords (D61-D64): drops <c>activation_tokens</c> and
    /// adds <c>users.must_change_password</c> (default false) and <c>users.temp_password_expires_at</c>.
    /// Per D13 no GRANT is needed for the two columns (the table-level grant on <c>users</c> already covers every column);
    /// dropping the table removes its grant with it. Existing accounts that never set a password keep a null hash and
    /// still cannot log in: a System Admin gives them a password with <c>POST /api/admin/users/{id}/temporary-password</c>.
    /// </summary>
    public partial class ReplaceActivationWithTemporaryPasswords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "activation_tokens");

            migrationBuilder.AddColumn<bool>(
                name: "must_change_password",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "temp_password_expires_at",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_temp_password_expiry",
                table: "users",
                sql: "temp_password_expires_at IS NULL OR must_change_password");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_users_temp_password_expiry",
                table: "users");

            migrationBuilder.DropColumn(
                name: "must_change_password",
                table: "users");

            migrationBuilder.DropColumn(
                name: "temp_password_expires_at",
                table: "users");

            migrationBuilder.CreateTable(
                name: "activation_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    token_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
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

            // D13: a table created by a migration needs its own GRANT (lms_app has no default privileges).
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE activation_tokens TO lms_app;");
        }
    }
}
