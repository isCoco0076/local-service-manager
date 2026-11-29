using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace LocalServiceManager {
    internal sealed class AdoptionResult {
        internal bool Saved,StopAttempted,ExternalStopped,Success;
        internal string Stage,Error,Id,Name;
        internal ServiceStatus Status;
        internal string Message {
            get {
                if(Success)return "[成功] "+Name+"：配置已保存，原外部服务及子进程已退出，托管启动完成。\r\n"+Status.Detail;
                string state=!Saved?"配置未保存，未执行外部停止和托管启动。":!StopAttempted?"配置已保存，未执行外部停止和托管启动。":!ExternalStopped?"配置已保存；外部停止未确认完成，未执行托管启动。":"配置已保存，原外部服务已停止；托管尚未确认就绪。请查看托管列表的状态与日志，修正后再启动。";
                return "[失败] "+Name+" · "+Stage+"\r\n"+state+"\r\n"+Error;
            }
        }
    }
    internal static class ServiceAdoption {
        static DiscoveredService Current(DiscoveredService source) {
            if(source==null||!source.Alive)throw new InvalidOperationException("请选择正在运行的外部服务。");
            var matches=Discovery.Scan(false).Services.Where(x=>x.Alive).ToArray();
            var current=matches.SingleOrDefault(x=>x.InstanceKey==source.InstanceKey);
            if(current==null)throw new InvalidOperationException("原外部进程已退出或身份已变化，请重新扫描后配置托管。");
            if(!current.CanStop)throw new InvalidOperationException(current.Restriction);
            if(matches.Count(x=>x.Id==current.Id)>1)throw new InvalidOperationException("相同启动特征存在多个外部实例，请先明确需要保留的实例，再执行转托管。");
            return current;
        }
        static void CheckPort(ServiceDefinition definition,DiscoveredService source) {
            if(definition.Port==0)return;
            HashSet<int> owners;
            if(Native.ListenerOwners().TryGetValue(definition.Port,out owners)&&owners.Any(x=>!source.Pids.Contains(x)))
                throw new InvalidOperationException("配置端口被其他进程占用，未停止所选外部服务。");
        }
        static void WaitForRelease(ServiceDefinition definition,DiscoveredService source) {
            var ports=new HashSet<int>(source.TcpPorts??new int[0]);if(definition.Port>0)ports.Add(definition.Port);
            var deadline=DateTime.UtcNow.AddSeconds(5);
            while(true) {
                var listeners=Native.ListenerOwners();
                if(!ports.Any(listeners.ContainsKey))break;
                if(DateTime.UtcNow>=deadline)throw new InvalidOperationException("原监听端口尚未释放或已被其他进程重新占用，未启动托管服务。");
                Thread.Sleep(150);
            }
            if(Discovery.Scan(false).Services.Any(x=>x.Alive&&x.Id==source.Id))
                throw new InvalidOperationException("同一外部服务又被原启动器拉起，未重复启动托管服务。请先停用原启动器的自动重启。");
        }
        internal static AdoptionResult Apply(ServiceDefinition definition,DiscoveredService source,Action<string> progress=null) {
            var result=new AdoptionResult{Id=definition.Id,Name=definition.Name};
            Action<string> stage=value=>{result.Stage=value;if(progress!=null)progress(value);};
            try {
                stage("校验配置与外部进程");definition.Validate();
                if(source==null)throw new InvalidOperationException("仅从外部发现配置托管时可立即生效。");
                // Keep the service and source locks on this worker thread throughout the transition.
                using(var sourceLock=new OperationLock("adoption-"+source.Id))using(var serviceLock=new OperationLock(definition.Id)) {
                    var current=Current(source);CheckPort(definition,current);
                    stage("保存配置");Engine.Save(definition,false);result.Saved=true;
                    stage("停止外部服务");Current(source);CheckPort(definition,current);
                    result.StopAttempted=true;Discovery.EmergencyStop(source.InstanceKey);result.ExternalStopped=true;
                    stage("等待外部端口释放");WaitForRelease(definition,current);
                    stage("启动托管服务并检查就绪");result.Status=Engine.Start(definition.Id);
                    result.Success=result.Status.Alive&&result.Status.Ready;
                    if(!result.Success)throw new InvalidOperationException("托管服务尚未就绪，请查看状态与日志。");
                    stage("立即生效完成");
                }
            } catch(Exception error){result.Error=Discovery.Redact(error.Message);}
            return result;
        }
    }
}
