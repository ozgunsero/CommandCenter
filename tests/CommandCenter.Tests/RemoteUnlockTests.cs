using CommandCenter.Agent.Host;
using CommandCenter.Agent.Host.Desktop;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Tests;

public class RemoteUnlockTests
{
    [Fact]
    public async Task RefusesWhenDisabledInSettings()
    {
        await using var u = new RemoteUnlock(() => false);
        Assert.False(u.Available);
        var e = await Assert.ThrowsAsync<ProtocolException>(() => u.UnlockAsync("şifre", CancellationToken.None));
        Assert.Equal(ErrorCodes.Unsupported, e.Code);
    }

    [Fact]
    public async Task DoesNotAdvertiseUnlockWhileDisabled()
    {
        // Ayar kapalıyken boru sunucusu açılmaz ve telefona "unlock" yeteneği bildirilmez.
        await using var rt = new AgentRuntime(new AgentPaths(Path.Combine(Path.GetTempPath(), "cc-unlock-" + Guid.NewGuid().ToString("N"))));
        Assert.False(rt.Config.RemoteUnlock);
        Assert.DoesNotContain("unlock", rt.Caps());
        Assert.False(rt.Unlock.ProviderConnected);
    }

    [Fact]
    public void UnlockScopeIsOptIn()
    {
        Assert.Contains(Scopes.Unlock, Scopes.All);
        Assert.DoesNotContain(Scopes.Unlock, Scopes.Defaults);
    }
}
