using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pyxie.Data.Sqlite.Migrations.Project
{
    /// <inheritdoc />
    public partial class AddProjectInstructions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LaunchMessage",
                table: "Rounds",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Instructions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    Worker = table.Column<string>(type: "TEXT", maxLength: 20000, nullable: true),
                    Reviewer = table.Column<string>(type: "TEXT", maxLength: 20000, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Instructions", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "Instructions",
                columns: new[] { "Id", "Reviewer", "Version", "Worker" },
                values: new object[] { 1, null, 0, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Instructions");

            migrationBuilder.DropColumn(
                name: "LaunchMessage",
                table: "Rounds");
        }
    }
}
