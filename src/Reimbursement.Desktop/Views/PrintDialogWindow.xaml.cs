using System.Windows;
using System.Windows.Input;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Views;

// 打印对话框：选打印机 + 份数 + 打印参数（范围/方向/截图排版/单双面）；选择结果由调用方读取后执行实际打印。
public partial class PrintDialogWindow : Wpf.Ui.Controls.FluentWindow
{
    public string? SelectedPrinter { get; private set; }
    public int Copies { get; private set; } = 1;
    public PrintOptions Options { get; private set; } = new();   // Task 6：用户选择的打印参数

    private readonly bool _hasShots;

    // hasShots：当前待打印内容是否含无票截图——控制「仅截图」范围与排版控件是否可用。
    // presetRange：批量打印按钮直选范围时传入，预设并锁定范围下拉（用户不可改）。
    public PrintDialogWindow(string summary, string? hint = null, bool hasShots = false, PrintRange? presetRange = null)
    {
        InitializeComponent();
        _hasShots = hasShots;
        SummaryText.Text = summary;
        if (!string.IsNullOrEmpty(hint)) HintText.Text = hint;

        // 填充参数下拉项（用字符串项，SelectedIndex 映射到对应枚举）
        RangeBox.Items.Add("全部内容");
        RangeBox.Items.Add("仅发票");
        RangeBox.Items.Add("仅无票截图");
        RangeBox.SelectedIndex = 0;
        OrientationBox.Items.Add("自动");
        OrientationBox.Items.Add("纵向");
        OrientationBox.Items.Add("横向");
        OrientationBox.SelectedIndex = 0;
        LayoutBox.Items.Add("单张一页");
        LayoutBox.Items.Add("两张一页");
        LayoutBox.Items.Add("四张一页");
        LayoutBox.SelectedIndex = 0;
        // 无截图且未预设「仅截图」时：移除「仅无票截图」范围项，并禁用排版控件（选了也无内容可打）
        if (!hasShots && presetRange != PrintRange.ShotsOnly)
        {
            RangeBox.Items.RemoveAt(2);
            LayoutBox.IsEnabled = false;
        }
        // 预设并锁定范围：批量打印按钮直选范围时，范围固定不可改
        if (presetRange.HasValue)
        {
            RangeBox.SelectedIndex = presetRange.Value switch { PrintRange.All => 0, PrintRange.InvoicesOnly => 1, _ => 2 };
            RangeBox.IsEnabled = false;
            if (presetRange.Value != PrintRange.ShotsOnly) LayoutBox.IsEnabled = false;   // 不打截图时排版无意义
        }

        var printers = PrintService.GetPrinters();
        foreach (var p in printers) PrinterBox.Items.Add(p);
        var def = PrintService.DefaultPrinter();
        if (def != null && printers.Contains(def)) PrinterBox.SelectedItem = def;
        else if (printers.Count > 0) PrinterBox.SelectedIndex = 0;
        PrintButton.IsEnabled = printers.Count > 0;
        if (printers.Count == 0) HintText.Text = "未发现可用打印机，请连接打印机后重试。";
    }

    private void CopiesBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => e.Handled = !int.TryParse(e.Text, out _);

    private void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        SelectedPrinter = PrinterBox.SelectedItem as string;
        if (!int.TryParse(CopiesBox.Text, out var copies) || copies < 1 || copies > 99) { HintText.Text = "请输入 1 至 99 的打印份数。"; return; }
        Copies = Math.Min(copies, 99);
        // Task 6：把界面选择映射为 PrintOptions（范围/方向/排版/单双面/份数）
        var range = RangeBox.SelectedIndex switch { 0 => PrintRange.All, 1 => PrintRange.InvoicesOnly, _ => PrintRange.ShotsOnly };
        var orient = OrientationBox.SelectedIndex switch { 0 => PrintOrientation.Auto, 1 => PrintOrientation.Portrait, _ => PrintOrientation.Landscape };
        var layout = LayoutBox.SelectedIndex switch { 0 => ShotLayout.SinglePerPage, 1 => ShotLayout.TwoPerPage, _ => ShotLayout.FourPerPage };
        Options = new PrintOptions(Range: range, ShotLayout: layout, Orientation: orient, Duplex: DuplexBox.IsChecked == true, Copies: Copies);
        DialogResult = true;
    }
}
