using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hoga.Server.Operations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hoga.Server.Tests;

public sealed class OpsDashboardTests
{
    [Fact]
    public void RatesUseCounterDeltasAndElapsedSeconds()
    {
        var baseline = new OpsMetrics(10, 5, new() { ["OffTick"] = 2 }, new(new(0, 0, 0), new(0, 0, 0)), 0, 0, 0);
        var after = baseline with { Accepted = 22, Trades = 11, Rejects = new() { ["OffTick"] = 3, ["InvalidQuantity"] = 1 } };
        Assert.Equal(new OpsRates(2, 1, 1d / 3), OpsRates.Between(baseline, after, 6));
        Assert.Equal(new OpsRates(0, 0, 0), OpsRates.Between(null, after, 5));
        Assert.Equal(new OpsRates(0, 0, 0), OpsRates.Between(baseline, after, 0));
    }

    [Fact]
    public void PercentilesUseNearestRankFromUnsortedSamples()
    {
        var values = Enumerable.Range(1, 100).Reverse().Select(n => n / 10d).ToArray();
        Assert.Equal(new OpsPercentiles(5, 9.5, 9.9), OpsPercentiles.Calculate(values));
        Assert.Equal(new OpsPercentiles(.018, .018, .018), OpsPercentiles.Calculate([.018]));
        Assert.Equal(new OpsPercentiles(0, 0, 0), OpsPercentiles.Calculate([]));
    }

    [Fact]
    public void RingKeepsNewest120PointsInChronologicalOrder()
    {
        var ring = new OpsRing<int>(120);
        Assert.Empty(ring.Snapshot());
        for (var n = 0; n < 400; n++) ring.Add(n);
        Assert.Equal(Enumerable.Range(280, 120), ring.Snapshot());
    }

    [Fact]
    public async Task SummaryMatchesContractWithoutEmailNicknameOrIpAndRequiresAdmin()
    {
        using var factory = new OpsFactory();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var anonymous = await client.GetAsync("/api/admin/ops");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var token = (await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf")).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token);
        const string email = "ops-private@example.invalid", nickname = "PrivateNickname";
        using var registration = await client.PostAsJsonAsync("/api/auth/register", new { email, nickname, password = Guid.NewGuid().ToString("N") });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        using var ordinaryMember = await client.GetAsync("/api/admin/ops");
        Assert.Equal(HttpStatusCode.Forbidden, ordinaryMember.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            Assert.True((await roles.CreateAsync(new IdentityRole(Members.Admin))).Succeeded);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<Member>>();
            var user = await users.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.True((await users.AddToRoleAsync(user, Members.Admin)).Succeeded);
        }
        using var missingCsrf = await client.GetAsync("/api/admin/ops");
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        var adminToken = (await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf")).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", adminToken);
        using var admin = await client.GetAsync("/api/admin/ops");
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        Assert.True(admin.Headers.CacheControl?.NoStore);
        const string peer = "203.0.113.41";
        var keyed = await factory.Server.SendAsync(context =>
        {
            context.Request.Path = "/api/admin/ops";
            context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            context.Request.Headers["X-Admin-Key"] = factory.Key;
        });
        Assert.Equal(200, keyed.Response.StatusCode);
        using var body = keyed.Response.Body;
        var json = await new StreamReader(body).ReadToEndAsync();
        Assert.DoesNotContain(email, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(nickname, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(peer, json, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.Key, json, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Keys(root, "atUtc uptimeSeconds speed market rates rejects latencyMs queueLength connections members demoParticipants memoryBytes backup history");
        Assert.True(root.GetProperty("atUtc").TryGetDateTimeOffset(out _));
        Assert.Equal(10, root.GetProperty("speed").GetInt32());
        var market = root.GetProperty("market");
        Keys(market, "seq stateHash ledgerHash round journalBytes restoredFromJournal");
        Assert.Matches("^[a-fA-F0-9]{64}$", market.GetProperty("stateHash").GetString()!);
        Assert.Matches("^[a-fA-F0-9]{64}$", market.GetProperty("ledgerHash").GetString()!);
        Assert.Matches("^\\d{4}-\\d{2}-\\d{2}$", market.GetProperty("round").GetString()!);
        Assert.True(market.GetProperty("journalBytes").GetInt64() > 0);
        Keys(root.GetProperty("rates"), "ordersPerSec tradesPerSec rejectsPerSec");
        var latency = root.GetProperty("latencyMs");
        Keys(latency, "journal engine");
        Keys(latency.GetProperty("journal"), "p50 p95 p99");
        Keys(latency.GetProperty("engine"), "p50 p95 p99");
        Keys(root.GetProperty("backup"), "lastCompletedAtUtc files lastBytes");
        var history = root.GetProperty("history");
        Assert.InRange(history.GetArrayLength(), 1, 120);
        Keys(history[0], "atUtc ordersPerSec tradesPerSec journalP99Ms memoryBytes connections");
        Assert.Empty(root.GetProperty("rejects").EnumerateObject());
    }

    [Fact]
    public async Task SummaryHasSeparate120PerMinuteRateLimit()
    {
        using var factory = new OpsFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Key", factory.Key);
        for (var i = 0; i < 120; i++)
        {
            using var response = await client.GetAsync("/api/admin/ops");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var limited = await client.GetAsync("/api/admin/ops");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        using var other = await client.PostAsJsonAsync("/api/admin/scenario", new { name = "Calm" });
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Fact]
    public async Task SignalRConnectionsAreCountedAcrossReconnect()
    {
        using var factory = new OpsFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Key", factory.Key);
        await ExpectConnections(0);
        await using var hub = new HubConnectionBuilder().WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/market"), options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            options.WebSocketFactory = async (context, ct) =>
                await factory.Server.CreateWebSocketClient().ConnectAsync(context.Uri, ct);
            options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
        }).Build();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var snapshot = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var listener = hub.On<JsonElement>("bookSnapshot", _ => snapshot.TrySetResult());
            await hub.StartAsync();
            await snapshot.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await ExpectConnections(1);
            await hub.StopAsync();
            await ExpectConnections(0);
        }

        async Task ExpectConnections(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            var actual = -1;
            try
            {
                do
                {
                    var summary = await client.GetFromJsonAsync<JsonElement>("/api/admin/ops", timeout.Token);
                    actual = summary.GetProperty("connections").GetInt32();
                    if (actual == count) return;
                    await Task.Delay(250, timeout.Token);
                } while (true);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { Assert.Equal(count, actual); }
        }
    }

    private static void Keys(JsonElement item, string keys) => Assert.Equal(keys.Split(' ').Order(StringComparer.Ordinal),
        item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private sealed class OpsFactory : WebApplicationFactory<Program>
    {
        private readonly string _root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"))).FullName;
        internal string Key { get; } = Guid.NewGuid().ToString("N");
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development")
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Market:AdminKey"] = Key, ["Market:Speed"] = "10", ["Market:Bots"] = "false",
                ["Market:JournalPath"] = Path.Combine(_root, "journal.jsonl"), ["Market:DatabasePath"] = Path.Combine(_root, "hoga.db"),
                ["Market:KeysPath"] = Path.Combine(_root, "keys"), ["Operations:BackupDirectory"] = Path.Combine(_root, "backups")
            }));

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing || !Directory.Exists(_root)) return;
            using var pool = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(_root, "hoga.db"), DefaultTimeout = 1, ForeignKeys = true }.ToString());
            SqliteConnection.ClearPool(pool);
            Directory.Delete(_root, recursive: true);
        }
    }
}
