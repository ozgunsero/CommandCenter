using CommandCenter.Agent.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace CommandCenter.Agent.Controls;

/// <summary>
/// "Uygulamayı telefona kur": telefonun kendi kamerasıyla okunacak QR. Bağlantı APK'yı bu PC'den yerel ağ üzerinden indirir.
/// Pencere kapansa da bağlantı süresi dolana kadar çalışır (indirme yarıda kesilmesin diye).
/// </summary>
public static class InstallQrDialog
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

    public static async Task ShowAsync(XamlRoot root)
    {
        var links = App.Runtime.InstallLinks;
        if (links.Apk() is null)
        {
            await Ui.InfoAsync(root, "APK bulunamadı",
                "Bu kurulumda telefon uygulaması yok ve henüz GitHub'dan indirilmiş bir sürüm de yok. Ayarlar → Güncellemeler'den 'Şimdi denetle' ile indirip yeniden deneyin.");
            return;
        }

        Host.Server.InstallLinkServer.Link? link;
        try { link = await links.CreateAsync(Ttl); }
        catch (Exception e) { await Ui.InfoAsync(root, "Bağlantı oluşturulamadı", e.Message); return; }
        if (link is null)
        {
            await Ui.InfoAsync(root, "Ağ bağlantısı yok", "Bu PC'nin yerel ağ adresi bulunamadı. PC'nin telefonla aynı Wi-Fi ağına bağlı olduğundan emin olun.");
            return;
        }

        var qr = new Image { Width = 220, Height = 220, Source = await QrService.RenderAsync(link.Url, 6) };
        AutomationProperties.SetName(qr, "APK indirme QR kodu");
        var qrBox = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.White), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Top, Child = qr };

        var steps = new TextBlock { TextWrapping = TextWrapping.Wrap };
        void Step(string n, string text, string? bold = null, string? tail = null)
        {
            if (steps.Inlines.Count > 0) steps.Inlines.Add(new LineBreak());
            steps.Inlines.Add(new Run { Text = $"{n}. {text}" });
            if (bold is not null) steps.Inlines.Add(new Run { Text = bold, FontWeight = FontWeights.SemiBold });
            if (tail is not null) steps.Inlines.Add(new Run { Text = tail });
        }
        Step("1", "Telefonun kamera uygulamasıyla QR'ı okutun ve bağlantıyı açın.");
        Step("2", "Açılan sayfada ", "APK'yı indir", " deyin, inince dosyaya dokunup kurun.");
        Step("3", "Uygulamayı açıp ", "PC ekle", " ile bu PC'yi eşleştirin.");

        var expiry = Ui.Label("");
        var bar = new ProgressBar { Maximum = Ttl.TotalSeconds, Value = Ttl.TotalSeconds, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        var url = new TextBlock { Text = link.Url, Style = (Style)Application.Current.Resources["MonoStyle"], FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var other = link.OtherUrls.Count > 0 ? Ui.Label("Açılmazsa: " + string.Join("  ·  ", link.OtherUrls)) : null;
        var note = Ui.Label($"CommandCenter {link.ApkVersion} · {link.ApkSize / 1048576.0:0.#} MB · telefon bu PC ile aynı ağda olmalı. Bağlantı 10 dakika ve en çok {Host.Server.InstallLinkServer.MaxDownloads} indirme için geçerli.");

        var right = new StackPanel { Spacing = 12, MaxWidth = 320 };
        right.Children.Add(new TextBlock { Text = "Telefon kamerasıyla tarayın", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        right.Children.Add(steps);
        var exp = new StackPanel { Spacing = 4 };
        exp.Children.Add(expiry);
        exp.Children.Add(bar);
        right.Children.Add(exp);
        right.Children.Add(url);
        if (other is not null) right.Children.Add(other);
        right.Children.Add(note);

        var grid = new Grid { ColumnSpacing = 20 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(qrBox);
        grid.Children.Add(right);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Uygulamayı telefona kur",
            Content = grid,
            CloseButtonText = "Kapat",
            SecondaryButtonText = "Bağlantıyı iptal et",
            DefaultButton = ContentDialogButton.Close,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;

        var timer = root.Content.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        void Tick()
        {
            var left = link.ExpiresAt - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                expiry.Text = "Süre doldu. Yeni bağlantı için pencereyi kapatıp yeniden açın.";
                bar.Value = 0;
                qr.Opacity = 0.15;
                timer.Stop();
                return;
            }
            expiry.Text = $"Kalan süre {left.Minutes}:{left.Seconds:00}";
            bar.Value = left.TotalSeconds;
        }
        timer.Tick += (_, _) => Tick();
        Tick();
        timer.Start();

        var result = await dialog.ShowAsync();
        timer.Stop();
        if (result == ContentDialogResult.Secondary) await links.RevokeAllAsync();
    }
}
