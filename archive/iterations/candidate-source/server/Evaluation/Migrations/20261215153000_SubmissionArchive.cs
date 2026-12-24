using Microsoft.EntityFrameworkCore.Migrations;

namespace Evaluation.Migrations;

public partial class SubmissionArchive : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("UploaderUserId", "Submissions", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<DateTime>("ArchivedUtc", "Submissions", type: "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ArchivedUtc", "Submissions");
        migrationBuilder.DropColumn("UploaderUserId", "Submissions");
    }
}
