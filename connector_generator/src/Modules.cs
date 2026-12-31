using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace ConnectorGenerator {
    // .NET Framework Process.Modules in a 64-bit application can omit the
    // 32-bit module list. Ask for both views of an already scoped process.
    internal static class Modules {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Entry {
            internal uint size,module,pid,uses,localUses;
            internal IntPtr address;
            internal uint bytes;
            internal IntPtr handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string path;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern bool Module32FirstW(SafeFileHandle snapshot,ref Entry entry);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern bool Module32NextW(SafeFileHandle snapshot,ref Entry entry);
        public static HashSet<string> InScope(int pid,Scope scope) {
            const uint module=8,module32=16;
            var result=new HashSet<string>(Scope.Eq);
            using(var snapshot=CreateToolhelp32Snapshot(module|module32,(uint)pid)) {
                if(snapshot.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                Entry item=new Entry{size=(uint)Marshal.SizeOf(typeof(Entry))};
                if(!Module32FirstW(snapshot,ref item))throw new Win32Exception(Marshal.GetLastWin32Error());
                do {
                    if(!item.path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))continue;
                    string path=scope.Relative(item.path);
                    if(path!=null)result.Add(path);
                } while(Module32NextW(snapshot,ref item));
                int code=Marshal.GetLastWin32Error();
                if(code!=18)throw new Win32Exception(code);
            }
            return result;
        }
    }
}
