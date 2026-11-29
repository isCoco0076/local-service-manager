using System;

namespace LocalServiceManager {
    internal static class ServiceClassification {
        internal const string Business="business",Tool="tool",Other="other",Auto="auto";
        internal static bool Manual(string value){return value==Business||value==Tool;}
        internal static string Automatic(bool tool,string kind){return tool?Tool:kind=="监听程序"?Other:Business;}
        internal static string Effective(DiscoveredService item){return Manual(item.ManualCategory)?item.ManualCategory:String.IsNullOrEmpty(item.AutomaticCategory)?Automatic(item.ToolProcess,item.Kind):item.AutomaticCategory;}
        internal static string Label(string category){return category==Tool?"工具进程":category==Other?"其他监听程序":"业务服务";}
        internal static string Summary(DiscoveredService item){return Label(Effective(item))+" · "+(Manual(item.ManualCategory)?"手动":"自动");}
        internal static string Reason(DiscoveredService item){
            string evidence=String.IsNullOrEmpty(item.ClassificationEvidence)?"旧记录没有具体命中依据；服务再次运行后会补充。":item.ClassificationEvidence;
            if(!Manual(item.ManualCategory))return evidence;
            string automatic=String.IsNullOrEmpty(item.AutomaticCategory)?Automatic(item.ToolProcess,item.Kind):item.AutomaticCategory;
            return "已手动指定为"+Label(item.ManualCategory)+"，后续扫描优先沿用此设置。\r\n自动判断："+Label(automatic)+"；"+evidence;
        }
        internal static void Apply(DiscoveredService item,DiscoveredRecord record){
            if(String.IsNullOrEmpty(item.AutomaticCategory))item.AutomaticCategory=Automatic(item.ToolProcess,item.Kind);
            item.ManualCategory=Manual(record.ManualCategory)?record.ManualCategory:null;
            item.ClassifiedAt=record.ClassifiedAt;
            item.ToolProcess=Effective(item)==Tool;
            // Classification can restrict a business process, but cannot bypass process ownership/protection checks.
            if(item.ToolProcess&&item.CanStop){item.CanStop=false;item.Restriction="已手动归为工具进程，仅查看；可在“修改分类”中调整。";}
        }
    }
}
