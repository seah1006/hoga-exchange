using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Hoga.Server;

[DbContext(typeof(MarketDb))]
[Migration("20261207000100_DemoMembers")]
internal sealed class DemoMembers : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.Sql("ALTER TABLE AspNetUsers ADD COLUMN IsDemo INTEGER NOT NULL DEFAULT 0;");
    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("ALTER TABLE AspNetUsers DROP COLUMN IsDemo;");
}
