using System.Text.Json;

internal static class Program
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static string Root = AppContext.BaseDirectory;
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<int,long> OwnedOffice = new();
    [STAThread]
    private static int Main(string[] args) => Run(args);
    public static int Run(string[] args)
    {
        if (args.Length != 1) return 2;
        try
        {
            var request = JsonSerializer.Deserialize<WorkerRequest>(File.ReadAllText(args[0]))!;
            using var parentMonitor = new System.Threading.Timer(_=>
            {
                if(request.ParentProcessId<=0||request.Mode=="apply-update")return;
                try{using var parent=System.Diagnostics.Process.GetProcessById(request.ParentProcessId);if(!parent.HasExited)return;}catch(ArgumentException){}
                foreach(var item in OwnedOffice)try{using var office=System.Diagnostics.Process.GetProcessById(item.Key);if(office.StartTime.ToUniversalTime().Ticks==item.Value&&new[]{"EXCEL","et","wps"}.Contains(office.ProcessName,StringComparer.OrdinalIgnoreCase))office.Kill();}catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                System.Diagnostics.Process.GetCurrentProcess().Kill();
            },null,2000,2000);
            Directory.CreateDirectory(request.WorkDirectory); Root = request.WorkDirectory;
            var result = WorkerOperations.Run(request);
            File.WriteAllText(args[0] + ".result.json", JsonSerializer.Serialize(result, Json));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(args[0] + ".result.json", JsonSerializer.Serialize(new WorkerResult(Error: ex.Message), Json));
            Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message); return 1;
        }
    }
    public static void Progress(string stage, int done, int total = 0) => Console.WriteLine(JsonSerializer.Serialize(new { type = "progress", stage, done, total }));
}
internal static class SelfTests
{
    public static void Assert(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
}
