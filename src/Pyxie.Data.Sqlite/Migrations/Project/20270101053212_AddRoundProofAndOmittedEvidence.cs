using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pyxie.Data.Sqlite.Migrations.Project
{
    /// <inheritdoc />
    public partial class AddRoundProofAndOmittedEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "OmittedEvidenceBytes",
                table: "Rounds",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "OmittedEvidenceFiles",
                table: "Rounds",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Proof",
                table: "Rounds",
                type: "TEXT",
                maxLength: 100000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsUnavailable",
                table: "RoundMediaInputs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OmittedEvidenceBytes",
                table: "Rounds");

            migrationBuilder.DropColumn(
                name: "OmittedEvidenceFiles",
                table: "Rounds");

            migrationBuilder.DropColumn(
                name: "Proof",
                table: "Rounds");

            migrationBuilder.DropColumn(
                name: "IsUnavailable",
                table: "RoundMediaInputs");
        }
    }
}
