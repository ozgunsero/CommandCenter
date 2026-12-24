using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CommandCenter.PhoneMirror;
using CommandCenter.PhoneMirror.Video;

namespace CommandCenter.Tests;

/// <summary>scrcpy sunucusunun gönderdiği baytları üretir (5.2 biçimi).</summary>
internal static class Wire
{
    public static byte[] Start(string name = "Pixel 9", uint codec = 0x68323634)
    {
        var b = new byte[68];
        Encoding.UTF8.GetBytes(name).CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(64), codec);
        return b;
    }

    public static byte[] Session(int w, int h)
    {
        var b = new byte[12];
        b[0] = 0x80;
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(4), w);
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(8), h);
        return b;
    }

    public static byte[] Packet(byte[] data, long pts = 0, bool config = false, bool key = false)
    {
        var b = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt64BigEndian(b, config ? 1UL << 62 : (ulong)pts | (key ? 1UL << 61 : 0));
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), (uint)data.Length);
        data.CopyTo(b, 12);
        return b;
    }

    /// <summary>Telefonda kopyalanan metin (DeviceMessageWriter: tür 0, uzunluk, UTF-8).</summary>
    public static byte[] Copied(string text)
    {
        var utf8 = System.Text.Encoding.UTF8.GetBytes(text);
        var b = new byte[5 + utf8.Length];
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(1), utf8.Length);
        utf8.CopyTo(b, 5);
        return b;
    }

    public static MemoryStream Stream(params byte[][] parts) => new(parts.SelectMany(p => p).ToArray());
}

internal sealed class RecordingSink : IMirrorSink
{
    public readonly List<string> Log = [];
    public readonly TaskCompletionSource FirstPacket = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Session(int width, int height) => Log.Add($"{width}x{height}");
    public void Packet(ReadOnlySpan<byte> h264, long pts) { Log.Add($"{pts}:{Convert.ToHexString(h264)}"); FirstPacket.TrySetResult(); }
}

internal sealed class RecordingAudio : IMirrorAudio
{
    public readonly List<string> Log = [];
    public void Samples(ReadOnlySpan<byte> pcm) { lock (Log) Log.Add(Convert.ToHexString(pcm)); }
    public void Unavailable() { lock (Log) Log.Add("yok"); }
}

public class PhoneMirrorProtocolTests
{
    [Fact]
    public async Task SessionsAndFramesArriveInOrderAndConfigIsPrependedToTheNextFrame()
    {
        var s = Wire.Stream(Wire.Start("Özgün'ün telefonu"), Wire.Session(864, 1920), Wire.Packet([1, 2], config: true), Wire.Packet([3], 100, key: true),
            Wire.Packet([4], 200), Wire.Session(1920, 864), Wire.Packet([5], config: true), Wire.Packet([6, 7], 300, key: true));
        Assert.Equal("Özgün'ün telefonu", await ScrcpyStream.ReadStartAsync(s, default));
        var sink = new RecordingSink();
        await Assert.ThrowsAsync<EndOfStreamException>(() => ScrcpyStream.PumpAsync(s, sink, default));
        Assert.Equal(["864x1920", "100:010203", "200:04", "1920x864", "300:050607"], sink.Log);
    }

    [Fact]
    public async Task PacketsLargerThanTheFirstBufferKeepTheirConfig()
    {
        var big = new byte[600_000];
        big[^1] = 9;
        var sink = new RecordingSink();
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            ScrcpyStream.PumpAsync(Wire.Stream(Wire.Session(8, 8), Wire.Packet([0xAB], config: true), Wire.Packet(big, 5)), sink, default));
        Assert.StartsWith("5:AB00", sink.Log[1]);
        Assert.EndsWith("0009", sink.Log[1]);
        Assert.Equal(2 + 2 * 600_001, sink.Log[1].Length);
    }

    [Fact]
    public async Task BrokenStreamsAreRefused()
    {
        async Task Refused(params byte[][] parts) =>
            Assert.Equal(MirrorFailure.ServerFailed, (await Assert.ThrowsAsync<MirrorException>(() => ScrcpyStream.PumpAsync(Wire.Stream(parts), new RecordingSink(), default))).Failure);

        await Refused(Wire.Packet([1], 1));                                  // oturumdan önce kare
        await Refused(Wire.Session(0, 100));
        await Refused(Wire.Session(100, 100_000));
        await Refused(Wire.Session(8, 8), Wire.Packet([], 1));
        var huge = Wire.Packet([1], 1);
        huge[8] = 0x7F;                                                      // 2 GB'lık paket: bellek ayrılmadan reddedilir
        await Refused(Wire.Session(8, 8), huge);
        foreach (var codec in new uint[] { 0, 1, 0x68323635 })
            await Assert.ThrowsAsync<MirrorException>(() => ScrcpyStream.ReadStartAsync(Wire.Stream(Wire.Start(codec: codec)), default));
    }

    [Fact]
    public async Task ShippedServerIsThePinnedOneAndAnythingElseIsRefused()
    {
        await ScrcpyServer.VerifyAsync(ScrcpyServer.DefaultPath);            // derlemenin indirdiği dosya
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(ScrcpyServer.DefaultPath)!, "LICENSE.txt")));

        var bad = Path.GetTempFileName();
        try
        {
            var bytes = File.ReadAllBytes(ScrcpyServer.DefaultPath);
            bytes[1000] ^= 1;
            File.WriteAllBytes(bad, bytes);
            Assert.Equal(MirrorFailure.ServerFile, (await Assert.ThrowsAsync<MirrorException>(() => ScrcpyServer.VerifyAsync(bad))).Failure);
        }
        finally { File.Delete(bad); }
        Assert.Equal(MirrorFailure.ServerFile, (await Assert.ThrowsAsync<MirrorException>(() => ScrcpyServer.VerifyAsync(bad))).Failure);
    }

    [Fact]
    public async Task SoundIsPassedOnUntilTheStreamEnds()
    {
        var audio = new RecordingAudio();
        byte[] bytes = [.. "\0raw"u8, .. Wire.Packet([1, 2, 3, 4], 5), .. Wire.Packet([5, 6, 7, 8], 6)];
        await Assert.ThrowsAsync<EndOfStreamException>(() => ScrcpyStream.PumpAudioAsync(new MemoryStream(bytes), audio, default));
        Assert.Equal(["01020304", "05060708"], audio.Log);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0, 0, 0, 1 })]
    public async Task PhoneWithoutSoundIsReportedAndNotAnError(byte[] bytes)
    {
        var audio = new RecordingAudio();
        await ScrcpyStream.PumpAudioAsync(new MemoryStream(bytes), audio, default);
        Assert.Equal(["yok"], audio.Log);
    }

    [Fact]
    public async Task BrokenSoundStreamsAreRefused()
    {
        foreach (var bytes in new byte[][] { [.. "opus"u8], [.. "\0raw"u8, .. Wire.Session(8, 8)], [.. "\0raw"u8, .. Wire.Packet(new byte[70_000])] })
            Assert.Equal(MirrorFailure.ServerFailed,
                (await Assert.ThrowsAsync<MirrorException>(() => ScrcpyStream.PumpAudioAsync(new MemoryStream(bytes), new RecordingAudio(), default))).Failure);
    }

    [Fact]
    public void ServerIsAskedOnlyForWhatIsSwitchedOn()
    {
        var o = MirrorOptions.For(PhoneLink.Usb);
        var c = ScrcpyServer.Command(0xAB, o, audio: false);
        Assert.Equal(["shell", "CLASSPATH=/data/local/tmp/commandcenter-mirror-000000ab.jar", "app_process", "/", "com.genymobile.scrcpy.Server", ScrcpyServer.Version], c[..6]);
        Assert.Contains("scid=000000ab", c);
        Assert.Contains("control=false", c);
        Assert.Contains("audio=false", c);
        Assert.Contains("max_size=1920", c);
        Assert.Contains("max_size=1280", ScrcpyServer.Command(1, MirrorOptions.For(PhoneLink.Wifi), false));
        foreach (var off in new[] { "keep_active=false", "power_on=false", "clipboard_autosync=false" }) Assert.Contains(off, c);

        c = ScrcpyServer.Command(1, o with { Control = true }, audio: true);
        foreach (var on in new[] { "control=true", "keep_active=true", "audio=true", "audio_codec=raw", "clipboard_autosync=false" }) Assert.Contains(on, c);
        c = ScrcpyServer.Command(1, o with { Clipboard = true }, audio: false);   // pano kontrol kanalından geçer, telefonu uyandırmaz
        foreach (var on in new[] { "control=true", "keep_active=false", "power_on=false", "clipboard_autosync=true" }) Assert.Contains(on, c);
        Assert.DoesNotContain(c, a => a.IndexOfAny([' ', ';', '\'', '"', '$', '&', '|']) >= 0);   // telefonun kabuğundan geçer
    }
}

public class PhoneMirrorPhoneTests
{
    [Theory]
    [InlineData("R5CT1234ABC", PhoneLink.Usb)]
    [InlineData("emulator-5554", PhoneLink.Emulator)]
    [InlineData("192.168.1.5:41235", PhoneLink.Wifi)]
    [InlineData("adb-R5CT1234ABC-xYz12._adb-tls-connect._tcp", PhoneLink.Wifi)]
    public void LinkComesFromTheSerial(string serial, PhoneLink link) => Assert.Equal(link, Phones.Link(serial));

    [Theory]
    [InlineData("device", PhoneReadiness.Ready)]
    [InlineData("unauthorized", PhoneReadiness.Unauthorized)]
    [InlineData("authorizing", PhoneReadiness.Connecting)]
    [InlineData("offline", PhoneReadiness.Offline)]
    [InlineData("recovery", PhoneReadiness.NotAndroid)]
    [InlineData("yeni bir durum", PhoneReadiness.Offline)]
    public void ReadinessComesFromTheAdbState(string state, PhoneReadiness r) => Assert.Equal(r, Phones.Readiness(state));

    [Fact]
    public void PhoneIsCalledByItsOwnName()
    {
        Assert.Equal(new PhoneDetails("Özgün'ün Magic", "Honor PGT-N19", "16"), Phones.ParseDetails("HONOR\r\nPGT-N19\r\n16\r\nÖzgün'ün Magic\r\n".Replace("HONOR", "honor"), "X"));
        Assert.Equal(new PhoneDetails("Google Pixel 9", "Google Pixel 9", "16"), Phones.ParseDetails("Google\nPixel 9\n16\nnull\n", "X"));
        Assert.Equal("Nokia 8", Phones.ParseDetails("Nokia\nNokia 8\n9\n", "X").Name);
        Assert.Equal("SERI", Phones.ParseDetails("", "SERI").Name);
    }

    [Theory]
    [InlineData("adb.exe: device unauthorized.\nThis adb server's $ADB_VENDOR_KEYS is not set", MirrorFailure.Unauthorized)]
    [InlineData("adb.exe: device still authorizing", MirrorFailure.Unauthorized)]
    [InlineData("adb.exe: device offline", MirrorFailure.Offline)]
    [InlineData("adb.exe: device 'R5CT' not found", MirrorFailure.PhoneNotFound)]
    [InlineData("adb.exe: no devices/emulators found", MirrorFailure.PhoneNotFound)]
    [InlineData("error: closed", MirrorFailure.ConnectionLost)]
    [InlineData("remote couldn't create file: No space left on device", MirrorFailure.ServerFailed)]
    public void AdbErrorsBecomeReasons(string output, MirrorFailure f) => Assert.Equal(f, MirrorText.FromAdb(output));

    [Theory]
    [InlineData("denied", MirrorFailure.AppDenied)]
    [InlineData("stopped", MirrorFailure.AppStopped)]
    [InlineData("hidden", MirrorFailure.AppHidden)]
    [InlineData("no_answer", MirrorFailure.AppSilent)]
    [InlineData("disconnected", MirrorFailure.AppDisconnected)]
    [InlineData("failed", MirrorFailure.ServerFailed)]
    [InlineData(null, MirrorFailure.ServerFailed)]
    public void AppEndReasonsBecomeFailures(string? reason, MirrorFailure f) => Assert.Equal(f, MirrorText.FromApp(reason));

    [Fact]
    public void EveryFailureTellsWhatToDo()
    {
        var all = Enum.GetValues<MirrorFailure>().Select(MirrorText.Describe).ToList();
        Assert.All(all, t => { Assert.NotEmpty(t.Title); Assert.EndsWith(".", t.Body); });
        Assert.Equal(all.Count, all.Select(t => t.Title).Distinct().Count());
    }
}

public class PhoneMirrorGeometryTests
{
    [Fact]
    public void ImageFitsAndKeepsItsShape()
    {
        var (w, h) = MirrorGeometry.Fit(2000, 1000, 864, 1920);
        Assert.Equal((450, 1000), (Math.Round(w, 6), Math.Round(h, 6)));
        Assert.Equal((864, 1920), MirrorGeometry.Fit(864, 1920, 864, 1920));
        Assert.Equal((0, 0), MirrorGeometry.Fit(0, 100, 864, 1920));
    }

    [Fact]
    public void ClickLandsOnTheSamePlaceOfThePhone()
    {
        Assert.Equal(new MirrorPoint(540, 1200, 1080, 2400), MirrorGeometry.ToPhone(200, 400, 400, 800, 1080, 2400));
        Assert.Equal(new MirrorPoint(0, 0, 1080, 2400), MirrorGeometry.ToPhone(-30, -5, 400, 800, 1080, 2400));      // sürüklerken dışarı taştı
        Assert.Equal(new MirrorPoint(1079, 2399, 1080, 2400), MirrorGeometry.ToPhone(400, 900, 400, 800, 1080, 2400));
        Assert.Equal(new MirrorPoint(1079, 2399, 1080, 2400), new MirrorPoint(0, 0, 1080, 2400).Opposite);
    }

    [Fact]
    public void WindowOpensInsideTheWorkArea()
    {
        var (w, h) = MirrorGeometry.InitialClient(864, 1920, 2560, 1400, 40);
        Assert.Equal((486, 1120), (w, h));
        (w, h) = MirrorGeometry.InitialClient(1920, 864, 1366, 720, 40);
        Assert.InRange(w, 900, 1366 * 0.7 + 1);
        Assert.InRange(h, 300, 720);
    }

    [Fact]
    public void RotatingTurnsTheWindowAndTurningBackRestoresIt()
    {
        var turned = MirrorGeometry.RotatedClient(486, 1120, (864, 1920), (1920, 864), 2560, 1400, 40);
        Assert.Equal((1080, 526), turned);
        Assert.Equal((486, 1120), MirrorGeometry.RotatedClient(turned.Width, turned.Height, (1920, 864), (864, 1920), 2560, 1400, 40));
        // Geniş pencere dikey olunca ekrana sığar.
        var (w, h) = MirrorGeometry.RotatedClient(1900, 895, (1920, 864), (864, 1920), 1920, 1040, 40);
        Assert.Equal((450, 1040), (w, h));
    }
}

/// <summary>Telefonsuz adb: yönlendirmeyi gerçek bir yerel soketle, sunucuyu verilen baytlarla taklit eder.</summary>
internal sealed class FakeMirrorAdb : IMirrorAdb
{
    public readonly List<string> Log = [];
    public readonly TaskCompletionSource ServerStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public (int, string) Push = (0, "1 file pushed");
    /// <summary>Telefonda henüz dinleyen yokken adb'nin kabul edip kapattığı bağlantı sayısı.</summary>
    public int EarlyConnections = 2;
    public byte[] Bytes = [];
    public bool CloseAfterBytes;
    /// <summary>Doluysa sunucu bu satırı yazıp hemen çıkar.</summary>
    public string? Crash;
    /// <summary>Görüntüden sonra beklenen soketler (ses, kontrol) ve ilk gönderilecekleri.</summary>
    public byte[][] More = [];
    public readonly MemoryStream Received = new();
    /// <summary>/dev/uhid'e yazılabiliyor.</summary>
    public bool Keyboard = true;
    private TcpListener? _listener;

    public Task<(int Code, string Output)> RunAsync(string serial, IReadOnlyList<string> args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (Log) Log.Add(string.Join(' ', args.Take(2)));
        switch (args[0])
        {
            case "push": return Task.FromResult(Push);
            case "forward" when args[1] == "tcp:0":
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                return Task.FromResult((0, $"{((IPEndPoint)_listener.LocalEndpoint).Port}\r\n"));
            case "forward": _listener?.Stop(); break;
            case "shell" when args[1].Contains("/dev/uhid"): return Task.FromResult(Keyboard ? (0, "yes\n") : (1, ""));
        }
        return Task.FromResult((0, ""));
    }

    public IMirrorAdbProcess Start(string serial, IReadOnlyList<string> args, Action<string> onLine)
    {
        lock (Log) Log.Add("start");
        if (Crash is not null) { onLine(Crash); ServerStopped.TrySetResult(); }
        _ = ServeAsync();
        return new Process(ServerStopped);
    }

    private async Task ServeAsync()
    {
        try
        {
            for (var i = 0; Crash is not null || i < EarlyConnections; i++) (await _listener!.AcceptSocketAsync()).Dispose();
            using var s = await _listener!.AcceptSocketAsync();
            await s.SendAsync(new byte[] { 0 });
            // Gerçek sunucu gibi: bütün soketler bağlanmadan görüntü başlamaz.
            var more = new List<Socket>();
            foreach (var _ in More) more.Add(await _listener!.AcceptSocketAsync());
            for (var i = 0; i < More.Length; i++) await more[i].SendAsync(More[i]);
            await s.SendAsync(Bytes);
            if (more.Count > 0) _ = ReceiveAsync(more[^1]);
            if (!CloseAfterBytes) await ServerStopped.Task;
            more.ForEach(m => m.Dispose());
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private async Task ReceiveAsync(Socket s)
    {
        var buf = new byte[4096];
        try { while (await s.ReceiveAsync(buf) is > 0 and var n) lock (Received) Received.Write(buf, 0, n); }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private sealed class Process(TaskCompletionSource stopped) : IMirrorAdbProcess
    {
        public Task Exited => stopped.Task;
        public void Dispose() => stopped.TrySetResult();
    }
}

public class PhoneMirrorSessionTests
{
    private static readonly byte[] Live = [.. Wire.Start(), .. Wire.Session(8, 8), .. Wire.Packet([1], 1)];

    private static (MirrorSession Session, RecordingSink Sink, List<MirrorState> States) New(FakeMirrorAdb adb)
    {
        var sink = new RecordingSink();
        var s = new MirrorSession(adb, "SERI", MirrorOptions.For(PhoneLink.Usb), sink);
        var states = new List<MirrorState>();
        s.StateChanged += states.Add;
        return (s, sink, states);
    }

    private static async Task<MirrorException> FailsAsync(FakeMirrorAdb adb) =>
        await Assert.ThrowsAsync<MirrorException>(() => New(adb).Session.RunAsync(default).WaitAsync(TimeSpan.FromSeconds(10)));

    [Fact]
    public async Task ShowsTheScreenUntilStoppedAndLeavesNothingBehind()
    {
        var adb = new FakeMirrorAdb { Bytes = Live };
        var (s, sink, states) = New(adb);
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        await sink.FirstPacket.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(["8x8", "1:01"], sink.Log);
        Assert.False(run.IsCompleted);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal([MirrorState.Preparing, MirrorState.Connecting, MirrorState.Live, MirrorState.Idle], states);
        Assert.True(adb.ServerStopped.Task.IsCompleted);
        Assert.Equal(["push " + ScrcpyServer.DefaultPath, "forward tcp:0", "start", "forward --remove"], adb.Log);   // sunucu dosyasını kendi siler
    }

    [Fact]
    public async Task LostConnectionIsReported()
    {
        Assert.Equal(MirrorFailure.ConnectionLost, (await FailsAsync(new FakeMirrorAdb { Bytes = Live, CloseAfterBytes = true })).Failure);

        // Durağan ekranda akış susar; telefonun gittiği adb listesinden öğrenilir.
        var (s, sink, states) = New(new FakeMirrorAdb { Bytes = Live });
        var run = s.RunAsync(default);
        await sink.FirstPacket.Task.WaitAsync(TimeSpan.FromSeconds(10));
        s.PhoneGone();
        Assert.Equal(MirrorFailure.ConnectionLost, (await Assert.ThrowsAsync<MirrorException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)))).Failure);
        Assert.Equal(MirrorState.Failed, states[^1]);
    }

    [Fact]
    public async Task SoundControlAndClipboardRunBesideThePicture()
    {
        var adb = new FakeMirrorAdb { Bytes = Live, More = [[.. "\0raw"u8, .. Wire.Packet([1, 2, 3, 4])], Wire.Copied("ağ")] };
        var (sink, audio) = (new RecordingSink(), new RecordingAudio());
        var s = new MirrorSession(adb, "SERI", MirrorOptions.For(PhoneLink.Usb) with { Control = true, Clipboard = true }, sink, audio);
        var copied = new TaskCompletionSource<string>();
        s.Copied += t => copied.TrySetResult(t);
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        Assert.Equal("ağ", await copied.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await sink.FirstPacket.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(s.Control!.HasKeyboard);
        s.Control.Back();

        byte[] expected = [.. ControlMessage.AddKeyboard(), 4, 0, 4, 1];
        await Until(() => { lock (adb.Received) return adb.Received.Length >= expected.Length; });
        Assert.Equal(expected, adb.Received.ToArray());
        await Until(() => { lock (audio.Log) return audio.Log.Count == 1; });

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)));
        s.Control.Back();   // oturum bitti: sessizce yok sayılır
    }

    [Fact]
    public async Task PictureGoesOnWithoutSoundAndWithoutKeyboard()
    {
        var adb = new FakeMirrorAdb { Bytes = Live, More = [[0, 0, 0, 0], []], Keyboard = false };
        var (sink, audio) = (new RecordingSink(), new RecordingAudio());
        var s = new MirrorSession(adb, "SERI", MirrorOptions.For(PhoneLink.Usb) with { Control = true }, sink, audio);
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        await sink.FirstPacket.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Until(() => { lock (audio.Log) return audio.Log.Count == 1; });
        Assert.False(s.Control!.HasKeyboard);
        s.Control.KeyDown(0x1E, false, false, false);
        s.Control.Back();
        await Until(() => { lock (adb.Received) return adb.Received.Length >= 4; });
        Assert.Equal([4, 0, 4, 1], adb.Received.ToArray());   // tuş gitmedi
        Assert.False(run.IsCompleted);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
    }

    [Fact]
    public async Task RefusedPushNeverStartsTheServer()
    {
        var adb = new FakeMirrorAdb { Push = (1, "adb.exe: device unauthorized.") };
        Assert.Equal(MirrorFailure.Unauthorized, (await FailsAsync(adb)).Failure);
        Assert.DoesNotContain("start", adb.Log);
    }

    [Fact]
    public async Task ServerThatCannotStartGivesItsOwnReasonAndIsRemovedFromThePhone()
    {
        var adb = new FakeMirrorAdb { Crash = "[server] ERROR: Could not create default video encoder for h264" };
        var ex = await FailsAsync(adb);
        Assert.Equal((MirrorFailure.ServerFailed, "Could not create default video encoder for h264"), (ex.Failure, ex.Detail));
        Assert.Equal(["forward --remove", "shell rm"], adb.Log[^2..]);
    }

    [Fact]
    public async Task MissingAdbIsReported()
    {
        var s = new MirrorSession(new MirrorAdb(@"C:\yok\adb.exe"), "SERI", MirrorOptions.For(PhoneLink.Usb), new RecordingSink());
        Assert.Equal(MirrorFailure.AdbMissing, (await Assert.ThrowsAsync<MirrorException>(() => s.RunAsync(default))).Failure);
    }
}

/// <summary>
/// Gerçek çözücü ve ekran kartıyla: dört renkli (kırmızı, yeşil / mavi, beyaz) üç karelik H.264 örnekleri. Örnekler ffmpeg ile üretildi
/// (BT.709, sınırlı aralık; 128×96 ve 96×128).
/// </summary>
public class PhoneMirrorVideoTests
{
    private static List<byte[]> Frames(string name)
    {
        using var s = typeof(PhoneMirrorVideoTests).Assembly.GetManifestResourceStream(name)!;
        var all = new byte[s.Length];
        s.ReadExactly(all);
        // Her erişim birimi bir ayraçla (00 00 00 01 09) başlar.
        var starts = Enumerable.Range(0, all.Length - 5).Where(i => all.AsSpan(i, 5).SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 1, 9])).Append(all.Length).ToList();
        return starts.Zip(starts.Skip(1), (a, b) => all[a..b]).ToList();
    }

    private static void AssertQuadrants(MirrorVideo v, int width, int height)
    {
        var (px, w, h) = v.Capture()!.Value;
        Assert.Equal((width, height), (w, h));
        (int R, int G, int B) At(double x, double y) { var i = ((int)(y * h) * w + (int)(x * w)) * 4; return (px[i + 2], px[i + 1], px[i]); }
        void Near((int R, int G, int B) want, (int R, int G, int B) got) =>
            Assert.True(Math.Abs(want.R - got.R) < 12 && Math.Abs(want.G - got.G) < 12 && Math.Abs(want.B - got.B) < 12, $"beklenen {want}, gelen {got}");
        Near((255, 0, 0), At(.25, .25));
        Near((0, 255, 0), At(.75, .25));
        Near((0, 0, 255), At(.25, .75));
        Near((255, 255, 255), At(.75, .75));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FramesAreShownAtOnceInTheRightColoursAlsoAfterRotatingAndResizing(bool hardware)
    {
        using var video = new MirrorVideo(hardware);
        IMirrorSink sink = video;
        var shown = new List<string>();
        video.SizeShown += (w, h) => shown.Add($"{w}x{h}");
        video.Resize(256, 192, 1, 1);
        Assert.NotEqual(0, video.SwapChain);
        Assert.Null(video.Capture());

        var land = Frames("mirror-land.h264");
        Assert.Equal(3, land.Count);
        sink.Session(128, 96);
        sink.Packet(land[0], 0);
        Assert.Equal(["128x96"], shown);                     // ilk paket hemen görüntü verir: kare biriktirilmiyor
        AssertQuadrants(video, 256, 192);
        sink.Packet(land[1], 33_333);
        sink.Packet(land[2], 66_666);

        video.Resize(400, 300, 1.25f, 1.25f);                // yeni kare gelmeden yeniden çizilir
        AssertQuadrants(video, 400, 300);

        sink.Session(96, 128);
        sink.Packet(Frames("mirror-port.h264")[0], 100_000);
        video.Resize(300, 400, 1.25f, 1.25f);
        AssertQuadrants(video, 300, 400);
        Assert.Equal(["128x96", "96x128"], shown);
    }

    [Fact]
    public void ClosedVideoIgnoresLatePackets()
    {
        var video = new MirrorVideo();
        IMirrorSink sink = video;
        sink.Session(128, 96);
        video.Dispose();
        sink.Packet(Frames("mirror-land.h264")[0], 0);
        video.Resize(100, 100, 1, 1);
        Assert.Null(video.Capture());
        video.Dispose();
    }
}
