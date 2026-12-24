using Microsoft.EntityFrameworkCore.Migrations;

namespace Evaluation.Migrations;

public partial class PersonalHiddenAiVersions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("PersonalHiddenAiVersions", table => new
        {
            UserId = table.Column<string>(type: "TEXT", nullable: false),
            SubmissionId = table.Column<string>(type: "TEXT", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_PersonalHiddenAiVersions", x => new { x.UserId, x.SubmissionId });
            table.ForeignKey("FK_PersonalHiddenAiVersions_AspNetUsers_UserId", x => x.UserId,
                "AspNetUsers", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_PersonalHiddenAiVersions_Submissions_SubmissionId", x => x.SubmissionId,
                "Submissions", "Id", onDelete: ReferentialAction.Cascade);
        });
        migrationBuilder.CreateIndex("IX_PersonalHiddenAiVersions_SubmissionId",
            "PersonalHiddenAiVersions", "SubmissionId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("PersonalHiddenAiVersions");
}
