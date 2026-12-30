using System;
using System.Linq;
using System.Text;
using UpsCheck;

class Probe
{
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var paths = Hid.Paths();
        Console.WriteLine("HID interfaces: " + paths.Length);
        int n=0;
        foreach (var path in paths)
        using (var ups = Hid.Open(path))
        {
            if (ups == null) continue;
            n++;
            Console.WriteLine("{0} {1} S/N length={2}",ups.Info.Usb,ups.Info.Caption,ups.Info.Serial.Length);
            var frame = ups.Read(f => f.Usage < 0x80 || f.Code == 0x85d0 || f.Code == 0x85d1);
            foreach (var f in ups.Fields.OrderBy(x=>x.Type).ThenBy(x=>x.Cap.Id))
                Console.WriteLine("{0} -> {1}",f,frame.Values.ContainsKey(f) ? frame.Values[f].ToString() : "-");
            foreach (var error in frame.Errors) Console.WriteLine(error);
            var value = Telemetry.Decode(frame);
            Console.WriteLine("Isolated Test report: "+ups.TestAvailable+", prerequisites: "+QuickTest.Block(value));
            if (ups.TestAvailable && QuickTest.Block(value)=="")
                Console.WriteLine("Local buffer only, NO WRITE: "+ups.PrepareQuickTest().Length+" bytes");
            Console.WriteLine("{0}: {1} {2}% {3} V, AC {4} -> {5} V, {6}% of {7} W, test={8}", value.Source, value.BatteryState,
                value.Charge,value.Battery,value.Input,value.Output,value.Load,value.RatedPower,value.TestState);
        }
        return n==0 ? 2 : 0;
    }
}
