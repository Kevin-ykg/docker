using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace VisionDeployLab;

public partial class DockerLesson : UserControl
{
    // 每一段只回答一个问题。鼠标选段时只演该段，播放键恢复连续播放。
    static readonly (string Name, string Description)[][] Story = [
        [
            ("准备材料","Docker 是帮你打包和运行程序的工具。换一台机器时，你不想再逐个安装读图和检测用的库。把准备步骤写成一份说明，叫 Dockerfile。"),
            ("构建镜像","点“构建镜像”，桌面程序就让 Docker 按这份说明编译程序，把它和运行库打成一个包。这个包叫“镜像”，可以重复使用。此时程序还没启动。"),
            ("启动容器","点“启动容器”，桌面程序就让 Docker 用镜像创建一个独立的运行环境，叫“容器”。里面的 C++ 程序开始运行，Windows 上的窗口负责操作它。"),
            ("读取模型","我们把本机的模型文件夹接到容器里，这叫“挂载”。服务从里面读取 ink.onnx。这里只允许读取，容器不能修改原文件。"),
            ("确认就绪","模型先试跑一次。通过检查后，检测程序就能持续接收任务了。接收任务的入口叫“端口”，这里的编号是 8080。")
        ],[
            ("选一张图","你正在用的窗口是用 WPF 做的。选图时，窗口读取这张图的内容。容器无法直接打开你电脑上的图库，所以要把图片内容发过去。"),
            ("发送请求","WPF 按 HTTP 通信规则，把图片内容发到本机 8787 端口。Docker 将这次请求转到容器的 8080 端口，交给检测服务。"),
            ("执行检测","容器里的 C++ 服务解码图片，用已经加载的白墨模型找缺陷，再把结果画回图上。换一张图片，无需重新构建镜像。"),
            ("传回结果","服务把结果整理成一份按字段排列的清单，叫 JSON。清单里有缺陷的位置、分数和面积，连同标注图和掩膜一起返回窗口。"),
            ("显示结果","WPF 从响应里读出数字和图片，在窗口中显示。本例检出 1 处白墨残留，置信度约 85.7%。服务仍在等待下一张图。")
        ]
    ];
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Stopwatch clock = new();
    readonly ProgressBar[] progress = new ProgressBar[5];
    readonly TextBlock[] labels = new TextBlock[5];
    bool continuous = true;
    int page;
    const double Seconds = 8;
    LabViewModel Vm => (LabViewModel)DataContext;
    MainWindow Host => (MainWindow)Window.GetWindow(this);
    static string[] Samples => [Files.Positive, Files.Blank, Files.Edge];
    static readonly Brush Mint = new SolidColorBrush(Color.FromRgb(87, 229, 198));
    static readonly Brush Quiet = new SolidColorBrush(Color.FromRgb(156, 179, 203));

    public DockerLesson()
    {
        InitializeComponent();
        InkSamples.Visibility = Files.HasSamples ? Visibility.Visible : Visibility.Collapsed;
        if (Files.HasSamples && File.Exists(Files.At("docs/ink-example.png")))
        {
            Scene.Before = LabViewModel.Decode(File.ReadAllBytes(Path.Combine(Files.Gallery, Files.Positive)));
            Scene.After = LabViewModel.Decode(File.ReadAllBytes(Files.At("docs/ink-example.png")));
        }
        else
        {
            Scene.Before = LessonScene.Example(false);
            Scene.After = LessonScene.Example(true);
        }
        for (int i = 0; i < 5; i++)
        {
            int index = i;
            labels[i] = new TextBlock { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 10) };
            progress[i] = new ProgressBar { Height = 4, Minimum = 0, Maximum = 1, Foreground = Mint, Background = new SolidColorBrush(Color.FromRgb(40, 59, 79)), BorderThickness = new(0) };
            var stack = new StackPanel();
            stack.Children.Add(labels[i]); stack.Children.Add(progress[i]);
            var button = new Button { Content = stack, Background = Brushes.Transparent, Padding = new(0), ToolTip = "单独播放该步骤" };
            stack.Width = 221;
            button.Click += (_, _) => Begin(Scene.Chapter, index, false);
            Steps.Children.Add(button);
        }
        CreateCards();
        CreateLocations();
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => { if (Question.Text.Length == 0) Begin(0, 0, true); };
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsVisible) Pause();
            else if (page == 2 && IsLoaded) await Operate("refresh");
        };
        Unloaded += (_, _) => Pause();
    }

    internal void Begin(int chapter, int step, bool auto)
    {
        Scene.Chapter = chapter; Scene.Step = step; Scene.Progress = 0;
        First.IsChecked = chapter == 0; Second.IsChecked = chapter == 1;
        continuous = auto;
        var segment = Story[chapter][step];
        SceneName.Text = $"{step + 1:00}    {segment.Name}";
        Caption.Text = segment.Description;
        Question.Text = chapter == 0 ? "Docker 怎么让检测程序跑起来？" : "一张图片怎么从窗口到容器，再回来？";
        for (int i = 0; i < 5; i++)
        {
            labels[i].Text = $"{i + 1:00}    {Story[chapter][i].Name}";
            labels[i].Foreground = i == step ? Mint : Quiet;
            progress[i].Value = i < step ? 1 : 0;
        }
        Next.Content = step < 4 ? "下一步   →" : chapter == 0 ? "看下集 · 图片往返   →" : "图解回顾   →";
        clock.Restart(); timer.Start();
        Play.Content = "Ⅱ   暂停";
        Scene.InvalidateVisual();
    }

    void Tick()
    {
        double p = Math.Min(1, clock.Elapsed.TotalSeconds / (continuous ? Seconds : 4));
        Frame(p);
        if (p >= 1)
        {
            if (continuous && Scene.Step < 4) Begin(Scene.Chapter, Scene.Step + 1, true);
            else Pause();
        }
    }

    internal void Frame(double p)
    {
        Scene.Progress = p;
        progress[Scene.Step].Value = p;
        Scene.InvalidateVisual();
    }

    internal void Pause()
    {
        timer.Stop(); clock.Stop();
        Play.Content = Scene.Progress >= 1 ? Scene.Step == 4 ? "▶   重播" : "▶   连播" : "▶   继续";
    }
    void PlayClick(object sender, RoutedEventArgs e)
    {
        if (timer.IsEnabled) { Pause(); return; }
        if (Scene.Progress >= 1) Begin(Scene.Chapter, (Scene.Step + 1) % 5, true);
        else { timer.Start(); clock.Start(); Play.Content = "Ⅱ   暂停"; }
    }
    void Restart(object sender, RoutedEventArgs e) => Begin(Scene.Chapter, 0, true);
    void ChapterClick(object sender, RoutedEventArgs e) => Begin(sender == First ? 0 : 1, 0, true);
    void Previous(object sender, RoutedEventArgs e)
    {
        if (Scene.Step == 0 && Scene.Chapter == 1) Begin(0, 4, false);
        else Begin(Scene.Chapter, Math.Max(0, Scene.Step - 1), false);
    }
    async void NextClick(object sender, RoutedEventArgs e)
    {
        if (Scene.Step < 4) Begin(Scene.Chapter, Scene.Step + 1, false);
        else if (Scene.Chapter == 0) Begin(1, 0, true);
        else await Go(1);
    }
    async void Navigate(object sender, RoutedEventArgs e) => await Go(int.Parse(((Control)sender).Tag.ToString()!));
    internal async Task Go(int to)
    {
        if (to == page) return;
        Pause();
        page = to;
        ((RadioButton)Navigation.Children[to]).IsChecked = true;
        Movie.Visibility = to == 0 ? Visibility.Visible : Visibility.Collapsed;
        Review.Visibility = to == 1 ? Visibility.Visible : Visibility.Collapsed;
        Practice.Visibility = to == 2 ? Visibility.Visible : Visibility.Collapsed;
        Code.Visibility = to == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (to == 2)
        {
            if (input.Length == 0)
            {
                if (Files.HasSamples) SetPhoto(Path.Combine(Files.Gallery, Files.Positive));
                else if (File.Exists(Files.Bus)) SetPhoto(Files.Bus);
            }
            await Operate("refresh");
        }
    }
    async void LabClick(object sender, RoutedEventArgs e) => await Host.OpenLab();

    void CreateCards()
    {
        void Card(Panel parent, string icon, string title, string body, ImageSource? image = null)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 6, 0) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (image != null) head.Children.Add(new Image { Source = image, Width = 61, Height = 61 });
            else head.Children.Add(new TextBlock
            {
                Text = icon,
                FontFamily = new("Segoe MDL2 Assets"),
                FontSize = 38,
                Height = 48,
                Foreground = parent == BuildCards ? new SolidColorBrush(Color.FromRgb(119, 189, 255)) : Mint
            });
            head.Children.Add(new TextBlock { Text = title, Margin = new(12, 0, 0, 0), FontSize = 18, FontWeight = FontWeights.Bold });
            stack.Children.Add(head);
            stack.Children.Add(new TextBlock { Text = body, FontSize = 16, Foreground = Quiet, TextAlignment = TextAlignment.Center, LineHeight = 25, Margin = new(0, 9, 0, 0) });
            parent.Children.Add(stack);
        }
        Card(BuildCards, "\uE8A5", "打包说明", "Dockerfile 记录编译步骤\n和需要安装的工具");
        Card(BuildCards, "\uE7B8", "构建镜像", "装入程序和运行库\n保存在本机供下次使用");
        Card(BuildCards, "\uE968", "启动容器", "运行 C++ 服务，挂载模型目录\n从 /models 读取 ink.onnx");
        Card(CallCards, "", "桌面程序", "读取 JPG 内容与阈值\n发给本机 8787 端口", Scene.Before);
        Card(CallCards, "\uE839", "容器中的服务", "通过端口映射抵达 8080\n调用白墨模型做检测");
        Card(CallCards, "", "桌面窗口", "收到检测数据和标注图\n解码后显示在窗口中", Scene.After);
    }
    void Quiz(object sender, RoutedEventArgs e)
    {
        Answer.Text = ((Button)sender).Tag.Equals("yes") ?
            "答对了。停止后，镜像和模型文件都还在。重新启动容器就能继续检测。" :
            "服务随容器停止。本机的镜像、模型文件和 WPF 窗口都还在。";
    }

    static readonly (string Title, string Id, string Marker, int Count, string Reason)[] LocationsMap = [
        ("点按钮管理容器","LabEnvironment","var command = name switch",13,"点构建、启动和停止时，窗口在本机执行 docker compose 命令。Compose 是 Docker 读取项目配置并管理容器的工具。发送图片走另一条路，见下方的检测请求。"),
        ("构建镜像","Dockerfile","RUN cmake",8,"构建阶段编译 C++ 程序。最后只把可执行文件和运行库放进运行镜像。ENTRYPOINT 指定容器启动时执行的程序。"),
        ("接通端口与模型","compose","    image:",7,"ports 把当前端口（默认 8787） 接到容器内的 8080。volumes 把项目的 models 文件夹挂到 /models，ro 代表只读。这样换模型时无需重做镜像。"),
        ("启动时加载模型","main","auto load =",16,"服务优先加载 /models/ink.onnx，没有白墨文件时读取 demo.onnx。加载和预热成功后才更新当前模型。"),
        ("WPF 确定地址","LabEnvironment","public Uri Address",1,"WPF 把 127.0.0.1 当作这台电脑的地址。它只需要知道当前实验使用的本机端口，Docker 会把请求转到容器里的服务。"),
        ("发出检测请求","Inference","var result=remote",5,"选择 Docker 时，代码请求 /predict，附上模型名、阈值和步骤。下一行是本机 DLL 的调用，它不经过 HTTP。"),
        ("传图片和接响应","Inference","using var req=",11,"ByteArrayContent 把图片原始字节放进请求体。SendAsync 发出请求，ReadAsByteArrayAsync 读回响应体，最后解析为 JSON。"),
        ("服务接收图片","main","server.Post",18,"C++ 服务收到 /predict 请求，检查当前模型和参数，从 req.body 取出图片字节，再交给共享推理代码。"),
        ("返回检测结果","main","model->predict",10,"predict 生成检测数据和标注图，reply 把结果写回 HTTP 响应。服务在容器内的 8080 端口持续等待下一次请求。")
    ];
    int location;
    void CreateLocations()
    {
        foreach (var row in LocationsMap)
        {
            int index = Locations.Children.Count;
            var choice = new RadioButton { Style = (Style)Resources["toggle"], Content = $"{index + 1:00}    {row.Title}", IsChecked = index == 0 };
            choice.Click += (_, _) => SelectLocation(index);
            Locations.Children.Add(choice);
        }
        SelectLocation(0);
    }
    internal void SelectLocation(int index)
    {
        location = index;
        var row = LocationsMap[index];
        var path = Files.Source(row.Id);
        var lines = File.ReadAllLines(Files.At(path));
        int start = Files.Locate(lines, row.Marker);
        Why.Text = row.Reason;
        FileName.Text = path + "      /      第 " + (start + 1) + " 行起";
        Excerpt.Text = start < 0 ? "未找到此段，请打开完整文件" :
            string.Join("\r\n", lines.Skip(start).Take(row.Count).Select((line, i) => $"{start + i + 1,3}    {line}"));
        Excerpt.ScrollToHome();
    }
    async void SourceClick(object sender, RoutedEventArgs e)
    {
        var row = LocationsMap[location];
        await Host.OpenLab(row.Id, row.Marker);
    }
}
