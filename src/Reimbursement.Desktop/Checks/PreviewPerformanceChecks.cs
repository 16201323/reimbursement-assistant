using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

internal static class PreviewPerformanceChecks
{
    public static async Task<string> RunAsync(string cases, string output)
    {
        Directory.CreateDirectory(output);var text=new StringBuilder();
        void Log(string value){text.AppendLine(value);File.WriteAllText(Path.Combine(output,"preview-performance.txt"),text.ToString());}
        var inputs=JsonSerializer.Deserialize<List<Invoice>>(File.ReadAllText(cases))!.Where(i=>i.Amount>0).Take(2).ToArray();
        var vm=new MainViewModel();MainWindow? window=null;
        async Task WaitPreview()
        {
            var watch=Stopwatch.StartNew();
            while(vm.IsPreviewBusy && watch.ElapsedMilliseconds<15000)await Task.Delay(10);
            if(vm.IsPreviewBusy || vm.PreviewImage==null)throw new InvalidOperationException("PDF预览未就绪："+vm.PreviewMessage);
        }
        int Jobs()
        {
            var directory=(string)typeof(MainViewModel).GetField("_taskDirectory",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(vm)!;
            return Directory.EnumerateFiles(directory,"*.job.json").Count(f=>{using var json=JsonDocument.Parse(File.ReadAllText(f));return json.RootElement.GetProperty("Mode").GetString()=="preview";});
        }
        try
        {
            vm.Year=int.Parse(inputs[0].Date[..4]);vm.Month=int.Parse(inputs[0].Date.Substring(5,2));
            string first=Path.Combine(output,"monthly.pdf"),second=Path.Combine(output,"substitute.pdf");
            File.Copy(inputs[0].Path,first,true);File.Copy(inputs[1].Path,second,true);
            await vm.ImportAsync([first]);await WaitPreview();var monthlyImage=vm.PreviewImage;
            vm.ActivePurpose=InvoicePurposes.Substitute;await vm.ImportAsync([second]);await WaitPreview();var substituteImage=vm.PreviewImage;
            window=new MainWindow{DataContext=vm,Width=1440,Height=900,Left=-20000,Top=-20000,ShowInTaskbar=false};window.Show();await Task.Delay(100);await WaitPreview();
            int before=Jobs();bool same=true;var times=new List<double>();
            for(int i=0;i<6;i++)
            {
                var watch=Stopwatch.StartNew();vm.ActivePurpose=i%2==0?InvoicePurposes.Monthly:InvoicePurposes.Substitute;
                double synchronous=watch.Elapsed.TotalMilliseconds;await WaitPreview();times.Add(watch.Elapsed.TotalMilliseconds);
                same &= ReferenceEquals(vm.PreviewImage,i%2==0?monthlyImage:substituteImage);
                Log($"SWITCH {i+1}: setter={synchronous:F2}ms, preview-ready={watch.Elapsed.TotalMilliseconds:F2}ms");
            }
            int extra=Jobs()-before;
            Log($"Preview jobs before={before}, after={Jobs()}, repeated-render-jobs={extra}; same-image={same}; mean-ready={times.Average():F2}ms");
            if(extra!=0 || !same)throw new InvalidOperationException("已预览的PDF在页签往返时重复启动渲染，未复用同一预览图");
            Log("PASS 热切换不启动渲染进程且复用已有图像");
            File.SetLastWriteTimeUtc(first,File.GetLastWriteTimeUtc(first).AddMinutes(1));
            int invalidationBefore=Jobs();vm.ActivePurpose=InvoicePurposes.Monthly;await WaitPreview();
            if(Jobs()!=invalidationBefore+1 || ReferenceEquals(vm.PreviewImage,monthlyImage))throw new InvalidOperationException("PDF变化后错误复用旧预览");
            Log("PASS 本地PDF变动后重新渲染，避免陈旧预览");
            var cache=new Services.PreviewImageCache(16);
            var imageA=BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[16],8);imageA.Freeze();
            var keyA=Services.PreviewImageCache.Key(first,1);var keyB=Services.PreviewImageCache.Key(second,1);
            cache.Put(keyA,imageA);cache.Put(keyB,imageA);
            if(cache.TryGet(keyA,out _) || !cache.TryGet(keyB,out _))throw new InvalidOperationException("预览缓存未按内存预算淘汰旧图");
            if(cache.TryGet(Services.PreviewImageCache.Key(second,2),out _))throw new InvalidOperationException("不同PDF页错误共用缓存");
            cache.Clear();if(cache.TryGet(keyB,out _))throw new InvalidOperationException("清理缓存后仍保留图像");
            Log("PASS 缓存内存预算、页码隔离与清理");
            var oldTaskImage=vm.PreviewImage;vm.NewTask();vm.Year=int.Parse(inputs[0].Date[..4]);vm.Month=int.Parse(inputs[0].Date.Substring(5,2));
            await vm.ImportAsync([first]);await WaitPreview();
            if(Jobs()!=1 || ReferenceEquals(vm.PreviewImage,oldTaskImage))throw new InvalidOperationException("新建任务未释放旧预览缓存");
            Log("PASS 新建任务清空旧缓存并重新建立独立预览");
            return text.ToString();
        }
        finally {if(window!=null){window.DataContext=new MainViewModel(true);window.Close();}await vm.ShutdownAsync();}
    }
}
