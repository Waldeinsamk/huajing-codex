// 单元测试与面板预览导出。只渲染内存中的 WPF 视觉树，不抓取用户桌面。
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Security.Cryptography;

namespace Huajing {
    internal static class Verify {
        // 断言在控制台输出失败原因，返回非零以阻止打包。
        static int count;
        static void Check(bool success,string message) {
            if (!success) throw new Exception(message);
            count++;
        }
        // 合成同一壁纸像素下的示例文字与底色，离线比较三个档位的相对亮度差异。
        static double Linear(double channel) {
            double s=channel/255.0;
            return s<=0.04045 ? s/12.92 : Math.Pow((s+0.055)/1.055,2.4);
        }
        static double Luma(System.Drawing.Color tint,int rgb) {
            double a=tint.A/255.0;
            return 0.2126*Linear(tint.R*a+(1-a)*((rgb>>16)&255))+
                0.7152*Linear(tint.G*a+(1-a)*((rgb>>8)&255))+
                0.0722*Linear(tint.B*a+(1-a)*(rgb&255));
        }
        // 从编译后的样式提取最终色值，不在测试里重复写死色板。使用相对亮度核对每对前景和背景。
        static double RoleLuma(string css,string role) {
            string key="--hj-"+role+": #";
            int start=css.IndexOf(key,StringComparison.Ordinal);
            if(start<0)throw new InvalidDataException("Missing solid role: "+role);
            int rgb=Convert.ToInt32(css.Substring(start+key.Length,6),16);
            return Luma(System.Drawing.Color.Transparent,rgb);
        }
        static double RoleRatio(string css,string foreground,string background) {
            double a=RoleLuma(css,foreground),b=RoleLuma(css,background);
            return (Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
        }
        // 实际使用的项目栏、选区和操作按钮都应有独立的底色；禁用项仍有较弱但清楚的字色。
        static void CheckControlContrast(string css,bool dark) {
            // 小圆环需要与底色、轨道同时分明。提醒和备用额度也按同一标准检查。
            Check(RoleRatio(css,"ring-track","ring-base")>=3,"track on base");
            foreach(string role in new[]{"context-arc","limit-arc","limit-low","reserve-arc"}) {
                Check(RoleRatio(css,role,"ring-base")>=7,role+" on background");
                Check(RoleRatio(css,role,"ring-track")>=3,role+" on track");
            }
            Check(!css.Contains("stroke-dasharray:")&&!css.Contains("stroke-dashoffset:")&&!css.Contains("stroke-linecap:")&&!css.Contains("path-length:"),"native ring geometry");
            Check(css.Contains("--color-usage-meter-warning: var(--hj-limit-low)")&&css.Contains("--color-usage-reserve: var(--hj-reserve-arc)"),"native warning channels");
            Console.WriteLine("{0} ring ratios: track {1:F2}, context {2:F2}, limit {3:F2}, warning {4:F2}",dark?"dark":"light",
                RoleRatio(css,"ring-track","ring-base"),RoleRatio(css,"context-arc","ring-base"),RoleRatio(css,"limit-arc","ring-base"),RoleRatio(css,"limit-low","ring-base"));
            Check(RoleRatio(css,"ink","control")>=7,"toolbar text");
            Check(RoleRatio(css,"ink","hover")>=7,"toolbar hover");
            Check(RoleRatio(css,"muted","control")>=4.5,"disabled undo");
            Check(RoleRatio(css,"reverse","select")>=7,"selection");
            Check(RoleRatio(css,"reverse","action")>=7,"view changes");
            Check(RoleRatio(css,"reverse","action-hover")>=7,"hover view changes");
            Check(RoleRatio(css,"select","control")>=3,"selection differs from surrounding area");
            Check((RoleLuma(css,"select")>RoleLuma(css,"reverse"))==dark,"selection polarity");
            Check(css.Contains("data-composer-utility-rail")&&css.Contains("data-composer-navigation-target=\"workspace-project\"")&&
                css.Contains("data-composer-navigation-target=\"run-location\"")&&css.Contains("--composer-editor-placeholder-opacity: 1"),"composer match");
            Check(css.Contains("::selection")&&css.Contains("background-color: var(--hj-select)")&&css.Contains("color: var(--hj-reverse)"),"selection pair");
            Check(css.Contains("group/turn-diff-header")&&css.Contains(":not(.absolute)")&&css.Contains("var(--hj-action-hover)")&&css.Contains("var(--hj-muted)"),"file actions only");
            Check(css.Contains("forced-colors: none")&&!css.Contains("user-select:")&&!css.Contains("pointer-events:")&&!css.Contains("visibility:"),"native interaction, forced colors");
            Console.WriteLine("{0} ratios: toolbar {1:F2}, selection {2:F2}, review {3:F2}, disabled {4:F2}",dark?"dark":"light",
                RoleRatio(css,"ink","control"),RoleRatio(css,"reverse","select"),RoleRatio(css,"reverse","action"),RoleRatio(css,"muted","control"));
        }
        // 从测试 CSS 里取出唯一的高清壁纸，检查没有重复传图。
        static string ImageData(string css,string type) {
            string prefix="data:image/"+type+";base64,";
            int start=css.IndexOf(prefix,StringComparison.Ordinal);
            if(start<0)throw new InvalidDataException("Missing "+type);
            int end=css.IndexOf('"',start+prefix.Length);
            Check(end>start && css.IndexOf(prefix,end,StringComparison.Ordinal)<0,"single "+type+" image");
            return css.Substring(start+prefix.Length,end-start-prefix.Length);
        }
        // 明暗配色只有一张 JPEG。任何历史模糊参数、滤镜、卡片投影或逐消息容器样式都会触发失败。
        static void CheckMinimal(LayerTheme maker,Options opt,string css) {
            string jpeg=ImageData(css,"jpeg");
            Check(css.IndexOf("url(",StringComparison.Ordinal)==css.LastIndexOf("url(",StringComparison.Ordinal),"one wallpaper only");
            foreach(string effect in new[]{"data:image/png","--hj-frost","blur(","saturate(","gradient(","backdrop-filter: var",
                "background-attachment:","will-change:","animation:","data-octane-turn","data-turn-group",
                "data-virtualized-turn","data-chatgpt-conversation-turn",":where(*)","--hj-gutter"})
                Check(!css.Contains(effect),"unexpected effect "+effect);
            foreach(string line in css.Split('\n')) {
                if(line.Contains("box-shadow:")||line.Contains("text-shadow:")||line.Contains("backdrop-filter:"))
                    Check(line.Contains(": none"),"effect must be disabled");
            }
            using(var data=new MemoryStream(Convert.FromBase64String(jpeg)))
            using(var image=new Bitmap(data)) {
                Check(image.Width>0 && image.Height>0 && Math.Max(image.Width,image.Height)<=2560,"full wallpaper, bounded dimensions");
                if(opt.Index==10)Check(image.Width>=1500,"Aurora resolution preserved");
                // 从输出壁纸本身采样，不接触窗口。正文透图时检查高光、暗部和文字对比。
                double ink=RoleLuma(css,"ink"),soft=RoleLuma(css,"soft"),minimum=100,secondary=100;
                for(int y=0;y<image.Height;y+=13)for(int x=0;x<image.Width;x+=13){
                    double light=Luma(image.GetPixel(x,y),0);
                    minimum=Math.Min(minimum,(Math.Max(ink,light)+.05)/(Math.Min(ink,light)+.05));
                    secondary=Math.Min(secondary,(Math.Max(soft,light)+.05)/(Math.Min(soft,light)+.05));
                }
                Check(minimum>=5.5&&secondary>=4,"photo text contrast "+opt.Index+" "+minimum+" "+secondary);
            }
            // 滚动区域没有遮挡壁纸的纯色板，代码、输入框和气泡使用独立底色。
            Check(opt.ScrollFirst&&css.Contains("--hj-page: transparent"),"full photo under text");
            foreach(string role in new[]{"composer","code","accent-bg"})
                Check(RoleRatio(css,"ink",role)>=7,"opaque "+role);
            opt.ScrollFirst=false;
            string full=maker.Style(opt,false,false);
            Check(full.Contains("--hj-page: rgba(var(--hj-ground),0.78)")&&full.Contains("--hj-composer: rgba(var(--hj-ground),0.7)")&&
                full.Contains("--hj-code: rgba(")&&ImageData(full,"jpeg")!=jpeg,"full mode restores 2.5.1 transparency");
            if(opt.Index==Art.Landscapes) File.WriteAllText(opt.Dark?@"build\full-night.css":@"build\full-day.css",full);
            opt.ScrollFirst=true;
            // 取景和历史模糊参数不改变主图。文字保护变化时才更新底图明暗。
            opt.Blur=24;Check(css==maker.Style(opt,false,false),"ignore old blur");
            opt.Blur=0;opt.Anchor=0;
            string left=maker.Style(opt,false,false);
            Check(ImageData(left,"jpeg")==jpeg&&left.Contains("0% 49% / cover")&&left.Contains("--hj-page: transparent"),"keep same image when cropping");
            opt.Focus=90;
            Check(ImageData(maker.Style(opt,false,false),"jpeg")!=jpeg,"bake text protection");
            opt.Anchor=50;opt.Focus=78;
            Check(css==maker.Style(opt,false,false),"reversible");
        }
        // 测量使用固定的同底色样本，不采样桌面，不计入字体抗锯齿及不同位置的纹理差异。
        static double Contrast(Bitmap overlay,int ink,int paper) {
            var ratios=new List<double>();
            for(int y=1;y<overlay.Height;y+=3) for(int x=1;x<overlay.Width;x+=3) {
                var c=overlay.GetPixel(x,y);
                double fg=Luma(c,ink),bg=Luma(c,paper);
                ratios.Add((Math.Max(fg,bg)+0.05)/(Math.Min(fg,bg)+0.05));
            }
            ratios.Sort(); return ratios[ratios.Count/2];
        }
        // 导出实际 XAML 界面，不连接系统桌面，也不包含个人内容或活动窗口图像。
        static void Export(Panel panel,string path) {
            var root = panel.Find<Grid>("Bar");
            FrameworkElement content = root;
            while (VisualTreeHelper.GetParent(content) is FrameworkElement &&
                   !(VisualTreeHelper.GetParent(content) is Viewbox)) {
                if (content is Grid && content.Width == 932) break;
                content = (FrameworkElement)VisualTreeHelper.GetParent(content);
            }
            content.Measure(new System.Windows.Size(932,678));
            content.Arrange(new Rect(0,0,932,678));
            content.UpdateLayout();
            var target=new RenderTargetBitmap(1864,1356,192,192,PixelFormats.Pbgra32);
            target.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (Stream s=File.Create(path)) encoder.Save(s);
        }
        // 直接从固定的面板示例控件导出预览。只绘制工作区本身，不访问任何桌面窗口。
        static void ExportControls(Panel panel,bool dark) {
            var viewport=panel.Find<Grid>("SampleViewport");
            var canvas=new DrawingVisual();
            using(var pen=canvas.RenderOpen()) {
                pen.DrawRectangle(new VisualBrush(viewport),null,new Rect(0,0,516,290));
            }
            var target=new RenderTargetBitmap(1032,580,192,192,PixelFormats.Pbgra32);
            target.Render(canvas);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using(Stream s=File.Create(dark?@"build\ControlsNight.png":@"build\ControlsDay.png"))encoder.Save(s);
        }
        // 离线测试在独立临时文件里操作三个入口，绝不创建客户端或访问真实偏好。
        static void ClickHome(Panel panel,string name) {
            var button=panel.Find<Button>(name);
            Check(button.IsEnabled,name+" enabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void VerifyLauncher() {
            // 首次打开仅浏览启动页不会写入本机配置，也不会擅自开启壁纸。
            string fresh=Path.Combine(Path.GetFullPath("build"),"unsaved-"+Guid.NewGuid().ToString("N")+".json");
            using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var applied=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var panel=new Panel(signal,applied,fresh)){
                panel.OpenLauncher();
                Check(!File.Exists(fresh)&&panel.Find<Border>("BadgeOriginal").Visibility==Visibility.Visible,"fresh install is unmodified");
                Check(panel.Find<CheckBox>("Enabled").IsChecked==false,"fresh launch has no wallpaper");
                ClickHome(panel,"HomeSettings");
                Check(panel.Find<TextBlock>("PageHeading").Text=="普通壁纸"&&!File.Exists(fresh),"settings open without opting into wallpaper");
            }
            string file=Path.GetFullPath(@"build\verify-launch.json");
            string layer=Options.LayerPath(file);
            var baseOpt=new Options{Index=12,Enabled=true,Clear=true,ClearStrength=100,ClearFocus=0,
                TextContrast=2,Motion=true,MotionRate=15,MotionLevel=76,FastAdapter=true,MotionStyle=0};
            var glass=Options.NewLayer();glass.Index=10;glass.Dark=true;
            Check(baseOpt.Save(file)&&glass.Save(layer),"launch examples saved");
            string layerText=File.ReadAllText(layer);
            foreach(bool connected in new[]{false,true})foreach(bool busy in new[]{false,true}){
                Check(Panel.RouteHome(0,connected,busy)==(busy?Panel.HomeRoute.Wait:Panel.HomeRoute.Restore),"native routing");
                Check(Panel.RouteHome(1,connected,busy)==(busy?Panel.HomeRoute.Wait:connected?Panel.HomeRoute.ExplainOrdinary:Panel.HomeRoute.Studio),"ordinary routing");
                Check(Panel.RouteHome(2,connected,busy)==(busy?Panel.HomeRoute.Wait:connected?Panel.HomeRoute.Studio:Panel.HomeRoute.StartLayer),"transparent routing");
            }
            using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var applied=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var panel=new Panel(signal,applied,file)) {
                panel.OpenLauncher();
                Export(panel,@"build\Launch.png");
                Check(panel.Find<Grid>("StudioPage").Visibility==Visibility.Collapsed,"studio hidden on home");
                Check(panel.Find<Grid>("LaunchFrame").Visibility==Visibility.Visible,"home open");
                Check(panel.Find<TextBlock>("NowTitle").Text=="静夜冰湖","home artwork");
                Check(panel.Find<Border>("BadgeOrdinary").Visibility==Visibility.Visible,"ordinary selected");
                var backdrop=panel.SampleTarget() as Border;
                Check(backdrop!=null&&backdrop.Name=="MiniPaper"&&backdrop.Background is ImageBrush,"isolated cover only");
                Check(backdrop.Effect==null,"no pre-render loop in hidden launcher");
                panel.SetDesktopPresence(false);
                Check(panel.Find<Button>("OpenDesktop").Visibility==Visibility.Visible&&panel.Find<TextBlock>("ButtonLayered").Text=="透明启动","explicit launch when client is closed");
                Check(panel.Find<StackPanel>("QuickRow").Visibility==Visibility.Collapsed,"no control overlap");
                Export(panel,@"build\LaunchReady.png");
                panel.SetDesktopPresence(true);
                Check(panel.Find<Button>("OpenDesktop").Visibility==Visibility.Collapsed&&panel.Find<TextBlock>("ButtonLayered").Text=="查看启动说明","help only while client is active");
                Check(panel.Find<StackPanel>("QuickRow").Visibility==Visibility.Visible,"window controls return");
                foreach(string key in new[]{"Original","Ordinary","Layered"}) {
                    var entry=panel.Find<Button>("Pick"+key);
                    Check(entry.ActualWidth>=264 && entry.ActualHeight>=225,key+" is a whole card above gallery");
                    Check(panel.Find<ContentControl>("Preview"+key).ActualWidth>=234,key+" preview space");
                    Check(panel.Find<TextBlock>("Explain"+key).ActualHeight<=58,key+" copy fits");
                    Check(panel.Find<Border>("Action"+key).ActualHeight>=40,key+" action touch area");
                    Check(!String.IsNullOrWhiteSpace(AutomationProperties.GetName(entry)),key+" keyboard name");
                }
                // 已有普通实例时，透明入口显示明确说明，绝不改变配置或进入排队启动。
                ClickHome(panel,"PickLayered");
                Check(panel.Find<Grid>("GlassNotice").Visibility==Visibility.Visible&&panel.Find<Grid>("LaunchFrame").Visibility==Visibility.Visible,"launch blocked by running client");
                Export(panel,@"build\LaunchNotice.png");
                ClickHome(panel,"GlassNoticeOK");
                Check(Options.Load(file).Enabled&&File.ReadAllText(layer)==layerText,"blocked start leaves prefs unchanged");
                ClickHome(panel,"HomeNext");Check(Options.Load(file).Index==13,"home next wallpaper");
                ClickHome(panel,"HomePrevious");Check(Options.Load(file).Index==12,"home previous wallpaper");
                ClickHome(panel,"PickOriginal");
                var paused=Options.Load(file);
                Check(!paused.Enabled&&paused.Motion&&paused.Index==12&&paused.Level==100&&paused.FastAdapter&&paused.MotionLevel==76&&paused.MotionRate==15,"native preserves choices");
                Check(panel.Find<Border>("BadgeOriginal").Visibility==Visibility.Visible&&panel.Find<StackPanel>("QuickRow").Visibility==Visibility.Collapsed,"native state");
                Export(panel,@"build\LaunchPlain.png");
                ClickHome(panel,"HomeSettings");
                Check(panel.SampleTarget()==panel.Find<System.Windows.Controls.Image>("Preview"),"return to detailed preview surface");
                Check(!Options.Load(file).Enabled&&panel.Find<Grid>("LaunchFrame").Visibility==Visibility.Collapsed,"details without enabling");
                ClickHome(panel,"BackToLauncher");
                ClickHome(panel,"PickOrdinary");
                var again=Options.Load(file);
                Check(again.Enabled&&again.Index==12&&again.Clear&&again.ClearStrength==100&&again.TextContrast==2&&again.Motion&&again.MotionRate==15&&again.FastAdapter,"restore previous wallpaper");
                Check(panel.Find<Grid>("StudioPage").Visibility==Visibility.Visible,"ordinary settings reachable");
                Check(File.ReadAllText(layer)==layerText,"ordinary cannot change layer");
                // 已连接分层的样例验证恢复与普通模式的双开保护。
                string ordinaryText=File.ReadAllText(file);
                panel.SwitchStudio(true);
                ClickHome(panel,"BackToLauncher");
                Export(panel,@"build\LaunchLayered.png");
                Check(panel.Find<Border>("BadgeLayered").Visibility==Visibility.Visible,"layer selected");
                ClickHome(panel,"PickOrdinary");
                Check(panel.Find<Grid>("GlassNotice").Visibility==Visibility.Visible&&panel.Find<TextBlock>("GlassNoticeTitle").Text.Contains("透明分层"),"ordinary blocked when layered");
                ClickHome(panel,"GlassNoticeOK");ClickHome(panel,"PickOriginal");
                Check(!Options.Load(layer,true).Enabled&&File.ReadAllText(file)==ordinaryText,"native on connected layer");
                ClickHome(panel,"PickLayered");
                Check(Options.Load(layer,true).Enabled&&panel.Find<Grid>("StudioPage").Visibility==Visibility.Visible,"active layer restored in place");
                Check(Options.Load(layer,true).Index==10&&File.ReadAllText(file)==ordinaryText,"layer cannot change ordinary");
            }
        }
        // 以独立测试目录里的偏好核对所有缩略图和悬停预览。测试不显示文件对话框或接触真实桌面。
        static void VerifyGallery() {
            string path=Path.GetFullPath(@"build\verify-pictures.json");
            string separate=Options.LayerPath(path);
            var current=new Options{Index=12,Enabled=true,Clear=true,ClearStrength=100,ClearFocus=0,
                TextContrast=2,Motion=true,MotionLevel=76,MotionRate=15,FastAdapter=true};
            var second=Options.NewLayer();
            Check(current.Save(path)&&second.Save(separate),"gallery profiles prepared");
            string before=File.ReadAllText(path),independent=File.ReadAllText(separate);
            using(var s=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var a=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var p=new Panel(s,a,path)){
                p.OpenLauncher();
                var shelf=p.Find<System.Windows.Controls.Primitives.UniformGrid>("GalleryGrid");
                var group=p.Find<Grid>("GalleryArea");
                var footer=p.Find<Grid>("HomeFooter");
                var modes=p.Find<Grid>("ModeCards");
                Export(p,@"build\GalleryAll.png");
                Check(shelf.Children.Count==Art.Count&&shelf.Rows==2&&shelf.Columns==7,"all 14 slots visible together");
                Check(group.TranslatePoint(new System.Windows.Point(0,0),modes).Y>modes.ActualHeight,"gallery below modes");
                Check(footer.TranslatePoint(new System.Windows.Point(0,0),group).Y>group.ActualHeight,"gallery clears footer");
                Check(p.GalleryItem(Art.Local).Tag as string=="empty","local import ready");
                int expected=Art.Landscapes;
                var unique=new HashSet<string>();
                for(int k=0;k<Art.Count;k++){
                    int index=k==Art.Count-1?Art.Local:expected;
                    var tile=p.GalleryItem(index);
                    Check(tile!=null&&shelf.Children[k]==tile&&tile.Visibility==Visibility.Visible,"tile order "+index);
                    Check(tile.ActualWidth>=106&&tile.ActualHeight>=74,"tile size "+index);
                    Check(unique.Add(AutomationProperties.GetName(tile)),"unique label "+index);
                    Check((tile.Tag as string=="chosen")== (index==12),"exactly one check mark "+index);
                    var pos=tile.TranslatePoint(new System.Windows.Point(),shelf);
                    Check(pos.X>=0&&pos.Y>=0&&pos.X+tile.ActualWidth<=shelf.ActualWidth+1&&pos.Y+tile.ActualHeight<=shelf.ActualHeight+1,"tile in viewport "+index);
                    if(index==Art.Local)continue;
                    var caption=(TextBlock)tile.Template.FindName("TileName",tile);
                    var text=new TextBlock{Text=caption.Text,FontFamily=caption.FontFamily,FontWeight=caption.FontWeight,FontSize=caption.FontSize};
                    text.Measure(new System.Windows.Size(Double.PositiveInfinity,Double.PositiveInfinity));
                    Check(!String.IsNullOrEmpty(caption.Text)&&caption.ActualWidth+1>=text.DesiredSize.Width,"title fits "+index);
                    var tip=tile.ToolTip as ToolTip;
                    Check(tip!=null&&tip.Placement==System.Windows.Controls.Primitives.PlacementMode.Top,"hover preview available "+index);
                    tip.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));
                    var zoom=(Border)((StackPanel)((Border)tip.Content).Child).Children[0];
                    var pixels=((ImageBrush)zoom.Background).ImageSource as BitmapSource;
                    Check(pixels!=null&&pixels.IsFrozen&&pixels.PixelWidth==688,"high resolution hover preview "+index);
                    tip.RaiseEvent(new RoutedEventArgs(ToolTip.ClosedEvent));
                    Check(zoom.Background==tile.Background,"release preview "+index);
                    expected=CurrentWindow.Step(index,1);
                }
                // 浏览所有分类和预览不得写入任何一套偏好，也不能修改当前图。
                string[] buttons={"GallerySnow","GalleryBase","GalleryVanGogh"};
                int[][] members={new[]{10,11,12,13},new[]{0,1,2,3},new[]{5,6,7,8,9}};
                for(int t=0;t<buttons.Length;t++){
                    ClickHome(p,buttons[t]);
                    Export(p,@"build\"+buttons[t]+".png");
                    Check(shelf.Columns==members[t].Length&&shelf.Rows==1,"one row of larger works "+t);
                    Check(p.Find<Button>("GalleryChoose").Visibility==Visibility.Visible,"import from category "+t);
                    Check(p.Find<StackPanel>("GalleryActions").TranslatePoint(new System.Windows.Point(),p.Find<Button>("GalleryVanGogh")).X>p.Find<Button>("GalleryVanGogh").ActualWidth,"gallery tools fit "+t);
                    for(int n=0;n<Art.Count;n++){
                        bool shown=Array.IndexOf(members[t],n)>=0;
                        var tile=p.GalleryItem(n);
                        Check((tile.Visibility==Visibility.Visible)==shown,"filter membership "+t+" "+n);
                        if(shown)Check(tile.ActualWidth>=155&&tile.ActualHeight>=148,"large artwork "+n);
                    }
                }
                Check(before==File.ReadAllText(path)&&independent==File.ReadAllText(separate),"browse without application or save");
                // 点击作品不离开启动页，快捷换图与详情页能看到一致的结果。
                p.GalleryItem(6).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(p.Find<Grid>("LaunchFrame").Visibility==Visibility.Visible&&p.Find<TextBlock>("NowTitle").Text=="星月夜","click remains in gallery");
                Check(shelf.Columns==5&&p.GalleryItem(6).Tag as string=="chosen","stay in current group");
                ClickHome(p,"HomePrevious");ClickHome(p,"HomePrevious");
                Check(Options.Load(path).Index==3&&shelf.Columns==7&&p.GalleryItem(3).Tag as string=="chosen","external cycle reveals new selection");
                ClickHome(p,"GalleryAll");
                for(int i=0;i<Art.Count;i++){
                    if(i==Art.Local)continue;
                    p.GalleryItem(i).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var o=Options.Load(path);
                    Check(o.Index==i&&o.Enabled&&o.Motion&&o.FastAdapter&&o.MotionRate==15&&o.MotionLevel==76&&o.Level==100&&o.TextContrast==2,"choose without losing motion "+i);
                    Check(p.GalleryItem(i).Tag as string=="chosen"&&p.Find<TextBlock>("NowTitle").Text==AutomationProperties.GetName(p.GalleryItem(i)),"active tile and title "+i);
                }
                Check(independent==File.ReadAllText(separate),"ordinary selection leaves layer alone");
                ClickHome(p,"PickOriginal");
                Check(p.GalleryItem(13).Tag as string!="chosen"&&!Options.Load(path).Enabled,"paused selection hidden");
                p.GalleryItem(13).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Options.Load(path).Enabled&&p.GalleryItem(13).Tag as string=="chosen","restore same image with one click");
                p.GalleryItem(12).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ClickHome(p,"HomeSettings");
                Check(p.Find<TextBlock>("ArtName").Text=="静夜冰湖"&&p.Find<Grid>("Mountains").Visibility==Visibility.Visible,"details match current group");
                p.SwitchStudio(true);p.OpenLauncher();
                var savedOrdinary=File.ReadAllText(path);
                ClickHome(p,"GallerySnow");p.GalleryItem(11).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Options.Load(separate,true).Index==11&&savedOrdinary==File.ReadAllText(path),"layer changes independent");
            }
            // 使用项目内图片模拟已经导入的本地槽位，验证重启、暂停恢复与隐私。
            current.Custom=Path.GetFullPath(@"art\Aurora.png");
            current.Index=12;current.Enabled=false;
            Check(current.Save(path),"stored local slot");
            using(var s=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var a=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var p=new Panel(s,a,path)){
                p.OpenLauncher();
                var local=p.GalleryItem(Art.Local);
                Check(local.Background is ImageBrush&&local.ToolTip is ToolTip&&local.Tag as string=="paper","saved local image available");
                Check(p.Find<Button>("GalleryChoose").Content.ToString()=="更换本地图片","replace local image entry");
                local.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var o=Options.Load(path);
                Check(o.Enabled&&o.Index==Art.Local&&o.Custom==current.Custom&&o.Motion,"user image selected");
                Check(local.Tag as string=="chosen"&&p.Find<TextBlock>("NowTitle").Text=="本地图片","no local path exposed on card");
            }
        }
        // 检查明暗主题、字体、时间边界以及设置保存的往返一致性。
        [STAThread]
        static int Main(string[] args) {
            try {
                VerifyLauncher();
                VerifyGallery();
                if(Array.IndexOf(args,"--launcher")>=0){Console.WriteLine("PASS "+count+" launcher checks.");return 0;}
                string file=Path.GetFullPath(@"build\verify.json");
                var config=new Options { Night=true, Index=1, Strength=36, Focus=88, Blur=7 };
                Check(config.Save(file),"Save");
                var o=Options.Load(file);
                Check(o.Night && o.Index==1 && o.Strength==36 && o.Focus==88 && o.Blur==7,"load");
                // 验证旧版参数和新上限的读写，并确保其他选项不会随保存重置。
                foreach(int strength in new[]{1,29,45,46,75,99,100}) {
                    config.Strength=strength;
                    Check(config.Save(file),"save strength");
                    var loaded=Options.Load(file);
                    Check(loaded.Strength==strength && loaded.Focus==88 && loaded.Index==1 && loaded.Night,"load strength");
                }
                Check(o.NightAt(new DateTime(2025,1,1,22,0,0)) && o.NightAt(new DateTime(2025,1,1,6,59,59)) &&
                      !o.NightAt(new DateTime(2025,1,1,7,0,0)) && !o.NightAt(new DateTime(2025,1,1,21,59,59)),"night");
                File.WriteAllText(file,"{\"Strength\":999}");
                Check(Options.Load(file).Strength==29,"bad value");
                // 在最大浓度下确认外侧不透明，中央与夜间淡化仍按设定生效。
                using(var sample=new Art(0,""))
                using(var full=sample.Render(640,360,100,0,68,false))
                using(var night=sample.Render(640,360,100,0,68,true)) {
                    Check(full.GetPixel(4,4).A==255,"maximum opacity");
                    Check(full.GetPixel(320,180).A>=80 && full.GetPixel(320,180).A<=83,"maximum focus");
                    Check(night.GetPixel(4,4).A>=164 && night.GetPixel(4,4).A<=167,"maximum night");
                }
                File.WriteAllText(file,"foo");
                Check(Options.Load(file).Index==0,"bad data");
                // 保护模式保持每一个像素可透视，覆盖顶部、侧栏、输入区、代码区域和中央。
                using(var painting=new Art(6,"")) {
                    foreach(bool dark in new[]{false,true}) foreach(bool reduced in new[]{false,true}){
                        int cap=dark ? 71 : 84;
                        using(var result=Clarity.Render(painting,400,244,100,0,68,reduced,dark)) {
                            int hi=0,lo=255;
                            for(int y=0;y<result.Height;y++) for(int x=0;x<result.Width;x++) {
                                int a=result.GetPixel(x,y).A;
                                hi=Math.Max(hi,a);lo=Math.Min(lo,a);
                            }
                            Check(hi<=cap && lo<hi && hi>0,"workspace alpha");
                            Check(reduced ? hi<cap : hi==cap, "dark and day limits");
                        }
                    }
                }
                var json=new JavaScriptSerializer();
                // 在全部内置图的明暗模式中确认叠加比例单调下降，主要与次要示例文字的对比度均提高。
                for(int id=0;id<Art.Count;id++){
                    if(id==Art.Local) continue;
                    using(var painting=new Art(id,"")) foreach(bool dark in new[]{false,true}){
                        int paper=dark?0x181818:0xF5F3EE, ink=dark?0xFFFFFF:0x1D1B16, secondary=dark?0xACACAC:0x605F5C;
                        // 用全幅画布检查每张图四周和中央的一致性、明暗主题与夜间减淡。
                        using(var band=Clarity.Render(painting,480,270,100,0,0,false,dark,2,true))
                        using(var nightBand=Clarity.Render(painting,480,270,100,0,0,true,dark,2,true)) {
                            int alpha=band.GetPixel(40,120).A;
                            Check(alpha>0&&alpha<=(dark?51:64)&&nightBand.GetPixel(40,120).A<alpha,"full contrast limit "+id);
                            Check(band.GetPixel(479,269).A==alpha&&band.GetPixel(240,135).A==alpha&&band.GetPixel(0,0).A==alpha,"four sides and center "+id);
                            Check(Contrast(band,ink,paper)>7,"full text contrast "+id);
                        }
                        using(var original=Clarity.Render(painting,320,242,100,0,0,false,dark,0))
                        using(var medium=Clarity.Render(painting,320,242,100,0,0,false,dark,1))
                        using(var high=Clarity.Render(painting,320,242,100,0,0,false,dark,2)) {
                            double a=Contrast(original,ink,paper),b=Contrast(medium,ink,paper),c=Contrast(high,ink,paper);
                            Check(b>a && c>=b,"text contrast "+id+" "+dark);
                            Check(Contrast(medium,secondary,paper)>Contrast(original,secondary,paper),"secondary "+id);
                            bool monotone=true;
                            for(int y=0;y<242;y+=7)for(int x=0;x<320;x+=7)
                                if (medium.GetPixel(x,y).A>original.GetPixel(x,y).A || high.GetPixel(x,y).A>medium.GetPixel(x,y).A)monotone=false;
                            Check(monotone,"preserve foreground");
                            if(id==6 && !dark) Console.WriteLine("Light Starry: original={0:F2}, enhanced={1:F2}, black ink enhanced={2:F2}, strong={3:F2}",a,b,Contrast(medium,0,paper),c);
                        }
                    }
                }
                for(int n=0;n<Art.Count;n++) foreach (var dark in new[]{false,true}) foreach (var serif in new[]{false,true}) {
                    string raw=Palette.Theme(n,dark,serif);
                    var theme=json.Deserialize<Dictionary<string,object>>(raw.Substring("codex-theme-v1:".Length));
                    Check(theme["variant"].ToString()==(dark?"dark":"light") && raw.Contains("SimSun")==serif,"palette");
                }
                // 检查实际安装路径和排除命令行工具，确保不会覆盖任意同名进程。
                const string prefix=@"C:\Program Files\WindowsApps\OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0\app\";
                Check(Overlay.IsCodexPath(prefix+"ChatGPT.exe"),"installed");
                Check(!Overlay.IsCodexPath(prefix+@"resources\codex.exe") && !Overlay.IsCodexPath(@"D:\ChatGPT.exe"),"unrelated");
                for (int n=0; n<Art.Count; n++) {
                    // 自定义槽位单独由本地图片解码，读取结果和内置图统一检查。
                    using (var art=new Art(n,Path.GetFullPath(@"art\Blossom.png")))
                    using (var day=art.Render(960,540,29,0,68,false))
                    using (var dim=art.Render(960,540,29,14,68,true)) {
                        int rim=day.GetPixel(2,2).A, center=day.GetPixel(550,310).A;
                        Check(rim>=72 && rim<=76 && center>=21 && center<=26,"alpha");
                        Check(dim.GetPixel(2,2).A<rim && dim.GetPixel(550,310).A<center,"dim");
                    }
                }
                // 预览和控件事件在独立测试设置中运行，不覆盖实际用户偏好。
                var app=new Application();
                Check(new Options().Save(file),"reset");
                using (var e1=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var e2=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var panel=new Panel(e1,e2,file)) {
                    Export(panel,@"build\Panel.png");
                    var tiles=panel.Find<Grid>("Thumbs");
                    Check(tiles.Children.Count==5,"library");
                    foreach(Button button in tiles.Children) {
                        var stack=(StackPanel)button.Content;
                        var label=(TextBlock)stack.Children[1];
                        Check(label.ActualHeight>=13 && stack.ActualHeight>=72,"tile cut");
                        if (button != tiles.Children[4]) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    // 验证新旧图库切换不替换当前壁纸，作品预览保持正确的构图与题名。
                    panel.Find<Button>("PainterTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var vg=panel.Find<Grid>("Paintings");
                    Check(vg.Children.Count==5 && vg.Visibility==Visibility.Visible && tiles.Visibility==Visibility.Collapsed,"painting gallery");
                    Check(panel.Find<TextBlock>("ArtName").Text=="青绿千里","browse only");
                    panel.Find<Button>("ModeRaw").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var titles=new string[] {"盛开的杏花","星月夜","麦田与丝柏","鸢尾花","罗讷河上的星夜"};
                    for(int k=0;k<5;k++){
                        var tile=(Button)vg.Children[k];
                        tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var image=panel.Find<System.Windows.Controls.Image>("Preview");
                        Check(panel.Find<TextBlock>("ArtName").Text==titles[k],"title");
                        Check(image.Stretch==Stretch.Uniform && image.Source.Width/image.Source.Height<1.33,"raw view");
                        Check(panel.Find<TextBlock>("ArtMeta").Text.Contains("博物馆"),"museum");
                        // 通过本地保存入口完成写入后再导出预览，避免显示瞬时的保存提示。
                        if (k==0 || k==1) {
                            panel.Find<Button>("Done").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Export(panel,k==0?@"build\Collection.png":@"build\Starry.png");
                        }
                        Check(((StackPanel)tile.Content).ActualHeight>=72,"gallery layout");
                        Check(panel.Find<TextBlock>("ArtMeta").ActualWidth+panel.Find<TextBlock>("ArtName").ActualWidth<337,"heading width");
                    }
                    panel.Find<Button>("ModeDark").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<System.Windows.Controls.Image>("Preview").Stretch==Stretch.Fill,"wallpaper preview");
                    panel.Find<Button>("BaseTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(tiles.Visibility==Visibility.Visible && vg.Visibility==Visibility.Collapsed,"back");
                    // 检查面板滑块真实可达上下界，避免只改标签但未改变设置范围。
                    var strengthControl=panel.Find<Slider>("Strength");
                    Check(strengthControl.Minimum==1 && strengthControl.Maximum==100,"slider range");
                    strengthControl.Value=100;
                    Check(panel.Find<TextBlock>("StrengthText").Text=="100%","slider ceiling");
                    strengthControl.Value=1;
                    Check(panel.Find<TextBlock>("StrengthText").Text=="1%","slider minimum");
                    panel.Find<Slider>("Strength").Value=41;
                    panel.Find<Slider>("Blur").Value=13;
                    var switcher=panel.Find<CheckBox>("ScrollFirst");
                    Check(switcher.IsChecked==true&&panel.Find<Slider>("Focus").Value==68,"default whole window");
                    Check(panel.Find<Slider>("Focus").Minimum==0&&panel.Find<Slider>("Focus").Maximum==100,"full fade control");
                    switcher.IsChecked=false;switcher.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    Check(panel.Find<Slider>("Focus").Value==68&&panel.Find<Slider>("Focus").Maximum==100,"original fade restored");
                    panel.Find<Slider>("Focus").Value=77;
                    Check(panel.Find<TextBlock>("StrengthText").Text=="41%" && panel.Find<TextBlock>("BlurText").Text=="13"
                            && panel.Find<TextBlock>("FocusText").Text=="77%","sliders");
                    switcher.IsChecked=true;switcher.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    Check(panel.Find<Slider>("Focus").Value==77&&Options.Load(file).Focus==77,"renderer toggle keeps fade");
                    panel.Find<Button>("Default").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<Slider>("Strength").Value==29 && panel.Find<Slider>("Blur").Value==0 &&
                          panel.Find<Slider>("Focus").Value==68 && switcher.IsChecked==true,"reset sliders");
                    panel.Find<Button>("Native").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<Grid>("Dialog").Visibility==Visibility.Visible,"dialog");
                    panel.Find<Button>("Back").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<Grid>("Dialog").Visibility==Visibility.Collapsed,"close dialog");
                }
                Check(Options.Load(file).Index==9,"save selection");
                // 从磁盘重新加载最后一张作品，确保再次启动后自动显示正确分组。
                using (var e1=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var e2=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var panel=new Panel(e1,e2,file)) {
                    Check(panel.Find<Grid>("Paintings").Visibility==Visibility.Visible &&
                            panel.Find<TextBlock>("ArtName").Text=="罗讷河上的星夜","restore painting");
                }
                // 用独立的满档示例导出设置面板，不访问实际聊天窗口。
                File.WriteAllText(file,"{\"Strength\":45,\"Focus\":68,\"Enabled\":true,\"Index\":6,\"Blur\":0}");
                var upgraded=Options.Load(file);
                var animatedSize=Overlay.TextureSize(2560,1440,true,true);
                Check(animatedSize.Width==1280&&animatedSize.Height==720,"motion pixel budget");
                Check(Overlay.TextureSize(2560,1440,false,true).Width==2560,"compatibility renderer still uses physical size");
                Check(Overlay.TextureSize(540,820,true,true).Height==820,"small split view stays native");
                Check(upgraded.ScrollFirst,"upgrade to full window");
                Check(!upgraded.Motion&&upgraded.FastAdapter&&upgraded.MotionRate==15&&upgraded.MotionLevel==76&&upgraded.MotionStyle==0,
                    "old preferences keep saved picture and default to performance mode");
                // 非法动效参数只回退相应字段，配置损坏不替换原有壁纸。
                File.WriteAllText(file,"{\"Strength\":45,\"Focus\":68,\"Enabled\":true,\"Index\":6,\"Blur\":0,\"Motion\":true,\"MotionRate\":200,\"MotionStyle\":42,\"MotionLevel\":-6}");
                var repaired=Options.Load(file);
                Check(repaired.Index==6&&repaired.Motion&&repaired.MotionRate==15&&repaired.MotionStyle==0&&repaired.MotionLevel==76,"invalid motion fields");
                Check(!Options.Load(file,true).Motion,"layer profile cannot enable foreground animation");
                Check(upgraded.Save(file),"restore legacy migration fixture");
                upgraded.ScrollFirst=false;
                Check(upgraded.TextContrast==1,"contrast migration");
                Check(!upgraded.Clear && upgraded.Level==45 && upgraded.Fade==68,"old mode preserved");
                upgraded.Clear=true;
                Check(upgraded.Level==100 && upgraded.Fade==0,"upgrade preset");
                Check(upgraded.Save(file),"example preset");
                using (var e1=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var e2=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var panel=new Panel(e1,e2,file)) {
                    Check(panel.Find<TextBlock>("StrengthText").Text=="100%" &&
                        panel.Find<TextBlock>("FocusText").Text=="0%","read new range in panel");
                    Check(panel.Find<CheckBox>("ClearMode").IsChecked==true,"restore clarity");
                    Export(panel,@"build\StarryPreview.png");
                    var pair=panel.Find<Button>("Native");
                    var card=(FrameworkElement)((FrameworkElement)pair.Parent).Parent;
                    Check(pair.TranslatePoint(new System.Windows.Point(0,pair.ActualHeight),card).Y<=card.ActualHeight-3,"settings within card");
                    Check(pair.TranslatePoint(new System.Windows.Point(0,pair.ActualHeight),(FrameworkElement)pair.Parent).Y<=((FrameworkElement)pair.Parent).ActualHeight,"no settings clipping");
                    Check(panel.Find<Grid>("ContrastRow").Visibility==Visibility.Visible,"contrast choices");
                    panel.Find<Button>("Tone2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<TextBlock>("FocusNote").Text.Contains("小字"),"change contrast");
                    // 反复切换入口。普通模式仍要记住早先的 45% 和 68%。
                    var toggle=panel.Find<CheckBox>("ClearMode");
                    toggle.IsChecked=false; toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    Check(panel.Find<Grid>("ContrastRow").Visibility==Visibility.Collapsed,"ordinary mode unaffected");
                    Check(panel.Find<Slider>("Strength").Value==45 && panel.Find<Slider>("Focus").Value==68,"original values restored");
                    toggle.IsChecked=true; toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    Check(panel.Find<Slider>("Strength").Value==100 && panel.Find<Slider>("Focus").Value==0,"clarity values restored");
                    panel.Find<Slider>("Strength").Value=89;
                    panel.Find<Slider>("Focus").Value=31;
                }
                var saved=Options.Load(file);
                Check(saved.TextContrast==2,"remember strong contrast");
                saved.TextContrast=0;
                Check(saved.Save(file) && Options.Load(file).TextContrast==0,"zero contrast stays zero");
                Check(saved.Clear && saved.Level==89 && saved.Fade==31 && saved.Strength==45 && saved.Focus==68,"independent settings");
                // 检查匿名通道作用域。只允许本程序启动的本地工作区，不向外部标签、预热页或登录页应用。
                Check(StyleChannel.IsWorkspace("app://-/index.html?restoreLastRoute=1"),"app origin");
                foreach (string disallowed in new[]{"https://chatgpt.com/","app://fs/private.png","app://-/graphics-prewarmer.html","app://-/login","app://-@example.org/","file:///test","about:blank","app://-/detached-window.html"})
                    Check(!StyleChannel.IsWorkspace(disallowed),"reject external");
                var layerPath=Options.LayerPath(file);
                // 各版旧设置都迁移到同一静态样式，普通模式的模糊仍独立保存。
                foreach(var flag in new[]{"",",\"SmoothScroll\":true",",\"SmoothScroll\":false"}) {
                    File.WriteAllText(layerPath,"{\"Enabled\":true,\"Index\":10,\"Dark\":true,\"Strength\":94,\"Focus\":78,\"Blur\":18,\"Anchor\":0"+flag+"}");
                    var migrated=Options.Load(layerPath,true);
                    Check(migrated.ScrollFirst,"upgrade layered mode");
                    Check(migrated.Index==10&&migrated.Anchor==0&&migrated.Strength==94&&migrated.Focus==78&&migrated.Blur==0,"migrate layer");
                    Check(Options.Load(layerPath,false).Blur==18,"preserve independent overlay setting");
                    Check(migrated.Save(layerPath)&&!File.ReadAllText(layerPath).Contains("SmoothScroll")&&Options.Load(layerPath,true).Blur==0,"retire old flags");
                }
                Check(Options.NewLayer().Save(layerPath),"create separate theme");
                Check(Options.Load(layerPath,true).Index==10 && Options.Load(file).Index==6,"separate startup settings");
                // 所有壁纸使用同一个静态样式生成器，无外部引用、无用户路径和脚本。
                var maker=new LayerTheme();
                // 模拟高分屏、窄窗与桌面缩放。只缩放纹理，切换后端不改变窗口尺寸。
                foreach(int width in new[]{240,425,768,1280,1920,2560,3840,7680,16384}){
                    foreach(int height in new[]{240,720,1080,1440,2160}){
                        var output=Overlay.TextureSize(width,height,false);
                        var sample=Overlay.TextureSize(width,height,true);
                        Check(output.Width==width&&output.Height==height,"native compatibility");
                        Check(sample.Width<=width&&sample.Height<=height&&sample.Width<=1920&&sample.Height<=1920,"texture budget");
                        Check(Math.Abs((double)sample.Width*height-(double)sample.Height*width)<=(width+height)*.51,"preserve ratio");
                    }
                }
                var texture=Overlay.TextureSize(2560,1440,true);
                Check(texture.Width==1600&&texture.Height==900,"1600x900 scaled to 2560x1440");
                Console.WriteLine("2560x1440 coverage, GPU texture {0}x{1}",texture.Width,texture.Height);
                foreach(int index in new[]{0,1,2,3,4,5,6,7,8,9,10,11,12,13}) {
                    var native=Options.NewLayer();
                    native.Index=index;
                    native.Custom=Path.GetFullPath(@"art\Aurora.png");
                    foreach(bool dark in new[]{true,false}) {
                        native.Dark=dark;
                        string css=maker.Style(native,false,false);
                        Check(!css.Contains("@@")&&!css.Contains("@import")&&!css.Contains("http:")&&!css.Contains("https:")&&!css.Contains("javascript:")&&!css.Contains(native.Custom),"local CSS");
                        Check(css.Contains("data:image/jpeg;base64,/9j/")&& css.Contains("data-app-shell-frame") && css.Contains("backdrop-filter"),"complete CSS");
                        Check(css.Contains("color-scheme: "+(dark?"dark":"light")) && css.Contains("background: var(--hj-page)"),"style values");
                        CheckMinimal(maker,native,css);
                        if(index==10) {
                            CheckControlContrast(css,dark);
                            File.WriteAllText(dark?@"build\night.css":@"build\day.css",css);
                            // 最亮和最暗的壁纸也不改变这些控件的实色底及文字。
                            native.Strength=100;native.Focus=60;
                            string bright=maker.Style(native,false,false);
                            native.Strength=1;native.Focus=96;
                            string dim=maker.Style(native,true,false);
                            Check(ImageData(bright,"jpeg")!=ImageData(dim,"jpeg") && ImageData(dim,"jpeg")!=ImageData(css,"jpeg"),"single precomposed brightness");
                            foreach(string role in new[]{"ink","soft","control","hover","muted","select","action","action-hover","reverse","ring-track","ring-base","context-arc","limit-arc","limit-low","reserve-arc"})
                                Check(RoleLuma(bright,role)==RoleLuma(css,role)&&RoleLuma(dim,role)==RoleLuma(css,role),"static "+role);
                            native.Strength=94;native.Focus=78;
                        }
                    }
                    native.Enabled=false;
                    Check(maker.Style(native,false,false)=="","no style on pause");
                }
                // 同一窗口切换不启动 Codex，轮播恰好遍历 13 张内置图并跳过文件选择入口。
                int position=Art.Landscapes;
                var visits=new HashSet<int>();
                for(int k=0;k<Art.Count-1;k++) {
                    int next=CurrentWindow.Step(position,1);
                    Check(next!=Art.Local && visits.Add(next),"gallery cycles once");
                    Check(CurrentWindow.Step(next,-1)==position,"previous reverses next");
                    position=next;
                }
                Check(position==Art.Landscapes && visits.Count==13,"full loop");
                // 固定时间线模拟分屏。前台不变时一分钟内只需低频复核，切换与主动操作无需等待。
                var foreground=new CurrentWindow.ForegroundCheck();
                int scans=0;
                for(int tick=0;tick<60000;tick+=480)
                    if(foreground.ShouldScan(42,new IntPtr(74),74,tick,false))scans++;
                Check(scans==8,"bounded foreground checks");
                Check(foreground.ShouldScan(42,new IntPtr(74),74,60000,true),"manual check");
                Check(foreground.ShouldScan(42,new IntPtr(75),74,60001,false),"different foreground");
                Check(foreground.ShouldScan(42,new IntPtr(75),92,60002,false),"reused window handle");
                Check(!foreground.ShouldScan(42,new IntPtr(101),42,60003,false),"active layer needs no search");
                Check(foreground.ShouldScan(42,new IntPtr(75),92,60004,false),"return to browser");
                Check(!foreground.ShouldScan(0,IntPtr.Zero,0,60005,false),"no search after exit");
                Check(foreground.ShouldScan(43,new IntPtr(75),92,60006,false),"new layer identity");
                Check(!foreground.ShouldScan(43,new IntPtr(75),92,60007,false),"reuse stable result");
                Console.WriteLine("Fixed 60s split-screen test: {0} scans per 125 checks.",scans);
                foreach(bool request in new[]{true,false})foreach(bool service in new[]{true,false})foreach(bool client in new[]{true,false})
                    Check(CurrentWindow.CanStart(request,service,client)==(request&&!service&&!client),"no dual launch");
                // 只测试决定逻辑，用计数器代替启动操作。没有打开客户端、退出监听或延迟回调。
                foreach(bool busy in new[]{true,false})foreach(bool connected in new[]{true,false})foreach(bool running in new[]{true,false}){
                    int notices=0,starts=0;
                    Panel.DispatchManualStart(busy,connected,running,delegate{notices++;},delegate{starts++;});
                    Check(starts==(!busy&&!connected&&!running?1:0),"start requires explicit free session");
                    Check(notices==(!busy&&(connected||running)?1:0),"existing session gets clear feedback");
                }
                // 测试通过显式选择模拟的渲染路径，不连接任何活动 Codex 实例。
                using (var e1=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var e2=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var panel=new Panel(e1,e2,file)) {
                    panel.SwitchStudio(true);
                    Check(panel.Find<TextBlock>("ArtName").Text=="极光雪山" && panel.Find<Slider>("Focus").Minimum==60,"default layer");
                    Check(panel.Find<Grid>("Mountains").Children.Count==5 && panel.Find<Grid>("Mountains").Visibility==Visibility.Visible,"nature gallery");
                    Check(panel.Find<Button>("Native").Content.ToString()=="重新应用当前壁纸","no multi-window control");
                    Export(panel,@"build\LayerHome.png");
                    var fast=panel.Find<CheckBox>("ScrollFirst");
                    var group=panel.Find<StackPanel>("ScrollControl");
                    var heading=panel.Find<TextBlock>("PageHeading");
                    var reset=panel.Find<Button>("Default");
                    Check(fast.IsChecked==true&&fast.IsEnabled,"layer defaults to wallpaper");
                    Check(group.TranslatePoint(new System.Windows.Point(0,0),heading).X>heading.ActualWidth &&
                          group.TranslatePoint(new System.Windows.Point(group.ActualWidth,0),reset).X<0,"switch fits header");
                    panel.Find<Button>("SampleRead").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<Border>("SampleBackdrop").Background==System.Windows.Media.Brushes.Transparent,"photo under transcript");
                    fast.IsChecked=false;fast.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    panel.Find<Button>("SampleRead").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!Options.Load(layerPath,true).ScrollFirst&&panel.Find<Border>("SampleBackdrop").Background.Opacity<1,"layer transparency restored");
                    Export(panel,@"build\LayerFull.png");
                    fast.IsChecked=true;fast.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    panel.Find<Button>("SampleHome").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(Options.Load(layerPath,true).ScrollFirst&&!Options.Load(file).ScrollFirst,"two mode switches independent");
                    // 确认极简面板没有毛玻璃控件，首页没有额外阅读层。校验窄栏宽度及设置布局。
                    var blurSlider=panel.Find<Slider>("Blur");
                    Check(blurSlider.Visibility==Visibility.Collapsed && panel.Find<Grid>("BlurRow").Visibility==Visibility.Collapsed,"hide blur on layered panel");
                    Check(panel.Find<TextBlock>("ClearLabel").Text=="极简壁纸","simple label");
                    Check(panel.Find<Border>("SampleBackdrop").Visibility==Visibility.Collapsed,"clear landing");
                    Check(panel.Find<TextBlock>("ClearNote").ActualWidth+4<=panel.Find<Button>("LayerHelp").TranslatePoint(new System.Windows.Point(0,0),panel.Find<TextBlock>("ClearNote")).X,"setting fits");
                    Check(panel.Find<Slider>("Strength").Value==94 && panel.Find<Slider>("Focus").Value==78 && blurSlider.Value==0,"simple controls unchanged");
                    panel.Find<Button>("SampleRead").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Export(panel,@"build\LayerRead.png");
                    Check(panel.Find<Border>("SampleSheet").Visibility==Visibility.Visible,"read sheet");
                    Check(panel.Find<Border>("SampleBackdrop").Visibility==Visibility.Visible&&panel.Find<Border>("SampleSheet").Background==System.Windows.Media.Brushes.Transparent,"only one static reading area");
                    panel.Find<Button>("SampleCode").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Export(panel,@"build\LayerCode.png");
                    Check(panel.Find<Border>("SampleEditor").Visibility==Visibility.Visible,"editor");
                    // 离线选区预览支持切换明暗、改变选中文字、展开及收起示例。不会连接客户端。
                    panel.Find<Button>("SampleContrast").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var previewBox=panel.Find<TextBox>("SampleSelection");
                    var review=panel.Find<Button>("SampleReview");
                    var detail=panel.Find<TextBlock>("SampleDetail");
                    Check(previewBox.IsReadOnly&&previewBox.SelectedText=="极光照亮了山脊","sample has preset selection");
                    Check(panel.Find<Border>("SampleEditor").Visibility==Visibility.Collapsed,"contrast sample independent of code");
                    foreach(bool dark in new[]{true,false}) {
                        panel.Find<Button>(dark?"ModeDark":"ModeLight").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var colors=new LayerTheme.Controls(dark);
                        Export(panel,dark?@"build\LayerControls.png":@"build\LayerControlsLight.png");
                        ExportControls(panel,dark);
                        // 只核对离线示例卡片。分层配色与 UI 共用色板，切换明暗不能让进度圈消失或挤压输入文本。
                        var context=panel.Find<StackPanel>("ContextSample");
                        var quota=panel.Find<StackPanel>("QuotaSample");
                        var placeholder=panel.Find<TextBlock>("SamplePlaceholder");
                        Check(quota.Visibility==Visibility.Visible&&quota.ActualWidth<=98&&context.ActualHeight>=15,"meter bounds");
                        Check(panel.Find<Border>("SampleLastRow").Visibility==Visibility.Collapsed,"no placeholder under the quota sample");
                        Check(context.TranslatePoint(new System.Windows.Point(0,0),placeholder).X>=placeholder.DesiredSize.Width+8,"context text fits");
                        Check(((SolidColorBrush)panel.Find<System.Windows.Shapes.Path>("ContextArc").Stroke).Color.ToString().Substring(3).ToLowerInvariant()==colors.ContextArc.Substring(1),"context color");
                        Check(((SolidColorBrush)panel.Find<System.Windows.Shapes.Path>("QuotaArc").Stroke).Color.ToString().Substring(3).ToLowerInvariant()==colors.LimitArc.Substring(1),"quota color");
                        Check(((SolidColorBrush)panel.Find<System.Windows.Shapes.Ellipse>("QuotaTrack").Stroke).Color.ToString().Substring(3).ToLowerInvariant()==colors.RingTrack.Substring(1),"track color");
                        string fg=((SolidColorBrush)previewBox.SelectionTextBrush).Color.ToString();
                        string bg=((SolidColorBrush)previewBox.SelectionBrush).Color.ToString();
                        Check(fg.Substring(3).ToLowerInvariant()==colors.Reverse.Substring(1)&&bg.Substring(3).ToLowerInvariant()==colors.Selection.Substring(1),"preview follows selected palette");
                        Check(previewBox.SelectionOpacity==1&&previewBox.SelectedText=="极光照亮了山脊","solid selection preserved");
                        Check(previewBox.ActualWidth>=230&&review.ActualWidth>60,"text space");
                        review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Export(panel,@"build\LayerDetails.png");
                        Check(detail.Visibility==Visibility.Visible && review.Content.ToString()=="收起示例","sample expand");
                        var block=panel.Find<StackPanel>("SampleControls");
                        Check(block.TranslatePoint(new System.Windows.Point(0,block.ActualHeight),panel.Find<Grid>("Mock")).Y<288,"expanded area fits");
                        review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(detail.Visibility==Visibility.Collapsed && review.Content.ToString()=="查看变更","sample collapse");
                    }
                    previewBox.Select(0,2);
                    Check(previewBox.SelectedText=="雪山","independent selection");
                    panel.Find<Button>("ModeDark").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var grid=panel.Find<Grid>("Mountains");
                    for(int i=0;i<4;i++){
                        var b=(Button)grid.Children[i];
                        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(b.Content is StackPanel && ((StackPanel)b.Content).ActualHeight>71,"landscape tile");
                    }
                    panel.Find<Button>("ModeLight").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("Tone0").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Slider>("Focus").Value=91;
                    panel.SwitchStudio(false);
                    Check(blurSlider.Visibility==Visibility.Visible && panel.Find<Grid>("BlurRow").Visibility==Visibility.Visible,"normal overlay controls still available");
                    Check(panel.Find<StackPanel>("QuotaSample").Visibility==Visibility.Collapsed,"meter example only in layered preview");
                    var restored=Options.Load(layerPath,true);
                    Check(restored.Focus==91 && restored.Index==13 && !restored.Dark && restored.Anchor==0,"retain new layer");
                    Check(panel.Find<TextBlock>("ArtName").Text=="星月夜" && panel.Find<Slider>("Strength").Value==89,"retain legacy");
                    panel.SwitchStudio(true);
                    Check(panel.Find<TextBlock>("ArtName").Text=="日照金山","restore active artwork");
                    panel.Find<Button>("Default").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(blurSlider.Value==0 && blurSlider.Visibility==Visibility.Collapsed,"reset stays flat");
                    Check(panel.Find<Slider>("Focus").Value==78 && panel.Find<Slider>("Strength").Value==94,"restore native default");
                    // 使用随程序提供的静夜冰湖导出效果，数据全部来自测试配置。
                    panel.Find<Button>("ModeDark").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ((Button)grid.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("SampleContrast").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Export(panel,@"build\IceReading.png");
                    Check(panel.Find<TextBlock>("ArtName").Text=="静夜冰湖","current bundled example");
                }
                // 从暂停状态点击任一缩略图应直接生效，验证换图不会写入另一套配置。
                var active=Options.Load(file); active.Enabled=false;active.Clear=true;active.ClearFocus=0;active.ClearStrength=100;active.TextContrast=1;active.ScrollFirst=true;
                Check(active.Save(file),"prepare live selection");
                var other=File.ReadAllText(layerPath);
                using (var e1=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var e2=new EventWaitHandle(false,EventResetMode.ManualReset))
                using (var panel=new Panel(e1,e2,file)) {
                    // 切换范围不能擅自开启用户已暂停的壁纸。
                    var fast=panel.Find<CheckBox>("ScrollFirst");
                    fast.IsChecked=false;fast.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    fast.IsChecked=true;fast.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    Check(!Options.Load(file).Enabled && Options.Load(file).ScrollFirst,"preserve pause during toggle");
                    panel.UseMotion(true);
                    Check(Options.Load(file).Motion&&!Options.Load(file).Enabled,"motion respects pause");
                    panel.UseMotion(false);
                    panel.Find<Button>("SnowTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var first=(Button)panel.Find<Grid>("Mountains").Children[0];
                    first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(Options.Load(file).Index==10 && Options.Load(file).Enabled,"one tap from paused");
                    panel.Find<Button>("NextPaper").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(Options.Load(file).Index==11,"next in same window");
                    panel.Find<Button>("PrevPaper").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(Options.Load(file).Index==10,"previous in same window");
                    Check(File.ReadAllText(layerPath)==other,"second profile stayed unchanged");
                    panel.Find<Button>("ModeLight").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Export(panel,@"build\CurrentPanel.png");
                    var sideImage=panel.Find<System.Windows.Controls.Image>("Preview");
                    Check(sideImage.ActualWidth>=515 && sideImage.Source.Width==1032,"preview fills entire window");
                    ((Button)panel.Find<Grid>("Mountains").Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("Tone2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("ModeDark").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    // 只保存临时测试偏好，导出稳定状态的设置面板。
                    panel.Find<Button>("Done").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Export(panel,@"build\IceFull.png");
                    // 核实主按钮与独立提示框的位置。测试只渲染本地样例，不点击正式程序的启动按钮。
                    var launch=panel.Find<Button>("TransparentStart");
                    var prev=panel.Find<Button>("Done");
                    Check(panel.Find<TextBlock>("StartLabel").Text=="透明启动","glass control name");
                    Check(launch.IsEnabled&&launch.ActualWidth>=112&&launch.ActualHeight>=38,"glass control available");
                    Check(launch.TranslatePoint(new System.Windows.Point(0,0),prev).X>=prev.ActualWidth+4,"no adjacent overlap");
                    Check(panel.Find<Grid>("GlassNotice").Visibility==Visibility.Collapsed,"notice initially hidden");
                    panel.ShowGlassNotice(false);
                    Export(panel,@"build\GlassBlocked.png");
                    Check(panel.Find<Grid>("GlassNotice").Visibility==Visibility.Visible,"manual instruction shown");
                    Check(panel.Find<TextBlock>("GlassNoticeNote").Text.Contains("不会自动启动"),"no pending restart");
                    panel.Find<Button>("GlassNoticeOK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<Grid>("GlassNotice").Visibility==Visibility.Collapsed,"dismissed without scheduling");
                    Check(File.ReadAllText(layerPath)==other,"no change to theme from notice");
                    // 动态、静态、显卡和场景设置独立保存。面板验证使用离线样例，不创建真实壁纸或设备。
                    panel.Find<Button>("MotionMode").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var movie=Options.Load(file);
                    Check(movie.Motion&&movie.Index==12&&movie.ScrollFirst&&movie.Level==100&&movie.TextContrast==2,"switch preserves look");
                    Check(panel.Find<Button>("MotionOptions").Visibility==Visibility.Visible&&panel.Find<StackPanel>("ScrollControl").Visibility==Visibility.Collapsed,"motion entry");
                    Export(panel,@"build\MotionPanel.png");
                    var picker=panel.Find<Border>("ModePicker");
                    Check(picker.ActualWidth>=130&&picker.TranslatePoint(new System.Windows.Point(0,0),panel.Find<Button>("ModeLight")).X+picker.ActualWidth<=-1,"mode selector fits");
                    panel.Find<Button>("MotionOptions").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.Find<Grid>("MotionDialog").Visibility==Visibility.Visible,"settings open");
                    Export(panel,@"build\MotionOptions.png");
                    var motionCard=panel.Find<Border>("MotionCard");
                    Check(motionCard.ActualHeight<=500&&motionCard.TranslatePoint(new System.Windows.Point(0,0),sideImage).X>=sideImage.ActualWidth,
                        "settings leave the live preview and main buttons clear");
                    foreach(int effect in new[]{1,2,3,0}){
                        panel.Find<Button>("Scene"+effect).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(panel.Find<TextBlock>("MotionScene").Text.Contains(MotionProfile.Label(effect==0?1:effect)),"motion scene "+effect);
                    }
                    panel.Find<Button>("GpuDefault").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("Rate24").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Slider>("MotionLevel").Value=43;
                    panel.Find<Button>("Scene2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("MotionDone").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    movie=Options.Load(file);
                    Check(!movie.FastAdapter&&movie.MotionRate==24&&movie.MotionLevel==43&&movie.MotionStyle==2&&movie.Motion,"saved customized motion");
                    panel.Find<Button>("PerformanceMode").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!Options.Load(file).Motion&&Options.Load(file).MotionRate==24&&Options.Load(file).ScrollFirst,"toggle retains saved motion");
                    panel.UseMotion(true);
                    panel.Find<Button>("MotionOptions").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("GpuFast").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("Rate30").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("BackToStill").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    movie=Options.Load(file);
                    Check(movie.FastAdapter&&movie.MotionRate==30&&!movie.Motion&&movie.Index==12&&movie.Level==100&&movie.Clear,"one click back");
                    Check(panel.Find<Grid>("MotionDialog").Visibility==Visibility.Collapsed,"dialog closed on return");
                    panel.UseMotion(true);
                    panel.SwitchStudio(true);
                    Check(panel.Find<Border>("ModePicker").Visibility==Visibility.Collapsed&&panel.Find<Button>("MotionOptions").Visibility==Visibility.Collapsed,"layer retains existing UI");
                    panel.UseMotion(false);
                    panel.SwitchStudio(false);
                    Check(Options.Load(file).Motion&&File.ReadAllText(layerPath)==other,"no cross-profile change");
                    panel.Find<Button>("Default").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    panel.Find<Button>("Done").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!Options.Load(file).Motion&&Options.Load(file).MotionLevel==76,"reset restores performance");
                }
                Console.WriteLine("PASS "+count+" checks. Preview exported."); return 0;
            } catch(Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
