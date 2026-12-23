using CommandCenter.Agent.Host.Desktop;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Tests;

/// <summary>Fareye dokunmadan çalışan sahte aygıt: ne yapıldığını yazar, imleci kendi ekranlarında gezdirir.</summary>
internal sealed class FakePointer(params ScreenRect[] screens) : IPointerDevice
{
    public readonly List<string> Log = [];
    public (int X, int Y)? At = (100, 100);
    public bool Elevated;
    public IReadOnlyList<ScreenRect> Screens() => screens;
    public (int X, int Y)? Position() => At;
    public void MoveTo(int x, int y) { At = (x, y); lock (Log) Log.Add($"{x},{y}"); }
    public void Button(string button, bool down) { lock (Log) Log.Add((down ? "+" : "-") + button); }
    public void Wheel(int dx, int dy) { lock (Log) Log.Add($"wheel {dx},{dy}"); }
    public bool Blocked() => Elevated;
    public string Text { get { lock (Log) return string.Join(" ", Log); } }
}

public class PointerTests
{
    /// <summary>Ana ekran 2560×1440; ikinci ekran solunda ve ondan kısa (1920×1080, üstten hizalı).</summary>
    private static readonly ScreenRect Main = new(0, 0, 2560, 1440), Left = new(-1920, 0, 0, 1080);
    private static readonly object Phone = new();

    private static (int, int) Step((int, int) from, int dx, int dy, params ScreenRect[] screens) => PointerControl.Step(screens, from, dx, dy);

    [Fact]
    public void PointerCrossesToTheOtherScreenAndBack()
    {
        Assert.Equal((-20, 500), Step((10, 500), -30, 0, Main, Left));
        Assert.Equal((25, 500), Step((-5, 500), 30, 0, Main, Left));
        Assert.Equal((-900, 510), Step((-890, 500), -10, 10, Main, Left));      // ikinci ekranın içinde
        Assert.Equal((-1920, 500), Step((-1900, 500), -300, 0, Main, Left));    // dış kenarda durur
        Assert.Equal((2559, 1439), Step((2550, 1430), 50, 50, Main, Left));
    }

    [Fact]
    public void PointerIsNotStuckWhereTheNeighbourIsShorter()
    {
        Assert.Equal((-20, 1079), Step((10, 1300), -30, 0, Main, Left));        // karşısı boş: en yakın satıra geçer
        Assert.Equal((-500, 1079), Step((-500, 1070), 0, 40, Main, Left));      // kısa ekranın altında duracak yer yok
        Assert.Equal((20, 1085), Step((-10, 1070), 30, 15, Main, Left));        // köşeden çapraz geçiş
    }

    [Fact]
    public void ScreensAboveBelowAndApartWork()
    {
        var above = new ScreenRect(400, -1080, 2320, 0);
        Assert.Equal((500, -10), Step((500, 5), 0, -15, Main, above));
        Assert.Equal((400, -10), Step((100, 5), 0, -15, Main, above));
        Assert.Equal((100, 0), Step((100, 5), -20, -15, new ScreenRect(100, 0, 500, 500)));
        Assert.Equal((0, 700), Step((5, 700), -400, 0, Main, new ScreenRect(-1920, -1080, 0, 0)));   // yalnızca köşeden değen ekrana atlamaz
        Assert.Equal((-3, -4), Step((5, 5), -8, -9, Main, new ScreenRect(-1920, -1080, 0, 0)));
    }

    /// <summary>Küçük adımlarla yürüyen imleç her satırdan öbür ekrana ulaşır ve hiçbir zaman ekranların dışına düşmez.</summary>
    [Fact]
    public void EveryRowReachesTheOtherScreen()
    {
        ScreenRect[] all = [Main, Left];
        for (var y = 0; y < 1440; y += 7)
        {
            var p = (X: 60, Y: y);
            for (var i = 0; i < 40; i++)
            {
                p = PointerControl.Step(all, p, -3, 0);
                Assert.Contains(all, s => s.Contains(p.X, p.Y));
            }
            Assert.Equal(-60, p.X);
            for (var i = 0; i < 40; i++) p = PointerControl.Step(all, p, 3, 0);
            Assert.Equal(60, p.X);
        }
    }

    [Fact]
    public void ReportsTheScreenAndAWindowThatRefusesClicks()
    {
        var d = new FakePointer(Main, Left) { At = (5, 40) };
        using var c = new PointerControl(d);
        Assert.Equal(new PointerState(1, 2), c.Handle(new("move"), Phone));
        Assert.Empty(d.Log);
        d.Elevated = true;
        Assert.Equal(new PointerState(2, 2, true), c.Handle(new("move", -10), Phone));
        Assert.Equal(new PointerState(2, 2, true), c.Handle(new("click"), Phone));
        c.Handle(new("scroll", 3, -120), Phone);
        Assert.Equal("-5,40 +left -left wheel 3,-120", d.Text);
    }

    [Fact]
    public async Task AHeldButtonIsAlwaysLetGo()
    {
        var d = new FakePointer(Main, Left);
        var locked = false;
        using var c = new PointerControl(d, () => locked);
        c.Handle(new("down"), Phone);
        c.Handle(new("down"), Phone);
        c.Handle(new("click"), Phone);                                          // basılıyken tıklama düğmeyi bırakmasın
        c.Handle(new("up"), new object());                                      // başka telefon bırakamaz
        Assert.Equal("+left", d.Text);

        locked = true;
        Assert.Equal(ErrorCodes.Unavailable, Assert.Throws<ProtocolException>(() => c.Handle(new("move", 5), Phone)).Code);
        c.Handle(new("up"), Phone);
        Assert.Equal("+left -left", d.Text);

        locked = false;
        c.Handle(new("down", Button: "right"), Phone);
        c.ReleaseAll(new object());
        c.ReleaseAll(Phone);
        Assert.Equal("+left -left +right -right", d.Text);

        c.Handle(new("down"), Phone);                                           // telefon sessizce kayboldu
        await Task.Delay(PointerControl.HoldTimeout + TimeSpan.FromMilliseconds(700));
        Assert.Equal("+left -left +right -right +left -left", d.Text);
    }

    [Fact]
    public void SecureScreenAndBadInputAreRefused()
    {
        var d = new FakePointer(Main) { At = null };
        using var c = new PointerControl(d);
        Assert.Equal(ErrorCodes.Unavailable, Assert.Throws<ProtocolException>(() => c.Handle(new("click"), Phone)).Code);
        d.At = (0, 0);
        Assert.Equal(ErrorCodes.BadRequest, Assert.Throws<ProtocolException>(() => c.Handle(new("jump"), Phone)).Code);
        Assert.Equal(ErrorCodes.BadRequest, Assert.Throws<ProtocolException>(() => c.Handle(new("click", Button: "middle"), Phone)).Code);
        Assert.Empty(d.Log);
    }
}
