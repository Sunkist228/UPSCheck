using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace UpsCheck
{
    // HIDP_VALUE_CAPS and HIDP_BUTTON_CAPS have the same size and trailing union.
    // The Windows HID parser supplies data indices; no model-specific byte offsets.
    [StructLayout(LayoutKind.Explicit, Size=72)]
    internal struct Capability
    {
        [FieldOffset(0)] public ushort Page;
        [FieldOffset(2)] public byte Id;
        [FieldOffset(3)] public byte Alias;
        [FieldOffset(6)] public ushort Link;
        [FieldOffset(8)] public ushort Parent;
        [FieldOffset(10)] public ushort ParentPage;
        [FieldOffset(12)] public byte Range;
        [FieldOffset(16)] public byte HasNull;
        [FieldOffset(18)] public ushort Bits;
        [FieldOffset(20)] public ushort Count;
        [FieldOffset(32)] public uint Exponent;
        [FieldOffset(36)] public uint Unit;
        [FieldOffset(40)] public int Min;
        [FieldOffset(44)] public int Max;
        [FieldOffset(48)] public int PhysicalMin;
        [FieldOffset(52)] public int PhysicalMax;
        [FieldOffset(56)] public ushort First;
        [FieldOffset(58)] public ushort Last;
        [FieldOffset(68)] public ushort Index;
        [FieldOffset(70)] public ushort End;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Node
    {
        public ushort Usage, Page, Parent, ChildCount, Sibling, Child;
        public uint Flags;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Datum
    {
        public ushort Index, Reserved;
        public uint Raw;
    }

    internal sealed class Field
    {
        public Capability Cap;
        public int Type, Index, Usage, Group;
        public bool Flag;
        public int Code { get { return (Cap.Page << 8) | Usage; } }
        public string Key { get { return Group.ToString("X2") + "." + Code.ToString("X4"); } }
        public override string ToString()
        {
            return string.Format("{0}{1:D2} {2} {3} [{4}..{5}] unit={6:X}/{7:X} bits={8}",
                Type == 2 ? "F" : "I", Cap.Id, Key, Flag ? "flag" : "val", Cap.Min, Cap.Max, Cap.Unit, Cap.Exponent, Cap.Bits);
        }
    }

    public sealed class Device
    {
        [System.Xml.Serialization.XmlIgnore] public string Path;
        public string Usb, Maker, Model, Serial;
        public string Protocol = "USB HID";
        public string Caption
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Model)) return "ИБП " + Usb;
                if (string.IsNullOrWhiteSpace(Maker) || Model.StartsWith(Maker, StringComparison.OrdinalIgnoreCase)) return Model;
                return Maker + " " + Model;
            }
        }
    }

    internal sealed class Frame
    {
        public readonly Dictionary<Field,uint> Values = new Dictionary<Field,uint>();
        public readonly List<string> Errors = new List<string>();
    }

    internal sealed partial class Hid : ISource
    {
        const int Feature = 2, Input = 0, Success = 0x110000;
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int size, ref Guid guid, string id, int flags);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid guid, string id, [Out] char[] buffer, int size, int flags);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path, uint access, int share, IntPtr sa, int disposition, int attr, IntPtr template);
        [DllImport("hid.dll", SetLastError=true)] static extern byte HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] static extern byte HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern byte HidD_GetManufacturerString(SafeFileHandle h, [Out] byte[] buf, int size);
        [DllImport("hid.dll")] static extern byte HidD_GetProductString(SafeFileHandle h, [Out] byte[] buf, int size);
        [DllImport("hid.dll")] static extern byte HidD_GetSerialNumberString(SafeFileHandle h, [Out] byte[] buf, int size);
        [DllImport("hid.dll")] static extern byte HidD_GetAttributes(SafeFileHandle h, [In, Out] ushort[] attrs);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);
        [DllImport("hid.dll")] static extern int HidP_GetLinkCollectionNodes([Out] Node[] nodes, ref int length, IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, [Out] Capability[] caps, ref ushort count, IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetButtonCaps(int type, [Out] Capability[] caps, ref ushort count, IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetData(int type, [Out] Datum[] list, ref int count, IntPtr data, byte[] bytes, int length);
        [DllImport("hid.dll")] static extern int HidP_MaxDataListLength(int type, IntPtr data);
        [DllImport("hid.dll", SetLastError=true)] static extern byte HidD_GetFeature(SafeFileHandle h, [In, Out] byte[] bytes, int length);
        [DllImport("hid.dll", SetLastError=true)] static extern byte HidD_GetInputReport(SafeFileHandle h, [In, Out] byte[] bytes, int length);

        SafeFileHandle handle;
        IntPtr data;
        readonly ushort[] caps = new ushort[32];
        public readonly List<Field> Fields = new List<Field>();
        public Device Info { get; private set; }
        public Sample Poll() { return Telemetry.Poll(this); }
        Node[] nodes;

        public static string[] Paths()
        {
            Guid guid;
            HidD_GetHidGuid(out guid);
            return Paths(guid);
        }
        public static string[] Paths(Guid guid)
        {
            for (int retry = 0; retry < 3; retry++)
            {
                int size;
                if (CM_Get_Device_Interface_List_SizeW(out size, ref guid, null, 0) != 0 || size <= 0) continue;
                var chars = new char[size];
                if (CM_Get_Device_Interface_ListW(ref guid, null, chars, size, 0) == 0)
                    return new string(chars).Split(new[]{'\0'},StringSplitOptions.RemoveEmptyEntries);
            }
            throw new InvalidOperationException("Windows не вернула список устройств HID.");
        }

        static string ReadName(SafeFileHandle h, int part)
        {
            var buf = new byte[512];
            byte ok = part == 0 ? HidD_GetManufacturerString(h, buf, buf.Length) :
                part == 1 ? HidD_GetProductString(h, buf, buf.Length) : HidD_GetSerialNumberString(h, buf, buf.Length);
            if (ok == 0) return "";
            return new string(Encoding.Unicode.GetString(buf).Split('\0')[0].Where(c => !char.IsControl(c)).ToArray()).Trim();
        }

        public static Hid Open(string path)
        {
            var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); return null; }
            IntPtr pre = IntPtr.Zero;
            try
            {
                if (HidD_GetPreparsedData(h, out pre) == 0) return null;
                ushort[] c = new ushort[32];
                if (HidP_GetCaps(pre,c) != Success || c[1] != 0x84 || c[0] != 4) return null;
                var ups = new Hid(path, h, pre, c);
                h = null;
                pre = IntPtr.Zero;
                return ups;
            }
            finally
            {
                if (pre != IntPtr.Zero) HidD_FreePreparsedData(pre);
                if (h != null) h.Dispose();
            }
        }

        Hid(string path, SafeFileHandle h, IntPtr pre, ushort[] c)
        {
            data = pre;
            handle = h;
            caps = c;
            var attr = new ushort[6];
            attr[0] = 12;
            HidD_GetAttributes(h, attr);
            var maker = ReadName(h,0);
            if (maker == "CPS" && attr[2] == 0x0764) maker = "CyberPower";
            Info = new Device { Path=path, Maker=maker, Model=ReadName(h,1), Serial=ReadName(h,2),
                Usb=string.Format("{0:X4}:{1:X4}",attr[2],attr[3]) };
            int length = caps[22];
            nodes = new Node[length];
            if (length == 0 || HidP_GetLinkCollectionNodes(nodes,ref length,pre) != Success) nodes = new Node[0];
            Describe(Feature,false,caps[30]);
            Describe(Feature,true,caps[29]);
            Describe(Input,false,caps[24]);
            Describe(Input,true,caps[23]);
            IdentifyTest();
        }

        int Group(Capability cap)
        {
            int link = cap.Link;
            for (int depth=0; depth < 32 && link > 0 && link < nodes.Length; depth++)
            {
                var node = nodes[link];
                if (node.Page == 0x84 && node.Usage == 3) return -1; // ChangedStatus is not PresentStatus
                if (node.Page == 0x84 && (node.Usage == 0x1a || node.Usage == 0x1c || node.Usage == 0x24 ||
                    node.Usage == 0x10 || node.Usage == 0x12 || node.Usage == 0x20)) return node.Usage;
                link = node.Parent;
            }
            return cap.ParentPage == 0x84 ? cap.Parent : 0;
        }

        void Describe(int type, bool flag, ushort count)
        {
            if (count == 0) return;
            var list = new Capability[count];
            int result = flag ? HidP_GetButtonCaps(type, list, ref count, data) : HidP_GetValueCaps(type, list, ref count, data);
            if (result != Success) return;
            foreach (var cap in list.Take(count))
            {
                if (cap.Alias != 0 || (cap.Page != 0x84 && cap.Page != 0x85)) continue;
                int group = Group(cap);
                if (group < 0) continue;
                int end = cap.Range != 0 ? Math.Min((int)cap.Last,cap.First+cap.End-cap.Index) : cap.First;
                for (int usage=cap.First; usage<=Math.Min(255,end); usage++)
                    Fields.Add(new Field { Cap=cap, Type=type, Group=group, Usage=usage, Flag=flag, Index=cap.Index+usage-cap.First });
            }
        }

        public Frame Read(Func<Field,bool> include)
        {
            var frame = new Frame();
            var fields = Fields.Where(include).ToList();
            var features = new HashSet<string>(fields.Where(f=>f.Type==Feature).Select(f=>f.Key));
            foreach (var group in fields.Where(f=>f.Type==Feature || !features.Contains(f.Key))
                .GroupBy(f=>new { f.Type, f.Cap.Id }))
            {
                int type = group.Key.Type;
                byte id = group.Key.Id;
                byte[] bytes = new byte[caps[type==Feature ? 4 : 2]];
                if (bytes.Length == 0) continue;
                bytes[0] = id;
                byte ok = type == Feature ? HidD_GetFeature(handle,bytes,bytes.Length) : HidD_GetInputReport(handle,bytes,bytes.Length);
                if (ok == 0 || bytes[0] != id)
                {
                    int error = Marshal.GetLastWin32Error();
                    frame.Errors.Add((type == Feature ? "F" : "I") + id + " · " + (ok == 0 ? new Win32Exception(error).Message : "неверный ID"));
                    if (error == 1167 || error == 6) break;
                    continue;
                }
                int count = HidP_MaxDataListLength(type,data);
                var values = new Datum[count];
                if (HidP_GetData(type,values,ref count,data,bytes,bytes.Length) != Success)
                {
                    frame.Errors.Add("Не удалось разобрать отчёт " + id);
                    continue;
                }
                foreach (var f in group)
                {
                    // Only buttons reported ON appear in HIDP_DATA. A failed transfer never implies OFF.
                    if (f.Flag) frame.Values[f] = 0;
                    for (int i=0; i<count; i++)
                        if (values[i].Index == f.Index) { frame.Values[f] = f.Flag ? 1u : values[i].Raw; break; }
                }
            }
            return frame;
        }

        public void Dispose()
        {
            if (data != IntPtr.Zero) HidD_FreePreparsedData(data);
            data = IntPtr.Zero;
            handle.Dispose();
        }
    }
}
