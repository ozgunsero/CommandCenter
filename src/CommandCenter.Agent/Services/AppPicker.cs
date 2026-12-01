using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Host.Desktop;
using CommandCenter.Core.Config;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace CommandCenter.Agent.Services;

/// <summary>
/// Yüklü uygulama ve oyun seçici: Windows "Tüm uygulamalar" (Store dahil), Steam ve Epic taranır;
/// kullanıcı aramayla süzüp birden çok öğeyi tek seferde ekler.
/// </summary>
public static class AppPicker
{
    private static IReadOnlyList<InstalledApp>? _cache;
    private static DateTimeOffset _cachedAt;

    public static async Task<IReadOnlyList<AppEntry>> ShowAsync(XamlRoot root, IReadOnlyList<AppEntry> existing)
    {
        var existingKeys = new HashSet<string>(existing.Select(KeyOf), StringComparer.OrdinalIgnoreCase);
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new Dictionary<string, (ListViewItem Item, InstalledApp App)>();
        IReadOnlyList<InstalledApp> all = [];

        var search = new TextBox { PlaceholderText = "Ara: uygulama ya da oyun adı", MinWidth = 320 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(search, "Uygulama ara");
        var filters = new RadioButtons { MaxColumns = 4, SelectedIndex = 0 };
        foreach (var f in new[] { "Tümü", "Oyunlar", "Uygulamalar", "Microsoft Store" }) filters.Items.Add(f);
        var count = new TextBlock { Style = (Style)Application.Current.Resources["LabelStyle"], VerticalAlignment = VerticalAlignment.Center };
        var progress = new ProgressRing { IsActive = true, Width = 28, Height = 28, Margin = new Thickness(0, 40, 0, 40) };
        var list = new ListView { SelectionMode = ListViewSelectionMode.Multiple, Height = 420, Visibility = Visibility.Collapsed };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(list, "Bulunan uygulamalar");

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(search);
        Grid.SetColumn(count, 1); header.Children.Add(count);

        var panel = new StackPanel { Spacing = 10, MinWidth = 640 };
        panel.Children.Add(header);
        panel.Children.Add(filters);
        panel.Children.Add(progress);
        panel.Children.Add(list);
        panel.Children.Add(Ui.Label("Uygulamalar Windows 'Tüm uygulamalar' listesinden (Microsoft Store dahil), oyunlar Steam ve Epic kütüphanelerinden okunur. Listede olmayan bir program için 'Dosyadan ekle'yi kullanın."));

        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = "Uygulama ve oyun ekle", Content = panel,
            PrimaryButtonText = "Ekle", CloseButtonText = "Vazgeç", DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 860.0;

        void UpdateButton()
        {
            dialog.PrimaryButtonText = selected.Count == 0 ? "Ekle" : $"Ekle ({selected.Count})";
            dialog.IsPrimaryButtonEnabled = selected.Count > 0;
        }

        void ApplyFilter()
        {
            var q = search.Text.Trim();
            var mode = filters.SelectedIndex;
            var shown = 0;
            list.SelectionChanged -= OnSelection;
            list.Items.Clear();
            foreach (var a in all)
            {
                if (q.Length > 0 && !a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)) continue;
                if (mode == 1 && !a.IsGame) continue;
                if (mode == 2 && (a.IsGame || a.Source == "store")) continue;
                if (mode == 3 && a.Source != "store") continue;
                var (item, _) = rows[a.Key];
                list.Items.Add(item);
                if (selected.Contains(a.Key)) list.SelectedItems.Add(item);
                shown++;
            }
            list.SelectionChanged += OnSelection;
            count.Text = $"{shown} / {all.Count}";
        }

        void OnSelection(object? s, SelectionChangedEventArgs e)
        {
            foreach (ListViewItem i in e.AddedItems) selected.Add((string)i.Tag);
            foreach (ListViewItem i in e.RemovedItems) selected.Remove((string)i.Tag);
            UpdateButton();
        }

        search.TextChanged += (_, _) => ApplyFilter();
        filters.SelectionChanged += (_, _) => ApplyFilter();

        dialog.Opened += async (_, _) =>
        {
            if (_cache is null || DateTimeOffset.UtcNow - _cachedAt > TimeSpan.FromMinutes(5))
            {
                try { _cache = await InstalledApps.ScanAsync(); _cachedAt = DateTimeOffset.UtcNow; }
                catch (Exception ex) { panel.Children.Insert(2, Ui.Body("Tarama başarısız: " + ex.Message)); _cache = []; }
            }
            all = _cache;
            foreach (var a in all) rows[a.Key] = (MakeRow(a, existingKeys.Contains(a.Key)), a);
            progress.Visibility = Visibility.Collapsed;
            list.Visibility = Visibility.Visible;
            ApplyFilter();
            search.Focus(FocusState.Programmatic);
            _ = LoadIconsAsync(rows.Values.Select(r => (r.Item, r.App)).ToList(), dialog);
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return [];

        // Benzersiz kimlik ver ve seçilenleri döndür
        var used = new HashSet<string>(existing.Select(e => e.Id));
        var result = new List<AppEntry>();
        foreach (var a in all.Where(a => selected.Contains(a.Key)))
        {
            var e = a.Entry;
            var id = e.Id;
            for (var i = 2; used.Contains(id); i++) id = $"{e.Id}-{i}";
            used.Add(id);
            result.Add(new AppEntry { Id = id, Name = e.Name, Kind = e.Kind, Target = e.Target, IconSource = e.IconSource, Pinned = true });
        }
        return result;
    }

    /// <summary>Eklenmiş bir kaydı taramadaki anahtarla eşleştirir (tekrar eklemeyi önler).</summary>
    public static string KeyOf(AppEntry e) => e.Kind switch
    {
        "shell" or "uwp" => "shell:" + e.Target,
        "url" when e.Target.StartsWith("steam://rungameid/", StringComparison.OrdinalIgnoreCase) => "steam:" + e.Target["steam://rungameid/".Length..],
        _ => e.Kind + ":" + e.Target,
    };

    private static ListViewItem MakeRow(InstalledApp a, bool added)
    {
        var g = new Grid { ColumnSpacing = 12, MinHeight = 44, Padding = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Image { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        var fallback = new BrandIcon { Icon = a.IsGame ? "media" : "apps", Size = 22, VerticalAlignment = VerticalAlignment.Center };
        var iconHost = new Grid(); iconHost.Children.Add(fallback); iconHost.Children.Add(icon);
        g.Children.Add(iconHost);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = a.IsGame && a.Source == "app" ? "Oyun" : a.SourceLabel + (a.IsGame ? " · oyun" : ""), Style = (Style)Application.Current.Resources["LabelStyle"] });
        Grid.SetColumn(text, 1); g.Children.Add(text);
        if (added)
        {
            var badge = new StatusBadge(); badge.Set("ok", "Eklendi");
            Grid.SetColumn(badge, 2); g.Children.Add(badge);
        }
        var item = new ListViewItem { Content = g, Tag = a.Key, IsEnabled = !added };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, $"{a.Name}, {a.SourceLabel}" + (added ? ", zaten eklendi" : ""));
        return item;
    }

    /// <summary>Simgeler arka planda üretilir (AppCatalog önbelleği), liste beklemeden açılır.</summary>
    private static async Task LoadIconsAsync(List<(ListViewItem Item, InstalledApp App)> rows, ContentDialog dialog)
    {
        var catalog = App.Runtime.Catalog;
        foreach (var batch in rows.Chunk(16))
        {
            if (dialog.XamlRoot is null) return;
            var paths = await Task.Run(() => batch.Select(r => catalog.IconFileFor(r.App.Entry)).ToList());
            for (var i = 0; i < batch.Length; i++)
            {
                if (paths[i] is not { } p) continue;
                if (batch[i].Item.Content is Grid g && g.Children[0] is Grid host && host.Children[1] is Image img)
                    img.Source = new BitmapImage(new Uri(p));
            }
        }
    }
}
