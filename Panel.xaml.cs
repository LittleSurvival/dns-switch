using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace DnsSwitch;

public partial class Panel : Window
{
    readonly Action<string> tooltip;
    readonly EndpointEditor preferred, alternate;
    State state;
    Profile draft;
    bool ipv6, editing, busy, binding;
    public bool Busy => busy;
    static Brush Paint(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    public Panel(State initial, Action<string> setTooltip)
    {
        state = initial; draft = initial.Profile; tooltip = setTooltip;
        InitializeComponent();
        preferred = new(Fields, "首選 DNS"); alternate = new(Fields, "備用 DNS（選填）");
        Switch.Click += async (_, _) => await Commit(state.Profile, state.Owned.Length == 0 && !state.Pending, false);
        SettingsButton.Click += (_, _) => Edit();
        Dismiss.Click += (_, _) => { if (!busy) Hide(); };
        Back.Click += (_, _) => ShowHome();
        Tab4.Click += (_, _) => SelectFamily(false); Tab6.Click += (_, _) => SelectFamily(true);
        UseFamily.Click += (_, _) => Fields.IsEnabled = UseFamily.IsChecked == true;
        SaveButton.Click += async (_, _) => await SaveEditor();
        Deactivated += (_, _) => { if (!busy && !editing) Hide(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !busy) { if (editing) ShowHome(); else Hide(); e.Handled = true; } };
        ShowHome();
    }
    public void Open(bool settings = false)
    {
        if (busy) { Activate(); return; }
        ShowHome();
        if (settings) Edit();
        Place();
        Show(); Activate();
        Dispatcher.BeginInvoke(new Action(Place), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    void Message(string? message)
    {
        Notice.Text = message ?? ""; Notice.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        if (IsVisible) Place();
    }
    public void ShowHome()
    {
        editing = false;
        Home.Visibility = Visibility.Visible;
        SaveButton.Visibility = Editor.Visibility = Visibility.Collapsed;
        Message(null);
        var p = state.Profile;
        var active = state.Owned.Length > 0;
        var adapter = Adapters.List().FirstOrDefault(a => a.Id == p.Adapter);
        AdapterName.Text = adapter?.ToString() ?? "介面目前無法使用";
        var family = p.V4.Enabled ? p.V4 : p.V6;
        Primary.Text = family.Preferred.Address;
        Secondary.Text = string.IsNullOrWhiteSpace(family.Alternate.Address) ? "—" : family.Alternate.Address;
        bool different = false;
        if (active && !state.Pending)
        {
            try { different = state.Owned.Any(o => !WindowsDns.Read(o.Target).SequenceEqual(o.Applied)); }
            catch { different = true; }
        }
        string label = state.Pending ? "還原設定" : different ? "DNS 已在外部變更" : active ? "開啟 · 自訂 DNS" : "關閉 · 使用原有 DNS";
        Status.Text = label;
        ModeLabel.Text = state.Pending ? "RECOVERY" : different ? "CHECK DNS" : active ? "CUSTOM DNS" : "SYSTEM DNS";
        AutomationPropertiesSet(Switch, state.Pending ? "還原設定" : active ? "關閉 DNS 控制" : "開啟 DNS 控制");
        Track.Background = Paint(active ? "#7860B9" : "#5D586F");
        Thumb.HorizontalAlignment = active ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        SettingsButton.IsEnabled = !state.Pending;
        tooltip("DNS Switch · " + label);
        if (IsVisible) Place();
    }
    static void AutomationPropertiesSet(DependencyObject element, string value) =>
        System.Windows.Automation.AutomationProperties.SetName(element, value);
    public void Edit()
    {
        if (busy || state.Pending) return;
        editing = true; ipv6 = false; draft = state.Profile;
        var choices = Adapters.List();
        AdapterBox.ItemsSource = choices;
        AdapterBox.SelectedItem = choices.FirstOrDefault(a => a.Id == draft.Adapter);
        StartCheck.IsChecked = Startup.Enabled;
        Home.Visibility = Visibility.Collapsed;
        Editor.Visibility = SaveButton.Visibility = Visibility.Visible;
        SaveButton.Content = state.Owned.Length == 0 ? "儲存設定" : "儲存並套用";
        BindFamily(); Message(null); if (IsVisible) Place();
    }
    void Stash()
    {
        if (binding) return;
        var f = new Family(UseFamily.IsChecked == true, preferred.Value(), alternate.Value());
        draft = ipv6 ? draft with { V6 = f } : draft with { V4 = f };
    }
    void SelectFamily(bool v6)
    {
        if (ipv6 == v6) return;
        Stash(); ipv6 = v6; BindFamily(); Message(null);
    }
    void BindFamily()
    {
        binding = true;
        var f = ipv6 ? draft.V6 : draft.V4;
        UseFamily.Content = $"套用自訂 IPv{(ipv6 ? 6 : 4)} DNS";
        UseFamily.IsChecked = Fields.IsEnabled = f.Enabled;
        preferred.Bind(f.Preferred); alternate.Bind(f.Alternate);
        Tab4.Background = Paint(ipv6 ? "#2D2B39" : "#584579");
        Tab6.Background = Paint(ipv6 ? "#584579" : "#2D2B39");
        binding = false;
    }
    async Task SaveEditor()
    {
        Stash();
        if (AdapterBox.SelectedItem is not Adapter adapter) { Message("請選擇網路介面。"); return; }
        draft = draft with { Adapter = adapter.Id };
        try { draft.Desired(); }
        catch (Exception ex) { Message(ex.Message); return; }
        await Commit(draft, state.Owned.Length > 0, true);
    }
    async Task Commit(Profile p, bool on, bool fromEditor)
    {
        if (busy) return;
        busy = true;
        IsEnabled = false;
        Message(on ? "正在套用 DNS…" : fromEditor ? "正在儲存…" : "正在還原 DNS…");
        try
        {
            bool external = await Control.Apply(state, p, on);
            if (fromEditor && Startup.Enabled != (StartCheck.IsChecked == true)) Startup.Set(StartCheck.IsChecked == true);
            state = Control.Load(); ShowHome();
            if (external) Message("已保留在 Windows 中另外變更的 DNS。");
            else if (fromEditor) Message("已儲存設定。");
        }
        catch (Exception ex)
        {
            state = Control.Load();
            if (state.Pending || !fromEditor) ShowHome();
            Message(ex is Win32Exception { NativeErrorCode: 1223 } ? "已取消 Windows 授權。" : ex.Message);
        }
        finally { IsEnabled = true; busy = false; if (IsVisible) Activate(); }
    }
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    System.Drawing.Rectangle area;
    public void Anchor() => area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
    void Place()
    {
        if (area.IsEmpty) Anchor();
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var source = HwndSource.FromHwnd(hwnd);
        var scale = source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var h = editing ? 554 : 332;
        if (Notice.Visibility == Visibility.Visible) h += 46;
        Height = Math.Min(h, Math.Max(160, (area.Height - 16) / scale.M22));
        Width = Math.Min(366, (area.Width - 16) / scale.M11);
        int w = (int)Math.Round(Width * scale.M11), height = (int)Math.Round(Height * scale.M22);
        SetWindowPos(hwnd, IntPtr.Zero, area.Right - w - 10, area.Bottom - height - 10, w, height, 0x0014);
    }
}

sealed class EndpointEditor
{
    readonly TextBox address = new(), template = new();
    readonly ComboBox mode = new();
    readonly CheckBox fallback = new() { Content = "允許回復為未加密 DNS", Margin = new(0,6,0,0) };
    readonly TextBlock templateLabel = new() { Text = "DoH 範本網址", Margin = new(0,5,0,3) };
    public EndpointEditor(StackPanel fields, string label)
    {
        var group = new StackPanel { Margin = new(10,8,10,9) };
        fields.Children.Add(new Border { Child = group, CornerRadius = new(8), Margin = new(0,0,0,6),
            Background = new SolidColorBrush(Color.FromRgb(44,43,58)) });
        group.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new(0,0,0,5) });
        group.Children.Add(address);
        var row = new DockPanel { Margin = new(0,6,0,0) };
        row.Children.Add(new TextBlock { Text = "DNS over HTTPS", VerticalAlignment = VerticalAlignment.Center, Margin = new(0,0,10,0) });
        mode.ItemsSource = new[] { "關閉", "自動範本", "手動範本" };
        row.Children.Add(mode); group.Children.Add(row);
        group.Children.Add(templateLabel); group.Children.Add(template); group.Children.Add(fallback);
        System.Windows.Automation.AutomationProperties.SetName(address, label);
        System.Windows.Automation.AutomationProperties.SetName(mode, label + " DNS over HTTPS");
        System.Windows.Automation.AutomationProperties.SetName(template, label + " DoH 範本網址");
        mode.SelectionChanged += (_, _) => Update();
    }
    void Update()
    {
        template.Visibility = templateLabel.Visibility = mode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        fallback.Visibility = mode.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    public Endpoint Value() => new(address.Text.Trim(), mode.SelectedIndex, template.Text.Trim(), fallback.IsChecked == true);
    public void Bind(Endpoint e)
    {
        address.Text = e.Address; mode.SelectedIndex = e.Mode; template.Text = e.Template; fallback.IsChecked = e.Fallback; Update();
    }
}
