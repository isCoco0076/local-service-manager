using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using LocalServiceManager;
class LayoutProbe {
    static object Field(object o,string n){return o.GetType().GetField(n,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(o);}
    static IEnumerable<Control> Descendants(Control root){foreach(Control c in root.Controls){yield return c;foreach(var child in Descendants(c))yield return child;}}
    static bool Fits(Control control){var visible=control.RectangleToScreen(control.ClientRectangle);for(Control parent=control.Parent;parent!=null;parent=parent.Parent)if(!parent.RectangleToScreen(parent.ClientRectangle).Contains(visible))return false;return true;}
    static void Save(Form form,string path){using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(path);}}
    [STAThread] static int Main(string[] args){Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Directory.CreateDirectory(args[0]);var checks=new List<object>();bool passed=true;
        var cases=new[]{new{Key="normal",Width=1460,Height=930,Font=9F},new{Key="1180",Width=1180,Height=740,Font=9F},new{Key="1057",Width=1057,Height=740,Font=9F},new{Key="minimum",Width=900,Height=740,Font=9F},new{Key="font125",Width=1057,Height=930,Font=11.25F},new{Key="font150",Width=1057,Height=1100,Font=13.5F},new{Key="font200",Width=1180,Height=1300,Font=18F}};
        foreach(var sample in cases)using(var form=new ManagerForm()){
            typeof(ManagerForm).GetField("busy",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(form,true);
            form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-16000,-16000);form.ShowInTaskbar=false;form.MinimumSize=new Size(400,500);
            form.Font=new Font(form.Font.FontFamily,sample.Font);form.Size=new Size(sample.Width,sample.Height);form.Show();((Timer)Field(form,"timer")).Stop();var views=(TabControl)Field(form,"views");
            for(int view=0;view<3;view++){views.SelectedIndex=view;form.PerformLayout();Application.DoEvents();
                var bar=(FlowLayoutPanel)Field(form,new[]{"managedActions","externalActions","ignoredActions"}[view]);var search=(FlowLayoutPanel)Field(form,"searchActions");
                var controls=Descendants(bar).Concat(Descendants(search.Parent)).Concat(new[]{(Control)Field(form,"autoRefresh")}).Where(x=>x.Visible&&(x is ButtonBase||x is TextBox||x is Label)).Distinct().ToArray();
                var clipped=controls.Where(x=>!Fits(x)).Select(x=>x is TextBox?"search input":x.Text).ToArray();
                bool scroll=bar.HorizontalScroll.Visible||bar.VerticalScroll.Visible||((ScrollableControl)search.Parent).HorizontalScroll.Visible||((ScrollableControl)search.Parent).VerticalScroll.Visible;
                var split=(SplitContainer)Field(form,"split");var tabs=(TabControl)Field(form,"detailTabs");var footer=(Label)Field(form,"footer");
                bool contentFits=Fits(split)&&Fits(views)&&Fits(tabs)&&Fits(footer)&&split.Panel1.Height>=200&&split.Panel2.Height>=140;
                int toolbarGap=bar.Parent.Height-bar.GetPreferredSize(new Size(bar.Width,0)).Height;
                bool ok=clipped.Length==0&&!scroll&&contentFits&&toolbarGap>=0&&toolbarGap<=5;passed&=ok;checks.Add(new{Case=sample.Key,View=view,Result=ok?"PASS":"FAIL",Width=form.Width,FontSize=form.Font.Size,ToolbarHeight=bar.Height,ToolbarGap=toolbarGap,Clipped=clipped,ToolbarScrollbars=scroll,ContentFits=contentFits,ListHeight=split.Panel1.Height,DetailsHeight=split.Panel2.Height});
                Console.WriteLine((ok?"PASS ":"FAIL ")+sample.Key+" view="+view+" toolbar="+bar.Height+" clipped="+clipped.Length+" scroll="+scroll+" contentFits="+contentFits+" gap="+toolbarGap);
                if(view==1)Save(form,Path.Combine(args[0],sample.Key+"-toolbar-preview.png"));
                if(view==0)Save(form,Path.Combine(args[0],sample.Key+"-managed-preview.png"));
            }form.Close();
        }
        using(var divider=new ServiceSplitContainer{Orientation=Orientation.Horizontal,SplitterWidth=7}){
            foreach(int height in new[]{800,347,200,60,7,0,800}){
                divider.Size=new Size(850,height);int available=divider.ClientSize.Height-divider.SplitterWidth;
                bool ok=divider.Panel1MinSize+divider.Panel2MinSize<=available&&divider.SplitterDistance>=divider.Panel1MinSize&&divider.SplitterDistance<=available-divider.Panel2MinSize;
                if(height==800)ok&=divider.Panel1MinSize==200&&divider.Panel2MinSize==140;
                passed&=ok;checks.Add(new{Case="splitter-resize",RequestedHeight=height,ActualHeight=divider.Height,Result=ok?"PASS":"FAIL",Panel1Minimum=divider.Panel1MinSize,Panel2Minimum=divider.Panel2MinSize,Distance=divider.SplitterDistance});Console.WriteLine((ok?"PASS ":"FAIL ")+"splitter resize height="+height);
            }
        }
        using(var form=new ManagerForm()){
            typeof(ManagerForm).GetField("busy",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(form,true);
            form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-16000,-16000);form.ShowInTaskbar=false;form.MinimumSize=new Size(400,400);form.Font=new Font(form.Font.FontFamily,18F);form.Size=new Size(900,500);form.Show();((Timer)Field(form,"timer")).Stop();
            var views=(TabControl)Field(form,"views");var split=(SplitContainer)Field(form,"split");
            foreach(var size in new[]{new Size(900,500),new Size(1460,930),new Size(900,740),new Size(1057,740),new Size(900,500),new Size(1460,930)}){
                form.Size=size;for(int view=0;view<3;view++){views.SelectedIndex=view;Application.DoEvents();int available=split.ClientSize.Height-split.SplitterWidth;
                    bool ok=Fits(split)&&Fits((Control)Field(form,"detailTabs"))&&split.Panel1MinSize+split.Panel2MinSize<=available&&split.SplitterDistance>=split.Panel1MinSize&&split.SplitterDistance<=available-split.Panel2MinSize;
                    passed&=ok;checks.Add(new{Case="constrained-startup-and-resize",Width=size.Width,Height=size.Height,View=view,Result=ok?"PASS":"FAIL"});Console.WriteLine((ok?"PASS ":"FAIL ")+"resize "+size+" view="+view);
                }
            }form.WindowState=FormWindowState.Minimized;Application.DoEvents();form.WindowState=FormWindowState.Normal;Application.DoEvents();
            bool restored=Fits(split)&&Fits((Control)Field(form,"detailTabs"));passed&=restored;checks.Add(new{Case="minimize-restore",Result=restored?"PASS":"FAIL"});Console.WriteLine((restored?"PASS ":"FAIL ")+"minimize and restore");form.Close();
        }
        Paths.Write(Path.Combine(args[0],"toolbar-layout-observations.json"),new{ObservedAt=DateTimeOffset.Now.ToString("o"),Method="Actual WinForms geometry and rendering across window widths and simulated larger fonts. No service scan or control actions.",Checks=checks});return args.Length>1&&args[1]=="--require-fit"&&!passed?1:0;
    }
}
