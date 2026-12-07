using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

public partial class InvoicePreview : UserControl
{
    private Point? _dragPoint;
    private double _horizontal, _vertical;
    private bool _fitMode=true, _fitPending, _applyingFit, _editingVisible;
    private MainViewModel? Model => DataContext as MainViewModel;
    public InvoicePreview() => InitializeComponent();
    private void Preview_Loaded(object sender, RoutedEventArgs e)
    {
        if(Model is {} vm){vm.PropertyChanged -= ModelChanged;vm.PropertyChanged += ModelChanged;}
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(Fit));
    }
    private void ModelChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {if(e.PropertyName==nameof(MainViewModel.Zoom)&&!_applyingFit)_fitMode=false; if(e.PropertyName==nameof(MainViewModel.PreviewImage)){_fitMode=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(Fit));} if(e.PropertyName==string.Empty && Model?.IsCorrecting != _editingVisible) { _editingVisible=Model?.IsCorrecting==true; Dispatcher.BeginInvoke(new Action(()=> { if(_editingVisible)DetailsToggle.IsChecked=true; Details_Toggled(this,new RoutedEventArgs()); if(_editingVisible)CorrectionEditor.BringIntoView(); })); }}
    private async void Correct_Click(object sender, RoutedEventArgs e)
    {
        if(Model is {} vm) await vm.BeginCorrectionAsync();
    }
    private void Fit_Click(object sender,RoutedEventArgs e){_fitMode=true;Fit();PreviewScroll.ScrollToHome();}
    private void Viewport_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        if(!_fitMode||_fitPending)return;_fitPending=true;
        Dispatcher.BeginInvoke(new Action(()=>{_fitPending=false;Fit();}));
    }
    private void Fit()
    {
        if (Model is { } vm && PreviewScroll.ViewportWidth > 50 && PreviewScroll.ViewportHeight > 50)
        {
            var bitmap = vm.PreviewImage as System.Windows.Media.Imaging.BitmapSource;
            _applyingFit=true;vm.Zoom = Math.Min((PreviewScroll.ViewportWidth - 34) / (bitmap?.Width ?? 640), (PreviewScroll.ViewportHeight - 34) / (bitmap?.Height ?? 400));_applyingFit=false;
        }
    }
    private void Preview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Model is { HasInvoice: true } vm) { _fitMode=false;vm.Zoom += e.Delta > 0 ? .08 : -.08; e.Handled = true; }
    }
    private void Pan_Start(object sender, MouseButtonEventArgs e)
    {
        if (Model?.HasInvoice != true) return;
        _dragPoint = e.GetPosition(PreviewScroll); _horizontal = PreviewScroll.HorizontalOffset; _vertical = PreviewScroll.VerticalOffset;
        PreviewScroll.CaptureMouse(); PreviewScroll.Cursor = Cursors.Hand;
    }
    private void Pan_Move(object sender, MouseEventArgs e)
    {
        if (_dragPoint is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(PreviewScroll);
        PreviewScroll.ScrollToHorizontalOffset(_horizontal - (point.X - start.X));
        PreviewScroll.ScrollToVerticalOffset(_vertical - (point.Y - start.Y));
    }
    private void Pan_End(object sender, MouseButtonEventArgs e) { _dragPoint = null; PreviewScroll.ReleaseMouseCapture(); PreviewScroll.Cursor = Cursors.Arrow; }
    private void Details_Toggled(object sender, RoutedEventArgs e)
    {
        if (DetailsReveal is null) return;
        DetailsBody.Measure(new Size(Math.Max(100, ActualWidth - 32), double.PositiveInfinity));
        DetailsBody.MaxHeight = Model?.IsCorrecting == true ? 420 : 220;
        var target = DetailsToggle.IsChecked == true ? Math.Min(Math.Min(Model?.IsCorrecting == true ? 420 : 180, Math.Max(90,ActualHeight*(Model?.IsCorrecting == true ? .7 : .34))), DetailsBody.DesiredSize.Height) : 0;
        // 从当前显示高度接续，快速反向点击也不排队；整个动画始终保留明确高度，结束不切回 Auto。
        var current = DetailsReveal.ActualHeight;
        var animation = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(220))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.HoldEnd };
        animation.Completed+=(_,_)=>{_fitMode=true;Dispatcher.BeginInvoke(new Action(()=>{Fit();PreviewScroll.ScrollToHome();}));};
        if (!SystemParameters.ClientAreaAnimation) { DetailsReveal.BeginAnimation(HeightProperty, null); DetailsReveal.Height = target;_fitMode=true;Dispatcher.BeginInvoke(new Action(Fit)); }
        else DetailsReveal.BeginAnimation(HeightProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }
}




