using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Checks;

internal static class PackagingChecks
{
    public static async Task<string> RunAsync()
    {
        // 只在自包含发布自检时检查可执行更新助手；开发目录另需运行时文件。
        if(!WorkerClient.IsSingleFile)return "SKIP 开发目录的单文件更新助手检查\n";
        var helper=await WorkerClient.UpdateHelperAsync();
        if(Path.GetFullPath(helper)==Path.GetFullPath(Environment.ProcessPath!))throw new InvalidOperationException("更新助手仍占用原路径");
        string Hash(string p){using var f=File.OpenRead(p);return Convert.ToHexString(SHA256.HashData(f));}
        if(Hash(helper)!=Hash(Environment.ProcessPath!))throw new InvalidOperationException("助手副本不一致");
        var dir=Path.Combine(SettingsStore.Root,"Updates","Check-"+Guid.NewGuid());Directory.CreateDirectory(dir);
        var job=Path.Combine(dir,"job.json");
        await File.WriteAllTextAsync(job,JsonSerializer.Serialize(new WorkerRequest("discover",dir,Inputs:[])));
        var start=WorkerClient.WorkerStart(job,helper);start.RedirectStandardOutput=true;start.RedirectStandardError=true;
        using var p=Process.Start(start)??throw new IOException("助手启动失败");
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try{await p.WaitForExitAsync(timeout.Token);}catch{p.Kill(true);throw;}
        if(p.ExitCode!=0||!File.Exists(job+".result.json"))throw new InvalidOperationException("更新助手无法独立工作："+await stderr);
        _=await stdout;
        return "PASS 更新助手独立路径、完整摘要与独立后台进程（未连接发布服务器）\n";
    }
}
