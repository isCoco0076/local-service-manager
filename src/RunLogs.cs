using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalServiceManager {
    internal static class RunLogs {
        const int TailLimit=65536;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static readonly Encoding Chinese=Encoding.GetEncoding(54936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        static readonly Regex Ansi=new Regex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\))",RegexOptions.Compiled);
        static readonly Regex Timestamp=new Regex(@"^(?<prefix>(?:\[(?:INFO|WARN|ERROR|DEBUG|TRACE)\]\s*)?(?:Finished at:\s*)?)(?<time>\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:[.,]\d{1,7})?(?:Z|[+-]\d{2}:\d{2})?)(?=\s|$)",RegexOptions.Compiled|RegexOptions.CultureInvariant);
        internal static string ManagerFile(string id){Paths.CheckId(id);return Path.Combine(Paths.Logs,id+".manager.log");}
        internal static string DisplayTime(string text){DateTimeOffset value;return DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.None,out value)?value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture):"尚未启动";}
        internal static void Begin(string id) {
            Paths.CheckId(id);
            using(var guard=new OperationLock("logs-"+id))foreach(string path in new[]{Paths.LogFile(id),ManagerFile(id)}) {
                // Called only by the new, exclusively owned supervisor, before the child exists.
                using(var file=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.Read)){}
                for(int i=1;i<=5;i++){string archive=path+"."+i;if(File.Exists(archive))File.Delete(archive);}
            }
        }
        internal static void Append(string id,string message) {
            using(var guard=new OperationLock("logs-"+id))
                File.AppendAllText(ManagerFile(id),DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture)+" "+message+Environment.NewLine,new UTF8Encoding(false));
        }
        static string DecodeLine(Encoding encoding,byte[] data,int offset,int count,bool complete) {
            var decoder=encoding.GetDecoder();var chars=new char[encoding.GetMaxCharCount(count)];int used,characters;bool finished;
            decoder.Convert(data,offset,count,chars,0,chars.Length,complete,out used,out characters,out finished);
            return new String(chars,0,characters);
        }
        internal static string Decode(byte[] data,Encoding bomEncoding=null) {
            if(bomEncoding!=null)return DecodeLine(bomEncoding,data,0,data.Length,false).TrimStart('\uFEFF');
            var result=new StringBuilder();int start=0;
            for(int i=0;i<=data.Length;i++) {
                if(i<data.Length&&data[i]!=10)continue;int length=i-start;bool complete=i<data.Length;
                string line;
                try{line=DecodeLine(Utf8,data,start,length,complete);}
                catch(DecoderFallbackException){try{line=DecodeLine(Chinese,data,start,length,complete);}catch(DecoderFallbackException){line=Encoding.Default.GetString(data,start,length);}}
                result.Append(line);if(complete)result.Append('\n');start=i+1;
            }
            return result.ToString().TrimStart('\uFEFF');
        }
        internal static string Tail(string path) {
            if(!File.Exists(path))return "";
            try {
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    long length=file.Length;if(length==0)return "";
                    var head=new byte[3];int readHead=file.Read(head,0,head.Length);
                    bool utf16=readHead>=2&&((head[0]==255&&head[1]==254)||(head[0]==254&&head[1]==255));bool bigEndian=utf16&&head[0]==254;
                    // UTF-8 BOM files may still contain GBK lines appended by an older run.
                    Encoding bom=utf16?(bigEndian?new UnicodeEncoding(true,true,true):new UnicodeEncoding(false,true,true)):null;
                    long offset=Math.Max(0,length-TailLimit);if(utf16)offset-=offset%2;
                    file.Position=offset;var bytes=new byte[(int)(length-offset)];int count=0,n;
                    while(count<bytes.Length&&(n=file.Read(bytes,count,bytes.Length-count))>0)count+=n;
                    if(count!=bytes.Length)Array.Resize(ref bytes,count);
                    if(offset>0) {
                        // Discard the first partial line in bytes, before decoding a split character.
                        int skip=-1;
                        if(utf16){for(int i=0;i+1<bytes.Length;i+=2)if(bytes[i]==(bigEndian?0:10)&&bytes[i+1]==(bigEndian?10:0)){skip=i+2;break;}}
                        else {int end=Array.IndexOf(bytes,(byte)10);if(end>=0)skip=end+1;}
                        if(skip<0)return "日志末行超过 64 KB，请从日志目录查看本次完整输出。";
                        bytes=bytes.Skip(skip).ToArray();
                    }
                    return Decode(bytes,bom);
                }
            }catch(FileNotFoundException){return "";}
        }
        static bool ReadTime(string line,out Match match,out DateTimeOffset value) {
            match=Timestamp.Match(line);value=default(DateTimeOffset);
            return match.Success&&DateTimeOffset.TryParse(match.Groups["time"].Value.Replace(',','.'),CultureInfo.InvariantCulture,DateTimeStyles.None,out value);
        }
        internal static string Present(string raw,string startedAt,bool currentRun) {
            string clean=Ansi.Replace(raw??"","").Replace("\r\n","\n").Replace('\r','\n').Replace("\0","");
            DateTimeOffset started;bool knownStart=DateTimeOffset.TryParse(startedAt,CultureInfo.InvariantCulture,DateTimeStyles.None,out started);
            bool include=currentRun;var result=new StringBuilder();
            foreach(string line in clean.Split('\n')) {
                Match match;DateTimeOffset time;bool dated=ReadTime(line,out match,out time);
                // Legacy appended files have no byte boundary: only expose lines whose run can
                // be established from a timestamp, and their following undated continuation lines.
                if(!currentRun&&dated)include=knownStart&&time>=started;
                if(!include)continue;
                string shown=dated?match.Groups["prefix"].Value+time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture)+line.Substring(match.Length):line;
                result.AppendLine(shown);
            }
            return result.ToString().TrimEnd('\r','\n');
        }
        internal static string View(string id,RunState state) {
            string output=Present(Tail(Paths.LogFile(id)),state.StartedAt,state.LogsCurrentRun);
            string manager=Present(Tail(ManagerFile(id)),state.StartedAt,state.LogsCurrentRun);
            var latest=Paths.Last(id);
            if(latest.StartedAt!=state.StartedAt||latest.LogsCurrentRun!=state.LogsCurrentRun)return "正在切换到新一次运行的日志，请刷新。";
            string note=state.LogsCurrentRun||String.IsNullOrEmpty(state.StartedAt)?"":"旧版日志未记录启动边界，仅展示可按时间确认属于本次运行的片段。\r\n";
            return "本次启动："+DisplayTime(state.StartedAt)+"\r\n"+note+"\r\n【服务输出 · 本次最近 64 KB】\r\n"+(output.Length>0?output:"暂无本次服务输出。")+"\r\n\r\n【管理日志 · 本次最近 64 KB】\r\n"+(manager.Length>0?manager:"暂无本次管理日志。");
        }
    }
}
