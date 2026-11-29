using System;
using System.Drawing;
using System.Windows.Forms;

namespace LocalServiceManager {
    internal sealed class ClassificationForm : Form {
        readonly RadioButton automatic=new RadioButton{Text="自动识别",AutoSize=true},business=new RadioButton{Text="业务服务",AutoSize=true},tool=new RadioButton{Text="工具进程",AutoSize=true};
        internal string Value {get{return tool.Checked?ServiceClassification.Tool:business.Checked?ServiceClassification.Business:ServiceClassification.Auto;}}
        internal ClassificationForm(DiscoveredService item){
            Text="修改服务分类";Font=new Font("Microsoft YaHei UI",9F);Size=new Size(740,430);MinimumSize=Size;StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(247,249,252);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=6};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,30));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
            layout.Controls.Add(new Label{Text=item.Name,Font=new Font(Font,FontStyle.Bold),Dock=DockStyle.Fill,AutoEllipsis=true},0,0);
            layout.Controls.Add(new Label{Text="当前分类："+item.ClassificationText,Dock=DockStyle.Fill},0,1);
            var evidence=new TextBox{Text="自动判断："+ServiceClassification.Label(item.AutomaticCategory??ServiceClassification.Automatic(item.ToolProcess,item.Kind))+"\r\n"+(item.ClassificationEvidence??"旧记录没有具体命中依据；服务再次运行后会补充。"),Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,BackColor=Color.White};
            layout.Controls.Add(evidence,0,2);
            var options=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(0,12,0,0),WrapContents=false};
            foreach(var choice in new[]{automatic,business,tool}){choice.Margin=new Padding(0,0,28,0);options.Controls.Add(choice);}
            automatic.Checked=!ServiceClassification.Manual(item.ManualCategory);business.Checked=item.ManualCategory==ServiceClassification.Business;tool.Checked=item.ManualCategory==ServiceClassification.Tool;layout.Controls.Add(options,0,3);
            layout.Controls.Add(new Label{Text="手动指定后优先沿用；同一程序、项目和启动特征匹配时，换 PID 仍生效。\r\n选择“自动识别”可取消手动指定。分类不会绕过进程控制权限。",ForeColor=Color.FromArgb(75,91,115),Dock=DockStyle.Fill},0,4);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var save=new Button{Text="保存",Width=90,Height=32};var cancel=new Button{Text="取消",Width=90,Height=32,DialogResult=DialogResult.Cancel};buttons.Controls.Add(cancel);buttons.Controls.Add(save);layout.Controls.Add(buttons,0,5);
            save.Click+=(s,e)=>{DialogResult=DialogResult.OK;Close();};AcceptButton=save;CancelButton=cancel;Controls.Add(layout);
        }
    }
}
