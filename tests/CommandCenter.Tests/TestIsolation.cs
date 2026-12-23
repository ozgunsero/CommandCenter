using System.Runtime.CompilerServices;
using CommandCenter.Agent.Host.Logon;

namespace CommandCenter.Tests;

/// <summary>
/// AgentRuntime başlarken "telefondan giriş" kaydını eşitler; ayar testte kapalı olduğundan bu, geliştiricinin
/// %ProgramData% altındaki gerçek kaydını silerdi. Bütün testler kendi geçici klasörünü kullanır.
/// </summary>
public static class TestIsolation
{
    [ModuleInitializer]
    public static void Init() => LogonRegistry.Dir = Path.Combine(Path.GetTempPath(), "cc-test-logon-" + Environment.ProcessId);
}

public class TestIsolationTests
{
    [Fact]
    public void LogonRegistryIsNotTheRealOne() =>
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), LogonRegistry.Dir, StringComparison.OrdinalIgnoreCase);
}
