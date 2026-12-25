using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FlashMemo.Migrations
{
    /// <inheritdoc />
    public partial class CascadeUserDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DeckOptions_Users_UserId",
                table: "DeckOptions");

            migrationBuilder.DropForeignKey(
                name: "FK_Decks_DeckOptions_OptionsId",
                table: "Decks");

            migrationBuilder.DropForeignKey(
                name: "FK_UserSessionCaches_Decks_UserId_LastUsedDeckId",
                table: "UserSessionCaches");

            migrationBuilder.DropIndex(
                name: "IX_Cards_NoteId",
                table: "Cards");

            migrationBuilder.CreateIndex(
                name: "IX_Cards_NoteId",
                table: "Cards",
                column: "NoteId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_DeckOptions_Users_UserId",
                table: "DeckOptions",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Decks_DeckOptions_OptionsId",
                table: "Decks",
                column: "OptionsId",
                principalTable: "DeckOptions",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_UserSessionCaches_Decks_UserId_LastUsedDeckId",
                table: "UserSessionCaches",
                columns: new[] { "UserId", "LastUsedDeckId" },
                principalTable: "Decks",
                principalColumns: new[] { "UserId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DeckOptions_Users_UserId",
                table: "DeckOptions");

            migrationBuilder.DropForeignKey(
                name: "FK_Decks_DeckOptions_OptionsId",
                table: "Decks");

            migrationBuilder.DropForeignKey(
                name: "FK_UserSessionCaches_Decks_UserId_LastUsedDeckId",
                table: "UserSessionCaches");

            migrationBuilder.DropIndex(
                name: "IX_Cards_NoteId",
                table: "Cards");

            migrationBuilder.CreateIndex(
                name: "IX_Cards_NoteId",
                table: "Cards",
                column: "NoteId");

            migrationBuilder.AddForeignKey(
                name: "FK_DeckOptions_Users_UserId",
                table: "DeckOptions",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Decks_DeckOptions_OptionsId",
                table: "Decks",
                column: "OptionsId",
                principalTable: "DeckOptions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_UserSessionCaches_Decks_UserId_LastUsedDeckId",
                table: "UserSessionCaches",
                columns: new[] { "UserId", "LastUsedDeckId" },
                principalTable: "Decks",
                principalColumns: new[] { "UserId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}