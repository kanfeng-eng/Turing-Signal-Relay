using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evaluation.Migrations
{
    /// <inheritdoc />
    public partial class CompetitionWorkspace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CaptainUserId",
                table: "Teams",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "Submissions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Version",
                table: "Submissions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EventName",
                table: "Matches",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Matches",
                type: "TEXT",
                nullable: false,
                defaultValue: "official");

            migrationBuilder.AddColumn<string>(
                name: "RoundName",
                table: "Matches",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "ScheduledUtc",
                table: "Matches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MatchInvitations",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    FromTeamId = table.Column<string>(type: "TEXT", nullable: false),
                    ToTeamId = table.Column<string>(type: "TEXT", nullable: false),
                    FromSubmissionId = table.Column<string>(type: "TEXT", nullable: false),
                    ToSubmissionId = table.Column<string>(type: "TEXT", nullable: true),
                    MatchId = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchInvitations_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchInvitations_Submissions_FromSubmissionId",
                        column: x => x.FromSubmissionId,
                        principalTable: "Submissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchInvitations_Submissions_ToSubmissionId",
                        column: x => x.ToSubmissionId,
                        principalTable: "Submissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchInvitations_Teams_FromTeamId",
                        column: x => x.FromTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchInvitations_Teams_ToTeamId",
                        column: x => x.ToTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeamMemberInvitations",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    TeamId = table.Column<string>(type: "TEXT", nullable: false),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    InviterUserId = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMemberInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamMemberInvitations_AspNetUsers_InviterUserId",
                        column: x => x.InviterUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeamMemberInvitations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeamMemberInvitations_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Teams_CaptainUserId",
                table: "Teams",
                column: "CaptainUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Matches_Kind_Status_ScheduledUtc",
                table: "Matches",
                columns: new[] { "Kind", "Status", "ScheduledUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchInvitations_FromSubmissionId",
                table: "MatchInvitations",
                column: "FromSubmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchInvitations_FromTeamId_Status_ExpiresUtc",
                table: "MatchInvitations",
                columns: new[] { "FromTeamId", "Status", "ExpiresUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchInvitations_MatchId",
                table: "MatchInvitations",
                column: "MatchId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchInvitations_ToSubmissionId",
                table: "MatchInvitations",
                column: "ToSubmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchInvitations_ToTeamId_Status_ExpiresUtc",
                table: "MatchInvitations",
                columns: new[] { "ToTeamId", "Status", "ExpiresUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamMemberInvitations_InviterUserId",
                table: "TeamMemberInvitations",
                column: "InviterUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMemberInvitations_TeamId_Status_ExpiresUtc",
                table: "TeamMemberInvitations",
                columns: new[] { "TeamId", "Status", "ExpiresUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamMemberInvitations_UserId",
                table: "TeamMemberInvitations",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Teams_AspNetUsers_CaptainUserId",
                table: "Teams",
                column: "CaptainUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("UPDATE Teams SET CaptainUserId = (SELECT Id FROM AspNetUsers WHERE TeamId = Teams.Id ORDER BY rowid LIMIT 1) WHERE CaptainUserId IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Teams_AspNetUsers_CaptainUserId",
                table: "Teams");

            migrationBuilder.DropTable(
                name: "MatchInvitations");

            migrationBuilder.DropTable(
                name: "TeamMemberInvitations");

            migrationBuilder.DropIndex(
                name: "IX_Teams_CaptainUserId",
                table: "Teams");

            migrationBuilder.DropIndex(
                name: "IX_Matches_Kind_Status_ScheduledUtc",
                table: "Matches");

            migrationBuilder.DropColumn(
                name: "CaptainUserId",
                table: "Teams");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "Submissions");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Submissions");

            migrationBuilder.DropColumn(
                name: "EventName",
                table: "Matches");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Matches");

            migrationBuilder.DropColumn(
                name: "RoundName",
                table: "Matches");

            migrationBuilder.DropColumn(
                name: "ScheduledUtc",
                table: "Matches");
        }
    }
}
