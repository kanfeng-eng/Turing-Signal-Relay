using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evaluation.Migrations
{
    public partial class PersonalMatchInbox : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "InitiatorUserId", table: "Matches", type: "TEXT", nullable: true);
            migrationBuilder.CreateIndex(name: "IX_Matches_InitiatorUserId_CreatedUtc", table: "Matches", columns: new[] { "InitiatorUserId", "CreatedUtc" });

            migrationBuilder.AddColumn<string>(name: "SenderUserId", table: "MatchInvitations", type: "TEXT", nullable: true);
            migrationBuilder.CreateIndex(name: "IX_MatchInvitations_SenderUserId_CreatedUtc", table: "MatchInvitations", columns: new[] { "SenderUserId", "CreatedUtc" });

            migrationBuilder.AddColumn<string>(name: "RecipientUserId", table: "MatchInvitations", type: "TEXT", nullable: true);
            migrationBuilder.CreateIndex(name: "IX_MatchInvitations_RecipientUserId_CreatedUtc", table: "MatchInvitations", columns: new[] { "RecipientUserId", "CreatedUtc" });

            migrationBuilder.AddColumn<string>(name: "ResponderUserId", table: "MatchInvitations", type: "TEXT", nullable: true);
            migrationBuilder.CreateIndex(name: "IX_MatchInvitations_ResponderUserId_CreatedUtc", table: "MatchInvitations", columns: new[] { "ResponderUserId", "CreatedUtc" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_MatchInvitations_ResponderUserId_CreatedUtc", table: "MatchInvitations");
            migrationBuilder.DropColumn(name: "ResponderUserId", table: "MatchInvitations");

            migrationBuilder.DropIndex(name: "IX_MatchInvitations_RecipientUserId_CreatedUtc", table: "MatchInvitations");
            migrationBuilder.DropColumn(name: "RecipientUserId", table: "MatchInvitations");

            migrationBuilder.DropIndex(name: "IX_MatchInvitations_SenderUserId_CreatedUtc", table: "MatchInvitations");
            migrationBuilder.DropColumn(name: "SenderUserId", table: "MatchInvitations");

            migrationBuilder.DropIndex(name: "IX_Matches_InitiatorUserId_CreatedUtc", table: "Matches");
            migrationBuilder.DropColumn(name: "InitiatorUserId", table: "Matches");
        }
    }
}
