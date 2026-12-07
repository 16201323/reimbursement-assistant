namespace Reimbursement.Desktop;

internal static class Bootstrap
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==1&&args[0]=="--self-test-updates")
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
            try{Console.WriteLine(Checks.UpdateChecks.Run());Console.WriteLine(Checks.GitHubUpdateChecks.RunAsync().GetAwaiter().GetResult());return 0;}
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
        if(args.Length==2&&args[0]=="--verify-update-manifest")
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
            try
            {
                var manifest=System.Text.Json.JsonSerializer.Deserialize<ViewModels.ReleaseManifest>(File.ReadAllText(args[1]))!;
                using var key=System.Security.Cryptography.RSA.Create();key.ImportFromPem(SettingsStore.Load().UpdatePublicKeyPem);
                if(!key.VerifyData(ViewModels.UpdateViewModel.SigningBytes(manifest),Convert.FromBase64String(manifest.Signature),System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1))throw new InvalidDataException("Manifest signature invalid");
                if(manifest.Channel=="stable")ViewModels.UpdateViewModel.VerifyRelease(manifest,SettingsStore.Load().UpdatePublicKeyPem);
                Console.WriteLine("PASS signature; channel="+manifest.Channel+"; online-update-eligible="+(manifest.Channel=="stable"));return 0;
            }
            catch(Exception ex){Console.WriteLine(ex.Message);return 1;}
        }
        if(args.Length==2&&args[0]=="--update-probe")
        {
            try{var app=new App();app.InitializeComponent();_ = SettingsStore.Load();File.WriteAllText(args[1],"ready");return 0;}
            catch{return 1;}
        }
        if(args.Length==1&&args[0]=="--check-updates")
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
            var updates=new ViewModels.UpdateViewModel();updates.CheckRealAsync().GetAwaiter().GetResult();
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{updates.StatusText,updates.HasNewVersion,updates.LatestVersion,updates.CurrentChannelText}));
            return updates.StatusText.StartsWith("未能检查")||updates.StatusText.Contains("频率受限")?1:0;
        }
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
