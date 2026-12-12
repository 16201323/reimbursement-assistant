using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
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

        var ranges = new (PrintRange Range, string Caption)[]
        {
            (PrintRange.All, "全部凭证"),
            (PrintRange.InvoicesOnly, "仅发票"),
            (PrintRange.SubstitutesOnly, "仅替票"),
            (PrintRange.ShotsOnly, "仅截图"),
        };
        foreach (var (range, caption) in ranges)
        {
            if (presetRange.HasValue && presetRange != range) continue;
            if (!hasShots && range == PrintRange.ShotsOnly && !presetRange.HasValue) continue;
            RangeBox.Items.Add(new ComboBoxItem { Content = caption, Tag = range });
        }
        RangeBox.SelectedIndex = 0;
        RangeBox.IsEnabled = !presetRange.HasValue;
        OrientationBox.Items.Add("自动");
        OrientationBox.Items.Add("纵向");
        OrientationBox.Items.Add("横向");
        OrientationBox.SelectedIndex = 0;
        LayoutBox.Items.Add("单张一页");
        LayoutBox.Items.Add("两张一页");
        LayoutBox.Items.Add("四张一页");
        LayoutBox.SelectedIndex = 0;
        void RefreshShotLayout() => LayoutBox.IsEnabled = _hasShots && SelectedRange() is PrintRange.All or PrintRange.ShotsOnly;
        RangeBox.SelectionChanged += (_, _) => RefreshShotLayout();
        RefreshShotLayout();
        PrinterBox.SelectionChanged+=(_,_)=>
        {
            PaperBox.Items.Clear();DuplexBox.Items.Clear();
            PaperBox.Items.Add("打印机默认");DuplexBox.Items.Add("单面");
            PaperBox.SelectedIndex=DuplexBox.SelectedIndex=0;
            try
            {
                var settings=new System.Drawing.Printing.PrinterSettings{PrinterName=PrinterBox.SelectedItem as string??""};
                foreach(System.Drawing.Printing.PaperSize size in settings.PaperSizes)PaperBox.Items.Add(size.PaperName);
                if(settings.CanDuplex){DuplexBox.Items.Add("双面 · 长边");DuplexBox.Items.Add("双面 · 短边");}
                HintText.Text=(settings.CanDuplex?"":"此打印机不支持双面。")+"每份报销单另起一张纸。取消不会撤回已提交的页面。";
            }
            catch(Exception){HintText.Text="无法读取驱动能力，可使用默认纸张单面打印。";}
        };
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

    private PrintRange SelectedRange() => (RangeBox.SelectedItem as ComboBoxItem)?.Tag is PrintRange range ? range : PrintRange.All;

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        SelectedPrinter = PrinterBox.SelectedItem as string;
        if (!int.TryParse(CopiesBox.Text, out var copies) || copies < 1 || copies > 99) { HintText.Text = "请输入 1 至 99 的打印份数。"; return; }
        Copies = Math.Min(copies, 99);
        // Task 6：把界面选择映射为 PrintOptions（范围/方向/排版/单双面/份数）
        var range = SelectedRange();
        var orient = OrientationBox.SelectedIndex switch { 0 => PrintOrientation.Auto, 1 => PrintOrientation.Portrait, _ => PrintOrientation.Landscape };
        var layout = LayoutBox.SelectedIndex switch { 0 => ShotLayout.SinglePerPage, 1 => ShotLayout.TwoPerPage, _ => ShotLayout.FourPerPage };
        Options = new PrintOptions(Range: range, ShotLayout: layout, Orientation: orient, Duplex: DuplexBox.SelectedIndex>0, Copies: Copies, ShortEdge: DuplexBox.SelectedIndex==2, PaperName:PaperBox.SelectedIndex>0?PaperBox.SelectedItem as string:null);
        DialogResult = true;
    }
}
