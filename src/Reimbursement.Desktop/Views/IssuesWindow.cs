using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 异常分组：Key=页签原始值（空串=通用），Label=显示名，TotalCount=该页签异常总数（未筛选），Items=当前筛选后且按错误置顶排序的异常
internal record IssueGroup(string Key, string Label, int TotalCount, IReadOnlyList<ImportProblem> Items);

// 「读取与识别异常」弹窗：替代原 MainWindow 里代码拼接的简陋列表。
// 支持：页签筛选（带数量徽章）、等级筛选、关键词搜索、按页签分组折叠、错误置顶、点击定位、复制、打开文件/文件夹、静默刷新不抢焦点。
// 纯代码构建（与 ExportCompletedWindow 同范式），分组/筛选/排序逻辑抽成 BuildGroups 供自检断言。
internal sealed class IssuesWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Window _owner;
    // 筛选状态：页签 "ALL"=全部（其余为 InvoicePurposes 常量或空串=通用）；等级 null=全部
    private string _purposeFilter = "ALL";
    private ProblemSeverity? _severityFilter;
    private string _search = "";
    private readonly TextBlock _summary = new();
    private readonly StackPanel _groupHost = new();          // 分组容器（每个页签一个 Expander）
    private readonly TextBlock _emptyHint = new();           // 空态提示
    private readonly TextBox _searchBox = new();
    private readonly Dictionary<string, Button> _purposeChips = new();
    private readonly Dictionary<string, Button> _sevChips = new();
    private IReadOnlyList<ImportProblem> _lastVisible = Array.Empty<ImportProblem>();
    // 重建定时器：搜索逐键、筛选切换、导入期间异常集合连发都会触发重建；合并到 120ms 空闲后只重建一次，避免切换/输入卡顿
    private readonly DispatcherTimer _rebuildTimer;

    internal IssuesWindow(MainViewModel vm, Window owner)
    {
        _vm = vm; _owner = owner;
        Title = "读取与识别异常"; Width = 800; Height = 580; MinWidth = 560; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ResizeMode = ResizeMode.CanResize;
        DialogTheme.Apply(this);
        BuildUi();
        _rebuildTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _rebuildTimer.Tick += (_, _) => { _rebuildTimer.Stop(); Rebuild(); };
        // 静默刷新：异常集合变化时只重绘列表，不 Activate/不抢焦点（降低打扰）
        _vm.Issues.CollectionChanged += OnIssuesChanged;
        Closed += (_, _) => _vm.Issues.CollectionChanged -= OnIssuesChanged;
        Rebuild();
    }

    // 纯逻辑：根据筛选条件把全部异常分组、排序（错误置顶），供 UI 与自检共用
    internal static List<IssueGroup> BuildGroups(IEnumerable<ImportProblem> all, string purposeFilter, ProblemSeverity? sevFilter, string search)
    {
        var list = all as IList<ImportProblem> ?? all.ToList();
        bool Match(ImportProblem i)
        {
            if (purposeFilter != "ALL" && i.Purpose != purposeFilter) return false;
            if (sevFilter.HasValue && i.Severity != sevFilter.Value) return false;
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                if (!((i.Origin ?? "").Contains(s, StringComparison.OrdinalIgnoreCase)
                      || (i.Message ?? "").Contains(s, StringComparison.OrdinalIgnoreCase)
                      || (i.Path ?? "").Contains(s, StringComparison.OrdinalIgnoreCase))) return false;
            }
            return true;
        }
        var filtered = list.Where(Match).ToList();
        var groups = new List<IssueGroup>();
        // 选中具体页签时只展示该页签分组；"全部"时展示所有有异常的页签（被等级/搜索筛空的页签仍保留分组，便于理解筛选效果）
        var keys = purposeFilter == "ALL" ? MainViewModel.PurposeOrder : new[] { purposeFilter };
        foreach (var key in keys)
        {
            var total = list.Count(i => i.Purpose == key);
            if (total == 0) continue; // 该页签无任何异常，不显示分组
            var items = filtered.Where(i => i.Purpose == key)
                .OrderByDescending(i => i.Severity)       // 错误(1) 排在 警告(0) 前
                .ThenBy(i => i.Origin, StringComparer.OrdinalIgnoreCase)
                .ToList();
            groups.Add(new IssueGroup(key, MainViewModel.PurposeLabel(key), total, items));
        }
        return groups;
    }

    private void OnIssuesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Dispatcher.BeginInvoke(ScheduleRebuild);

    // 合并触发：连续多次（导入连发 / 搜索逐键）只在空闲 120ms 后重建一次，减少 UI 线程全量重建卡片的次数
    private void ScheduleRebuild() { _rebuildTimer.Stop(); _rebuildTimer.Start(); }

    private void BuildUi()
    {
        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };

        // —— 顶部标题 + 汇总 ——
        var header = new DockPanel { LastChildFill = false };
        header.Children.Add(new TextBlock { Text = "读取与识别异常", FontSize = 20, FontWeight = FontWeights.SemiBold });
        _summary.Margin = new Thickness(0, 6, 0, 0); _summary.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(_summary, Dock.Right); header.Children.Add(_summary);
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

        // —— 筛选栏 ——
        var filterBar = new StackPanel { Margin = new Thickness(0, 12, 0, 8) };

        var row1 = new DockPanel { LastChildFill = false };
        row1.Children.Add(new TextBlock { Text = "页签：", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        var purposeWrap = new WrapPanel();
        AddPurposeChip(purposeWrap, "ALL", "全部");
        foreach (var key in MainViewModel.PurposeOrder) AddPurposeChip(purposeWrap, key, MainViewModel.PurposeLabel(key));
        row1.Children.Add(purposeWrap);

        var sevHost = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        sevHost.Children.Add(new TextBlock { Text = "等级：", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        AddSevChip(sevHost, null, "全部"); AddSevChip(sevHost, ProblemSeverity.Error, "错误"); AddSevChip(sevHost, ProblemSeverity.Warning, "警告");
        DockPanel.SetDock(sevHost, Dock.Right); row1.Children.Add(sevHost);
        filterBar.Children.Add(row1);

        var row2 = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 8, 0, 0) };
        _searchBox.Width = 280; _searchBox.Padding = new Thickness(8, 5, 8, 5);
        _searchBox.TextChanged += (_, _) => { _search = _searchBox.Text; ScheduleRebuild(); };
        var searchHost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        searchHost.Children.Add(new TextBlock { Text = "搜索：", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        searchHost.Children.Add(_searchBox);
        row2.Children.Add(searchHost);

        var copyAll = new Wpf.Ui.Controls.Button
        {
            Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.Copy24),
            ToolTip = "复制全部可见异常",
            Style = TryFindResource("IconButton") as Style,
        };
        copyAll.Click += (_, _) => CopyAll();
        DockPanel.SetDock(copyAll, Dock.Right); row2.Children.Add(copyAll);
        filterBar.Children.Add(row2);

        DockPanel.SetDock(filterBar, Dock.Top); root.Children.Add(filterBar);

        // —— 主体：分组列表 + 空态 ——
        var body = new Grid();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _groupHost };
        body.Children.Add(scroll);
        _emptyHint.Text = "当前筛选下暂无异常"; _emptyHint.HorizontalAlignment = HorizontalAlignment.Center; _emptyHint.VerticalAlignment = VerticalAlignment.Center;
        _emptyHint.Foreground = BrushFrom(0x8A, 0x96, 0xA3); _emptyHint.Visibility = Visibility.Collapsed;
        body.Children.Add(_emptyHint);
        root.Children.Add(body);

        Content = root;
    }

    private void AddPurposeChip(Panel host, string key, string label)
    {
        var b = MakeChip(label);
        b.Click += (_, _) => { _purposeFilter = key; Rebuild(); };
        _purposeChips[key] = b; host.Children.Add(b);
    }
    private void AddSevChip(Panel host, ProblemSeverity? sev, string label)
    {
        var b = MakeChip(label);
        b.Click += (_, _) => { _severityFilter = sev; Rebuild(); };
        _sevChips[SevKey(sev)] = b; host.Children.Add(b);
    }
    private static string SevKey(ProblemSeverity? s) => s.HasValue ? s.Value.ToString() : "ALL";
    private static Button MakeChip(string label) => new Wpf.Ui.Controls.Button { Content = label, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 3, 10, 3), MinWidth = 0 };

    private void Rebuild()
    {
        var all = _vm.Issues.ToList();
        // 更新页签徽章（显示未筛选的总数，0 条的页签隐藏）
        SetChip(_purposeChips["ALL"], "全部", all.Count, _purposeFilter == "ALL");
        foreach (var key in MainViewModel.PurposeOrder)
        {
            var c = all.Count(i => i.Purpose == key);
            var chip = _purposeChips[key];
            chip.Visibility = c > 0 ? Visibility.Visible : Visibility.Collapsed;
            SetChip(chip, MainViewModel.PurposeLabel(key), c, _purposeFilter == key);
        }
        // 等级徽章
        SetChip(_sevChips["ALL"], "全部", all.Count, _severityFilter == null);
        SetChip(_sevChips["Error"], "错误", all.Count(i => i.Severity == ProblemSeverity.Error), _severityFilter == ProblemSeverity.Error);
        SetChip(_sevChips["Warning"], "警告", all.Count(i => i.Severity == ProblemSeverity.Warning), _severityFilter == ProblemSeverity.Warning);

        // 分组 + 卡片
        var groups = BuildGroups(all, _purposeFilter, _severityFilter, _search);
        _groupHost.Children.Clear();
        _lastVisible = groups.SelectMany(g => g.Items).ToList();
        foreach (var g in groups)
        {
            var expander = new Expander
            {
                IsExpanded = true,
                Margin = new Thickness(0, 0, 0, 6),
                Header = new DockPanel { LastChildFill = false },
            };
            var hdr = (DockPanel)expander.Header;
            var badge = Pill(MainViewModel.PurposeLabel(g.Key), PurposeBrush(g.Key));
            hdr.Children.Add(badge);
            hdr.Children.Add(new TextBlock { Text = $"  {g.Items.Count} / {g.TotalCount} 条", VerticalAlignment = VerticalAlignment.Center });
            var list = new StackPanel();
            foreach (var p in g.Items) list.Children.Add(BuildCard(p));
            expander.Content = list;
            _groupHost.Children.Add(expander);
        }

        var visible = _lastVisible.Count;
        var err = _lastVisible.Count(i => i.Severity == ProblemSeverity.Error);
        _summary.Text = $"共 {visible} 条 · 错误 {err} · 警告 {visible - err}";
        _emptyHint.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // 单条异常卡片：左侧等级色条 + 等级徽章 + 页签标签 + 来源 + 原因 + 路径 + 操作按钮
    private Border BuildCard(ImportProblem p)
    {
        var card = new Border
        {
            Margin = new Thickness(0, 4, 0, 0),
            Padding = new Thickness(10, 8, 10, 8),
            Background = BrushFrom(0x1F, 0x29, 0x37),
            BorderBrush = SeverityBrush(p.Severity),
            BorderThickness = new Thickness(2, 0, 0, 0),
            CornerRadius = new CornerRadius(4),
        };
        var stack = new StackPanel();
        // 第一行：徽章 + 来源 + 操作按钮
        var top = new DockPanel { LastChildFill = false };
        var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        badges.Children.Add(Pill(p.Severity == ProblemSeverity.Error ? "错误" : "警告", SeverityBrush(p.Severity)));
        var purposePill = Pill(MainViewModel.PurposeLabel(p.Purpose), PurposeBrush(p.Purpose)); purposePill.Margin = new Thickness(6, 0, 0, 0);
        badges.Children.Add(purposePill);
        top.Children.Add(badges);
        var origin = new TextBlock { Text = p.Origin ?? "", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        top.Children.Add(origin);

        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        // 「定位到列表」仅对发票列表类页签（月度/替票）有意义：无票数据在独立网格、通用异常无对应列表，不显示该入口
        if (p.Purpose == InvoicePurposes.Monthly || p.Purpose == InvoicePurposes.Substitute)
            AddAction(actions, Wpf.Ui.Controls.SymbolRegular.Target24, "定位到列表中的该项", () => { _vm.FocusProblem(p); _owner.Activate(); Close(); });
        if(p.Purpose==InvoicePurposes.NoInvoice && p.Message=="非付款账单" && p.Path!=null)
            AddAction(actions,Wpf.Ui.Controls.SymbolRegular.Target24,"转人工复核，待确认后纳入",async ()=>
            {
                if(_vm.IsBusy)return;
                _vm.ActivePurpose=InvoicePurposes.NoInvoice;
                _vm.NoInvoiceCategory="全部";
                Close();
                await _vm.ImportNoInvoiceAsync([p.Path],manual:true);
            });
        AddAction(actions, Wpf.Ui.Controls.SymbolRegular.Copy24, "复制此条异常", () => SetClipboard(FormatIssue(p)));
        if (!string.IsNullOrEmpty(p.Path))
        {
            AddAction(actions, Wpf.Ui.Controls.SymbolRegular.Document24, "打开截图文件", () => { try { LocalFiles.Open(p.Path, false); } catch (Exception ex) { AppDialog.Show(this, UserMessage.From(ex), "无法打开"); } });
            AddAction(actions, Wpf.Ui.Controls.SymbolRegular.FolderOpen24, "在文件夹中显示", () => { try { LocalFiles.Open(p.Path, true); } catch (Exception ex) { AppDialog.Show(this, UserMessage.From(ex), "无法打开"); } });
        }
        DockPanel.SetDock(actions, Dock.Right); top.Children.Add(actions);
        stack.Children.Add(top);

        // 原因
        if (!string.IsNullOrEmpty(p.Message))
            stack.Children.Add(new TextBlock { Text = p.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = BrushFrom(0xD1, 0xD5, 0xDB) });
        // 路径（可点击打开）
        if (!string.IsNullOrEmpty(p.Path))
        {
            var path = new TextBlock { Text = p.Path, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 0), Foreground = BrushFrom(0x8A, 0x96, 0xA3), Cursor = Cursors.Hand };
            path.MouseLeftButtonUp += (_, _) => { try { LocalFiles.Open(p.Path, false); } catch (Exception ex) { AppDialog.Show(this, UserMessage.From(ex), "无法打开"); } };
            stack.Children.Add(path);
        }
        card.Child = stack;
        return card;
    }

    // 紧凑图标按钮：复用全局 IconButton 样式（Padding 6 / 30x30 / 透明外观），仅显示图标 + 悬浮提示
    private void AddAction(Panel host, Wpf.Ui.Controls.SymbolRegular icon, string tooltip, Action onClick)
    {
        var b = new Wpf.Ui.Controls.Button
        {
            Icon = new Wpf.Ui.Controls.SymbolIcon(icon),
            ToolTip = tooltip,
            Margin = new Thickness(4, 0, 0, 0),
            Style = TryFindResource("IconButton") as Style,
        };
        b.Click += (_, _) => onClick();
        host.Children.Add(b);
    }

    private static Border Pill(string text, Brush color)
    {
        var b = new Border { Background = color, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 1) };
        b.Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 11 };
        return b;
    }

    private static string FormatIssue(ImportProblem p) =>
        $"[{MainViewModel.PurposeLabel(p.Purpose)}][{(p.Severity == ProblemSeverity.Error ? "错误" : "警告")}] {p.Origin}\n{p.Message}"
        + (string.IsNullOrEmpty(p.Path) ? "" : $"\n{p.Path}");

    private void CopyAll()
    {
        if (_lastVisible.Count == 0) return;
        SetClipboard(string.Join("\n\n", _lastVisible.Select(FormatIssue)));
    }

    private void SetClipboard(string text) { try { Clipboard.SetText(text); } catch { /* 剪贴板被占用时静默失败 */ } }

    // 徽章样式：选中=强调色填充；未选中=透明描边
    private static void SetChip(Button b, string label, int count, bool selected)
    {
        b.Content = count > 0 ? $"{label}  {count}" : label;
        b.Background = selected ? BrushFrom(0x0F, 0x7C, 0x80) : Brushes.Transparent;
        b.Foreground = selected ? Brushes.White : BrushFrom(0xD1, 0xD5, 0xDB);
        b.BorderBrush = selected ? BrushFrom(0x0F, 0x7C, 0x80) : BrushFrom(0x3A, 0x4A, 0x5C);
    }

    private static Brush PurposeBrush(string? key) => key switch
    {
        InvoicePurposes.Monthly => BrushFrom(0x3B, 0x82, 0xF6),
        InvoicePurposes.Substitute => BrushFrom(0x10, 0xB9, 0x81),
        InvoicePurposes.NoInvoice => BrushFrom(0xF5, 0x9E, 0x0B),
        _ => BrushFrom(0x6B, 0x72, 0x80),
    };
    private static Brush SeverityBrush(ProblemSeverity s) => s == ProblemSeverity.Error ? BrushFrom(0xFF, 0x7A, 0x7A) : BrushFrom(0xED, 0xC3, 0x89);
    private static SolidColorBrush BrushFrom(byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromRgb(r, g, b)); br.Freeze(); return br; }
}
