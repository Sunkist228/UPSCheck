using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace UpsCheck
{
    internal static class Batch
    {
        public static string DefaultDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UPSCheck","History"); }
        }

        public static int Check(string folder, Mode mode, bool nut=false)
        {
            var archive = new Archive(folder);
            var devices = new List<ISource>();
            try
            {
                if (nut)
                {
                    foreach (string name in Nut.Names()) devices.Add(new Nut(name));
                }
                else foreach (var endpoint in Endpoint.List())
                {
                    var hid = endpoint.Open();
                    if (hid!=null) devices.Add(hid);
                }
                if (devices.Count==0) return 2;
                int result=0;
                Parallel.ForEach(devices,hid=>
                {
                    var run=new Run {Device=hid.Info,Started=DateTime.Now,Mode=mode};
                    var clock=Stopwatch.StartNew();
                    while (run.End == End.Running)
                    {
                        Sample s;
                        try { s=hid.Poll(); }
                        catch (Exception ex) { s=new Sample {Error=ex.GetBaseException().Message}; }
                        s.At=clock.Elapsed.TotalSeconds;
                        run.Add(s);
                        if (run.End == End.Running) Thread.Sleep(2000);
                    }
                    var verdict=Verdict.Analyze(run);
                    lock (archive)
                    {
                        archive.Save(run);
                        int code=verdict.Level==Level.Calm ? 0 : verdict.Level==Level.Alarm ? 5 : verdict.Level==Level.Warning ? 4 : 3;
                        result=Math.Max(result,code);
                    }
                });
                return result;
            }
            finally
            {
                foreach (var d in devices) d.Dispose();
            }
        }
    }
}
