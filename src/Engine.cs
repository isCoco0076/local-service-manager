using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace LocalServiceManager {
    internal sealed class Scheduler : IDisposable {
        const string Marker="Local Service Manager v1; ";
        dynamic service,folder;
        internal Scheduler() {
            service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect(); folder=service.GetFolder("\\");
        }
        dynamic Find(string id) {
            try {return folder.GetTask(Paths.TaskName(id));}
            catch(Exception e) {if((uint)e.HResult==0x80070002) return null; throw;}
        }
        void CheckOwner(dynamic task) {
            if((string)task.Definition.RegistrationInfo.Description!=Marker+Paths.Root ||
               task.Definition.Actions.Count!=1 ||
               !String.Equals((string)task.Definition.Actions.Item(1).Path,Paths.App,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("同名计划任务不属于本管理器，已拒绝修改。");
        }
        internal bool Running(string id) {
            dynamic task=Find(id); if(task==null) return false;
            try {CheckOwner(task); return (int)task.State==4 || (int)task.State==2;}
            finally {Marshal.FinalReleaseComObject(task);}
        }
        internal void Register(string id,bool autoStart) {
            dynamic existing=Find(id);
            if(existing!=null) {
                try {CheckOwner(existing); if((int)existing.State==4 || (int)existing.State==2) throw new InvalidOperationException("请先停止服务再修改配置。");}
                finally {Marshal.FinalReleaseComObject(existing);}
            }
            dynamic definition=service.NewTask(0);
            try {
                string user=WindowsIdentity.GetCurrent().Name;
                definition.RegistrationInfo.Description=Marker+Paths.Root;
                definition.Principal.UserId=user;
                definition.Principal.LogonType=3; // InteractiveToken: no stored password or elevation.
                definition.Principal.RunLevel=0;
                definition.Settings.Enabled=true;
                definition.Settings.AllowDemandStart=true;
                definition.Settings.ExecutionTimeLimit="PT0S";
                definition.Settings.MultipleInstances=2;
                definition.Settings.DisallowStartIfOnBatteries=false;
                definition.Settings.StopIfGoingOnBatteries=false;
                definition.Settings.RunOnlyIfIdle=false;
                definition.Settings.StartWhenAvailable=false;
                dynamic action=definition.Actions.Create(0);
                action.Path=Paths.App;
                action.Arguments=id=="ui"?"--gui":"--run "+id;
                action.WorkingDirectory=Paths.Root;
                Marshal.FinalReleaseComObject(action);
                if(autoStart) {
                    dynamic trigger=definition.Triggers.Create(9); trigger.UserId=user; trigger.Delay="PT15S";
                    Marshal.FinalReleaseComObject(trigger);
                }
                dynamic registered=folder.RegisterTaskDefinition(Paths.TaskName(id),definition,6,user,null,3,null);
                Marshal.FinalReleaseComObject(registered);
            } finally {Marshal.FinalReleaseComObject(definition);}
        }
        internal void Start(string id) {
            dynamic task=Find(id); if(task==null) throw new InvalidOperationException("计划任务尚未注册。");
            try {CheckOwner(task); dynamic running=task.Run(null); Marshal.FinalReleaseComObject(running);}
            finally {Marshal.FinalReleaseComObject(task);}
        }
        internal void EnsureRegistered(string id,bool autoStart) {
            dynamic task=Find(id);bool reuse=false;
            if(task!=null)try {
                CheckOwner(task);
                reuse=(bool)task.Enabled&&(string)task.Definition.Actions.Item(1).Arguments==(id=="ui"?"--gui":"--run "+id)&&
                    (int)task.Definition.Triggers.Count==(autoStart?1:0);
            }finally{Marshal.FinalReleaseComObject(task);}
            if(!reuse)Register(id,autoStart);
        }
        internal void Stop(string id) {
            dynamic task=Find(id); if(task==null) return;
            try {CheckOwner(task); task.Stop(0);} finally {Marshal.FinalReleaseComObject(task);}
        }
        internal void Remove(string id) {
            dynamic task=Find(id); if(task==null) return;
            try {CheckOwner(task); if((int)task.State==4 || (int)task.State==2) throw new InvalidOperationException("服务仍在运行。");}
            finally {Marshal.FinalReleaseComObject(task);}
            folder.DeleteTask(Paths.TaskName(id),0);
        }
        public void Dispose() {
            if(folder!=null) Marshal.FinalReleaseComObject(folder);
            if(service!=null) Marshal.FinalReleaseComObject(service);
        }
    }

    internal static class Engine {
        internal static bool Healthy(string url) {
            if(String.IsNullOrWhiteSpace(url)) return true;
            try {
                var request=(HttpWebRequest)WebRequest.Create(url);
                request.Proxy=null; request.Timeout=1000; request.ReadWriteTimeout=1000; request.AllowAutoRedirect=false;
                using(var response=(HttpWebResponse)request.GetResponse()) return (int)response.StatusCode>=200 && (int)response.StatusCode<400;
            } catch(WebException) {return false;}
        }
        internal static ServiceStatus Status(ServiceDefinition definition) {
            var last=Paths.Last(definition.Id);var failure=StartupFailures.Read(definition.Id,last);
            int[] pids=Native.Pids(Paths.Name(definition.Id,"job"));
            var result=new ServiceStatus{Id=definition.Id,Name=definition.Name,Alive=pids.Length>0,Pids=pids,
                SupervisorPid=last.SupervisorPid,Port=definition.Port,StartedAt=last.StartedAt,AutoStart=definition.AutoStart};
            var listeners=Native.ListenerOwners();
            if(!result.Alive) {
                if(failure!=null){result.Status="启动失败";result.Detail=failure.Message;}
                else if(definition.Port>0 && listeners.ContainsKey(definition.Port)) {
                    result.Status="端口被占用"; result.Detail="端口由未托管进程使用，管理器不会停止它。";
                } else if(last.Status=="error" || last.Status=="exited") {
                    result.Status=last.Status=="error"?"启动失败":"已退出"; result.Detail=last.Message;
                } else {result.Status="已停止"; result.Detail="进程未运行";}
                return result;
            }
            if(last.Status=="stopping") {result.Status="停止中"; result.Detail="正在等待进程退出"; return result;}
            bool portReady=definition.Port==0 || (listeners.ContainsKey(definition.Port) && listeners[definition.Port].Any(x=>pids.Contains(x)));
            result.Ready=portReady && Healthy(definition.HealthUrl);
            result.Status=result.Ready?"运行中":"未就绪";
            result.Detail=result.Ready?(definition.Port==0?"进程存活；未配置端口检查":String.IsNullOrWhiteSpace(definition.HealthUrl)?"受管进程已监听端口":"端口归属及 HTTP 健康检查通过"):
                portReady?"HTTP 健康检查未通过":"等待受管进程监听端口";
            if(!result.Ready&&failure!=null){result.Status="启动失败";result.Detail=failure.Message+"；进程仍在运行，可停止或强制停止。";}
            return result;
        }
        internal static ServiceStatus[] List() {return Paths.All().Select(Status).ToArray();}
        internal static void Save(ServiceDefinition definition,bool replace) {
            definition.Validate();
            using(var op=new OperationLock(definition.Id)) using(var scheduler=new Scheduler()) {
                string file=Paths.ConfigFile(definition.Id);
                if(File.Exists(file) && !replace) throw new InvalidOperationException("服务标识已存在，请使用编辑功能。");
                if(scheduler.Running(definition.Id) || Native.Pids(Paths.Name(definition.Id,"job")).Length>0) throw new InvalidOperationException("请先停止该服务再编辑。");
                // Roll back the configuration if registration is rejected.
                string old=File.Exists(file)?File.ReadAllText(file):null;
                Paths.Write(file,definition);
                try {scheduler.Register(definition.Id,definition.AutoStart);}
                catch {if(old==null) File.Delete(file); else File.WriteAllText(file,old,new System.Text.UTF8Encoding(false)); throw;}
            }
        }
        internal static void Remove(string id) {
            Paths.CheckId(id);
            using(var op=new OperationLock(id)) using(var scheduler=new Scheduler()) {
                if(Native.Pids(Paths.Name(id,"job")).Length>0) throw new InvalidOperationException("请先停止该服务。");
                scheduler.Remove(id); File.Delete(Paths.ConfigFile(id));StartupFailures.Clear(id);
            }
        }
        internal static ServiceStatus Start(string id) {return Start(id,CancellationToken.None);}
        static void Pause(int milliseconds,CancellationToken cancellation){if(cancellation.WaitHandle.WaitOne(milliseconds))cancellation.ThrowIfCancellationRequested();}
        static string PortConflict(int port) {
            HashSet<int> owners;
            return port>0&&Native.ListenerOwners().TryGetValue(port,out owners)
                ?"端口 "+port+" 已被占用（监听 PID："+String.Join("、",owners.OrderBy(x=>x))+"），已保留现有进程。":null;
        }
        internal static ServiceStatus Start(string id,CancellationToken cancellation,Action<ServiceStatus> progress=null,Action launched=null) {
            using(var op=new OperationLock(id)) {
              try {
                cancellation.ThrowIfCancellationRequested();StartupFailures.Clear(id);
                var definition=Paths.Load(id); definition.Validate();
                var initial=Status(definition); bool alreadyRunning;
                using(var scheduler=new Scheduler()) {
                    alreadyRunning=scheduler.Running(id);
                    if(!alreadyRunning && !initial.Alive) {
                        string conflict=PortConflict(definition.Port);if(conflict!=null)throw new InvalidOperationException(conflict);
                        scheduler.EnsureRegistered(id,definition.AutoStart);cancellation.ThrowIfCancellationRequested();scheduler.Start(id);
                    }
                }
                if(launched!=null)launched();
                var deadline=DateTime.UtcNow.AddSeconds(definition.StartupSeconds); var started=DateTime.UtcNow;
                while(DateTime.UtcNow<deadline) {
                    cancellation.ThrowIfCancellationRequested();
                    var status=Status(definition);
                    if(progress!=null)progress(status);
                    if(status.Ready) {
                        // Reject services that exit immediately after binding their port.
                        Pause(800,cancellation); var confirmed=Status(definition);
                        if(confirmed.Ready) return confirmed;
                    }
                    if(!status.Alive && (DateTime.UtcNow-started).TotalSeconds>2) {
                        using(var scheduler=new Scheduler()) if(!scheduler.Running(id)) throw new InvalidOperationException("服务未启动："+Paths.Last(id).Message+"。请查看日志。");
                    }
                    Pause(400,cancellation);
                }
                throw new TimeoutException("等待就绪超时，当前进程状态已保留。请查看端口、日志和健康地址后决定是否停止。");
              } catch(OperationCanceledException){throw;}
                catch(Exception error){if(File.Exists(Paths.ConfigFile(id)))StartupFailures.Save(id,error.Message);throw;}
            }
        }
        internal static ServiceStatus Stop(string id) {return Stop(id,CancellationToken.None);}
        internal static ServiceStatus Stop(string id,CancellationToken cancellation) {
            using(var op=new OperationLock(id)) {
                cancellation.ThrowIfCancellationRequested();
                var definition=Paths.Load(id);
                // Only signal the exact named runner. Never kill a PID read from disk or from a port.
                using(var scheduler=new Scheduler()) {
                    if(!scheduler.Running(id) && Native.Pids(Paths.Name(id,"job")).Length==0) {StartupFailures.Clear(id);var stopped=Paths.Last(id);stopped.Status="stopped";stopped.Message="已停止";Paths.SaveState(id,stopped);return Status(definition);}
                    EventWaitHandle stop=null;
                    for(int i=0;i<20 && stop==null;i++) {
                        try {stop=EventWaitHandle.OpenExisting(Paths.Name(id,"stop"));}
                        catch(WaitHandleCannotBeOpenedException) {Pause(100,cancellation);}
                    }
                    if(stop!=null) {using(stop) stop.Set();}
                    var deadline=DateTime.UtcNow.AddSeconds(definition.StopSeconds+5);
                    while(DateTime.UtcNow<deadline && (Native.Pids(Paths.Name(id,"job")).Length>0 || scheduler.Running(id))) Pause(200,cancellation);
                    if(scheduler.Running(id)) {scheduler.Stop(id); Thread.Sleep(800);}
                    if(Native.Pids(Paths.Name(id,"job")).Length>0 || scheduler.Running(id)) throw new InvalidOperationException("进程尚未完全退出，停止未完成。");
                }
                StartupFailures.Clear(id);return Status(definition);
            }
        }
        internal static void WaitForPortRelease(int port,CancellationToken cancellation,Action<string> progress=null) {
            cancellation.ThrowIfCancellationRequested();if(port==0)return;
            var elapsed=Stopwatch.StartNew();int clearSamples=0;string previous=null;
            while(true) {
                cancellation.ThrowIfCancellationRequested();HashSet<int> owners;
                bool occupied=Native.ListenerOwners().TryGetValue(port,out owners);
                // Job membership reaching zero is not proof that the listening socket is gone.
                // Require two clear observations, without imposing a long delay on every restart.
                clearSamples=occupied?0:clearSamples+1;if(clearSamples>=2)return;
                string detail=occupied?"等待端口 "+port+" 释放；当前监听 PID："+String.Join("、",owners.OrderBy(x=>x)):"端口 "+port+" 已无监听，正在确认释放。";
                if(detail!=previous){previous=detail;if(progress!=null)progress(detail);}
                if(occupied&&elapsed.ElapsedMilliseconds>=5000)
                    throw new TimeoutException("旧实例已停止，但等待端口 "+port+" 释放超时（5 秒；当前监听 PID："+String.Join("、",owners.OrderBy(x=>x))+"）。未启动新实例，未结束占用端口的进程。请核查是否有其他实例或启动器重新拉起服务。");
                Pause(150,cancellation);
            }
        }
        internal static ServiceStatus Restart(string id) {return Restart(id,CancellationToken.None);}
        internal static ServiceStatus Restart(string id,CancellationToken cancellation,Action<ServiceStatus> progress=null,Action launched=null) {
            // The named mutex is reentrant on this worker thread. Keep it across Stop and Start
            // so another client cannot insert a start/edit/remove between the two phases.
            using(var op=new OperationLock(id)) {
                cancellation.ThrowIfCancellationRequested();var definition=Paths.Load(id);definition.Validate();
                var current=Status(definition);bool stopped=false;
                Action<string> stage=detail=>{
                    Paths.Log(id,"重启："+detail);
                    if(progress!=null)progress(new ServiceStatus{Id=id,Name=definition.Name,Status="重启中",Detail=detail,
                        Alive=current.Alive,Ready=false,Pids=current.Pids,SupervisorPid=current.SupervisorPid,
                        Port=definition.Port,StartedAt=current.StartedAt,AutoStart=definition.AutoStart});
                };
                try {
                    stage("正在停止旧实例及子进程。");current=Stop(id,cancellation);stopped=true;
                    stage("旧实例及子进程已退出，正在检查端口释放。");
                    WaitForPortRelease(definition.Port,cancellation,stage);cancellation.ThrowIfCancellationRequested();
                    stage(definition.Port>0?"端口已确认释放，正在启动新实例。":"旧实例已确认退出，正在启动新实例。");
                    var result=Start(id,cancellation,progress,launched);Paths.Log(id,"重启：新实例就绪检查通过。");return result;
                }catch(OperationCanceledException){Paths.Log(id,"重启：等待已取消。");throw;}
                 catch(Exception error){if(stopped)StartupFailures.Save(id,error.Message);Paths.Log(id,"重启失败："+error.Message);throw;}
            }
        }
        internal static void Annotate(string id,DiscoveryMetadata metadata) {
            if(metadata==null||String.IsNullOrWhiteSpace(metadata.Name))throw new ArgumentException("服务名称不能为空。");
            using(var op=new OperationLock(id)){var definition=Paths.Load(id);definition.Name=metadata.Name;definition.Purpose=metadata.Purpose;definition.Notes=metadata.Notes;Paths.Write(Paths.ConfigFile(id),definition);}
        }
        internal static ServiceStatus EmergencyStop(string id) {
            using(var op=new OperationLock(id))using(var scheduler=new Scheduler()) {
                var definition=Paths.Load(id);IntPtr job=Native.OpenJobObject(8,false,Paths.Name(id,"job"));
                if(job!=IntPtr.Zero)try{Native.Check(Native.TerminateJobObject(job,0xC000013A));}finally{Native.CloseHandle(job);}
                scheduler.Stop(id);var deadline=DateTime.UtcNow.AddSeconds(5);
                while(DateTime.UtcNow<deadline&&(Native.Pids(Paths.Name(id,"job")).Length>0||scheduler.Running(id)))Thread.Sleep(100);
                if(Native.Pids(Paths.Name(id,"job")).Length>0||scheduler.Running(id))throw new InvalidOperationException("强制停止尚未完成。");
                var state=Paths.Last(id);state.Status="stopped";state.Message="已强制停止，受管进程树已清理";Paths.SaveState(id,state);Paths.Log(id,state.Message);StartupFailures.Clear(id);return Status(definition);
            }
        }
        internal static void OpenManager() {
            using(var op=new OperationLock("ui")) using(var scheduler=new Scheduler()) {
                if(!scheduler.Running("ui")) {scheduler.Register("ui",false); scheduler.Start("ui");}
                else {try {using(var signal=EventWaitHandle.OpenExisting(Paths.Name("ui","show"))) signal.Set();} catch(WaitHandleCannotBeOpenedException) {}}
            }
        }
        internal static int Run(string id) {
            Paths.CheckId(id); bool created;
            using(var mutex=new Mutex(true,Paths.Name(id,"runner"),out created)) {
                if(!created) return 0;
                try {return RunOwned(id);} finally {mutex.ReleaseMutex();}
            }
        }
        static int RunOwned(string id) {
            var state=new RunState{Status="starting",SupervisorPid=Process.GetCurrentProcess().Id,StartedAt=DateTimeOffset.Now.ToString("o"),Message="正在启动"};
            Native.ProcessInfo child=new Native.ProcessInfo();
            try {
                RunLogs.Begin(id);state.LogsCurrentRun=true;Paths.SaveState(id,state);
                var definition=Paths.Load(id); definition.Validate();
                string conflict=PortConflict(definition.Port);if(conflict!=null)throw new InvalidOperationException(conflict);
                Paths.Log(id,"启动服务。");
                // This console belongs to this supervisor only. It allows graceful Ctrl+Break.
                if(Native.AllocConsole()) Native.ShowWindow(Native.GetConsoleWindow(),0);
                using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,Paths.Name(id,"stop")))
                using(var job=new Job(Paths.Name(id,"job"))) {
                    child=job.Launch(definition,Paths.LogFile(id));
                    state.RootPid=(int)child.Pid; state.Status="running"; state.Message="进程已启动，等待健康检查"; Paths.SaveState(id,state);
                    bool requested=false;
                    while(Native.Pids(job.Handle).Length>0) {
                        if(stop.WaitOne(300)) {requested=true; break;}
                    }
                    if(requested) {
                        state.Status="stopping"; state.Message="收到停止请求"; Paths.SaveState(id,state);
                        bool signal=Native.GenerateConsoleCtrlEvent(1,child.Pid);
                        Paths.Log(id,signal?"已发送 Ctrl+Break，等待退出。":"进程不支持 Ctrl+Break，等待后结束受管进程树。");
                        var deadline=DateTime.UtcNow.AddSeconds(definition.StopSeconds);
                        while(DateTime.UtcNow<deadline && Native.Pids(job.Handle).Length>0) Thread.Sleep(100);
                        if(Native.Pids(job.Handle).Length>0) {
                            Paths.Log(id,"宽限期已过，结束该服务的受管进程树。");
                            Native.Check(Native.TerminateJobObject(job.Handle,0xC000013A));
                            var killDeadline=DateTime.UtcNow.AddSeconds(5);
                            while(DateTime.UtcNow<killDeadline && Native.Pids(job.Handle).Length>0) Thread.Sleep(100);
                            if(Native.Pids(job.Handle).Length>0) throw new InvalidOperationException("进程树退出超时。");
                        }
                    }
                    uint exitCode; Native.Check(Native.GetExitCodeProcess(child.Process,out exitCode));
                    state.ExitCode=exitCode; state.Status=requested?"stopped":"exited";
                    state.Message=requested?"已停止，进程树已清理":"服务自行退出，退出码 "+exitCode;
                    Paths.SaveState(id,state); Paths.Log(id,state.Message);
                    return requested?0:(exitCode==0?1:unchecked((int)exitCode));
                }
            } catch(Exception error) {
                state.Status="error"; state.Message=error.Message;
                Paths.SaveState(id,state); Paths.Log(id,"错误："+error.ToString()); return 1;
            } finally {if(child.Process!=IntPtr.Zero) Native.CloseHandle(child.Process);}
        }
    }
}
