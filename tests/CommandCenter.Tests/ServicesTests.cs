using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommandCenter.Agent.Host.Desktop;
using CommandCenter.Agent.Host.Services;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Tests;

public class ProcessServiceTests
{
    [Fact]
    public async Task ListsAndEndsOnlyWhatItMay()
    {
        // Yalnızca bu testin açtığı, adı benzersiz zararsız bir işlem sonlandırılır.
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.Sub("p"));
        var name = "cctest-" + Guid.NewGuid().ToString("N")[..8];
        var exe = Path.Combine(dir.Sub("p"), name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        using var p = Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var s = new ProcessService();
            var list = await s.ListAsync(new(400), default);
            Assert.True(Assert.Single(list.Processes, x => x.Name == name).CanEnd);
            Assert.All(list.Processes.Where(x => x.Name is "explorer" or "svchost" or "csrss"), x => Assert.False(x.CanEnd));
            Assert.All(list.Processes, x => Assert.InRange(x.Cpu, 0, 101));
            Assert.Equal(new ProcessEnded(1, 0), s.End(name));
            Assert.True(p.WaitForExit(2000));
            Assert.Equal(ErrorCodes.NotFound, Assert.Throws<ProtocolException>(() => s.End(name)).Code);
        }
        finally { if (!p.HasExited) p.Kill(); p.WaitForExit(2000); }
        Assert.True(ProcessService.IsProtected("CommandCenter.SensorHost"));
        Assert.True(ProcessService.IsProtected("LSASS"));
    }
}

public class QuotaTests
{
    [Fact]
    public void ReadsClaudesReportInAnyLineLayout()
    {
        var one = ClaudeQuota.Parse("You are currently using your subscription\n\nCurrent session: 12% used · resets 3:59pm (Europe/Istanbul)\nCurrent week (all models): 41.5% used · resets Dec 29\nCurrent week (Sonnet only): 0% used");
        Assert.Equal([new("5 saatlik", 12, null, "3:59pm (Europe/Istanbul)"), new("Haftalık", 41.5, null, "Dec 29"), new("Haftalık (Sonnet)", 0)], one);
        var stacked = ClaudeQuota.Parse("Current session\n████ 7% used\nResets 5pm\n\nCurrent week (all models)\n█ 100% used\nResets Dec 30 at 9am");
        Assert.Equal([new("5 saatlik", 7, null, "5pm"), new("Haftalık", 100, null, "Dec 30 at 9am")], stacked);
        Assert.Empty(ClaudeQuota.Parse("Not logged in · Please run /login"));
    }

    [Fact]
    public void ReadsCodexAndAntigravityReports()
    {
        var (limits, plan) = CodexQuota.Parse(Json("""{"rateLimits":{"planType":"plus","primary":{"usedPercent":25,"windowDurationMins":300,"resetsAt":1798000000},"secondary":{"usedPercent":130,"windowDurationMins":10080}}}"""));
        Assert.Equal("Plus", plan);
        Assert.Equal([new("5 saatlik", 25, 1_798_000_000_000), new("Haftalık", 100)], limits);

        // agy 1.5.14'ün gerçek raporunun biçimi
        var a = AntigravityQuota.Parse(Json("""
            {"status":"SUCCESS","command":{"name":"usage","data":{"groups":[
              {"name":"Gemini Models","buckets":[{"window":"weekly","remaining_fraction":0.3247,"reset_time":"2026-12-24T07:49:15Z"},{"window":"5h","remaining_fraction":0.99}]},
              {"name":"Claude and GPT models","buckets":[{"window":"weekly","remaining_fraction":0},{"window":"5h","disabled":true,"remaining_fraction":1}]}]}}}
            """));
        Assert.Equal([new("Gemini haftalık", 67.5, DateTimeOffset.Parse("2026-12-24T07:49:15Z").ToUnixTimeMilliseconds()), new("Gemini 5 saatlik", 1), new("Claude ve GPT haftalık", 100)], a);
        // Rapor yerine sohbet yanıtı gelirse sayı uydurulmaz.
        Assert.Empty(AntigravityQuota.Parse(Json("""{"status":"SUCCESS","response":"5% used","num_turns":1}""")));
    }

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    private sealed class Source : IQuotaSource
    {
        public int Reads; public Func<QuotaProvider> Next = () => new("x", "X", "ok", [new("Haftalık", 5)]);
        public string Id => "x"; public string Name => "X";
        public Task<QuotaProvider> ReadAsync(CancellationToken ct) { Reads++; return Task.FromResult(Next()); }
    }

    [Fact]
    public void ProvidersFollowTheChosenOrder()
    {
        IReadOnlyList<string> order = [];
        using var q = new QuotaService(order: () => order, sources: [new Named("claude"), new Named("codex"), new Named("antigravity")]);
        string Ids(string? only = null) => string.Join(",", q.State(new(only)).Providers.Select(p => p.Id));
        Assert.Equal("claude,codex,antigravity", Ids());
        order = ["antigravity", "eski", "claude"];   // bilinmeyen ad atlanır, listede olmayan sona kalır
        Assert.Equal("antigravity,claude,codex", Ids());
        Assert.Equal("codex", Ids("codex"));
    }

    private sealed class Named(string id) : IQuotaSource
    {
        public string Id => id; public string Name => id;
        public Task<QuotaProvider> ReadAsync(CancellationToken ct) => Task.FromResult(new QuotaProvider(id, id, "ok", []));
    }

    [Fact]
    public async Task ReadsOnlyWhenAskedAndKeepsTheLastGoodAnswer()
    {
        var s = new Source();
        using var q = new QuotaService([s]);
        Assert.Equal(0, s.Reads);
        Assert.Equal("loading", q.State(new()).Providers[0].Status);
        for (var i = 0; i < 100 && q.State(new()).Providers[0].Status == "loading"; i++) await Task.Delay(10);
        Assert.Equal(5, q.State(new(Refresh: true)).Providers[0].Limits[0].UsedPct);
        await Task.Delay(50);
        Assert.Equal(1, s.Reads);   // 5 dk (elle yenilemede 30 sn) dolmadan yeniden okunmaz
        Assert.Throws<ProtocolException>(() => q.State(new("yok")));
    }
}

/// <summary>Discord uygulamasının yerel ucunu taklit eder: gerçek Discord'a ve internete dokunmaz.</summary>
internal sealed class FakeDiscord : HttpMessageHandler
{
    public readonly List<string> Commands = [];
    public string? AuthorizeError;
    public HttpStatusCode TokenStatus = HttpStatusCode.OK;
    public bool Muted;
    public string? Voice = "20";
    public NamedPipeServerStream? Server;
    public string Text => string.Join(" ", Commands);

    public async Task<Stream> OpenAsync(CancellationToken ct)
    {
        var name = "cctest-" + Guid.NewGuid().ToString("N");
        Server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = Server.WaitForConnectionAsync(ct);
        await client.ConnectAsync(ct);
        await accept;
        _ = Task.Run(() => ServeAsync(Server));
        return client;
    }

    public Task Push(string evt, JsonObject data) => DiscordClient.WriteAsync(Server!, 1, new() { ["cmd"] = "DISPATCH", ["evt"] = evt, ["data"] = data }, default);

    private async Task ServeAsync(Stream io)
    {
        try
        {
            while (await DiscordClient.ReadAsync(io, default) is { } f)
            {
                if (f.Op == 0) { await DiscordClient.WriteAsync(io, 1, new() { ["cmd"] = "DISPATCH", ["evt"] = "READY" }, default); continue; }
                var cmd = (string)f.Body!["cmd"]!;
                lock (Commands) Commands.Add(cmd);
                var reply = new JsonObject { ["cmd"] = cmd, ["nonce"] = (string)f.Body["nonce"]! };
                if (cmd == "AUTHORIZE" && AuthorizeError is not null) { reply["evt"] = "ERROR"; reply["data"] = new JsonObject { ["message"] = AuthorizeError }; }
                else reply["data"] = Answer(cmd, f.Body["args"]!);
                await DiscordClient.WriteAsync(io, 1, reply, default);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    private JsonNode? Answer(string cmd, JsonNode args)
    {
        switch (cmd)
        {
            case "AUTHORIZE": return JsonNode.Parse("""{"code":"kod"}""");
            case "AUTHENTICATE": return JsonNode.Parse("""{"user":{"username":"ali","global_name":"Ali"},"scopes":["rpc","messages.read"]}""");
            case "SET_VOICE_SETTINGS": Muted = (bool)args["mute"]!; goto case "GET_VOICE_SETTINGS";
            case "GET_VOICE_SETTINGS": return new JsonObject { ["mute"] = Muted, ["deaf"] = false };
            case "SELECT_VOICE_CHANNEL": Voice = (string?)args["channel_id"]; return null;
            case "GET_SELECTED_VOICE_CHANNEL": return Voice is null ? null : new JsonObject { ["id"] = Voice, ["name"] = "Oyun", ["voice_states"] = JsonNode.Parse("""[{"nick":"Veli","user":{"id":"1"},"voice_state":{"self_mute":true}}]""") };
            case "GET_GUILDS": return JsonNode.Parse("""{"guilds":[{"id":"5","name":"Ekip"}]}""");
            case "GET_CHANNELS": return JsonNode.Parse("""{"channels":[{"id":"20","name":"Oyun","type":2},{"id":"21","name":"Müzik","type":2},{"id":"30","name":"genel","type":0},{"id":"40","name":"Başlık","type":4}]}""");
            case "GET_CHANNEL": return new JsonObject { ["messages"] = new JsonArray(new JsonObject { ["id"] = "9", ["content"] = $"<@1> <#30> {args["channel_id"]} <:ok:5>", ["author"] = new JsonObject { ["username"] = "veli" }, ["mentions"] = JsonNode.Parse("""[{"id":"1","username":"ali"}]"""), ["timestamp"] = "2026-12-24T10:00:00Z" }) };
            default: return null;
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(TokenStatus)
    {
        Content = new StringContent("""{"access_token":"a","refresh_token":"r","expires_in":604800,"scope":"rpc messages.read"}"""),
    });
}

public class DiscordTests
{
    private const string Id = "123456789012345678", Secret = "gizli-anahtar-gizli-anahtar";

    private static async Task<DiscordState> Until(DiscordClient d, Func<DiscordState, bool> ok)
    {
        DiscordState s = new("");
        for (var i = 0; i < 300; i++) { s = d.State(new(true, true)); if (ok(s)) return s; await Task.Delay(20); }
        throw new Xunit.Sdk.XunitException("beklenen duruma gelmedi: " + JsonSerializer.Serialize(s));
    }

    [Fact]
    public async Task ConnectsShowsAndControlsThenReusesTheLogin()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Sub("d"), "discord.bin");
        var fake = new FakeDiscord();
        await using (var d = new DiscordClient(file, fake, fake.OpenAsync))
        {
            d.Start();
            await Until(d, s => s.Status == "off");
            d.Configure(Id, Secret);
            Assert.DoesNotContain(Secret, File.ReadAllText(file));
            var s = await Until(d, s => s.Servers?.Count == 1 && s.Voice?.Server == "Ekip" && s.Chat?.Messages.Count == 1 && !s.Chat.Messages[0].Text.Contains("#kanal"));
            Assert.Equal(("ready", "Ali", "Oyun"), (s.Status, s.User, s.Voice!.Name));
            Assert.Equal(new DiscordMember("1", "Veli", true, false), Assert.Single(s.Voice.Members));
            Assert.Equal(["20", "21"], s.Servers![0].Voice.Select(c => c.Id));
            Assert.Equal(["30"], s.Servers[0].Text.Select(c => c.Id));
            Assert.Equal(("veli", "@ali #genel 20 :ok:", true), (s.Chat!.Messages[0].Author, s.Chat.Messages[0].Text, s.Chat.FollowsVoice));

            Assert.True((await d.ActAsync(new("mute", true), default)).Muted);
            Assert.False((await d.ActAsync(new("mute", false), default)).Muted);
            await d.ActAsync(new("join", Channel: "21"), default);
            Assert.Equal("21", fake.Voice);
            Assert.Equal(ErrorCodes.NotFound, (await Assert.ThrowsAsync<ProtocolException>(() => d.ActAsync(new("join", Channel: "30"), default))).Code);
            Assert.Null((await d.ActAsync(new("leave"), default)).Voice);

            await d.ActAsync(new("chat", Channel: "30"), default);
            s = await Until(d, s => s.Chat?.Channel == "30");
            Assert.Equal(("genel", "Ekip", false), (s.Chat!.Name, s.Chat.Server, s.Chat.FollowsVoice));

            await fake.Push("NOTIFICATION_CREATE", new() { ["title"] = "Ayşe", ["body"] = "selam" });
            Assert.Equal("selam", (await Until(d, s => s.Notes?.Count == 1)).Notes![0].Body);
            Assert.Empty((await d.ActAsync(new("clear"), default)).Notes!);

            // Discord kapanınca iletiler ve bildirimler bellekte kalmaz.
            fake.Server!.Dispose();
            s = await Until(d, s => s.Status == "not_running");
            Assert.Null(s.Chat);
        }
        fake.Commands.Clear();
        await using (var again = new DiscordClient(file, fake, fake.OpenAsync))
        {
            again.Start();
            await Until(again, s => s.Status == "ready");
            Assert.DoesNotContain("AUTHORIZE", fake.Text);
            again.Forget();
            await Until(again, s => s.Status == "off");
            Assert.False(File.Exists(file));
        }
    }

    /// <summary>Kayıt tam bağlantı başlarken değişirse izin penceresi ikinci kez açılıyordu.</summary>
    [Fact]
    public async Task SavingWhileStartingAsksOnlyOnce()
    {
        using var dir = new TempDir();
        await Task.WhenAll(Enumerable.Range(0, 200).Select(async i =>
        {
            var fake = new FakeDiscord { AuthorizeError = "OAuth2 Error: access_denied" };
            await using var d = new DiscordClient(Path.Combine(dir.Sub($"d{i}"), "discord.bin"), fake, fake.OpenAsync);
            await Task.Yield();
            d.Start();
            if (i % 4 != 0) Thread.SpinWait(i * 200);
            d.Configure(Id, Secret);
            await Until(d, s => s.Status == "refused");
            await Task.Delay(300);
            lock (fake.Commands) Assert.Single(fake.Commands, "AUTHORIZE");
        }));
    }

    [Theory]
    [InlineData("Missing \"redirect_uri\"", HttpStatusCode.OK, "http://127.0.0.1")]
    [InlineData("OAuth2 Error: access_denied", HttpStatusCode.OK, "izin verilmedi")]
    [InlineData(null, HttpStatusCode.Unauthorized, "Client Secret")]
    public async Task ARefusalIsExplainedAndNotAskedAgain(string? authorize, HttpStatusCode token, string expected)
    {
        using var dir = new TempDir();
        var fake = new FakeDiscord { AuthorizeError = authorize, TokenStatus = token };
        await using var d = new DiscordClient(Path.Combine(dir.Sub("d"), "discord.bin"), fake, fake.OpenAsync);
        d.Start();
        d.Configure(Id, Secret);
        Assert.Contains(expected, (await Until(d, s => s.Status == "refused")).Message);
        await Task.Delay(300);
        Assert.Single(fake.Commands, "AUTHORIZE");
    }
}
