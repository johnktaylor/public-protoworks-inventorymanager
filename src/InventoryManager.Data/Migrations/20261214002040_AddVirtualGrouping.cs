using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InventoryManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVirtualGrouping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "VirtualGroupingEnabled",
                table: "DatabaseSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "VirtualGroupingMode",
                table: "Containers",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Inherit");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DatabaseSettings_VirtualGroupingEnabled",
                table: "DatabaseSettings",
                sql: "\"VirtualGroupingEnabled\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Containers_VirtualGroupingMode",
                table: "Containers",
                sql: "\"VirtualGroupingMode\" IN ('Inherit', 'Enabled', 'Disabled')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DatabaseSettings_VirtualGroupingEnabled",
                table: "DatabaseSettings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Containers_VirtualGroupingMode",
                table: "Containers");

            migrationBuilder.DropColumn(
                name: "VirtualGroupingEnabled",
                table: "DatabaseSettings");

            migrationBuilder.DropColumn(
                name: "VirtualGroupingMode",
                table: "Containers");
        }
    }
}
