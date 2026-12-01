using CommandCenter.Agent.Controls;
using CommandCenter.Core.Pairing;
using CommandCenter.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace CommandCenter.Agent.Services;

/// <summary>
/// PC'deki tek seferlik onay (02-baglanti-eslestirme.md §3.2). Kullanıcı telefondaki kodla karşılaştırır,
/// izin kapsamlarını seçer ve onaylar. 60 sn içinde yanıt yoksa istek düşer.
/// </summary>
public static class PairingApproval
{
    private static ContentDialog? _open;

    public static async Task ShowAsync(Window window, PendingPairing pending)
    {
        Notifications.PairingRequested(pending.Request.DeviceName, pending.VerifyCode);
        App.Current?.ShowMainWindow();
        _open?.Hide();

        var checks = Scopes.All.Select(s => new CheckBox
        {
            Content = Format.ScopeLabel(s) + (Format.IsSensitive(s) ? "  ·  hassas" : ""),
            Tag = s,
            IsChecked = Scopes.Defaults.Contains(s),
            MinHeight = 32,
        }).ToList();

        var code = new TextBlock
        {
            Text = Format.Code(pending.VerifyCode),
            FontFamily = new FontFamily("Segoe UI Variable Display"),
            FontSize = 40,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            CharacterSpacing = 120,
            IsTextSelectionEnabled = false,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(code, "Doğrulama kodu " + string.Join(" ", pending.VerifyCode.ToCharArray()));

        var countdown = new ProgressBar { Maximum = PairingManager.ApprovalTimeout.TotalSeconds, Value = PairingManager.ApprovalTimeout.TotalSeconds, Margin = new Thickness(0, 4, 0, 0) };

        var body = new StackPanel { Spacing = 12, MinWidth = 420 };
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12,
            Children =
            {
                new BrandIcon { Icon = "phone", Size = 32 },
                new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = pending.Request.DeviceName, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                        new TextBlock { Text = $"{pending.Request.DeviceModel} · Android {pending.Request.OsVersion} · {pending.RemoteAddress}", Style = (Style)Application.Current.Resources["LabelStyle"] },
                    },
                },
            },
        });
        body.Children.Add(new Border
        {
            Style = (Style)Application.Current.Resources["CardStyle"],
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = "Telefonda görünen kod bununla aynı mı?", Style = (Style)Application.Current.Resources["LabelStyle"] },
                    code,
                    countdown,
                },
            },
        });
        body.Children.Add(new TextBlock { Text = "Bu cihazın yapabilecekleri", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(0, 4, 0, 0) });
        var list = new StackPanel();
        checks.ForEach(list.Children.Add);
        body.Children.Add(list);
        body.Children.Add(new TextBlock
        {
            Text = "Kodlar eşleşmiyorsa reddedin: başka biri QR kodunu kullanmaya çalışıyor olabilir. İzinler daha sonra Cihazlar sayfasından değiştirilebilir.",
            Style = (Style)Application.Current.Resources["LabelStyle"], TextWrapping = TextWrapping.Wrap,
        });

        var dialog = new ContentDialog
        {
            XamlRoot = window.Content.XamlRoot,
            Title = "Yeni cihaz bağlanmak istiyor",
            Content = new ScrollViewer { Content = body },
            PrimaryButtonText = "Onayla ve eşleştir",
            CloseButtonText = "Reddet",
            DefaultButton = ContentDialogButton.Close, // yanlışlıkla Enter ile onaylanmasın
            RequestedTheme = (window.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
        };

        var timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (_, _) => { countdown.Value = Math.Max(0, countdown.Value - 1); if (countdown.Value <= 0) dialog.Hide(); };
        timer.Start();

        void Finished(PendingPairing p) { if (p == pending) window.DispatcherQueue.TryEnqueue(() => dialog.Hide()); }
        App.Runtime.Pairing.ApprovalFinished += Finished;
        _open = dialog;
        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
                App.Runtime.Pairing.Approve(pending.Id, checks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList());
            else
                App.Runtime.Pairing.Reject(pending.Id);
        }
        finally
        {
            timer.Stop();
            App.Runtime.Pairing.ApprovalFinished -= Finished;
            if (_open == dialog) _open = null;
        }
    }
}
