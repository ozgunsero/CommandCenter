using CommandCenter.Agent.Host;

namespace CommandCenter.Tests;

public class WakeMacsTests
{
    [Fact]
    public void WakeMacsAreColonSeparatedLowercase()
    {
        foreach (var mac in AgentRuntime.WakeMacs())
            Assert.Matches("^([0-9a-f]{2}:){5}[0-9a-f]{2}$", mac);
    }
}
