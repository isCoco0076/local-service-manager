using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LocalServiceManager {
    internal sealed class ServiceRow : INotifyPropertyChanged {
        public bool Checked {get;set;}
        public int Number {get;set;}
        public string Key {get;set;}
        public string Id {get;set;}
        public string Name {get;set;}
        public string Purpose {get;set;}
        public string Kind {get;set;}
        public string ClassificationText {get;set;}
        public string Status {get;set;}
        public string PortsText {get;set;}
        public string ProcessText {get;set;}
        public string Source {get;set;}
        public string AutoStartText {get;set;}
        public string Executable {get;set;}
        public string IgnoredAt {get;set;}
        public string CpuText {get;private set;}
        public string MemoryText {get;private set;}
        public string UptimeText {get;private set;}
        internal DateTimeOffset? StartedAt;
        internal long? UptimeSeconds;
        internal DiscoveredService External;
        internal ServiceStatus Managed;
        internal ResourceUsage Usage;
        public event PropertyChangedEventHandler PropertyChanged;
        internal ServiceRow(){CpuText=MemoryText=UptimeText="—";}
        internal void ResetUptime(DateTimeOffset now){StartedAt=ServiceUptime.StartedAt(Managed,External);UpdateUptime(now);}
        internal void UpdateUptime(DateTimeOffset now){UptimeSeconds=StartedAt.HasValue?(long?)Math.Max(0,(long)(now-StartedAt.Value).TotalSeconds):null;string value=ServiceUptime.Format(UptimeSeconds);if(UptimeText==value)return;UptimeText=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("UptimeText"));}
        internal void Metrics(ResourceUsage usage){Usage=usage;CpuText=usage.CpuText;MemoryText=usage.MemoryText;foreach(string key in new[]{"CpuText","MemoryText"})if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs(key));}
    }
    internal sealed partial class ManagerForm : Form {
        readonly DataGridView grid=Table(),external=Table(),ignored=Table();
        readonly TextBox details=TextArea(false),logs=TextArea(true),operationResults=TextArea(false);
        readonly Label footer=new Label();
        readonly TabControl views=new ServiceTabs(),detailTabs=new ServiceTabs();
        readonly SplitContainer split=new ServiceSplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,SplitterWidth=7};
        readonly FlowLayoutPanel managedActions=Actions(),externalActions=Actions(),ignoredActions=Actions();
        readonly RadioButton typeAll=new RadioButton{Text="全部",AutoSize=true},typeBusiness=new RadioButton{Text="业务服务",AutoSize=true,Checked=true},typeTools=new RadioButton{Text="工具进程",AutoSize=true},typeOther=new RadioButton{Text="其他监听程序",AutoSize=true};
        readonly CheckBox autoRefresh=new CheckBox{Text="自动刷新（扫描 5 秒 / 资源 3 秒）",AutoSize=true,Checked=false,AccessibleName="自动刷新",Margin=new Padding(12,4,0,0)};
        readonly FlowLayoutPanel searchActions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty};
        readonly TextBox searchBox=new TextBox{Width=250,Margin=new Padding(0,5,7,0),AccessibleName="按服务名称、项目路径或端口搜索"};
        readonly FlowLayoutPanel managedSearchActions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty};
        readonly TextBox managedSearchBox=new TextBox{Width=250,Margin=new Padding(0,5,7,0),AccessibleName="按托管服务标识、名称、项目路径或端口搜索"};
        readonly ToolTip filterHints=new ToolTip{AutoPopDelay=10000};
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly EventWaitHandle showSignal=new EventWaitHandle(false,EventResetMode.AutoReset,Paths.Name("ui","show"));
        readonly HashSet<string>[] checks={new HashSet<string>(),new HashSet<string>(),new HashSet<string>()};
        readonly ServiceSort[] sorts={new ServiceSort(),new ServiceSort(),new ServiceSort()};
        readonly ResourceSampler sampler=new ResourceSampler();
        readonly Dictionary<string,ResourceUsage> metricCache=new Dictionary<string,ResourceUsage>();
        bool refreshing,refreshQueued,measuring,busy,binding;int ticks;string lastAction="",detailKey;
        DateTime? lastScan;
        ScanResult latest;ServiceStatus[] managed=new ServiceStatus[0];ServiceDefinition[] definitions=new ServiceDefinition[0];
        internal ManagerForm(ManagedOperations controller=null,ManagedOrder order=null,string operationHistoryFile=null) {
            if(controller!=null)operations=controller;if(order!=null)managedOrder=order;historyFile=operationHistoryFile;
            Text="本机服务管理器 · 批量控制与资源监测";Font=new Font("Microsoft YaHei UI",9F);Size=new Size(1460,930);MinimumSize=new Size(900,740);
            StartPosition=FormStartPosition.CenterScreen;BackColor=Color.FromArgb(247,249,252);
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=6};
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var toolbarRow = new RowStyle(SizeType.Absolute,69);
            foreach(var style in new[]{new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.AutoSize),toolbarRow,new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.Percent,100),new RowStyle(SizeType.AutoSize)})root.RowStyles.Add(style);
            var title=new Panel{Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new Size(0,76)};
            title.Controls.Add(new Label{Text="本机服务管理器",Font=new Font(Font.FontFamily,20F,FontStyle.Bold),ForeColor=Color.FromArgb(26,45,73),AutoSize=true,Location=new Point(0,0)});
            title.Controls.Add(new Label{Text="自动发现本机服务 · 服务及子进程资源汇总",AutoSize=true,ForeColor=Color.FromArgb(75,91,115),Location=new Point(2,44)});
            root.Controls.Add(title,0,0);
            var systemPerformance = new SystemPerformanceBar(filterHints);
            root.Controls.Add(systemPerformance, 0, 1);
            var bars=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            foreach(var actionBar in new[]{managedActions,externalActions,ignoredActions}){actionBar.AutoSize=false;bars.Controls.Add(actionBar);}root.Controls.Add(bars,0,2);
            Button(managedActions,"启动",()=>RunManaged("start","启动"));Button(managedActions,"停止",()=>RunManaged("stop","停止"));Button(managedActions,"重启",()=>RunManaged("restart","重启"));Button(managedActions,"强制停止",()=>RunManaged("emergency-stop","强制停止",true),true);
            Button(managedActions,"添加服务",()=>Edit(false));Button(managedActions,"编辑配置",()=>Edit(true));Button(managedActions,"用途 / 备注",ManagedMetadata);Button(managedActions,"移除配置",()=>RunManaged("remove","移除配置",true));
            Button(managedActions,"打开页面",OpenPage);Button(managedActions,"日志目录",()=>System.Diagnostics.Process.Start(Paths.Logs));Button(managedActions,"刷新",RefreshData);
            Button(managedActions,"上移",()=>ChangeOrder("up"));Button(managedActions,"下移",()=>ChangeOrder("down"));
            Button(externalActions,"强制停止",()=>RunExternal("external-stop","强制停止",true),true);Button(externalActions,"用途 / 备注",ExternalMetadata);Button(externalActions,"修改分类",ExternalClassification);Button(externalActions,"配置托管",PrepareManaged);
            Button(externalActions,"忽略",()=>RunExternal("ignore","忽略"));Button(externalActions,"立即扫描",RefreshData);
            externalActions.SetFlowBreak(externalActions.Controls[externalActions.Controls.Count-1],true);
            externalActions.Controls.Add(new Label{Text="分类：",AutoSize=true,ForeColor=Color.FromArgb(75,91,115),Margin=new Padding(10,9,0,0)});
            foreach(var option in new[]{typeAll,typeBusiness,typeTools,typeOther}){option.Margin=new Padding(8,9,3,0);externalActions.Controls.Add(option);option.CheckedChanged+=(s,e)=>{if(option.Checked)BindDiscovery();};}
            filterHints.SetToolTip(typeAll,"显示最近一次扫描仍在运行的所有类型外部进程；已停止的记录不显示。");
            filterHints.SetToolTip(typeBusiness,"只显示当前归为业务服务的记录，手动分类优先于自动判断。");
            filterHints.SetToolTip(typeTools,"只显示当前归为工具进程的记录，手动分类优先。这些进程只读。");
            filterHints.SetToolTip(typeOther,"只显示其他占用监听端口的程序，不包含工具进程。这些程序默认只读。");
            Button(ignoredActions,"恢复扫描",()=>RunRows("unignore","恢复扫描",Targets(2),false));Button(ignoredActions,"刷新",RefreshData);
            ignoredActions.Controls.Add(new Label{Text="忽略不会停止进程；恢复后保留用途与备注。",AutoSize=true,Margin=new Padding(14,10,0,0)});
            var searchRow=Actions();root.Controls.Add(searchRow,0,3);
            searchActions.Controls.Add(new Label{Text="搜索名称 / 路径 / 端口：",AutoSize=true,ForeColor=Color.FromArgb(75,91,115),Margin=new Padding(0,9,5,0)});searchActions.Controls.Add(searchBox);
            Button(searchActions,"清空",()=>{searchBox.Clear();searchBox.Focus();});searchRow.Controls.Add(searchActions);
            searchBox.TextChanged+=(s,e)=>BindDiscovery();searchBox.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){searchBox.Clear();e.SuppressKeyPress=true;}};
            filterHints.SetToolTip(searchBox,"只搜索最近一次扫描仍在运行的外部服务，与分类筛选共同生效。\r\n名称、项目路径和端口文本支持包含匹配，不区分大小写；例如 auth、E:/project、8080、8080/TCP。\r\n按 Esc 或点击“清空”清除搜索。");
            managedSearchActions.Controls.Add(new Label{Text="搜索标识 / 名称 / 路径 / 端口：",AutoSize=true,ForeColor=Color.FromArgb(75,91,115),Margin=new Padding(0,9,5,0)});managedSearchActions.Controls.Add(managedSearchBox);
            Button(managedSearchActions,"清空",()=>{managedSearchBox.Clear();managedSearchBox.Focus();});searchRow.Controls.Add(managedSearchActions);
            managedSearchBox.TextChanged+=(s,e)=>BindManaged();managedSearchBox.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){managedSearchBox.Clear();e.SuppressKeyPress=true;}};
            filterHints.SetToolTip(managedSearchBox,"搜索所有已配置的托管服务，包括已停止服务。\r\n标识、名称、项目工作目录或配置端口任一包含输入内容即可，不区分大小写。\r\n与外部发现分别保留搜索文字；按 Esc 或点击“清空”清除当前搜索。");
            Prefix(grid);Column(grid,"Id","标识",90,70);Column(grid,"Name","服务名称",175,135);Column(grid,"Status","状态",75,65);UptimeColumn(grid);Column(grid,"PortsText","端口",75,65);Column(grid,"ProcessText","进程 PID",110,90);MetricColumns(grid);Column(grid,"Purpose","用途",150,100);Column(grid,"AutoStartText","登录自启",75,70);
            grid.Columns["Number"].SortMode=DataGridViewColumnSortMode.Programmatic;grid.Columns["Number"].ToolTipText="持久启动顺序；通过上移、下移调整。搜索与其他列排序不改变启动序号。";
            Prefix(external);Column(external,"Name","服务 / 项目",205,155);Column(external,"Kind","运行类型",75,65);Column(external,"ClassificationText","分类",130,125);Column(external,"Status","状态",75,65);UptimeColumn(external);Column(external,"PortsText","监听端口",190,145);Column(external,"ProcessText","进程 PID",125,100);MetricColumns(external);Column(external,"Purpose","用途",145,90);Column(external,"Source","来源",85,70);
            external.Columns["ClassificationText"].ToolTipText="自动判断或手动指定的分类；悬停此列的单元格、或查看服务详情可见依据。";
            external.CellToolTipTextNeeded+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==external.Columns["ClassificationText"].Index){var row=external.Rows[e.RowIndex].DataBoundItem as ServiceRow;if(row!=null&&row.External!=null)e.ToolTipText=row.External.ClassificationReason;}};
            Prefix(ignored);Column(ignored,"Name","服务名称",200,150);Column(ignored,"Executable","启动程序",550,250);Column(ignored,"IgnoredAt","忽略时间",230,170);
            foreach(var pair in new[]{new{Title="管理器托管",Grid=grid},new{Title="外部发现",Grid=external},new{Title="已忽略",Grid=ignored}}){var tab=new TabPage(pair.Title);tab.Controls.Add(pair.Grid);views.TabPages.Add(tab);}
            views.Dock=DockStyle.Fill;views.SelectedIndex=1;views.SelectedIndexChanged+=(s,e)=>{SwitchBar();RefreshUptimes();UpdateDetails();};split.Panel1.Controls.Add(views);
            foreach(var pair in new[]{new{Title="服务详情",Box=details},new{Title="运行日志 / 发现信息",Box=logs},new{Title="操作结果",Box=operationResults}}){var tab=new TabPage(pair.Title);tab.Padding=new Padding(9);tab.Controls.Add(pair.Box);detailTabs.TabPages.Add(tab);}
            detailTabs.Dock=DockStyle.Fill;split.Panel2.Controls.Add(detailTabs);root.Controls.Add(split,0,4);
            for(int index=0;index<3;index++){int view=index;var table=Tables[index];table.SelectionChanged+=(s,e)=>{if(!binding)UpdateDetails();};table.CurrentCellDirtyStateChanged+=(s,e)=>{if(table.IsCurrentCellDirty)table.CommitEdit(DataGridViewDataErrorContexts.Commit);};
                var selectionHeader=(SelectionHeaderCell)table.Columns["Checked"].HeaderCell;
                selectionHeader.ToggleSelection=()=>{if(binding||busy)return;table.EndEdit();views.SelectedIndex=view;SetChecked(Rows(view).Any(x=>!x.Checked));};
                table.CellValueChanged+=(s,e)=>{if(binding||e.RowIndex<0||e.ColumnIndex!=0)return;var row=table.Rows[e.RowIndex].DataBoundItem as ServiceRow;if(row==null)return;if(row.Checked)checks[view].Add(row.Key);else checks[view].Remove(row.Key);table.InvalidateCell(selectionHeader);UpdateManagedButtons();};
                table.CellMouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left&&e.ColumnIndex>0)CheckRow(view,e.RowIndex);};
                table.KeyUp+=(s,e)=>{if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down||e.KeyCode==Keys.Home||e.KeyCode==Keys.End||e.KeyCode==Keys.PageUp||e.KeyCode==Keys.PageDown||(e.KeyCode==Keys.Space&&table.CurrentCell!=null&&table.CurrentCell.ColumnIndex!=0))CheckRow(view,table.CurrentCell==null?-1:table.CurrentCell.RowIndex);};
                table.ColumnHeaderMouseClick+=(s,e)=>{if(e.Button!=MouseButtons.Left||e.ColumnIndex<0)return;if(e.ColumnIndex==0){selectionHeader.Toggle();}else if(ServiceSort.Supports(table.Columns[e.ColumnIndex].Name)&&(view==0||table.Columns[e.ColumnIndex].Name!="Number")){table.EndEdit();sorts[view].Toggle(table.Columns[e.ColumnIndex].Name);Bind(view,Rows(view));UpdateDetails();}};
            }
            var statusActions=Actions();footer.AutoSize=true;footer.MinimumSize=new Size(0,25);footer.Margin=new Padding(0,3,0,0);footer.ForeColor=Color.FromArgb(90,105,125);footer.TextAlign=ContentAlignment.MiddleLeft;
            statusActions.Controls.Add(footer);statusActions.Controls.Add(autoRefresh);root.Controls.Add(statusActions,0,5);Controls.Add(root);
            statusActions.SizeChanged+=(s,e)=>footer.MaximumSize=new Size(Math.Max(1,statusActions.ClientSize.Width-footer.Margin.Horizontal),0);
            filterHints.SetToolTip(autoRefresh,"默认关闭。窗口打开时扫描一次，之后可点击“立即扫描”或“刷新”。\r\n开启后每 5 秒扫描服务、每 3 秒更新列表的 CPU 和内存列；顶部整机性能独立更新。");
            autoRefresh.CheckedChanged+=(s,e)=>{ticks=0;UpdateFooter();if(autoRefresh.Checked)RefreshData();};UpdateFooter();
            // Measure only the active toolbar at the available width. Hidden toolbars must not reserve rows.
            bool sizingToolbar=false;Action sizeToolbar=()=>{if(sizingToolbar)return;sizingToolbar=true;try{var active=new[]{managedActions,externalActions,ignoredActions}[Math.Max(0,views.SelectedIndex)];int width=Math.Max(1,root.ClientSize.Width-root.Padding.Horizontal);int height=active.GetPreferredSize(new Size(width,0)).Height;if(toolbarRow.Height!=height)toolbarRow.Height=height;}finally{sizingToolbar=false;}};
            root.Layout+=(s,e)=>sizeToolbar();foreach(var bar in new[]{managedActions,externalActions,ignoredActions})bar.Layout+=(s,e)=>sizeToolbar();views.SelectedIndexChanged+=(s,e)=>sizeToolbar();
            InitializeManagedOperations();
            SwitchBar();sizeToolbar();timer.Interval=1000;
            Action sampleSystem = () => systemPerformance.Pulse(Visible && WindowState != FormWindowState.Minimized);
            timer.Tick+=(s,e)=>{
                if(showSignal.WaitOne(0)){closeWhenIdle=false;Show();WindowState=FormWindowState.Normal;Activate();}
                sampleSystem();
                RefreshUptimes();
                if(!autoRefresh.Checked||busy||!Visible)return;
                ticks=(ticks+1)%15;
                if(ticks%5==0)RefreshSnapshot(false);
                if(ticks%3==0)RefreshMetrics();
            };
            VisibleChanged += (s,e) => { if (!Visible) systemPerformance.Pulse(false); };
            Resize += (s,e) => { if (WindowState == FormWindowState.Minimized) systemPerformance.Pulse(false); };
            Shown+=(s,e)=>{
                sizeToolbar();
                split.SplitterDistance=Math.Max(split.Panel1MinSize,Math.Min(Math.Max(0,split.Height-split.SplitterWidth-split.Panel2MinSize),split.Height-170));
                sampleSystem();
                RefreshData();
                timer.Start();
            };
            FormClosed+=(s,e)=>{timer.Stop();timer.Dispose();showSignal.Dispose();filterHints.Dispose();};
        }
        DataGridView[] Tables {get{return new[]{grid,external,ignored};}}
        static FlowLayoutPanel Actions(){return new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,AutoScroll=false,Margin=Padding.Empty,Padding=new Padding(0,0,0,5)};}
        static TextBox TextArea(bool mono){return new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=!mono,BorderStyle=BorderStyle.None,BackColor=Color.White,Font=new Font(mono?"Consolas":"Microsoft YaHei UI",9F)};}
        static DataGridView Table(){var g=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,BackgroundColor=Color.White,BorderStyle=BorderStyle.FixedSingle,AutoGenerateColumns=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,ColumnHeadersHeight=36,EnableHeadersVisualStyles=false};g.RowTemplate.Height=31;g.RowTemplate.Resizable=DataGridViewTriState.False;g.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(234,239,246);g.DefaultCellStyle.SelectionBackColor=Color.FromArgb(220,234,253);g.DefaultCellStyle.SelectionForeColor=Color.Black;return g;}
        static void Prefix(DataGridView table){table.Columns.Add(new DataGridViewCheckBoxColumn{Name="Checked",DataPropertyName="Checked",HeaderCell=new SelectionHeaderCell(),HeaderText="",Width=34,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable,ToolTipText="全选 / 取消全选当前筛选列表；部分勾选时显示半选状态"});table.Columns.Add(new DataGridViewTextBoxColumn{Name="Number",DataPropertyName="Number",HeaderText="序号",Width=46,ReadOnly=true,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});}
        static void Column(DataGridView table,string name,string text,int weight,int min){bool sortable=ServiceSort.Supports(name);table.Columns.Add(new DataGridViewTextBoxColumn{Name=name,DataPropertyName=name,HeaderText=text,FillWeight=weight,MinimumWidth=min,ReadOnly=true,SortMode=sortable?DataGridViewColumnSortMode.Programmatic:DataGridViewColumnSortMode.NotSortable,ToolTipText=sortable?"点击表头切换升序 / 降序"+(name=="PortsText"||name=="ProcessText"?"；多个值按最小数值排序，空值置后":""):""});}
        static void MetricColumns(DataGridView table){Column(table,"CpuText","CPU",75,65);Column(table,"MemoryText","内存",90,80);table.Columns["CpuText"].ToolTipText="点击表头先按 CPU 从高到低排序，再次点击反向；未知值置后\r\n服务及子进程 CPU 合计，占全机逻辑处理器总容量；首次采样显示 —";table.Columns["MemoryText"].ToolTipText="点击表头先按内存从高到低排序，再次点击反向；未知值置后\r\n按工作集字节数排序；共享页可能重复计入；≥ 表示部分进程不可读";}
        static void UptimeColumn(DataGridView table){Column(table,"UptimeText","运行时长",125,125);table.Columns["UptimeText"].ToolTipText="本次实例的运行时长；点击先按时长从长到短排序，再次点击反向。\r\n托管服务按本次启动时间，外部服务按实例根进程创建时间；重启后重新计时。\r\n关闭自动刷新时仍按最近状态计时，状态变化以刷新 / 扫描为准。";
            table.CellToolTipTextNeeded+=(s,e)=>{if(e.RowIndex<0||e.ColumnIndex!=table.Columns["UptimeText"].Index)return;var row=table.Rows[e.RowIndex].DataBoundItem as ServiceRow;if(row==null)return;e.ToolTipText=row.StartedAt.HasValue?"本次启动："+row.StartedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz")+"\r\n按最近一次服务状态计时；状态变化以刷新 / 扫描为准。":"已停止或无法取得本次启动时间。";};}
        void RefreshUptimes(){if(binding||busy||!Visible||WindowState==FormWindowState.Minimized||views.SelectedIndex<0||views.SelectedIndex>1)return;
            // Reuse the UI timer and cached timestamps; do not scan processes, sample resources,
            // read logs, rebind the grid, or wake hidden pages just to advance the displayed clock.
            var now=DateTimeOffset.UtcNow;foreach(var row in Rows(views.SelectedIndex))row.UpdateUptime(now);}
        void Button(FlowLayoutPanel panel,string label,Action action,bool danger=false){var b=new Button{Text=label,AutoSize=true,Height=31,MinimumSize=new Size(64,31),Margin=new Padding(0,3,7,0),FlatStyle=FlatStyle.Flat,BackColor=Color.White,ForeColor=danger?Color.FromArgb(181,41,41):Color.Black};b.FlatAppearance.BorderColor=Color.FromArgb(199,209,223);b.Click+=(s,e)=>{if(busy)return;try{action();}catch(Exception error){MessageBox.Show(this,error.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Information);}};panel.Controls.Add(b);}
        void SwitchBar(){managedActions.Visible=views.SelectedIndex==0;externalActions.Visible=views.SelectedIndex==1;ignoredActions.Visible=views.SelectedIndex==2;searchActions.Visible=views.SelectedIndex==1;managedSearchActions.Visible=views.SelectedIndex==0;}
        ServiceRow[] Rows(int index){return Tables[index].Rows.Cast<DataGridViewRow>().Select(x=>x.DataBoundItem as ServiceRow).Where(x=>x!=null).ToArray();}
        ServiceRow Current(int index){var table=Tables[index];var row=table.CurrentRow==null?null:table.CurrentRow.DataBoundItem as ServiceRow;if(row==null)throw new InvalidOperationException("请先选择服务。");return row;}
        ServiceRow[] Chosen(int index){var marked=Rows(index).Where(x=>x.Checked).ToArray();if(marked.Length==0)throw new InvalidOperationException("请先点击或勾选需要操作的服务。");return marked;}
        ServiceRow Single(int index){var chosen=Chosen(index);if(chosen.Length!=1)throw new InvalidOperationException("此操作每次处理一个服务。请通过表头复选框取消全选，再勾选一个服务。");return chosen[0];}
        void CheckRow(int index,int rowIndex){var table=Tables[index];if(binding||busy||rowIndex<0||rowIndex>=table.Rows.Count)return;var row=table.Rows[rowIndex].DataBoundItem as ServiceRow;if(row!=null&&!row.Checked){table.Rows[rowIndex].Cells[0].Value=true;table.EndEdit();}}
        void SetChecked(bool value){int index=views.SelectedIndex;binding=true;checks[index].Clear();foreach(var row in Rows(index)){row.Checked=value;if(value)checks[index].Add(row.Key);}if(!value){Tables[index].ClearSelection();Tables[index].CurrentCell=null;}Tables[index].Refresh();binding=false;UpdateDetails();}
        void Bind(int index,IEnumerable<ServiceRow> values){var table=Tables[index];var active=table.CurrentRow==null?null:table.CurrentRow.DataBoundItem as ServiceRow;string selected=active==null?null:active.Key;int scroll=table.FirstDisplayedScrollingRowIndex;var rows=values.ToArray();checks[index].IntersectWith(rows.Select(x=>x.Key));
            var now=DateTimeOffset.UtcNow;foreach(var row in rows){row.Checked=checks[index].Contains(row.Key);row.ResetUptime(now);ResourceUsage usage;if(metricCache.TryGetValue(row.Key,out usage))row.Metrics(usage);}
            rows=sorts[index].Apply(rows);if(index!=0)for(int i=0;i<rows.Length;i++)rows[i].Number=i+1;
            binding=true;table.SuspendLayout();try{table.DataSource=new BindingList<ServiceRow>(rows.ToList());table.ClearSelection();table.CurrentCell=null;foreach(DataGridViewRow visual in table.Rows){var row=(ServiceRow)visual.DataBoundItem;if(table.Columns.Contains("Status"))visual.Cells["Status"].Style.ForeColor=row.Status=="运行中"?Color.FromArgb(10,126,83):row.Status=="启动失败"||row.Status=="操作失败"?Color.FromArgb(185,40,40):row.Status!=null&&(row.Status.Contains("等待")||row.Status.EndsWith("中"))?Color.FromArgb(173,102,0):Color.Gray;if(row.Key==selected){visual.Selected=true;table.CurrentCell=visual.Cells[2];}}
                foreach(DataGridViewColumn column in table.Columns)column.HeaderCell.SortGlyphDirection=column.Name==sorts[index].Column?(sorts[index].Descending?SortOrder.Descending:SortOrder.Ascending):SortOrder.None;
                if(scroll>=0&&table.Rows.Count>0)table.FirstDisplayedScrollingRowIndex=Math.Min(scroll,table.Rows.Count-1);
            }finally{table.ResumeLayout();binding=false;}}
        void UpdateFooter(){footer.Text=(lastScan.HasValue?"最近扫描 "+lastScan.Value.ToString("HH:mm:ss"):"正在首次扫描…")+(autoRefresh.Checked?"":"   ·   手动刷新")+(String.IsNullOrEmpty(lastAction)?"":"   ·   "+lastAction);}
        void RefreshData(){RefreshSnapshot(true);}
        async void RefreshSnapshot(bool sampleResources){if(busy||IsDisposed)return;if(refreshing){refreshQueued|=sampleResources;return;}refreshing=true;var versions=new Dictionary<string,long>(managedVersions);
            try{var result=await Task.Run(()=>new{Managed=Engine.List(),Definitions=Paths.All(),Found=Discovery.Scan(),Ignored=Discovery.Catalog().Ignored});if(IsDisposed)return;
                managed=result.Managed.Select(x=>{long before,now;versions.TryGetValue(x.Id,out before);managedVersions.TryGetValue(x.Id,out now);return now==before?x:managed.FirstOrDefault(m=>m.Id==x.Id);}).Where(x=>x!=null).ToArray();definitions=result.Definitions;latest=result.Found;
                BindManaged();
                BindDiscovery();Bind(2,result.Ignored.Select(x=>new ServiceRow{Key=x.Id,Id=x.Id,Name=x.Name,Executable=x.Executable,IgnoredAt=x.IgnoredAt}));
                views.TabPages[2].Text="已忽略 ("+result.Ignored.Count+")";lastScan=DateTime.Now;UpdateFooter();
                UpdateDetails();if(sampleResources||metricCache.Count==0)RefreshMetrics();
            }catch(Exception error){if(!IsDisposed)footer.Text="读取失败："+error.Message;}finally{refreshing=false;binding=false;if(refreshQueued&&!IsDisposed){refreshQueued=false;RefreshData();}}}
        bool MatchesType(DiscoveredService item){if(typeTools.Checked)return item.Category==ServiceClassification.Tool;if(typeOther.Checked)return item.Category==ServiceClassification.Other;if(typeBusiness.Checked)return item.Category==ServiceClassification.Business;return true;}
        static bool ContainsText(string value,string query){return !String.IsNullOrEmpty(value)&&value.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;}
        void BindManaged(){string query=managedSearchBox.Text.Trim();
            var positions=managedOrder.Apply(managed.Select(x=>x.Id)).Select((id,index)=>new{Id=id,Number=index+1}).ToDictionary(x=>x.Id,x=>x.Number);
            var found=managed.Select(x=>new{Status=x,Definition=definitions.FirstOrDefault(d=>d.Id==x.Id)}).Where(x=>query.Length==0||ContainsText(x.Status.Id,query)||ContainsText(x.Status.Name,query)||ContainsText((x.Definition==null?"":x.Definition.WorkingDirectory??"").Replace('/','\\'),query.Replace('/','\\'))||(x.Status.Port>0&&ContainsText(x.Status.Port+"/TCP",query)));
            Bind(0,found.Select(x=>new ServiceRow{Key="managed:"+x.Status.Id,Id=x.Status.Id,Name=x.Status.Name,Managed=x.Status,Number=positions[x.Status.Id],Purpose=x.Definition==null?null:x.Definition.Purpose,Status=ManagedDisplayStatus(x.Status),PortsText=x.Status.Port==0?"—":x.Status.Port.ToString(),ProcessText=String.Join(", ",x.Status.Pids??new int[0]),AutoStartText=x.Status.AutoStart?"是":"否"}));
            views.TabPages[0].Text="管理器托管 ("+grid.Rows.Count+(query.Length==0?"":" / "+managed.Length)+")";UpdateDetails();
        }
        static bool MatchesSearch(DiscoveredService item,string query){return query.Length==0||ContainsText(item.Name,query)||ContainsText((item.ProjectDirectory??"").Replace('/','\\'),query.Replace('/','\\'))||ContainsText(item.PortsText,query);}
        void BindDiscovery(){if(latest==null)return;string query=searchBox.Text.Trim();Bind(1,latest.Services.Where(x=>x.Alive&&MatchesType(x)&&MatchesSearch(x,query)).Select(x=>new ServiceRow{Key=x.InstanceKey,Id=x.Id,Name=x.Name,Purpose=x.Purpose,Kind=x.Kind,ClassificationText=x.ClassificationText,Status=x.Status,PortsText=x.PortsText,ProcessText=x.PidsText,Source=x.Source,External=x}));views.TabPages[1].Text="外部发现 ("+external.Rows.Count+")";
            UpdateDetails();}
        async void RefreshMetrics(){if(measuring||IsDisposed)return;measuring=true;
            try{var currentManaged=managed.ToArray();var found=Rows(1).Select(x=>x.External).Where(x=>x!=null&&x.Alive).ToArray();
                var result=await Task.Run(()=>{var groups=found.Select(x=>new ResourceGroup{Key=x.InstanceKey,Processes=(x.ProcessCreated??new Dictionary<string,long>()).ToDictionary(p=>Int32.Parse(p.Key),p=>p.Value)}).ToList();foreach(var m in currentManaged)groups.Add(new ResourceGroup{Key="managed:"+m.Id,Processes=Native.Pids(Paths.Name(m.Id,"job")).ToDictionary(x=>x,x=>0L)});return sampler.SampleGroups(groups);});
                if(IsDisposed)return;metricCache.Clear();foreach(var pair in result)metricCache[pair.Key]=pair.Value;foreach(var row in Rows(0).Concat(Rows(1))){ResourceUsage usage;if(result.TryGetValue(row.Key,out usage))row.Metrics(usage);}
                for(int index=0;index<2;index++)if(sorts[index].IsMetric)Bind(index,Rows(index));UpdateDetails();
            }catch(Exception error){if(!IsDisposed)footer.Text="资源采样暂不可用："+error.Message;}finally{measuring=false;}}
        BatchTarget[] Targets(int index){return Chosen(index).Select(x=>new BatchTarget{Key=x.Id,Name=x.Name,CanStop=x.External==null||x.External.CanStop,Restriction=x.External==null?null:x.External.Restriction}).ToArray();}
        void RunManaged(string action,string label,bool confirm=false){SubmitManaged(action,label,confirm);}
        void RunExternal(string action,string label,bool confirm=false){var rows=Chosen(1);var targets=rows.Select(x=>new BatchTarget{Key=action=="external-stop"?x.Key:x.Id,Name=x.Name,CanStop=x.External.CanStop,Restriction=x.External.Restriction}).ToArray();RunRows(action,label,targets,confirm);}
        async void RunRows(string action,string label,BatchTarget[] targets,bool confirm){if(busy)return;targets=targets.GroupBy(x=>x.Key).Select(x=>x.First()).ToArray();if(targets.Length==0)return;
            if(confirm&&MessageBox.Show(this,label+"以下 "+targets.Length+" 个服务？\r\n\r\n"+String.Join("\r\n",targets.Take(10).Select(x=>"• "+x.Name))+(targets.Length>10?"\r\n…":"")+((action=="external-stop"||action=="emergency-stop")?"\r\n\r\n强制停止会中断目标及子进程当前处理的任务。":""),label,MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
            int view=views.SelectedIndex;targets=targets.Where(x=>!pendingExternal.Contains(x.Key)).ToArray();if(targets.Length==0)return;foreach(var target in targets)pendingExternal.Add(target.Key);footer.Text="正在"+label+"…";
            try{var result=await Task.Run(()=>Batch.Run(action,targets,(n,total,name)=>{if(!IsDisposed)try{BeginInvoke((Action)(()=>footer.Text=label+" "+n+" / "+total+" · "+name));}catch(InvalidOperationException){}}));if(IsDisposed)return;
                lastAction=label+"：成功 "+result.Count(x=>x.Result=="成功")+" / 失败 "+result.Count(x=>x.Result=="失败")+" / 跳过 "+result.Count(x=>x.Result=="跳过");foreach(var item in result)WriteHistory(item.Key,item.Name,label,item.Result,item.Message);ReloadHistory();foreach(var target in targets)checks[view].Remove(target.Key);footer.Text=lastAction;
            }catch(Exception error){if(!IsDisposed){WriteHistory("external","外部服务",label,"失败",error.Message);ReloadHistory();}}finally{foreach(var target in targets)pendingExternal.Remove(target.Key);if(!IsDisposed){RefreshData();CloseIfIdle();}}}
        void UpdateDetails(){if(binding||IsDisposed)return;UpdateManagedButtons();try{var row=Current(views.SelectedIndex);string text,info;
            if(views.SelectedIndex==0){var d=Paths.Load(row.Id);var state=Paths.Last(row.Id);var operation=operations.Get(row.Id);info=d.Name+"\r\n当前状态："+row.Status+"\r\n"+(operation!=null&&operation.Active?operation.Message:row.Managed==null?"":row.Managed.Detail)+"\r\n启动序号："+row.Number+"\r\n工作目录："+d.WorkingDirectory+"\r\n用途："+(d.Purpose??"尚未填写")+"\r\n备注："+(d.Notes??"")+"\r\n最近启动："+RunLogs.DisplayTime(state.StartedAt);text=RunLogs.View(row.Id,state);}
            else if(views.SelectedIndex==1){var item=row.External;info=item.Name+"  ·  "+item.Kind+"  ·  "+item.Source+"\r\n分类："+item.ClassificationText+"\r\n分类依据："+item.ClassificationReason+"\r\n项目目录："+(String.IsNullOrEmpty(item.ProjectDirectory)?"暂时无法确定":item.ProjectDirectory)+"\r\n用途："+(item.Purpose??"尚未填写，可通过“用途 / 备注”补充")+"\r\n备注："+(item.Notes??"")+"\r\n"+(item.CanStop?"可强制停止此服务及其子进程；配置托管后需重新启动才会独立运行。":item.Restriction);text="【分类依据】\r\n"+item.ClassificationText+"\r\n"+item.ClassificationReason+(String.IsNullOrEmpty(item.ClassifiedAt)?"":"\r\n最近分类设置："+item.ClassifiedAt)+"\r\n\r\n【启动程序】\r\n"+item.Executable+"\r\n\r\n【监听端口】\r\n"+item.PortsText+"\r\n\r\n【启动信息 · 已过滤常见敏感参数】\r\n"+item.CommandSummary+"\r\n\r\n最近发现："+item.LastSeen+"\r\n记录标识："+item.Id+"\r\n\r\n外部服务历史输出请查看原启动窗口或项目日志。";}
            else{info=row.Name+"\r\n启动程序："+row.Executable+"\r\n忽略时间："+row.IgnoredAt;text="同一程序、项目目录和稳定启动参数匹配时不再进入列表。\r\nPID 变化不会使规则失效；启动命令改变后可能作为新服务发现。\r\n恢复扫描不会启动或停止进程。\r\n\r\n记录标识："+row.Id;}
            if(row.Usage!=null)info+="\r\n资源汇总：CPU "+row.CpuText+"   内存 "+row.MemoryText;
            SetDetails(row.Key,info);
            if(logs.Text!=text){logs.Text=text;logs.SelectionStart=views.SelectedIndex==0?logs.TextLength:0;logs.ScrollToCaret();}
        }catch(InvalidOperationException){details.Text=views.SelectedIndex==2?"尚未设置忽略规则。":views.SelectedIndex==0&&grid.Rows.Count==0?(String.IsNullOrWhiteSpace(managedSearchBox.Text)?"尚未添加托管服务，可点击“添加服务”或从外部发现配置托管。":"没有匹配当前搜索内容的托管服务。可清空搜索或修改名称、路径、端口等关键词。"):views.SelectedIndex==1&&external.Rows.Count==0?"没有匹配当前分类和搜索内容的运行中服务。可清空搜索、调整分类或点击“立即扫描”。":"请选择一个服务查看详情。";logs.Clear();}catch(Exception error){details.Text=error.Message;}}
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
        void SetDetails(string key,string text){if(details.Text==text&&detailKey==key)return;bool same=detailKey==key;int line=same?(int)SendMessage(details.Handle,0xCE,IntPtr.Zero,IntPtr.Zero):0;int cursor=same?details.SelectionStart:0;details.Text=text;details.SelectionStart=Math.Min(cursor,details.TextLength);int now=(int)SendMessage(details.Handle,0xCE,IntPtr.Zero,IntPtr.Zero);SendMessage(details.Handle,0xB6,IntPtr.Zero,(IntPtr)(line-now));detailKey=key;}
        void Edit(bool existing){ServiceRow row=existing?Single(0):null;if(existing)RequireManagedCapability(row,"edit");using(var editor=new EditorForm(existing?Paths.Load(row.Id):new ServiceDefinition(),existing))if(editor.ShowDialog(this)==DialogResult.OK){var saved=editor.SavedDefinition;WriteHistory(saved.Id,saved.Name,existing?"编辑配置":"添加服务","成功","配置已保存。");ReloadHistory();RefreshData();}}
        void ManagedMetadata(){var row=Single(0);RequireManagedCapability(row,"annotate");var d=Paths.Load(row.Id);using(var form=new MetadataForm(d.Name,d.Purpose,d.Notes))if(form.ShowDialog(this)==DialogResult.OK){Engine.Annotate(row.Id,form.Value);WriteHistory(row.Id,form.Value.Name,"用途 / 备注","成功","已保存用途和备注。");ReloadHistory();RefreshData();}}
        void ExternalMetadata(){var item=Single(1).External;using(var form=new MetadataForm(item.Name,item.Purpose,item.Notes))if(form.ShowDialog(this)==DialogResult.OK){Discovery.Describe(item.Id,form.Value);WriteHistory(item.Id,form.Value.Name,"用途 / 备注","成功","已保存名称、用途和备注。");ReloadHistory();RefreshData();}}
        void ExternalClassification(){var item=Single(1).External;using(var form=new ClassificationForm(item))if(form.ShowDialog(this)==DialogResult.OK){Discovery.Classify(item.Id,form.Value);lastAction="已保存 "+item.Name+" 的分类："+(form.Value==ServiceClassification.Auto?"自动识别":ServiceClassification.Label(form.Value));WriteHistory(item.Id,item.Name,"修改分类","成功",lastAction);ReloadHistory();RefreshData();}}
        void PrepareManaged(){var item=Single(1).External;busy=true;
            try{using(var editor=new EditorForm(Discovery.Draft(item),false,item))if(editor.ShowDialog(this)==DialogResult.OK){views.SelectedIndex=0;
                if(editor.Adoption!=null){lastAction="立即生效："+(editor.Adoption.Success?"成功":"未完成");WriteHistory(item.Id,item.Name,"立即生效",editor.Adoption.Success?"成功":"失败",editor.Adoption.Message);ReloadHistory();detailTabs.SelectedIndex=2;checks[1].Remove(item.InstanceKey);}
                else if(editor.SavedDefinition!=null){WriteHistory(editor.SavedDefinition.Id,editor.SavedDefinition.Name,"配置托管","成功","已保存托管配置，未启停外部服务。");ReloadHistory();}
            }}finally{busy=false;RefreshData();}}
        void OpenPage(){var d=Paths.Load(Single(0).Id);string url=String.IsNullOrWhiteSpace(d.OpenUrl)?d.HealthUrl:d.OpenUrl;if(String.IsNullOrWhiteSpace(url))throw new InvalidOperationException("请在编辑配置中设置打开地址。");System.Diagnostics.Process.Start(url);}
    }
}
