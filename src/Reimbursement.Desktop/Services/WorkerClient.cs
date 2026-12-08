using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Reimbursement.Desktop.Services;

public sealed class WorkerClient
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int,(Process Process,Dictionary<int,long> Office)> Active = new();

    private static void CloseOwnedOffice(Process process,Dictionary<int,long> owned)
    {
        lock(owned)foreach(var item in owned)try{using var office=Process.GetProcessById(item.Key);if(office.StartTime.ToUniversalTime().Ticks==item.Value&&new[]{"EXCEL","et","wps"}.Contains(office.ProcessName,StringComparer.OrdinalIgnoreCase))office.Kill();}catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
    }
    public static async Task StopAllAsync()
    {
        foreach(var item in Active.Values.ToArray())
        {
            try{if(!item.Process.HasExited)item.Process.Kill(true);await item.Process.WaitForExitAsync();CloseOwnedOffice(item.Process,item.Office);}catch(InvalidOperationException){}
        }
    }
    public static string WorkerExecutable() => Environment.ProcessPath ?? throw new IOException("无法定位程序路径");
    public static bool IsSingleFile => typeof(WorkerClient).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute),false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>().Any(a=>a.Key=="SingleFileDistribution"&&a.Value=="true");
    public static ProcessStartInfo WorkerStart(string job,string? executable=null)
    {
        var start=new ProcessStartInfo(executable??WorkerExecutable()){UseShellExecute=false,CreateNoWindow=true};
        start.ArgumentList.Add("--worker");start.ArgumentList.Add(job);return start;
    }
    public static async Task<string> UpdateHelperAsync()
    {
        var source=WorkerExecutable();
        await using var input=File.OpenRead(source);
        var hash=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(input));
        var dir=Path.Combine(SettingsStore.Root,"Updates","Helpers",hash);Directory.CreateDirectory(dir);
        var target=Path.Combine(dir,"UpdateHelper.exe");
        if(!File.Exists(target))
        {
            input.Position=0;var temp=target+"."+Guid.NewGuid()+".tmp";
            await using(var output=File.Create(temp))await input.CopyToAsync(output);
            try{File.Move(temp,target);}catch(IOException){if(!File.Exists(target))throw;File.Delete(temp);}
        }
        await using var saved=File.OpenRead(target);
        if(Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(saved))!=hash)throw new InvalidDataException("更新助手摘要不匹配");
        return target;
    }
    public async Task<WorkerResult> RunAsync(WorkerRequest request, CancellationToken token, Action<string,int,int>? progress = null)
    {
        Directory.CreateDirectory(request.WorkDirectory);
        var job=Path.Combine(request.WorkDirectory,Guid.NewGuid().ToString("N")+".job.json");
        await File.WriteAllTextAsync(job,JsonSerializer.Serialize(request with { ParentProcessId = Environment.ProcessId }),token);

        var info=WorkerStart(job);info.RedirectStandardOutput=true;info.RedirectStandardError=true;
        using var process=Process.Start(info)??throw new IOException("无法启动处理进程");
        var owned=new Dictionary<int,long>();long lastProgress=Environment.TickCount64;
        Active[process.Id]=(process,owned);
        var read=Task.Run(async()=>
        {
            while(await process.StandardOutput.ReadLineAsync() is { } line)
            {
                Interlocked.Exchange(ref lastProgress,Environment.TickCount64);
                try
                {
                    using var json=JsonDocument.Parse(line);var root=json.RootElement;
                    if(root.GetProperty("type").GetString()=="office"&&root.GetProperty("owned").GetBoolean())lock(owned)owned[root.GetProperty("pid").GetInt32()]=root.GetProperty("started").GetInt64();
                    else if(root.GetProperty("type").GetString()=="progress")progress?.Invoke(root.GetProperty("stage").GetString()!,root.GetProperty("done").GetInt32(),root.GetProperty("total").GetInt32());
                }catch(JsonException){}catch(KeyNotFoundException){}
            }
        });
        var errors=process.StandardError.ReadToEndAsync();
        var exit=process.WaitForExitAsync();
        try
        {
            var timeout=Math.Max(15,SettingsStore.Load().NoProgressTimeoutSeconds)*1000L;
            while(!exit.IsCompleted)
            {
                token.ThrowIfCancellationRequested();
                if(Environment.TickCount64-Interlocked.Read(ref lastProgress)>timeout)throw new TimeoutException("处理进程长时间无响应，可重新识别或重试");
                await Task.WhenAny(exit,Task.Delay(200,token));
            }
            await exit;await read;
            var result=JsonSerializer.Deserialize<WorkerResult>(await File.ReadAllTextAsync(job+".result.json",token))!;
            if(process.ExitCode!=0||result.Error!=null)
            {
                var details=await errors;
                LocalFiles.Log("工作进程失败："+request.Mode,new InvalidDataException(string.IsNullOrWhiteSpace(details)?result.Error:details));
                throw new InvalidDataException(result.Error??"处理进程异常退出");
            }
            return result;
        }
        catch
        {
            if(!process.HasExited)process.Kill(true);
            await process.WaitForExitAsync();
            CloseOwnedOffice(process,owned);
            throw;
        }
        finally { Active.TryRemove(process.Id,out _);_=await errors; }
    }
}

