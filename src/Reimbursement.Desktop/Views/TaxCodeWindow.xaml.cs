using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 商品税收分类编码查询窗口：打开即加载本地数据（毫秒级可用），随后后台检查联网更新。
// 所有查询在内存中完成，不阻塞 UI；更新失败自动降级到本地/内嵌版本。
public partial class TaxCodeWindow : Wpf.Ui.Controls.FluentWindow
{
    private TaxCodeCatalog _catalog = null!;          // 当前加载的编码库（内存常驻）
    private readonly DispatcherTimer _searchThrottle; // 搜索输入防抖，避免逐键重建列表
    private CancellationTokenSource? _updateCts;      // 窗口关闭时取消进行中的更新
    private bool _suppressFilter;                     // 初始化填充控件时抑制过滤
    private bool _closed;                             // 窗口已关闭标记：隔离后台更新/定时器回调，避免触碰已销毁控件导致崩溃
    private DataGridRow? _pendingToggleRow;           // 行详情“再次单击收起”：鼠标按下时记录的目标行
    private bool _pendingWasSelected;                 // 目标行在按下前是否已选中（已选中才需要在抬起时收起）

    public TaxCodeWindow()
    {
        InitializeComponent();
        _searchThrottle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _searchThrottle.Tick += (_, _) => { _searchThrottle.Stop(); if (!_closed) ApplyFilter(); };
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        FinanceSession.RegisterOpen(this);
        // 1) 先加载本地数据（缓存优先，回退内嵌基线），窗口立即可用
        _catalog = TaxCodeCatalog.Load();
        _suppressFilter = true;
        PopulateCategories();
        _suppressFilter = false;
        ApplyFilter();
        VersionText.Text = $"当前数据版本：{_catalog.Version} · 共 {_catalog.All.Count} 条（其中可开票明细 {_catalog.Details.Count} 条）";
        // 2) 后台异步检查更新，不阻塞界面
        _ = CheckUpdateAsync();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // 先置关闭标记：后台更新的 Progress 回调与 await 延续、搜索防抖定时器 Tick 都会检查它，
        // 防止它们在窗口销毁后仍去操作控件（App 对未处理异常只记日志不标记 Handled，会直接崩程序）。
        _closed = true;
        _searchThrottle.Stop();
        _updateCts?.Cancel();
        FinanceSession.UnregisterOpen(this);
    }

    // —— 大类下拉：全部 + 顶层 6 大类 —— //
    private void PopulateCategories()
    {
        CategoryCombo.Items.Clear();
        CategoryCombo.Items.Add(new ComboBoxItem { Content = "全部大类", Tag = "" });
        foreach (var cat in _catalog.Categories().OrderBy(c => c.Code))
        {
            // 大类展示：编码首位 + 名称（如“1 货物”）
            var head = cat.Code.Length > 0 ? cat.Code[0].ToString() : "";
            CategoryCombo.Items.Add(new ComboBoxItem { Content = $"{head}  {cat.Name}", Tag = head });
        }
        CategoryCombo.SelectedIndex = 0;
    }

    // —— 搜索过滤 —— //
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // 防抖：连续输入只在停顿 150ms 后执行一次过滤
        _searchThrottle.Stop();
        _searchThrottle.Start();
    }

    private void CategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilter) return;
        ApplyFilter();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressFilter) return;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (_catalog == null) return;
        var keyword = SearchBox.Text;
        var categoryHead = (CategoryCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        var includeSummary = IncludeSummary.IsChecked == true;

        var results = _catalog.Search(keyword, categoryHead, includeSummary).ToList();
        ResultGrid.ItemsSource = results;
        ResultSummary.Text = $"共 {results.Count} 条" + (string.IsNullOrWhiteSpace(keyword) ? "" : $"（关键词：{keyword}）");
    }

    // —— 双击编码列复制编码 —— //
    private void ResultGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ResultGrid.SelectedItem is TaxCode code)
        {
            try { Clipboard.SetText(code.Code); VersionText.Text = $"已复制编码：{code.Code}（{code.ShortName}）"; }
            catch { VersionText.Text = "复制失败，请手动选择文本复制。"; }
        }
    }

    // —— 单击行切换详情展开/收起 —— //
    // 实现思路：DataGrid.RowDetailsVisibilityMode=VisibleWhenSelected，选中行即展开、取消选中即收起。
    // 单击未选中行 → 默认选中 → 展开；单击已选中行 → 本应保持选中，这里在抬起时主动取消选中 → 收起。
    // 采用“按下记录状态、抬起判断”的方式且不标记事件 Handled，避免干扰双击复制与行内默认行为。
    private static DependencyObject? GetParent(DependencyObject d)
    {
        // 同时兼容视觉树（控件）与逻辑树（Run/Hyperlink 等 FrameworkContentElement）
        if (d is Visual || d is Visual3D) return VisualTreeHelper.GetParent(d);
        return LogicalTreeHelper.GetParent(d);
    }

    private void ResultGrid_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _pendingToggleRow = null;
        _pendingWasSelected = false;
        if (e.OriginalSource is not DependencyObject dep) return;
        // 向上查找：先遇到详情内容（DataGridDetailsPresenter）说明点在展开的详情里，不切换；
        // 遇到 DataGridRow 则记录该行按下前的选中态，供抬起时判断。
        for (var c = dep; c != null; c = GetParent(c))
        {
            if (c is DataGridDetailsPresenter) return;
            if (c is DataGridRow row)
            {
                _pendingToggleRow = row;
                _pendingWasSelected = row.IsSelected;
                return;
            }
        }
    }

    private void ResultGrid_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var row = _pendingToggleRow;
        _pendingToggleRow = null;
        if (row == null || !_pendingWasSelected) return;
        if (!row.IsSelected) return; // 按下后选中态已变（点到了别的行），不处理
        if (e.OriginalSource is not DependencyObject dep) return;
        // 抬起时再次确认仍在同一行、且不在详情内容里（避免按下在单元格、抬起在详情等误触）
        for (var c = dep; c != null; c = GetParent(c))
        {
            if (c is DataGridDetailsPresenter) return;
            if (ReferenceEquals(c, row))
            {
                ResultGrid.SelectedIndex = -1; // 取消选中 → 收起源详情
                return;
            }
        }
    }

    // —— 后台检查并应用更新 —— //
    private async Task CheckUpdateAsync()
    {
        _updateCts?.Cancel();
        _updateCts = new CancellationTokenSource();
        var ct = _updateCts.Token;
        // Progress<T> 在 UI 线程创建，回调自动封送到 UI 线程，可直接操作控件
        var progress = new Progress<TaxCodeUpdateProgress>(p =>
        {
            // 窗口已关闭则不再触碰控件，避免 ObjectDisposedException 导致程序崩溃
            if (_closed) return;
            UpdateProgress.Visibility = Visibility.Visible;
            UpdateProgress.IsIndeterminate = p.Percent < 0;
            if (p.Percent >= 0) UpdateProgress.Value = p.Percent;
            VersionText.Text = p.StatusText;
        });

        TaxCodeUpdateResult result;
        using (var svc = new TaxCodeUpdateService())
        {
            result = await svc.CheckAndUpdateAsync(progress, ct);
        }

        // 回到 UI 线程处理结果；窗口若已关闭则放弃刷新，避免操作已销毁控件
        if (_closed) return;
        UpdateProgress.Visibility = Visibility.Collapsed;
        RetryUpdate.Visibility = Visibility.Visible;
        switch (result.Status)
        {
            case TaxCodeUpdateStatus.UpToDate:
                // 保留条数显示，避免与结果区计数口径不一致造成困惑
                VersionText.Text = $"当前数据版本：{_catalog.Version} · 已是最新版本（共 {_catalog.All.Count} 条，其中可开票明细 {_catalog.Details.Count} 条）";
                break;
            case TaxCodeUpdateStatus.Updated:
                // 下载成功：重新加载最新数据并刷新列表
                _catalog = TaxCodeCatalog.Load();
                _suppressFilter = true;
                PopulateCategories();
                _suppressFilter = false;
                ApplyFilter();
                VersionText.Text = $"已更新到最新版本：{_catalog.Version} · 共 {_catalog.All.Count} 条（可开票明细 {_catalog.Details.Count} 条）";
                break;
            default:
                VersionText.Text = $"当前数据版本：{_catalog.Version} · {result.Message}（使用本地版本）";
                break;
        }
    }

    private void RetryUpdate_Click(object sender, RoutedEventArgs e)
    {
        RetryUpdate.Visibility = Visibility.Collapsed;
        _ = CheckUpdateAsync();
    }

    // —— 关于弹窗 —— //
    private void About_Click(object sender, RoutedEventArgs e) => new TaxCodeAboutWindow(_catalog?.Version) { Owner = this }.ShowDialog();

    // —— 返回财务平台：先打开平台，再关闭自己 —— //
    private void Platform_Click(object sender, RoutedEventArgs e)
    {
        FinanceAccessWindow.Open();
        Close();
    }
}
