using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecureLearn.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReportWindowIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_created_at",
                table: "user_sessions",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_login_attempts_attempted_at",
                table: "login_attempts",
                column: "attempted_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_user_sessions_created_at",
                table: "user_sessions");

            migrationBuilder.DropIndex(
                name: "ix_login_attempts_attempted_at",
                table: "login_attempts");
        }
    }
}
