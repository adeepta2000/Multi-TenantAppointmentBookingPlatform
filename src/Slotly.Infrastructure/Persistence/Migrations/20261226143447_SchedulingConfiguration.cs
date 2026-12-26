using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Slotly.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SchedulingConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TenantUsers_TenantId_StaffMemberId",
                table: "TenantUsers");

            migrationBuilder.AddColumn<string>(
                name: "Bio",
                table: "StaffMembers",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotoPath",
                table: "StaffMembers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublicId",
                table: "ServiceCategories",
                type: "char(26)",
                unicode: false,
                fixedLength: true,
                maxLength: 26,
                nullable: false,
                defaultValue: "");

            // Categories created before this migration need a public id before the unique index below. Hex
            // digits are valid ULID characters, so 0 + 25 of a GUID's is a well-formed id. EXEC, because the
            // column does not exist yet when an idempotent script's batch is compiled.
            migrationBuilder.Sql(
                "EXEC(N'UPDATE [ServiceCategories] SET [PublicId] = ''0'' + LEFT(REPLACE(CONVERT(char(36), NEWID()), ''-'', ''''), 25)')");

            migrationBuilder.AddColumn<decimal>(
                name: "Latitude",
                table: "Locations",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Longitude",
                table: "Locations",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_StaffServices_TenantId_Id",
                table: "StaffServices",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.CreateTable(
                name: "CustomFields",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    PublicId = table.Column<string>(type: "char(26)", unicode: false, fixedLength: true, maxLength: 26, nullable: false),
                    ServiceId = table.Column<long>(type: "bigint", nullable: true),
                    Label = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    FieldType = table.Column<byte>(type: "tinyint", nullable: false),
                    OptionsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsRequired = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomFields", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomFields_Services_TenantId_ServiceId",
                        columns: x => new { x.TenantId, x.ServiceId },
                        principalTable: "Services",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomFields_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LocationHolidays",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    PublicId = table.Column<string>(type: "char(26)", unicode: false, fixedLength: true, maxLength: 26, nullable: false),
                    LocationId = table.Column<long>(type: "bigint", nullable: false),
                    HolidayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    IsFullDay = table.Column<bool>(type: "bit", nullable: false),
                    StartTime = table.Column<TimeOnly>(type: "time(0)", nullable: true),
                    EndTime = table.Column<TimeOnly>(type: "time(0)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocationHolidays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocationHolidays_Locations_TenantId_LocationId",
                        columns: x => new { x.TenantId, x.LocationId },
                        principalTable: "Locations",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LocationHolidays_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ResourceTypes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    PublicId = table.Column<string>(type: "char(26)", unicode: false, fixedLength: true, maxLength: 26, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResourceTypes", x => x.Id);
                    table.UniqueConstraint("AK_ResourceTypes_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_ResourceTypes_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ServiceVariants",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    PublicId = table.Column<string>(type: "char(26)", unicode: false, fixedLength: true, maxLength: 26, nullable: false),
                    ServiceId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceVariants", x => x.Id);
                    table.UniqueConstraint("AK_ServiceVariants_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_ServiceVariants_Services_TenantId_ServiceId",
                        columns: x => new { x.TenantId, x.ServiceId },
                        principalTable: "Services",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ServiceVariants_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StaffBreaks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    PublicId = table.Column<string>(type: "char(26)", unicode: false, fixedLength: true, maxLength: 26, nullable: false),
                    StaffMemberId = table.Column<long>(type: "bigint", nullable: false),
                    DayOfWeek = table.Column<byte>(type: "tinyint", nullable: true),
                    SpecificDate = table.Column<DateOnly>(type: "date", nullable: true),
                    StartTime = table.Column<TimeOnly>(type: "time(0)", nullable: false),
                    EndTime = table.Column<TimeOnly>(type: "time(0)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsRecurring = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffBreaks", x => x.Id);
                    table.CheckConstraint("CK_StaffBreaks_RecurringOrOneOff", "([IsRecurring] = 1 AND [DayOfWeek] IS NOT NULL AND [SpecificDate] IS NULL) OR ([IsRecurring] = 0 AND [DayOfWeek] IS NULL AND [SpecificDate] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_StaffBreaks_StaffMembers_TenantId_StaffMemberId",
                        columns: x => new { x.TenantId, x.StaffMemberId },
                        principalTable: "StaffMembers",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StaffBreaks_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StaffTimeOff",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    PublicId = table.Column<string>(type: "char(26)", unicode: false, fixedLength: true, maxLength: 26, nullable: false),
                    StaffMemberId = table.Column<long>(type: "bigint", nullable: false),
                    StartDateTimeLocal = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    EndDateTimeLocal = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    IsAllDay = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ApprovedById = table.Column<long>(type: "bigint", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffTimeOff", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StaffTimeOff_StaffMembers_TenantId_StaffMemberId",
                        columns: x => new { x.TenantId, x.StaffMemberId },
                        principalTable: "StaffMembers",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StaffTimeOff_TenantUsers_TenantId_ApprovedById",
                        columns: x => new { x.TenantId, x.ApprovedById },
                        principalTable: "TenantUsers",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StaffTimeOff_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Resources",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    PublicId = table.Column<string>(type: "char(26)", unicode: false, fixedLength: true, maxLength: 26, nullable: false),
                    ResourceTypeId = table.Column<long>(type: "bigint", nullable: false),
                    LocationId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Resources", x => x.Id);
                    table.UniqueConstraint("AK_Resources_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_Resources_Locations_TenantId_LocationId",
                        columns: x => new { x.TenantId, x.LocationId },
                        principalTable: "Locations",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Resources_ResourceTypes_TenantId_ResourceTypeId",
                        columns: x => new { x.TenantId, x.ResourceTypeId },
                        principalTable: "ResourceTypes",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Resources_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ServiceResourceTypes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    ServiceId = table.Column<long>(type: "bigint", nullable: false),
                    ResourceTypeId = table.Column<long>(type: "bigint", nullable: false),
                    QuantityRequired = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceResourceTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceResourceTypes_ResourceTypes_TenantId_ResourceTypeId",
                        columns: x => new { x.TenantId, x.ResourceTypeId },
                        principalTable: "ResourceTypes",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiceResourceTypes_Services_TenantId_ServiceId",
                        columns: x => new { x.TenantId, x.ServiceId },
                        principalTable: "Services",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ServiceResourceTypes_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StaffServiceVariants",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    StaffServiceId = table.Column<long>(type: "bigint", nullable: false),
                    ServiceVariantId = table.Column<long>(type: "bigint", nullable: false),
                    DurationOverrideMinutes = table.Column<int>(type: "int", nullable: true),
                    PriceOverride = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffServiceVariants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StaffServiceVariants_ServiceVariants_TenantId_ServiceVariantId",
                        columns: x => new { x.TenantId, x.ServiceVariantId },
                        principalTable: "ServiceVariants",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StaffServiceVariants_StaffServices_TenantId_StaffServiceId",
                        columns: x => new { x.TenantId, x.StaffServiceId },
                        principalTable: "StaffServices",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StaffServiceVariants_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TenantUsers_TenantId_StaffMemberId",
                table: "TenantUsers",
                columns: new[] { "TenantId", "StaffMemberId" },
                unique: true,
                filter: "[StaffMemberId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceCategories_PublicId",
                table: "ServiceCategories",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_PublicId",
                table: "CustomFields",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_TenantId_ServiceId_DisplayOrder",
                table: "CustomFields",
                columns: new[] { "TenantId", "ServiceId", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_LocationHolidays_PublicId",
                table: "LocationHolidays",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LocationHolidays_TenantId_LocationId_HolidayDate",
                table: "LocationHolidays",
                columns: new[] { "TenantId", "LocationId", "HolidayDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Resources_PublicId",
                table: "Resources",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Resources_TenantId_LocationId_Name",
                table: "Resources",
                columns: new[] { "TenantId", "LocationId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Resources_TenantId_ResourceTypeId_LocationId",
                table: "Resources",
                columns: new[] { "TenantId", "ResourceTypeId", "LocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ResourceTypes_PublicId",
                table: "ResourceTypes",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ResourceTypes_TenantId_Name",
                table: "ResourceTypes",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServiceResourceTypes_TenantId_ResourceTypeId",
                table: "ServiceResourceTypes",
                columns: new[] { "TenantId", "ResourceTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceResourceTypes_TenantId_ServiceId_ResourceTypeId",
                table: "ServiceResourceTypes",
                columns: new[] { "TenantId", "ServiceId", "ResourceTypeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServiceVariants_PublicId",
                table: "ServiceVariants",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServiceVariants_TenantId_ServiceId_Name",
                table: "ServiceVariants",
                columns: new[] { "TenantId", "ServiceId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffBreaks_PublicId",
                table: "StaffBreaks",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffBreaks_TenantId_StaffMemberId_DayOfWeek",
                table: "StaffBreaks",
                columns: new[] { "TenantId", "StaffMemberId", "DayOfWeek" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffBreaks_TenantId_StaffMemberId_SpecificDate",
                table: "StaffBreaks",
                columns: new[] { "TenantId", "StaffMemberId", "SpecificDate" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffServiceVariants_TenantId_ServiceVariantId",
                table: "StaffServiceVariants",
                columns: new[] { "TenantId", "ServiceVariantId" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffServiceVariants_TenantId_StaffServiceId_ServiceVariantId",
                table: "StaffServiceVariants",
                columns: new[] { "TenantId", "StaffServiceId", "ServiceVariantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffTimeOff_PublicId",
                table: "StaffTimeOff",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffTimeOff_TenantId_ApprovedById",
                table: "StaffTimeOff",
                columns: new[] { "TenantId", "ApprovedById" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffTimeOff_TenantId_StaffMemberId_StartDateTimeLocal_EndDateTimeLocal",
                table: "StaffTimeOff",
                columns: new[] { "TenantId", "StaffMemberId", "StartDateTimeLocal", "EndDateTimeLocal" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffTimeOff_TenantId_Status_StartDateTimeLocal",
                table: "StaffTimeOff",
                columns: new[] { "TenantId", "Status", "StartDateTimeLocal" });

            migrationBuilder.AddForeignKey(
                name: "FK_TenantUsers_StaffMembers_TenantId_StaffMemberId",
                table: "TenantUsers",
                columns: new[] { "TenantId", "StaffMemberId" },
                principalTable: "StaffMembers",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TenantUsers_StaffMembers_TenantId_StaffMemberId",
                table: "TenantUsers");

            migrationBuilder.DropTable(
                name: "CustomFields");

            migrationBuilder.DropTable(
                name: "LocationHolidays");

            migrationBuilder.DropTable(
                name: "Resources");

            migrationBuilder.DropTable(
                name: "ServiceResourceTypes");

            migrationBuilder.DropTable(
                name: "StaffBreaks");

            migrationBuilder.DropTable(
                name: "StaffServiceVariants");

            migrationBuilder.DropTable(
                name: "StaffTimeOff");

            migrationBuilder.DropTable(
                name: "ResourceTypes");

            migrationBuilder.DropTable(
                name: "ServiceVariants");

            migrationBuilder.DropIndex(
                name: "IX_TenantUsers_TenantId_StaffMemberId",
                table: "TenantUsers");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_StaffServices_TenantId_Id",
                table: "StaffServices");

            migrationBuilder.DropIndex(
                name: "IX_ServiceCategories_PublicId",
                table: "ServiceCategories");

            migrationBuilder.DropColumn(
                name: "Bio",
                table: "StaffMembers");

            migrationBuilder.DropColumn(
                name: "PhotoPath",
                table: "StaffMembers");

            migrationBuilder.DropColumn(
                name: "PublicId",
                table: "ServiceCategories");

            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "Locations");

            migrationBuilder.CreateIndex(
                name: "IX_TenantUsers_TenantId_StaffMemberId",
                table: "TenantUsers",
                columns: new[] { "TenantId", "StaffMemberId" },
                filter: "[StaffMemberId] IS NOT NULL");
        }
    }
}
