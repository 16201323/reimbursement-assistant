namespace Reimbursement.Desktop;

internal static class Bootstrap
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--worker")
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
            Console.SetError(new StreamWriter(Console.OpenStandardError()){AutoFlush=true});
            return global::Program.Run(args[1..]);
        }
        App.Main();
        return Environment.ExitCode;
    }
}
