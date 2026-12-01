using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Host.Network;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CommandCenter.Agent.Services;

/// <summary>ADB (Android Platform-Tools) kurulumunu kullanıcı onayıyla başlatır.</summary>
public static class AdbInstall
{
    public static async Task<bool> ConfirmAndRunAsync(XamlRoot root)
    {
        var body = new StackPanel { Spacing = 8, MaxWidth = 480 };
        body.Children.Add(Ui.Body(
            "USB kablo bağlantısı için Google'ın Android SDK Platform-Tools paketi (adb) resmi depodan (dl.google.com) indirilecek, " +
            "SHA-1 özeti ve Google imzası doğrulanıp CommandCenter klasörüne kurulacak ve PATH'e eklenecek. Windows yönetici onayı isteyecek."));
        body.Children.Add(Ui.Label("İndirme Android SDK lisans koşullarına tabidir. Devam ederek bu koşulları kabul etmiş olursunuz."));
        body.Children.Add(new HyperlinkButton { Content = "Android SDK lisans koşulları", NavigateUri = new Uri("https://developer.android.com/studio/terms") });

        var d = new ContentDialog
        {
            XamlRoot = root, Title = "ADB indirilip kurulsun mu?", Content = body,
            PrimaryButtonText = "Kabul et ve kur", CloseButtonText = "Vazgeç", DefaultButton = ContentDialogButton.Primary,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return false;

        var ok = await AdbBridge.RunInstallerAsync();
        if (!ok || AdbBridge.Locate(App.Runtime.Config.AdbPath) is null)
        {
            await Ui.InfoAsync(root, "ADB kurulamadı",
                "Yönetici onayı verilmedi ya da indirme/doğrulama başarısız oldu. Kurulum penceresindeki hata mesajına bakın; " +
                "elle kurmak için: developer.android.com/tools/releases/platform-tools");
            return false;
        }
        App.Runtime.Audit.Write("adb.installed", null, AdbBridge.Locate(App.Runtime.Config.AdbPath));
        return true;
    }
}
