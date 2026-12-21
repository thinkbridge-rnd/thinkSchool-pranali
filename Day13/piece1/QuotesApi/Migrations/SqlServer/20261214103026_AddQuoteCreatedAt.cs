using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotesApi.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class AddQuoteCreatedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "Quotes",
                type: "datetimeoffset",
                nullable: false,
                // Quotes that existed before this migration have no known creation time,
                // so they all get this fixed UTC value instead of 0001-01-01.
                defaultValue: new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Quotes");
        }
    }
}
