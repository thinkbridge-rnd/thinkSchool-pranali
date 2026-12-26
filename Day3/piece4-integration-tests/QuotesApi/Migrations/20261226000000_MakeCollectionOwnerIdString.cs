using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotesApi.Migrations
{
    /// <inheritdoc />
    public partial class MakeCollectionOwnerIdString : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Old numbers are kept as text. They match no "{issuer}|{subject}" key, so those
            // collections stay readable but nobody can change them.
            migrationBuilder.AlterColumn<string>(
                name: "OwnerId",
                table: "Collections",
                type: "TEXT",
                maxLength: 512,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "INTEGER");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Lossy: an "{issuer}|{subject}" key cannot be turned back into a number.
            migrationBuilder.AlterColumn<int>(
                name: "OwnerId",
                table: "Collections",
                type: "INTEGER",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 512);
        }
    }
}
