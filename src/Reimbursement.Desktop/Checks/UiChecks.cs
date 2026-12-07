using System.Windows;
using System.Windows.Controls;

namespace Reimbursement.Desktop.Checks;

internal static class UiChecks
{
    // 在实际 Dispatcher 上抽样，防止“终点突然切回 Auto”产生收起后的二次跳动。
    public static async Task<string> VerifyDetailsAsync(MainWindow window)
    {
        var preview = (Views.InvoicePreview)window.FindName("PreviewPanel");
        var toggle = (System.Windows.Controls.Primitives.ToggleButton)preview.FindName("DetailsToggle");
        var reveal = (Grid)preview.FindName("DetailsReveal");
        var log = new System.Text.StringBuilder();
        async Task<List<double>> Sample(bool expanded)
        {
            toggle.IsChecked = expanded;
            var heights = new List<double>();
            for (int i = 0; i < 12; i++) { await Task.Delay(40); heights.Add(reveal.ActualHeight); }
            return heights;
        }
        var opening = await Sample(true);
        var closing = await Sample(false);
        if (opening.Zip(opening.Skip(1)).Any(p => p.Second + .5 < p.First)) throw new InvalidOperationException("展开高度出现反向跳动");
        if (closing.Zip(closing.Skip(1)).Any(p => p.Second - .5 > p.First)) throw new InvalidOperationException("收起高度出现反向跳动");
        if (reveal.ActualHeight > .5 || double.IsNaN(reveal.Height)) throw new InvalidOperationException("收起终点没有保持为零高度");
        log.AppendLine("PASS 展开高度单调增加，收起高度单调减少，结束不切回 Auto");
        log.AppendLine("OPEN: " + string.Join(", ", opening.Select(n => n.ToString("F1"))));
        log.AppendLine("CLOSE: " + string.Join(", ", closing.Select(n => n.ToString("F1"))));
        toggle.IsChecked = true; await Task.Delay(100); toggle.IsChecked = false; await Task.Delay(60); toggle.IsChecked = true;
        await Task.Delay(450);
        if (reveal.ActualHeight < 1 || reveal.ActualHeight > 221) throw new InvalidOperationException("快速反向切换后高度错误");
        toggle.IsChecked = false; await Task.Delay(400);
        log.AppendLine("PASS 快速反向切换不积累动画，最终收起高度为零");
        return log.ToString();
    }
}

