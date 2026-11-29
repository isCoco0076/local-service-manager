using System;
using System.Collections.Generic;
using System.Linq;

namespace LocalServiceManager {
    public sealed class BatchTarget {
        public string Key {get;set;}
        public string Name {get;set;}
        public bool CanStop {get;set;}
        public string Restriction {get;set;}
    }
    public sealed class BatchItemResult {
        public string Key {get;set;}
        public string Name {get;set;}
        public string Result {get;set;}
        public string Message {get;set;}
    }
    internal static class Batch {
        internal static BatchItemResult[] Run(string action,IEnumerable<BatchTarget> items,Action<int,int,string> progress=null) {
            var targets=items.GroupBy(x=>x.Key).Select(x=>x.First()).ToArray();var results=new List<BatchItemResult>();
            foreach(var target in targets) {
                var result=new BatchItemResult{Key=target.Key,Name=target.Name};
                try {
                    if(action=="external-stop"&&!target.CanStop){result.Result="跳过";result.Message=target.Restriction??"此进程只读";}
                    else {
                        switch(action) {
                            case "start":Engine.Start(target.Key);break;
                            case "stop":Engine.Stop(target.Key);break;
                            case "restart":Engine.Restart(target.Key);break;
                            case "emergency-stop":Engine.EmergencyStop(target.Key);break;
                            case "external-stop":Discovery.EmergencyStop(target.Key);break;
                            case "ignore":Discovery.Ignore(target.Key);break;
                            case "unignore":Discovery.Unignore(target.Key);break;
                            case "forget":Discovery.Forget(target.Key);break;
                            case "remove":Engine.Remove(target.Key);break;
                            default:throw new ArgumentException("不支持的批量操作。");
                        }
                        result.Result="成功";result.Message="已完成";
                    }
                } catch(Exception error){result.Result="失败";result.Message=error.Message;}
                results.Add(result);if(progress!=null)progress(results.Count,targets.Length,target.Name);
            }
            return results.ToArray();
        }
    }
}
