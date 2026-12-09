using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniHop.Migrations
{
    /// <inheritdoc />
    public partial class AddLostFoundClaimProofImage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProofImageKey",
                table: "LostFoundClaims",
                type: "TEXT",
                maxLength: 42,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProofImageKey",
                table: "LostFoundClaims");
        }
    }
}
