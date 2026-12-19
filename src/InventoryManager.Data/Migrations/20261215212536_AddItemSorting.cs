using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InventoryManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddItemSorting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ItemSortDirection",
                table: "DatabaseSettings",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Ascending");

            migrationBuilder.AddColumn<string>(
                name: "ItemSortField",
                table: "DatabaseSettings",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "Name");

            migrationBuilder.AddColumn<string>(
                name: "ItemSortDirection",
                table: "Containers",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Inherit");

            migrationBuilder.AddColumn<string>(
                name: "ItemSortField",
                table: "Containers",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "Inherit");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DatabaseSettings_ItemSortDirection",
                table: "DatabaseSettings",
                sql: "\"ItemSortDirection\" IN ('Ascending', 'Descending')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DatabaseSettings_ItemSortField",
                table: "DatabaseSettings",
                sql: "\"ItemSortField\" IN ('Name', 'ExpiryDate', 'MaintenanceDate')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Containers_ItemSortDirection",
                table: "Containers",
                sql: "\"ItemSortDirection\" IN ('Inherit', 'Ascending', 'Descending')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Containers_ItemSortField",
                table: "Containers",
                sql: "\"ItemSortField\" IN ('Inherit', 'Name', 'ExpiryDate', 'MaintenanceDate')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DatabaseSettings_ItemSortDirection",
                table: "DatabaseSettings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DatabaseSettings_ItemSortField",
                table: "DatabaseSettings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Containers_ItemSortDirection",
                table: "Containers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Containers_ItemSortField",
                table: "Containers");

            migrationBuilder.DropColumn(
                name: "ItemSortDirection",
                table: "DatabaseSettings");

            migrationBuilder.DropColumn(
                name: "ItemSortField",
                table: "DatabaseSettings");

            migrationBuilder.DropColumn(
                name: "ItemSortDirection",
                table: "Containers");

            migrationBuilder.DropColumn(
                name: "ItemSortField",
                table: "Containers");
        }
    }
}
