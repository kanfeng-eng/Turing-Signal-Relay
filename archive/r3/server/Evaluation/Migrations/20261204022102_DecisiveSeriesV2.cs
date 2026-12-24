using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evaluation.Migrations
{
    /// <inheritdoc />
    public partial class DecisiveSeriesV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DecisiveAttackerTeam",
                table: "Matches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SeriesRulesVersion",
                table: "Matches",
                type: "TEXT",
                nullable: false,
                defaultValue: "signal-relay-series-1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DecisiveAttackerTeam",
                table: "Matches");

            migrationBuilder.DropColumn(
                name: "SeriesRulesVersion",
                table: "Matches");
        }
    }
}
