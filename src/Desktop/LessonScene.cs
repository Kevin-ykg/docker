using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace VisionDeployLab;

// 动画与图解共用一幅矢量图。这里只处理教学时间，不触发 Docker 或 HTTP。
public sealed class LessonScene : FrameworkElement
{
    const string Aqua = "#52E3C4", Blue = "#77BDFF", Gold = "#FFCB76", White = "#E9F4FF", Muted = "#A5BDD2";
    static readonly Typeface Regular = new("Microsoft YaHei UI");
    static readonly Typeface Strong = new(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static readonly Dictionary<string, SolidColorBrush> ColorsByHex = new();
    static SolidColorBrush Ink(string hex)
    {
        if (!ColorsByHex.TryGetValue(hex, out var color))
        {
            color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            color.Freeze();
            ColorsByHex[hex] = color;
        }
        return color;
    }

    public ImageSource? Before, After;
    // 公开版不包含现场图片。用矢量示意图解释输入与标注，实操页始终读取真实服务响应。
    public static ImageSource Example(bool marked)
    {
        var drawing = new DrawingGroup();
        using (var g = drawing.Open())
        {
            g.DrawRectangle(Ink("#192735"), null, new Rect(0, 0, 160, 160));
            g.PushTransform(new RotateTransform(14, 80, 80));
            g.DrawRoundedRectangle(Ink("#516372"), null, new Rect(-20, 43, 200, 50), 4, 4);
            g.DrawEllipse(Ink("#F4FAFF"), null, new Point(63, 62), 11, 6);
            g.Pop();
            if (marked) g.DrawRectangle(Ink("#8052E3C4"), new Pen(Ink(Gold), 2), new Rect(53, 29, 32, 24));
        }
        return new DrawingImage(drawing);
    }
    public int Chapter, Step;
    public double Progress;
    DrawingContext d = null!;
    double Part(int step, double from = 0, double to = 1)
    {
        if (Step != step) return Step > step ? 1 : 0;
        double t = Math.Clamp((Progress - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
    void Box(double x, double y, double w, double h, string fill, string? stroke = null, double radius = 10) =>
        d.DrawRoundedRectangle(Ink(fill), stroke == null ? null : new Pen(Ink(stroke), 1.5), new Rect(x, y, w, h), radius, radius);
    void Line(double x, double y, double X, double Y, string color, double width = 2) =>
        d.DrawLine(new Pen(Ink(color), width), new(x, y), new(X, Y));
    void Dot(double x, double y, double r, string fill) => d.DrawEllipse(Ink(fill), null, new(x, y), r, r);
    void Text(string s, double x, double y, double size = 16, string color = White, bool bold = false)
    {
        var text = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            bold ? Strong : Regular, size, Ink(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        d.DrawText(text, new(x - text.Width / 2, y - text.Height / 2));
    }
    void Poly(string color, params Point[] points)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(points[0], true, true);
            for (int i = 1; i < points.Length; i++) path.LineTo(points[i], true, false);
        }
        d.DrawGeometry(Ink(color), null, shape);
    }
    void Arrow(double x, double y, double end, string color, double progress)
    {
        int sign = Math.Sign(end - x);
        Line(x, y, end, y, "#385269", 2);
        var cx = x + (end - x) * progress;
        Line(x, y, cx, y, color, 3);
        Poly(progress == 1 ? color : "#577288", new Point(end + sign * 3, y), new Point(end - sign * 9, y - 6), new Point(end - sign * 9, y + 6));
        if (progress > 0 && progress < 1) { Dot(cx, y, 10, "#332DEFDC"); Dot(cx, y, 5, color); }
    }
    void Photo(double x, double y, double size, ImageSource? image)
    {
        if (image == null) return;
        d.PushClip(new RectangleGeometry(new Rect(x, y, size, size), 7, 7));
        d.DrawImage(image, new Rect(x, y, size, size));
        d.Pop();
    }

    protected override void OnRender(DrawingContext context)
    {
        d = context;
        d.PushTransform(new ScaleTransform(ActualWidth / 1192, ActualHeight / 304));
        for (int x = 14; x < 1192; x += 24)
            for (int y = 12; y < 304; y += 24) Dot(x, y, 1, "#203346");
        if (Chapter == 0) Deployment(); else Request();
        d.Pop();
    }

    void Deployment()
    {
        // 三个部件保持位置不变，让镜像层、容器进程、只读挂载分别出现。
        double build = Part(1, .03, .75), run = Part(2, .05, .67), mount = Part(3, .05, .76), ready = Part(4, .05, .68);
        Text("本机项目", 150, 29, 20, White, true);
        string[] materials = ["C++ 检测程序", "图像处理库", "模型运行库"];
        for (int i = 0; i < 3; i++)
        {
            var t = Part(0, i * .13, i * .13 + .32);
            double x = 36 - 20 * (1 - t), y = 60 + 55 * i;
            d.PushOpacity(.55 + .45 * t);
            Box(x, y, 228, 44, "#182F47", Step == 0 && t < 1 ? Blue : "#305374", 8);
            Box(x + 14, y + 10, 24, 24, "#264968", null, 5);
            if (i == 0) Text("C++", x + 26, y + 22, 10, Blue, true);
            if (i == 1)
            {
                Dot(x + 31, y + 16, 2, Blue);
                Poly(Blue, new Point(x + 17, y + 29), new Point(x + 22, y + 19), new Point(x + 28, y + 25), new Point(x + 31, y + 23), new Point(x + 35, y + 29));
            }
            if (i == 2) for (int k = 0; k < 3; k++) { Dot(x + 20 + k * 6, y + 22 + (k == 1 ? -3 : 3), 3, Blue); }
            Text(materials[i], x + 132, y + 22, 17);
            d.Pop();
        }
        Text("Dockerfile 写明打包步骤", 150, 247, 15, Muted);
        Arrow(287, 135, 408, Blue, build);
        Text("构建", 348, 100, 16, Blue, true);

        Text("镜像", 556, 29, 20, White, true);
        for (int k = 0; k < 3; k++)
        {
            var t = Part(1, .17 + .16 * k, .52 + .16 * k);
            double x = 556, y = 169 - 32 * k - 14 * (1 - t);
            d.PushOpacity(.38 + .62 * t);
            Point a = new(x - 112, y), b = new(x, y - 42), c = new(x + 112, y), e = new(x, y + 42);
            Poly("#22517F", a, e, new Point(x, y + 60), new Point(x - 112, y + 18));
            Poly("#193F6B", c, e, new Point(x, y + 60), new Point(x + 112, y + 18));
            Poly(k == 2 ? "#4B9FEE" : "#317FC2", a, b, c, e);
            Line(x - 112, y, x, y + 42, Blue, 1.5);
            Line(x, y + 42, x + 112, y, Blue, 1.5);
            Dot(x + 86, y + 19, 2.5, "#A9DBFF");
            if (k == 2)
            {
                Line(x - 55, y - 21, x + 57, y + 21, "#B4DFFF", 6);
                Line(x - 55, y + 21, x + 57, y - 21, "#B4DFFF", 6);
            }
            d.Pop();
        }
        Text("visiondeploylab:1", 556, 247, 16, Blue, true);
        Text("可重复使用的程序包", 556, 274, 16, Muted);
        Arrow(700, 135, 816, Aqua, run);
        Text("启动", 758, 100, 16, Aqua, true);
        Box(844, 14, 327, 208, "#102831", Step >= 2 ? "#37BFA9" : "#28525D", 17);
        Text("Linux 容器", 951, 43, 19, White, true);
        Box(1030, 29, 120, 29, ready == 1 ? "#1C5348" : "#1D3945", null, 14);
        Text(ready == 1 ? "服务就绪" : run == 1 ? "运行中" : "等待启动", 1090, 43, 14, ready == 1 ? Aqua : Muted, true);
        d.PushOpacity(.45 + .55 * run);
        for (int row = 0; row < 2; row++)
        {
            double y = 71 + 39 * row;
            Box(875, y, 265, 33, "#184451", "#29616A", 6);
            for (int led = 0; led < 3; led++) Dot(894 + led * 12, y + 16, 3.6, run == 1 ? (led == 1 ? Gold : Aqua) : "#558291");
            for (int i = 0; i < 9; i++) Line(1060 + 7 * i, y + 10, 1060 + 7 * i, y + 23, "#6BA6AA", 2.3);
        }
        Text("C++ 检测服务", 992, 87, 16, White, true);
        Text("端口 8080", 992, 126, 15, Aqua);
        d.Pop();
        Text(ready == 1 ? "已就绪，可以接收图片" : mount == 1 ? "白墨模型已加载，正在预热" : run == 1 ? "等待加载模型" : "运行检测服务的独立环境", 1007, 178, 16, ready == 1 ? Aqua : Muted);
        Box(844, 251, 327, 41, "#322D24", "#86683C", 9);
        Box(865, 262, 18, 7, Gold, null, 2);
        Box(865, 266, 30, 16, Gold, null, 3);
        Text("本机模型文件夹    ink.onnx", 1026, 271, 16, Gold, true);
        Line(1007, 251, 1007, 222, mount > 0 ? Gold : "#62533C", 2);
        Poly(mount > 0 ? Gold : "#62533C", new Point(1007, 218), new Point(1000, 230), new Point(1014, 230));
        Text("只读挂载", 1060, 236, 14, Gold);
        if (mount > 0 && mount < 1)
        {
            double y = 267 - 93 * mount;
            Box(953, y - 15, 108, 30, "#FED68C", null, 7);
            Text("ink.onnx", 1007, y, 15, "#393225", true);
        }
        if (ready > 0 && ready < 1)
        {
            Box(881, 198, 252, 4, "#274C55");
            Box(881, 198, 252 * ready, 4, Aqua);
        }
        if (build > 0 && build < 1) for (int i = 0; i < 3; i++)
        {
            double t = Part(1, i * .1, .45 + i * .1);
            if (t > 0 && t < 1) Box(242 + t * 245, 75 + i * 55 + (1 - i) * 48 * t, 42, 16, Blue, null, 5);
        }
        if (run > 0 && run < 1)
        {
            double x = 678 + 166 * run;
            for (int i = 0; i < 3; i++) Box(x - 19, 115 + i * 14, 38, 10, Aqua, null, 4);
        }
    }

    void Request()
    {
        double select = Part(0, .04, .65), send = Part(1, .02, .78), scan = Part(2, .04, .80),
               receive = Part(3, .01, .8), show = Part(4, .04, .65);
        Box(22, 16, 297, 272, "#142940", "#416B93", 16);
        Text("Windows 桌面程序", 170, 44, 19, White, true);
        Box(51, 69, 238, 157, "#091420", "#47749B", 9);
        d.PushOpacity(.45 + .55 * select);
        Photo(95, 73, 149, Before);
        d.Pop();
        if (show > 0)
        {
            d.PushOpacity(show);
            Photo(95, 73, 149, After);
            d.Pop();
        }
        Line(170, 226, 170, 239, "#47749B", 6);
        Line(127, 239, 213, 239, "#47749B", 5);
        Text(show == 1 ? "已显示 1 处白墨残留" : "WPF 读取一张 JPG", 170, 263, 16, Blue, true);
        Box(873, 16, 297, 272, "#102D32", "#328A82", 16);
        Text("Linux 容器", 1021, 44, 19, White, true);
        Text("C++ 检测服务   ·   CPU", 1021, 261, 16, Aqua, true);
        Box(935, 68, 172, 162, "#0C2026", "#27575D");
        if (send < 1)
        {
            Text("模型已就绪", 1021, 134, 17, Aqua, true);
            Text("等待图片", 1021, 163, 16, Muted);
        }
        else
        {
            Photo(947, 74, 148, scan == 1 ? After : Before);
            if (Step == 2 && scan < 1)
            {
                double y = 75 + 145 * scan;
                Box(947, y - 12, 148, 12, "#4353EACD", null, 1);
                Line(947, y, 1095, y, Aqua, 3);
            }
        }
        Text("HTTP 请求   ·   图片内容 + 检测参数", 596, 45, 18, Blue, true);
        Arrow(341, 92, 850, Blue, send);
        Text("本机 8787", 392, 144, 16, Blue, true);
        Text("容器 8080", 800, 144, 16, Aqua, true);
        Box(496, 125, 200, 38, "#1B3048", "#344E68", 18);
        Text("Docker 端口映射", 596, 144, 16);
        Arrow(850, 199, 341, Gold, receive);
        Text("HTTP 响应   ·   检测数据 + 标注图", 596, 246, 18, Gold, true);
        if (Step == 1 && send < 1)
        {
            double x = 351 + send * 488;
            Box(x - 27, 65, 54, 54, "#B9DEFF", null, 8);
            Photo(x - 24, 68, 48, Before);
        }
        if (Step == 3 && receive < 1)
        {
            double x = 838 - receive * 484;
            Box(x - 49, 170, 98, 57, "#FCE0A2", null, 7);
            Photo(x - 44, 175, 47, After);
            Text("1 处", x + 25, 189, 13, "#573C16", true);
            Text("85.7%", x + 25, 207, 12, "#573C16");
        }
        if (show == 1)
        {
            Line(156, 107, 211, 93, Gold, 1.5);
            Box(208, 80, 73, 28, "#533E17", "#F6CB6E", 5);
            Text("85.7%", 245, 94, 15, Gold, true);
        }
    }
}
