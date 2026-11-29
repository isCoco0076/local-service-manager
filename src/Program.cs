using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Runtime.CompilerServices;
[assembly:InternalsVisibleTo("ServiceManager.Tests")]

namespace LocalServiceManager {
    public static class Entry {
        [STAThread] public static int Main(string[] args) {
            bool console=Path.GetFileNameWithoutExtension(System.Reflection.Assembly.GetEntryAssembly().Location).Equals("csm",StringComparison.OrdinalIgnoreCase);
            try {
                Paths.Init(); if(console) Console.OutputEncoding=new UTF8Encoding(false);
                string command=args.Length==0?(console?"list":"open"):args[0].TrimStart('-').ToLowerInvariant();
                string id=args.Length>1?args[1]:null; object result=null;
                switch(command) {
                    case "open": Engine.OpenManager(); result="已打开服务管理器"; break;
                    case "gui": Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new ManagerForm()); return 0;
                    case "run": return Engine.Run(id);
                    case "demo": return Demo.Run(Int32.Parse(id));
                    case "list": result=Engine.List(); break;
                    case "status": result=Engine.Status(Paths.Load(id)); break;
                    case "start": result=Engine.Start(id); break;
                    case "stop": result=Engine.Stop(id); break;
                    case "restart": result=Engine.Restart(id); break;
                    case "emergency-stop": result=Engine.EmergencyStop(id); break;
                    case "add": var value=Paths.Read<ServiceDefinition>(id); Engine.Save(value,false); result="已添加 "+value.Id; break;
                    case "update": var updated=Paths.Read<ServiceDefinition>(id); Engine.Save(updated,true); result="已更新 "+updated.Id; break;
                    case "annotate": Engine.Annotate(id,Paths.Read<DiscoveryMetadata>(args[2])); result="已保存用途与备注"; break;
                    case "scan": result=Discovery.Scan(); break;
                    case "external-stop": result=new{StoppedPids=Discovery.EmergencyStop(id)};break;
                    case "describe": Discovery.Describe(id,Paths.Read<DiscoveryMetadata>(args[2]));result="已保存发现记录";break;
                    case "classify": if(args.Length!=3)throw new ArgumentException("用法：csm classify <发现记录Id> auto|business|tool");Discovery.Classify(id,args[2]);result="已保存分类设置";break;
                    case "ignore": Discovery.Ignore(id);result="已忽略；进程保持运行";break;
                    case "unignore": Discovery.Unignore(id);result="已恢复扫描";break;
                    case "ignored": result=Discovery.Catalog().Ignored;break;
                    case "forget": Discovery.Forget(id);result="已清除历史记录";break;
                    case "remove": Engine.Remove(id); result="已移除配置，保留项目与日志"; break;
                    case "logs": Paths.CheckId(id); Console.WriteLine(RunLogs.View(id,Paths.Last(id))); return 0;
                    case "init-demo": {
                        int demoPort=String.IsNullOrEmpty(id)?18765:Int32.Parse(id);
                        if(!File.Exists(Paths.ConfigFile("demo"))) Engine.Save(new ServiceDefinition{
                            Id="demo",Name="独立运行测试",Executable=Path.Combine(Paths.Root,"csm.exe"),Arguments="--demo "+demoPort,WorkingDirectory=Paths.Root,
                            Port=demoPort,HealthUrl="http://127.0.0.1:"+demoPort+"/health",OpenUrl="http://127.0.0.1:"+demoPort+"/",StartupSeconds=15},false);
                        result="测试服务已添加（默认停止）"; break;
                    }
                    case "unregister-ui": using(var scheduler=new Scheduler()){scheduler.Stop("ui"); scheduler.Remove("ui");} result="管理窗口任务已移除"; break;
                    case "help": Console.WriteLine("csm list | scan | status <id> | start <id> | stop <id> | restart <id> | emergency-stop <id> | external-stop <InstanceKey> | logs <id> | add/update <json> | annotate/describe <id> <json> | classify <recordId> auto|business|tool | ignore/unignore/forget <recordId> | ignored | remove <id> | open"); return 0;
                    default: throw new ArgumentException("未知命令，运行 csm help 查看用法。");
                }
                if(console && result!=null) Console.WriteLine(Paths.Json().Serialize(result)); return 0;
            } catch(Exception error) {
                if(console) Console.Error.WriteLine(Environment.GetEnvironmentVariable("CSM_DIAGNOSTIC")=="1"?error.ToString():error.Message);
                else if(args.Length>0 && args[0]=="--run") {try {Paths.Log(args[1],error.Message);} catch {}}
                else MessageBox.Show(error.Message,"本机服务管理器",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
        }
    }
    internal static class Demo {
        internal static int Run(int port) {
            var server=new TcpListener(IPAddress.Any,port); bool stopping=false;
            Console.CancelKeyPress+=(s,e)=>{e.Cancel=true; stopping=true; server.Stop();};
            server.Start(); Console.WriteLine(DateTimeOffset.Now.ToString("o")+" demo listening on 0.0.0.0:"+port+" PID="+Process.GetCurrentProcess().Id);
            while(!stopping) {
                TcpClient client;
                try {client=server.AcceptTcpClient();} catch(SocketException) {if(stopping) break; throw;}
                ThreadPool.QueueUserWorkItem(_=>{
                    using(client) try {
                        client.ReceiveTimeout=3000; client.SendTimeout=3000;
                        var stream=client.GetStream(); byte[] buffer=new byte[4096]; stream.Read(buffer,0,buffer.Length);
                        string body="{\"status\":\"ok\",\"service\":\"independent-demo\",\"pid\":"+Process.GetCurrentProcess().Id+"}";
                        byte[] content=Encoding.UTF8.GetBytes(body);
                        byte[] header=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+content.Length+"\r\nConnection: close\r\n\r\n");
                        stream.Write(header,0,header.Length); stream.Write(content,0,content.Length);
                    } catch(IOException) {} catch(ObjectDisposedException) {}
                });
            }
            Console.WriteLine("demo stopped gracefully"); return 0;
        }
    }
}
