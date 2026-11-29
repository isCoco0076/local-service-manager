using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace LocalServiceManager {
    internal static class ServiceUptime {
        internal static DateTimeOffset? StartedAt(ServiceStatus managed,DiscoveredService external) {
            if(managed!=null) {
                DateTimeOffset started;
                return managed.Alive&&DateTimeOffset.TryParse(managed.StartedAt,CultureInfo.InvariantCulture,DateTimeStyles.None,out started)?(DateTimeOffset?)started:null;
            }
            if(external==null||!external.Alive||external.Created<=0)return null;
            try{return new DateTimeOffset(DateTime.FromFileTimeUtc(external.Created));}catch(ArgumentOutOfRangeException){return null;}
        }
        internal static string Format(long? seconds) {
            if(!seconds.HasValue)return "—";
            long value=Math.Max(0,seconds.Value),days=value/86400;
            return (days>0?days.ToString(CultureInfo.InvariantCulture)+"天 ":"")+String.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}:{2:00}",value/3600%24,value/60%60,value%60);
        }
    }
    internal sealed class SelectionHeaderCell : DataGridViewColumnHeaderCell {
        internal Action ToggleSelection;
        public SelectionHeaderCell(){Value=String.Empty;}
        internal bool CanToggle {get{return DataGridView!=null&&DataGridView.Enabled&&DataGridView.Rows.Count>0;}}
        internal CheckState SelectionState {
            get {
                if(DataGridView==null)return CheckState.Unchecked;
                var rows=DataGridView.Rows.Cast<DataGridViewRow>().Select(x=>x.DataBoundItem as ServiceRow).Where(x=>x!=null).ToArray();
                int selected=rows.Count(x=>x.Checked);
                return selected==0?CheckState.Unchecked:selected==rows.Length?CheckState.Checked:CheckState.Indeterminate;
            }
        }
        internal void Toggle(){if(CanToggle&&ToggleSelection!=null)ToggleSelection();}
        protected override void Paint(Graphics graphics,Rectangle clipBounds,Rectangle cellBounds,int rowIndex,DataGridViewElementStates cellState,object value,object formattedValue,string errorText,DataGridViewCellStyle cellStyle,DataGridViewAdvancedBorderStyle advancedBorderStyle,DataGridViewPaintParts paintParts) {
            base.Paint(graphics,clipBounds,cellBounds,rowIndex,cellState,value,formattedValue,errorText,cellStyle,advancedBorderStyle,paintParts&~DataGridViewPaintParts.ContentForeground);
            if((paintParts&DataGridViewPaintParts.ContentForeground)==0)return;
            var state=SelectionState;
            var visual=!CanToggle?System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled:state==CheckState.Checked?System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal:state==CheckState.Indeterminate?System.Windows.Forms.VisualStyles.CheckBoxState.MixedNormal:System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;
            Size size=CheckBoxRenderer.GetGlyphSize(graphics,visual);
            var saved=graphics.Save();
            try{graphics.SetClip(Rectangle.Intersect(clipBounds,cellBounds));CheckBoxRenderer.DrawCheckBox(graphics,new Point(cellBounds.X+(cellBounds.Width-size.Width)/2,cellBounds.Y+(cellBounds.Height-size.Height)/2),visual);}
            finally{graphics.Restore(saved);}
        }
        protected override AccessibleObject CreateAccessibilityInstance(){return new SelectionAccessibleObject(this);}
        sealed class SelectionAccessibleObject : DataGridViewColumnHeaderCellAccessibleObject {
            readonly SelectionHeaderCell cell;
            internal SelectionAccessibleObject(SelectionHeaderCell owner):base(owner){cell=owner;}
            public override string Name {get{return "全选当前列表";}set{}}
            public override AccessibleRole Role {get{return AccessibleRole.CheckButton;}}
            public override string DefaultAction {get{return cell.SelectionState==CheckState.Checked?"取消全选":"全选";}}
            public override AccessibleStates State {get{return (base.State&~(AccessibleStates.Checked|AccessibleStates.Mixed))|(!cell.CanToggle?AccessibleStates.Unavailable:cell.SelectionState==CheckState.Checked?AccessibleStates.Checked:cell.SelectionState==CheckState.Indeterminate?AccessibleStates.Mixed:AccessibleStates.None);}}
            public override void DoDefaultAction(){cell.Toggle();}
        }
    }

    // WinForms does not shrink panel minima when its parent temporarily assigns a smaller height.
    // Release them before resizing, then restore only the limits that fit the actual client area.
    internal sealed class ServiceSplitContainer : SplitContainer {
        bool sizing;
        protected override void SetBoundsCore(int x,int y,int width,int height,BoundsSpecified specified) {
            if(sizing||Panel1==null||Panel2==null){base.SetBoundsCore(x,y,width,height,specified);return;}
            sizing=true;
            try {
                Panel1MinSize=0;Panel2MinSize=0;
                base.SetBoundsCore(x,y,width,Math.Max(SplitterWidth,height),specified);
                int available=Math.Max(0,(Orientation==Orientation.Horizontal?ClientSize.Height:ClientSize.Width)-SplitterWidth);
                int first=available>=340?200:available*200/340;
                Panel1MinSize=first;Panel2MinSize=available>=340?140:available-first;
                SplitterDistance=Math.Max(first,Math.Min(available-Panel2MinSize,SplitterDistance));
            }finally{sizing=false;}
        }
    }

    // Keep the native tab keyboard/navigation behavior, with a clearer selected state.
    internal sealed class ServiceTabs : TabControl {
        Font selectedFont;
        internal ServiceTabs() {
            DrawMode=TabDrawMode.OwnerDrawFixed;SizeMode=TabSizeMode.Fixed;
            ItemSize=new Size(180,34);Padding=new Point(14,7);
        }
        protected override void OnDrawItem(DrawItemEventArgs e) {
            if(e.Index<0||e.Index>=TabPages.Count)return;
            bool selected=e.Index==SelectedIndex;var bounds=GetTabRect(e.Index);bounds.Inflate(-2,-2);
            using(var fill=new SolidBrush(selected?Color.FromArgb(38,90,164):Color.FromArgb(234,239,246)))e.Graphics.FillRectangle(fill,bounds);
            using(var border=new Pen(selected?Color.FromArgb(38,90,164):Color.FromArgb(199,209,223)))e.Graphics.DrawRectangle(border,bounds.X,bounds.Y,bounds.Width-1,bounds.Height-1);
            if(selectedFont==null)selectedFont=new Font(Font,FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics,TabPages[e.Index].Text,selected?selectedFont:Font,bounds,selected?Color.White:Color.FromArgb(60,76,99),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            if(selected&&Focused){bounds.Inflate(-4,-4);ControlPaint.DrawFocusRectangle(e.Graphics,bounds,Color.White,Color.FromArgb(38,90,164));}
        }
        protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
        protected override void OnFontChanged(EventArgs e){if(selectedFont!=null){selectedFont.Dispose();selectedFont=null;}base.OnFontChanged(e);}
        protected override void Dispose(bool disposing){if(disposing&&selectedFont!=null)selectedFont.Dispose();base.Dispose(disposing);}
    }

    internal sealed class ServiceSort {
        internal string Column;
        internal bool Descending;
        internal bool IsMetric {get{return Column=="CpuText"||Column=="MemoryText";}}
        internal static bool Supports(string column){return column=="Number"||column=="Id"||column=="Name"||column=="Status"||column=="PortsText"||column=="ProcessText"||column=="CpuText"||column=="MemoryText"||column=="UptimeText";}
        internal void Toggle(string column){if(Column==column)Descending=!Descending;else{Column=column;Descending=IsMetric||Column=="UptimeText";}}
        static double? MinimumNumber(string text) {
            long smallest=Int64.MaxValue;
            foreach(string part in (text??"").Split(',')){long number;if(Int64.TryParse(part.Trim().Split('/')[0],out number)&&number<smallest)smallest=number;}
            return smallest==Int64.MaxValue?(double?)null:smallest;
        }
        double? Number(ServiceRow row) {
            if(Column=="Number")return row.Number;
            if(Column=="UptimeText")return row.UptimeSeconds.HasValue?(double?)row.UptimeSeconds.Value:null;
            if(Column=="CpuText")return row.Usage==null?null:row.Usage.CpuPercent;
            if(Column=="MemoryText")return row.Usage==null||!row.Usage.WorkingSetBytes.HasValue?(double?)null:row.Usage.WorkingSetBytes.Value;
            return MinimumNumber(Column=="PortsText"?row.PortsText:row.ProcessText);
        }
        internal ServiceRow[] Apply(IEnumerable<ServiceRow> source) {
            var rows=source.ToArray();if(Column==null)return rows;
            // Calculate numeric keys once. Never sort formatted CPU percentages or MiB/GiB text.
            var numbers=Column=="Name"||Column=="Id"||Column=="Status"?null:rows.ToDictionary(x=>x,x=>Number(x));
            Array.Sort(rows,(a,b)=>{
                int result;
                if(numbers!=null){var left=numbers[a];var right=numbers[b];
                    // Unknown readings and absent ports/PIDs stay at the end in both directions.
                    if(left.HasValue!=right.HasValue)return left.HasValue?-1:1;
                    result=left.HasValue?left.Value.CompareTo(right.Value):0;
                }else result=StringComparer.CurrentCultureIgnoreCase.Compare(Column=="Id"?a.Id:Column=="Status"?a.Status:a.Name,Column=="Id"?b.Id:Column=="Status"?b.Status:b.Name);
                if(result!=0)return Descending?-result:result;
                result=StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name);
                return result!=0?result:StringComparer.Ordinal.Compare(a.Key,b.Key);
            });
            return rows;
        }
    }
}
