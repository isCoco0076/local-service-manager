using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace LocalServiceManager {
    internal sealed class ProcessAccess : IDisposable {
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder name,ref int length);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsProcessCritical(IntPtr process,out bool critical);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CommandLineToArgvW(string text,out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr ptr);
        [DllImport("iphlpapi.dll")] static extern uint GetExtendedUdpTable(IntPtr table,ref int size,bool sort,int family,int tableClass,uint reserved);
        internal static readonly string UserSid=WindowsIdentity.GetCurrent().User.Value;
        internal IntPtr Handle;
        internal int Pid;
        internal long Created;
        internal string Image,Owner;
        internal bool Critical;
        internal ProcessAccess(int pid,bool terminate) {
            Pid=pid; Handle=OpenProcess(0x1000|0x100000|(terminate?1u:0u),false,pid);
            if(Handle==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                long exited,kernel,user; Native.Check(GetProcessTimes(Handle,out Created,out exited,out kernel,out user));
                int length=32768;var image=new StringBuilder(length);Native.Check(QueryFullProcessImageName(Handle,0,image,ref length));Image=image.ToString();
                IntPtr token;Native.Check(OpenProcessToken(Handle,8,out token));
                try {using(var identity=new WindowsIdentity(token))Owner=identity.User.Value;}finally{Native.CloseHandle(token);}
                Native.Check(IsProcessCritical(Handle,out Critical));
            } catch{Dispose();throw;}
        }
        internal bool Alive {get{return WaitForSingleObject(Handle,0)==258;}}
        internal void Terminate(){if(Alive)Native.Check(Native.TerminateProcess(Handle,0xC000013A));}
        internal bool Wait(int milliseconds){return WaitForSingleObject(Handle,(uint)milliseconds)==0;}
        public void Dispose(){if(Handle!=IntPtr.Zero){Native.CloseHandle(Handle);Handle=IntPtr.Zero;}}
        internal static string[] Arguments(string text) {
            if(String.IsNullOrWhiteSpace(text))return new string[0];
            int count;IntPtr block=CommandLineToArgvW(text,out count);if(block==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
            try{var args=new string[count];for(int i=0;i<count;i++)args[i]=Marshal.PtrToStringUni(Marshal.ReadIntPtr(block,i*IntPtr.Size));return args;}finally{LocalFree(block);}
        }
        internal static Dictionary<int,HashSet<int>> UdpOwners() {
            var result=new Dictionary<int,HashSet<int>>();
            foreach(int family in new[]{2,23}) {
                int size=0;uint code=GetExtendedUdpTable(IntPtr.Zero,ref size,false,family,1,0);
                if(code!=0&&code!=122)throw new Win32Exception((int)code);
                for(int attempt=0;attempt<4;attempt++) {
                    IntPtr memory=Marshal.AllocHGlobal(Math.Max(4,size));
                    try {
                        code=GetExtendedUdpTable(memory,ref size,false,family,1,0);if(code==122)continue;if(code!=0)throw new Win32Exception((int)code);
                        int count=Marshal.ReadInt32(memory),row=family==2?12:28;
                        for(int i=0;i<count;i++) {
                            int offset=4+i*row;int raw=Marshal.ReadInt32(memory,offset+(family==2?4:20));int port=((raw&255)<<8)|((raw>>8)&255);
                            int pid=Marshal.ReadInt32(memory,offset+(family==2?8:24));
                            if(!result.ContainsKey(port))result[port]=new HashSet<int>();result[port].Add(pid);
                        }
                        break;
                    } finally{Marshal.FreeHGlobal(memory);}
                }
                if(code!=0)throw new Win32Exception((int)code);
            }
            return result;
        }
    }
}
