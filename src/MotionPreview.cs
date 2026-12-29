// 小图只使用面板当前的预乘壁纸图像，文字示例、窗口内容和桌面都不是着色器输入。
// 由 WPF 自己在预览图像上运行着色器，不读取显存，不参与真实工作区的合成。
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Huajing {
    internal sealed class MotionPreview:ShaderEffect {
        public static readonly DependencyProperty InputProperty=RegisterPixelShaderSamplerProperty("Input",typeof(MotionPreview),0);
        public static readonly DependencyProperty CycleProperty=DependencyProperty.Register("Cycle",typeof(Point),typeof(MotionPreview),
            new UIPropertyMetadata(new Point(),PixelShaderConstantCallback(0)));
        public static readonly DependencyProperty ArtworkProperty=DependencyProperty.Register("Artwork",typeof(Point),typeof(MotionPreview),
            new UIPropertyMetadata(new Point(),PixelShaderConstantCallback(1)));
        public static readonly DependencyProperty CropProperty=DependencyProperty.Register("Crop",typeof(Point),typeof(MotionPreview),
            new UIPropertyMetadata(new Point(1,1),PixelShaderConstantCallback(2)));
        internal int Scene {get;private set;}

        // 不支持着色器的电脑保留静态小图，独立的 Direct3D 11 桌面效果不受影响。
        internal static bool Supported {
            get {return (RenderCapability.Tier>>16)>=2&&RenderCapability.IsPixelShaderVersionSupported(3,0);}
        }
        internal MotionPreview(int scene) {
            Scene=scene;
            var program=new PixelShader{ShaderRenderMode=ShaderRenderMode.HardwareOnly};
            using(var stream=typeof(MotionPreview).Assembly.GetManifestResourceStream("Preview"+scene+".ps")){
                if(stream==null)throw new InvalidOperationException("预览资源不可用。");
                program.SetStreamSource(stream);
            }
            program.Freeze();
            PixelShader=program;
            UpdateShaderValue(InputProperty);UpdateShaderValue(CycleProperty);
            UpdateShaderValue(ArtworkProperty);UpdateShaderValue(CropProperty);
        }
        internal void Show(MotionProfile frame,double seconds) {
            double ratio=516.0/290;
            SetValue(ArtworkProperty,new Point(frame.Picture,frame.Dark?1:0));
            SetValue(CropProperty,new Point(Math.Min(1,ratio/frame.Aspect),Math.Min(1,frame.Aspect/ratio)));
            Advance(seconds,frame.Amount);
        }
        internal void Advance(double seconds,int level) {
            SetValue(CycleProperty,new Point(seconds,level*.014));
        }
    }

    internal sealed partial class Panel {
        DispatcherTimer sampleTimer;
        MotionPreview mini;
        UIElement sampleTarget;
        bool noPreview;
        readonly Stopwatch sampleTime=new Stopwatch();

        // 小窗最多约 12 帧。切回工作区、收起、暂停和显示原图时没有预览帧回调。
        void PreparePreview() {
            host.Activated+=delegate {RefreshMotionPreview();};
            host.Deactivated+=delegate {HaltSampleTimer();};
        }
        void HaltSampleTimer() {
            if(sampleTimer!=null)sampleTimer.Stop();
            sampleTime.Stop();
        }
        void ClearMotionPreview() {
            HaltSampleTimer();
            if(sampleTarget!=null)sampleTarget.Effect=null;
            sampleTarget=null;mini=null;
        }
        // 两页复用一个预览时钟。卡片只为底图着色，文字、图标和按钮均不参与动画。
        internal UIElement SampleTarget() {
            if(!showingLauncher)return Find<Image>("Preview");
            var example=Find<ContentControl>("PreviewOrdinary");
            example.ApplyTemplate();
            return example.Template==null?null:example.Template.FindName("MiniPaper",example) as Border;
        }
        void RefreshMotionPreview() {
            if(disposed||quitting||starting||!host.IsVisible||editingLayer||!classic.Motion||
               !classic.Enabled||(!showingLauncher&&mode==2)||noPreview||!MotionPreview.Supported) {
                ClearMotionPreview();return;
            }
            try {
                var image=SampleTarget();
                if(image==null){ClearMotionPreview();return;}
                var profile=classic.Animation(oldArt.Ratio,showingLauncher||mode==1);
                if(mini==null||sampleTarget!=image||mini.Scene!=profile.Scene) {
                    ClearMotionPreview();
                    mini=new MotionPreview(profile.Scene);
                    sampleTarget=image;
                    image.Effect=mini;
                }
                mini.Show(profile,sampleTime.Elapsed.TotalSeconds);
                if(!showingLauncher)Find<TextBlock>("ArtMeta").Text="动效预览";
                if(!host.IsActive)return;
                if(sampleTimer==null) {
                    sampleTimer=new DispatcherTimer(DispatcherPriority.Background);
                    sampleTimer.Tick+=delegate {
                        if(mini==null||!host.IsActive||!host.IsVisible||!classic.Enabled||!classic.Motion||editingLayer){
                            HaltSampleTimer();return;
                        }
                        mini.Advance(sampleTime.Elapsed.TotalSeconds,classic.MotionLevel);
                    };
                }
                sampleTime.Start();
                if(!sampleTimer.IsEnabled){
                    sampleTimer.Interval=TimeSpan.FromMilliseconds(showingLauncher?125:84);
                    sampleTimer.Start();
                }
            }catch(Exception){
                noPreview=true;ClearMotionPreview();
                if(!showingLauncher)Find<TextBlock>("ArtMeta").Text="静态示意";
            }
        }
    }
}
