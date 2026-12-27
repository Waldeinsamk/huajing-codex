// 编译期绘制独立的五瓣花程序图标，并打包为多分辨率 ICO 文件。
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Collections.Generic;

class MakeIcon {
    // 在统一的 128 单位画布上绘制标志，保留四角透明像素。
    static byte[] Layer(int size) {
        using (Bitmap b = new Bitmap(size, size))
        using (Graphics g = Graphics.FromImage(b))
        using (MemoryStream s = new MemoryStream()) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size / 128f, size / 128f);
            using (var fill = new LinearGradientBrush(new Point(0,0),new Point(100,120),
                              Color.FromArgb(25,143,136),Color.FromArgb(10,69,68))) {
                g.FillEllipse(fill, 1, 1, 126, 126);
            }
            // 旋转五次相同的花瓣，中央以淡金色点缀。
            g.TranslateTransform(64,64);
            for (int i=0; i<5; i++) {
                g.FillEllipse(Brushes.White, -16, -49, 32, 40);
                g.RotateTransform(72);
            }
            using (var core = new SolidBrush(Color.FromArgb(255,202,111))) {
                g.FillEllipse(core,-9,-9,18,18);
            }
            b.Save(s, ImageFormat.Png);
            return s.ToArray();
        }
    }

    // 写入 ICO 目录表和各尺寸的 PNG 图层。
    static void Main(string[] args) {
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        List<byte[]> items = new List<byte[]>();
        using (var output = new BinaryWriter(File.Create(args[0]))) {
            output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)sizes.Length);
            int offset = 6 + sizes.Length*16;
            foreach (int size in sizes) {
                var item = Layer(size); items.Add(item);
                output.Write((byte)size); output.Write((byte)size); output.Write((ushort)0);
                output.Write((ushort)1); output.Write((ushort)32);
                output.Write(item.Length); output.Write(offset);
                offset += item.Length;
            }
            foreach (var item in items) output.Write(item);
        }
    }
}
