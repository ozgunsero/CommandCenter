using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Config;
using CommandCenter.Core.Macros;
using CommandCenter.Core.Transfers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;

namespace CommandCenter.Agent.Pages;

public sealed partial class AppsPage : Page
{
    private static readonly (string Type, string Label)[] StepTypes =
    [
        ("launch", "Uygulama aç"), ("focus", "Uygulamayı öne getir"), ("keys", "Kısayol tuşu"), ("text", "Metin yaz"),
        ("media", "Medya tuşu"), ("audio", "Ses düzeyi"), ("wait", "Bekle"), ("open_url", "Web adresi aç"),
        ("open_folder", "Klasör aç"), ("command", "Komut çalıştır (gelişmiş)"),
    ];

    /// <summary>Makro kartı renkleri (temadan bağımsız sabit tonlar; telefon da aynısını kullanır).</summary>
    private static readonly (string Role, string Label)[] ColorRoles = MacroColors.Roles;

    private bool _loading;

    public AppsPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e) => Render();

    private static AgentConfig Cfg => App.Runtime.Config;

    private void Render()
    {
        _loading = true;
        StartMenuToggle.IsOn = Cfg.IncludeStartMenu;
        _loading = false;
        StartMenuInfo.Text = Cfg.IncludeStartMenu
            ? $"Telefon {App.Runtime.Catalog.All().Count - Cfg.Apps.Count} Başlat menüsü kısayolunu da görür (sabitlenmemiş olarak)."
            : "Telefon yalnızca sabitlenmiş uygulamaları görür.";

        AppList.Children.Clear();
        if (Cfg.Apps.Count == 0) AppList.Children.Add(Ui.Label("Sabitlenmiş uygulama yok. Telefonda en üstte görünmesini istediğiniz uygulamaları ekleyin."));
        else AppList.Children.Add(Ui.List(Cfg.Apps.Select(a => (UIElement)AppRow(a))));

        MacroList.Children.Clear();
        if (Cfg.Macros.Count == 0) MacroList.Children.Add(Ui.Label("Makro yok. Sık yaptığınız çok adımlı işleri tek dokunuşa indirin (örn. 'Toplantı modu': ses %30, Teams'i aç)."));
        else MacroList.Children.Add(Ui.List(Cfg.Macros.Select(m => (UIElement)MacroRow(m))));
    }

    // ── Uygulamalar ───────────────────────────────────────────────────
    private Grid AppRow(AppEntry a)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.IconButton("", $"{a.Name} uygulamasını bu PC'de dene", async (_, _) =>
        {
            try { await App.Runtime.Desktop.LaunchAsync(a, null, default); }
            catch (Exception ex) { await Ui.InfoAsync(XamlRoot, "Başlatılamadı", ex.Message); }
        }));
        actions.Children.Add(Ui.IconButton("", $"{a.Name} düzenle", async (_, _) => await EditAppAsync(a)));
        actions.Children.Add(Ui.IconButton("", $"{a.Name} kaldır", async (_, _) =>
        {
            if (Cfg.Macros.Any(m => m.Steps.Any(s => s.AppId == a.Id)) &&
                !await Ui.ConfirmAsync(XamlRoot, "Uygulama makrolarda kullanılıyor", "Bu uygulamayı kullanan makro adımları çalışmaz hale gelir. Yine de kaldırılsın mı?", "Kaldır"))
                return;
            App.Runtime.ConfigStore.Update(c => c.Apps.RemoveAll(x => x.Id == a.Id));
            Render();
        }));
        var kind = a.Kind switch
        {
            "url" when a.Target.StartsWith("steam://", StringComparison.OrdinalIgnoreCase) => "Steam oyunu",
            "url" when a.Target.StartsWith("com.epicgames", StringComparison.OrdinalIgnoreCase) => "Epic Games oyunu",
            "url" => "Web adresi",
            "uwp" or "shell" when a.Target.Contains('!') => "Microsoft Store",
            "uwp" or "shell" => "Uygulama (Başlat menüsü)",
            "lnk" => "Kısayol",
            _ => "Uygulama",
        };
        var profiles = a.ArgsProfiles.Count > 0 ? $" · {a.ArgsProfiles.Count} argüman profili" : "";
        var target = a.Kind is "shell" or "uwp" || a.Target.StartsWith("com.epicgames", StringComparison.OrdinalIgnoreCase) ? "" : $" · {a.Target}";
        var row = Ui.Row(null, a.Name, $"{kind}{target}{profiles}", actions);
        // Gerçek uygulama simgesi (yoksa marka ikonu)
        var iconPath = App.Runtime.Catalog.IconFileFor(a);
        FrameworkElement icon = iconPath is not null
            ? new Image { Width = 24, Height = 24, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(iconPath)), VerticalAlignment = VerticalAlignment.Center }
            : new BrandIcon { Icon = a.Kind == "url" && !a.Target.StartsWith("http") ? "media" : a.Kind == "url" ? "globe" : "apps", Size = 20, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(icon);
        return row;
    }

    private async void OnAddAppClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder, ViewMode = PickerViewMode.List };
        picker.FileTypeFilter.Add(".exe");
        picker.FileTypeFilter.Add(".lnk");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current!.MainHwnd);
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        var entry = new AppEntry
        {
            Id = MakeId(Path.GetFileNameWithoutExtension(file.Name), Cfg.Apps.Select(x => x.Id)),
            Name = Path.GetFileNameWithoutExtension(file.Name),
            Kind = file.FileType.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ? "lnk" : "exe",
            Target = file.Path,
        };
        await EditAppAsync(entry, isNew: true);
    }

    private async void OnPickAppsClick(object sender, RoutedEventArgs e)
    {
        var picked = await AppPicker.ShowAsync(XamlRoot, Cfg.Apps);
        if (picked.Count == 0) return;
        App.Runtime.ConfigStore.Update(c => c.Apps.AddRange(picked));
        Render();
    }

    private async void OnAddUrlClick(object sender, RoutedEventArgs e) =>
        await EditAppAsync(new AppEntry { Id = MakeId("web", Cfg.Apps.Select(x => x.Id)), Name = "", Kind = "url", Target = "https://" }, isNew: true);

    private async Task EditAppAsync(AppEntry a, bool isNew = false)
    {
        var name = new TextBox { Header = "Telefonda görünen ad", Text = a.Name };
        var target = new TextBox { Header = a.Kind == "url" ? "Adres" : "Yol", Text = a.Target, IsReadOnly = a.Kind != "url" || !a.Target.StartsWith("http", StringComparison.OrdinalIgnoreCase) };
        var args = new TextBox { Header = "Varsayılan argümanlar (isteğe bağlı)", Text = a.DefaultArgs ?? "", Visibility = a.Kind == "exe" ? Visibility.Visible : Visibility.Collapsed };
        var profiles = new TextBox
        {
            Header = "Argüman profilleri — her satır: ad = argümanlar",
            Text = string.Join("\r", a.ArgsProfiles.Select(kv => $"{kv.Key} = {kv.Value}")),
            AcceptsReturn = true, MinHeight = 80, TextWrapping = TextWrapping.Wrap,
            Visibility = a.Kind == "exe" ? Visibility.Visible : Visibility.Collapsed,
        };
        var error = new TextBlock { Foreground = ThemeBrushes.Get(this, "StatusCriticalBrush"), TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
        panel.Children.Add(name); panel.Children.Add(target); panel.Children.Add(args); panel.Children.Add(profiles);
        panel.Children.Add(Ui.Label("Telefon yalnızca profil adını seçebilir; argüman metnini gönderemez."));
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = isNew ? "Uygulama ekle" : "Uygulamayı düzenle", Content = panel,
            PrimaryButtonText = "Kaydet", CloseButtonText = "Vazgeç", DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, ev) =>
        {
            error.Text = "";
            if (string.IsNullOrWhiteSpace(name.Text)) { error.Text = "Ad boş olamaz."; ev.Cancel = true; return; }
            if (a.Kind == "url" && target.Text.StartsWith("http", StringComparison.OrdinalIgnoreCase) && (!Uri.TryCreate(target.Text, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")))
            { error.Text = "Geçerli bir http(s) adresi girin."; ev.Cancel = true; }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var parsed = profiles.Text.Split('\r', '\n').Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim().Length > 0)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());
        App.Runtime.ConfigStore.Update(c =>
        {
            c.Apps.RemoveAll(x => x.Id == a.Id);
            c.Apps.Add(new AppEntry
            {
                Id = a.Id, Name = name.Text.Trim(), Kind = a.Kind, Target = target.Text.Trim(), WorkingDir = a.WorkingDir, IconSource = a.IconSource,
                DefaultArgs = string.IsNullOrWhiteSpace(args.Text) ? null : args.Text.Trim(), ArgsProfiles = parsed, Pinned = true,
            });
        });
        Render();
    }

    private void OnStartMenuToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Runtime.ConfigStore.Update(c => c.IncludeStartMenu = StartMenuToggle.IsOn);
        if (StartMenuToggle.IsOn) App.Runtime.Catalog.Rescan();
        Render();
    }

    private static string MakeId(string name, IEnumerable<string> existing)
    {
        var baseId = FileNameSanitizer.Slug(name.ToLowerInvariant(), 20);
        var set = existing.ToHashSet();
        var id = baseId;
        for (var i = 2; set.Contains(id); i++) id = $"{baseId}-{i}";
        return id;
    }

    // ── Makrolar ──────────────────────────────────────────────────────
    /// <summary>Renk seçicide: renk dairesi + ad (renk yalnızca renkle anlatılmasın diye ad da yazılı).</summary>
    private FrameworkElement ColorItem(string role, string label)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var c = MacroColors.Of(role, ActualTheme == ElementTheme.Dark);
        sp.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center,
            Fill = c is { } col ? new SolidColorBrush(col) : null,
            Stroke = (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"], StrokeThickness = c is null ? 1.5 : 0,
        });
        sp.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(sp, label);
        return sp;
    }

    private Grid MacroRow(MacroDef m)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var run = new Button { Content = "Dene" };
        run.Click += (_, _) =>
        {
            try
            {
                App.Runtime.Macros.Start(m.Id, _ => { },
                    d => DispatcherQueue.TryEnqueue(async () => { if (!d.Ok) await Ui.InfoAsync(XamlRoot, "Makro hata verdi", d.Error ?? ""); }), default);
            }
            catch (Exception ex) { _ = Ui.InfoAsync(XamlRoot, "Makro çalıştırılamadı", ex.Message); }
        };
        actions.Children.Add(run);
        actions.Children.Add(Ui.IconButton("", $"{m.Name} düzenle", async (_, _) => await EditMacroAsync(m)));
        actions.Children.Add(Ui.IconButton("", $"{m.Name} sil", async (_, _) =>
        {
            if (await Ui.ConfirmAsync(XamlRoot, $"'{m.Name}' silinsin mi?", "Makro telefonlardan da kaldırılır.", "Sil"))
            {
                App.Runtime.ConfigStore.Update(c => c.Macros.RemoveAll(x => x.Id == m.Id));
                Render();
            }
        }));
        var cmd = m.Steps.Any(s => s.Type == "command") ? " · komut adımı içerir" : "";
        // Kartın rengi telefondaki gibi burada da görünsün: renkli şerit + simge.
        var tone = MacroColors.Of(m.ColorRole, ActualTheme == ElementTheme.Dark);
        var lead = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        lead.Children.Add(new Border
        {
            Width = 4, Height = 28, CornerRadius = new CornerRadius(2),
            Background = tone is { } t ? new SolidColorBrush(t) : (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"],
        });
        lead.Children.Add(new BrandIcon { Icon = "macro", Size = 20, VerticalAlignment = VerticalAlignment.Center });
        return Ui.RowWithLead(lead, m.Name, $"{m.Steps.Count} adım: {string.Join(" → ", m.Steps.Take(4).Select(Describe))}{(m.Steps.Count > 4 ? " …" : "")}{cmd} · {ColorRoles.FirstOrDefault(c => c.Role == m.ColorRole).Label ?? "Nötr"}", actions);
    }

    private static string Describe(MacroStep s) => s.Type switch
    {
        "launch" => $"{Cfg.Apps.FirstOrDefault(a => a.Id == s.AppId)?.Name ?? s.AppId} aç",
        "focus" => $"{Cfg.Apps.FirstOrDefault(a => a.Id == s.AppId)?.Name ?? s.AppId} öne getir",
        "keys" => s.Keys ?? "",
        "text" => "metin yaz",
        "media" => s.Key switch { "next" => "sonraki", "prev" => "önceki", "stop" => "durdur", _ => "oynat/duraklat" },
        "audio" => $"ses %{s.Volume}",
        "wait" => $"{s.Ms} ms bekle",
        "open_url" => "web adresi aç",
        "open_folder" => "klasör aç",
        "command" => $"komut: {Path.GetFileName(s.Exe)}",
        _ => s.Type,
    };

    /// <summary>Snapshot modu: ilk makronun düzenleme penceresini açar (kapatılmayı beklemez).</summary>
    internal void OpenFirstMacroEditorForSnapshot() { if (Cfg.Macros.FirstOrDefault() is { } m) _ = EditMacroAsync(m); }

    private async void OnAddMacroClick(object sender, RoutedEventArgs e) =>
        await EditMacroAsync(new MacroDef { Id = MakeId("makro", Cfg.Macros.Select(x => x.Id)), Name = "", ColorRole = "active" }, isNew: true);

    private async Task EditMacroAsync(MacroDef source, bool isNew = false)
    {
        var steps = source.Steps.Select(Clone).ToList();
        var name = new TextBox { Header = "Kart adı", Text = source.Name, PlaceholderText = "örn. Toplantı modu" };
        var color = new ComboBox { Header = "Kart rengi", MinWidth = 160 };
        foreach (var (role, label) in ColorRoles) color.Items.Add(ColorItem(role, label));
        color.SelectedIndex = Math.Max(0, Array.FindIndex(ColorRoles, c => c.Role == source.ColorRole));
        var stepsPanel = new StackPanel { Spacing = 8 };
        var error = new TextBlock { Foreground = ThemeBrushes.Get(this, "StatusCriticalBrush"), TextWrapping = TextWrapping.Wrap };

        void RenderSteps()
        {
            stepsPanel.Children.Clear();
            if (steps.Count == 0) stepsPanel.Children.Add(Ui.Label("Adım yok."));
            for (var i = 0; i < steps.Count; i++) stepsPanel.Children.Add(StepEditor(steps, i, RenderSteps));
        }
        RenderSteps();

        var add = new DropDownButton { Content = "Adım ekle" };
        var flyout = new MenuFlyout();
        foreach (var (type, label) in StepTypes)
        {
            if (type == "command" && !Cfg.AllowCommandSteps) continue;
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => { steps.Add(new MacroStep { Type = type, Ms = type == "wait" ? 500 : null, Key = type == "media" ? "play_pause" : null, Volume = type == "audio" ? 30 : null }); RenderSteps(); };
            flyout.Items.Add(item);
        }
        add.Flyout = flyout;

        // Sağda dikey kaydırma çubuğu için boşluk; genişlik iletişim kutusunun içine sığacak şekilde sabit.
        var panel = new StackPanel { Spacing = 12, Width = 640, Padding = new Thickness(0, 0, 16, 0) };
        panel.Children.Add(name); panel.Children.Add(color);
        panel.Children.Add(new TextBlock { Text = "Adımlar (sırayla çalışır)", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(stepsPanel);
        panel.Children.Add(add);
        if (!Cfg.AllowCommandSteps) panel.Children.Add(Ui.Label("Komut adımları güvenlik nedeniyle kapalı; Ayarlar → Güvenlik'ten açılabilir."));
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = isNew ? "Yeni makro" : "Makroyu düzenle", Content = new ScrollViewer { Content = panel, MaxHeight = 560, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            PrimaryButtonText = "Kaydet", CloseButtonText = "Vazgeç", DefaultButton = ContentDialogButton.Primary,
        };
        // Varsayılan en çok 548 px; adım satırları (tür, değer, düğmeler) sığmıyor ve sağdaki düğmeler taşıyordu.
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;
        dialog.PrimaryButtonClick += (_, ev) =>
        {
            error.Text = Validate(name.Text, steps) ?? "";
            if (error.Text.Length > 0) ev.Cancel = true;
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        App.Runtime.ConfigStore.Update(c =>
        {
            var idx = c.Macros.FindIndex(x => x.Id == source.Id);
            var def = new MacroDef { Id = source.Id, Name = name.Text.Trim(), Icon = source.Icon, ColorRole = ColorRoles[Math.Max(0, color.SelectedIndex)].Role, Steps = steps };
            if (idx >= 0) c.Macros[idx] = def; else c.Macros.Add(def);
        });
        Render();
    }

    private static string? Validate(string name, List<MacroStep> steps)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Kart adı boş olamaz.";
        if (steps.Count == 0) return "En az bir adım ekleyin.";
        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            string? problem = s.Type switch
            {
                "launch" or "focus" when string.IsNullOrEmpty(s.AppId) => "uygulama seçin",
                "keys" when string.IsNullOrWhiteSpace(s.Keys) => "kısayol girin (örn. ctrl+shift+m)",
                "text" when string.IsNullOrEmpty(s.Text) => "metin girin",
                "open_url" when !Uri.TryCreate(s.Url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") => "geçerli http(s) adresi girin",
                "open_folder" when string.IsNullOrWhiteSpace(s.Path) => "klasör yolu girin",
                "command" when string.IsNullOrWhiteSpace(s.Exe) => "program yolu girin",
                _ => null,
            };
            if (problem is null && s.Type == "keys")
            {
                try { foreach (var combo in s.Keys!.Split(' ', StringSplitOptions.RemoveEmptyEntries)) foreach (var k in combo.Split('+')) _ = KeyCheck(k); }
                catch (InvalidOperationException ex) { problem = ex.Message; }
            }
            if (problem is not null) return $"{i + 1}. adım: {problem}.";
        }
        return null;
    }

    private static bool KeyCheck(string k)
    {
        // Host'taki ayrıştırıcıyla aynı kurallar (Desktop.KeyCodes) — burada yalnızca biçim denetlenir.
        var known = new[] { "ctrl", "control", "shift", "alt", "win", "enter", "esc", "escape", "tab", "space", "backspace", "delete", "del", "insert", "home", "end", "pageup", "pagedown", "up", "down", "left", "right", "printscreen", "volup", "voldown", "mute" };
        k = k.Trim().ToLowerInvariant();
        if (known.Contains(k) || (k.Length == 1 && char.IsAsciiLetterOrDigit(k[0])) || (k.Length is 2 or 3 && k[0] == 'f' && int.TryParse(k[1..], out var f) && f is >= 1 and <= 24)) return true;
        throw new InvalidOperationException($"bilinmeyen tuş '{k}'");
    }

    private Grid StepEditor(List<MacroStep> steps, int index, Action rerender)
    {
        var s = steps[index];
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // Düğme sütunu sabit: ilk satırda "yukarı" olmasa da değer kutuları hizalı kalsın.
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

        g.Children.Add(new TextBlock { Text = $"{index + 1}.", VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["LabelStyle"] });
        var type = new TextBlock { Text = StepTypes.First(t => t.Type == s.Type).Label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(type, 1); g.Children.Add(type);

        FrameworkElement editor = s.Type switch
        {
            "launch" or "focus" => AppCombo(s),
            "keys" => Text(s.Keys, "ctrl+shift+m  ya da  win+d", v => s.Keys = v),
            "text" => Text(s.Text, "yazılacak metin", v => s.Text = v),
            "media" => Combo(["play_pause", "next", "prev", "stop"], ["Oynat/Duraklat", "Sonraki", "Önceki", "Durdur"], s.Key, v => s.Key = v),
            "audio" => Number(s.Volume ?? 30, 0, 100, "%", v => s.Volume = v),
            "wait" => Number(s.Ms ?? 500, 0, 60000, "ms", v => s.Ms = v),
            "open_url" => Text(s.Url, "https://…", v => s.Url = v),
            "open_folder" => Text(s.Path, @"%USERPROFILE%\Downloads", v => s.Path = v),
            "command" => Text(s.Exe, "program.exe", v => s.Exe = v),
            _ => new TextBlock(),
        };
        Grid.SetColumn(editor, 2); g.Children.Add(editor);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        if (index > 0) tools.Children.Add(Ui.IconButton("", "Yukarı taşı", (_, _) => { (steps[index - 1], steps[index]) = (steps[index], steps[index - 1]); rerender(); }));
        tools.Children.Add(Ui.IconButton("", "Adımı sil", (_, _) => { steps.RemoveAt(index); rerender(); }));
        Grid.SetColumn(tools, 3); g.Children.Add(tools);
        return g;

        static TextBox Text(string? value, string placeholder, Action<string> set)
        {
            var t = new TextBox { Text = value ?? "", PlaceholderText = placeholder };
            t.TextChanged += (_, _) => set(t.Text);
            return t;
        }
        static NumberBox Number(int value, int min, int max, string unit, Action<int> set)
        {
            var n = new NumberBox { Value = value, Minimum = min, Maximum = max, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, PlaceholderText = unit };
            n.ValueChanged += (_, _) => { if (!double.IsNaN(n.Value)) set((int)n.Value); };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(n, unit);
            return n;
        }
        static ComboBox Combo(string[] values, string[] labels, string? current, Action<string> set)
        {
            var c = new ComboBox { ItemsSource = labels, SelectedIndex = Math.Max(0, Array.IndexOf(values, current)), HorizontalAlignment = HorizontalAlignment.Stretch };
            c.SelectionChanged += (_, _) => set(values[Math.Max(0, c.SelectedIndex)]);
            return c;
        }
    }

    private static ComboBox AppCombo(MacroStep s)
    {
        var apps = Cfg.Apps;
        var c = new ComboBox
        {
            ItemsSource = apps.Select(a => a.Name).ToList(),
            SelectedIndex = apps.FindIndex(a => a.Id == s.AppId),
            PlaceholderText = apps.Count == 0 ? "Önce uygulama sabitleyin" : "Uygulama seçin",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        c.SelectionChanged += (_, _) => s.AppId = c.SelectedIndex >= 0 ? apps[c.SelectedIndex].Id : null;
        return c;
    }

    private static MacroStep Clone(MacroStep s) => new()
    {
        Type = s.Type, AppId = s.AppId, ArgsProfile = s.ArgsProfile, Keys = s.Keys, Text = s.Text, Key = s.Key,
        Volume = s.Volume, Muted = s.Muted, Ms = s.Ms, Url = s.Url, Path = s.Path, Exe = s.Exe, Args = s.Args,
    };
}
