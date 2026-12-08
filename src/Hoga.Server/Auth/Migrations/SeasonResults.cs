using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Hoga.Server;

[DbContext(typeof(MarketDb))]
[Migration("20261209000100_SeasonResults")]
internal sealed class SeasonResults : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        CREATE TABLE SeasonResults (
            Season TEXT NOT NULL,
            MemberId TEXT NOT NULL,
            Nickname TEXT NOT NULL,
            Points INTEGER NOT NULL,
            Rounds INTEGER NOT NULL,
            BestRound INTEGER NOT NULL,
            Rank INTEGER NOT NULL,
            Tier TEXT NOT NULL,
            EndedAtUtc TEXT NOT NULL,
            PRIMARY KEY (Season, MemberId)
        );
        CREATE INDEX IX_SeasonResults_Season_Rank ON SeasonResults (Season, Rank);
        """);

    protected override void Down(MigrationBuilder migration) => migration.Sql("DROP TABLE SeasonResults;");
}
