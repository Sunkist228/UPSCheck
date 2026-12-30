using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UpsCheck;

partial class Tests
{
    static bool Rejected(Action action)
    {
        try {action();return false;}
        catch(InvalidDataException){return true;}
        catch(CryptographicException){return true;}
    }
    static void UpdateTests()
    {
        using (var rsa=new RSACryptoServiceProvider(3072))
        using (var sha=SHA256.Create())
        {
            rsa.PersistKeyInCsp=false;
            byte[] binary=File.ReadAllBytes("bin/UPSCheck.exe");
            string message="UPSCheck-1\n"+Updates.Current+"\n"+binary.Length+"\n"+BitConverter.ToString(sha.ComputeHash(binary)).Replace("-","");
            string signature=Convert.ToBase64String(rsa.SignData(Encoding.ASCII.GetBytes(message),"SHA256"));
            byte[] manifest=Encoding.ASCII.GetBytes(message+"\n"+signature);
            var key=rsa.ToXmlString(false);
            var r=Release.Parse(manifest,key);
            r.VerifyFile("bin/UPSCheck.exe");
            Check(r.Version==Updates.Current,"manifest version");
            Check(Rejected(()=>Release.Parse(manifest,Release.Key())),"other signer rejected");
            manifest[11]=48;
            Check(Rejected(()=>Release.Parse(manifest,key)),"changed manifest rejected");
            binary[100]^=1;
            Check(Rejected(()=>r.Verify(new MemoryStream(binary))),"different app rejected");
            Check(Rejected(()=>r.Verify(new MemoryStream(new byte[333]))),"truncated download rejected");
            Check(Rejected(()=>Updates.Replace("bin/UPSCheck.exe","bin/UPSCheck.exe",r,Updates.Healthy)),"cannot reinstall same version");
            string dir="artifacts/upgrade-"+Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(dir);
            string fixture=Path.GetFullPath(Path.Combine(dir,"UPSCheck.exe"));
            using (var compiler=new Microsoft.CSharp.CSharpCodeProvider())
            {
                var options=new System.CodeDom.Compiler.CompilerParameters {GenerateExecutable=true,OutputAssembly=fixture};
                var result=compiler.CompileAssemblyFromSource(options,
                    "using System.Reflection;[assembly: AssemblyVersion(\"1.1.0.0\")][assembly: AssemblyProduct(\"UPSCheck\")]class Old{static void Main(){}}");
                Check(!result.Errors.HasErrors,"older version fixture");
            }
            Check(Rejected(()=>Updates.Replace("bin/UPSCheck.exe",fixture,r,x=>false)),"startup rejected");
            Check(System.Reflection.AssemblyName.GetAssemblyName(fixture).Version==new Version("1.1.0.0"),"rollback restored previous app");
            Updates.Replace("bin/UPSCheck.exe",fixture,r,Updates.Healthy);
            r.VerifyFile(fixture);
            Check(File.Exists(fixture),"atomic upgrade");
        }
    }

    static int VerifyRelease(bool online)
    {
        string path=Path.GetFullPath("dist/UPSCheck.exe");
        if (online)
        {
            var latest=Updates.Latest();
            path=Updates.Stage(latest,Updates.Fetch(latest),"artifacts/verified");
        }
        var release=Updates.Validate(path);
        if (!Updates.Healthy(Path.GetFullPath(path))) throw new Exception("Startup failed");
        Console.WriteLine("Verified UPSCheck "+release.Version+" "+release.Hash);
        return 0;
    }
}
