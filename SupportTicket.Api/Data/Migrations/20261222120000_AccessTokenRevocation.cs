using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SupportTicket.Api.Data;

#nullable disable

namespace SupportTicket.Api.Migrations;

[Migration("20261222120000_AccessTokenRevocation")]
public partial class AccessTokenRevocation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.CreateTable(
        name: "RevokedAccessTokens",
        columns: table => new { Id = table.Column<int>(nullable: false).Annotation("Sqlite:Autoincrement", true).Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn), Jti = table.Column<string>(nullable: false), ExpiresAt = table.Column<DateTime>(nullable: false) },
        constraints: table => table.PrimaryKey("PK_RevokedAccessTokens", x => x.Id));
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "RevokedAccessTokens");
}
