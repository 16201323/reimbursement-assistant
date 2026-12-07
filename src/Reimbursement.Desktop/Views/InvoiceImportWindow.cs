using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Reimbursement.Desktop.Views;

public sealed class InvoiceImportWindow : Window
{
    private sealed record Entry(string Name,string Kind,string Path);
    private readonly TextBox _address=new(){MinWidth=250};
    private readonly ListView _items=new(){SelectionMode=SelectionMode.Extended};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly Button _import=new(){Content="导入选中项",Padding=new Thickness(18,8,18,8)};
    private string _folder="";private int _generation;
    public string[] SelectedPaths => _items.SelectedItems.Cast<Entry>().Select(e=>e.Path).ToArray();
    internal string[] VisiblePaths => _items.Items.Cast<Entry>().Select(e=>e.Path).ToArray();
    internal void SelectAllForCheck(){_items.SelectAll();}
    public InvoiceImportWindow()
    {
        Title="导入发票 · PDF / ZIP / 文件夹";Width=850;Height=580;MinWidth=620;MinHeight=420;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel{Margin=new Thickness(20)};Content=root;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        top.Children.Add(new TextBlock{Text="文件和文件夹可混合选中；双击文件夹进入，按 Ctrl / Shift 多选。",Margin=new Thickness(0,0,0,12)});
        var bar=new DockPanel{Margin=new Thickness(0,0,0,12)};top.Children.Add(bar);
        var up=new Button{Content="上一级",Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,8,0)};up.Click+=async(_,_)=>await NavigateAsync(Directory.GetParent(_folder)?.FullName??_folder);bar.Children.Add(up);
        var drives=new ComboBox{ItemsSource=Directory.GetLogicalDrives(),Width=75,Margin=new Thickness(0,0,8,0)};drives.SelectionChanged+=async(_,_)=>{if(drives.SelectedItem is string drive)await NavigateAsync(drive);};bar.Children.Add(drives);
        var go=new Button{Content="打开",Padding=new Thickness(12,6,12,6),Margin=new Thickness(8,0,0,0)};DockPanel.SetDock(go,Dock.Right);bar.Children.Add(go);go.Click+=async(_,_)=>await NavigateAsync(_address.Text);bar.Children.Add(_address);
        _address.KeyDown+=async(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;await NavigateAsync(_address.Text);}};
        var bottom=new DockPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var cancel=new Button{Content="取消",Padding=new Thickness(16,8,16,8),IsCancel=true,Margin=new Thickness(8,0,0,0)};DockPanel.SetDock(cancel,Dock.Right);bottom.Children.Add(cancel);
        DockPanel.SetDock(_import,Dock.Right);bottom.Children.Add(_import);_import.Click+=(_,_)=>Commit();bottom.Children.Add(_status);
        var view=new GridView();view.Columns.Add(new GridViewColumn{Header="名称",Width=550,DisplayMemberBinding=new System.Windows.Data.Binding("Name")});view.Columns.Add(new GridViewColumn{Header="类型",Width=130,DisplayMemberBinding=new System.Windows.Data.Binding("Kind")});_items.View=view;root.Children.Add(_items);
        _items.SelectionChanged+=(_,_)=>{_import.IsEnabled=_items.SelectedItems.Count>0;_status.Text=$"已选 {_items.SelectedItems.Count} 项";};
        _items.MouseDoubleClick+=async(_,_)=>{if(_items.SelectedItem is Entry entry){if(Directory.Exists(entry.Path))await NavigateAsync(entry.Path);else Commit();}};
        Loaded+=async(_,_)=>await NavigateAsync(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
    }
    internal async Task NavigateAsync(string path)
    {
        int generation=++_generation;_import.IsEnabled=false;_status.Text="正在读取…";
        try
        {
            var full=Path.GetFullPath(path);
            var entries=await Task.Run(()=>Directory.EnumerateFileSystemEntries(full).Where(p=>Directory.Exists(p)||Path.GetExtension(p).Equals(".pdf",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(p).Equals(".zip",StringComparison.OrdinalIgnoreCase)).Select(p=>new Entry(Path.GetFileName(p),Directory.Exists(p)?"文件夹":Path.GetExtension(p).TrimStart('.').ToUpperInvariant(),p)).OrderBy(e=>e.Kind!="文件夹").ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ToArray());
            if(generation!=_generation)return;_folder=full;_address.Text=full;_items.ItemsSource=entries;_status.Text=$"共 {entries.Length} 项，文件夹将递归导入";
        }
        catch(Exception ex){if(generation==_generation)_status.Text="无法打开此路径："+ex.Message;}
    }
    private void Commit(){if(SelectedPaths.Length>0)DialogResult=true;}
}


