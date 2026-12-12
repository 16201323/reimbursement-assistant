using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

internal sealed class ExportProgressWindow : Window
{
    private bool _finished;

    internal ExportProgressWindow(MainViewModel model, Func<Task> export)
    {
        Title = "正在导出报销单";
        Width = 500;
        MinHeight = 0;
        MinWidth = 0;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DataContext = model;
        DialogTheme.Apply(this);

        var panel = new StackPanel { Margin = new Thickness(26) };
        panel.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold });
        var status = new TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        status.SetBinding(TextBlock.TextProperty, nameof(MainViewModel.RuntimeStatus));
        panel.Children.Add(status);
        var progress = new ProgressBar { Height = 8, Margin = new Thickness(0, 10, 0, 10) };
        progress.SetBinding(ProgressBar.ValueProperty, new Binding(nameof(MainViewModel.RuntimeProgress)) { Mode = BindingMode.OneWay });
        progress.SetBinding(ProgressBar.IsIndeterminateProperty, nameof(MainViewModel.IsIndeterminate));
        panel.Children.Add(progress);
        var elapsed = new TextBlock();
        elapsed.SetBinding(TextBlock.TextProperty, nameof(MainViewModel.ElapsedText));
        panel.Children.Add(elapsed);
        panel.Children.Add(new Wpf.Ui.Controls.Button
        {
            Content = "取消导出", Command = model.CancelCommand, HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 12, 0, 0)
        });
        Content = panel;

        Closing += (_, e) => { if (!_finished) { e.Cancel = true; model.CancelCommand.Execute(null); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { model.CancelCommand.Execute(null); e.Handled = true; } };
        Loaded += async (_, _) =>
        {
            try { await export(); }
            finally { _finished = true; Close(); }
        };
    }
}
