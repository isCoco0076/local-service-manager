using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LocalServiceManager {
    internal sealed class ManagedOperation {
        internal string Id,Name,Action,Phase,Message;
        internal int Number;
        internal bool Active=true;
        internal ServiceStatus Status;
        internal CancellationTokenSource Cancellation;
        internal Task Work;
        internal TaskCompletionSource<bool> Issued;
        internal ManagedOperation Copy(){return new ManagedOperation{Id=Id,Name=Name,Action=Action,Phase=Phase,Message=Message,Number=Number,Active=Active,Status=Status,Cancellation=Cancellation,Work=Work};}
    }
    internal static class ManagedCapabilities {
        internal static bool Allows(string action,ServiceStatus status,ManagedOperation operation) {
            if(status==null)return false;
            if(operation!=null&&operation.Active) {
                if(operation.Action=="remove")return false;
                if(action=="stop")return operation.Phase=="等待启动"||operation.Phase=="启动中"||operation.Phase=="等待重启"||operation.Phase=="重启中";
                if(action=="emergency-stop")return operation.Action!="emergency-stop"&&operation.Phase!="取消中";
                return false;
            }
            switch(action) {
                case "start":return !status.Alive&&status.Status!="停止中"&&status.Status!="启动中"&&status.Status!="端口被占用";
                case "stop":case "restart":case "emergency-stop":return status.Alive;
                case "edit":case "remove":return !status.Alive&&status.Status!="启动中"&&status.Status!="停止中";
                case "annotate":return true;
                default:return false;
            }
        }
    }
    internal sealed class ManagedOperations {
        readonly object gate=new object();
        readonly Dictionary<string,ManagedOperation> current=new Dictionary<string,ManagedOperation>();
        readonly Queue<ManagedOperation> queue=new Queue<ManagedOperation>();
        readonly Func<string,string,CancellationToken,Action<ServiceStatus>,Action,ServiceStatus> execute;
        readonly Action<ManagedOperation,string> record;
        readonly int interval;
        readonly Stopwatch clock=Stopwatch.StartNew();
        bool dispatching;
        long lastDispatch=-1;
        internal event Action<ManagedOperation> Changed;
        internal ManagedOperations(Func<string,string,CancellationToken,Action<ServiceStatus>,Action,ServiceStatus> executor=null,Action<ManagedOperation,string> recorder=null,int intervalMilliseconds=3000) {
            execute=executor??Execute;record=recorder??Record;interval=intervalMilliseconds;
        }
        static string Label(string action){return action=="start"?"启动":action=="stop"?"停止":action=="restart"?"重启":action=="remove"?"移除配置":"强制停止";}
        static void Record(ManagedOperation item,string result){OperationHistory.Append(item.Id,item.Name,Label(item.Action),result,item.Message);}
        static ServiceStatus Execute(string action,string id,CancellationToken cancellation,Action<ServiceStatus> progress,Action launched) {
            switch(action) {
                case "start":return Engine.Start(id,cancellation,progress,launched);
                case "stop":return Engine.Stop(id,cancellation);
                case "restart":return Engine.Restart(id,cancellation,progress,launched);
                case "emergency-stop":cancellation.ThrowIfCancellationRequested();return Engine.EmergencyStop(id);
                case "remove":cancellation.ThrowIfCancellationRequested();Engine.Remove(id);return null;
                default:throw new ArgumentException("不支持的托管操作。");
            }
        }
        internal bool HasActive {get{lock(gate)return current.Values.Any(x=>x.Active);}}
        internal ManagedOperation Get(string id){lock(gate){ManagedOperation value;return current.TryGetValue(id,out value)?value.Copy():null;}}
        internal ManagedOperation[] Snapshot(){lock(gate)return current.Values.Select(x=>x.Copy()).ToArray();}
        void Publish(ManagedOperation item){var handler=Changed;if(handler!=null)handler(item.Copy());}
        void Remember(ManagedOperation item,string result){try{record(item.Copy(),result);}catch(Exception error){item.Message+="；操作记录写入失败："+error.Message;}}
        internal bool Submit(string action,ServiceStatus status,int number) {
            ManagedOperation item,previous;bool cancelQueued=false;
            lock(gate) {
                current.TryGetValue(status.Id,out previous);
                if(!ManagedCapabilities.Allows(action,status,previous))return false;
                item=new ManagedOperation{Id=status.Id,Name=status.Name,Action=action,Number=number,Status=status,Cancellation=new CancellationTokenSource(),Issued=new TaskCompletionSource<bool>(),Phase=action=="start"?"等待启动":action=="restart"?"等待重启":action=="remove"?"移除中":action=="emergency-stop"?"强制停止中":"停止中",Message="已提交后台处理"};
                if(previous!=null&&previous.Active) {
                    previous.Cancellation.Cancel();
                    bool wasQueued=previous.Work==null;
                    cancelQueued=wasQueued&&!status.Alive;
                    if(wasQueued){previous.Active=false;previous.Phase="已取消";previous.Message="已取消尚未发起的"+Label(previous.Action);Remember(previous,"已取消");previous.Cancellation.Dispose();}
                    item.Phase=cancelQueued?"已取消":action=="emergency-stop"?"强制停止中":"停止中";
                }
                current[item.Id]=item;
                if(cancelQueued){item.Active=false;item.Message="已取消等待中的启动，没有启动服务。";Remember(item,"成功");item.Cancellation.Dispose();}
                else if(action=="start"||action=="restart"){
                    queue.Enqueue(item);Remember(item,"已排队");
                    if(!dispatching){dispatching=true;Task.Run((Func<Task>)Dispatch);}
                } else {
                    Remember(item,"已提交");
                    Task preceding=previous!=null?previous.Work:null;
                    item.Work=Task.Run(async()=>{if(preceding!=null)try{await preceding;}catch{}await Launch(item);});
                }
                Publish(item);
            }
            return true;
        }
        async Task Dispatch() {
            while(true) {
                ManagedOperation item;int delay;
                lock(gate) {
                    while(queue.Count>0&&(!queue.Peek().Active||queue.Peek().Cancellation.IsCancellationRequested)){
                        var cancelled=queue.Dequeue();if(cancelled.Active){cancelled.Active=false;cancelled.Phase="已取消";cancelled.Message="已取消等待中的启动。";Remember(cancelled,"已取消");Publish(cancelled);cancelled.Cancellation.Dispose();}
                    }
                    if(queue.Count==0){dispatching=false;return;}
                    item=queue.Peek();delay=lastDispatch<0?0:(int)Math.Max(0,interval-(clock.ElapsedMilliseconds-lastDispatch));
                }
                if(delay>0){await Task.Delay(delay);continue;}
                lock(gate) {
                    if(queue.Count==0||queue.Peek()!=item)continue;
                    queue.Dequeue();if(!item.Active||item.Cancellation.IsCancellationRequested)continue;
                    item.Phase=item.Action=="restart"?"重启中":"启动中";item.Message=item.Action=="restart"?"正在停止旧实例，确认进程退出与端口释放后再启动。":"正在下发启动命令；之后后台等待进程、端口和健康检查。";
                    item.Work=Launch(item);Publish(item);
                }
                // Wait only for the launch command, never for service readiness.
                // Registration and process setup can take time on a cold machine.
                await item.Issued.Task;
                lock(gate)lastDispatch=clock.ElapsedMilliseconds;
            }
        }
        Task Launch(ManagedOperation item) {
            return Task.Factory.StartNew(()=>{
                string result;
                try {
                    item.Cancellation.Token.ThrowIfCancellationRequested();
                    var status=execute(item.Action,item.Id,item.Cancellation.Token,value=>{
                        lock(gate){if(current[item.Id]!=item||item.Cancellation.IsCancellationRequested)return;bool changed=item.Status==null||value.Status!=item.Status.Status||value.Detail!=item.Status.Detail||!((value.Pids??new int[0]).SequenceEqual(item.Status.Pids??new int[0]));item.Status=value;item.Message=value.Detail;if(changed)Publish(item);}
                    },()=>{lock(gate){item.Message="启动命令已下发，后台等待就绪；下一项在 3 秒后发起。";Remember(item,"已发起");Publish(item);}item.Issued.TrySetResult(true);});
                    lock(gate){item.Status=status;item.Phase=status==null?"已移除":status.Status;item.Message=status==null?"配置已移除，项目与日志保留。":status.Detail;result="成功";}
                } catch(OperationCanceledException){lock(gate){item.Phase="已取消";item.Message="已取消等待，后续停止操作将接续处理。";result="已取消";}}
                  catch(Exception error){lock(gate){item.Phase=item.Action=="start"||item.Action=="restart"?"启动失败":"操作失败";item.Message=error.Message;result="失败";}
                    try{item.Status=Engine.Status(Paths.Load(item.Id));}catch{}
                }
                item.Issued.TrySetResult(true);
                lock(gate){item.Active=false;Remember(item,result);if(current[item.Id]==item)Publish(item);item.Cancellation.Dispose();}
            },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }
    }
}
