// 仅保存花境自己的偏好。配置损坏时使用默认值，不读取或更改聊天记录。
using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Huajing
{
    [DataContract]
    internal sealed class Options
    {
        // 启用时壁纸跟随 Codex 窗口，画面四周保留花枝，文字区域减少约三分之二的叠加强度。
        [DataMember] public int Index = 0;
        [DataMember] public bool Enabled = true;
        [DataMember] public int Strength = 29;
        [DataMember] public int Blur = 0;
        [DataMember] public int Focus = 68;
        [DataMember] public bool Night = false;
        [DataMember] public string Custom = "";
        [DataMember] public bool Serif = false;
        // 两种模式分别保存浓度和阅读区淡化。旧版值只归入普通模式，避免退出清晰模式时把界面遮住。
        [DataMember] public bool Clear = false;
        [DataMember] public int ClearStrength = 100;
        [DataMember] public int ClearFocus = 0;
        // 旧版没有此字段，首次升级时默认采用增强档。0 为原样，1 为增强，2 为更强。
        [DataMember] public int TextContrast = 1;
        // 单独的分层偏好文件保存背景、衬底和取景。不会覆盖旧版的任何一组参数。
        [DataMember] public bool Dark = true;
        [DataMember] public int Anchor = 50;
        // 两个启动模式各自保存整窗优化开关。旧配置里的边栏宽度不参与绘制。
        [DataMember] public bool ScrollFirst = true;
        // 动态模式只作用于普通窗口，不覆盖性能模式的“全幅优化”偏好。旧配置默认沿用原有静态壁纸。
        [DataMember] public bool Motion = false;
        [DataMember] public bool FastAdapter = true;
        [DataMember] public int MotionStyle = 0;
        [DataMember] public int MotionLevel = 76;
        [DataMember] public int MotionRate = 15;
        internal MotionProfile Animation(double aspect,bool dark) {
            return new MotionProfile{Enabled=Motion,Fast=FastAdapter,Dark=dark,Picture=Index,Style=MotionStyle,
                Amount=MotionLevel,Rate=MotionRate,Aspect=aspect};
        }
        // 分层版只画静态壁纸，Blur 仅用于独立的普通叠加配置。
        public static Options NewLayer() {
            return new Options { Index=Art.Landscapes, Strength=94, Focus=78, Blur=0, Dark=true, Anchor=50, Clear=false };
        }
        public static string LayerPath(string settings) {
            return Path.Combine(Path.GetDirectoryName(settings), Path.GetFileNameWithoutExtension(settings)+"-layers.json");
        }
        [OnDeserializing]
        private void SetMissingDefaults(StreamingContext context) {
            TextContrast=1; Anchor=50; Dark=true; ScrollFirst=true;
            FastAdapter=true;MotionLevel=76;MotionRate=15;
        }
        public int Level {
            get { return Clear ? ClearStrength : Strength; }
            set { if (Clear) ClearStrength=value; else Strength=value; }
        }
        public int Fade {
            get { return Clear ? ClearFocus : Focus; }
            set { if (Clear) ClearFocus=value; else Focus=value; }
        }

        // 只将图像路径保存在本机，不复制照片。测试程序使用独立目录。
        public static string SettingsPath {
            get {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    "HuajingCodex", "settings.json");
            }
        }

        // 浓度按实际百分比读取，旧版 1 至 45 的数值原样保留，新上限为 100。
        public static Options Load(string file, bool layered=false)
        {
            var fallback=layered?NewLayer():new Options();
            try {
                if (!File.Exists(file) || new FileInfo(file).Length > 32768) return fallback;
                using (var input = File.OpenRead(file)) {
                    var obj = (Options)new DataContractJsonSerializer(typeof(Options)).ReadObject(input);
                    if (obj == null || obj.Strength < 1 || obj.Strength > 100 ||
                        obj.Blur < 0 || obj.Blur > 24 || obj.Focus < 0 || obj.Focus > 100 ||
                        obj.Index < 0 || obj.Index >= Art.Count) return fallback;
                    if (layered) {
                        obj.Clear=false;obj.Blur=0;obj.Motion=false;
                        obj.Focus=Math.Max(60,Math.Min(96,obj.Focus));
                        obj.Anchor=Math.Max(0,Math.Min(100,obj.Anchor));
                    }
                    if (obj.Custom == null) obj.Custom = "";
                    // 老版本没有清晰强度字段，反序列化的空值会变成 0。
                    if (obj.ClearStrength<1 || obj.ClearStrength>100) obj.ClearStrength=100;
                    if (obj.ClearFocus<0 || obj.ClearFocus>100) obj.ClearFocus=0;
                    if (obj.TextContrast<0 || obj.TextContrast>2) obj.TextContrast=1;
                    if (obj.MotionStyle<0||obj.MotionStyle>3)obj.MotionStyle=0;
                    if (obj.MotionLevel<1||obj.MotionLevel>100)obj.MotionLevel=76;
                    if (obj.MotionRate!=15&&obj.MotionRate!=24&&obj.MotionRate!=30)obj.MotionRate=15;
                    return obj;
                }
            } catch (Exception) { return fallback; }
        }

        // 在同一文件夹写入临时文件后原子替换，保存失败时保留上一个可用版本。
        public bool Save(string file)
        {
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    new DataContractJsonSerializer(typeof(Options)).WriteObject(output, this);
                    output.Flush(true);
                }
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
                return true;
            } catch (Exception) {
                // 只清理本次创建的临时文件，异常时仍可继续使用当次设置。
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) {} catch (UnauthorizedAccessException) {}
                return false;
            }
        }

        // 本地时间 22 点至次日 7 点。使用实际系统时间，能响应时区和休眠变化。
        public bool NightAt(DateTime time) { return Night && (time.Hour >= 22 || time.Hour < 7); }
    }
}
