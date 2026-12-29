// 普通窗口的性能/动态切换与计时。透明启动保留既有的独立配置和分层样式。
using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Huajing {
    internal sealed partial class Panel {
        DispatcherTimer motionTimer;
        EventWaitHandle animated;
        Forms.ToolStripMenuItem stillMenu,motionMenu;
        bool animationSignalled,updatingMotion;
        static readonly int[] FrameRates={15,24,30};

        // 只在原先的普通叠加入口切换。不会改动壁纸开关、原图、浓度和兼容绘制偏好。
        internal void UseMotion(bool enabled) {
            if(editingLayer||classic.Motion==enabled)return;
            CloseMotionOptions();
            classic.Motion=enabled;
            ValuesToUI();
            Changed();Save();
            RefreshMotionPreview();
        }
        void BindMotion() {
            PreparePreview();
            Find<Button>("PerformanceMode").Click+=delegate {UseMotion(false);};
            Find<Button>("MotionMode").Click+=delegate {UseMotion(true);};
            Find<Button>("MotionOptions").Click+=delegate {
                if(editingLayer||!classic.Motion)return;
                var dialog=Find<Grid>("MotionDialog");
                dialog.Visibility=Visibility.Visible;
                MotionLabels();
                Find<Button>("Scene"+classic.MotionStyle).Focus();
            };
            Find<Button>("MotionDone").Click+=delegate {CloseMotionOptions();Save();};
            Find<Button>("BackToStill").Click+=delegate {
                UseMotion(false);
                Find<Button>("PerformanceMode").Focus();
            };
            for(int i=0;i<=3;i++) {
                int value=i;
                Find<Button>("Scene"+i).Click+=delegate {
                    if(editingLayer||!classic.Motion)return;
                    classic.MotionStyle=value;MotionChanged();
                };
            }
            foreach(int r in FrameRates) {
                int rate=r;
                Find<Button>("Rate"+rate).Click+=delegate {
                    if(editingLayer||!classic.Motion)return;
                    classic.MotionRate=rate;MotionChanged();
                };
            }
            Find<Button>("GpuDefault").Click+=delegate {SelectAdapter(false);};
            Find<Button>("GpuFast").Click+=delegate {SelectAdapter(true);};
            Find<Slider>("MotionLevel").ValueChanged+=delegate {
                if(updatingMotion||starting||editingLayer||!classic.Motion)return;
                classic.MotionLevel=(int)Find<Slider>("MotionLevel").Value;
                MotionChanged();
            };
        }
        void SelectAdapter(bool fast) {
            if(editingLayer||!classic.Motion||classic.FastAdapter==fast)return;
            classic.FastAdapter=fast;MotionChanged();
        }
        void CloseMotionOptions() {
            var dialog=Find<Grid>("MotionDialog");
            if(dialog.Visibility!=Visibility.Visible)return;
            dialog.Visibility=Visibility.Collapsed;
            if(host.IsVisible&&!editingLayer&&classic.Motion)Find<Button>("MotionOptions").Focus();
        }
        // 仅改变时间、颜色或动效种类时复用已上传的底图；换显卡由 Overlay 自动处理。
        void MotionChanged() {
            pending=true;lastStatus="";warning="";
            MotionLabels();RefreshMotionPreview();Message();
            autosave.Stop();autosave.Start();
        }
        static void Pick(Button button,bool chosen) {
            button.Background=chosen?Paint("#106F68"):Brushes.Transparent;
            button.Foreground=chosen?Brushes.White:Paint("#335653");
        }
        void MotionLabels() {
            bool show=classic.Motion&&!editingLayer;
            Find<Border>("ModePicker").Visibility=editingLayer?Visibility.Collapsed:Visibility.Visible;
            Find<StackPanel>("ScrollControl").Visibility=show?Visibility.Collapsed:Visibility.Visible;
            Find<Button>("MotionOptions").Visibility=show?Visibility.Visible:Visibility.Collapsed;
            Find<TextBlock>("ArtMeta").MaxWidth=editingLayer?230:78;
            if(stillMenu!=null) {
                stillMenu.Visible=motionMenu.Visible=!editingLayer;
                stillMenu.Checked=!classic.Motion;motionMenu.Checked=classic.Motion;
            }
            if(!show)CloseMotionOptions();
            if(editingLayer)return;
            Pick(Find<Button>("PerformanceMode"),!show);Pick(Find<Button>("MotionMode"),show);
            if(!show)return;
            updatingMotion=true;
            try{Find<Slider>("MotionLevel").Value=classic.MotionLevel;}
            finally{updatingMotion=false;}
            for(int i=0;i<=3;i++)Pick(Find<Button>("Scene"+i),i==classic.MotionStyle);
            foreach(int rate in FrameRates)Pick(Find<Button>("Rate"+rate),rate==classic.MotionRate);
            Pick(Find<Button>("GpuFast"),classic.FastAdapter);
            Pick(Find<Button>("GpuDefault"),!classic.FastAdapter);
            int scene=classic.Animation(oldArt.Ratio,hostDark).Scene;
            Find<TextBlock>("MotionScene").Text=names[classic.Index]+"  ·  "+MotionProfile.Label(scene);
            Find<TextBlock>("MotionSummary").Text=scene==1?
                (classic.Index==10||classic.Index==12?"极光沿山脊流动，湖面映出细碎的光。":"光帘在画面上方缓慢流动，底图保持不动。"):
                scene==2?"远近三层雪花随风下落，保留原有文字对比。":"星光在固定位置缓慢明灭，底图不平移。";
            Find<TextBlock>("MotionAmount").Text=classic.MotionLevel+"%";
            UpdateDeviceText();
        }

        // 状态栏取实际设备名和降级结果，不把偏好或预览作为成功回执。
        void UpdateDeviceText() {
            string status=!classic.Enabled?"壁纸已暂停":!layer.Visible?"等待 Codex 窗口":
                !layer.MotionLive?"未运行动画，已使用静态壁纸":
                layer.AdapterError!=0?"已改用系统显卡  ·  "+layer.AdapterName:
                layer.Preferred!=classic.FastAdapter?"正在切换显卡…":"当前显卡  ·  "+layer.AdapterName;
            Find<TextBlock>("MotionDevice").Text=status;
            Find<TextBlock>("MotionDevice").ToolTip=status;
        }
        string OrdinaryMessage() {
            string artName=names[classic.Index];
            if(!classic.Enabled)return "壁纸已暂停。打开右上角开关即可恢复。";
            if(pending)return artName+"  ·  正在保存";
            if(!layer.Visible)return artName+"  ·  等待 Codex 窗口";
            if(classic.Motion) {
                if(layer.MotionError!=0)return "动态不可用，已切回性能模式  ·  "+(layer.UsesGpu?layer.ShortName:"兼容绘制");
                if(!layer.MotionLive||layer.Preferred!=classic.FastAdapter&&layer.AdapterError==0)return "正在切换显卡…";
                string scene=MotionProfile.Label(classic.Animation(oldArt.Ratio,hostDark).Scene);
                return "动态  ·  "+scene+"  ·  "+layer.ShortName+(layer.AdapterError!=0?"（已回退）":"")+"  ·  上限 "+classic.MotionRate+" FPS";
            }
            return "性能  ·  "+artName+"  ·  "+(layer.UsesGpu?"显卡合成  ·  "+layer.ShortName:
                 layer.GraphicsError!=0?"显卡合成不可用，已切换为兼容绘制":"兼容绘制");
        }

        // 只在确有动态画面时启用低优先级调度；一次只排一个回调，永不在 CPU 上循环等待。
        void AnimateOnce() {
            motionTimer.Stop();
            if(quitting||disposed||editingLayer||!classic.Enabled||!classic.Motion)return;
            int ms=layer.Animate();
            if(ms<=0)return;
            motionTimer.Interval=TimeSpan.FromMilliseconds(ms);
            motionTimer.Start();
        }
        void SyncMotion() {
            bool live=layer.MotionLive;
            if(live) {
                if(motionTimer==null){
                    motionTimer=new DispatcherTimer(DispatcherPriority.Background);
                    motionTimer.Tick+=delegate {AnimateOnce();};
                }
                if(!motionTimer.IsEnabled)AnimateOnce();
                live=layer.MotionLive;
            }else if(motionTimer!=null)motionTimer.Stop();
            if(animationSignalled!=live){
                animationSignalled=live;
                if(live)animated.Set();else animated.Reset();
                lastStatus="";
            }
        }
        void AddTrayModes() {
            stillMenu=new Forms.ToolStripMenuItem("性能模式");
            motionMenu=new Forms.ToolStripMenuItem("动态模式");
            stillMenu.Click+=delegate {UseMotion(false);};
            motionMenu.Click+=delegate {UseMotion(true);};
            menu.Items.Add(stillMenu);menu.Items.Add(motionMenu);
        }
    }
}
