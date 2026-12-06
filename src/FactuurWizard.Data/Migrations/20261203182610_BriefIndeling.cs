using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactuurWizard.Data.Migrations
{
    /// <inheritdoc />
    public partial class BriefIndeling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Indeling",
                table: "Briefpapier",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Indeling",
                table: "Briefpapier");
        }
    }
}
