using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LocalServiceManager {
    internal sealed class EditorForm : Form {
        readonly ServiceDefinition definition; readonly bool existing; readonly DiscoveredService source;
        readonly TextBox id=new TextBox(),name=new TextBox(),exe=new TextBox(),args=new TextBox(),cwd=new TextBox(),path=new TextBox(),health=new TextBox(),url=new TextBox(),env=new TextBox();
        readonly NumericUpDown port=new NumericUpDown(),startup=new NumericUpDown(),stop=new NumericUpDown();
        readonly CheckBox autoStart=new CheckBox();
        readonly Label status=new Label{AutoSize=true,ForeColor=Color.DimGray,Margin=new Padding(2,5,2,10)};
        readonly Button save=new Button{Text="保存",Width=110,Height=34},apply=new Button{Text="立即生效",Width=120,Height=34},cancel=new Button{Text="取消",Width=90,Height=34,DialogResult=DialogResult.Cancel};
        readonly Panel fields=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
        bool generatingId,manualId,busy;
        internal AdoptionResult Adoption {get;private set;}
        internal ServiceDefinition SavedDefinition {get;private set;}
        internal EditorForm(ServiceDefinition value,bool replace,DiscoveredService external=null) {
            definition=value; existing=replace;source=external;Text=replace?"编辑服务":external==null?"添加服务":"配置托管";
            Font=new Font("Microsoft YaHei UI",9F); Size=new Size(880,820); MinimumSize=new Size(800,700);
            StartPosition=FormStartPosition.CenterParent; BackColor=Color.White;
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var panel=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(20,20,20,5),ColumnCount=2,RowCount=14};
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,145)); panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var identity=new TableLayoutPanel{ColumnCount=1,RowCount=2,Margin=Padding.Empty};identity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));identity.RowStyles.Add(new RowStyle(SizeType.Absolute,28));identity.RowStyles.Add(new RowStyle(SizeType.Percent,100));id.Dock=DockStyle.Fill;id.Margin=Padding.Empty;identity.Controls.Add(id,0,0);
            identity.Controls.Add(new Label{Text=replace?"标识已保存，保持不变；服务名称可修改。":"按名称自动生成：英文转小写、分隔符转 -，重名加序号；也可手动填写。",Dock=DockStyle.Fill,ForeColor=Color.DimGray,AutoSize=false},0,1);
            AddRow(panel,0,"服务标识",identity,67); AddRow(panel,1,"服务名称",name); AddRow(panel,2,"启动程序 / 脚本",Browse(exe,false));
            AddRow(panel,3,"启动参数",args); AddRow(panel,4,"工作目录",Browse(cwd,true)); AddRow(panel,5,"PATH 前置目录",path);
            port.Minimum=0; port.Maximum=65535; startup.Minimum=2; startup.Maximum=600; stop.Minimum=0; stop.Maximum=60;
            AddRow(panel,6,"监听端口（0=不查）",port); AddRow(panel,7,"健康检查地址",health); AddRow(panel,8,"打开页面地址",url);
            AddRow(panel,9,"启动等待 / 秒",startup); AddRow(panel,10,"停止宽限 / 秒",stop);
            env.Multiline=true; env.ScrollBars=ScrollBars.Vertical; env.Height=65;
            AddRow(panel,11,"环境变量（JSON）",env,75);
            autoStart.Text="Windows 登录后自动启动（默认关闭）"; autoStart.AutoSize=true; AddRow(panel,12,"自动启动",autoStart);
            var hint=new Label{Text="前端服务参数请监听 0.0.0.0。Node 版本使用绝对路径或 PATH 前置目录。\n请核对工作目录、环境变量与启动参数。保存只登记配置。",AutoSize=true,ForeColor=Color.DimGray};
            AddRow(panel,13,"使用说明",hint,55);
            fields.Controls.Add(panel);root.Controls.Add(fields,0,0);
            var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=1,RowCount=2,Padding=new Padding(20,0,20,12)};bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));bottom.Controls.Add(status,0,0);
            bottom.SizeChanged+=(s,e)=>status.MaximumSize=new Size(Math.Max(1,bottom.ClientSize.Width-bottom.Padding.Horizontal-status.Margin.Horizontal),0);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};actions.Controls.Add(cancel);if(source!=null)actions.Controls.Add(apply);actions.Controls.Add(save);bottom.Controls.Add(actions,0,1);root.Controls.Add(bottom,0,1);Controls.Add(root);
            apply.Enabled=source!=null&&source.Alive&&source.CanStop;
            status.Text=source==null?"保存后可在托管列表启动。":!apply.Enabled?"当前外部服务不可强制停止，仍可保存配置。"+source.Restriction:"立即生效：保存配置 → 强制停止“"+source.Name+"”及子进程 → 托管启动并检查就绪。";
            save.Click+=(s,e)=>Save(false);apply.Click+=(s,e)=>Save(true);CancelButton=cancel;AcceptButton=save;
            id.Text=value.Id??""; id.ReadOnly=replace; name.Text=value.Name??""; exe.Text=value.Executable??""; args.Text=value.Arguments??"";
            cwd.Text=value.WorkingDirectory??""; path.Text=value.PathPrepend??""; port.Value=value.Port; health.Text=value.HealthUrl??""; url.Text=value.OpenUrl??"";
            startup.Value=value.StartupSeconds; stop.Value=value.StopSeconds; autoStart.Checked=value.AutoStart;
            env.Text=new JavaScriptSerializer().Serialize(value.EnvironmentVariables??new System.Collections.Generic.Dictionary<string,string>());
            manualId=replace||(!String.IsNullOrWhiteSpace(value.Id)&&source==null);
            if(!manualId)GenerateId();
            name.TextChanged+=(s,e)=>{if(!manualId&&!existing)GenerateId();};
            id.TextChanged+=(s,e)=>{if(!generatingId&&!existing){manualId=!String.IsNullOrWhiteSpace(id.Text);if(!manualId)GenerateId();}};
            FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
        }
        void GenerateId(){generatingId=true;try{id.Text=ServiceIds.Suggest(name.Text);}finally{generatingId=false;}}
        void AddRow(TableLayoutPanel p,int row,string label,Control input,int height=37) {
            p.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            p.Controls.Add(new Label{Text=label,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,row);
            input.Dock=DockStyle.Fill; input.Margin=new Padding(2,5,2,4); p.Controls.Add(input,1,row);
        }
        Control Browse(TextBox box,bool directory) {
            var p=new TableLayoutPanel{ColumnCount=2,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty};
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); p.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,65));
            box.Dock=DockStyle.Fill; box.Margin=Padding.Empty;
            var button=new Button{Text="浏览",Dock=DockStyle.Fill,Margin=new Padding(5,0,0,0)};
            button.Click+=(s,e)=>{
                if(directory) {using(var dialog=new FolderBrowserDialog()){dialog.SelectedPath=box.Text;if(dialog.ShowDialog(this)==DialogResult.OK) box.Text=dialog.SelectedPath;}}
                else {using(var dialog=new OpenFileDialog()){dialog.Filter="启动程序|*.exe;*.cmd;*.bat;*.ps1|所有文件|*.*";if(dialog.ShowDialog(this)==DialogResult.OK) box.Text=dialog.FileName;}}
            };
            p.Controls.Add(box,0,0); p.Controls.Add(button,1,0); return p;
        }
        ServiceDefinition ReadDefinition() {
            return new ServiceDefinition{Id=id.Text.Trim(),Name=name.Text.Trim(),Purpose=definition.Purpose,Notes=definition.Notes,
                Executable=exe.Text.Trim().Trim('"'),Arguments=args.Text,WorkingDirectory=cwd.Text.Trim().Trim('"'),PathPrepend=path.Text.Trim(),
                Port=(int)port.Value,HealthUrl=health.Text.Trim(),OpenUrl=url.Text.Trim(),StartupSeconds=(int)startup.Value,StopSeconds=(int)stop.Value,AutoStart=autoStart.Checked,
                EnvironmentVariables=String.IsNullOrWhiteSpace(env.Text)?new System.Collections.Generic.Dictionary<string,string>():new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,string>>(env.Text)};
        }
        void SetBusy(bool value){busy=value;fields.Enabled=!value;save.Enabled=!value;cancel.Enabled=!value;apply.Enabled=!value&&source!=null&&source.Alive&&source.CanStop;UseWaitCursor=value;}
        async void Save(bool activate) {
            if(busy)return;
            try {
                var value=ReadDefinition();value.Validate();
                if(activate) {
                    SetBusy(true);status.ForeColor=Color.DimGray;
                    Adoption=await Task.Run(()=>ServiceAdoption.Apply(value,source,message=>{if(!IsDisposed)try{BeginInvoke((Action)(()=>status.Text=message+"…"));}catch(InvalidOperationException){}}));
                    SetBusy(false);
                    if(!Adoption.Saved){status.ForeColor=Color.Firebrick;status.Text=Adoption.Message;return;}
                }else {Adoption=null;Engine.Save(value,existing);}
                SavedDefinition=value;DialogResult=DialogResult.OK;Close();
            }catch(Exception error){status.ForeColor=Color.Firebrick;status.Text="操作未完成："+Discovery.Redact(error.Message);}
            finally{if(!IsDisposed)SetBusy(false);}
        }
    }
}
