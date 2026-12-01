using System.Diagnostics;
using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Config;
using CommandCenter.Core.Transfers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;

namespace CommandCenter.Agent.Pages;

public sealed partial class TransfersPage : Page
{
    private static readonly (string Key, string Label, string Icon)[] Categories =
    [
        ("image", "Fotoğraflar", "photo"), ("video", "Videolar", "photo"), ("audio", "Ses kayıtları", "volume"),
        ("document", "Belgeler", "folder"), ("archive", "Arşivler", "folder"), ("other", "Diğer", "folder"),
    ];

    private static readonly List<SavedFile> Recent = [];
    private bool _loading;

    public TransfersPage() => InitializeComponent();

    /// <summary>Uygulama açılışında çağrılır; sayfa hiç açılmamış olsa da alınan dosyalar listelenir.</summary>
    public static void Attach(CommandCenter.Agent.Host.AgentRuntime rt) =>
        rt.Transfers.Saved += s => { lock (Recent) { Recent.Insert(0, s); if (Recent.Count > 50) Recent.RemoveAt(50); } };

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        App.Runtime.Transfers.Saved += OnChanged;
        App.Runtime.Transfers.Progress += OnProgress;
        _loading = true;
        NameTemplate.Text = App.Runtime.Config.Transfers.NameTemplate;
        MotwToggle.IsOn = App.Runtime.Config.Transfers.MarkOfTheWeb;
        _loading = false;
        Render();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        App.Runtime.Transfers.Saved -= OnChanged;
        App.Runtime.Transfers.Progress -= OnProgress;
    }

    private void OnChanged(SavedFile _) => DispatcherQueue.TryEnqueue(Render);
    private void OnProgress(TransferState _) => DispatcherQueue.TryEnqueue(RenderActive);

    private void Render()
    {
        RenderActive();
        RenderRecent();
        RenderFolders();
        UpdatePreview();
    }

    private void RenderActive()
    {
        ActiveList.Children.Clear();
        var active = App.Runtime.Transfers.Active;
        if (active.Count == 0) { ActiveList.Children.Add(Ui.Label("Devam eden aktarım yok. Yarım kalan aktarımlar 24 saat boyunca kaldığı yerden sürdürülebilir.")); return; }
        ActiveList.Children.Add(Ui.List(active.Select(t =>
        {
            var pct = t.Size == 0 ? 100 : t.Offset * 100.0 / t.Size;
            var bar = new ProgressBar { Value = pct, Width = 160 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bar, $"{t.Name} yüzde {pct:0}");
            return (UIElement)Ui.Row("transfer", t.Name, $"{t.DeviceName} · {Format.Bytes(t.Offset)} / {Format.Bytes(t.Size)} · %{pct:0}", bar);
        })));
    }

    private void RenderRecent()
    {
        RecentList.Children.Clear();
        List<SavedFile> items;
        lock (Recent) items = Recent.Take(10).ToList();
        if (items.Count == 0) { RecentList.Children.Add(Ui.Label("Bu oturumda henüz dosya alınmadı.")); return; }
        RecentList.Children.Add(Ui.List(items.Select(s =>
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var open = new Button { Content = "Aç" };
            open.Click += (_, _) => Shell(s.FullPath, null);
            var folder = new Button { Content = "Klasörde göster" };
            folder.Click += (_, _) => Shell("explorer.exe", $"/select,\"{s.FullPath}\"");
            actions.Children.Add(open); actions.Children.Add(folder);
            return (UIElement)Ui.Row(s.Category is "image" or "video" ? "photo" : "folder", s.SavedName,
                $"{s.DeviceName} · {Format.Bytes(s.Size)} · {s.FolderLabel} · {s.At.ToLocalTime():HH:mm}", actions);
        })));
    }

    private void RenderFolders()
    {
        FolderList.Children.Clear();
        var folders = App.Runtime.Config.Transfers.Folders;
        FolderList.Children.Add(Ui.List(Categories.Select(c =>
        {
            var template = folders.GetValueOrDefault(c.Key) ?? "";
            string resolved;
            try { resolved = NamingTemplate.RenderFolder(template, new NamingContext(DateTimeOffset.Now, "Telefon", "", c.Key)); }
            catch (Exception) { resolved = "geçersiz yol"; }
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var change = new Button { Content = "Değiştir" };
            change.Click += async (_, _) => await EditFolderAsync(c.Key, c.Label, template);
            var open = Ui.IconButton("", $"{c.Label} klasörünü aç", (_, _) =>
            {
                Directory.CreateDirectory(resolved);
                Shell("explorer.exe", $"\"{resolved}\"");
            });
            actions.Children.Add(open); actions.Children.Add(change);
            return (UIElement)Ui.Row(c.Icon, c.Label, $"{template}  →  {resolved}", actions);
        })));
    }

    private async Task EditFolderAsync(string key, string label, string current)
    {
        var box = new TextBox { Header = $"{label} için klasör şablonu", Text = current, MinWidth = 460 };
        var browse = new Button { Content = "Klasör seç…" };
        browse.Click += async (_, _) =>
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current!.MainHwnd);
            if (await picker.PickSingleFolderAsync() is { } f) box.Text = f.Path;
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(box); panel.Children.Add(browse);
        panel.Children.Add(Ui.Label("Tarihe göre alt klasör için sona \\{yyyy}\\{MM} ekleyebilirsiniz."));
        var d = new ContentDialog { XamlRoot = XamlRoot, Title = "Hedef klasör", Content = panel, PrimaryButtonText = "Kaydet", CloseButtonText = "Vazgeç", DefaultButton = ContentDialogButton.Primary };
        if (await d.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(box.Text)) return;
        App.Runtime.ConfigStore.Update(c => c.Transfers.Folders[key] = box.Text.Trim());
        RenderFolders();
    }

    private void OnTemplateChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        try
        {
            NamePreview.Text = NamingTemplate.RenderName(NameTemplate.Text,
                new NamingContext(new DateTimeOffset(2026, 12, 1, 9, 30, 12, TimeSpan.FromHours(3)), "Pixel 9", "IMG_20261201_093012.jpg", "image"));
            SaveTemplate.IsEnabled = !string.IsNullOrWhiteSpace(NameTemplate.Text) && NameTemplate.Text != App.Runtime.Config.Transfers.NameTemplate;
        }
        catch (FormatException) { NamePreview.Text = "geçersiz tarih biçimi"; SaveTemplate.IsEnabled = false; }
    }

    private void OnSaveTemplate(object sender, RoutedEventArgs e)
    {
        App.Runtime.ConfigStore.Update(c => c.Transfers.NameTemplate = NameTemplate.Text.Trim());
        UpdatePreview();
    }

    private void OnResetTemplate(object sender, RoutedEventArgs e) => NameTemplate.Text = new TransferSettings().NameTemplate;

    private void OnMotwToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Runtime.ConfigStore.Update(c => c.Transfers.MarkOfTheWeb = MotwToggle.IsOn);
    }

    private static void Shell(string file, string? args)
    {
        try { Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true })?.Dispose(); }
        catch (Exception) { }
    }
}
