using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace LocalServiceManager {
    public sealed class ResourceUsage {
        public double? CpuPercent {get;set;}
        public long? WorkingSetBytes {get;set;}
        public int ReadableProcesses {get;set;}
        public int TotalProcesses {get;set;}
        public string CpuText {get{return CpuPercent.HasValue?CpuPercent.Value.ToString("0.0",CultureInfo.InvariantCulture)+"%":"—";}}
        public string MemoryText {get{return WorkingSetBytes.HasValue?(ReadableProcesses<TotalProcesses?"≥ ":"")+Bytes(WorkingSetBytes.Value):"—";}}
        internal static string Bytes(double value){if(value<1024)return value.ToString("0",CultureInfo.InvariantCulture)+" B";if(value<1048576)return (value/1024).ToString("0.0",CultureInfo.InvariantCulture)+" KiB";if(value<1073741824)return (value/1048576).ToString("0.0",CultureInfo.InvariantCulture)+" MiB";return (value/1073741824).ToString("0.00",CultureInfo.InvariantCulture)+" GiB";}
    }
    internal sealed class ResourceGroup {
        internal string Key;
        internal Dictionary<int,long> Processes;
    }
    internal sealed class ResourceSampler {
        [StructLayout(LayoutKind.Sequential)] struct MemoryInfo {internal uint Size,PageFaults;internal UIntPtr PeakWorkingSet,WorkingSet,PeakPaged,Paged,PeakNonPaged,NonPaged,Pagefile,PeakPagefile,PrivateBytes;}
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
        [DllImport("psapi.dll",SetLastError=true)] static extern bool GetProcessMemoryInfo(IntPtr process,ref MemoryInfo counters,uint size);
        sealed class Sample {internal long Created,Cpu,Memory;internal double Time;internal bool HasMemory;}
        sealed class Baseline {internal Sample Value;}
        readonly Dictionary<int,Baseline> previous=new Dictionary<int,Baseline>();
        internal static double Cpu(long earlier,long later,double elapsed,int processors){return elapsed>0&&later>=earlier?Math.Min(100,100.0*(later-earlier)/10000000.0/elapsed/Math.Max(1,processors)):0;}
        static Sample Read(int pid,double now) {
            IntPtr handle=OpenProcess(0x1000,false,pid);if(handle==IntPtr.Zero)return null;
            try {long created,exit,kernel,user;if(!GetProcessTimes(handle,out created,out exit,out kernel,out user)||exit!=0)return null;
                var memory=new MemoryInfo();memory.Size=(uint)Marshal.SizeOf(memory);bool read=GetProcessMemoryInfo(handle,ref memory,memory.Size);
                return new Sample{Created=created,Cpu=kernel+user,Memory=read?(long)memory.WorkingSet.ToUInt64():0,HasMemory=read,Time=now};
            }finally{Native.CloseHandle(handle);}
        }
        internal Dictionary<string,ResourceUsage> SampleGroups(IEnumerable<ResourceGroup> groups) {
            double now=Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;var all=groups.ToArray();var ids=new HashSet<int>(all.SelectMany(x=>x.Processes.Keys));
            var processUsage=new Dictionary<int,ResourceUsage>();var created=new Dictionary<int,long>();
            foreach(int pid in ids) {
                var s=Read(pid,now);if(s==null){previous.Remove(pid);continue;}created[pid]=s.Created;
                Baseline old;bool hasPrevious=previous.TryGetValue(pid,out old)&&old.Value.Created==s.Created;
                var usage=new ResourceUsage{ReadableProcesses=s.HasMemory?1:0,TotalProcesses=1,WorkingSetBytes=s.HasMemory?(long?)s.Memory:null};
                if(hasPrevious)usage.CpuPercent=Cpu(old.Value.Cpu,s.Cpu,s.Time-old.Value.Time,Environment.ProcessorCount);
                processUsage[pid]=usage;previous[pid]=new Baseline{Value=s};
            }
            foreach(int pid in previous.Keys.Where(x=>!ids.Contains(x)).ToArray())previous.Remove(pid);
            var result=new Dictionary<string,ResourceUsage>();
            foreach(var group in all) {
                var valid=group.Processes.Where(x=>created.ContainsKey(x.Key)&&(x.Value==0||Math.Abs(created[x.Key]-x.Value)<=10)).Select(x=>processUsage[x.Key]).ToArray();
                bool complete=valid.Length==group.Processes.Count;
                result[group.Key]=new ResourceUsage{TotalProcesses=group.Processes.Count,ReadableProcesses=valid.Sum(x=>x.ReadableProcesses),
                    CpuPercent=valid.Length>0&&complete&&valid.All(x=>x.CpuPercent.HasValue)?(double?)valid.Sum(x=>x.CpuPercent.Value):null,
                    WorkingSetBytes=valid.Any(x=>x.WorkingSetBytes.HasValue)?(long?)valid.Sum(x=>x.WorkingSetBytes??0):null};
            }
            return result;
        }
    }
}
