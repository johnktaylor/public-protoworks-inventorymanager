using System;
using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InventoryManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppUsers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    PasswordHash = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUsers", x => x.Id);
                    table.CheckConstraint("CK_AppUsers_PasswordHashLength", "length(\"PasswordHash\") > 0");
                    table.CheckConstraint("CK_AppUsers_UserNameLength", "length(trim(\"UserName\")) BETWEEN 1 AND 100");
                });

            migrationBuilder.CreateTable(
                name: "ConsumptionLogEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    TypeName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ContainerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ContainerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Quantity = table.Column<double>(type: "REAL", nullable: false),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsumptionLogEntries", x => x.Id);
                    table.CheckConstraint("CK_ConsumptionLogEntries_Quantity", "typeof(\"Quantity\") IN ('integer', 'real') AND \"Quantity\" > 0 AND \"Quantity\" <= 1000000000000");
                });

            migrationBuilder.CreateTable(
                name: "ContainerTypes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    IconKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    IsBuiltIn = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsSystem = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContainerTypes", x => x.Id);
                    table.CheckConstraint("CK_ContainerTypes_SystemFlagReserved", "(\"IsSystem\" = 0 AND lower(\"Id\") NOT IN ('5d0b1a8e-0f6a-4f1e-9c3b-000000000011', '5d0b1a8e-0f6a-4f1e-9c3b-000000000012')) OR (\"IsSystem\" = 1 AND lower(\"Id\") IN ('5d0b1a8e-0f6a-4f1e-9c3b-000000000011', '5d0b1a8e-0f6a-4f1e-9c3b-000000000012'))");
                });

            migrationBuilder.CreateTable(
                name: "DatabaseSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    DefaultProfileKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DatabaseSettings", x => x.Id);
                    table.CheckConstraint("CK_DatabaseSettings_DefaultProfileKey", "length(\"DefaultProfileKey\") BETWEEN 1 AND 64 AND \"DefaultProfileKey\" NOT GLOB '*[^a-z0-9-]*' AND substr(\"DefaultProfileKey\", 1, 1) <> '-' AND substr(\"DefaultProfileKey\", length(\"DefaultProfileKey\"), 1) <> '-'");
                    table.CheckConstraint("CK_DatabaseSettings_SingleRow", "\"Id\" = 1");
                });

            migrationBuilder.CreateTable(
                name: "ItemTypes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    IconKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    IsBuiltIn = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemTypes", x => x.Id);
                    table.CheckConstraint("CK_ItemTypes_Kind", "Kind IN ('Food', 'Equipment', 'Note', 'List', 'Attachment')");
                });

            migrationBuilder.CreateTable(
                name: "MovementLogEntries",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "INTEGER", nullable: false),
                    NodeId = table.Column<Guid>(type: "TEXT", nullable: false),
                    NodeKind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    NodeName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    FromContainerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FromContainerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ToContainerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ToContainerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    MovedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    PreviousHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovementLogEntries", x => x.Sequence);
                    table.CheckConstraint("CK_MovementLogEntries_HashLength", "length(\"Hash\") = 64");
                    table.CheckConstraint("CK_MovementLogEntries_HashShape", "\"Hash\" NOT GLOB '*[^0-9a-f]*'");
                    table.CheckConstraint("CK_MovementLogEntries_NodeKind", "\"NodeKind\" IN ('Container', 'Item')");
                    table.CheckConstraint("CK_MovementLogEntries_PreviousHashLength", "length(\"PreviousHash\") = 64");
                    table.CheckConstraint("CK_MovementLogEntries_PreviousHashShape", "\"PreviousHash\" NOT GLOB '*[^0-9a-f]*'");
                    table.CheckConstraint("CK_MovementLogEntries_Sequence", "\"Sequence\" > 0");
                });

            migrationBuilder.CreateTable(
                name: "ContainerFieldDefinitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ContainerTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    FieldType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    IsRequired = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    HelpText = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContainerFieldDefinitions", x => x.Id);
                    table.CheckConstraint("CK_ContainerFieldDefinitions_FieldType", "FieldType IN ('Number', 'String', 'Text')");
                    table.CheckConstraint("CK_ContainerFieldDefinitions_NotSystemType", "lower(\"ContainerTypeId\") NOT IN ('5d0b1a8e-0f6a-4f1e-9c3b-000000000011', '5d0b1a8e-0f6a-4f1e-9c3b-000000000012')");
                    table.ForeignKey(
                        name: "FK_ContainerFieldDefinitions_ContainerTypes_ContainerTypeId",
                        column: x => x.ContainerTypeId,
                        principalTable: "ContainerTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Containers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ContainerTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParentContainerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Containers", x => x.Id);
                    table.CheckConstraint("CK_Containers_NotSelfParented", "\"ParentContainerId\" IS NULL OR \"ParentContainerId\" <> \"Id\"");
                    table.CheckConstraint("CK_Containers_OnlyRootParentless", "(\"ParentContainerId\" IS NULL) = (lower(\"Id\") = '5d0b1a8e-0f6a-4f1e-9c3b-000000000001')");
                    table.CheckConstraint("CK_Containers_ReservedPositions", "((lower(\"Id\") <> '5d0b1a8e-0f6a-4f1e-9c3b-000000000002') OR lower(\"ParentContainerId\") = '5d0b1a8e-0f6a-4f1e-9c3b-000000000001') AND ((lower(\"Id\") <> '5d0b1a8e-0f6a-4f1e-9c3b-000000000003') OR lower(\"ParentContainerId\") = '5d0b1a8e-0f6a-4f1e-9c3b-000000000001')");
                    table.CheckConstraint("CK_Containers_ReservedTypes", "((lower(\"Id\") <> '5d0b1a8e-0f6a-4f1e-9c3b-000000000001') OR lower(\"ContainerTypeId\") = '5d0b1a8e-0f6a-4f1e-9c3b-000000000011') AND ((lower(\"Id\") <> '5d0b1a8e-0f6a-4f1e-9c3b-000000000003') OR lower(\"ContainerTypeId\") = '5d0b1a8e-0f6a-4f1e-9c3b-000000000012') AND (lower(\"Id\") IN ('5d0b1a8e-0f6a-4f1e-9c3b-000000000001', '5d0b1a8e-0f6a-4f1e-9c3b-000000000003') OR lower(\"ContainerTypeId\") NOT IN ('5d0b1a8e-0f6a-4f1e-9c3b-000000000011', '5d0b1a8e-0f6a-4f1e-9c3b-000000000012'))");
                    table.CheckConstraint("CK_Containers_RootHasNoParent", "NOT (lower(\"Id\") = '5d0b1a8e-0f6a-4f1e-9c3b-000000000001' AND \"ParentContainerId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Containers_ContainerTypes_ContainerTypeId",
                        column: x => x.ContainerTypeId,
                        principalTable: "ContainerTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Containers_Containers_ParentContainerId",
                        column: x => x.ParentContainerId,
                        principalTable: "Containers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ItemFieldDefinitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    FieldType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    IsRequired = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    HelpText = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemFieldDefinitions", x => x.Id);
                    table.CheckConstraint("CK_ItemFieldDefinitions_FieldType", "FieldType IN ('Number', 'String', 'Text')");
                    table.ForeignKey(
                        name: "FK_ItemFieldDefinitions_ItemTypes_ItemTypeId",
                        column: x => x.ItemTypeId,
                        principalTable: "ItemTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContainerFieldValues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ContainerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FieldDefinitionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    NumberValue = table.Column<double>(type: "REAL", nullable: true),
                    TextValue = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContainerFieldValues", x => x.Id);
                    table.CheckConstraint("CK_ContainerFieldValues_NotSystemOwner", "lower(\"ContainerId\") NOT IN ('5d0b1a8e-0f6a-4f1e-9c3b-000000000001', '5d0b1a8e-0f6a-4f1e-9c3b-000000000003')");
                    table.CheckConstraint("CK_ContainerFieldValues_OneValue", "(\"NumberValue\" IS NULL) <> (\"TextValue\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_ContainerFieldValues_ContainerFieldDefinitions_FieldDefinitionId",
                        column: x => x.FieldDefinitionId,
                        principalTable: "ContainerFieldDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContainerFieldValues_Containers_ContainerId",
                        column: x => x.ContainerId,
                        principalTable: "Containers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ItemTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ContainerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Quantity = table.Column<double>(type: "REAL", nullable: false),
                    MinimumQuantity = table.Column<double>(type: "REAL", nullable: false, defaultValue: 0.0),
                    ExpiryDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    MaintenanceDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Items", x => x.Id);
                    table.CheckConstraint("CK_Items_MinimumQuantity", "typeof(MinimumQuantity) IN ('integer', 'real') AND MinimumQuantity >= 0 AND MinimumQuantity <= 1000000000000");
                    table.CheckConstraint("CK_Items_NotInRoot", "lower(\"ContainerId\") <> '5d0b1a8e-0f6a-4f1e-9c3b-000000000001'");
                    table.ForeignKey(
                        name: "FK_Items_Containers_ContainerId",
                        column: x => x.ContainerId,
                        principalTable: "Containers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Items_ItemTypes_ItemTypeId",
                        column: x => x.ItemTypeId,
                        principalTable: "ItemTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ItemAttachments",
                columns: table => new
                {
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FileName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Length = table.Column<long>(type: "INTEGER", nullable: false),
                    Sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Content = table.Column<byte[]>(type: "BLOB", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemAttachments", x => x.ItemId);
                    table.CheckConstraint("CK_ItemAttachments_Length", "\"Length\" > 0 AND \"Length\" <= 10485760");
                    table.CheckConstraint("CK_ItemAttachments_Sha256Length", "length(\"Sha256\") = 64");
                    table.ForeignKey(
                        name: "FK_ItemAttachments_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ItemFieldValues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FieldDefinitionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    NumberValue = table.Column<double>(type: "REAL", nullable: true),
                    TextValue = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemFieldValues", x => x.Id);
                    table.CheckConstraint("CK_ItemFieldValues_OneValue", "(\"NumberValue\" IS NULL) <> (\"TextValue\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_ItemFieldValues_ItemFieldDefinitions_FieldDefinitionId",
                        column: x => x.FieldDefinitionId,
                        principalTable: "ItemFieldDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ItemFieldValues_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ItemListEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Text = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    IsChecked = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemListEntries", x => x.Id);
                    table.CheckConstraint("CK_ItemListEntries_DisplayOrder", "\"DisplayOrder\" >= 0");
                    table.CheckConstraint("CK_ItemListEntries_IsChecked", "\"IsChecked\" IN (0, 1)");
                    table.ForeignKey(
                        name: "FK_ItemListEntries_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ItemNotes",
                columns: table => new
                {
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemNotes", x => x.ItemId);
                    table.CheckConstraint("CK_ItemNotes_TextLength", "\"Text\" IS NULL OR length(\"Text\") <= 32768");
                    table.ForeignKey(
                        name: "FK_ItemNotes_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_UserName",
                table: "AppUsers",
                column: "UserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionLogEntries_ConsumedAt",
                table: "ConsumptionLogEntries",
                column: "ConsumedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionLogEntries_ItemId",
                table: "ConsumptionLogEntries",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ContainerFieldDefinitions_ContainerTypeId_Name",
                table: "ContainerFieldDefinitions",
                columns: new[] { "ContainerTypeId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContainerFieldValues_ContainerId_FieldDefinitionId",
                table: "ContainerFieldValues",
                columns: new[] { "ContainerId", "FieldDefinitionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContainerFieldValues_FieldDefinitionId",
                table: "ContainerFieldValues",
                column: "FieldDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_Containers_ContainerTypeId",
                table: "Containers",
                column: "ContainerTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Containers_ParentContainerId",
                table: "Containers",
                column: "ParentContainerId");

            migrationBuilder.CreateIndex(
                name: "IX_ContainerTypes_Name",
                table: "ContainerTypes",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemFieldDefinitions_ItemTypeId_Name",
                table: "ItemFieldDefinitions",
                columns: new[] { "ItemTypeId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemFieldValues_FieldDefinitionId",
                table: "ItemFieldValues",
                column: "FieldDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemFieldValues_ItemId_FieldDefinitionId",
                table: "ItemFieldValues",
                columns: new[] { "ItemId", "FieldDefinitionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemListEntries_ItemId",
                table: "ItemListEntries",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemListEntries_ItemId_DisplayOrder",
                table: "ItemListEntries",
                columns: new[] { "ItemId", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Items_ContainerId",
                table: "Items",
                column: "ContainerId");

            migrationBuilder.CreateIndex(
                name: "IX_Items_ItemTypeId",
                table: "Items",
                column: "ItemTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemTypes_Name",
                table: "ItemTypes",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovementLogEntries_NodeId",
                table: "MovementLogEntries",
                column: "NodeId");

            string rootId = ReservedContainers.RootId.ToString("D");

            // Payload rows cannot belong to an item stored in Root. Compare
            // lower(...) because EF Core stores GUIDs uppercase while RootId
            // is formatted lowercase.
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_ItemAttachments_NotInRoot\" " +
                "BEFORE INSERT ON \"ItemAttachments\" " +
                $"WHEN lower((SELECT \"ContainerId\" FROM \"Items\" WHERE lower(\"Id\") = lower(NEW.\"ItemId\"))) = lower('{rootId}') " +
                "BEGIN SELECT RAISE(ABORT, 'An attachment cannot be stored in the Root container.'); END;");

            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_ItemAttachments_MoveNotInRoot\" " +
                "BEFORE UPDATE OF \"ItemId\" ON \"ItemAttachments\" " +
                $"WHEN lower((SELECT \"ContainerId\" FROM \"Items\" WHERE lower(\"Id\") = lower(NEW.\"ItemId\"))) = lower('{rootId}') " +
                "BEGIN SELECT RAISE(ABORT, 'An attachment cannot be moved into the Root container.'); END;");

            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_ItemListEntries_NotInRoot\" " +
                "BEFORE INSERT ON \"ItemListEntries\" " +
                $"WHEN lower((SELECT \"ContainerId\" FROM \"Items\" WHERE lower(\"Id\") = lower(NEW.\"ItemId\"))) = lower('{rootId}') " +
                "BEGIN SELECT RAISE(ABORT, 'A list entry cannot be stored in the Root container.'); END;");

            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_ItemListEntries_MoveNotInRoot\" " +
                "BEFORE UPDATE OF \"ItemId\" ON \"ItemListEntries\" " +
                $"WHEN lower((SELECT \"ContainerId\" FROM \"Items\" WHERE lower(\"Id\") = lower(NEW.\"ItemId\"))) = lower('{rootId}') " +
                "BEGIN SELECT RAISE(ABORT, 'A list entry cannot be moved into the Root container.'); END;");

            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_ItemNotes_NotInRoot\" " +
                "BEFORE INSERT ON \"ItemNotes\" " +
                $"WHEN lower((SELECT \"ContainerId\" FROM \"Items\" WHERE lower(\"Id\") = lower(NEW.\"ItemId\"))) = lower('{rootId}') " +
                "BEGIN SELECT RAISE(ABORT, 'A note cannot be stored in the Root container.'); END;");

            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_ItemNotes_MoveNotInRoot\" " +
                "BEFORE UPDATE OF \"ItemId\" ON \"ItemNotes\" " +
                $"WHEN lower((SELECT \"ContainerId\" FROM \"Items\" WHERE lower(\"Id\") = lower(NEW.\"ItemId\"))) = lower('{rootId}') " +
                "BEGIN SELECT RAISE(ABORT, 'A note cannot be moved into the Root container.'); END;");

            // The movement log is an audit trail, so the database itself refuses
            // to edit, remove, or overwrite a row (including INSERT OR REPLACE,
            // which would otherwise bypass BEFORE DELETE when recursive_triggers
            // is off).
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_MovementLogEntries_NoUpdate\" " +
                "BEFORE UPDATE ON \"MovementLogEntries\" " +
                "BEGIN SELECT RAISE(ABORT, 'The movement log is append-only: entries cannot be updated.'); END;");

            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_MovementLogEntries_NoDelete\" " +
                "BEFORE DELETE ON \"MovementLogEntries\" " +
                "BEGIN SELECT RAISE(ABORT, 'The movement log is append-only: entries cannot be deleted.'); END;");

            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_MovementLogEntries_NoReplace\" " +
                "BEFORE INSERT ON \"MovementLogEntries\" " +
                "WHEN EXISTS (SELECT 1 FROM \"MovementLogEntries\" WHERE \"Sequence\" = NEW.\"Sequence\") " +
                "BEGIN SELECT RAISE(ABORT, 'The movement log is append-only: entries cannot be replaced.'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppUsers");

            migrationBuilder.DropTable(
                name: "ConsumptionLogEntries");

            migrationBuilder.DropTable(
                name: "ContainerFieldValues");

            migrationBuilder.DropTable(
                name: "DatabaseSettings");

            migrationBuilder.DropTable(
                name: "ItemAttachments");

            migrationBuilder.DropTable(
                name: "ItemFieldValues");

            migrationBuilder.DropTable(
                name: "ItemListEntries");

            migrationBuilder.DropTable(
                name: "ItemNotes");

            migrationBuilder.DropTable(
                name: "MovementLogEntries");

            migrationBuilder.DropTable(
                name: "ContainerFieldDefinitions");

            migrationBuilder.DropTable(
                name: "ItemFieldDefinitions");

            migrationBuilder.DropTable(
                name: "Items");

            migrationBuilder.DropTable(
                name: "Containers");

            migrationBuilder.DropTable(
                name: "ItemTypes");

            migrationBuilder.DropTable(
                name: "ContainerTypes");
        }
    }
}
