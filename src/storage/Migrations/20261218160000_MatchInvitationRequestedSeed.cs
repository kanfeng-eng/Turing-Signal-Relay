using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evaluation.Migrations;

public partial class MatchInvitationRequestedSeed : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "RequestedSeed",
            table: "MatchInvitations",
            type: "INTEGER",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RequestedSeed",
            table: "MatchInvitations");
    }
}
