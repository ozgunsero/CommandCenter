using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using CommandCenter.Agent.Host.Network;

namespace CommandCenter.Tests;

/// <summary>
/// Test programının kendisi sahte <c>adb.exe</c> olarak da çalışır: telefon ve gerçek adb sunucusu gerekmez.
/// Ne yapacağını <see cref="DirVar"/> klasöründeki dosyalardan okur, başlattığı süreçlerin numarasını oraya yazar.
/// </summary>
public static partial class FakeAdb
{
    public const string DirVar = "CC_FAKE_ADB_DIR";
    public static readonly string Exe = Path.Combine(AppContext.BaseDirectory, "CommandCenter.Tests.exe");
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60); // test yarıda kalsa da süreç kalıcı olmaz

    public static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable(DirVar) is not { } dir) return 1;
        switch (args)
        {
            case ["track-devices"]:
                File.WriteAllText(Path.Combine(dir, $"tracker-{Environment.ProcessId}"), "");
                if (File.Exists(Path.Combine(dir, "start-child")))
                    Process.Start(new ProcessStartInfo(Exe, "child") { UseShellExecute = false, CreateNoWindow = true })!.Dispose();
                using (var o = Console.OpenStandardOutput()) o.Write(File.ReadAllBytes(Path.Combine(dir, "output")));
                if (File.Exists(Path.Combine(dir, "close-output"))) CloseHandle(GetStdHandle(-11));
                Thread.Sleep(Lifetime);
                return 0;
            case ["child"]: // gerçek adb'nin kendi başlattığı sunucu
                File.WriteAllText(Path.Combine(dir, $"child-{Environment.ProcessId}"), "");
                Thread.Sleep(Lifetime);
                return 0;
            case ["host"]: // CommandCenter'ın yerine geçer; test onu zorla kapatır
                using (new AdbBridge(() => Exe, 1)) Thread.Sleep(Lifetime);
                return 0;
            default: return 0; // start-server, reverse
        }
    }

    [LibraryImport("kernel32.dll")] private static partial nint GetStdHandle(int id);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);
}

public sealed class AdbBridgeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cc-fake-adb-").FullName;

    public AdbBridgeTests()
    {
        Environment.SetEnvironmentVariable(FakeAdb.DirVar, _dir);
        Output("");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(FakeAdb.DirVar, null);
        foreach (var p in Started("tracker").Concat(Started("child")))
            using (p) { p.Kill(); p.WaitForExit(5000); }
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>adb.exe'nin yazdığı gibi: uzunluk "\n" ile sayılır, çıktıda ise "\r\n" vardır.</summary>
    private static string Frame(string devices) => devices.Length.ToString("x4") + devices.Replace("\n", "\r\n");

    private void Output(string text) => File.WriteAllBytes(Path.Combine(_dir, "output"), Encoding.ASCII.GetBytes(text));
    private void Flag(string name) => File.WriteAllText(Path.Combine(_dir, name), "");
    private int Count(string kind) => Directory.GetFiles(_dir, kind + "-*").Length;

    /// <summary>Sahte adb'nin başlattığı ve hâlâ yaşayan süreçler.</summary>
    private List<Process> Started(string kind)
    {
        var alive = new List<Process>();
        foreach (var f in Directory.GetFiles(_dir, kind + "-*"))
        {
            try
            {
                var p = Process.GetProcessById(int.Parse(Path.GetFileName(f)[(kind.Length + 1)..]));
                if (p.HasExited || p.ProcessName != "CommandCenter.Tests") p.Dispose(); else alive.Add(p);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // kapanmış
        }
        return alive;
    }

    private bool Alive(string kind)
    {
        var alive = Started(kind);
        alive.ForEach(p => p.Dispose());
        return alive.Count > 0;
    }

    private static async Task<bool> Until(Func<bool> done, int seconds = 8)
    {
        for (var t = Stopwatch.StartNew(); t.Elapsed.TotalSeconds < seconds; await Task.Delay(25))
            if (done()) return true;
        return done();
    }

    [Fact]
    public async Task DeviceChanges_AreReadFromOneTracker()
    {
        Output(Frame("") + Frame("PHONE1\toffline\n") + Frame("PHONE1\tdevice\n") + Frame("PHONE1\tdevice\nPHONE2\tunauthorized\n"));
        using var bridge = new AdbBridge(() => FakeAdb.Exe, 1);

        Assert.True(await Until(() => bridge.Devices.Count == 2 || bridge.Status == "error"));
        Assert.Equal(("ok", null), (bridge.Status, bridge.StatusDetail));
        Assert.Equal([new UsbDevice("PHONE1", "device", true, null), new UsbDevice("PHONE2", "unauthorized", false, null)],
            bridge.Devices.OrderBy(d => d.Serial));
        Assert.Equal(1, Count("tracker"));
        Assert.True(Alive("tracker"));
    }

    [Fact]
    public async Task Tracker_IsKilled_WhenOutputCannotBeParsed()
    {
        Output("zzzz");
        using var bridge = new AdbBridge(() => FakeAdb.Exe, 1);

        Assert.True(await Until(() => bridge.Status == "error"));
        Assert.True(await Until(() => !Alive("tracker"), 4), "adb track-devices açık kaldı");
        Assert.Equal(1, Count("tracker"));
    }

    [Fact]
    public async Task Tracker_IsKilled_WhenOutputEnds()
    {
        Output(Frame("PHONE1\toffline\n"));
        Flag("close-output");
        using var bridge = new AdbBridge(() => FakeAdb.Exe, 1);

        Assert.True(await Until(() => Count("tracker") == 1));
        Assert.True(await Until(() => !Alive("tracker"), 4), "adb track-devices açık kaldı");
        Assert.Equal("ok", bridge.Status);
    }

    [Fact]
    public async Task Tracker_IsKilled_OnDispose()
    {
        Output(Frame("PHONE1\toffline\n"));
        using var bridge = new AdbBridge(() => FakeAdb.Exe, 1);
        Assert.True(await Until(() => bridge.Devices.Count == 1));
        Assert.True(Alive("tracker"));

        bridge.Dispose();
        Assert.True(await Until(() => !Alive("tracker"), 4), "adb track-devices açık kaldı");
    }

    [Fact]
    public async Task Tracker_IsKilled_WhenAppIsKilled_ButAdbServerIsNot()
    {
        Flag("start-child");
        using var host = Process.Start(new ProcessStartInfo(FakeAdb.Exe, "host") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            Assert.True(await Until(() => Alive("tracker") && Alive("child")));
            await Task.Delay(300); // izleyici başladıktan hemen sonra işe (job) eklenir
        }
        finally { host.Kill(); }

        Assert.True(await Until(() => !Alive("tracker"), 4), "adb track-devices açık kaldı");
        Assert.True(Alive("child"), "adb sunucusu da kapandı");
    }
}
