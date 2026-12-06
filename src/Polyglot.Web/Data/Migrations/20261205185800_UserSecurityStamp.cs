using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kododo.Polyglot.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class UserSecurityStamp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing users get an empty stamp, which their current sign-in cookies (without the claim) match.
            migrationBuilder.AddColumn<string>(
                name: "SecurityStamp",
                schema: "app",
                table: "users",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SecurityStamp",
                schema: "app",
                table: "users");
        }
    }
}
