using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Reimbursement.Desktop.Views;

/// <summary>
/// 统一深色风格的模态对话框入口，替代系统 <see cref="MessageBox"/>。
/// 视觉与启动页 / 主界面保持一致：深色卡片、圆角、强调色主按钮。
/// 返回值语义与 <see cref="MessageBoxResult"/> 完全一致，调用点可无感替换。
/// </summary>
public static class AppDialog
{
    // 从全局资源取画刷；取不到时回退深色默认值，确保任何资源状态下弹窗都可用。
    private static Brush Brush(string key, Color fallback)
        => Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    /// <summary>
    /// 为非模态拥有者窗口绑定“关闭后恢复并激活 owner”，修复关闭子弹窗后 owner 被最小化或跑到后台的问题。
    /// </summary>
    public static void Own(Window owner, Window child)
    {
        child.Owner = owner;
        child.Closed += (_, _) => RestoreAndActivate(owner);
    }

    // 恢复 owner 的正常窗口状态并置前激活。
    private static void RestoreAndActivate(Window? owner)
    {
        if (owner is null) return;
        if (owner.WindowState == WindowState.Minimized) owner.WindowState = WindowState.Normal;
        owner.Activate();
    }

    // —— 与 MessageBox 对齐的重载 ——
    public static MessageBoxResult Show(Window owner, string text)
        => Show(owner, text, string.Empty, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(Window owner, string text, string caption)
        => Show(owner, text, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton buttons)
        => Show(owner, text, caption, buttons, MessageBoxImage.None, MessageBoxResult.None);
    public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage icon)
        => Show(owner, text, caption, buttons, icon, MessageBoxResult.None);

    public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult defaultResult)
    {
        // 打开前先把 owner 从最小化恢复并置前，避免弹窗被最小化的 owner 一起带走。
        RestoreAndActivate(owner);

        var captionText = string.IsNullOrEmpty(caption) ? "提示" : caption;
        var win = new Window
        {
            Title = captionText,
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            // WPF-UI 对普通 Window 有全局隐式样式，默认设置 Height=600、MinHeight=320、Width=1100、MinWidth=460，
            // 会把内容不多的弹窗强行撑到大片空白。这里用本地值清除这些约束，让窗口真正由内部内容撑高。
            Width = double.NaN,
            Height = double.NaN,
            MinWidth = 0,
            MinHeight = 0,
            // 内容过长时不要超出屏幕，超过后由文本自身换行。
            MaxWidth = Math.Max(360, SystemParameters.WorkArea.Width - 80),
            MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 80),
            Background = Brush("CanvasBrush", Color.FromRgb(0x17, 0x23, 0x2E)),
            FontFamily = SystemFonts.MessageFontFamily,
        };

        // 卡片容器：表面色底 + 边框 + 圆角
        var card = new Border
        {
            Background = Brush("SurfaceBrush", Color.FromRgb(0x20, 0x2E, 0x3B)),
            BorderBrush = Brush("LineBrush", Color.FromRgb(0x40, 0x53, 0x65)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(24, 20, 24, 18),
        };

        var root = new StackPanel();
        card.Child = root;

        // 标题行：图标圆 + 标题文字
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        if (icon != MessageBoxImage.None)
        {
            var (glyph, fg) = IconFor(icon);
            var iconBorder = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
                Background = fg, Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = glyph, Foreground = Brushes.White,
                    FontWeight = FontWeights.Bold, FontSize = 15,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }
            };
            DockPanel.SetDock(iconBorder, Dock.Left);
            header.Children.Add(iconBorder);
        }
        header.Children.Add(new TextBlock
        {
            Text = captionText,
            Foreground = Brush("InkBrush", Colors.White),
            FontSize = 15, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        root.Children.Add(header);

        // 正文
        root.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = Brush("InkBrush", Colors.White),
            FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0), MaxWidth = 460,
        });

        // 按钮行
        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, -8, 0), // -8 抵消最右侧按钮的右外边距
        };
        var primary = Application.Current?.TryFindResource("DialogPrimaryButton") as Style;
        var secondary = Application.Current?.TryFindResource("DialogSecondaryButton") as Style;

        var result = MessageBoxResult.None;
        Button? focused = null;
        void Add(string label, MessageBoxResult value, bool isPrimary)
        {
            var btn = new Button { Content = label, Style = isPrimary ? primary : secondary };
            btn.Click += (_, _) => { result = value; win.DialogResult = true; win.Close(); };
            buttonRow.Children.Add(btn);
            // 默认按钮聚焦：显式指定 defaultResult 时按它，否则主操作聚焦。
            if ((defaultResult != MessageBoxResult.None && value == defaultResult) ||
                (defaultResult == MessageBoxResult.None && isPrimary))
                focused = btn;
        }

        switch (buttons)
        {
            case MessageBoxButton.OK:
                Add("确定", MessageBoxResult.OK, true);
                break;
            case MessageBoxButton.OKCancel:
                Add("确定", MessageBoxResult.OK, true);
                Add("取消", MessageBoxResult.Cancel, false);
                break;
            case MessageBoxButton.YesNo:
                Add("是", MessageBoxResult.Yes, true);
                Add("否", MessageBoxResult.No, false);
                break;
            case MessageBoxButton.YesNoCancel:
                Add("是", MessageBoxResult.Yes, true);
                Add("否", MessageBoxResult.No, false);
                Add("取消", MessageBoxResult.Cancel, false);
                break;
        }
        root.Children.Add(buttonRow);

        win.Content = card;

        // Esc：等价于点取消/否；标题栏 X 关闭时 result 保持 None，按下方规则兜底。
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                result = buttons switch
                {
                    MessageBoxButton.OK => MessageBoxResult.OK,
                    MessageBoxButton.YesNo => MessageBoxResult.No,
                    _ => MessageBoxResult.Cancel,
                };
                win.DialogResult = false; win.Close(); e.Handled = true;
            }
        };

        win.Loaded += (_, _) => focused?.Focus();
        win.ShowDialog();
        // 弹窗关闭后把 owner 从最小化恢复并置前，避免主窗口被一起最小化或跑到后台。
        RestoreAndActivate(owner);

        // 通过标题栏关闭（未点按钮）时，按按钮组合给出与系统 MessageBox 一致的返回值。
        if (result == MessageBoxResult.None)
        {
            result = buttons switch
            {
                MessageBoxButton.OK => MessageBoxResult.OK,
                MessageBoxButton.YesNo => MessageBoxResult.No,
                _ => MessageBoxResult.Cancel,
            };
        }
        return result;
    }

    // 图标字形与配色：问号/信息用强调色，警告用琥珀色，错误用红色。
    private static (string Glyph, Brush Foreground) IconFor(MessageBoxImage icon) => icon switch
    {
        MessageBoxImage.Question => ("?", Brush("AccentBrush", Color.FromRgb(0x23, 0x65, 0xCD))),
        MessageBoxImage.Information or MessageBoxImage.Asterisk => ("i", Brush("AccentBrush", Color.FromRgb(0x23, 0x65, 0xCD))),
        MessageBoxImage.Warning or MessageBoxImage.Exclamation => ("!", Brush("WarningBrush", Color.FromRgb(0xE0, 0xA8, 0x3C))),
        MessageBoxImage.Error or MessageBoxImage.Stop or MessageBoxImage.Hand => ("!", Brush("ErrorBrush", Color.FromRgb(0xD9, 0x53, 0x4F))),
        _ => ("", Brushes.Transparent),
    };
}
