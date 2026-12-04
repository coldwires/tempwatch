// The PawnIO driver, through its device I/O control interface only: open the device, load one
// signed module into this handle, call the module's functions. Needs administrator rights.
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Tempwatch
{
    public sealed class PawnIO : IDisposable
    {
        const uint DeviceType = 41394;
        static uint CtlCode(uint function) => (DeviceType << 16) | (function << 2);   // METHOD_BUFFERED, FILE_ANY_ACCESS
        static readonly uint IoctlLoadBinary = CtlCode(0x821);
        static readonly uint IoctlExecute = CtlCode(0x841);
        const int FunctionNameLength = 32;

        readonly SafeFileHandle handle;

        PawnIO(SafeFileHandle h) { handle = h; }

        public static bool DriverInstalled =>
            Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO") != null;

        // Opens the device and loads the embedded module (IntelMSR.bin or AMDFamily17.bin).
        public static PawnIO Open(string module)
        {
            var name = new UNICODE_STRING(@"\Device\PawnIO");
            var attr = new OBJECT_ATTRIBUTES { Length = Marshal.SizeOf(typeof(OBJECT_ATTRIBUTES)), ObjectName = name.Pointer };
            int status = NtOpenFile(out IntPtr raw, GenericRead | GenericWrite | Synchronize, ref attr, out _,
                                    FileShareAll, FileSynchronousIoNonalert);
            name.Dispose();
            if (status < 0)
                throw new IOException($"cannot open the PawnIO driver (NTSTATUS 0x{status:X8}). " +
                                      "Is PawnIO installed (https://pawnio.eu), and is this running as administrator?");
            var dev = new PawnIO(new SafeFileHandle(raw, true));
            byte[] blob = Embedded(module);
            if (!DeviceIoControl(dev.handle, IoctlLoadBinary, blob, blob.Length, null, 0, out _, IntPtr.Zero))
            {
                dev.Dispose();
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"PawnIO refused the module {module}");
            }
            return dev;
        }

        // Calls one of the module's functions: 64-bit arguments in, 64-bit results out.
        public ulong[] Execute(string function, ulong[] args, int results)
        {
            var input = new byte[FunctionNameLength + 8 * args.Length];
            byte[] fn = Encoding.ASCII.GetBytes(function);
            if (fn.Length >= FunctionNameLength) throw new ArgumentException("function name too long");
            Buffer.BlockCopy(fn, 0, input, 0, fn.Length);
            for (int i = 0; i < args.Length; i++)
                BitConverter.GetBytes(args[i]).CopyTo(input, FunctionNameLength + 8 * i);
            var output = new byte[8 * results];
            if (!DeviceIoControl(handle, IoctlExecute, input, input.Length, output, output.Length, out int written, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"PawnIO {function} failed");
            var r = new ulong[written / 8];
            for (int i = 0; i < r.Length; i++) r[i] = BitConverter.ToUInt64(output, 8 * i);
            return r;
        }

        public ulong ReadMsr(uint msr) => Execute("ioctl_read_msr", new ulong[] { msr }, 1)[0];
        public uint ReadSmn(uint offset) => (uint)Execute("ioctl_read_smn", new ulong[] { offset }, 1)[0];

        public void Dispose() => handle.Dispose();

        static byte[] Embedded(string name)
        {
            using (var s = typeof(PawnIO).Assembly.GetManifestResourceStream("Tempwatch.modules." + name))
            {
                if (s == null) throw new FileNotFoundException("module not embedded: " + name);
                var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, Synchronize = 0x00100000;
        const uint FileShareAll = 7, FileSynchronousIoNonalert = 0x20;

        [StructLayout(LayoutKind.Sequential)]
        struct OBJECT_ATTRIBUTES
        {
            public int Length; public IntPtr RootDirectory; public IntPtr ObjectName;
            public uint Attributes; public IntPtr SecurityDescriptor; public IntPtr SecurityQualityOfService;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_STATUS_BLOCK { public IntPtr Status; public IntPtr Information; }

        // A UNICODE_STRING in unmanaged memory, for NtOpenFile.
        sealed class UNICODE_STRING : IDisposable
        {
            public readonly IntPtr Pointer;
            readonly IntPtr buffer;
            public UNICODE_STRING(string s)
            {
                buffer = Marshal.StringToHGlobalUni(s);
                Pointer = Marshal.AllocHGlobal(IntPtr.Size * 2);
                Marshal.WriteInt16(Pointer, 0, (short)(s.Length * 2));
                Marshal.WriteInt16(Pointer, 2, (short)(s.Length * 2 + 2));
                Marshal.WriteIntPtr(Pointer, IntPtr.Size, buffer);
            }
            public void Dispose() { Marshal.FreeHGlobal(Pointer); Marshal.FreeHGlobal(buffer); }
        }

        [DllImport("ntdll.dll")]
        static extern int NtOpenFile(out IntPtr handle, uint access, ref OBJECT_ATTRIBUTES attr,
                                     out IO_STATUS_BLOCK iosb, uint share, uint options);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inBuf, int inSize,
                                           byte[] outBuf, int outSize, out int returned, IntPtr overlapped);
    }
}
