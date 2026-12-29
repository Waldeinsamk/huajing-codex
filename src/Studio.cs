// 分层壁纸与兼容模式的切换、离线预览、分层窗口状态和启动入口。
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;

namespace Huajing {
    internal sealed partial class Panel {
        LayerSession session;
        LayerSession.Stage currentStage;
        bool editingLayer;
        int sample;
        static readonly string[] SampleNames={"SampleHome","SampleRead","SampleCode","SampleContrast"};
        DateTime launchAt=DateTime.MinValue;
        bool nowStarting;
        bool oldDim;
        Art previewArt;
        int previewAnchor=-1,previewProtection=-1;
        bool previewDark;
        BitmapSource clearPreview;
        string CurrentFile {get {return editingLayer ? Options.LayerPath(savePath):savePath;}}

        // 两个快捷按钮都作用于当前窗口，不改变窗口焦点和会话。
        void BindStudio() {
            // 只有点击“透明启动”才进入分层启动检查。选壁纸、切换视图和收起面板都没有启动副作用。
            Find<Button>("TransparentStart").Click+=delegate {RequestTransparentStart();};
            Find<Button>("GlassNoticeOK").Click+=delegate {CloseGlassNotice();};
            Find<Button>("PrevPaper").Click+=delegate {Cycle(-1);};
            Find<Button>("NextPaper").Click+=delegate {Cycle(1);};
            for(int i=0;i<SampleNames.Length;i++) {
                int j=i;
                Find<Button>(SampleNames[i]).Click+=delegate {
                    sample=j; Preview();
                    if(sample==3)Find<TextBox>("SampleSelection").Select(8,7);
                };
            }
            // 仅切换固定示例的展开状态。预览不改动选项、真实文件或当前聊天。
            var review=Find<Button>("SampleReview");
            review.Click+=delegate {
                var details=Find<TextBlock>("SampleDetail");
                bool open=details.Visibility!=Visibility.Visible;
                details.Visibility=open?Visibility.Visible:Visibility.Collapsed;
                review.Content=open?"收起示例":"查看变更";
            };
            review.MouseEnter+=delegate {review.Background=Paint(new LayerTheme.Controls(mode==1).ActionHover);};
            review.MouseLeave+=delegate {review.Background=Paint(new LayerTheme.Controls(mode==1).Action);};
            // 观察的唯一对象是面板内写死的只读样例，切换到其他选项时仍保留用户试选的区间。
            var box=Find<TextBox>("SampleSelection");
            box.SelectionChanged+=delegate {DrawSampleSelection();};
            box.IsKeyboardFocusWithinChanged+=delegate {DrawSampleSelection();};
            Find<Button>("LayerHelp").Click+=delegate {
                MessageBox.Show(host,
                    "点击壁纸库的图片即可在当前窗口换图。桌面的花境快捷键也只会换图。\n\n"+
                    "全幅优化始终铺满整个 Codex 窗口。普通模式优先用显卡合成，不可用时自动退回兼容绘制。分层模式会事先调整整幅图片的明暗，正文不再覆盖纯色板。关闭此项可以对比原版整窗效果。\n\n"+
                    "可选的单窗口分层启动仅在 Codex 完全退出时可用，使用独立桌面配置，首次可能需要登录。普通启动时仍支持原来的透明叠加。\n\n"+
                    "花境用新进程继承的本机匿名调试管道加载内嵌样式。这一接口权限较高，花境不开放调试端口，不截屏，不请求聊天内容或登录数据。\n\n"+
                    "右上角可移除或恢复当前模式的样式。「退出花境」会撤去效果，但保留维持通道的辅助进程，直到分层版 Codex 完全退出。请不要强制结束辅助进程，以免关联窗口跟着退出。",
                    "花境 · 关于分层启动",MessageBoxButton.OK,MessageBoxImage.Information);
            };
        }

        // 模式独立读写。加载另一种模式前提交前一组调整，不会让两张壁纸叠在同一窗口上。
        internal void SwitchStudio(bool layerPage) {
            if (editingLayer==layerPage) return;
            if (pending) {Save();if(pending) return;}
            repaint.Stop();
            editingLayer=layerPage;warning="";lastStatus="";
            mode=lastMode=(editingLayer?opt.Dark:hostDark)?1:0;
            night=opt.NightAt(DateTime.Now);
            if(editingLayer && opt.Index==Art.Local) Group(2);else Group(WhichGroup(opt.Index));
            if(String.IsNullOrEmpty(opt.Custom)) EmptySlot();
            else {
                try {
                    if(opt.Index==Art.Local) Thumbnail(Art.Local,art);
                    else using(var pic=new Art(Art.Local,opt.Custom))Thumbnail(Art.Local,pic);
                } catch (Exception) {opt.Custom="";EmptySlot();}
            }
            ValuesToUI();RefreshLabels();Preview();
        }

        // 原生分层的参数对应背景、面板和图片取景，亮度与衬底设置独立保存。
        void StudioLabels() {
            bool on=editingLayer;
            var fast=Find<CheckBox>("ScrollFirst");
            fast.IsEnabled=!on||session==null||!session.PreviousStyle;
            fast.ToolTip=on?"开启后把阅读明暗合进单张底图，关闭恢复半透明阅读衬底。":
                "开启后优先由显卡合成完整壁纸。关闭后使用兼容绘制，覆盖范围不变。";
            Find<TextBlock>("PageHeading").Text=on?"透明分层":"普通壁纸";
            RefreshStartButton();
            Find<TextBlock>("ClearLabel").Text=on?"极简壁纸":"全区清晰";
            Find<CheckBox>("ClearMode").Visibility=on?Visibility.Collapsed:Visibility.Visible;
            // 模糊仍属于普通叠加模式。分层不显示无效参数，给剩余选项留出间距。
            Find<Grid>("BlurRow").Visibility=Find<Slider>("Blur").Visibility=on?Visibility.Collapsed:Visibility.Visible;
            Find<Grid>("StrengthRow").Margin=new Thickness(0,on?19:8,0,on?6:2);
            Find<Grid>("FocusRow").Margin=new Thickness(0,on?22:10,0,on?6:2);
            Find<Grid>("ContrastRow").Margin=new Thickness(0,on?16:3,0,on?7:0);
            Find<Button>("LayerHelp").Visibility=on?Visibility.Visible:Visibility.Collapsed;
            Find<Slider>("Blur").ToolTip="调整普通叠加壁纸的模糊程度。";
            Find<TextBlock>("FocusLabel").Text=on?(opt.ScrollFirst?"文字保护":"阅读衬底"):"阅读区淡化";
            Find<TextBlock>("ToneLabel").Text=on?"图片取景":"文字对比";
            Find<TextBlock>("NightLabel").Text=on?"夜间压暗背景":"夜间自动减淡";
            Find<Slider>("Strength").ToolTip=on?"只改变背景亮度，文字保持独立。":"关闭全区清晰时，高浓度可能遮住内容。";
            Find<Slider>("Focus").ToolTip=on?(opt.ScrollFirst?"调高后收敛底图明暗，图案仍然可见。":"提高后侧栏和正文底色更实。"):
                "0% 表示全幅同浓度。调高后中央区域的壁纸更淡。";
            Find<Grid>("ContrastRow").ToolTip=on?"当分屏或窗口比例变化时，优先保留图片左边、中央或右边。":"减少壁纸对字色的干扰，不识别文字。";
            string[] labels=on?new[]{"靠左","居中","靠右"}:new[]{"原样","增强","更强"};
            for (int i=0;i<3;i++) {
                var item=Find<Button>("Tone"+i);
                item.Content=labels[i];
                AutomationProperties.SetName(item,(on?"图片取景":"文字对比")+labels[i]);
                if (on) {
                    bool chosen=opt.Anchor==50*i;
                    item.Background=chosen?Paint("#106F68"):Brushes.Transparent;
                    item.Foreground=chosen?Brushes.White:Paint("#324E4A");
                }
            }
            var action=Find<Button>("Native");
            action.Background=on?Paint("#106F68"):Paint("#EDF5F2");
            action.Foreground=on?Brushes.White:Paint("#0A6B64");
            action.Content=on?"重新应用当前壁纸":"搭配 Codex 配色和字体   ›";
            action.ToolTip=on?"仅刷新已连接的工作区样式，不打开窗口。":"复制纯色主题，按需导入。";
            action.IsEnabled=!on||!nowStarting;
            if (on) {
                Find<TextBlock>("ClearNote").Text=!fast.IsEnabled?"下次透明启动后可用。":
                    opt.ScrollFirst?"整窗铺图，预先调整图片明暗。":"整窗透图，正文共用一层阅读衬底。";
                Find<TextBlock>("StrengthLabel").Text="风景亮度";
                Find<TextBlock>("FocusNote").Text="分屏时可选择优先保留的画面区域。";
                Find<TextBlock>("FocusNote").Foreground=Paint("#526E6A");
                Find<TextBlock>("NightHint").Text=night?"夜间调光中":"22:00 – 07:00  仅压暗壁纸";
                Find<Grid>("ContrastRow").Visibility=Visibility.Visible;
            }else if(opt.Clear) {
                Find<TextBlock>("ClearNote").Text="壁纸铺满整个窗口，保护文字对比。";
            }
            foreach(string label in new[]{"Strength","Blur","Focus","Night"})
                AutomationProperties.SetName(Find<FrameworkElement>(label),Find<TextBlock>(label+"Label").Text);
        }

        // 只根据手动启动和真实样式回执更新状态，不根据预览图判断是否已生效。
        void RefreshStartButton() {
            var start=Find<Button>("TransparentStart");
            bool verified=editingLayer&&currentStage==LayerSession.Stage.Confirmed&&layered.Enabled&&
                (session==null||!session.PreviousStyle);
            string caption=nowStarting?"正在启动…":verified?"透明已开启":"透明启动";
            Find<TextBlock>("StartLabel").Text=caption;
            AutomationProperties.SetName(start,caption);
            start.IsEnabled=!nowStarting;
            start.ToolTip=verified?"分层样式已在当前工作区生效，点击不会重复启动。":
                "完全退出 Codex 后再点一次。启动时使用花境的私有样式通道，可能需要首次登录。";
        }
        // 按钮文案与加载回执分开，防止把“成功启动”误报为“已挂载主题”。
        string ThemeMessage() {
            if(pending)return "正在保存分层设置…";
            if(nowStarting)return "正在启动唯一的分层工作窗口…";
            if(session!=null && session.PreviousStyle)return "旧版样式仍在运行  ·  完全退出 Codex 后点「透明启动」";
            if(!layered.Enabled)return "分层壁纸已暂停，可打开右上角开关恢复。";
            switch(currentStage) {
                case LayerSession.Stage.Starting:return "正在连接新启动的分层窗口…";
                case LayerSession.Stage.Waiting:return "等待工作区加载，登录页面不显示壁纸。";
                case LayerSession.Stage.Applied:return "样式已送达  ·  进入工作区后可点右侧重新应用";
                case LayerSession.Stage.Confirmed:return "整窗壁纸  ·  "+names[layered.Index]+"  ·  "+(layered.ScrollFirst?"静态底图":"透明衬底");
                case LayerSession.Stage.Paused:return "已暂停，点击右侧按钮恢复分层样式。";
                case LayerSession.Stage.Restored:return "已还原界面，点击缩略图恢复当前壁纸。";
                case LayerSession.Stage.Failed:return "样式加载未完成，请重试或使用旧版叠加。";
                case LayerSession.Stage.Offline:return "本次通道已断开，请在保存工作后重新启动分层窗口。";
                case LayerSession.Stage.FileError:return "图片不可用，请选择另一张本地壁纸。";
                default:return "当前窗口  ·  点击缩略图即可换壁纸";
            }
        }

        // 预览仅由固定文字与本地图片组成，先画风景再绘制文字。
        static SolidColorBrush Tint(string color,double opacity) {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Opacity=Math.Max(0,Math.Min(1,opacity));
            return brush;
        }
        // 有焦点时直接使用 WPF 的原生文本框。失焦时按原来的选区起点和长度排版固定样例。
        void DrawSampleSelection() {
            var box=Find<TextBox>("SampleSelection");
            var rest=Find<TextBlock>("RestingSelection");
            bool live=box.IsKeyboardFocusWithin;
            box.Opacity=live?1:0;
            rest.Visibility=live?Visibility.Collapsed:Visibility.Visible;
            if(live)return;
            int first=box.SelectionStart, last=first+box.SelectionLength;
            rest.Inlines.Clear();
            rest.Inlines.Add(new System.Windows.Documents.Run(box.Text.Substring(0,first)));
            rest.Inlines.Add(new System.Windows.Documents.Run(box.SelectedText) {
                Background=box.SelectionBrush,Foreground=box.SelectionTextBrush
            });
            rest.Inlines.Add(new System.Windows.Documents.Run(box.Text.Substring(last)));
        }
        // 两个圆环仅取色板。示例几何与真实窗口相互独立，不访问客户端的用量记录。
        void ColorSampleMeters(bool dark) {
            var palette=new LayerTheme.Controls(dark);
            var track=Paint(palette.RingTrack);
            var background=Paint(palette.RingBase);
            foreach(string name in new[]{"ContextTrack","QuotaTrack"}) {
                var shape=Find<System.Windows.Shapes.Ellipse>(name);
                shape.Stroke=track;shape.Fill=background;
            }
            Find<System.Windows.Shapes.Path>("ContextArc").Stroke=Paint(palette.ContextArc);
            Find<System.Windows.Shapes.Path>("QuotaArc").Stroke=Paint(palette.LimitArc);
            Find<System.Windows.Shapes.Path>("QuotaSymbol").Fill=Paint(palette.Ink);
        }
        // 本机可拖选的预览直接使用 CSS 生成器的配色，明暗切换不会清除当前选区。
        void ColorSample(bool dark,string baseColor,string edge) {
            var colors=new LayerTheme.Controls(dark);
            var selection=Find<TextBox>("SampleSelection");
            selection.SelectionBrush=Paint(colors.Selection);
            selection.SelectionTextBrush=Paint(colors.Reverse);
            selection.Foreground=Paint(colors.Ink);
            DrawSampleSelection();
            Find<Border>("SampleBubble").Background=Tint(dark?"#29445f":"#d4e9f8",opt.ScrollFirst?1:dark?.88:.96);
            Find<Border>("SampleSummary").Background=Brushes.Transparent;
            Find<Border>("SampleProjects").Background=Find<Border>("SampleUndoBox").Background=Paint(colors.Control);
            Find<TextBlock>("SampleUndo").Foreground=Paint(colors.Muted);
            Find<TextBlock>("SampleAdd").Foreground=Paint(dark?"#77efb1":"#087447");
            Find<TextBlock>("SampleDelete").Foreground=Paint(dark?"#ffaaa8":"#a53132");
            var review=Find<Button>("SampleReview");
            review.Background=Paint(review.IsMouseOver?colors.ActionHover:colors.Action);
            review.Foreground=Paint(colors.Reverse);
            Find<System.Windows.Shapes.Path>("SampleLaptop").Stroke=Find<System.Windows.Shapes.Path>("SampleFolder").Stroke=Paint(colors.Ink);
            var draft=Find<Border>("SampleDraft");
            draft.Background=opt.ScrollFirst?Paint(dark?"#132438":"#f5f9fc"):Tint(baseColor,LayerTheme.Input(opt));
            draft.BorderBrush=Paint(edge);
            Find<TextBlock>("SamplePlaceholder").Foreground=Paint(colors.Soft);
        }
        bool StudioPreview(Grid mock, Image front, bool dark) {
            var back=Find<System.Windows.Controls.Image>("BackPicture");
            var landing=Find<StackPanel>("SampleLanding");
            var greeting=Find<TextBlock>("Greeting");
            var samples=Find<Border>("SampleBar");
            var read=Find<Border>("SampleSheet");
            var code=Find<Border>("SampleEditor");
            var rail=Find<Border>("Rail");
            var composer=Find<Border>("Composer");
            var active=editingLayer && mode!=2;
            // 让侧栏的固定占位行给额度图例留出空隙，普通模式继续沿用原来的三行布局。
            Find<Border>("SampleLastRow").Visibility=active?Visibility.Collapsed:Visibility.Visible;
            Find<StackPanel>("QuotaSample").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            var backdrop=Find<Border>("SampleBackdrop");
            backdrop.Visibility=active&&sample!=0?Visibility.Visible:Visibility.Collapsed;
            samples.Visibility=active?Visibility.Visible:Visibility.Collapsed;
            read.Visibility=active && sample==1?Visibility.Visible:Visibility.Collapsed;
            code.Visibility=active && sample==2?Visibility.Visible:Visibility.Collapsed;
            Find<StackPanel>("SampleControls").Visibility=active && sample==3?Visibility.Visible:Visibility.Collapsed;
            landing.Visibility=!active || sample==0 ?Visibility.Visible:Visibility.Collapsed;
            greeting.Text=active?"我们要做什么？":"今天有什么安排？";
            landing.Margin=new Thickness(110,active?123:96,0,0);
            if (!active) {
                back.Source=null;rail.Background=Paint("#0B66706B");
                composer.BorderBrush=Paint("#60647573");return false;
            }
            string baseColor=dark?"#0A1424":"#F0F6FB",ink=dark?"#F4F8FF":"#0C1928";
            string edge=dark?"#58FFFFFF":"#55132F53";
            front.Source=null;
            TextElementColor(mock,Paint(ink));
            ColorSampleMeters(dark);
            // 与正式工作区共用调色算法；只在图片、明暗或取景改变时重新生成预览。
            int protection=opt.ScrollFirst?opt.Focus:0;
            if(previewArt!=art || previewAnchor!=opt.Anchor || previewProtection!=protection || previewDark!=dark) {
                clearPreview=Image(art,1032,580,100,0,0,false,false,dark,0,opt.Anchor,true,false,protection);
                previewAnchor=opt.Anchor;previewArt=art;
                previewProtection=protection;previewDark=dark;
            }
            back.Source=opt.Enabled?clearPreview:null;
            mock.Background=Tint(baseColor,opt.Enabled?LayerTheme.Shade(opt,night):1);
            rail.Background=Tint(baseColor,opt.ScrollFirst?.18:LayerTheme.Rail(opt));
            backdrop.Background=opt.ScrollFirst?Brushes.Transparent:Tint(baseColor,LayerTheme.Paper(opt));
            samples.Background=Tint(baseColor,.84);
            composer.Background=opt.ScrollFirst?Paint(dark?"#132438":"#f5f9fc"):Tint(baseColor,LayerTheme.Input(opt));
            read.Background=Brushes.Transparent;
            code.Background=Tint(dark?"#060F1D":"#FAFCFF",opt.ScrollFirst?1:LayerTheme.Editor(opt));
            composer.BorderBrush=code.BorderBrush=Paint(edge);
            read.BorderBrush=Brushes.Transparent;
            Find<TextBlock>("SampleSelector").Foreground=Paint(dark?"#9AF3D3":"#09654F");
            Find<TextBlock>("SampleCss").Foreground=Paint(dark?"#B8D9FF":"#254C9A");
            Find<TextBlock>("SampleCss").Text=opt.ScrollFirst?"    background: transparent;":"    background: rgb("+(dark?"10 20 36":"240 246 251")+" / "+opt.Focus+"%);";
            Find<TextBlock>("SampleInk").Text="    color: "+ink+";";
            Find<TextBlock>("SampleInk").Foreground=Paint(dark?"#FFDAA2":"#823808");
            if(sample==3)ColorSample(dark,baseColor,edge);
            for (int i=0;i<SampleNames.Length;i++){
                var b=Find<Button>(SampleNames[i]);b.Foreground=Paint(ink);
                b.Background=i==sample?Paint(dark?"#3CFFFFFF":"#230C1928"):Brushes.Transparent;
            }
            return true;
        }

        // 面板和托盘的手动按钮共用此入口。二次检查防止点击时外部刚好启动 Codex。
        void StartTheme() {
            if(session==null || nowStarting)return;
            if(session.Active || CurrentWindow.DesktopRunning()){
                ShowGlassNotice(session.Active);return;
            }
            SwitchStudio(true);
            if(!editingLayer)return;
            warning="";
            if(!opt.Enabled){opt.Enabled=true;ValuesToUI();Changed();}
            pending=true;Save();
            if(saveError)return;
            try {
                nowStarting=!session.Active;
                launchAt=DateTime.UtcNow; session.LaunchOrApply();
            } catch(Exception ex) {
                nowStarting=false;
                warning=ex is FileNotFoundException?"没有找到受支持的商店版 Codex。":"无法启动，请保留普通模式并检查客户端安装。";
            }
            RefreshLabels();Preview();
        }

        // 计时器只核对本机会话状态，旧版叠加永远跳过分层窗口。
        void StudioTick() {
            if(session==null)return;
            uint client;
            var status=session.ReadState(out client);
            if(!nowStarting || client!=0)FollowActive(false,client);
            bool dim=classic.NightAt(DateTime.Now);
            if(dim!=oldDim){oldDim=dim;revision++;}
            Overlay.ExcludePid=client;
            bool updated=status!=currentStage;
            if(nowStarting && (client!=0 || status==LayerSession.Stage.Failed || (DateTime.UtcNow-launchAt).TotalSeconds>8)) {
                nowStarting=false;updated=true;
                if(!session.Active) warning="透明启动未完成。请确认 Codex 已完全退出后再试。";
            }
            if(updated) {
                currentStage=status;lastStatus="";
                if(editingLayer)StudioLabels();else RefreshStartButton();
                Message();
            }
        }
    }
}
