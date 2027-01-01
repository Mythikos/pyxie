using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pyxie.Data.Sqlite.Migrations.Project
{
    /// <inheritdoc />
    public partial class AddChallenge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Challenger",
                table: "Instructions",
                type: "TEXT",
                maxLength: 20000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Challenge",
                table: "Cards",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CanChallenge",
                table: "Agents",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.UpdateData(
                table: "Instructions",
                keyColumn: "Id",
                keyValue: 1,
                column: "Challenger",
                value: null);

            migrationBuilder.CreateIndex(
                name: "IX_Agents_CanChallenge",
                table: "Agents",
                column: "CanChallenge",
                unique: true,
                filter: "\"CanChallenge\" = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Agents_CanChallenge",
                table: "Agents");

            migrationBuilder.DropColumn(
                name: "Challenger",
                table: "Instructions");

            migrationBuilder.DropColumn(
                name: "Challenge",
                table: "Cards");

            migrationBuilder.DropColumn(
                name: "CanChallenge",
                table: "Agents");
        }
    }
}
