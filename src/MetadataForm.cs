using System;
using System.Drawing;
using System.Windows.Forms;
namespace LocalServiceManager {
    internal sealed class MetadataForm : Form {
        readonly TextBox name=new TextBox(),purpose=new TextBox(),notes=new TextBox();
        internal DiscoveryMetadata Value {get{return new DiscoveryMetadata{Name=name.Text.Trim(),Purpose=purpose.Text.Trim(),Notes=notes.Text.Trim()};}}
        internal MetadataForm(string displayName,string usage,string memo) {
            Text="服务用途与备注";Font=new Font("Microsoft YaHei UI",9F);Size=new Size(700,440);StartPosition=FormStartPosition.CenterParent;MinimumSize=Size;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=2,RowCount=4};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,85));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));layout.RowStyles.Add(new RowStyle(SizeType.Percent,40));layout.RowStyles.Add(new RowStyle(SizeType.Percent,60));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
            name.Text=displayName??"";name.MaxLength=160;purpose.Text=usage??"";purpose.Multiline=true;purpose.MaxLength=2000;notes.Text=memo??"";notes.Multiline=true;notes.MaxLength=5000;
            var fields=new[]{new{Label="名称",Input=name},new{Label="用途",Input=purpose},new{Label="备注",Input=notes}};
            for(int i=0;i<fields.Length;i++){layout.Controls.Add(new Label{Text=fields[i].Label,AutoSize=true,Margin=new Padding(0,9,0,0)},0,i);fields[i].Input.Dock=DockStyle.Fill;fields[i].Input.Margin=new Padding(0,5,0,8);layout.Controls.Add(fields[i].Input,1,i);}
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var save=new Button{Text="保存",Width=90,Height=32};var cancel=new Button{Text="取消",Width=90,Height=32,DialogResult=DialogResult.Cancel};buttons.Controls.Add(cancel);buttons.Controls.Add(save);layout.Controls.Add(buttons,1,3);
            save.Click+=(s,e)=>{if(String.IsNullOrWhiteSpace(name.Text)){MessageBox.Show(this,"请填写服务名称。");return;}DialogResult=DialogResult.OK;Close();};CancelButton=cancel;Controls.Add(layout);
        }
    }
}
