using CommandCenter.PhoneMirror;

namespace CommandCenter.Agent.Services;

/// <summary>
/// Açık yansıtma pencereleri (telefon başına bir) ve telefonların adları. Anahtar adb seri numarası ya da uygulamayla bağlı telefonda
/// <see cref="AppScreen.Key"/>'dir. Yalnızca arayüz iş parçacığından kullanılır.
/// </summary>
public static class PhoneMirrors
{
    private static readonly Dictionary<string, PhoneMirrorWindow> _windows = [];
    private static readonly Dictionary<string, PhoneDetails?> _details = [];

    /// <summary>Bir pencere açıldı, kapandı, durumu değişti ya da bir telefonun adı öğrenildi.</summary>
    public static event Action? Changed;

    public static IReadOnlyCollection<PhoneMirrorWindow> Windows => _windows.Values;
    public static PhoneMirrorWindow? Of(string serial) => _windows.GetValueOrDefault(serial);

    /// <summary>Yansıtmayı başlatır; pencere zaten açıksa öne getirir.</summary>
    public static PhoneMirrorWindow Show(string serial)
    {
        if (_windows.TryGetValue(serial, out var open))
        {
            open.Activate();
            WindowHelper.BringToFront(open);
            return open;
        }
        var name = AppScreen.DeviceOf(serial) is { } device ? App.Runtime.Devices.Get(device)?.Name : Details(serial)?.Name;
        var w = _windows[serial] = new PhoneMirrorWindow(serial, name ?? serial);
        w.StateChanged += () => Changed?.Invoke();
        w.Closed += (_, _) => { _windows.Remove(serial); Changed?.Invoke(); };
        ThemePalettes.Apply(w, App.Runtime.Config.Palette, App.Runtime.Config.Theme);
        w.Open(App.Current!.Window!.AppWindow, (_windows.Count - 1) * 40);
        return w;
    }

    /// <summary>Uygulama kapanırken: telefondaki sunucular da kapansın diye kısa süre beklenir.</summary>
    public static async Task CloseAllAsync()
    {
        var open = _windows.Values.ToList();
        open.ForEach(w => w.Close());
        await Task.WhenAny(Task.WhenAll(open.Select(w => w.Running)), Task.Delay(TimeSpan.FromSeconds(3)));
    }

    /// <summary>Telefonun adı ve Android sürümü; ilk soruşta telefondan okunur ve <see cref="Changed"/> ile bildirilir.</summary>
    public static PhoneDetails? Details(string serial)
    {
        if (_details.TryGetValue(serial, out var d)) return d;
        if (App.Runtime.Adb?.AdbPath is not { } adb) return null;
        _details[serial] = null;
        _ = LoadAsync(adb, serial);
        return null;
    }

    private static async Task LoadAsync(string adb, string serial)
    {
        try { _details[serial] = await Phones.DetailsAsync(new MirrorAdb(adb), serial) ?? new PhoneDetails(serial, serial, ""); }
        catch (MirrorException) { _details[serial] = new PhoneDetails(serial, serial, ""); }
        Changed?.Invoke();
    }

    public static string LinkText(string serial) => AppScreen.DeviceOf(serial) is { } device ? AppScreen.LinkText(AppScreen.SessionOf(device)?.Transport) : Phones.Link(serial) switch
    {
        PhoneLink.Wifi => "Wi-Fi",
        PhoneLink.Emulator => "Emülatör",
        _ => "USB",
    };
}
