using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LocalServiceManager {
    public sealed class OperationRecord {
        public string Time {get;set;}
        public string Id {get;set;}
        public string Name {get;set;}
        public string Action {get;set;}
        public string Result {get;set;}
        public string Message {get;set;}
    }
    internal static class OperationHistory {
        internal static readonly string FilePath=Path.Combine(Paths.Logs,"operations.history.jsonl");
        internal static OperationRecord Append(string id,string name,string action,string result,string message,string path=null) {
            var record=new OperationRecord{Time=DateTimeOffset.Now.ToString("o"),Id=id,Name=name,Action=action,Result=result,Message=message};
            using(var guard=new OperationLock("@history")) {
                string target=path??FilePath;Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.AppendAllText(target,Paths.Json().Serialize(record)+Environment.NewLine,new UTF8Encoding(false));
            }
            return record;
        }
        internal static OperationRecord[] Read(string path=null) {
            string target=path??FilePath;if(!File.Exists(target))return new OperationRecord[0];
            var records=new List<OperationRecord>();
            foreach(string line in Paths.Tail(target).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))
                try {var item=Paths.Json().Deserialize<OperationRecord>(line);if(item!=null&&item.Time!=null)records.Add(item);} catch(ArgumentException) {}
            return records.Skip(Math.Max(0,records.Count-300)).ToArray();
        }
        internal static string Format(IEnumerable<OperationRecord> records) {
            return "最近操作记录（最多 300 条）；全部历史保存在日志目录的 operations.history.jsonl。"+
                Environment.NewLine+Environment.NewLine+String.Join(Environment.NewLine+Environment.NewLine,records.Reverse().Select(x=>
                DisplayTime(x.Time)+"  ["+x.Result+"] "+x.Action+" · "+x.Name+" ("+x.Id+")"+Environment.NewLine+x.Message));
        }
        static string DisplayTime(string text){DateTimeOffset value;return DateTimeOffset.TryParse(text,out value)?value.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"):text;}
    }
    public sealed class StartupFailure {
        public string Message {get;set;}
        public string StartedAt {get;set;}
        public string RecordedAt {get;set;}
    }
    internal static class StartupFailures {
        internal static string FilePath(string id){Paths.CheckId(id);return Path.Combine(Paths.State,id+".startup-failure.json");}
        internal static void Clear(string id){string path=FilePath(id);if(File.Exists(path))File.Delete(path);}
        internal static void Save(string id,string message) {
            Paths.Write(FilePath(id),new StartupFailure{Message=message,StartedAt=Paths.Last(id).StartedAt,RecordedAt=DateTimeOffset.Now.ToString("o")});
        }
        internal static StartupFailure Read(string id,RunState state) {
            string path=FilePath(id);if(!File.Exists(path))return null;
            StartupFailure failure;try{failure=Paths.Read<StartupFailure>(path);}catch(FileNotFoundException){return null;}if(failure==null||failure.StartedAt!=state.StartedAt)return null;
            DateTimeOffset stopped,recorded;
            if(state.Status=="stopped"&&DateTimeOffset.TryParse(state.UpdatedAt,out stopped)&&DateTimeOffset.TryParse(failure.RecordedAt,out recorded)&&stopped>=recorded)return null;
            return failure;
        }
    }
    public sealed class ManagedOrderData {
        public List<string> Order {get;set;}
        public ManagedOrderData(){Order=new List<string>();}
    }
    internal sealed class ManagedOrder {
        readonly string path;
        ManagedOrderData data;
        internal ManagedOrder(string file=null){path=file??Path.Combine(Paths.State,"managed-order.json");data=File.Exists(path)?Paths.Read<ManagedOrderData>(path):new ManagedOrderData();}
        internal string[] Apply(IEnumerable<string> ids) {
            var all=ids.Distinct().ToArray();var known=(data.Order??new List<string>()).Where(all.Contains);
            return known.Concat(all.Except(known).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)).Distinct().ToArray();
        }
        internal void Change(IEnumerable<string> allIds,IEnumerable<string> selected,string action) {
            using(var guard=new OperationLock("@order")) {
                if(File.Exists(path))data=Paths.Read<ManagedOrderData>(path);
                var order=Apply(allIds).ToList();var chosen=new HashSet<string>(selected.Where(order.Contains));
                if(action=="up"){for(int i=1;i<order.Count;i++)if(chosen.Contains(order[i])&&!chosen.Contains(order[i-1])){string swap=order[i-1];order[i-1]=order[i];order[i]=swap;}}
                else if(action=="down"){for(int i=order.Count-2;i>=0;i--)if(chosen.Contains(order[i])&&!chosen.Contains(order[i+1])){string swap=order[i+1];order[i+1]=order[i];order[i]=swap;}}
                else throw new ArgumentException("未知的顺序操作。");
                data.Order=order;
                Directory.CreateDirectory(Path.GetDirectoryName(path));Paths.Write(path,data);
            }
        }
    }
}
