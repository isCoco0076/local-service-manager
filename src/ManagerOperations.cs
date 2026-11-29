using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace LocalServiceManager {
    internal sealed partial class ManagerForm {
        readonly ManagedOperations operations=new ManagedOperations();
        readonly ManagedOrder managedOrder=new ManagedOrder();
        readonly Dictionary<string,long> managedVersions=new Dictionary<string,long>();
        readonly HashSet<string> pendingExternal=new HashSet<string>();
        readonly string historyFile;
        bool closeWhenIdle;
        void InitializeManagedOperations() {
            sorts[0].Column="Number";ReloadHistory();
            operations.Changed+=item=>{if(IsDisposed||!IsHandleCreated)return;try{BeginInvoke((Action)(()=>OperationChanged(item)));}catch(InvalidOperationException){}};
            FormClosing+=(s,e)=>{
                if(e.CloseReason!=CloseReason.WindowsShutDown&&(operations.HasActive||pendingExternal.Count>0)){
                    e.Cancel=true;closeWhenIdle=true;Hide();
                }
            };
            foreach(var button in managedActions.Controls.OfType<Button>())
                if(button.Text=="启动")filterHints.SetToolTip(button,"按选中服务的持久序号从小到大发起，间隔 3 秒；各自后台等待就绪，不限制同时启动数。重复提交将按服务状态跳过。");
                else if(button.Text=="停止")filterHints.SetToolTip(button,"先发送 Ctrl+Break，按配置等待退出（默认 8 秒），超时后强制结束该服务及子进程。\r\n等待启动时取消排队；批量仅处理适用的选中项。");
                else if(button.Text=="强制停止")filterHints.SetToolTip(button,"直接结束服务及其子进程，不等待程序自行退出；普通停止等待中也可使用。\r\n等待启动且尚无进程时取消排队。");
                else if(button.Text=="上移"||button.Text=="下移")filterHints.SetToolTip(button,"保存启动顺序。已提交的队列顺序不受本次调整影响；临时搜索和表头排序不改写序号。");
            foreach(var button in externalActions.Controls.OfType<Button>().Where(x=>x.Text=="强制停止"))
                filterHints.SetToolTip(button,"直接结束服务及其子进程，不等待程序自行退出。");
            UpdateManagedButtons();
        }
        void ReloadHistory() {
            string value=OperationHistory.Format(OperationHistory.Read(historyFile));
            if(operationResults.Text==value)return;
            int cursor=operationResults.SelectionStart;
            operationResults.Text=value;operationResults.SelectionStart=Math.Min(cursor,value.Length);
        }
        string ManagedDisplayStatus(ServiceStatus status) {
            var operation=operations.Get(status.Id);
            return operation!=null&&operation.Active?operation.Phase:status.Status;
        }
        void UpdateManagedButtons() {
            if(binding)return;
            var selected=Rows(0).Where(x=>x.Checked&&x.Managed!=null).ToArray();
            var selection=new HashSet<string>(selected.Select(x=>x.Id));var order=managedOrder.Apply(managed.Select(x=>x.Id));
            foreach(var button in managedActions.Controls.OfType<Button>()) {
                string action=button.Text=="启动"?"start":button.Text=="停止"?"stop":button.Text=="重启"?"restart":button.Text=="强制停止"?"emergency-stop":button.Text=="编辑配置"?"edit":button.Text=="移除配置"?"remove":button.Text=="用途 / 备注"?"annotate":null;
                if(action!=null)button.Enabled=(action!="edit"&&action!="annotate"||selected.Length==1)&&selected.Any(x=>ManagedCapabilities.Allows(action,x.Managed,operations.Get(x.Id)));
                else if(button.Text=="上移"||button.Text=="下移"){int delta=button.Text=="上移"?-1:1;button.Enabled=order.Select((id,index)=>new{Id=id,Index=index}).Any(x=>selection.Contains(x.Id)&&x.Index+delta>=0&&x.Index+delta<order.Length&&!selection.Contains(order[x.Index+delta]));}
                else if(button.Text=="打开页面")button.Enabled=selected.Length==1;
            }
        }
        void SubmitManaged(string action,string label,bool confirm) {
            var selected=Chosen(0).OrderBy(x=>x.Number).ToArray();
            if(confirm&&MessageBox.Show(this,label+"以下 "+selected.Length+" 个服务？\r\n\r\n"+String.Join("\r\n",selected.Take(10).Select(x=>"• "+x.Name))+
                (action=="emergency-stop"?"\r\n\r\n强制停止会中断目标及子进程当前处理的任务。":""),label,MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
            int accepted=0;
            foreach(var row in selected) {
                var status=row.Managed??managed.FirstOrDefault(x=>x.Id==row.Id);
                if(status!=null&&operations.Submit(action,status,row.Number)){accepted++;checks[0].Remove(row.Key);}
                else WriteHistory(row.Id,row.Name,label,"跳过","当前状态不允许此操作，或该服务已有同类操作在进行。");
            }
            lastAction=label+"已提交 "+accepted+" 项"+(accepted<selected.Length?"；不适用 "+(selected.Length-accepted)+" 项":"");
            BindManaged();ReloadHistory();UpdateFooter();
        }
        void OperationChanged(ManagedOperation item) {
            if(IsDisposed)return;
            // An older cancelled operation must never replace the newer stop/restart state.
            var current=operations.Get(item.Id);
            if(current!=null&&current.Cancellation!=item.Cancellation){ReloadHistory();return;}
            long version;managedVersions.TryGetValue(item.Id,out version);managedVersions[item.Id]=version+1;
            if(!item.Active&&item.Action=="remove"&&item.Phase=="已移除"){
                managed=managed.Where(x=>x.Id!=item.Id).ToArray();definitions=definitions.Where(x=>x.Id!=item.Id).ToArray();checks[0].Remove("managed:"+item.Id);
            }else if(item.Status!=null)managed=managed.Select(x=>x.Id==item.Id?item.Status:x).ToArray();
            lastAction=item.Name+" · "+(item.Active?item.Phase:item.Message);
            BindManaged();ReloadHistory();UpdateFooter();CloseIfIdle();
        }
        void CloseIfIdle(){if(closeWhenIdle&&!operations.HasActive&&pendingExternal.Count==0&&!IsDisposed)Close();}
        void ChangeOrder(string action) {
            var selected=Chosen(0).OrderBy(x=>x.Number).ToArray();
            managedOrder.Change(managed.Select(x=>x.Id),selected.Select(x=>x.Id),action);
            sorts[0].Column="Number";sorts[0].Descending=false;
            string label=action=="up"?"上移":"下移";
            foreach(var row in selected)WriteHistory(row.Id,row.Name,label,"成功","已保存启动顺序；已提交的队列保持原顺序。");
            BindManaged();ReloadHistory();lastAction="已保存启动顺序";UpdateFooter();
        }
        void RequireManagedCapability(ServiceRow row,string action) {
            if(row.Managed==null||!ManagedCapabilities.Allows(action,row.Managed,operations.Get(row.Id)))throw new InvalidOperationException("该服务当前状态不允许此操作，请等待当前操作完成。");
        }
        void WriteHistory(string id,string name,string action,string result,string message){OperationHistory.Append(id,name,action,result,message,historyFile);}
    }
}
