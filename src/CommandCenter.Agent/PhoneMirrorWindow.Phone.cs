using System.Runtime.InteropServices;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Protocol;
using CommandCenter.PhoneMirror;
using CommandCenter.PhoneMirror.Audio;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace CommandCenter.Agent;

// Telefonu yönetme (fare, klavye, düğmeler), ses ve pano.
public sealed partial class PhoneMirrorWindow
{
    private static readonly TimeSpan EchoTime = TimeSpan.FromSeconds(2);

    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    /// <summary>Basılı fare ya da parmaklar: işaretçi no → iki parmakla yakınlaştırma mı.</summary>
    private readonly Dictionary<uint, bool> _touching = [];
    private bool _control, _sound, _clipboard;   // süren oturumun ayarları
    private bool _muted, _soundRefused, _screenOff;
    private MirrorAudio? _audio;
    private volatile Tuple<string, DateTime>? _pasted;
    /// <summary>PC panosunun metni; snapshot modu kullanıcının gerçek panosuna dokunmasın diye değiştirir.</summary>
    internal static (Func<string?> Get, Action<string> Set) PcClipboard = (() => App.Runtime.Clipboard.Get().Text, t => App.Runtime.Clipboard.Set(t));

    /// <summary>Canlı ve yönetilebilir telefon; değilse null.</summary>
    internal MirrorControl? Phone => _control && HasPicture ? _session?.Control : null;
    private bool HasPhoneBar => _control || _sound;

    private void ReadSettings()
    {
        var m = App.Runtime.Config.Mirror;
        (_control, _sound, _clipboard) = IsApp ? default : (m.Control, m.Sound, m.Clipboard);
        (_soundRefused, _screenOff) = (false, false);
        RenderPhoneBar();
    }

    // ── Telefon düğmeleri ───────────────────────────────────────────

    private void RenderPhoneBar()
    {
        PhoneBar.Visibility = HasPhoneBar && !IsFullScreen ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = HomeButton.Visibility = RecentButton.Visibility = MoreButton.Visibility = _control ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = HomeButton.IsEnabled = RecentButton.IsEnabled = MoreButton.IsEnabled = Phone is not null;
        SoundButton.Visibility = _sound ? Visibility.Visible : Visibility.Collapsed;
        SoundButton.IsEnabled = !_soundRefused;
        SoundIcon.Glyph = _muted || _soundRefused ? "\uE74F" : "\uE767";
        var sound = _soundRefused ? "Telefonun sesi alınamadı" : _muted ? "Sesi aç" : "Sesi kapat";
        ToolTipService.SetToolTip(SoundButton, sound);
        AutomationProperties.SetName(SoundButton, sound);
        AutomationProperties.SetHelpText(Stage, _control ? "Klavye telefona yazar. F6 pencerenin düğmelerine geçer." : "");
        Stage.IsTabStop = _control || IsFullScreen;
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => Phone?.Back();
    private void OnHomeClick(object sender, RoutedEventArgs e) => Phone?.Press(PhoneKey.Home);
    private void OnRecentClick(object sender, RoutedEventArgs e) => Phone?.Press(PhoneKey.RecentApps);
    private void OnNotificationsClick(object sender, RoutedEventArgs e) => Phone?.ShowNotifications();
    private void OnRotateClick(object sender, RoutedEventArgs e) => Phone?.Rotate();
    private void OnVolumeUpClick(object sender, RoutedEventArgs e) => Phone?.Press(PhoneKey.VolumeUp);
    private void OnVolumeDownClick(object sender, RoutedEventArgs e) => Phone?.Press(PhoneKey.VolumeDown);
    private void OnKeyboardSettingsClick(object sender, RoutedEventArgs e) => Phone?.OpenKeyboardSettings();
    private void OnVolumeUpKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e) { e.Handled = true; Phone?.Press(PhoneKey.VolumeUp); }
    private void OnVolumeDownKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e) { e.Handled = true; Phone?.Press(PhoneKey.VolumeDown); }

    private void OnMoreOpening(object? sender, object e)
    {
        ScreenPowerItem.Text = _screenOff ? "Telefonun kendi ekranını aç" : "Telefonun kendi ekranını kapat";
        KeyboardItem.Visibility = KeyboardSeparator.Visibility = Phone?.HasKeyboard == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnScreenPowerClick(object sender, RoutedEventArgs e)
    {
        if (Phone is not { } phone) return;
        _screenOff = !_screenOff;
        phone.SetScreenPower(!_screenOff);
    }

    private void OnSwitchFocusKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
    {
        if (Phone is null) return;
        e.Handled = true;
        if (FocusIsIn(Stage) && !FocusIsIn(FullBar)) BackButton.Focus(FocusState.Keyboard);
        else Stage.Focus(FocusState.Keyboard);
    }

    private bool FocusIsIn(UIElement parent)
    {
        var e = Root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        while (e is not null && e != parent) e = VisualTreeHelper.GetParent(e);
        return e is not null;
    }

    private void ShowToast(string text)
    {
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ── Fare ve dokunmatik ekran ────────────────────────────────────

    private void OnPicturePressed(object sender, PointerRoutedEventArgs e)
    {
        if (Phone is not { } phone) return;
        e.Handled = true;
        Stage.Focus(FocusState.Pointer);
        var p = e.GetCurrentPoint(Picture);
        var mouse = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse;
        if (mouse && !p.Properties.IsLeftButtonPressed)
        {
            if (p.Properties.IsMiddleButtonPressed) phone.Press(PhoneKey.Home);
            else phone.Back();   // sağ düğme ve farenin "geri" düğmesi
            return;
        }
        if (!Picture.CapturePointer(e.Pointer)) return;
        var pinch = _touching[p.PointerId] = mouse && e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control);
        phone.Touch(TouchPhase.Down, At(p), mouse ? null : p.PointerId, pinch);
    }

    private void OnPictureMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Picture);
        if (!_touching.TryGetValue(p.PointerId, out var pinch)) return;
        var mouse = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse;
        // İkinci bir fare düğmesi basılıyken sol düğmenin bırakılması "hareket" olarak bildirilir.
        if (mouse && !p.Properties.IsLeftButtonPressed) { OnPictureReleased(sender, e); return; }
        _session?.Control?.Touch(TouchPhase.Move, At(p), mouse ? null : p.PointerId, pinch);
    }

    /// <summary>Bırakma, iptal ya da yakalamanın yitirilmesi: parmak telefonda basılı kalmasın.</summary>
    private void OnPictureReleased(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Picture);
        if (!_touching.Remove(p.PointerId, out var pinch)) return;
        _session?.Control?.Touch(TouchPhase.Up, At(p), e.Pointer.PointerDeviceType == PointerDeviceType.Mouse ? null : p.PointerId, pinch);
        Picture.ReleasePointerCapture(e.Pointer);
    }

    private void OnPictureWheel(object sender, PointerRoutedEventArgs e)
    {
        if (Phone is not { } phone) return;
        e.Handled = true;
        var p = e.GetCurrentPoint(Picture);
        var notches = p.Properties.MouseWheelDelta / 120.0;
        phone.Scroll(At(p), p.Properties.IsHorizontalMouseWheel ? notches : 0, p.Properties.IsHorizontalMouseWheel ? 0 : notches);
    }

    private MirrorPoint At(PointerPoint p) =>
        MirrorGeometry.ToPhone(p.Position.X, p.Position.Y, Picture.ActualWidth, Picture.ActualHeight, _size.W, _size.H);

    // ── Klavye ──────────────────────────────────────────────────────

    /// <summary>Pencerenin kendi tuşları (F11, F6, sol Alt'lı kısayollar, tam ekranda Esc) dışındakiler telefona gider.</summary>
    private void OnStageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Phone is not { } phone || !ReferenceEquals(e.OriginalSource, Stage)) return;
        if (e.Key is VirtualKey.F11 or VirtualKey.F6 || (e.Key == VirtualKey.Escape && IsFullScreen)) return;
        var (scan, extended) = Scan(e);
        var altGr = e.Key == VirtualKey.Menu && extended;
        if (e.KeyStatus.IsMenuKeyDown && !altGr && !phone.AltGrDown) return;
        if (e.Key == VirtualKey.V && IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Shift) && !phone.AltGrDown && _clipboard)
        {
            if (e.KeyStatus.WasKeyDown || Paste(phone)) { e.Handled = true; return; }
        }
        if (!phone.KeyDown(scan, extended, IsLocked(VirtualKey.CapitalLock), IsLocked(VirtualKey.NumberKeyLock))) return;
        e.Handled = true;
        if (!phone.HasKeyboard) ShowToast("Bu telefon bilgisayar klavyesini kabul etmiyor. Telefonun kendi klavyesine fareyle dokunun.");
    }

    private void OnStageKeyUp(object sender, KeyRoutedEventArgs e)
    {
        var (scan, extended) = Scan(e);
        _session?.Control?.KeyUp(scan, extended);
    }

    private void OnStageLostFocus(object sender, RoutedEventArgs e) => _session?.Control?.ReleaseKeys();

    /// <summary>Tuşun klavyedeki yeri. Başka programların ürettiği tuşlarda boş gelebilir; o zaman anlamından bulunur.</summary>
    private static (int Code, bool Extended) Scan(KeyRoutedEventArgs e)
    {
        if (e.KeyStatus.ScanCode != 0) return ((int)e.KeyStatus.ScanCode, e.KeyStatus.IsExtendedKey);
        var code = MapVirtualKeyW((uint)e.Key, 4);   // MAPVK_VK_TO_VSC_EX
        return ((int)code & 0xFF, e.KeyStatus.IsExtendedKey || code > 0xFF);
    }

    private static bool IsDown(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
    private static bool IsLocked(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Locked);

    // ── Pano ────────────────────────────────────────────────────────

    /// <returns>false: PC panosunda metin yok; Ctrl+V olduğu gibi telefona gider ve telefonun kendi panosu yapışır.</returns>
    internal bool Paste(MirrorControl phone)
    {
        try
        {
            if (PcClipboard.Get() is not { Length: > 0 } text) return false;
            _pasted = Tuple.Create(text, DateTime.UtcNow);
            if (!phone.Paste(text)) ShowToast("Metin çok uzun: en fazla 256 KB yapıştırılabilir.");
        }
        catch (ProtocolException ex) { ShowToast($"Yapıştırılamadı: {ex.Message}"); }
        return true;
    }

    /// <summary>Telefonda metin kopyalandı (arka plan iş parçacığı). İçerik günlüğe yazılmaz.</summary>
    private void OnCopied(string text)
    {
        if (text.Length == 0 || (_pasted is { } p && p.Item1 == text && DateTime.UtcNow - p.Item2 < EchoTime)) return;   // bizim yapıştırdığımızın yankısı
        string done;
        try
        {
            if (PcClipboard.Get() == text) return;
            PcClipboard.Set(text);
            done = "Telefonda kopyalanan metin bu PC'nin panosunda.";
        }
        catch (ProtocolException ex) { done = $"Telefondan kopyalanamadı: {ex.Message}"; }
        DispatcherQueue.TryEnqueue(() => { if (!_closed) ShowToast(done); });
    }

    // ── Ses ─────────────────────────────────────────────────────────

    private void OnSoundClick(object sender, RoutedEventArgs e)
    {
        _muted = !_muted;
        if (_audio is { } a) a.Muted = _muted;
        RenderPhoneBar();
    }

    private void OnSoundRefused()
    {
        _soundRefused = true;
        RenderPhoneBar();
        ShowToast("Telefonun sesi alınamadı. Android 11 ya da üstü gerekir; Android 11'de telefonun kilidi açık olmalı.");
    }

    [LibraryImport("user32.dll")] private static partial uint MapVirtualKeyW(uint code, uint type);
}
