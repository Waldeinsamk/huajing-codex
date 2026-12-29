// 启动页图库。浏览、悬停和键盘聚焦只改变示例，确认点击时才复用正式的选图入口。
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Huajing {
    internal sealed partial class Panel {
        // 分组顺序和详细设置相同。全部视图从雪山开始，前后切换按原有顺序循环。
        static readonly string[] LibraryTabs={"GalleryAll","GallerySnow","GalleryBase","GalleryVanGogh"};
        static readonly int[] GalleryGroups={-1,2,0,1};
        readonly Button[] cards=new Button[Art.Count];
        readonly Border[] zooms=new Border[Art.Count];
        int galleryTab=-1,lastPicked=-1,lastMarked=-2;
        Brush lastLocalBrush;
        bool lastProfile;
        internal Button GalleryItem(int index){return cards[index];}

        // 用详细设置中已有的画刷填充卡片，不重读用户文件，也不为每张图创建动画。
        void BindGallery() {
            var grid=Find<UniformGrid>("GalleryGrid");
            var tileStyle=(Style)launcher.Resources["GalleryTile"];
            for(int t=0;t<LibraryTabs.Length;t++){
                int tab=t;
                Find<Button>(LibraryTabs[t]).Click+=delegate {ShowGalleryTab(tab);};
            }
            Find<Button>("GalleryChoose").Click+=delegate {ChooseFile();};
            int next=Art.Landscapes;
            for(int pos=0;pos<Art.Count;pos++){
                int index=pos==Art.Count-1?Art.Local:next;
                next=CurrentWindow.Step(next,1);
                var b=new Button{Content=names[index],Style=tileStyle,Background=photos[index].Background};
                // 馆藏《麦田与丝柏》的扫描上沿略有黑边，只收紧图库取景，原画和实际壁纸不变。
                if(index==7){
                    var crop=((ImageBrush)photos[index].Background).Clone();
                    crop.Viewbox=new Rect(.044,.055,.912,.89);
                    crop.Freeze();b.Background=crop;
                }
                AutomationProperties.SetName(b,names[index]);
                b.Click+=delegate {ApplyGalleryItem(index);};
                cards[index]=b;
                if(index!=Art.Local)BindLargerView(index);
                grid.Children.Add(b);
            }
            ShowGalleryTab(0);
        }

        // 点击只换图，不翻页、不启动客户端。选中原来的图片可恢复暂停的壁纸。
        void ApplyGalleryItem(int index) {
            if(!showingLauncher||disposed||quitting)return;
            if(nowStarting){startFeedback="透明分层正在启动，请稍候。";RefreshLauncher();return;}
            startFeedback="";
            if(index==Art.Local&&String.IsNullOrEmpty(opt.Custom)){ChooseFile();return;}
            SelectArt(index,opt.Custom);
        }
        void ShowGalleryTab(int tab) {
            if(galleryTab==tab)return;
            galleryTab=tab;
            var grid=Find<UniformGrid>("GalleryGrid");
            int count=0;
            for(int i=0;i<cards.Length;i++){
                bool show=tab==0||(i!=Art.Local&&WhichGroup(i)==GalleryGroups[tab]);
                cards[i].Visibility=show?Visibility.Visible:Visibility.Collapsed;
                if(show)count++;
            }
            grid.Rows=tab==0?2:1;grid.Columns=tab==0?7:count;
            for(int i=0;i<LibraryTabs.Length;i++){
                var b=Find<Button>(LibraryTabs[i]);
                b.Background=i==tab?Paint("#116D64"):Brushes.Transparent;
                b.Foreground=i==tab?Brushes.White:Paint("#3D5955");
                AutomationProperties.SetHelpText(b,i==tab?"当前分类":"只浏览此分类，不切换壁纸");
            }
            RefreshImport();
        }

        // 全部视图的空白槽位可以直接导入。按分类浏览时始终在右上方保留选取本地图片的入口。
        void RefreshImport() {
            bool hasPhoto=!String.IsNullOrEmpty(opt.Custom);
            var choose=Find<Button>("GalleryChoose");
            choose.Visibility=galleryTab==0&&!hasPhoto?Visibility.Collapsed:Visibility.Visible;
            choose.Content=hasPhoto?"更换本地图片":"＋ 选择本地图片";
        }
        // 切换不同客户端、换图或暂停时才更新选中态。浏览其他分类时不强制跳回当前图。
        void RefreshGallery(bool plain) {
            var local=photos[Art.Local].Background;
            int mark=plain?-1:opt.Index;
            if(lastPicked==opt.Index&&lastProfile==editingLayer&&lastMarked==mark&&lastLocalBrush==local)return;
            bool moved=lastPicked!=opt.Index||lastProfile!=editingLayer;
            lastProfile=editingLayer;lastPicked=opt.Index;lastMarked=mark;
            if(moved&&cards[opt.Index].Visibility!=Visibility.Visible)ShowGalleryTab(0);
            if(lastLocalBrush!=local){
                lastLocalBrush=local;
                var slot=cards[Art.Local];slot.Background=local;
                if(String.IsNullOrEmpty(opt.Custom)){
                    slot.ToolTip="选择本机的 PNG、JPEG 或 BMP 图片";
                    zooms[Art.Local]=null;
                }else{
                    if(zooms[Art.Local]==null)BindLargerView(Art.Local);
                    zooms[Art.Local].Background=local;
                }
            }
            for(int i=0;i<cards.Length;i++){
                bool empty=i==Art.Local&&String.IsNullOrEmpty(opt.Custom);
                cards[i].Tag=empty?"empty":i==mark?"chosen":"paper";
                AutomationProperties.SetHelpText(cards[i],empty?"选择本地图片":i==mark?"当前壁纸":
                    "应用到"+(editingLayer?"透明分层":"普通壁纸"));
            }
            Find<TextBlock>("GalleryHint").Text=plain?(editingLayer?"点图恢复分层壁纸":"点图启用普通壁纸"):"悬停预览  ·  点击换图";
            RefreshImport();
        }

        // 预览气泡展示用户已经选择的图片或内置作品，内容不包含路径、工作区画面或聊天信息。
        void BindLargerView(int index) {
            var artView=new Border{Width=344,Height=194,CornerRadius=new CornerRadius(8),
                Background=photos[index].Background};
            zooms[index]=artView;
            var info=new Grid{Margin=new Thickness(4,10,4,4)};
            var font=new FontFamily("Times New Roman, SimSun");
            info.Children.Add(new TextBlock{Text=names[index],FontFamily=font,FontSize=16,
                FontWeight=FontWeights.Bold,Foreground=Brushes.White});
            string credit=index==Art.Local?"本地图片":WhichGroup(index)==1?credits[index-Art.Collection]:
                WhichGroup(index)==2?"雪山风光":"花境精选";
            info.Children.Add(new TextBlock{Text=credit,FontFamily=font,FontSize=13,Foreground=Paint("#C1DDD8"),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center});
            var body=new StackPanel();
            body.Children.Add(artView);body.Children.Add(info);
            var tip=new ToolTip{Background=Brushes.Transparent,BorderThickness=new Thickness(0),
                Padding=new Thickness(0),Placement=PlacementMode.Top,VerticalOffset=-3,
                Content=new Border{Child=body,Background=Paint("#112D31"),Padding=new Thickness(7),CornerRadius=new CornerRadius(12)}};
            if(index!=Art.Local){
                // 只在停留时加载较清晰的预览，浏览过程中最多保留一张放大图。
                tip.Opened+=delegate {
                    if(!showingLauncher||disposed)return;
                    try {
                        var src=Art.LibrarySample(index,688);
                        var brush=new ImageBrush(src){Stretch=Stretch.UniformToFill};
                        brush.Freeze();artView.Background=brush;
                    }catch(InvalidOperationException){artView.Background=cards[index].Background;}
                    catch(System.IO.IOException){artView.Background=cards[index].Background;}
                    catch(NotSupportedException){artView.Background=cards[index].Background;}
                };
                tip.Closed+=delegate {artView.Background=cards[index].Background;};
            }
            cards[index].ToolTip=tip;
        }
    }
}
