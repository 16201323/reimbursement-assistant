using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Reimbursement.Desktop.Checks;
internal static class ExportDialogChecks
{
    public static async Task RunAsync(string history,string badFile,string output)
    {
        Directory.CreateDirectory(output);var log=new StringBuilder();
        void Write(string s){log.AppendLine(s);File.WriteAllText(Path.Combine(output,"dialogs.txt"),log.ToString());}
        void Assert(bool condition,string s){Write((condition?"PASS ":"FAIL ")+s);if(!condition)throw new InvalidOperationException(s);}
        var window=new MainWindow{Left=-20000,Top=-20000,ShowInTaskbar=false};var vm=window.Model;
        int errors=0,success=0,failures=0;var seen=new HashSet<Window>();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
        timer.Tick+=(_,_)=>
        {
            foreach(var child in Application.Current.Windows.Cast<Window>().Where(w=>w!=window&&w.IsVisible).ToArray())
            {
                if(!seen.Add(child))continue;
                if(child.Title=="读取与识别异常")errors++;
                if(child is Views.ExportCompletedWindow)success++;
                if(child.Title=="报销单导出失败")failures++;
                Write("SHOWN "+child.Title);
                child.UpdateLayout();
                if(child.ActualWidth>0&&child.ActualHeight>0)
                {
                    var bmp=new RenderTargetBitmap((int)child.ActualWidth,(int)child.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(child);
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var f=File.Create(Path.Combine(output,$"dialog-{seen.Count}.png"));png.Save(f);
                }
                child.Close();
            }
        };
        try
        {
            window.Show();timer.Start();await vm.ReadHistoryAsync(history);await vm.ImportAsync([badFile]);await Task.Delay(200);
            Assert(errors>0&&vm.Issues.Count>0,"实际窗口显示导入异常，问题票已禁选");
            int oldErrors=errors;string target=Path.Combine(output,"exported.xlsx");await vm.ExportAsync(target);await Task.Delay(250);
            Assert(File.Exists(target)&&vm.LastExportPath==target,"14票真实导出已核验并发布最终文件");
            Assert(success==1,"实际显示一次导出成功窗口");Assert(errors==oldErrors,"实际成功导出后没有异常窗口");
            vm.Settings.Office="unsupported";await vm.ExportAsync(Path.Combine(output,"failure.xlsx"));await Task.Delay(200);
            Assert(failures==1&&errors==oldErrors&&success==1,"导出失败单独显示本次原因，不弹旧异常列表、不误报成功");
        }
        finally
        {
            timer.Stop();foreach(var child in Application.Current.Windows.Cast<Window>().Where(w=>w.Owner==window).ToArray())child.Close();
            await vm.ShutdownAsync();typeof(MainWindow).GetField("_allowClose",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(window,true);window.Close();
        }
    }
}
