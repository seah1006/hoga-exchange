using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
namespace Hoga.Server;
internal sealed class Member : IdentityUser
{
    public bool IsDemo { get; set; }
    public string Nickname { get; set; } = null!;
    public string NormalizedNickname { get; set; } = null!;
}
internal sealed record LoginAudit(long Id, DateTime AtUtc, bool Succeeded, string IpPrefix, string? MemberId);
internal sealed class RoundResult
{
    public string Generation { get; set; } = null!;
    public string Round { get; set; } = null!;
    public DateTime EndedAtUtc { get; set; }
    public long ValuationPrice { get; set; }
    public List<RoundEntry> Entries { get; set; } = [];
}
internal sealed record RoundEntry(string Generation, int Rank, string MemberId, string Nickname, long ReturnBp, long Valuation,
    int TradeCount, int RoundPoints, int RankBonus);
internal sealed class MarketDb(DbContextOptions<MarketDb> options) : IdentityDbContext<Member>(options)
{
    public DbSet<LoginAudit> LoginAudits => Set<LoginAudit>();
    public DbSet<RoundResult> Rounds => Set<RoundResult>();
    public DbSet<Achievement> Achievements => Set<Achievement>();
    public DbSet<SeasonResult> SeasonResults => Set<SeasonResult>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<Member>().HasIndex(x => x.NormalizedNickname).IsUnique();
        model.Entity<LoginAudit>().HasKey(x => x.Id);
        model.Entity<LoginAudit>().HasIndex(x => x.AtUtc);
        model.Entity<LoginAudit>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<RoundResult>().HasKey(x => x.Generation);
        model.Entity<RoundResult>().HasIndex(x => x.Round);
        model.Entity<RoundResult>().HasMany(x => x.Entries).WithOne().HasForeignKey(x => x.Generation);
        model.Entity<RoundEntry>().HasKey(x => new { x.Generation, x.Rank });
        model.Entity<Achievement>().HasKey(x => new { x.MemberId, x.Code });
        model.Entity<SeasonResult>().HasKey(x => new { x.Season, x.MemberId });
        model.Entity<SeasonResult>().HasIndex(x => new { x.Season, x.Rank });
    }
}
