using System.Diagnostics;
using System.IO;

namespace Reimbursement.Desktop.Services;

public static class LocalFiles
{
    public static string NewTaskDirectory()
    {
        var path=Path.Combine(SettingsStore.Root,"Tasks",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path,"owner.json"),System.Text.Json.JsonSerializer.Serialize(new{Pid=Environment.ProcessId,Started=Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks}));return path;
    }
    public static void CleanupAbandonedTasks()
    {
        var root=Path.GetFullPath(Path.Combine(SettingsStore.Root,"Tasks"));if(!Directory.Exists(root))return;
        foreach(var directory in Directory.EnumerateDirectories(root))try
        {
            var path=Path.GetFullPath(directory);if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)continue;
            var marker=Path.Combine(path,"owner.json");if(!File.Exists(marker))continue;
            using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(marker));bool alive=false;
            try{using var owner=Process.GetProcessById(json.RootElement.GetProperty("Pid").GetInt32());alive=owner.StartTime.ToUniversalTime().Ticks==json.RootElement.GetProperty("Started").GetInt64();}catch(ArgumentException){}
            if(!alive)Directory.Delete(path,true);
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Text.Json.JsonException){}catch(System.ComponentModel.Win32Exception){}
    }
    public static string Template()
    {
        var path=Path.Combine(SettingsStore.Root,"Templates","默认报销模板.xlsx");
        if(!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var resource=typeof(LocalFiles).Assembly.GetManifestResourceStream("DefaultTemplate.xlsx")??throw new FileNotFoundException("内置报销模板缺失");
            using var output=new FileStream(path,FileMode.CreateNew);resource.CopyTo(output);
        }
        return path;
    }
    public static void Open(string? path,bool folder=false)
    {
        if(string.IsNullOrEmpty(path)||!File.Exists(path)&&!Directory.Exists(path))throw new FileNotFoundException("文件尚未解出、已移动或不存在",path);
        if(folder && File.Exists(path))Process.Start(new ProcessStartInfo("explorer.exe",$"/select,\"{path}\""){UseShellExecute=true});
        else Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
    }
    public static void Log(string phase,Exception? error=null)
    {
        var root=Path.Combine(SettingsStore.Root,"Logs");Directory.CreateDirectory(root);
        var path=Path.Combine(root,DateTime.Now.ToString("yyyy-MM-dd")+".log");
        // 不记录完整票面、公司账号和工作进程 JSON。
        File.AppendAllText(path,$"{DateTime.Now:O} {phase} {error}\n");
        foreach(var old in Directory.EnumerateFiles(root,"*.log").Where(f=>File.GetLastWriteTime(f)<DateTime.Now.AddDays(-30)))try{File.Delete(old);}catch(IOException){}
    }
}
