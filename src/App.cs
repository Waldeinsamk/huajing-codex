// 花境主程序。以单实例运行，收到第二次启动信号时只展开原有设置窗口。
using System;
using System.IO;
using System.Reflection;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using WpfImage = System.Windows.Controls.Image;
using GdiFormat = System.Drawing.Imaging.PixelFormat;

[assembly: AssemblyTitle("花境 · Codex 壁纸")]
[assembly: AssemblyProduct("花境")]
[assembly: AssemblyDescription("Windows 本地壁纸伴侣")]
[assembly: AssemblyVersion("2.9.1.0")]

namespace Huajing
{
    internal sealed partial class Panel : IDisposable
    {
        // 信号仅限当前 Windows 登录会话，无网络服务、后台指令或内容传输。
        const string Prefix = @"Local\Huajing.Codex.v1.";
        const string PanelVersion = Prefix + "Panel291";
        readonly EventWaitHandle reopen, rendered;
        EventWaitHandle accelerated;
        bool seenGpu;
        readonly Overlay layer = new Overlay();
        // 每个启动方式单独记忆。切换面板不影响普通版正在显示的图片。
        readonly Options classic, layered;
        Options opt { get { return editingLayer ? layered : classic; } }
        readonly Window host;
        readonly string savePath;
        // 馆藏复制图单独分组，避免把首版的原创杏花与梵高的同题作品混在一起。
        readonly string[] names = { "杏花初绽", "水墨山河", "深空星云", "青绿千里", "本地图片",
            "盛开的杏花", "星月夜", "麦田与丝柏", "鸢尾花", "罗讷河上的星夜",
            "极光雪山", "晨曦冰川", "静夜冰湖", "日照金山" };
        readonly string[] credits = { "1890 · 梵高博物馆", "1889 · 纽约现代艺术博物馆", "1889 · 大都会艺术博物馆",
            "1890 · 大都会艺术博物馆", "1888 · 奥赛博物馆" };
        readonly Button[] tiles = new Button[Art.Count];
        readonly Border[] photos = new Border[Art.Count];
        readonly DispatcherTimer clock = new DispatcherTimer(DispatcherPriority.Background);
        readonly DispatcherTimer repaint = new DispatcherTimer(DispatcherPriority.Background);
        readonly DispatcherTimer autosave = new DispatcherTimer(DispatcherPriority.Background);
        readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        Drawing.Icon icon;
        Art oldArt,themeArt;
        Art art {get {return editingLayer?themeArt:oldArt;} set {if(editingLayer)themeArt=value;else oldArt=value;}}
        int revision, mode, lastMode;
        bool night, quitting, pending, starting = true, saveError, seen, disposed, hostDark;
        string warning = "", lastStatus = "";

        // 将设置、镜像窗口和托盘的生命周期放在同一 STA 线程上，避免资源竞争。
        [STAThread]
        public static int Main(string[] args)
        {
            try {
                // 只有花境主动新建的分层会话才会经过专用后台入口。普通启动保持 1.5 的机制。
                if (args.Length==1 && args[0]=="--theme-service") return LayerSession.Serve();
                // 兼容旧快捷方式，但旧参数也只请求换图。这里绝不启动或切换 Codex。
                bool wantNext=Array.IndexOf(args,"--next")>=0 || Array.IndexOf(args,"--layered")>=0;
                bool first;
                using (var next=new Semaphore(0,32,Prefix+"NextPicture"))
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + "Show", out first)) {
                    bool silent = Array.IndexOf(args, "--tray") >= 0;
                    if (!first) {
                        if (wantNext) {
                            try {next.Release();} catch (SemaphoreFullException) {}
                        } else if (!silent) {
                            // 老面板一直收在托盘时，明确说明换版方式，避免用户误以为重新打开就已更新。
                            EventWaitHandle current;
                            if (EventWaitHandle.TryOpenExisting(PanelVersion,out current)) {
                                using(current) signal.Set();
                            } else {
                                MessageBox.Show("旧版花境还在运行。普通壁纸请退出旧版花境，再打开花境 2.9.1。透明分层请先保存工作并完全退出 Codex，再退出旧花境，从新版点「透明启动」。\n\n本次操作不会关闭你的对话，也不会自动重启。","花境 2.9.1 · 等待切换版本",MessageBoxButton.OK,MessageBoxImage.Information);
                            }
                        }
                        return 0;
                    }
                    using (var version = new EventWaitHandle(true,EventResetMode.ManualReset,PanelVersion))
                    using (var applied = new EventWaitHandle(false, EventResetMode.ManualReset, Prefix + "Painted")) {
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        using (var ui = new Panel(signal, applied, Options.SettingsPath)) {
                            app.MainWindow = ui.host;
                            ui.nextRequested=next;
                            ui.Start(silent||wantNext);
                            if (wantNext) ui.Cycle(1);
                            return app.Run();
                        }
                    }
                }
            }
            catch (Exception e) {
                // 错误时显示可读信息，进程退出后叠加层由系统自动销毁。
                MessageBox.Show("花境无法启动或已停止。\n" + e.GetBaseException().Message, "花境", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }

        // 读取嵌入的前端。面板尺寸随屏幕工作区等比缩小，不遮挡小屏上的操作入口。
        internal Panel(EventWaitHandle signal, EventWaitHandle applied, string path)
        {
            savePath = path;
            reopen = signal;
            rendered = applied;
            classic=Options.Load(path);
            // 新安装先展示原生外观，用户选择后才加壁纸。已有设置继续沿用，快捷换图仍可直接启用。
            if(!File.Exists(path))classic.Enabled=false;
            layered=Options.Load(Options.LayerPath(path),true);
            using (var file = typeof(Panel).Assembly.GetManifestResourceStream("Panel.xaml"))
                host = (Window)XamlReader.Load(file);
            double k = Math.Min(1, Math.Min(SystemParameters.WorkArea.Width/932, SystemParameters.WorkArea.Height/678));
            host.Width = 932 * k; host.Height = 678 * k;
            using (var stream = typeof(Panel).Assembly.GetManifestResourceStream("Flower.ico")) {
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                host.Icon = decoder.Frames[decoder.Frames.Count-1];
                Find<WpfImage>("Logo").Source = host.Icon;
            }
            // 内置图与自定义图采用同一套渲染逻辑。原文件丢失时回到第一张内置壁纸。
            hostDark=Palette.IsDark();
            mode = lastMode = hostDark ? 1 : 0;
            night = opt.NightAt(DateTime.Now);
            try { art = new Art(opt.Index, opt.Custom); }
            catch (Exception) {
                opt.Index = 0; opt.Custom = "";
                art = new Art(0, "");
                warning = "本地图片不可用，已切回杏花。";
            }
            try {themeArt=new Art(layered.Index,layered.Custom);}
            catch (Exception) {
                layered.Index=Art.Landscapes; layered.Custom="";
                themeArt=new Art(Art.Landscapes,"");
            }
            BuildLibrary();
            BindControls();
            BindStudio();
            BindMotion();
            SetupTimers();
            ValuesToUI();
            starting = false;
            RefreshLabels();
            Preview();
        }

        // 按名称访问已在 XAML 中声明的控件。测试只需验证本窗口，无需操纵 Codex。
        internal T Find<T>(string name) where T : class {
            var result = host.FindName(name) as T;
            if(result==null&&launcher!=null)result=launcher.FindName(name) as T;
            if (result == null) throw new InvalidDataException("缺少界面元素 " + name);
            return result;
        }
        static Brush Paint(string hex) {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze(); return b;
        }

        // 将预乘像素复制为独立的 WPF 图片，缩略图不持有 GDI 对象和外部文件。
        static BitmapSource Image(Art item, int w, int h, int strength, int blur, int focus, bool dim, bool clear=false, bool dark=false, int contrast=0,int anchor=50,bool background=false,bool adaptive=false,int protection=0)
        {
            using (var bitmap = clear ? Clarity.Render(item,w,h,strength,blur,focus,dim,dark,contrast,adaptive) :
                    item.Render(w,h,strength,blur,focus,dim,anchor,background)) {
                if(protection>0)Art.ReadingTone(bitmap,dark,protection);
                var data = bitmap.LockBits(new Drawing.Rectangle(0,0,w,h),Drawing.Imaging.ImageLockMode.ReadOnly,GdiFormat.Format32bppPArgb);
                try {
                    var src = BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,data.Scan0,data.Stride*h,data.Stride);
                    src.Freeze();
                    return src;
                } finally { bitmap.UnlockBits(data); }
            }
        }

        // 三组壁纸独立显示，雪山和精选共享本地图片入口。
        void BuildLibrary()
        {
            for (int i=0; i<Art.Count; i++) {
                var grid = Find<Grid>(i<Art.Collection?"Thumbs":i<Art.Landscapes?"Paintings":"Mountains");
                int n = i;
                var stack = new StackPanel();
                var frame = new Border { CornerRadius=new CornerRadius(7), Width=88, Height=51, Background=Paint("#E9EFEB") };
                stack.Children.Add(frame);
                var label = new TextBlock { Text=i==9?"罗讷河星夜":names[i], FontFamily=new FontFamily("SimSun"), FontSize=14,
                                            HorizontalAlignment=HorizontalAlignment.Center, Margin=new Thickness(0,7,0,0) };
                stack.Children.Add(label);
                var btn = new Button { Content=stack, Width=96, Padding=new Thickness(2,3,2,4),
                    BorderThickness=new Thickness(2), Margin=new Thickness((i%Art.Collection)*105,0,0,0),
                    HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Top };
                System.Windows.Automation.AutomationProperties.SetName(btn, names[i]);
                if (i>=Art.Collection && i<Art.Landscapes) btn.ToolTip="梵高《"+names[i]+"》  "+credits[i-Art.Collection];
                if (i>=Art.Landscapes) btn.ToolTip="雪山风光  ·  "+names[i];
                btn.Click += delegate {
                    if (n == 4 && (opt.Custom.Length == 0 || opt.Index == 4)) ChooseFile();
                    else SelectArt(n, opt.Custom);
                };
                grid.Children.Add(btn);
                tiles[i] = btn; photos[i] = frame;
                if (i>=Art.Collection) {
                    frame.Background = new ImageBrush(Art.PaintingThumbnail(i)) { Stretch=Stretch.UniformToFill };
                    continue;
                }
                if (i == 4 && opt.Custom.Length == 0) { EmptySlot(); continue; }
                try {
                    if (i == opt.Index) Thumbnail(i,art);
                    else using (var temp = new Art(i, opt.Custom)) Thumbnail(i,temp);
                } catch (Exception) {
                    if (i != 4) throw;
                    opt.Custom = ""; EmptySlot();
                }
            }
            Group(WhichGroup(opt.Index));
        }

        // 切换图库时不重新解码图片或改动保存的选择。
        static int WhichGroup(int index) {return index<Art.Collection?0:index<Art.Landscapes?1:2;}
        void Group(int group) {
            string[] grids={"Thumbs","Paintings","Mountains"}, buttons={"BaseTab","PainterTab","SnowTab"};
            for(int i=0;i<3;i++){
                Find<Grid>(grids[i]).Visibility=i==group?Visibility.Visible:Visibility.Collapsed;
                var b=Find<Button>(buttons[i]);
                b.Background=i==group?Brushes.White:Brushes.Transparent;
                b.Foreground=Paint(i==group?"#006B63":"#637571");
            }
            var local=tiles[Art.Local];
            var dest=Find<Grid>(group==2?"Mountains":"Thumbs");
            if (local.Parent!=dest) {
                ((Grid)local.Parent).Children.Remove(local);dest.Children.Add(local);
            }
        }

        // 本地图片槽尚为空时，保留明确的添加入口。
        void EmptySlot() {
            photos[4].Background=Paint("#E9EFEB");
            photos[4].Child = new TextBlock { Text="＋", FontSize=24, Foreground=Paint("#487773"),
                HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        }
        void Thumbnail(int index, Art item) {
            // 本地图片只在选取时生成一份可供悬停放大的缩略图，不在浏览时重新打开文件。
            int w=index==Art.Local?688:416;
            photos[index].Background = new ImageBrush(Image(item,w,w*9/16,100,0,0,false)) { Stretch=Stretch.UniformToFill };
            photos[index].Child = null;
        }

        // 选择图片时不上传文件，不覆盖原图。解码成功后才替换当前壁纸和配置。
        void ChooseFile()
        {
            var file = new OpenFileDialog {
                Title="选择本地壁纸", CheckFileExists=true, Multiselect=false, RestoreDirectory=true,
                Filter="本地图片 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (file.ShowDialog(host) == true) SelectArt(4,file.FileName);
        }
        void SelectArt(int index, string path)
        {
            FollowActive(true);
            if(index!=Art.Local) Group(WhichGroup(index));
            else if(!Find<Grid>("Mountains").IsVisible) Group(0);
            if (index == opt.Index && index != Art.Local) {
                if(!opt.Enabled){opt.Enabled=true;ValuesToUI();}
                Changed();Save();return;
            }
            Art next = null;
            try {
                next = new Art(index,path);
                if (index == 4) Thumbnail(4,next);
            } catch (Exception e) {
                if (next != null) next.Dispose();
                MessageBox.Show(host,e.Message,"无法使用这张图片",MessageBoxButton.OK,MessageBoxImage.Information);
                return;
            }
            art.Dispose(); art = next;
            opt.Index = index;
            if(!opt.Enabled){opt.Enabled=true;ValuesToUI();}
            if (index == 4) opt.Custom = path;
            // 在原图模式下连续切换作品时维持完整构图，不强制切回预览模式。
            bool raw=mode==2;
            Changed();Save();
            if (raw) View(2);
        }

        // 标题栏拖动、面板收起和完整退出分开处理。Esc 优先关闭子面板。
        void BindControls()
        {
            Find<Grid>("Bar").MouseLeftButtonDown += delegate(object sender,MouseButtonEventArgs e) {
                if (e.ButtonState == MouseButtonState.Pressed && !e.Handled) host.DragMove();
            };
            host.Closing += delegate(object sender,CancelEventArgs e) {
                if (!quitting) { e.Cancel = true; HidePanel(); }
            };
            host.PreviewKeyDown += delegate(object sender,KeyEventArgs e) {
                if (e.Key == Key.Escape) {
                    e.Handled = true;
                    if (Find<Grid>("GlassNotice").IsVisible) CloseGlassNotice();
                    else if (Find<Grid>("MotionDialog").IsVisible) CloseMotionOptions();
                    else if (Find<Grid>("Dialog").IsVisible) CloseDialog(); else HidePanel();
                }
            };
            Find<Button>("ClosePanel").Click += delegate { HidePanel(); };
            Find<Button>("Done").Click += delegate { HidePanel(); };
            Find<Button>("Quit").Click += delegate { Exit(); };
            Find<Button>("BackToLauncher").Click += delegate { OpenLauncher(); };
            Find<Button>("Choose").Click += delegate { ChooseFile(); };
            Find<Button>("BaseTab").Click += delegate { Group(0); };
            Find<Button>("PainterTab").Click += delegate { Group(1); };
            Find<Button>("SnowTab").Click += delegate { Group(2); };

            // 预览深浅模式只影响模拟画布，不会自动改动桌面端主题。
            Find<Button>("ModeLight").Click += delegate { View(0); };
            Find<Button>("ModeDark").Click += delegate { View(1); };
            Find<Button>("ModeRaw").Click += delegate { View(2); };
            Find<Button>("Default").Click += delegate {
                var original = editingLayer?Options.NewLayer():new Options();
                original.Clear=opt.Clear;
                opt.ScrollFirst=original.ScrollFirst;
                if(!editingLayer){
                    opt.Motion=original.Motion;opt.FastAdapter=original.FastAdapter;
                    opt.MotionStyle=original.MotionStyle;opt.MotionLevel=original.MotionLevel;opt.MotionRate=original.MotionRate;
                }
                if(editingLayer) opt.Anchor=original.Anchor;
                opt.Level=original.Level; opt.Blur=original.Blur; opt.Fade=original.Fade; opt.Night=original.Night;
                if (opt.Clear) opt.TextContrast=original.TextContrast;
                ValuesToUI(); Changed();
            };
            // 对比度只作用于清晰模式。保留强度、模糊、工作区淡化和壁纸选择。
            for (int i=0;i<3;i++) {
                int choice=i;
                Find<Button>("Tone"+i).Click+=delegate {
                    if(editingLayer) {opt.Anchor=choice*50;Changed();return;}
                    if (!opt.Clear || opt.TextContrast==choice) return;
                    opt.TextContrast=choice;
                    Changed();
                };
            }
            // 切换时先恢复各自上次的参数，再要求重绘，避免瞬间应用另一个模式的 100%。
            Find<CheckBox>("ClearMode").Click+=delegate {
                opt.Clear=Find<CheckBox>("ClearMode").IsChecked==true;
                ValuesToUI(); Changed();
            };
            // 切换全幅显示方案只改合成方式，保留壁纸和原本的阅读参数。
            Find<CheckBox>("ScrollFirst").Click+=delegate {
                if(starting)return;
                opt.ScrollFirst=Find<CheckBox>("ScrollFirst").IsChecked==true;
                ValuesToUI(); Changed(); Save();
            };
            foreach (var key in new string[]{"Strength","Blur","Focus"})
                Find<Slider>(key).ValueChanged += delegate { ReadControls(); };
            foreach (var key in new string[]{"Enabled","Night","Serif"})
                Find<CheckBox>(key).Click += delegate { ReadControls(); };

            // 复制主题只发生在用户单击对应按钮时，不自动导入或发送。
            Find<Button>("Native").Click += delegate {
                if(editingLayer){
                    // 已经是分层实例时，只向现有的专属会话提交设置。
                    if(session!=null && session.Active) {opt.Enabled=true;ValuesToUI();Changed();Save();}
                    return;
                }
                Find<TextBlock>("PairName").Text=names[opt.Index]+"  ·  可选，仅复制主题代码，不修改 Codex。";
                Find<TextBlock>("CopyStatus").Text="";
                Find<Grid>("Dialog").Visibility=Visibility.Visible;
                KeyboardNavigation.SetTabNavigation(Find<Grid>("Dialog"),KeyboardNavigationMode.Cycle);
                Find<CheckBox>("Serif").Focus();
            };
            Find<Button>("CopyLight").Click += delegate { CopyTheme(false); };
            Find<Button>("CopyDark").Click += delegate { CopyTheme(true); };
            Find<Button>("Back").Click += delegate { CloseDialog(); };
        }
        void CopyTheme(bool dark)
        {
            try {
                Clipboard.SetText(Palette.Theme(opt.Index,dark,opt.Serif));
                Find<TextBlock>("CopyStatus").Text = (dark ? "深色" : "浅色")+"主题已复制，可在 Codex 外观中导入。";
            } catch (Exception) { Find<TextBlock>("CopyStatus").Text="剪贴板暂不可用，请稍后再试。"; }
        }
        void CloseDialog() {
            Find<Grid>("Dialog").Visibility = Visibility.Collapsed;
            Find<Button>("Native").Focus();
        }

        // 集中同步滑块和开关，避免更新界面时产生重复保存。
        void ValuesToUI()
        {
            bool prior = starting; starting = true;
            var focus=Find<Slider>("Focus");
            focus.Minimum=0;focus.Maximum=100;
            focus.Minimum=editingLayer?60:0;
            focus.Maximum=editingLayer?96:100;
            Find<CheckBox>("ScrollFirst").IsChecked=opt.ScrollFirst;
            Find<CheckBox>("Enabled").IsChecked=opt.Enabled;
            Find<CheckBox>("ClearMode").IsChecked=opt.Clear;
            Find<CheckBox>("Night").IsChecked=opt.Night;
            Find<CheckBox>("Serif").IsChecked=opt.Serif;
            Find<Slider>("Strength").Value=opt.Level;
            Find<Slider>("Blur").Value=opt.Blur;
            focus.Value=opt.Fade;
            starting=prior;
        }
        void ReadControls()
        {
            if (starting) return;
            opt.Enabled=Find<CheckBox>("Enabled").IsChecked==true;
            opt.Night=Find<CheckBox>("Night").IsChecked==true;
            opt.Serif=Find<CheckBox>("Serif").IsChecked==true;
            opt.Level=(int)Find<Slider>("Strength").Value;
            opt.Blur=editingLayer?0:(int)Find<Slider>("Blur").Value;
            opt.Fade=(int)Find<Slider>("Focus").Value;
            Changed();
        }

        // 滑块快速移动时只刷新最新画面，停止拖动后再把设置写入磁盘。
        void Changed()
        {
            pending=true; if(!editingLayer) revision++; warning=""; lastStatus="";
            if (mode==2) mode=lastMode;
            night=opt.NightAt(DateTime.Now);
            RefreshLabels();
            // 面板收在托盘时只更新实际壁纸。下次打开面板再绘制预览，避免两次缩放。
            if (!showingLauncher && (session==null || host.IsVisible) && !repaint.IsEnabled) repaint.Start();
            autosave.Stop(); autosave.Start();
        }
        void Save()
        {
            autosave.Stop();
            if (pending) {
                saveError=!opt.Save(CurrentFile); pending=saveError;
                if(!saveError && editingLayer && session!=null) {
                    if(opt.Enabled) session.Refresh();else session.Pause();
                }
            }
            Message();
        }
        void View(int value)
        {
            mode=value;
            if (mode!=2) lastMode=mode;
            if(editingLayer && value!=2 && opt.Dark!=(value==1)) {
                opt.Dark=value==1; Changed();
            }
            Preview();
        }
        // 更新选中态与数值。调节时不需要读取真实的聊天内容。
        void RefreshLabels()
        {
            // 区分强度百分比与像素的不透明度，读者不需要自行折算。
            var hint=Find<TextBlock>("FocusNote");
            hint.Foreground=Paint(!opt.Clear && opt.Strength>60 ? "#955317" : "#526E6A");
            Find<TextBlock>("ClearNote").Text=opt.Clear?"全窗口保留对比度，不读取画面":"关闭后，高浓度会遮住文字和按钮";
            Find<TextBlock>("StrengthLabel").Text=opt.Clear?"壁纸强度":"壁纸浓度";
            // 选中效果在浅色、深色的模拟预览中同步更新，原图始终保持原始色彩。
            Find<Grid>("ContrastRow").Visibility=opt.Clear?Visibility.Visible:Visibility.Collapsed;
            for(int i=0;i<3;i++) {
                var choice=Find<Button>("Tone"+i);
                choice.Background=i==opt.TextContrast?Paint("#106F68"):Brushes.Transparent;
                choice.Foreground=i==opt.TextContrast?Brushes.White:Paint("#3F5956");
            }
            string[] detail={"保留旧版的叠色与明暗。","减轻壁纸叠色，突出正文和侧栏文字。","进一步减淡壁纸，优先看清小字。"};
            hint.Text=opt.Clear?detail[opt.TextContrast]:(opt.Strength>60?"高浓度可能遮挡界面，可开启全区清晰。":"文字不够清晰时，可调高阅读区淡化。");
            Find<TextBlock>("StrengthText").Text=opt.Level+"%";
            Find<TextBlock>("BlurText").Text=opt.Blur.ToString();
            Find<TextBlock>("FocusText").Text=(opt.Fade)+"%";
            Find<TextBlock>("NightHint").Text=night ? "当前已降低 35% 浓度" : "22:00 – 07:00  降低 35% 浓度";
            StudioLabels();
            MotionLabels();
            Find<TextBlock>("ArtName").Text=names[opt.Index];
            Find<TextBlock>("EnableLabel").Text=opt.Enabled ? "壁纸已启用" : "壁纸已暂停";
            for (int i=0;i<tiles.Length;i++) {
                tiles[i].BorderBrush = opt.Index==i ? Paint("#158078") : Brushes.Transparent;
                tiles[i].Background = opt.Index==i ? Paint("#E9F5F1") : Brushes.Transparent;
            }
            if (menu.Items.Count>1) {
                menu.Items[1].Text=opt.Enabled?"暂停壁纸":"启用壁纸";
                // 托盘中标示当前生效的作品，同时支持旧版普通壁纸。
                foreach (Forms.ToolStripItem item in menu.Items) {
                    var entry=item as Forms.ToolStripMenuItem;
                    if (entry!=null && entry.Tag is int) entry.Checked=(int)entry.Tag==opt.Index;
                }
            }
            Message();
        }
        void Message()
        {
            string text;
            if (saveError) text="未能保存设置，当前调整仅在本次运行中生效。";
            else if (warning.Length!=0) text=warning;
            else if (editingLayer) text=ThemeMessage();
            else text=OrdinaryMessage();
            if(!editingLayer&&classic.Motion)UpdateDeviceText();
            Find<TextBlock>("Status").Text=text;
            Find<TextBlock>("Status").ToolTip=layer.UsesGpu&&!editingLayer?layer.AdapterName:text;
            Find<System.Windows.Shapes.Ellipse>("StateDot").Fill=Paint(
                saveError||warning.Length!=0?"#B3701F":(opt.Enabled?"#18847B":"#96A2A0"));
            if(showingLauncher&&(host.IsVisible||session==null))RefreshLauncher();
        }

        // 浅色、深色模拟采用与叠加窗口相同的图像算法，原图模式则隐藏全部模拟文字。
        void Preview()
        {
            repaint.Stop();
            if(showingLauncher){RefreshLauncher();return;}
            bool dark=mode==1;
            string[] ids={"ModeLight","ModeDark","ModeRaw"};
            for (int i=0; i<ids.Length; i++) {
                var b=Find<Button>(ids[i]);
                b.Background=i==mode?Brushes.White:Brushes.Transparent;
                b.Foreground=Paint(i==mode?"#006B63":"#637571");
            }
            var mock=Find<Grid>("Mock");
            mock.Visibility=mode==2?Visibility.Hidden:Visibility.Visible;
            mock.Background=Paint(dark?"#1B1C1E":"#FFFFFF");
            TextElementColor(mock,dark?Brushes.White:Brushes.Black);
            Find<Border>("Composer").Background=Paint(dark?"#303134":"#FCFCFC");
            var img=Find<WpfImage>("Preview");
            // 所有方案使用完整窗口，不再根据旧版宽度裁掉中间和右侧。
            img.Width=Double.NaN;img.HorizontalAlignment=HorizontalAlignment.Stretch;
            Find<TextBlock>("ArtMeta").Text=WhichGroup(opt.Index)==1 ? credits[opt.Index-Art.Collection] :
                (mode==2 ? "原图" : "模拟预览");
            if(!editingLayer&&classic.Motion&&mode!=2)Find<TextBlock>("ArtMeta").Text="静态示意";
            Find<TextBlock>("ArtMeta").ToolTip=WhichGroup(opt.Index)==1?credits[opt.Index-Art.Collection]:
                (classic.Motion&&!editingLayer?"动态效果在当前 Codex 窗口中显示。":"预览使用固定样例。");
            if (StudioPreview(mock,img,dark)) {ClearMotionPreview();return;}
            // 原图按比例完整展示。浅色、深色模拟与实际壁纸仍采用填满窗口的取景方式。
            img.Stretch=mode==2 ? Stretch.Uniform : Stretch.Fill;
            if (mode==2) {
                int w=Math.Max(1,(int)Math.Round(Math.Min(1032,580*art.Ratio)));
                int h=Math.Max(1,(int)Math.Round(Math.Min(580,1032/art.Ratio)));
                img.Source=Image(art,w,h,100,0,0,false);
            }
            else if (!opt.Enabled) img.Source=null;
            else img.Source=Image(art,1032,580,opt.Level,opt.Blur,opt.Fade,night,opt.Clear,dark,opt.TextContrast,50,false,true);
            RefreshMotionPreview();
        }
        static void TextElementColor(Grid parent,Brush brush) {
            System.Windows.Documents.TextElement.SetForeground(parent,brush);
        }

        // 面板与宿主窗口可同时显示，图层的可见性由宿主窗口的状态与层级决定。
        void SetupTimers()
        {
            repaint.Interval=TimeSpan.FromMilliseconds(55);
            repaint.Tick+=delegate { Preview(); };
            autosave.Interval=TimeSpan.FromMilliseconds(380);
            autosave.Tick+=delegate { Save(); };
            clock.Interval=TimeSpan.FromMilliseconds(90);
            clock.Tick+=delegate {
                if (quitting) return;
                if (reopen.WaitOne(0)) ShowPanel();
                StudioTick();
                if (nextRequested!=null && nextRequested.WaitOne(0)) Cycle(1);
                bool darkTime=opt.NightAt(DateTime.Now);
                if (night!=darkTime) {
                    night=darkTime; revision++;
                    RefreshLabels(); if (host.IsVisible) Preview();
                }
                // 分层窗口已由内嵌样式负责。暂停普通叠加的进程搜索，切回普通模式后恢复。
                var profile=classic.Animation(oldArt.Ratio,hostDark);
                profile.Enabled=profile.Enabled&&!editingLayer;
                layer.PreferGpu=(classic.ScrollFirst||profile.Enabled)&&!editingLayer;
                layer.ConfigureMotion(profile);
                layer.Tick(classic.Enabled && !editingLayer,revision,Draw);
                SyncMotion();
                // 简单回执只表示当前显示的是整窗显卡合成，不包含路径、窗口或聊天数据。
                bool nowGpu=layer.Visible&&layer.UsesGpu;
                if(seenGpu!=nowGpu) {
                    seenGpu=nowGpu;
                    if(nowGpu)accelerated.Set();else accelerated.Reset();
                    lastStatus="";
                }
                if (layer.Status!=lastStatus) {
                    lastStatus=layer.Status;
                    tray.Text="花境 · "+names[opt.Index]+" · "+(editingLayer?"分层":layer.MotionLive?
                        "动态 · "+MotionProfile.Label(profile.Scene):lastStatus);
                    Message();
                }
                // 只同步当前是否已显示，便于核对失去焦点后的真实状态，不存储活动历史。
                if (layer.Visible!=seen) {
                    seen=layer.Visible;
                    if (seen) rendered.Set(); else rendered.Reset();
                }
                if (editingLayer) return;
                if (layer.Status.StartsWith("窗口错误") || layer.Status=="壁纸绘制失败" || layer.Status=="Codex 已置顶") {
                    if (warning!=layer.Status) { warning=layer.Status; Message(); }
                } else if (layer.Visible && warning.Length!=0) { warning=""; Message(); }
            };
        }
        Drawing.Bitmap Draw(int w,int h) {
            // 开启全区清晰时，标题和侧栏也使用保护后的样式。
            bool dim=classic.NightAt(DateTime.Now);
            // 两种后端使用相同的取景和色调，以便在同一窗口对比滑动手感。
            return classic.Clear?Clarity.Render(oldArt,w,h,classic.Level,classic.Blur,classic.Fade,dim,hostDark,classic.TextContrast,true):
                oldArt.Render(w,h,classic.Strength,classic.Blur,classic.Focus,dim);
        }

        // 托盘左键展开，右键可暂停或直接选取任一内置壁纸。
        internal void Start(bool silent)
        {
            session=new LayerSession();
            accelerated=new EventWaitHandle(false,EventResetMode.ManualReset,Prefix+"FullGpu");
            animated=new EventWaitHandle(false,EventResetMode.ManualReset,Prefix+"MotionLive");
            FollowActive(true);
            icon = Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            tray.Icon=icon;
            menu.Items.Add("打开花境",null,delegate { ShowPanel(); });
            menu.Items.Add(opt.Enabled?"暂停壁纸":"启用壁纸",null,delegate {
                opt.Enabled=!opt.Enabled;
                ValuesToUI(); Changed(); Save();
            });
            menu.Items.Add("下一张壁纸     Ctrl + Alt + J",null,delegate { Cycle(1); });
            menu.Items.Add("上一张壁纸",null,delegate { Cycle(-1); });
            menu.Items.Add("详细设置",null,delegate { ShowPanel(false); });
            AddTrayModes();
            menu.Items.Add(new Forms.ToolStripSeparator());
            for (int i=0; i<Art.Count; i++) {
                if (i==Art.Local) { menu.Items.Add(new Forms.ToolStripSeparator()); continue; }
                if (i==Art.Landscapes) menu.Items.Add(new Forms.ToolStripSeparator());
                int n=i;
                var item=new Forms.ToolStripMenuItem(names[i]);
                item.Tag=n; item.Checked=n==opt.Index;
                if (WhichGroup(n)==1) item.ToolTipText="梵高 · "+credits[n-Art.Collection];
                item.Click+=delegate { SelectArt(n,opt.Custom); Save(); };
                menu.Items.Add(item);
            }
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("透明启动（需完全退出 Codex）",null,delegate {RequestTransparentStart();});
            menu.Items.Add("退出花境",null,delegate { Exit(); });
            RefreshLabels();
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e) {
                if (e.Button==Forms.MouseButtons.Left) ShowPanel();
            };
            tray.Text="花境 · Codex 壁纸";
            tray.Visible=true;
            clock.Start();
            if (!silent) ShowPanel();
        }

        // 收起仅隐藏设置窗口，暂停与退出都立即移除覆盖效果。
        void ShowPanel(bool choose=true) {
            if (quitting) return;
            FollowActive(true);
            bool current=Palette.IsDark();
            if (current!=hostDark) { hostDark=current; revision++; }
            if(choose)OpenLauncher();else OpenStudio();
            if (!host.IsVisible) host.Show();
            host.Activate();
            if(!showingLauncher)RefreshMotionPreview();
        }
        void HidePanel() {
            repaint.Stop();
            ClearMotionPreview();
            CloseMotionOptions();
            if (Find<Grid>("Dialog").IsVisible) CloseDialog();
            if (Find<Grid>("GlassNotice").IsVisible) CloseGlassNotice();
            Save();
            host.Hide();
        }
        void Exit() {
            if (quitting) return;
            quitting=true;
            clock.Stop();
            if(motionTimer!=null)motionTimer.Stop();
            layer.Dispose();
            Save();
            if(session!=null)session.Restore();
            tray.Visible=false;
            Application.Current.Shutdown();
        }
        // 关闭后释放位图、计时器、窗口与通知区图标，不遗留常驻服务。
        public void Dispose() {
            if (disposed) return;
            disposed=true;
            ClearMotionPreview();
            clock.Stop(); repaint.Stop(); autosave.Stop();
            if(motionTimer!=null)motionTimer.Stop();
            if(animated!=null){animated.Reset();animated.Dispose();}
            if (pending) opt.Save(CurrentFile);
            layer.Dispose();
            tray.Visible=false; tray.Dispose(); menu.Dispose();
            if (icon!=null) icon.Dispose();
            if(session!=null)session.Dispose();
            if(accelerated!=null){accelerated.Reset();accelerated.Dispose();}
            oldArt.Dispose();themeArt.Dispose();
        }
    }
}
