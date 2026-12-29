// 只用程序内嵌样式、编码过的 JPG 和经过限制的数字生成主题。从不执行导入代码。
using System;
using System.IO;
using System.Text;
using System.Globalization;
namespace Huajing {
    internal sealed class LayerTheme {
        // 实机样式和独立面板使用相同色板，预览不取样任何应用窗口。
        internal sealed class Controls {
            internal readonly string Ink,Soft,Control,Hover,Muted,Selection,Action,ActionHover,Reverse;
            // 两种指示器用不同强调色，实色小圆底保证进度不会被任意明暗的壁纸冲淡。
            internal readonly string RingBase,RingTrack,ContextArc,LimitArc,LimitLow,ReserveArc;
            internal Controls(bool dark) {
                Ink=dark?"#f4f8ff":"#0c1928";
                Soft=dark?"#d0dff0":"#304760";
                Control=dark?"#162b43":"#edf4fb";
                Hover=dark?"#284966":"#d1e7f5";
                Muted=dark?"#a7bad0":"#52647a";
                Selection=dark?"#78ead6":"#084b92";
                Action=dark?"#a1e7df":"#075b62";
                ActionHover=dark?"#caf9ee":"#06454d";
                Reverse=dark?"#071e30":"#ffffff";
                RingBase=dark?"#071a2b":"#f6fbff";
                RingTrack=dark?"#506b86":"#8492a6";
                ContextArc=dark?"#73f9da":"#004836";
                LimitArc=dark?"#9ae4ff":"#003c74";
                LimitLow=dark?"#ffada9":"#800d22";
                ReserveArc=dark?"#ffdd89":"#603600";
            }
        }
        readonly string template;
        string encoded;
        int lastProtection=-1;
        int lastShade=-1;
        bool lastDark;
        int last=-1;
        string lastPath;
        long localWriteTime,localBytes;
        public LayerTheme() {
            using(var s=typeof(LayerTheme).Assembly.GetManifestResourceStream("Workspace.css"))
            using(var r=new StreamReader(s,Encoding.UTF8)) template=r.ReadToEnd();
        }

        // 浅深主题均保障正文与代码的最小底色浓度。亮度仅改变壁纸上方的遮罩，不改变正文透明度。
        internal static double Shade(Options o, bool night) {
            return Math.Min(.96,(o.Dark?.05:.13)+.83*(1-Math.Min(100,Math.Max(1,o.Strength))*.01)+(night?.15:0));
        }
        internal static double Paper(Options o) {return Math.Max(.60,Math.Min(.96,o.Focus*.01));}
        internal static double Input(Options o) {return Math.Min(.96,Math.Max(.64,Paper(o)-.08));}
        internal static double Rail(Options o) {return Math.Min(.91,Math.Max(.58,Paper(o)-.11));}
        internal static double Editor(Options o) {return Math.Min(.985,Math.Max(.88,Paper(o)+.12));}
        static string Number(double n) {return n.ToString("0.###",CultureInfo.InvariantCulture);}

        // 主图片只有一份。全幅加速模式将阅读明暗合进 JPEG，取景与滚动都复用它。
        void Prepare(Options o,bool force,int shade) {
            bool local=o.Index==Art.Local;
            int protection=o.ScrollFirst?Math.Max(60,Math.Min(96,o.Focus)):0;
            bool reload=lastProtection!=protection || lastShade!=shade || lastDark!=o.Dark || last!=o.Index || (local && o.Custom!=lastPath) || String.IsNullOrEmpty(encoded);
            long timestamp=localWriteTime,bytes=localBytes;
            if(local && (force||reload)) {
                Art.FileStamp(o.Custom,out timestamp,out bytes);
                reload|=timestamp!=localWriteTime || bytes!=localBytes;
            }
            if(!reload && (local || !force))return;
            using(var image=new Art(o.Index,o.Custom)) {
                encoded=image.BackgroundData(shade,o.Dark,protection);
                lastProtection=protection;
                lastShade=shade;lastDark=o.Dark;
                last=o.Index;lastPath=o.Custom;localWriteTime=timestamp;localBytes=bytes;
            }
        }

        // 图片和配色完全来自本地，模板不含用户路径或脚本。
        public string Style(Options o,bool night,bool force) {
            if (!o.Enabled) return "";
            Prepare(o,force,(int)Math.Round(255*Shade(o,night)));
            bool d=o.Dark;
            // 加速时让文字直接显示在处理好的静态图上，保留输入框和代码的阅读底色。
            bool fast=o.ScrollFirst;
            string paper=fast?"transparent":"rgba(var(--hj-ground),"+Number(Paper(o))+")";
            string editor=fast?(d?"#060f1d":"#fafcff"):"rgba("+(d?"6,15,29":"250,252,255")+","+Number(Editor(o))+")";
            string input=fast?(d?"#132438":"#f5f9fc"):"rgba(var(--hj-ground),"+Number(Input(o))+")";
            var c=new Controls(d);
            string css=template
                .Replace("@@MODE@@",d?"dark":"light")
                .Replace("@@BASE@@",d?"10,20,36":"240,246,251")
                .Replace("@@SECONDARY@@",d?"#17273d":"#e8f0f7")
                .Replace("@@ELEVATED@@",d?"#1c2a40":"#fcfeff")
                .Replace("@@INK@@",c.Ink)
                .Replace("@@SOFT@@",c.Soft)
                // 项目栏、拖选高亮和文件操作各有完整色对，避免混用宿主的浅色按钮底和花境的亮字。
                .Replace("@@CONTROL@@",c.Control)
                .Replace("@@HOVER@@",c.Hover)
                .Replace("@@MUTED@@",c.Muted)
                .Replace("@@SELECT@@",c.Selection)
                .Replace("@@ACTION@@",c.Action)
                .Replace("@@ACTIONHOVER@@",c.ActionHover)
                .Replace("@@REVERSE@@",c.Reverse)
                // 仅传入配色。用量、剩余额度和低额度状态均由客户端本身维护。
                .Replace("@@RING_BASE@@",c.RingBase)
                .Replace("@@RING_TRACK@@",c.RingTrack)
                .Replace("@@CONTEXT_ARC@@",c.ContextArc)
                .Replace("@@LIMIT_ARC@@",c.LimitArc)
                .Replace("@@LIMIT_LOW@@",c.LimitLow)
                .Replace("@@RESERVE_ARC@@",c.ReserveArc)
                .Replace("@@EDGE@@",d?"rgba(211,230,255,.22)":"rgba(19,46,74,.19)")
                .Replace("@@LINK@@",d?"#a9e9fe":"#005782")
                .Replace("@@USER@@",fast?(d?"#29445f":"#d4e9f8"):(d?"rgba(41,68,95,.88)":"rgba(212,233,248,.96)"))
                .Replace("@@KEYWORD@@",d?"#b8d9ff":"#254c9a")
                .Replace("@@STRING@@",d?"#9af3d3":"#09654f")
                .Replace("@@NUMBER@@",d?"#ffdaa2":"#823808")
                .Replace("@@POS@@",Number(Math.Max(0,Math.Min(100,o.Anchor))))
                .Replace("@@SIDE@@",Number(fast?.18:Rail(o))).Replace("@@COMPOSER@@",input)
                .Replace("@@READ@@",paper).Replace("@@EDITOR@@",editor)
                .Replace("@@TOP@@",Number(fast?.22:Math.Max(.53,Paper(o)-.23)));
            // 最后一次性填入唯一的 JPEG 以避免复制大字符串。
            if(css.Replace("@@IMAGE@@","").Contains("@@"))throw new InvalidDataException("样式参数未填入。");
            return css.Replace("@@IMAGE@@",encoded);
        }
    }
}
