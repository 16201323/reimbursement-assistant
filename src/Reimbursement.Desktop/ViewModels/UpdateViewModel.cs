using Reimbursement.Desktop.Infrastructure;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.ViewModels;

// 演示状态与真实GitHub更新分离，真实更新仅允许正式版。
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly bool _demo;
    public string CurrentChannel => typeof(UpdateViewModel).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute),false).Cast<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a=>a.Key=="ReleaseChannel")?.Value??"preview";
    public string CurrentChannelText => CurrentChannel=="stable"?"正式版":"测试版";
    public string CurrentVersion => _demo ? "0.1.0 · UI 原型" : typeof(UpdateViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.2.0";
    public string LatestVersion => _demo ? "0.2.0（演示）" : _release?.Version ?? "";
    public string ReleaseNotes => _demo ? "改进发票核对布局\n优化中文可读性与键盘操作\n新增可选更新入口" : _release?.Notes ?? "";
    // 关于弹窗展示并支持一键复制的安装包下载地址：
    // 检查到正式版更新时优先显示该版本 exe 的直链（_release.Url，已校验属于本仓库）；
    // 尚未检查或当前已是最新时，回退到 GitHub releases/latest 页面，便于手动下载或分享。
    public string DownloadUrl
    {
        get
        {
            if(!string.IsNullOrEmpty(_release?.Url)) return _release.Url;
            try
            {
                var repo=_settings().UpdateRepository;
                return string.IsNullOrWhiteSpace(repo) ? string.Empty : $"https://github.com/{repo}/releases/latest";
            }
            catch{return string.Empty;}
        }
    }
    public string[] Outcomes { get; } = ["发现新版", "已是最新", "检查失败", "校验失败"];
    private string _outcome = "发现新版";
    public string Outcome { get => _outcome; set => Set(ref _outcome, value); }
    private string _status = "尚未检查";
    public string StatusText => _status;
    public bool IsChecking { get; private set; }
    public bool IsDownloading { get; private set; }
    public bool IsReady { get; private set; }
    public bool HasNewVersion { get; private set; }
    public bool ShowBanner { get; private set; }
    public double DownloadProgress { get; private set; }
    private bool _deferred;
    private bool _manual;
    public RelayCommand CheckCommand { get; }
    public RelayCommand DownloadCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand LaterCommand { get; }
    // 关于弹窗「复制链接」按钮：把 DownloadUrl 写入系统剪贴板
    public RelayCommand CopyUrlCommand { get; }
    public UpdateViewModel(bool demo = false)
    {
        _demo=demo;
        CheckCommand = new(_ => Check(Outcome), _ => !IsChecking && !IsDownloading);
        DownloadCommand = new(_ => BeginDownload(), _ => HasNewVersion && !IsDownloading && !IsChecking && !IsReady);
        CancelCommand = new(_ => CancelDownload(), _ => IsDownloading);
        LaterCommand = new(_ => Later(), _ => ShowBanner);
        CopyUrlCommand = new(_ => CopyUrl());
    }
    // 把当前下载地址复制到剪贴板，并用状态文字给出反馈（成功/失败）
    private void CopyUrl()
    {
        var url=DownloadUrl;
        if(string.IsNullOrEmpty(url)){_status="暂无可复制的下载地址，请先检查更新";Refresh();return;}
        try
        {
            System.Windows.Clipboard.SetText(url);
            _status="已复制下载地址到剪贴板";
        }
        catch(System.Exception ex)
        {
            _status="复制失败，请手动选中地址复制："+UserMessage.From(ex);
        }
        Refresh();
    }
    private void Refresh() { Notify(string.Empty); System.Windows.Input.CommandManager.InvalidateRequerySuggested(); }
    public void Check(string outcome, bool manual = true)
    {
        if(!_demo){_=CheckRealAsync(manual);return;}
        if (IsDownloading) return;
        Outcome = outcome; _manual = manual; IsChecking = true; IsReady = false; HasNewVersion = false; ShowBanner = false;
        _status = "正在后台检查更新（演示）…"; Refresh();
    }
    public void Tick()
    {
        if(!_demo)return;
        if (IsChecking)
        {
            IsChecking = false;
            HasNewVersion = Outcome is "发现新版" or "校验失败";
            ShowBanner = HasNewVersion && (_manual || !_deferred);
            _status = Outcome switch { "检查失败" => "未能检查更新 · 离线演示，可手动重试", "已是最新" => "已是最新版本（演示）", _ => "发现新版本 0.2.0（演示）" };
            Refresh();
        }
        else if (IsDownloading)
        {
            DownloadProgress = Math.Min(100, DownloadProgress + 20);
            if (DownloadProgress >= 100)
            {
                IsDownloading = false; IsReady = Outcome != "校验失败";
                _status = IsReady ? "更新已准备好（演示），等待用户安装" : "安装包校验失败（演示），已禁止安装";
            }
            else _status = $"正在下载更新（演示） {DownloadProgress:0}% · 不影响当前任务";
            Refresh();
        }
    }
    public void BeginDownload()
    {
        if(!_demo){_=DownloadRealAsync();return;}
        if (!HasNewVersion || IsChecking || IsDownloading || IsReady) return;
        IsDownloading = true; DownloadProgress = 0; _status = "正在下载更新（演示） 0%"; Refresh();
    }
    public void CancelDownload() { if (!IsDownloading) return; if(!_demo){_downloadCancellation?.Cancel();return;} IsDownloading = false; _status = "已取消下载，可继续使用当前版本"; Refresh(); }
    public void Later() { _deferred = true; ShowBanner = false; Refresh(); }
}
