using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Hoga.Server;

[DbContext(typeof(MarketDb))]
[Migration("20261208000100_RoundPoints")]
internal sealed class RoundPoints : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        ALTER TABLE RoundEntry ADD COLUMN TradeCount INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE RoundEntry ADD COLUMN RoundPoints INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE RoundEntry ADD COLUMN RankBonus INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE Rounds ADD COLUMN ValuationPrice INTEGER NOT NULL DEFAULT 0;
        """);

    protected override void Down(MigrationBuilder migration) => migration.Sql("""
        ALTER TABLE RoundEntry DROP COLUMN TradeCount;
        ALTER TABLE RoundEntry DROP COLUMN RoundPoints;
        ALTER TABLE RoundEntry DROP COLUMN RankBonus;
        ALTER TABLE Rounds DROP COLUMN ValuationPrice;
        """);
}
