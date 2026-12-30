using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UpsCheck
{
    internal sealed class Release
    {
        public const int Limit=12*1024*1024;
        public Version Version;
        public int Length;
        public string Hash;
        public byte[] Manifest;

        public static string Key()
        {
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("release.public.xml"))
            using (var r=new StreamReader(stream)) return r.ReadToEnd();
        }

        public static Release Parse(byte[] bytes,string key)
        {
            if (bytes==null || bytes.Length>4096) throw new InvalidDataException("Неверная длина манифеста.");
            string document=Encoding.ASCII.GetString(bytes);
            var f=document.Split('\n');
            Version version;
            int length;
            if (f.Length!=5 || f[0]!="UPSCheck-1" || !Version.TryParse(f[1],out version) ||
                version.Revision!=0 || version.ToString()!=f[1] ||
                !int.TryParse(f[2],NumberStyles.None,CultureInfo.InvariantCulture,out length) || length<1024 || length>Limit ||
                !Regex.IsMatch(f[3],@"\A[0-9A-F]{64}\z") || !Regex.IsMatch(f[4],@"\A[A-Za-z0-9+/]{512}\z"))
                throw new InvalidDataException("Описание выпуска повреждено.");
            byte[] signed=Encoding.ASCII.GetBytes(string.Join("\n",f,0,4));
            using (var rsa=new RSACryptoServiceProvider(3072))
            {
                rsa.PersistKeyInCsp=false;
                rsa.FromXmlString(key);
                if (rsa.KeySize!=3072 || !rsa.VerifyData(signed,"SHA256",Convert.FromBase64String(f[4])))
                    throw new InvalidDataException("Подпись выпуска недействительна.");
            }
            return new Release { Version=version,Length=length,Hash=f[3],Manifest=bytes };
        }

        public void Verify(Stream file)
        {
            if(file.Length!=Length) throw new InvalidDataException("Размер приложения не совпадает с подписанным.");
            file.Position=0;
            using(var sha=SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=Hash)
                    throw new InvalidDataException("Содержимое приложения не совпадает с подписанным.");
        }

        public void VerifyFile(string path)
        {
            using (var f=File.OpenRead(path)) Verify(f);
            if (AssemblyName.GetAssemblyName(path).Version!=Version)
                throw new InvalidDataException("Версия приложения не соответствует выпуску.");
        }
    }

    internal static class Updates
    {
        public const string Site="https://github.com/Sunkist228/UPSCheck/releases";
        public static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
        public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UPSCheck","Updates");
        public static readonly string ErrorFile=Path.Combine(Root,"error.txt");
        static string Pref { get {return Path.Combine(Root,"disabled");} }
        static string Stamp { get {return Path.Combine(Root,"checked");} }
        public static bool Enabled
        {
            get {return !File.Exists(Pref);}
            set
            {
                Directory.CreateDirectory(Root);
                if (value) File.Delete(Pref);
                else File.WriteAllText(Pref,"Manual updates");
            }
        }
        public static bool Due()
        {
            var elapsed=DateTime.UtcNow-File.GetLastWriteTimeUtc(Stamp);
            return Enabled && (elapsed<TimeSpan.Zero || elapsed>=TimeSpan.FromDays(1));
        }

        static byte[] Download(string url,int max)
        {
            var uri=new Uri(url);
            for (int i=0;i<6;i++)
            {
                if (uri.Scheme!="https" || !uri.IsDefaultPort || (uri.Host!="github.com" &&
                    !uri.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Неожиданный адрес загрузки.");
                var req=(HttpWebRequest)WebRequest.Create(uri);
                req.AllowAutoRedirect=false;
                req.UserAgent="UPSCheck";
                req.Timeout=15000;
                req.ReadWriteTimeout=15000;
                req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using (var response=(HttpWebResponse)req.GetResponse())
                {
                    if ((int)response.StatusCode>=300 && (int)response.StatusCode<400)
                    {
                        uri=new Uri(uri,response.Headers["Location"]);
                        continue;
                    }
                    if (response.StatusCode!=HttpStatusCode.OK || response.ContentLength>max)
                        throw new InvalidDataException("Неожиданный ответ GitHub.");
                    using(var stream=response.GetResponseStream())
                    using(var memory=new MemoryStream())
                    {
                        var buffer=new byte[32768];
                        int n;
                        while ((n=stream.Read(buffer,0,buffer.Length))>0)
                        {
                            if (memory.Length+n>max) throw new InvalidDataException("Размер загрузки превышен.");
                            memory.Write(buffer,0,n);
                        }
                        return memory.ToArray();
                    }
                }
            }
            throw new InvalidDataException("Не удалось получить выпуск с GitHub.");
        }

        public static Release Latest()
        {
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            return Release.Parse(Download(Site+"/latest/download/UPSCheck.update",4096),Release.Key());
        }
        public static byte[] Fetch(Release release)
        {
            var data=Download(Site+"/download/v"+release.Version.ToString(3)+"/UPSCheck.exe",release.Length);
            using (var memory=new MemoryStream(data)) release.Verify(memory);
            return data;
        }

        internal static string Stage(Release release,byte[] bytes,string folder)
        {
            using (var memory=new MemoryStream(bytes)) release.Verify(memory);
            string staging=Path.Combine(folder,"release-"+release.Version+"-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            var exe=Path.Combine(staging,"UPSCheck.exe");
            File.WriteAllBytes(Path.Combine(staging,"UPSCheck.update"),release.Manifest);
            using(var stream=new FileStream(exe,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                stream.Write(bytes,0,bytes.Length);
            release.VerifyFile(exe);
            return exe;
        }

        public static string Check()
        {
            var release=Latest();
            Directory.CreateDirectory(Root);
            if (release.Version<=Current)
            {
                File.WriteAllText(Stamp,DateTime.UtcNow.ToString("o"));
                return null;
            }
            return Stage(release,Fetch(release),Root);
        }

        internal static Release Validate(string path)
        {
            string file=Path.Combine(Path.GetDirectoryName(path),"UPSCheck.update");
            if (new FileInfo(file).Length>4096) throw new InvalidDataException("Слишком большой манифест.");
            var release=Release.Parse(File.ReadAllBytes(file),Release.Key());
            release.VerifyFile(path);
            return release;
        }

        static Process Start(string path,string args)
        {
            return Process.Start(new ProcessStartInfo {FileName=path,Arguments=args,UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)});
        }

        public static void Launch(string pending,bool restart)
        {
            using (var locked=File.OpenRead(pending))
            {
                var release=Validate(pending);
                if (release.Version<=Current) throw new InvalidOperationException("Уже установлена эта или более новая версия.");
                var target=Assembly.GetExecutingAssembly().Location;
                string args="--install-update "+Process.GetCurrentProcess().Id+" \""+target+"\" "+(restart?"restart":"exit");
                using(var child=Start(pending,args)) {}
            }
        }

        internal static bool Healthy(string path)
        {
            using (var child=Start(path,"--health"))
                return child.WaitForExit(20000) && child.ExitCode==0;
        }

        internal static void Replace(string source,string target,Release release,Func<string,bool> check)
        {
            string path=Path.GetFullPath(target);
            if (!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\") ||
                (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Обновление доступно для обычного EXE на локальном диске.");
            var old=AssemblyName.GetAssemblyName(path);
            if (old.Name!="UPSCheck" || old.Version>=release.Version || FileVersionInfo.GetVersionInfo(path).ProductName!="UPSCheck")
                throw new InvalidDataException("Замена допускается только для более ранней версии UPSCheck.");
            release.VerifyFile(source);
            var staged=path+"."+Guid.NewGuid().ToString("N")+".new";
            var backup=path+"."+Guid.NewGuid().ToString("N")+".bak";
            try
            {
                File.Copy(source,staged,false);
                release.VerifyFile(staged);
                File.Replace(staged,path,backup);
                try
                {
                    using (var locked=File.OpenRead(path))
                    {
                        release.Verify(locked);
                        if (!check(path)) throw new InvalidDataException("Новая версия не прошла проверку запуска.");
                    }
                }
                catch
                {
                    File.Replace(backup,path,null);
                    throw;
                }
            }
            finally { if(File.Exists(staged)) File.Delete(staged); }
        }

        public static int Install(string[] args)
        {
            try
            {
                if (args.Length!=4 || (args[3]!="restart" && args[3]!="exit")) return 1;
                string source=Assembly.GetExecutingAssembly().Location;
                string target=Path.GetFullPath(args[2]);
                var release=Validate(source);
                int parent=int.Parse(args[1],CultureInfo.InvariantCulture);
                Process host=null;
                try {host=Process.GetProcessById(parent);} catch (ArgumentException) {}
                if (host!=null)
                using (host)
                    if (!host.WaitForExit(30000)) throw new IOException("Программа ещё не закрыта.");
                Thread.Sleep(300);
                Replace(source,target,release,Healthy);
                if (File.Exists(ErrorFile)) File.Delete(ErrorFile);
                if (args[3]=="restart") using (var next=Start(target,"")) {}
                return 0;
            }
            catch(Exception e)
            {
                try { Directory.CreateDirectory(Root); File.WriteAllText(ErrorFile,e.GetBaseException().Message); } catch (Exception) {}
                return 1;
            }
        }
    }
}
