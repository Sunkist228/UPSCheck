using Microsoft.Win32.SafeHandles;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace UpsCheck
{
    internal sealed partial class Hid
    {
        // Opt-in Megatec bridge. This is separate from all automatic HID Power Device reads.
        internal sealed class Cypress : ISource
        {
            [DllImport("hid.dll")] static extern byte HidD_SetOutputReport(SafeFileHandle h,byte[] buf,int length);
            [DllImport("hid.dll")] static extern byte HidD_FlushQueue(SafeFileHandle h);
            [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h,IntPtr overlapped);
            readonly SafeFileHandle handle;
            readonly FileStream stream;
            public Device Info {get; private set;}

            internal static bool Matches(ushort vid,ushort pid,ushort[] caps)
            {
                return vid==0x0665 && pid==0x5161 && caps[1]>=0xff00 && caps[2]==9 && caps[3]==9;
            }
            public Cypress(string path)
            {
                if (Endpoint.UsbId(path)!="0665:5161") throw new IOException("Неизвестный USB-мост.");
                handle=CreateFile(path,0xc0000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
                IntPtr descriptor=IntPtr.Zero;
                try
                {
                    if (handle.IsInvalid) throw new IOException("USB-мост недоступен. Проверьте драйвер и другие программы.");
                    ushort[] ids={12,0,0,0,0,0}, caps=new ushort[32];
                    if (HidD_GetAttributes(handle,ids)==0 || HidD_GetPreparsedData(handle,out descriptor)==0 ||
                        HidP_GetCaps(descriptor,caps)!=Success || !Matches(ids[2],ids[3],caps))
                        throw new IOException("Устройство не соответствует профилю Cypress 0665:5161 с 8-байтными пакетами.");
                    stream=new FileStream(handle,FileAccess.ReadWrite,9,true);
                    Poll();
                    Info=new Device {Path=path,Protocol="USB · Cypress",Usb="0665:5161",Model="Megatec Q1", Maker="",Serial=""};
                }
                catch { Dispose(); throw; }
                finally { if (descriptor!=IntPtr.Zero) HidD_FreePreparsedData(descriptor); }
            }

            internal static bool Append(StringBuilder text,byte[] report,int count)
            {
                if (count!=9 || report[0]!=0) throw new InvalidDataException("Пакет Cypress неправильной длины или формата.");
                for (int i=1;i<count;i++)
                {
                    if (report[i]==13) return true;
                    if (report[i]<32 || report[i]>126) throw new InvalidDataException("Неполный ответ Cypress.");
                    text.Append((char)report[i]);
                }
                return false;
            }

            public Sample Poll()
            {
                // Report ID 0, followed by the sole supported request: Q1 <CR>.
                byte[] query={0,0x51,0x31,0x0d,0,0,0,0,0};
                if (HidD_FlushQueue(handle)==0 || HidD_SetOutputReport(handle,query,query.Length)==0)
                    throw new IOException("Мост не принял запрос Q1.");
                var text=new StringBuilder();
                var watch=Stopwatch.StartNew();
                while(text.Length<120 && watch.ElapsedMilliseconds<2500)
                {
                    var bytes=new byte[9];
                    var read=stream.ReadAsync(bytes,0,bytes.Length);
                    if (!read.Wait(1000))
                    {
                        CancelIoEx(handle,IntPtr.Zero);
                        try { read.Wait(500); } catch (AggregateException) {}
                        if (!read.IsCompleted) Dispose();
                        throw new IOException("Тайм-аут ответа Cypress.");
                    }
                    if (Append(text,bytes,read.Result)) return Megatec.Parse(text.ToString());
                }
                throw new InvalidDataException("Нет полного ответа Cypress.");
            }
            public void Dispose()
            {
                if (stream!=null) stream.Dispose();
                handle.Dispose();
            }
        }
    }
}
