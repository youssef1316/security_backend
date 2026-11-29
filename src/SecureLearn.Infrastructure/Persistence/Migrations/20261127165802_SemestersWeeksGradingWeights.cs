using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecureLearn.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SemestersWeeksGradingWeights : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "passing_grade",
                table: "course_offerings",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 50m); // existing offerings get the default pass mark

            migrationBuilder.AddColumn<int>(
                name: "week_count",
                table: "course_offerings",
                type: "integer",
                nullable: false,
                defaultValue: 12); // existing offerings get the 12 weekly segments

            migrationBuilder.AddColumn<bool>(
                name: "is_hidden",
                table: "course_materials",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "week_number",
                table: "course_materials",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_graded",
                table: "assignments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "week_number",
                table: "assignments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "weight_percent",
                table: "assignments",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            // ---- Data: the two fixed semesters replace the free-text term, and their dates are calculated ----
            // 'Term 1' / 'Term 2' become 'Semester 1' / 'Semester 2'. Any other value is refused with a clear message instead of being
            // merged silently (two terms of one course could otherwise collide on the unique index).
            migrationBuilder.Sql("""
                UPDATE course_offerings SET term = 'Semester 1' WHERE term = 'Term 1';
                UPDATE course_offerings SET term = 'Semester 2' WHERE term = 'Term 2';
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM course_offerings WHERE term NOT IN ('Semester 1', 'Semester 2')) THEN
                        RAISE EXCEPTION 'course_offerings.term holds a value other than Term 1 / Term 2. Rename those offerings to Semester 1 or Semester 2 first.';
                    END IF;
                END $$;
                """);

            // Semester 1 = 15 Sep to 15 Dec of the first year of 'YYYY/YY'; Semester 2 = 15 Jan to 15 Apr of the second year.
            migrationBuilder.Sql("""
                UPDATE course_offerings SET
                    start_date = CASE term
                        WHEN 'Semester 1' THEN make_date(CAST(substr(academic_year, 1, 4) AS integer), 9, 15)
                        ELSE make_date(CAST(substr(academic_year, 1, 4) AS integer) + 1, 1, 15) END,
                    end_date = CASE term
                        WHEN 'Semester 1' THEN make_date(CAST(substr(academic_year, 1, 4) AS integer), 12, 15)
                        ELSE make_date(CAST(substr(academic_year, 1, 4) AS integer) + 1, 4, 15) END;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_course_offerings_passing_grade",
                table: "course_offerings",
                sql: "passing_grade >= 0 AND passing_grade <= 100");

            migrationBuilder.AddCheckConstraint(
                name: "ck_course_offerings_term",
                table: "course_offerings",
                sql: "term IN ('Semester 1', 'Semester 2')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_course_offerings_week_count",
                table: "course_offerings",
                sql: "week_count >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_course_materials_week_number",
                table: "course_materials",
                sql: "week_number IS NULL OR week_number >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_assignments_week_number",
                table: "assignments",
                sql: "week_number IS NULL OR week_number >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_assignments_weight",
                table: "assignments",
                sql: "(is_graded AND weight_percent > 0 AND weight_percent <= 100) OR (NOT is_graded AND weight_percent IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_course_offerings_passing_grade",
                table: "course_offerings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_course_offerings_term",
                table: "course_offerings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_course_offerings_week_count",
                table: "course_offerings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_course_materials_week_number",
                table: "course_materials");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assignments_week_number",
                table: "assignments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assignments_weight",
                table: "assignments");

            // The old free-text terms come back; the calculated dates stay (the old typed dates are not kept anywhere).
            migrationBuilder.Sql("""
                UPDATE course_offerings SET term = 'Term 1' WHERE term = 'Semester 1';
                UPDATE course_offerings SET term = 'Term 2' WHERE term = 'Semester 2';
                """);

            migrationBuilder.DropColumn(
                name: "passing_grade",
                table: "course_offerings");

            migrationBuilder.DropColumn(
                name: "week_count",
                table: "course_offerings");

            migrationBuilder.DropColumn(
                name: "is_hidden",
                table: "course_materials");

            migrationBuilder.DropColumn(
                name: "week_number",
                table: "course_materials");

            migrationBuilder.DropColumn(
                name: "is_graded",
                table: "assignments");

            migrationBuilder.DropColumn(
                name: "week_number",
                table: "assignments");

            migrationBuilder.DropColumn(
                name: "weight_percent",
                table: "assignments");
        }
    }
}
