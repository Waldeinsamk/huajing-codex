// 花境启动页。复用普通壁纸和分层各自的偏好，原生外观只关闭当前的花境效果。
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;

namespace Huajing {
    internal sealed partial class Panel {
        Grid launcher;
        bool showingLauncher,desktopPresent,layerHelpOnly;
        string returnAfterNotice="PickLayered";
        Art coverClassic,coverLayer;
        Brush ordinaryBrush,layerBrush;
        string startFeedback="";
        DateTime ordinaryStarted=DateTime.MinValue;
        static readonly string[] EntryNames={"Original","Ordinary","Layered"};

        // 三个入口只作明确的操作。已经有分层会话时，不能再从普通入口启动第二个 Codex。
        internal enum HomeRoute { Restore, Studio, StartLayer, ExplainOrdinary, Wait }
        internal static HomeRoute RouteHome(int choice,bool layeredClient,bool busy) {
            if(busy)return HomeRoute.Wait;
            if(choice==0)return HomeRoute.Restore;
            if(choice==1)return layeredClient?HomeRoute.ExplainOrdinary:HomeRoute.Studio;
            if(choice==2)return layeredClient?HomeRoute.Studio:HomeRoute.StartLayer;
            throw new ArgumentOutOfRangeException("choice");
        }

        // 只有打开启动页才读取横幅。直接从托盘换图时不解码额外图片。
        void BuildLauncher() {
            if(launcher!=null)return;
            using(var stream=typeof(Panel).Assembly.GetManifestResourceStream("Launcher.xaml"))
                launcher=(Grid)XamlReader.Load(stream);
            Find<Grid>("LaunchFrame").Children.Add(launcher);
            using(var stream=typeof(Panel).Assembly.GetManifestResourceStream("Almond.jpg")) {
                var header=new BitmapImage();
                header.BeginInit();header.StreamSource=stream;
                header.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                header.CacheOption=BitmapCacheOption.OnLoad;header.DecodePixelWidth=1560;
                header.EndInit();header.Freeze();
                Find<Image>("LaunchArtwork").Source=header;
            }
            Find<Grid>("LaunchHeader").MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(!e.Handled&&e.LeftButton==MouseButtonState.Pressed&&host.IsVisible)host.DragMove();
            };
            for(int i=0;i<3;i++){
                int entry=i;
                Find<Button>("Pick"+EntryNames[i]).Click+=delegate {PickAppearance(entry);};
            }
            Find<Button>("HomePrevious").Click+=delegate {Cycle(-1);};
            Find<Button>("HomeNext").Click+=delegate {Cycle(1);};
            Find<Button>("HomeSettings").Click+=delegate {OpenStudio();};
            Find<Button>("HomeQuit").Click+=delegate {Exit();};
            Find<Button>("HomeClose").Click+=delegate {HidePanel();};
            Find<Button>("HomeDone").Click+=delegate {HidePanel();};
            Find<Button>("OpenDesktop").Click+=delegate {OpenOrdinaryDesktop();};
            BindGallery();
            // 从其他窗口回到花境时被动更新按钮文案。没有退出监听器，也不在激活时启动任何程序。
            host.Activated+=delegate {
                if(showingLauncher&&session!=null&&!nowStarting)CheckDesktopPresence();
            };
        }
        void CheckDesktopPresence() {
            if(session==null)return;
            SetDesktopPresence(editingLayer||session.Active||CurrentWindow.DesktopRunning());
        }
        internal void SetDesktopPresence(bool running) {
            if(running!=desktopPresent)startFeedback="";
            desktopPresent=running;
            RefreshLauncher();
        }

        // 翻页不切换工作区。旧对话框与预览计时器在此收起，隐藏的控件不会继续响应操作。
        internal void OpenLauncher() {
            if(quitting||disposed)return;
            if(pending)Save();
            repaint.Stop();ClearMotionPreview();CloseMotionOptions();
            if(Find<Grid>("Dialog").Visibility==Visibility.Visible)CloseDialog();
            if(Find<Grid>("GlassNotice").Visibility==Visibility.Visible)CloseGlassNotice();
            BuildLauncher();
            ShowGalleryTab(0);
            showingLauncher=true;
            startFeedback="";
            // 测试面板没有会话，不枚举外部进程。真实面板仅在打开或点击启动时检查。
            desktopPresent=editingLayer||session==null||session.Active||CurrentWindow.DesktopRunning();
            Find<Grid>("StudioPage").Visibility=Visibility.Collapsed;
            Find<Grid>("LaunchFrame").Visibility=Visibility.Visible;
            RefreshLauncher();
        }
        internal void OpenStudio() {
            if(quitting||disposed)return;
            ClearMotionPreview();
            showingLauncher=false;
            startFeedback="";
            Find<Grid>("LaunchFrame").Visibility=Visibility.Collapsed;
            Find<Grid>("StudioPage").Visibility=Visibility.Visible;
            ValuesToUI();RefreshLabels();Preview();
        }

        // 切回原生时保留旧壁纸、强度、帧率与显卡选择。不会改写 Codex 中的原生主题。
        void PickAppearance(int choice) {
            if(!showingLauncher||quitting||disposed)return;
            // 激活时的按钮与实际点击之间，客户端可能已经退出。带“说明”的卡片不能突然变成启动命令。
            bool explainOnly=choice==2&&layerHelpOnly;
            FollowActive(true);
            bool connected=session==null?editingLayer:session.Active;
            var route=RouteHome(choice,connected,nowStarting);
            startFeedback="";
            switch(route) {
                case HomeRoute.Wait:
                    startFeedback="正在启动透明分层，请稍候。";RefreshLauncher();return;
                case HomeRoute.Restore:
                    if(!opt.Enabled){HidePanel();return;}
                    opt.Enabled=false;ValuesToUI();Changed();Save();
                    RefreshLauncher();return;
                case HomeRoute.ExplainOrdinary:
                    ShowOrdinaryNotice();return;
                case HomeRoute.StartLayer:
                    // 只沿用原来的透明启动及防双开检查。界面切换、托盘恢复和预览都不经过这里。
                    if(explainOnly||session==null){ShowGlassNotice(false);return;}
                    RequestTransparentStart();
                    if(editingLayer&&Find<Grid>("GlassNotice").Visibility!=Visibility.Visible)OpenStudio();
                    return;
                case HomeRoute.Studio:
                    bool selectLayer=choice==2;
                    if(selectLayer!=editingLayer)SwitchStudio(selectLayer);
                    if(selectLayer!=editingLayer)return;
                    if(!opt.Enabled){opt.Enabled=true;ValuesToUI();Changed();Save();}
                    else if(selectLayer&&session!=null&&
                        (currentStage==LayerSession.Stage.Restored||currentStage==LayerSession.Stage.Paused))session.Refresh();
                    OpenStudio();return;
            }
        }

        // 只有用户明确点击“打开 Codex”时才走普通启动。不传主题管道、调试参数或独立配置。
        void OpenOrdinaryDesktop() {
            if(!showingLauncher||session==null||quitting||nowStarting||editingLayer)return;
            if((DateTime.UtcNow-ordinaryStarted).TotalSeconds<5)return;
            bool busy=session.Active||CurrentWindow.DesktopRunning();
            if(busy){
                desktopPresent=true;startFeedback="Codex 已在运行，请回到现有窗口。";RefreshLauncher();return;
            }
            try{
                string file=CodexInstall.Find();
                if(String.IsNullOrEmpty(file)||!Overlay.IsCodexPath(file)||!File.Exists(file))
                    throw new FileNotFoundException();
                if(session.Active||CurrentWindow.DesktopRunning()){
                    desktopPresent=true;startFeedback="Codex 已在运行，请回到现有窗口。";RefreshLauncher();return;
                }
                var launch=new ProcessStartInfo(file){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)};
                using(var instance=Process.Start(launch)){
                    if(instance==null)throw new IOException("Codex 无法启动。");
                }
                ordinaryStarted=DateTime.UtcNow;
                desktopPresent=true;startFeedback="已请求普通启动。壁纸会跟随打开的工作区。";
                if(!classic.Enabled)startFeedback="已请求以原生外观打开 Codex。";
            }catch(Exception){
                startFeedback="未能打开 Codex，请从 Windows 开始菜单手动启动。";
            }
            RefreshLauncher();
        }

        // 已经运行透明分层时不自动切换客户端，更不会替用户退出当前会话。
        void ShowOrdinaryNotice() {
            returnAfterNotice="PickOrdinary";
            Find<TextBlock>("GlassNoticeTitle").Text="当前正在使用透明分层";
            Find<TextBlock>("GlassNoticeBody").Text="普通壁纸适用于普通启动的 Codex。请先保存工作并完全退出分层窗口，再从开始菜单打开 Codex，选择「普通壁纸」。";
            Find<TextBlock>("GlassNoticeNote").Text="只想暂时隐藏壁纸，可以直接选择「原生不透明」。花境不会关闭当前窗口，也不会双开。";
            Find<Grid>("GlassNotice").Visibility=Visibility.Visible;
            Find<Button>("GlassNoticeOK").Focus();
        }

        // 模式卡展示两套已选壁纸的取景，底部缩略图共用同一画刷。只在用户换图时重新生成。
        static Brush Cover(Art artwork,int anchor) {
            var image=Image(artwork,472,260,100,0,0,false,false,false,0,anchor);
            var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill};
            brush.Freeze();return brush;
        }
        void SetEntry(int index,bool chosen,bool visible,string buttonText) {
            string key=EntryNames[index];
            var card=Find<Button>("Pick"+key);
            card.BorderBrush=Paint(chosen?"#107E72":"#DAE5E2");
            Find<Border>("Badge"+key).Visibility=chosen?Visibility.Visible:Visibility.Collapsed;
            Find<TextBlock>("Label"+key).Text=visible?"使用中":"已选择";
            var text=Find<TextBlock>("Button"+key);
            text.Text=buttonText;
            Find<Border>("Action"+key).Background=Paint(chosen?"#106E66":"#EBF3F0");
            text.Foreground=Find<System.Windows.Shapes.Path>("Arrow"+key).Stroke=chosen?Brushes.White:Paint("#11685F");
            string detail=Find<TextBlock>("Explain"+key).Text.Replace("\n","");
            AutomationProperties.SetHelpText(card,(chosen?"当前选择。":"")+buttonText+"。"+detail);
        }
        int thumbAnchor=-1;
        void RefreshLauncher() {
            if(!showingLauncher||launcher==null)return;
            if(coverClassic!=oldArt) {
                ordinaryBrush=Cover(oldArt,50);coverClassic=oldArt;
                Find<ContentControl>("PreviewOrdinary").Background=ordinaryBrush;
            }
            if(coverLayer!=themeArt||thumbAnchor!=layered.Anchor) {
                layerBrush=Cover(themeArt,layered.Anchor);coverLayer=themeArt;thumbAnchor=layered.Anchor;
                Find<ContentControl>("PreviewLayered").Background=layerBrush;
            }
            if((layer.Visible||editingLayer)&&!desktopPresent){desktopPresent=true;startFeedback="";}
            if(layer.Visible&&startFeedback.StartsWith("已请求普通启动",StringComparison.Ordinal))startFeedback="";
            bool connected=editingLayer||(session!=null&&session.Active);
            bool active=editingLayer?currentStage==LayerSession.Stage.Confirmed:layer.Visible;
            bool restored=editingLayer&&(currentStage==LayerSession.Stage.Restored||currentStage==LayerSession.Stage.Paused);
            bool plain=!opt.Enabled||restored;
            layerHelpOnly=!connected&&desktopPresent;
            Find<TextBlock>("LaunchHint").Text=connected?
                "可直接恢复原生外观，或调整当前分层壁纸。":
                desktopPresent?"原生外观和普通壁纸可直接切换，无需重启。":"先选外观，再打开 Codex。透明分层需单独启动。";
            Find<TextBlock>("ExplainLayered").Text=connected?
                "静态壁纸置底，可调节文字保护。":
                "静态壁纸置底，需完全退出 Codex。";
            Find<TextBlock>("ExplainOrdinary").Text=connected?
                "切换前需先退出当前分层窗口。":
                "支持静态壁纸和极光、飘雪、星光。";
            SetEntry(0,plain,desktopPresent,plain?"收起面板":"恢复原生外观");
            SetEntry(1,!plain&&!editingLayer,active,connected?"查看切换方式":plain?"启用普通壁纸":"壁纸设置");
            SetEntry(2,!plain&&editingLayer,active,nowStarting?"正在启动…":connected?
                (plain||restored?"恢复分层壁纸":"分层设置"):desktopPresent?"查看启动说明":"透明启动");
            string caption=plain?"原生不透明":names[opt.Index];
            string detail=plain?"壁纸与动效已关闭，设置已保留":editingLayer?
                "透明分层  ·  "+(active?"静态壁纸":ThemeMessage()):
                "普通壁纸  ·  "+(classic.Motion&&layer.MotionError==0?
                MotionProfile.Label(classic.Animation(oldArt.Ratio,hostDark).Scene)+"动效":"性能模式");
            if(!plain&&!editingLayer&&layer.Visible&&layer.UsesGpu&&!String.IsNullOrEmpty(layer.ShortName))
                detail+="  ·  "+layer.ShortName;
            if(!plain&&!editingLayer&&!layer.Visible)detail+="  ·  等待窗口";
            if(!plain&&!editingLayer&&layer.MotionError!=0)detail="动效暂不可用，已回退到静态显示";
            string alert=saveError?"未能保存设置，本次调整仅在当前运行中有效。":warning.Length>0?warning:startFeedback;
            var title=Find<TextBlock>("NowTitle");
            var sub=Find<TextBlock>("NowDetail");
            title.Text=caption;sub.Text=alert.Length>0?alert:detail;sub.ToolTip=sub.Text;
            sub.Foreground=Paint(saveError||warning.Length>0?"#A44129":"#4E6866");
            Find<Border>("NowPicture").Background=plain?Paint("#DCEBE7"):editingLayer?layerBrush:ordinaryBrush;
            Find<System.Windows.Shapes.Path>("NowPlain").Visibility=plain?Visibility.Visible:Visibility.Collapsed;
            bool mayOpen=!desktopPresent&&!connected&&!nowStarting;
            Find<Button>("OpenDesktop").Visibility=mayOpen?Visibility.Visible:Visibility.Collapsed;
            Find<StackPanel>("QuickRow").Visibility=mayOpen||plain?Visibility.Collapsed:Visibility.Visible;
            RefreshGallery(plain);
            if(host.IsVisible)RefreshMotionPreview();
        }
    }
}
