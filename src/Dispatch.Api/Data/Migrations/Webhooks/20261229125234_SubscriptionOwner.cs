using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dispatch.Api.Data.Migrations.Webhooks
{
    /// <inheritdoc />
    public partial class SubscriptionOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                table: "WebhookSubscriptions",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookSubscriptions_OwnerId",
                table: "WebhookSubscriptions",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WebhookSubscriptions_OwnerId",
                table: "WebhookSubscriptions");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "WebhookSubscriptions");
        }
    }
}
