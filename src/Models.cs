using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace LocalServiceManager {
    public sealed class ServiceDefinition {
        public string Id {get;set;}
        public string Name {get;set;}
        public string Purpose {get;set;}
        public string Notes {get;set;}
        public string Executable {get;set;}
        public string Arguments {get;set;}
        public string WorkingDirectory {get;set;}
        public string PathPrepend {get;set;}
        public Dictionary<string,string> EnvironmentVariables {get;set;}
        public int Port {get;set;}
        public string HealthUrl {get;set;}
        public string OpenUrl {get;set;}
        public int StartupSeconds {get;set;}
        public int StopSeconds {get;set;}
        public bool AutoStart {get;set;}
        public ServiceDefinition() {StartupSeconds=60; StopSeconds=8; EnvironmentVariables=new Dictionary<string,string>();}
        public void Validate() {
            Paths.CheckId(Id);
            if(String.IsNullOrWhiteSpace(Name)) throw new ArgumentException("请填写服务名称。");
            Executable=Environment.ExpandEnvironmentVariables(Executable??"");
            WorkingDirectory=Environment.ExpandEnvironmentVariables(WorkingDirectory??"");
            if(!Path.IsPathRooted(Executable) || !File.Exists(Executable)) throw new ArgumentException("启动程序必须是存在的绝对路径（exe、cmd、bat 或 ps1）。");
            if(!Path.IsPathRooted(WorkingDirectory) || !Directory.Exists(WorkingDirectory)) throw new ArgumentException("工作目录不存在，请选择项目根目录。");
            if(Port<0 || Port>65535) throw new ArgumentException("端口必须为 0 到 65535；不检查端口时填 0。");
            if(StartupSeconds<2 || StartupSeconds>600 || StopSeconds<0 || StopSeconds>60) throw new ArgumentException("启动等待范围 2—600 秒；停止等待范围 0—60 秒。");
            Uri uri;
            if(!String.IsNullOrWhiteSpace(HealthUrl)) {
                if(!Uri.TryCreate(HealthUrl,UriKind.Absolute,out uri) || (uri.Scheme!="http" && uri.Scheme!="https") || !uri.IsLoopback || Port==0 || uri.Port!=Port)
                    throw new ArgumentException("健康地址应使用本服务端口的 localhost 或 127.0.0.1 HTTP/HTTPS 地址。");
            }
            if(!String.IsNullOrWhiteSpace(OpenUrl) && (!Uri.TryCreate(OpenUrl,UriKind.Absolute,out uri) || (uri.Scheme!="http" && uri.Scheme!="https")))
                throw new ArgumentException("打开地址必须是 HTTP/HTTPS 地址。");
            if(EnvironmentVariables!=null) foreach(var entry in EnvironmentVariables)
                if(String.IsNullOrEmpty(entry.Key)||entry.Key.Contains("=")||entry.Key.Contains("\0")||entry.Value==null||entry.Value.Contains("\0")) throw new ArgumentException("环境变量格式不正确。");
        }
    }
    public sealed class RunState {
        public string Status {get;set;}
        public string Message {get;set;}
        public int SupervisorPid {get;set;}
        public int RootPid {get;set;}
        public string StartedAt {get;set;}
        public string UpdatedAt {get;set;}
        public long? ExitCode {get;set;}
        public bool LogsCurrentRun {get;set;}
    }
    public sealed class ServiceStatus {
        public string Id {get;set;}
        public string Name {get;set;}
        public string Status {get;set;}
        public string Detail {get;set;}
        public bool Alive {get;set;}
        public bool Ready {get;set;}
        public int[] Pids {get;set;}
        public int SupervisorPid {get;set;}
        public int Port {get;set;}
        public string StartedAt {get;set;}
        public bool AutoStart {get;set;}
    }
    internal static class Paths {
        internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Codex","ServiceManager");
        internal static readonly string App=Path.Combine(Root,"ServiceManager.exe");
        internal static readonly string Config=Path.Combine(Root,"services");
        internal static readonly string State=Path.Combine(Root,"state");
        internal static readonly string Logs=Path.Combine(Root,"logs");
        internal static readonly string UserKey=UserHash();
        internal static string UserHash() {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(WindowsIdentity.GetCurrent().User.Value))).Replace("-","").Substring(0,12);
        }
        internal static void Init() {foreach(string path in new[]{Root,Config,State,Logs}) Directory.CreateDirectory(path);}
        internal static void CheckId(string id) {if(id==null || !Regex.IsMatch(id,"^[a-z][a-z0-9-]{0,47}$") || id=="ui") throw new ArgumentException("服务标识使用小写字母开头的英文、数字、短横线，长度不超过 48；ui 为保留字。");}
        internal static string Name(string id,string kind) {return "Local\\CodexServiceManager-"+UserKey+"-"+id+"-"+kind;}
        internal static string TaskName(string id) {return "CodexServiceManager."+UserKey+"."+id;}
        internal static string ConfigFile(string id) {CheckId(id); return Path.Combine(Config,id+".json");}
        internal static string StateFile(string id) {CheckId(id); return Path.Combine(State,id+".json");}
        internal static string LogFile(string id) {CheckId(id); return Path.Combine(Logs,id+".log");}
        internal static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=32*1024*1024};}
        static bool SharingConflict(IOException error){int code=error.HResult&0xFFFF;return code==32||code==33;}
        internal static T Read<T>(string path) {
            for(int attempt=0;;attempt++)try {
                // Status is atomically replaced by the supervisor while the UI reads it.
                // Readers must allow replacement; retry only short Windows sharing conflicts.
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream,Encoding.UTF8,true))return Json().Deserialize<T>(reader.ReadToEnd());
            }catch(IOException error){if(attempt>=5||(!SharingConflict(error)&&!(error is FileNotFoundException)))throw;Thread.Sleep(20);}
        }
        internal static void Write(string path,object value) {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,Json().Serialize(value),new UTF8Encoding(false));
            try {for(int attempt=0;;attempt++)try{if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);break;}catch(IOException error){if(attempt>=5||!SharingConflict(error))throw;Thread.Sleep(20);}}
            finally {if(File.Exists(temp)) File.Delete(temp);}
        }
        internal static ServiceDefinition Load(string id) {
            var value=Read<ServiceDefinition>(ConfigFile(id));
            if(value==null || value.Id!=id) throw new InvalidDataException("配置文件的 Id 与文件名不一致。");
            return value;
        }
        internal static ServiceDefinition[] All() {var result=new List<ServiceDefinition>();foreach(string file in Directory.GetFiles(Config,"*.json").OrderBy(x=>x))try{result.Add(Load(Path.GetFileNameWithoutExtension(file)));}catch(FileNotFoundException){}return result.ToArray();}
        internal static RunState Last(string id) {string p=StateFile(id);try{if(File.Exists(p))return Read<RunState>(p);}catch(FileNotFoundException){}return new RunState{Status="stopped",Message="尚未启动"};}
        internal static void SaveState(string id,RunState state) {state.UpdatedAt=DateTimeOffset.Now.ToString("o"); Write(StateFile(id),state);}
        internal static void Log(string id,string message) {RunLogs.Append(id,message);}
        internal static string Tail(string path) {
            if(!File.Exists(path)) return "暂无日志。";
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                bool trimmed=file.Length>65536; if(trimmed) file.Seek(-65536,SeekOrigin.End);
                using(var reader=new StreamReader(file,Encoding.UTF8,true)) {
                    if(trimmed) reader.ReadLine(); return reader.ReadToEnd();
                }
            }
        }
    }
    internal sealed class OperationLock : IDisposable {
        readonly Mutex mutex; bool taken;
        internal OperationLock(string id) {
            mutex=new Mutex(false,Paths.Name(id,"operation"));
            try {taken=mutex.WaitOne(TimeSpan.FromSeconds(3));} catch(AbandonedMutexException) {taken=true;}
            if(!taken) {mutex.Dispose(); throw new InvalidOperationException("该服务正在执行另一项操作，请稍后重试。");}
        }
        public void Dispose() {if(taken) mutex.ReleaseMutex(); mutex.Dispose();}
    }
}
