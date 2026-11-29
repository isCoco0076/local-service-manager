using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace LocalServiceManager {
    public sealed class DiscoveredRecord {
        public string Id {get;set;}
        public string Name {get;set;}
        public bool CustomName {get;set;}
        public string Purpose {get;set;}
        public string Notes {get;set;}
        public string Kind {get;set;}
        public string Executable {get;set;}
        public string ProjectDirectory {get;set;}
        public string CommandSummary {get;set;}
        public string FirstSeen {get;set;}
        public string LastSeen {get;set;}
        public int[] LastPorts {get;set;}
        public int[] LastPids {get;set;}
        public bool ToolProcess {get;set;}
        public string ManualCategory {get;set;}
        public string AutomaticCategory {get;set;}
        public string ClassificationEvidence {get;set;}
        public string ClassifiedAt {get;set;}
    }
    public sealed class IgnoreRule {
        public string Id {get;set;}
        public string Name {get;set;}
        public string Executable {get;set;}
        public string IgnoredAt {get;set;}
    }
    public sealed class DiscoveryCatalog {
        public List<DiscoveredRecord> Records {get;set;}
        public List<IgnoreRule> Ignored {get;set;}
        public DiscoveryCatalog(){Records=new List<DiscoveredRecord>();Ignored=new List<IgnoreRule>();}
    }
    public sealed class DiscoveredService {
        public string Id {get;set;}
        public string InstanceKey {get;set;}
        public string Name {get;set;}
        public string Purpose {get;set;}
        public string Notes {get;set;}
        public string Kind {get;set;}
        public string Status {get;set;}
        public string Source {get;set;}
        public int Pid {get;set;}
        public long Created {get;set;}
        public int[] Pids {get;set;}
        public Dictionary<string,long> ProcessCreated {get;set;}
        public int[] TcpPorts {get;set;}
        public int[] UdpPorts {get;set;}
        public string Executable {get;set;}
        public string ProjectDirectory {get;set;}
        public string CommandSummary {get;set;}
        public string LastSeen {get;set;}
        public bool Alive {get;set;}
        public bool CanStop {get;set;}
        public bool ToolProcess {get;set;}
        public string ManualCategory {get;set;}
        public string AutomaticCategory {get;set;}
        public string ClassificationEvidence {get;set;}
        public string ClassifiedAt {get;set;}
        public string Category {get{return ServiceClassification.Effective(this);}}
        public string ClassificationText {get{return ServiceClassification.Summary(this);}}
        public string ClassificationReason {get{return ServiceClassification.Reason(this);}}
        public string Restriction {get;set;}
        public string PortsText {get{return String.Join(", ",(TcpPorts??new int[0]).Select(x=>x+"/TCP").Concat((UdpPorts??new int[0]).Select(x=>x+"/UDP")));}}
        public string PidsText {get{return String.Join(", ",Pids??new int[0]);}}
        [ScriptIgnore] internal string RawCommand;
    }
    public sealed class ScanResult {
        public string ScannedAt {get;set;}
        public DiscoveredService[] Services {get;set;}
        public int IgnoredCount {get;set;}
        public int ManagedProcessesExcluded {get;set;}
    }
    internal sealed class ProcessData {
        internal int Pid,Parent,Session;
        internal long Created;
        internal string Name,Image,Command;
        internal string[] ExpandedArgs;
    }
    public sealed class DiscoveryMetadata {
        public string Name {get;set;}
        public string Purpose {get;set;}
        public string Notes {get;set;}
    }
    internal static class Discovery {
        internal static readonly string CatalogFile=Path.Combine(Paths.Root,"discovery.json");
        static readonly Regex RuntimeName=new Regex(@"^(?:javaw?|node|python[0-9.w]*|pypy[0-9.w]*)\.exe$",RegexOptions.IgnoreCase);
        static readonly Regex ToolMarker=new Regex(@"(?<blender>blender.mcp)|(?<mcp>mcp[-_/](?:server|official))|(?:^|[/\\])(?<language>tsserver|eslintserver|pyright|typescript-language-server)|(?<repl>node[_-]repl|repl[_-]worker)|(?<jetbrains>org\.jetbrains\.(?:jps|kotlin|idea\.maven\.server))|(?<gradle>org\.gradle\.launcher\.daemon)|(?<artifact>@oai[/\\]artifact-tool[/\\])",RegexOptions.IgnoreCase);
        static readonly Regex SecretName=new Regex(@"password|passwd|pwd|secret|token|api[-_]?key|access[-_]?key|authorization|credential|cookie|auth[-_]?key|license[-_]?key",RegexOptions.IgnoreCase);
        // Compile the four redaction patterns once; Java classpaths can contain tens of thousands of characters.
        static readonly Regex SecretAssignment=new Regex(@"(?<![\w.-])((?:--?|/)?[\w.-]*(?:"+SecretName+@")[\w.-]*\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^\s;&]+)",RegexOptions.IgnoreCase|RegexOptions.Compiled);
        static readonly Regex SecretArgument=new Regex(@"((?:--?|/)[\w.-]*(?:"+SecretName+@")[\w.-]*\s+)(?:""[^""]*""|'[^']*'|\S+)",RegexOptions.IgnoreCase|RegexOptions.Compiled);
        static readonly Regex BearerValue=new Regex(@"\bBearer\s+[A-Za-z0-9._~+/=-]+",RegexOptions.IgnoreCase|RegexOptions.Compiled);
        static readonly Regex UrlCredentials=new Regex(@"([a-z][a-z0-9+.-]*://)[^\s/@:]+:[^\s/@]+@",RegexOptions.IgnoreCase|RegexOptions.Compiled);
        static readonly string WindowsRoot=Environment.GetFolderPath(Environment.SpecialFolder.Windows)+"\\";
        internal static string Hash(string value){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value??""))).Replace("-","").ToLowerInvariant();}
        internal static string Redact(string text) {
            if(String.IsNullOrEmpty(text))return "";
            // A key begins at a token boundary; do not retry at every character of long classpath entries.
            text=SecretAssignment.Replace(text,"$1[已隐藏]");
            text=SecretArgument.Replace(text,"$1[已隐藏]");
            text=BearerValue.Replace(text,"Bearer [已隐藏]");
            text=UrlCredentials.Replace(text,"$1[已隐藏]@");
            var args=ProcessAccess.Arguments(text);bool changed=false;
            for(int i=0;i<args.Length;i++)if(args[i].StartsWith("{")||args[i].StartsWith("["))try {
                var json=new JavaScriptSerializer();object value=json.DeserializeObject(args[i]);ScrubJson(value);args[i]=json.Serialize(value);changed=true;
            }catch(ArgumentException){}
            return changed?String.Join(" ",args.Select(Native.Quote)):text;
        }
        static void ScrubJson(object value) {
            var map=value as Dictionary<string,object>;
            if(map!=null){foreach(string key in map.Keys.ToArray())if(SecretName.IsMatch(key))map[key]="[已隐藏]";else ScrubJson(map[key]);return;}
            var array=value as object[];if(array!=null)foreach(var item in array)ScrubJson(item);
        }
        internal static DiscoveryCatalog Catalog() {
            var c=File.Exists(CatalogFile)?Paths.Read<DiscoveryCatalog>(CatalogFile):new DiscoveryCatalog();
            if(c==null||c.Records==null||c.Ignored==null)throw new InvalidDataException("发现记录格式不正确，已保留原文件。");return c;
        }
        internal static Dictionary<int,ProcessData> Snapshot() {
            var result=new Dictionary<int,ProcessData>();
            using(var query=new ManagementObjectSearcher("root\\cimv2","SELECT ProcessId,ParentProcessId,Name,ExecutablePath,CommandLine,CreationDate,SessionId FROM Win32_Process")) {
                query.Options.Timeout=TimeSpan.FromSeconds(10);
                using(var objects=query.Get())foreach(ManagementObject p in objects)using(p) {
                    long created=0;string creation=p["CreationDate"] as string;
                    if(!String.IsNullOrEmpty(creation))try{created=ManagementDateTimeConverter.ToDateTime(creation).ToUniversalTime().ToFileTimeUtc();}catch(ArgumentException){}
                    int pid=Convert.ToInt32(p["ProcessId"]);
                    result[pid]=new ProcessData{Pid=pid,Parent=Convert.ToInt32(p["ParentProcessId"]),Name=Convert.ToString(p["Name"]),Image=Convert.ToString(p["ExecutablePath"]),Command=Convert.ToString(p["CommandLine"]),Created=created,Session=Convert.ToInt32(p["SessionId"])};
                }
            }
            return result;
        }
        static bool OwnApplication(ProcessData p){return !String.IsNullOrEmpty(p.Image)&&p.Image.StartsWith(Paths.Root+"\\",StringComparison.OrdinalIgnoreCase);}
        static bool Tool(ProcessData p){return ToolMarker.IsMatch((p.Image??"")+" "+(p.Command??""));}
        internal static string ToolEvidence(ProcessData p){
            var match=ToolMarker.Match((p.Image??"")+" "+(p.Command??""));if(!match.Success)return null;
            if(match.Groups["blender"].Success)return "Blender MCP（blender.mcp）";
            if(match.Groups["mcp"].Success)return "MCP 辅助服务（"+match.Groups["mcp"].Value+"）";
            if(match.Groups["language"].Success)return "语言服务（"+match.Groups["language"].Value+"）";
            if(match.Groups["repl"].Success)return "REPL 工具（"+match.Groups["repl"].Value+"）";
            if(match.Groups["jetbrains"].Success)return "JetBrains 构建辅助进程（"+match.Groups["jetbrains"].Value+"）";
            if(match.Groups["gradle"].Success)return "Gradle 守护进程（org.gradle.launcher.daemon）";
            return "制品生成工具（@oai/artifact-tool）";
        }
        static bool Runtime(ProcessData p){return RuntimeName.IsMatch(p.Name??"");}
        static bool Candidate(ProcessData p,HashSet<int> listening,HashSet<int> managed) {
            if(p.Pid<=4||p.Pid==Process.GetCurrentProcess().Id||managed.Contains(p.Pid)||OwnApplication(p))return false;
            if(Runtime(p))return true;
            return listening.Contains(p.Pid)&&!String.IsNullOrEmpty(p.Image)&&!p.Image.StartsWith(WindowsRoot,StringComparison.OrdinalIgnoreCase);
        }
        static bool ValidParent(ProcessData child,ProcessData parent){return child.Pid!=parent.Pid&&child.Session==parent.Session&&child.Created>0&&parent.Created>0&&child.Created>=parent.Created;}
        internal static ProcessData[] Descendants(ProcessData root,Dictionary<int,ProcessData> all) {
            var result=new List<ProcessData>{root};var seen=new HashSet<int>{root.Pid};
            for(int i=0;i<result.Count;i++)foreach(var child in all.Values.Where(x=>x.Parent==result[i].Pid))
                if(!seen.Contains(child.Pid)&&ValidParent(child,result[i])){seen.Add(child.Pid);result.Add(child);}
            return result.ToArray();
        }
        // Read only explicitly referenced local Java argument files; never execute their contents.
        internal static string[] JavaFileArguments(string text) {
            var result=new List<string>();var token=new StringBuilder();char quote='\0';bool started=false;
            for(int i=0;i<text.Length;i++) {
                char c=text[i];if(c=='\ufeff'&&i==0)continue;
                if(quote=='\0'&&c=='#'){while(i<text.Length&&text[i]!='\n'&&text[i]!='\r')i++;c=' ';}
                if(quote=='\0'&&Char.IsWhiteSpace(c)){if(started){result.Add(token.ToString());token.Clear();started=false;}continue;}
                if(c=='\''||c=='"'){if(quote=='\0'){quote=c;started=true;continue;}if(quote==c){quote='\0';continue;}}
                if(quote!='\0'&&c=='\\'&&i+1<text.Length) {
                    char next=text[++i];if(next=='\n'||next=='\r'){while(i+1<text.Length&&Char.IsWhiteSpace(text[i+1]))i++;continue;}
                    c=next=='n'?'\n':next=='r'?'\r':next=='t'?'\t':next=='f'?'\f':next;
                }
                token.Append(c);started=true;
            }
            if(started)result.Add(token.ToString());return result.ToArray();
        }
        static string[] EffectiveArgs(ProcessData p) {
            if(p.ExpandedArgs!=null)return p.ExpandedArgs;
            var args=ProcessAccess.Arguments(p.Command);if(!p.Name.StartsWith("java",StringComparison.OrdinalIgnoreCase))return p.ExpandedArgs=args;
            var expanded=new List<string>();bool disabled=false;int files=0;
            foreach(string arg in args) {
                if(arg=="--disable-@files")disabled=true;
                if(!disabled&&arg.StartsWith("@")&&!arg.StartsWith("@@")&&files++<8)try {
                    string path=arg.Substring(1);
                    if(Regex.IsMatch(path,@"^[A-Za-z]:[/\\]")&&File.Exists(path)&&new FileInfo(path).Length<1048576){expanded.AddRange(JavaFileArguments(File.ReadAllText(path)));continue;}
                }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
                expanded.Add(arg);
            }
            return p.ExpandedArgs=expanded.ToArray();
        }
        static string Project(ProcessData p) {
            if(p.Name.StartsWith("java",StringComparison.OrdinalIgnoreCase))return JavaProject(p);
            var values=new List<string>();
            foreach(string arg in EffectiveArgs(p).Skip(1)) {
                foreach(string path in arg.Split(';')) {
                    string value=path.Trim('"');if(value.StartsWith("-"))continue;
                    try {if(!Path.IsPathRooted(value))continue;}catch(ArgumentException){continue;}
                    values.Add(value);
                }
            }
            foreach(string value in values) {
                    int modules=value.IndexOf("\\node_modules\\",StringComparison.OrdinalIgnoreCase);if(modules<0)modules=value.IndexOf("/node_modules/",StringComparison.OrdinalIgnoreCase);
                    if(modules>0&&Directory.Exists(value.Substring(0,modules)))return value.Substring(0,modules);
                    int classes=value.IndexOf("\\target\\classes",StringComparison.OrdinalIgnoreCase);if(classes>0&&Directory.Exists(value.Substring(0,classes)))return value.Substring(0,classes);
            }
            foreach(string value in values) {
                    string ext;try{ext=Path.GetExtension(value).ToLowerInvariant();}catch(ArgumentException){continue;}
                    if(File.Exists(value)&&new[]{".jar",".js",".mjs",".cjs",".py",".pyw"}.Contains(ext)) {
                        var folder=new DirectoryInfo(Path.GetDirectoryName(value));string fallback=folder.FullName;
                        for(int n=0;n<6&&folder!=null;n++,folder=folder.Parent)
                            if(new[]{"package.json","pom.xml","pyproject.toml",".git"}.Any(f=>File.Exists(Path.Combine(folder.FullName,f))||Directory.Exists(Path.Combine(folder.FullName,f))))return folder.FullName;
                        return fallback;
                    }
            }
            return "";
        }
        static string AncestorProject(string path) {
            var folder=new DirectoryInfo(path);
            for(int n=0;n<12&&folder!=null;n++,folder=folder.Parent)
                if(new[]{"pom.xml","build.gradle","build.gradle.kts",".git"}.Any(f=>File.Exists(Path.Combine(folder.FullName,f))||Directory.Exists(Path.Combine(folder.FullName,f))))return folder.FullName;
            return "";
        }
        static string JavaProject(ProcessData p) {
            var args=EffectiveArgs(p);string main=null;
            for(int i=1;i<args.Length;i++) {
                if(args[i]=="-jar"&&i+1<args.Length&&Path.IsPathRooted(args[i+1])&&File.Exists(args[i+1])) {
                    string folder=Path.GetDirectoryName(args[i+1]);string project=AncestorProject(folder);return String.IsNullOrEmpty(project)?folder:project;
                }
                if(new[]{"-cp","-classpath","--class-path","-p","--module-path","--add-opens","--add-exports","--add-modules"}.Contains(args[i])){i++;continue;}
                if(!args[i].StartsWith("-")&&Regex.IsMatch(args[i],@"^[\w$]+(?:\.[\w$]+)*$")){main=args[i];break;}
            }
            if(main!=null)for(int i=1;i+1<args.Length;i++)if(new[]{"-cp","-classpath","--class-path"}.Contains(args[i])) {
                foreach(string part in args[i+1].Split(';'))try {
                    if(Path.IsPathRooted(part)&&Directory.Exists(part)&&File.Exists(Path.Combine(part,main.Replace('.',Path.DirectorySeparatorChar)+".class"))) {
                        string project=AncestorProject(part);return String.IsNullOrEmpty(project)?part:project;
                    }
                }catch(ArgumentException){}
            }
            foreach(string arg in ProcessAccess.Arguments(p.Command).Skip(1))if(arg.StartsWith("@"))try {
                string path=arg.Substring(1);if(Path.IsPathRooted(path)&&File.Exists(path)){string project=AncestorProject(Path.GetDirectoryName(path));if(!String.IsNullOrEmpty(project))return project;}
            }catch(ArgumentException){}
            return "";
        }
        static string Kind(ProcessData root,string commands) {
            if(Regex.IsMatch(commands,@"(?i)(?:[/\\]vite[/\\]|\bvite(?:\.js)?\b)"))return "Vite";
            if(Regex.IsMatch(commands,@"(?i)vue-cli-service|vue-cli[/\\]"))return "Vue CLI";
            if(Regex.IsMatch(commands,@"(?i)webpack-dev-server"))return "Webpack";
            if(Regex.IsMatch(commands,@"(?i)uvicorn|gunicorn|flask|django"))return "Python Web";
            if(root.Name.StartsWith("java",StringComparison.OrdinalIgnoreCase))return "Java";
            if(root.Name.StartsWith("node",StringComparison.OrdinalIgnoreCase))return "Node";
            return Runtime(root)?"Python":"监听程序";
        }
        static string Target(ProcessData p) {
            var args=EffectiveArgs(p);
            for(int i=1;i<args.Length;i++) {
                if(args[i]=="-jar"&&i+1<args.Length)return Path.GetFileNameWithoutExtension(args[i+1]);
                if(args[i]=="-m"&&i+1<args.Length)return args[i+1];
                if(Regex.IsMatch(args[i],@"(?i)\.(?:py|pyw|js|mjs|cjs)$"))return Path.GetFileNameWithoutExtension(args[i]);
            }
            if(p.Name.StartsWith("java",StringComparison.OrdinalIgnoreCase)) {
                for(int i=1;i<args.Length;i++) {
                    if(new[]{"-cp","-classpath","--class-path","-p","--module-path"}.Contains(args[i])){i++;continue;}
                    if(!args[i].StartsWith("-")&&Regex.IsMatch(args[i],@"^[\w$]+(?:\.[\w$]+)*$"))return args[i].Split('.').Last();
                }
            }
            return Path.GetFileNameWithoutExtension(p.Name);
        }
        static string Identity(ProcessData root,string project) {
            var args=ProcessAccess.Arguments(Redact(String.Join(" ",EffectiveArgs(root).Select(Native.Quote))));
            var stable=args.Skip(1).Where(x=>!x.StartsWith("-javaagent:",StringComparison.OrdinalIgnoreCase)&&!x.StartsWith("-agentlib:jdwp",StringComparison.OrdinalIgnoreCase));
            return Hash((root.Image??root.Name).ToLowerInvariant()+"\n"+project.ToLowerInvariant()+"\n"+String.Join(" ",stable.Select(Native.Quote))).Substring(0,24);
        }
        static int[] Ports(Dictionary<int,HashSet<int>> ports,HashSet<int> pids){return ports.Where(x=>x.Value.Any(pids.Contains)).Select(x=>x.Key).OrderBy(x=>x).ToArray();}
        internal static ScanResult Scan(bool persist=true) {
            var all=Snapshot();var tcp=Native.ListenerOwners();var udp=ProcessAccess.UdpOwners();
            var listeners=new HashSet<int>(tcp.Values.SelectMany(x=>x).Concat(udp.Values.SelectMany(x=>x)));
            var managed=new HashSet<int>(Paths.All().SelectMany(d=>Native.Pids(Paths.Name(d.Id,"job"))));
            var candidates=all.Values.Where(x=>Candidate(x,listeners,managed)).ToDictionary(x=>x.Pid);
            var roots=new HashSet<int>();
            foreach(var candidate in candidates.Values) {
                var current=candidate;var root=candidate;var seen=new HashSet<int>{candidate.Pid};
                for(int level=0;level<12;level++) {
                    ProcessData parent;if(!all.TryGetValue(current.Parent,out parent)||seen.Contains(parent.Pid)||!ValidParent(current,parent))break;
                    seen.Add(parent.Pid);
                    if(candidates.ContainsKey(parent.Pid)&&Runtime(parent))root=parent;
                    else if(!new[]{"cmd.exe","powershell.exe","pwsh.exe","conhost.exe"}.Contains(parent.Name.ToLowerInvariant()))break;
                    current=parent;
                }
                roots.Add(root.Pid);
            }
            var live=new List<DiscoveredService>();
            foreach(int pid in roots) {
                ProcessData p=all[pid];var children=Descendants(p,all).Where(x=>!managed.Contains(x.Pid)).ToArray();
                var childPids=new HashSet<int>(children.Select(x=>x.Pid));
                string project=children.Select(Project).FirstOrDefault(x=>!String.IsNullOrEmpty(x))??"";
                string id=Identity(p,project),restriction="",executable=p.Image;long created=p.Created;bool canStop=false;
                var toolHit=children.Select(x=>new{Process=x,Evidence=ToolEvidence(x)}).FirstOrDefault(x=>x.Evidence!=null);bool tool=toolHit!=null;
                try {using(var access=new ProcessAccess(pid,false)){
                    if(!access.Alive)continue;created=access.Created;
                    // WMI may retain an NVM link path. Scan and stop must use the same handle-based image path.
                    // Keep p.Image unchanged: existing record IDs, labels and ignore rules use the launch identity.
                    executable=access.Image;
                    canStop=Runtime(p)&&access.Owner==ProcessAccess.UserSid&&!access.Critical&&!tool;
                    if(access.Owner!=ProcessAccess.UserSid)restriction="其他用户的进程，仅查看";
                    else if(access.Critical)restriction="系统关键进程，仅查看";
                }} catch(System.ComponentModel.Win32Exception){restriction="无法核验进程权限，仅查看";}
                if(tool)restriction="开发工具辅助进程，仅查看";
                if(!Runtime(p))restriction="其他监听程序，仅查看";
                if(String.IsNullOrWhiteSpace(p.Command)){canStop=false;restriction="无法读取启动信息，仅查看";}
                string kind=Kind(p,String.Join(" ",children.Select(x=>x.Command)));
                string automaticCategory=ServiceClassification.Automatic(tool,kind);
                string evidence=tool?(toolHit.Process.Pid==pid?"根进程":"子进程")+"的启动路径或参数命中 "+toolHit.Evidence+"；当前规则将整个进程组归为工具。":kind=="监听程序"?"发现 TCP / UDP 监听端口；未识别为 Python、Java、Node 等运行环境，也未命中工具规则。":"根据程序及启动参数识别为 "+kind+"；进程组未命中已知工具规则，自动归为业务服务（规则推断）。";
                string target=Target(p);string name=String.IsNullOrEmpty(project)||(kind=="Java"&&target!="java"&&target!="javaw")?target:new DirectoryInfo(project).Name;
                var ports=Ports(tcp,childPids);var udpPorts=Ports(udp,childPids);
                string safeCommand=Redact(p.Command);if(safeCommand.Length>6000)safeCommand=safeCommand.Substring(0,6000)+" ...（已截断）";
                live.Add(new DiscoveredService{Id=id,InstanceKey=id+"."+pid+"."+created.ToString(CultureInfo.InvariantCulture),Name=name,Kind=kind,Status="运行中",Source="外部启动",Pid=pid,Created=created,Pids=childPids.OrderBy(x=>x).ToArray(),ProcessCreated=children.ToDictionary(x=>x.Pid.ToString(CultureInfo.InvariantCulture),x=>x.Pid==pid?created:x.Created),TcpPorts=ports,UdpPorts=udpPorts,Executable=executable,ProjectDirectory=project,CommandSummary=safeCommand,RawCommand=p.Command,Alive=true,CanStop=canStop,ToolProcess=tool,AutomaticCategory=automaticCategory,ClassificationEvidence=evidence,Restriction=restriction,LastSeen=DateTimeOffset.Now.ToString("o")});
            }
            using(var guard=new OperationLock("discovery-catalog")) {
                var catalog=Catalog();var ignored=new HashSet<string>(catalog.Ignored.Select(x=>x.Id));
                live=live.Where(x=>!ignored.Contains(x.Id)).ToList();bool changed=false;
                foreach(var item in live) {
                    var record=catalog.Records.FirstOrDefault(x=>x.Id==item.Id);
                    if(record==null) {record=new DiscoveredRecord{Id=item.Id,FirstSeen=item.LastSeen};catalog.Records.Add(record);changed=true;}
                    if(!record.CustomName)record.Name=item.Name;else item.Name=record.Name;
                    item.Purpose=record.Purpose;item.Notes=record.Notes;
                    DateTimeOffset previous;
                    if(!DateTimeOffset.TryParse(record.LastSeen,out previous)||(DateTimeOffset.Now-previous).TotalSeconds>=15||record.Kind!=item.Kind||record.AutomaticCategory!=item.AutomaticCategory||record.ClassificationEvidence!=item.ClassificationEvidence||record.Executable!=item.Executable||record.ProjectDirectory!=item.ProjectDirectory||!(record.LastPorts??new int[0]).SequenceEqual(item.TcpPorts)||!(record.LastPids??new int[0]).SequenceEqual(item.Pids)) {
                        record.LastSeen=item.LastSeen;record.Kind=item.Kind;record.Executable=item.Executable;record.ProjectDirectory=item.ProjectDirectory;record.CommandSummary=item.CommandSummary;
                        record.LastPorts=item.TcpPorts;record.LastPids=item.Pids;record.ToolProcess=item.ToolProcess;record.AutomaticCategory=item.AutomaticCategory;record.ClassificationEvidence=item.ClassificationEvidence;changed=true;
                    }
                    ServiceClassification.Apply(item,record);
                }
                var liveIds=new HashSet<string>(live.Select(x=>x.Id));
                foreach(var record in catalog.Records.Where(x=>!liveIds.Contains(x.Id)&&!ignored.Contains(x.Id))){
                    var history=new DiscoveredService{Id=record.Id,InstanceKey=record.Id+".history",Name=record.Name,Purpose=record.Purpose,Notes=record.Notes,Kind=record.Kind,Status="未运行",Source="发现记录",Pids=new int[0],TcpPorts=record.LastPorts??new int[0],UdpPorts=new int[0],Executable=record.Executable,ProjectDirectory=record.ProjectDirectory,CommandSummary=record.CommandSummary,LastSeen=record.LastSeen,ToolProcess=record.ToolProcess,AutomaticCategory=record.AutomaticCategory,ClassificationEvidence=record.ClassificationEvidence,Restriction="历史记录，不能执行强制停止"};
                    ServiceClassification.Apply(history,record);live.Add(history);
                }
                if(persist&&changed)Paths.Write(CatalogFile,catalog);
                return new ScanResult{ScannedAt=DateTimeOffset.Now.ToString("o"),Services=live.OrderByDescending(x=>x.Alive).ThenBy(x=>x.Name).ToArray(),IgnoredCount=catalog.Ignored.Count,ManagedProcessesExcluded=managed.Count};
            }
        }
        internal static void Describe(string id,DiscoveryMetadata metadata) {
            if(metadata==null||String.IsNullOrWhiteSpace(metadata.Name)||metadata.Name.Length>160||(metadata.Purpose??"").Length>2000||(metadata.Notes??"").Length>5000)throw new ArgumentException("请填写服务名称，并缩短过长的用途或备注。");
            using(var guard=new OperationLock("discovery-catalog")) {
                var c=Catalog();var r=c.Records.FirstOrDefault(x=>x.Id==id);if(r==null)throw new InvalidOperationException("记录不存在，请先扫描。");
                r.Name=metadata.Name.Trim();r.CustomName=true;r.Purpose=metadata.Purpose;r.Notes=metadata.Notes;Paths.Write(CatalogFile,c);
            }
        }
        internal static void Classify(string id,string category){
            category=(category??"").Trim().ToLowerInvariant();
            if(category!=ServiceClassification.Auto&&!ServiceClassification.Manual(category))throw new ArgumentException("分类应为 auto（自动识别）、business（业务服务）或 tool（工具进程）。");
            using(var guard=new OperationLock("discovery-catalog")){
                var catalog=Catalog();var record=catalog.Records.FirstOrDefault(x=>x.Id==id);
                if(record==null)throw new InvalidOperationException("记录不存在，请先扫描。");
                record.ManualCategory=category==ServiceClassification.Auto?null:category;record.ClassifiedAt=DateTimeOffset.Now.ToString("o");Paths.Write(CatalogFile,catalog);
            }
        }
        internal static void Ignore(string id) {
            using(var guard=new OperationLock("discovery-catalog")) {
                var c=Catalog();var r=c.Records.FirstOrDefault(x=>x.Id==id);if(r==null)throw new InvalidOperationException("记录不存在。");
                if(!c.Ignored.Any(x=>x.Id==id)){c.Ignored.Add(new IgnoreRule{Id=id,Name=r.Name,Executable=r.Executable,IgnoredAt=DateTimeOffset.Now.ToString("o")});Paths.Write(CatalogFile,c);}
            }
        }
        internal static void Unignore(string id){using(var guard=new OperationLock("discovery-catalog")){var c=Catalog();c.Ignored.RemoveAll(x=>x.Id==id);Paths.Write(CatalogFile,c);}}
        internal static void Forget(string id) {
            if(Scan(false).Services.Any(x=>x.Id==id&&x.Alive))throw new InvalidOperationException("服务仍在运行，请使用“忽略”，或退出后清除历史记录。");
            using(var guard=new OperationLock("discovery-catalog")){var c=Catalog();c.Records.RemoveAll(x=>x.Id==id);Paths.Write(CatalogFile,c);}
        }
        internal static ServiceDefinition Draft(DiscoveredService item) {
            var args=ProcessAccess.Arguments(item.Alive?item.RawCommand:item.CommandSummary);
            if(args.Length==0||item.CommandSummary.Contains("（已截断）")||Redact(item.Alive?item.RawCommand:item.CommandSummary).Contains("[已隐藏]"))throw new InvalidOperationException("启动信息不完整或包含已隐藏参数，需要 Codex 根据项目启动配置创建托管服务。");
            return new ServiceDefinition{Id=ServiceIds.Suggest(item.Name),Name=item.Name,Purpose=item.Purpose,Notes=item.Notes,Executable=item.Executable,Arguments=String.Join(" ",args.Skip(1).Select(Native.Quote)),WorkingDirectory=item.ProjectDirectory,PathPrepend=String.IsNullOrEmpty(item.Executable)?"":Path.GetDirectoryName(item.Executable),Port=item.TcpPorts.Length==1?item.TcpPorts[0]:0};
        }
        internal static void ValidateStopIdentity(DiscoveredService selected,ProcessAccess root) {
            if(root.Pid!=selected.Pid)throw new InvalidOperationException("进程 PID 已变化，已拒绝强制停止；请重新扫描。");
            if(!root.Alive)throw new InvalidOperationException("该次进程已经退出，已拒绝强制停止；请重新扫描。");
            if(root.Created!=selected.Created)throw new InvalidOperationException("进程创建时间已变化，可能发生 PID 复用，已拒绝强制停止；请重新扫描。");
            if(!String.Equals(root.Image,selected.Executable,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("进程可执行程序路径与扫描结果不一致，已拒绝强制停止；请重新扫描。");
            if(root.Owner!=ProcessAccess.UserSid)throw new InvalidOperationException("进程不属于当前用户，已拒绝强制停止。");
            if(root.Critical)throw new InvalidOperationException("目标是系统关键进程，已拒绝强制停止。");
        }
        internal static int[] EmergencyStop(string instanceKey) {
            // The immutable observation key includes creation time, so a recycled PID is rejected.
            var selected=Scan(false).Services.SingleOrDefault(x=>x.InstanceKey==instanceKey&&x.Alive);
            if(selected==null)throw new InvalidOperationException("该次进程已经退出或身份已变化，已拒绝强制停止；请重新扫描。");
            if(!selected.CanStop)throw new InvalidOperationException(selected.Restriction);
            var pinned=new Dictionary<int,ProcessAccess>();var parentCreation=new Dictionary<int,long>();
            try {
                var root=new ProcessAccess(selected.Pid,true);pinned.Add(root.Pid,root);
                ValidateStopIdentity(selected,root);
                parentCreation[root.Pid]=root.Created;
                for(int pass=0;pass<5;pass++) {
                    var snapshot=Snapshot();bool more=true;
                    while(more) {
                        more=false;
                        foreach(var p in snapshot.Values) {
                            if(pinned.ContainsKey(p.Pid)||!parentCreation.ContainsKey(p.Parent)||p.Created+10<parentCreation[p.Parent])continue;
                            // Holding handles pins each identity; never use a PID-only kill command.
                            ProcessAccess access;
                            try{access=new ProcessAccess(p.Pid,true);}catch(System.ComponentModel.Win32Exception error){
                                if(error.NativeErrorCode==87||error.NativeErrorCode==1168)continue;
                                throw new InvalidOperationException("子进程权限不足，未完成强制停止。");
                            }
                            if(Math.Abs(access.Created-p.Created)>10){access.Dispose();throw new InvalidOperationException("子进程身份已变化，请重新扫描。");}
                            if(access.Owner!=ProcessAccess.UserSid||access.Critical||OwnApplication(p)||Tool(p)){access.Dispose();throw new InvalidOperationException("发现受保护子进程，已停止强制停止操作。");}
                            pinned.Add(p.Pid,access);parentCreation[p.Pid]=access.Created;more=true;
                        }
                    }
                    root.Terminate();foreach(var access in pinned.Values.Where(x=>x.Pid!=root.Pid))access.Terminate();
                    foreach(var access in pinned.Values)if(!access.Wait(1000))throw new InvalidOperationException("部分进程尚未退出，强制停止未完成。");
                    Thread.Sleep(100);
                    var remaining=Snapshot().Values.Any(x=>!pinned.ContainsKey(x.Pid)&&parentCreation.ContainsKey(x.Parent)&&x.Created+10>=parentCreation[x.Parent]);
                    if(!remaining){Paths.Log("discovery","强制停止完成，记录 "+selected.Id+"，PID "+String.Join(",",pinned.Keys));return pinned.Keys.OrderBy(x=>x).ToArray();}
                }
                throw new InvalidOperationException("仍存在派生进程，请重新扫描；未宣称强制停止完成。");
            } finally{foreach(var access in pinned.Values)access.Dispose();}
        }
    }
}
