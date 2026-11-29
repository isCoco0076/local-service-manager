using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace LocalServiceManager {
    // Children are created suspended: no child can escape before job assignment.
    internal static class Native {
        [StructLayout(LayoutKind.Sequential)] internal struct BasicLimit {
            public long ProcessTime, JobTime; public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet; public uint ActiveLimit;
            public UIntPtr Affinity; public uint Priority, Scheduling;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct IoCounters {
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct ExtendedLimit {
            public BasicLimit Basic; public IoCounters Io;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] internal struct StartupInfo {
            public int Size; public string Reserved, Desktop, Title;
            public uint X,Y,XSize,YSize,XChars,YChars,Fill,Flags;
            public short Show, Reserved2; public IntPtr ReservedPtr, Stdin, Stdout, Stderr;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct ProcessInfo {
            public IntPtr Process, Thread; public uint Pid, Tid;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct SecurityAttributes {
            public int Length; public IntPtr Descriptor;
            [MarshalAs(UnmanagedType.Bool)] public bool Inherit;
        }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern IntPtr CreateJobObject(IntPtr attr,string name);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern IntPtr OpenJobObject(uint access,bool inherit,string name);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool SetInformationJobObject(IntPtr job,int type,ref ExtendedLimit info,uint length);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool QueryInformationJobObject(IntPtr job,int type,IntPtr info,uint length,IntPtr returned);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool TerminateJobObject(IntPtr job,uint code);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool TerminateProcess(IntPtr process,uint code);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetExitCodeProcess(IntPtr process,out uint code);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern bool CreateProcess(string app,StringBuilder command,IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref StartupInfo si,out ProcessInfo pi);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern IntPtr CreateFile(string path,uint access,uint share,ref SecurityAttributes attr,uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool SetFilePointerEx(IntPtr file,long distance,IntPtr position,uint method);
        [DllImport("kernel32.dll")] internal static extern bool AllocConsole();
        [DllImport("kernel32.dll")] internal static extern IntPtr GetConsoleWindow();
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr window,int command);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GenerateConsoleCtrlEvent(uint signal,uint processGroup);
        [DllImport("iphlpapi.dll")] internal static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sort,int family,int tableClass,uint reserved);

        internal static string Quote(string value) {
            if (value == null) value="";
            var b=new StringBuilder("\""); int slashes=0;
            foreach(char c in value) {
                if(c=='\\') {slashes++; continue;}
                if(c=='\"') {b.Append('\\',slashes*2+1); b.Append(c);}
                else {b.Append('\\',slashes); b.Append(c);} slashes=0;
            }
            b.Append('\\',slashes*2); return b.Append('"').ToString();
        }
        internal static void Check(bool result) {if(!result) throw new Win32Exception(Marshal.GetLastWin32Error());}
        internal static int[] Pids(IntPtr job) {
            int length=4096;
            while(length<=1024*1024) {
                IntPtr memory=Marshal.AllocHGlobal(length);
                try {
                    if(QueryInformationJobObject(job,3,memory,(uint)length,IntPtr.Zero)) {
                        int count=Marshal.ReadInt32(memory,4); var ids=new List<int>();
                        for(int i=0;i<count;i++) ids.Add((int)Marshal.ReadIntPtr(memory,8+i*IntPtr.Size).ToInt64());
                        return ids.ToArray();
                    }
                    int error=Marshal.GetLastWin32Error(); if(error!=234) throw new Win32Exception(error);
                } finally {Marshal.FreeHGlobal(memory);}
                length*=2;
            }
            throw new InvalidOperationException("进程树过大，无法读取状态。");
        }
        internal static int[] Pids(string name) {
            IntPtr job=OpenJobObject(4,false,name);
            if(job==IntPtr.Zero) {
                int error=Marshal.GetLastWin32Error();
                if(error==2) return new int[0];
                throw new Win32Exception(error);
            }
            try {return Pids(job);} finally {CloseHandle(job);}
        }
        internal static Dictionary<int,HashSet<int>> ListenerOwners() {
            var result=new Dictionary<int,HashSet<int>>();
            foreach(int family in new[]{2,23}) {
                int size=0; uint code=GetExtendedTcpTable(IntPtr.Zero,ref size,false,family,3,0);
                if(code!=0 && code!=122) throw new Win32Exception((int)code);
                for(int attempt=0;attempt<4;attempt++) {
                    IntPtr memory=Marshal.AllocHGlobal(Math.Max(size,4));
                    try {
                        code=GetExtendedTcpTable(memory,ref size,false,family,3,0);
                        if(code==122) continue;
                        if(code!=0) throw new Win32Exception((int)code);
                        int count=Marshal.ReadInt32(memory), row=family==2?24:56;
                        for(int i=0;i<count;i++) {
                            int offset=4+i*row;
                            int raw=Marshal.ReadInt32(memory,offset+(family==2?8:20));
                            int port=((raw&255)<<8)|((raw>>8)&255);
                            int pid=Marshal.ReadInt32(memory,offset+(family==2?20:52));
                            if(!result.ContainsKey(port)) result[port]=new HashSet<int>();
                            result[port].Add(pid);
                        }
                        break;
                    } finally {Marshal.FreeHGlobal(memory);}
                }
                if(code!=0) throw new Win32Exception((int)code);
            }
            return result;
        }
    }

    internal sealed class Job : IDisposable {
        internal IntPtr Handle;
        internal Job(string name) {
            Handle=Native.CreateJobObject(IntPtr.Zero,name);
            if(Handle==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            var limit=new Native.ExtendedLimit(); limit.Basic.Flags=0x2000; // KILL_ON_JOB_CLOSE
            try {Native.Check(Native.SetInformationJobObject(Handle,9,ref limit,(uint)Marshal.SizeOf(limit)));}
            catch {Dispose(); throw;}
        }
        internal Native.ProcessInfo Launch(ServiceDefinition service,string log) {
            string exe=Environment.ExpandEnvironmentVariables(service.Executable);
            string args=service.Arguments??"";
            string extension=Path.GetExtension(exe).ToLowerInvariant();
            if(extension==".ps1") {
                args="-NoLogo -NoProfile -ExecutionPolicy Bypass -File "+Native.Quote(exe)+" "+args;
                exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell\\v1.0\\powershell.exe");
            } else if(extension==".cmd" || extension==".bat") {
                args="/d /s /c \""+Native.Quote(exe)+" "+args+"\"";
                exe=Environment.GetEnvironmentVariable("ComSpec");
            }
            var env=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(System.Collections.DictionaryEntry item in Environment.GetEnvironmentVariables()) env[(string)item.Key]=(string)item.Value;
            // Runtime selection is private to this process tree, including npm child processes.
            if(service.EnvironmentVariables!=null) foreach(var item in service.EnvironmentVariables) env[item.Key]=item.Value;
            if(!String.IsNullOrWhiteSpace(service.PathPrepend)) env["PATH"]=Environment.ExpandEnvironmentVariables(service.PathPrepend)+";"+(env.ContainsKey("PATH")?env["PATH"]:"");
            string block=String.Join("\0",env.Select(x=>x.Key+"="+x.Value))+"\0\0";
            IntPtr environment=Marshal.StringToHGlobalUni(block);
            var sa=new Native.SecurityAttributes{Length=Marshal.SizeOf(typeof(Native.SecurityAttributes)),Inherit=true};
            IntPtr output=IntPtr.Zero,input=IntPtr.Zero; var pi=new Native.ProcessInfo();
            try {
                output=Native.CreateFile(log,0x40000000,3,ref sa,4,0x80,IntPtr.Zero);
                if(output==new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
                Native.Check(Native.SetFilePointerEx(output,0,IntPtr.Zero,2));
                input=Native.CreateFile("NUL",0x80000000,3,ref sa,3,0x80,IntPtr.Zero);
                if(input==new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
                var si=new Native.StartupInfo{Size=Marshal.SizeOf(typeof(Native.StartupInfo)),Flags=0x101,Show=0,Stdin=input,Stdout=output,Stderr=output};
                // SUSPENDED | NEW_PROCESS_GROUP | UNICODE_ENVIRONMENT
                Native.Check(Native.CreateProcess(exe,new StringBuilder(Native.Quote(exe)+" "+args),IntPtr.Zero,IntPtr.Zero,true,0x604,environment,service.WorkingDirectory,ref si,out pi));
                Native.Check(Native.AssignProcessToJobObject(Handle,pi.Process));
                if(Native.ResumeThread(pi.Thread)==UInt32.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                Native.CloseHandle(pi.Thread); pi.Thread=IntPtr.Zero;
                return pi;
            } catch {
                if(pi.Process!=IntPtr.Zero) {Native.TerminateProcess(pi.Process,1); Native.CloseHandle(pi.Process);}
                if(pi.Thread!=IntPtr.Zero) Native.CloseHandle(pi.Thread); throw;
            } finally {
                if(output!=IntPtr.Zero && output!=new IntPtr(-1)) Native.CloseHandle(output);
                if(input!=IntPtr.Zero && input!=new IntPtr(-1)) Native.CloseHandle(input);
                Marshal.FreeHGlobal(environment);
            }
        }
        public void Dispose() {if(Handle!=IntPtr.Zero) {Native.CloseHandle(Handle); Handle=IntPtr.Zero;}}
    }
}
