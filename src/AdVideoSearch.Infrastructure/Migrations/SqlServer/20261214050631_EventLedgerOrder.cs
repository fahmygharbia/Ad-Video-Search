using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdVideoSearch.Infrastructure.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class EventLedgerOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "Seq",
                table: "subscription_events",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("SqlServer:Identity", "1, 1");

            migrationBuilder.AddColumn<long>(
                name: "Seq",
                table: "plan_events",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("SqlServer:Identity", "1, 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Seq",
                table: "subscription_events");

            migrationBuilder.DropColumn(
                name: "Seq",
                table: "plan_events");
        }
    }
}
