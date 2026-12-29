// 只负责本地壁纸的解码、取景和透明度。只创建内存位图，不读取屏幕内容。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;

namespace Huajing
{
    internal sealed class Art : IDisposable
    {
        // 索引 0 至 4 沿用首版顺序，本地图片保留第 4 号位。新作品从 5 开始。
        public const int Local = 4;
        public const int Collection = 5;
        public const int Landscapes = 10;
        private static readonly string[] Names = { "Blossom.png", "Ink.png", "Cosmos.png", "Jade.png", null,
            "Almond.jpg", "Starry.jpg", "Wheat.jpg", "Irises.jpg", "Rhone.jpg",
            "Aurora.png","Glacier.png","IceLake.png","Alpenglow.png" };
        public static int Count { get { return Names.Length; } }
        public double Ratio { get { return (double)source.Width/source.Height; } }

        // 浏览作品时只解码小图，选中壁纸后再加载完整 JPEG。文件流关闭后图片仍可使用。
        public static BitmapSource PaintingThumbnail(int index)
        {
            if (index < Collection || index >= Count) throw new ArgumentOutOfRangeException("index");
            return LibrarySample(index,408);
        }
        // 仅从内置资源生成指定尺寸的样图。悬停不创建全尺寸 Art，也不重新读取本地文件。
        internal static BitmapSource LibrarySample(int index,int width) {
            if(index<0||index>=Count||index==Local)throw new ArgumentOutOfRangeException("index");
            if(width<1||width>1024)throw new ArgumentOutOfRangeException("width");
            using (Stream stream = typeof(Art).Assembly.GetManifestResourceStream(Names[index])) {
                var thumb = new BitmapImage();
                thumb.BeginInit();
                thumb.CacheOption = BitmapCacheOption.OnLoad;
                thumb.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                thumb.StreamSource = stream;
                thumb.DecodePixelWidth = width;
                thumb.EndInit();
                thumb.Freeze();
                return thumb;
            }
        }
        private const PixelFormat Pixels = PixelFormat.Format32bppPArgb;
        private Bitmap source;
        // 在壁纸本身离线压缩高光或暗部，得到带风景的完整阅读底图。画面中央不再铺设纯色块。
        // 先按整幅图的明暗分布定白点，再以同一条曲线映射三通道；只在换图或设定改变时执行。
        internal static unsafe void ReadingTone(Bitmap image,bool dark,int protection) {
            if(protection<=0)return;
            int width=image.Width,height=image.Height;
            int channels=Image.GetPixelFormatSize(image.PixelFormat)/8;
            if(channels!=3&&channels!=4)throw new ArgumentException("无效的底图像素格式。");
            var bits=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadWrite,image.PixelFormat);
            try {
                int[] histogram=new int[256];int samples=0;
                for(int y=0;y<height;y+=Math.Max(1,height/72)){
                    byte* row=(byte*)bits.Scan0+y*bits.Stride;
                    for(int x=0;x<width;x+=Math.Max(1,width/128)) {
                        byte* pixel=row+x*channels;
                        int value=(54*pixel[2]+183*pixel[1]+19*pixel[0]+128)>>8;
                        histogram[dark?value:255-value]++;samples++;
                    }
                }
                int white=255,sum=0;
                while(white>92 && (sum+=histogram[white])<=samples/100)white--;
                double cap=(dark?96:78)-.96*(Math.Min(96,Math.Max(60,protection))-60);
                byte[] curve=new byte[256];
                for(int i=0;i<256;i++){
                    double k=(dark?i:255-i)/(double)white;
                    double intensity=cap*(k>1?.91+.09*Math.Min(1,(k-1)*.8):.91*Math.Pow(k,.88));
                    curve[i]=(byte)Math.Round(dark?intensity:255-intensity);
                }
                for(int y=0;y<height;y++){
                    byte* pixel=(byte*)bits.Scan0+y*bits.Stride;
                    for(int x=0;x<width;x++,pixel+=channels){
                        for(int c=0;c<3;c++){
                            // 预览中的透明 PNG 先合到与 JPEG 编码相同的深蓝底，再做静态调色。
                            int v=pixel[c];
                            if(channels==4 && pixel[3]<255)v=Math.Min(255,v+((255-pixel[3])*(c==0?39:c==1?23:13)+127)/255);
                            pixel[c]=curve[v];
                        }
                        if(channels==4)pixel[3]=255;
                    }
                }
            }finally{image.UnlockBits(bits);}
        }

        // 构造完成后仅保留解码后的图像。错误不包含本地文件名，便于直接显示。
        public Art(int index, string customPath)
        {
            try
            {
                if (index >= 0 && index < Names.Length && index != Local)
                {
                    using (Stream input = typeof(Art).Assembly.GetManifestResourceStream(Names[index]))
                    {
                        if (input == null) throw new InvalidDataException("缺少内置壁纸，请使用完整版本。");
                        source = Decode(input, Path.GetExtension(Names[index]));
                    }
                }
                else if (index == Local)
                {
                    string path = LocalFile(customPath);
                    using (FileStream input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (input.Length == 0 || input.Length > 64L * 1024 * 1024)
                            throw new InvalidDataException("请选择非空且不超过 64 MB 的图片。");
                        source = Decode(input, Path.GetExtension(path).ToLowerInvariant());
                    }
                }
                else throw new InvalidDataException("没有找到这个壁纸主题。");
            }
            catch (InvalidDataException) { throw; }
            catch (UnauthorizedAccessException e) { throw new IOException("无法打开图片，请检查读取权限。", e); }
            catch (IOException e) { throw new IOException("无法读取壁纸，请确认图片仍在本机。", e); }
            catch (Exception e) { throw new InvalidDataException("图片无法解码，请换一张 PNG、JPEG 或 BMP 图片。", e); }
        }

        // 仅接受带盘符的绝对路径，拒绝共享目录、网络映射盘、设备路径和重定向链接。
        private static string LocalFile(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.Length < 4 || !Char.IsLetter(path[0]) ||
                path[1] != ':' || (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0)
                throw new InvalidDataException("请从本机磁盘选择图片。");
            string full = Path.GetFullPath(path);
            DriveType type = new DriveInfo(Path.GetPathRoot(full)).DriveType;
            if (type != DriveType.Fixed && type != DriveType.Removable && type != DriveType.Ram)
                throw new InvalidDataException("请先把壁纸保存到本机磁盘。");
            string current = Path.GetPathRoot(full);
            foreach (string part in full.Substring(current.Length).Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("请将图片另存到普通本地文件夹，再重新选择。");
            }
            return full;
        }

        // 检查与正式解码相同的本地路径限制。时间和长度只在内存中判断图片是否更新。
        internal static void FileStamp(string path,out long timestamp,out long length) {
            var file=new FileInfo(LocalFile(path));
            length=file.Length;timestamp=file.LastWriteTimeUtc.Ticks;
        }

        // 按扩展名指定系统解码器。先检查图片尺寸，再申请像素内存，防止超大图占满内存。
        private static Bitmap Decode(Stream input, string extension)
        {
            const BitmapCreateOptions options = BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile;
            BitmapDecoder decoder;
            switch (extension)
            {
                case ".png": decoder = new PngBitmapDecoder(input, options, BitmapCacheOption.None); break;
                case ".jpg":
                case ".jpeg": decoder = new JpegBitmapDecoder(input, options, BitmapCacheOption.None); break;
                case ".bmp": decoder = new BmpBitmapDecoder(input, options, BitmapCacheOption.None); break;
                default: throw new InvalidDataException("请选择 PNG、JPEG 或 BMP 图片。");
            }
            BitmapFrame frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w < 1 || h < 1 || w > 16384 || h > 16384 || (long)w * h > 50000000L)
                throw new InvalidDataException("图片过大，请将长边缩至 16384 像素以内，总像素不超过 5000 万。");

            // 直接复制预乘 BGRA 数据到图形缓冲区，使图像与文件流彻底分离。
            Bitmap result = new Bitmap(w, h, Pixels);
            try
            {
                BitmapSource data = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
                BitmapData dst = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, Pixels);
                try
                {
                    if (dst.Stride < 4 * w) throw new InvalidDataException("图片行宽无效。");
                    data.CopyPixels(System.Windows.Int32Rect.Empty, dst.Scan0, checked(dst.Stride * h), dst.Stride);
                }
                finally { result.UnlockBits(dst); }

                // 手机照片常用 EXIF 保存方向，先旋转再按窗口比例裁切。
                if (decoder is JpegBitmapDecoder)
                {
                    RotateFlipType orientation = Orientation(frame);
                    if (orientation != RotateFlipType.RotateNoneFlipNone) result.RotateFlip(orientation);
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        // 覆盖 EXIF 的八种方向。缺少或损坏的非必要元数据不会阻止正常照片显示。
        private static RotateFlipType Orientation(BitmapFrame frame)
        {
            try
            {
                BitmapMetadata metadata = frame.Metadata as BitmapMetadata;
                if (metadata != null)
                {
                    switch (Convert.ToInt32(metadata.GetQuery("/app1/ifd/{ushort=274}")))
                    {
                        case 2: return RotateFlipType.RotateNoneFlipX;
                        case 3: return RotateFlipType.Rotate180FlipNone;
                        case 4: return RotateFlipType.RotateNoneFlipY;
                        case 5: return RotateFlipType.Rotate90FlipX;
                        case 6: return RotateFlipType.Rotate90FlipNone;
                        case 7: return RotateFlipType.Rotate270FlipX;
                        case 8: return RotateFlipType.Rotate270FlipNone;
                    }
                }
            }
            catch (Exception) { /* 忽略不可用的方向标记，保留像素原始方向。 */ }
            return RotateFlipType.RotateNoneFlipNone;
        }

        // 返回值由调用方释放。浓度最高为 100%，正式叠加仍按阅读区和夜间设置淡化。
        public Bitmap Render(int width, int height, int strength, int blur, int focus, bool night, int anchor=50, bool isBackground=false)
        {
            if (source == null) throw new ObjectDisposedException("Art", "壁纸已释放。");
            if (width < 1 || height < 1 || width > 16384 || height > 16384 || (long)width * height > 33554432L)
                throw new ArgumentOutOfRangeException("width", "窗口尺寸超出壁纸支持范围。");
            double opacity = Math.Max(0, Math.Min(100, strength)) * (night ? 0.0065 : 0.01);
            double fade = Math.Max(0, Math.Min(100, focus)) * 0.01;
            blur = Math.Max(0, Math.Min(24, blur));

            // 按窗口宽高比居中填满。轻微保留上方空间，让杏花枝条在横向窗口中仍然可见。
            float scale = Math.Min((float)source.Width / width, (float)source.Height / height);
            float sw = Math.Min(source.Width, width * scale), sh = Math.Min(source.Height, height * scale);
            RectangleF crop = new RectangleF((source.Width-sw)*Math.Max(0,Math.Min(100,anchor))*.01f,
                (source.Height-sh)*(isBackground?.49f:.28f), sw, sh);
            Bitmap output = new Bitmap(width, height, Pixels);
            try
            {
                if (opacity == 0) return output;
                if (blur == 0) ScaleTo(source, output, crop);
                else
                {
                    // 缩小后再放大，只模糊壁纸本身。依据窗口尺寸缩放采样半径，让预览与大图接近。
                    double factor = 1 + blur * Math.Min(2.0, Math.Max(width / 1920.0, height / 1080.0));
                    int mw = Math.Max(1, (int)Math.Round(width / factor));
                    int mh = Math.Max(1, (int)Math.Round(height / factor));
                    using (Bitmap small = new Bitmap(mw, mh, Pixels))
                    {
                        ScaleTo(source, small, crop);
                        ScaleTo(small, output, new RectangleF(0, 0, mw, mh));
                    }
                }
                if (fade > 0 || opacity < 1) ApplyOpacity(output, opacity, fade);
                return output;
            }
            catch { output.Dispose(); throw; }
        }

        // 分层主题只传递像素的本地 JPEG 副本，不带本地路径或原始照片元数据。
        public string BackgroundData(int shade,bool dark,int protection) {
            if (source==null) throw new ObjectDisposedException("Art");
            double factor=Math.Min(1.0,2560.0/Math.Max(source.Width,source.Height));
            int w=Math.Max(1,(int)Math.Round(source.Width*factor));
            int h=Math.Max(1,(int)Math.Round(source.Height*factor));
            using (var b=new Bitmap(w,h,PixelFormat.Format24bppRgb))
            using (var stream=new MemoryStream()) {
                using (var g=Graphics.FromImage(b)) {
                    g.Clear(Color.FromArgb(13,23,39));
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(source,new Rectangle(0,0,w,h),0,0,source.Width,source.Height,GraphicsUnit.Pixel);
                }
                ReadingTone(b,dark,protection);
                using(var g=Graphics.FromImage(b)) {
                    // 在编码时合成一次均匀的亮度遮罩。滚动时只需显示一张静态图片。
                    var tint=dark?Color.FromArgb(10,20,36):Color.FromArgb(240,246,251);
                    using(var brush=new SolidBrush(Color.FromArgb(Math.Max(0,Math.Min(255,shade)),tint)))
                        g.FillRectangle(brush,0,0,w,h);
                }
                var codec=Array.Find(ImageCodecInfo.GetImageEncoders(), delegate(ImageCodecInfo e) {return e.MimeType=="image/jpeg";});
                foreach(long quality in new long[]{92L,83L,71L}) {
                    stream.SetLength(0);stream.Position=0;
                    using(var args=new EncoderParameters(1)){
                        args.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,quality);
                        b.Save(stream,codec,args);
                    }
                    if (stream.Length<=4*1024*1024) return Convert.ToBase64String(stream.GetBuffer(),0,(int)stream.Length);
                }
                throw new InvalidDataException("壁纸较大，请更换尺寸较小的照片。");
            }
        }

        // 高质量双三次插值，边沿采用镜像延拓，避免出现透明边线。
        private static void ScaleTo(Bitmap input, Bitmap output, RectangleF crop)
        {
            using (Graphics g = Graphics.FromImage(output))
            using (ImageAttributes attrs = new ImageAttributes())
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(input, new Rectangle(0, 0, output.Width, output.Height),
                    crop.X, crop.Y, crop.Width, crop.Height, GraphicsUnit.Pixel, attrs);
            }
        }

        // 平滑阶跃使淡化区域的边缘与两端斜率都连续，避免肉眼可见的遮罩接缝。
        private static double Smooth(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return t * t * (3 - 2 * t);
        }

        // 分轴预计算阅读区的权重，每个像素仅需一次乘法即可合并横纵遮罩。
        private static unsafe void ApplyOpacity(Bitmap image, double opacity, double fade)
        {
            int w = image.Width, h = image.Height;
            int[] columns = new int[w], rows = new int[h];
            int alpha = (int)Math.Round(opacity * 256);
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5) / w;
                double middle = Smooth((u - 0.045) / 0.335) * Smooth((0.995 - u) / 0.275);
                columns[x] = (int)Math.Round(alpha * fade * middle * 256);
            }
            for (int y = 0; y < h; y++)
            {
                double v = (y + 0.5) / h;
                rows[y] = (int)Math.Round(256 * Smooth((v - 0.04) / 0.265));
            }

            // 像素按 BGRA 预乘格式存放。只在锁定有效期内按实际行距访问，四个通道等比缩放。
            BitmapData pixels = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, Pixels);
            try
            {
                if (Math.Abs((long)pixels.Stride) < w * 4L) throw new InvalidDataException("壁纸缓冲区行宽无效。");
                for (int y = 0; y < h; y++)
                {
                    byte* p = (byte*)pixels.Scan0 + y * pixels.Stride;
                    int row = rows[y];
                    for (int x = 0; x < w; x++, p += 4)
                    {
                        int a = alpha - ((columns[x] * row + 32768) >> 16);
                        p[0] = (byte)((p[0] * a + 128) >> 8);
                        p[1] = (byte)((p[1] * a + 128) >> 8);
                        p[2] = (byte)((p[2] * a + 128) >> 8);
                        p[3] = (byte)((p[3] * a + 128) >> 8);
                    }
                }
            }
            finally { image.UnlockBits(pixels); }
        }

        // 更换壁纸或退出程序时及时归还原图内存，允许重复释放。
        public void Dispose()
        {
            if (source != null) { source.Dispose(); source = null; }
        }
    }
}
