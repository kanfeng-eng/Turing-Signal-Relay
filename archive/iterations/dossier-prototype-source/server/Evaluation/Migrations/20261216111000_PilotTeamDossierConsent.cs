using Microsoft.EntityFrameworkCore.Migrations;

namespace Evaluation.Migrations;

public partial class PilotTeamDossierConsent : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("TeamDossierContacts", t => new
        {
            TeamId = t.Column<string>(type: "TEXT", nullable: false),
            ProtectedEmail = t.Column<string>(type: "TEXT", nullable: true),
            GitHubPrNumber = t.Column<int>(type: "INTEGER", nullable: true),
            AllowPublishedName = t.Column<bool>(type: "INTEGER", nullable: false),
            AllowEmailDelivery = t.Column<bool>(type: "INTEGER", nullable: false),
            UpdatedUtc = t.Column<DateTime>(type: "TEXT", nullable: false),
            ExpiresUtc = t.Column<DateTime>(type: "TEXT", nullable: false),
            ConsentVersion = t.Column<string>(type: "TEXT", nullable: false)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_TeamDossierContacts", x => x.TeamId);
            t.ForeignKey("FK_TeamDossierContacts_Teams_TeamId", x => x.TeamId, "Teams", "Id", onDelete: ReferentialAction.Cascade);
        });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("TeamDossierContacts");
}
