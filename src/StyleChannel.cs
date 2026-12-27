// 分层模式的封闭样式接口。只接受本程序集产生的固定主题。没有脚本执行、读取页面、网络监听或调试命令转发接口。
using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Globalization;

namespace Huajing {
    internal sealed class StyleChannel {
        // 只反序列化必要的标识和响应结果，不收集窗口标题、页面内容或其他会话数据。
        // 数据成员由 .NET 反序列化器写入；故意不定义标题、文档节点或页面正文的字段。
#pragma warning disable 0649
        [DataContract] sealed class Page {
            [DataMember] public string targetId;
            [DataMember] public string type;
            // 消息到达时即归类，解析后不保留地址或参数。
            [DataMember(Name="url")] private string Address {get{return null;}set{Allowed=IsWorkspace(value);}}
            internal bool Allowed;
        }
        [DataContract] sealed class Return {
            [DataMember] public Page[] targetInfos;
            [DataMember] public string sessionId;
            [DataMember] public string styleSheetId;
            [DataMember] public Use[] ruleUsage;
        }
        // 只检查本次创建的样式表是否命中。只定义样式表编号和使用标志，不获取节点及其内容。
        [DataContract] sealed class Use {
            [DataMember] public string styleSheetId;
            [DataMember] public bool used;
        }
        [DataContract] sealed class ErrorCode {
            [DataMember] public int code;
        }
        [DataContract] sealed class Reply {
            [DataMember] public int id;
            [DataMember] public Return result;
            [DataMember] public ErrorCode error;
        }
#pragma warning restore 0649

        // 一个文档只使用一张检查器样式表，重新加载时按需替换。
        sealed class Sheet {
            public string Session, SheetId;
            public int Revision=-1;
            public bool Verified;
            public int Tries;
            public DateTime NextCheck;
        }
        readonly Dictionary<string,Sheet> sheets=new Dictionary<string,Sheet>();
        readonly Stream to,from;
        readonly object gate=new object();
        int seq,pending;
        Reply response;
        volatile bool disconnected;
        int generation,processed;
        internal bool RefreshNeeded {get{return Thread.VolatileRead(ref generation)!=processed;}}
        internal bool Broken { get {return disconnected;} }
        internal int LastError {get;private set;}
        internal string Phase {get;private set;}
        internal int Pages {get;private set;}
        internal int Matched {get;private set;}
        internal int Applied {get;private set;}
        internal bool Confirmed {get;private set;}

        internal StyleChannel(ThemeLaunch launch) {
            to=launch.Output; from=launch.Input;
            Phase="starting";
            var reader=new Thread(Receive){IsBackground=true,Name="花境样式回执"};
            reader.Start();
        }

        // 管道上的消息采用零结尾。只保留被请求的响应，主动事件按字节丢弃，不写入任何日志。
        void Receive() {
            try {
                byte[] buffer=new byte[16384];
                var serializer=new DataContractJsonSerializer(typeof(Reply));
                using (var message=new MemoryStream()) {
                    bool ignore=false;
                    for (;;) {
                        int count=from.Read(buffer,0,buffer.Length);
                        if (count==0) break;
                        int offset=0;
                        while(offset<count) {
                            int end=Array.IndexOf<byte>(buffer,0,offset,count-offset);
                            int stop=end<0?count:end;
                            if (message.Length+stop-offset>4*1024*1024) ignore=true;
                            if (!ignore) message.Write(buffer,offset,stop-offset);
                            offset=stop+1;
                            if (end<0) break;
                            byte[] b=message.GetBuffer();
                            // 只识别文档整体更新事件的名字。页面刷新时再绑定样式表，不获取页面结构。
                            if(!ignore && message.Length>=31 && b[2]==109 &&
                               Encoding.ASCII.GetString(b,0,(int)Math.Min(64,message.Length)).Contains("\"DOM.documentUpdated\""))
                                Interlocked.Increment(ref generation);
                            // Chromium 的命令响应以 id 开头，CSS 等主动事件以 method 开头。
                            if (!ignore && message.Length>=6 && b[0]==123 && b[1]==34 && b[2]==105 && b[3]==100) {
                                message.Position=0;
                                Reply r=null;
                                try {r=(Reply)serializer.ReadObject(message);} catch(SerializationException) {}
                                if (r!=null && r.id!=0) lock(gate) {
                                    if (pending==r.id) {response=r;Monitor.PulseAll(gate);}
                                }
                            }
                            Array.Clear(message.GetBuffer(),0,(int)message.Length);
                            message.SetLength(0);message.Position=0;ignore=false;
                        }
                    }
                }
            } catch (Exception) { /* 客户端退出或管道中断，不读取或打印外部错误正文。 */ }
            finally { lock(gate) {disconnected=true;Monitor.PulseAll(gate);} }
        }

        // 标识符只接受协议规定的常见 ID 字符，禁止将外部字符串拼接成任意请求。
        static bool Id(string s) {
            if (String.IsNullOrEmpty(s) || s.Length>160) return false;
            foreach(char c in s) if (!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c==':'||c=='-'||c=='_')) return false;
            return true;
        }
        static string Quote(string s) {
            return "\""+s.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r","\\r").Replace("\n","\\n").Replace("\t","\\t")+"\"";
        }

        // 不提供在页面中执行 JavaScript、获取 DOM 节点、截屏、读取账号或访问存储的能力。
        enum Step { List, Bind, EnableDocument, EnableStyles, NewSheet, Replace, Detach, StartCheck, EndCheck }
        Return Send(Step step,string sid,string token,string css) {
            if(disconnected || (sid!=null&&!Id(sid)) || (token!=null&&!Id(token))) return null;
            string name,data;
            switch(step) {
                case Step.List: name="Target.getTargets";data="{\"filter\":[{\"type\":\"page\"},{\"exclude\":true}]}";break;
                case Step.Bind: name="Target.attachToTarget";data="{\"flatten\":true,\"targetId\":"+Quote(token)+"}";break;
                case Step.EnableDocument: name="DOM.enable";data="{}";break;
                case Step.EnableStyles: name="CSS.enable";data="{}";break;
                case Step.NewSheet: name="CSS.createStyleSheet";data="{\"frameId\":"+Quote(token)+"}";break;
                case Step.Replace: name="CSS.setStyleSheetText";data="{\"styleSheetId\":"+Quote(token)+",\"text\":"+Quote(css)+"}";break;
                case Step.Detach: name="Target.detachFromTarget";data="{\"sessionId\":"+Quote(token)+"}";break;
                case Step.StartCheck: name="CSS.startRuleUsageTracking";data="{}";break;
                case Step.EndCheck: name="CSS.stopRuleUsageTracking";data="{}";break;
                default: throw new InvalidOperationException();
            }
            Phase=step.ToString();
            int id=++seq;
            string message="{\"id\":"+id.ToString(CultureInfo.InvariantCulture)+",\"method\":\""+name+"\",\"params\":"+data+
                (sid==null?"":",\"sessionId\":"+Quote(sid))+"}\0";
            var bytes=Encoding.UTF8.GetBytes(message);
            lock(gate) {pending=id;response=null;}
            to.Write(bytes,0,bytes.Length); to.Flush();
            lock(gate) {
                if(response==null && !disconnected) Monitor.Wait(gate,4000);
                pending=0;
                LastError=response==null ? -1 : response.error==null ? 0 : response.error.code;
                return LastError==0?response.result:null;
            }
        }

        // 仅给此子进程内 app://-/ 的本地桌面工作页面上色，明确排除登录、第三方网页、网页预览、附件与预热页面。
        internal static bool IsWorkspace(string url) {
            if (String.IsNullOrEmpty(url) || !url.StartsWith("app://-/",StringComparison.OrdinalIgnoreCase)) return false;
            int end=url.IndexOfAny(new[]{'?','#'});
            string path=end<0?url:url.Substring(0,end);
            return path=="app://-/" || path=="app://-/index.html" || path.StartsWith("app://-/thread/",StringComparison.Ordinal)
                || path.StartsWith("app://-/local/",StringComparison.Ordinal) || path=="app://-/new"
                || path.StartsWith("app://-/chat/",StringComparison.Ordinal);
        }

        // 主题生效检查只在文档变更或用户重新应用后短暂运行，不持续追踪。没有回执就不宣称生效。
        internal bool VerifyStyle() {
            Confirmed=false;
            foreach(var link in sheets.Values) {
                if(link.Verified) { Confirmed=true; continue; }
                if(!Id(link.SheetId)||link.Revision<0||link.Tries>=5||DateTime.UtcNow<link.NextCheck)continue;
                link.Tries++;
                link.NextCheck=DateTime.UtcNow.AddSeconds(link.Tries*3);
                if(Send(Step.StartCheck,link.Session,null,null)==null) continue;
                Return stats=null;
                try {Thread.Sleep(210);}
                finally {stats=Send(Step.EndCheck,link.Session,null,null);}
                if(stats==null||stats.ruleUsage==null)continue;
                foreach(var flag in stats.ruleUsage) {
                    if(flag.used && flag.styleSheetId==link.SheetId) {link.Verified=true;Confirmed=true;break;}
                }
                stats.ruleUsage=null;
            }
            return Confirmed;
        }

        // 在启动、新窗口或用户更换壁纸时工作，既不轮询页面内容也不导出样式表。
        internal int Update(string css,int revision) {
            Applied=0;Matched=0;Confirmed=false;
            bool reload=RefreshNeeded;
            processed=Thread.VolatileRead(ref generation);
            Return list=Send(Step.List,null,null,null);
            if (list==null || list.targetInfos==null) return 0;
            Pages=list.targetInfos.Length;
            HashSet<string> active=new HashSet<string>();
            foreach(Page page in list.targetInfos) {
                if(page.type!="page" || !Id(page.targetId) || !page.Allowed) continue;
                string key=page.targetId;
                active.Add(key);Matched++;
                Sheet link;
                if (!sheets.TryGetValue(key,out link)) {
                    if(String.IsNullOrEmpty(css)) continue;
                    var bind=Send(Step.Bind,null,key,null);
                    if(bind==null||!Id(bind.sessionId))continue;
                    link=new Sheet{Session=bind.sessionId};sheets.Add(key,link);
                }
                // 仅启用 CSS 所需的协议域，不请求文档树，不索取任何文字节点。
                if(reload) link.Revision=-1;
                if(!Id(link.SheetId)) {
                    if(Send(Step.EnableDocument,link.Session,null,null)==null || Send(Step.EnableStyles,link.Session,null,null)==null) {
                        Drop(key); continue;
                    }
                    var created=Send(Step.NewSheet,link.Session,key,null);
                    if (created==null||!Id(created.styleSheetId)) continue;
                    link.SheetId=created.styleSheetId;
                }
                if(link.Revision!=revision) {
                    link.Verified=false;link.Tries=0;link.NextCheck=DateTime.UtcNow.AddMilliseconds(650);
                    if(Send(Step.Replace,link.Session,link.SheetId,css)==null) {
                        // 重载后旧样式表 ID 已失效，当场为新文档重新建表。禁用时则只清理。
                        link.SheetId=null;link.Revision=-1;
                        if (String.IsNullOrEmpty(css)) continue;
                        var fresh=Send(Step.NewSheet,link.Session,key,null);
                        if (fresh==null||!Id(fresh.styleSheetId)) { Drop(key); continue; }
                        link.SheetId=fresh.styleSheetId;
                        if (Send(Step.Replace,link.Session,link.SheetId,css)==null) continue;
                    }
                    link.Revision=revision;
                }
                if(link.Verified) Confirmed=true;
                Applied++;
            }
            foreach (string key in new List<string>(sheets.Keys)) if(!active.Contains(key)) Drop(key);
            return Applied;
        }
        // 清空并解绑，管道继续由专属进程持有，避免用户退出花境时触发官方客户端退出。
        internal void Restore() {
            foreach(string key in new List<string>(sheets.Keys)) {
                var s=sheets[key];
                if (!disconnected && Id(s.SheetId)) Send(Step.Replace,s.Session,s.SheetId,"");
                Drop(key);
            }
            Applied=0;Confirmed=false;
        }
        // 退出样式时清空本进程创建的样式表，不影响页面自身样式或其他程序。
        void Drop(string key) {
            var link=sheets[key];sheets.Remove(key);
            if(!disconnected)Send(Step.Detach,null,link.Session,null);
        }
    }
}
