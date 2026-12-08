using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Hoga.Server;

[DbContext(typeof(MarketDb))]
[Migration("20261209000200_Achievements")]
internal sealed class Achievements : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        CREATE TABLE Achievements (
            MemberId TEXT NOT NULL,
            Code TEXT NOT NULL,
            Round TEXT NOT NULL,
            AchievedAtUtc TEXT NOT NULL,
            PRIMARY KEY (MemberId, Code)
        );
        """);

    protected override void Down(MigrationBuilder migration) => migration.Sql("DROP TABLE Achievements;");
}
