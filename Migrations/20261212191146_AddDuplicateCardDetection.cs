using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FlashMemo.Migrations
{
    /// <inheritdoc />
    public partial class AddDuplicateCardDetection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Options_CheckDuplicates",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "HashedContent",
                table: "Notes",
                type: "BLOB",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notes_HashedContent",
                table: "Notes",
                column: "HashedContent");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Notes_HashedContent",
                table: "Notes");

            migrationBuilder.DropColumn(
                name: "Options_CheckDuplicates",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HashedContent",
                table: "Notes");
        }
    }
}