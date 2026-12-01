using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Alerts;
using CommandCenter.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CommandCenter.Agent.Pages;

public sealed partial class AlertsPage : Page
{
    public AlertsPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        App.Runtime.AlertOccurred += OnAlert;
        Render();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => App.Runtime.AlertOccurred -= OnAlert;

    private void OnAlert(AlertEvent _) => DispatcherQueue.TryEnqueue(Render);

    private void Render()
    {
        ActiveList.Children.Clear();
        var active = App.Runtime.Alerts.Active;
        if (active.Count == 0)
        {
            var ok = new StatusBadge();
            ok.Set("ok", "Tüm değerler sınırların içinde");
            ActiveList.Children.Add(ok);
        }
        else
        {
            ActiveList.Children.Add(Ui.List(active.Select(a =>
            {
                var b = new StatusBadge();
                b.Set(a.Severity == "critical" ? "critical" : "warn", a.Severity == "critical" ? "Kritik" : "Uyarı");
                return (UIElement)Ui.Row("alert", $"{Format.MetricName(a.Metric)}: {Format.Metric(a.Metric, a.Value)}",
                    $"Sınır {Format.Metric(a.Metric, a.Threshold)} · {DateTimeOffset.FromUnixTimeMilliseconds(a.Since).ToLocalTime():HH:mm:ss}'den beri", b);
            })));
        }

        RuleList.Children.Clear();
        var rules = App.Runtime.Config.AlertRules;
        if (rules.Count == 0) { RuleList.Children.Add(Ui.Label("Kural yok.")); return; }
        var current = Core.Alerts.MetricPaths.Flatten(App.Runtime.Telemetry.Latest);
        RuleList.Children.Add(Ui.List(rules.Select(r =>
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var toggle = new ToggleSwitch { IsOn = r.Enabled, OnContent = "Açık", OffContent = "Kapalı", MinWidth = 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, $"{Format.MetricName(r.Metric)} kuralı etkin");
            toggle.Toggled += (_, _) => Save(r with { Enabled = toggle.IsOn });
            actions.Children.Add(toggle);
            actions.Children.Add(Ui.IconButton("", "Kuralı düzenle", async (_, _) => await EditAsync(r)));
            actions.Children.Add(Ui.IconButton("", "Kuralı sil", async (_, _) =>
            {
                if (await Ui.ConfirmAsync(XamlRoot, "Kural silinsin mi?", $"{Describe(r)}", "Sil"))
                {
                    App.Runtime.ConfigStore.Update(c => c.AlertRules.RemoveAll(x => x.RuleId == r.RuleId));
                    Render();
                }
            }));
            var now = current.TryGetValue(r.Metric, out var v) && v is not null ? $"şu an {Format.Metric(r.Metric, v.Value)}" : "değer okunamıyor";
            return (UIElement)Ui.Row(r.Severity == "critical" ? "alert" : "temperature", Describe(r),
                $"{(r.Severity == "critical" ? "Kritik" : "Uyarı")} · {r.ForMs / 1000.0:0.#} sn sürerse · {(r.ClearBelow is { } cb ? $"{Format.Metric(r.Metric, cb)} altına inince kapanır" : "sınırın altına inince kapanır")} · {now}", actions);
        })));
    }

    private static string Describe(AlertRule r) => $"{Format.MetricName(r.Metric)} {r.Op} {Format.Metric(r.Metric, r.Value)}";

    private void Save(AlertRule rule)
    {
        AlertEngine.Validate(rule);
        App.Runtime.ConfigStore.Update(c =>
        {
            var i = c.AlertRules.FindIndex(x => x.RuleId == rule.RuleId);
            if (i >= 0) c.AlertRules[i] = rule; else c.AlertRules.Add(rule);
        });
        Render();
    }

    private async void OnAddClick(object sender, RoutedEventArgs e) =>
        await EditAsync(new AlertRule { RuleId = "r" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 1_000_000, Metric = "cpu.temp", Op = ">", Value = 85, ForMs = 10000, ClearBelow = 80 }, isNew: true);

    private async Task EditAsync(AlertRule r, bool isNew = false)
    {
        var metrics = Format.AlertMetrics;
        var metric = new ComboBox { Header = "Ölçüm", ItemsSource = metrics.Select(m => m.Label).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(metrics, m => m.Path == r.Metric)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var op = new ComboBox { Header = "Koşul", ItemsSource = new[] { "üstünde (>)", "altında (<)" }, SelectedIndex = r.Op.StartsWith('<') ? 1 : 0 };
        var value = new NumberBox { Header = "Sınır", Value = r.Value, Minimum = 0, Maximum = 200, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var clear = new NumberBox { Header = "Kapanma değeri (histerezis)", Value = r.ClearBelow ?? double.NaN, Minimum = 0, Maximum = 200, PlaceholderText = "boş: sınırla aynı", SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var duration = new NumberBox { Header = "Süre (saniye)", Value = r.ForMs / 1000.0, Minimum = 0, Maximum = 3600, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var severity = new ComboBox { Header = "Önem", ItemsSource = new[] { "Uyarı (turuncu)", "Kritik (koyu turuncu)" }, SelectedIndex = r.Severity == "critical" ? 1 : 0 };
        var error = new TextBlock { Foreground = ThemeBrushes.Get(this, "StatusCriticalBrush"), TextWrapping = TextWrapping.Wrap };

        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12, MinWidth = 440 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Place(FrameworkElement el, int row, int col, int span = 1) { Grid.SetRow(el, row); Grid.SetColumn(el, col); Grid.SetColumnSpan(el, span); grid.Children.Add(el); }
        Place(metric, 0, 0, 2); Place(op, 1, 0); Place(value, 1, 1); Place(clear, 2, 0); Place(duration, 2, 1); Place(severity, 3, 0); Place(error, 3, 1);

        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = isNew ? "Yeni eşik kuralı" : "Kuralı düzenle", Content = grid,
            PrimaryButtonText = "Kaydet", CloseButtonText = "Vazgeç", DefaultButton = ContentDialogButton.Primary,
        };
        AlertRule? result = null;
        d.PrimaryButtonClick += (_, ev) =>
        {
            var above = op.SelectedIndex == 0;
            if (double.IsNaN(value.Value)) { error.Text = "Sınır değeri girin."; ev.Cancel = true; return; }
            if (!double.IsNaN(clear.Value) && (above ? clear.Value > value.Value : clear.Value < value.Value))
            { error.Text = above ? "Kapanma değeri sınırdan küçük olmalı." : "Kapanma değeri sınırdan büyük olmalı."; ev.Cancel = true; return; }
            result = r with
            {
                Metric = metrics[Math.Max(0, metric.SelectedIndex)].Path,
                Op = above ? ">" : "<",
                Value = value.Value,
                ClearBelow = double.IsNaN(clear.Value) ? null : clear.Value,
                ForMs = (int)((double.IsNaN(duration.Value) ? 0 : duration.Value) * 1000),
                Severity = severity.SelectedIndex == 1 ? "critical" : "warn",
            };
            try { AlertEngine.Validate(result); }
            catch (ProtocolException ex) { error.Text = ex.Message; ev.Cancel = true; }
        };
        if (await d.ShowAsync() == ContentDialogResult.Primary && result is not null) Save(result);
    }
}
