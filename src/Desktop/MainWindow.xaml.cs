using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace VisionDeployLab;

public partial class MainWindow : Window
{
    readonly LabViewModel vm = new();
    readonly bool verify = Environment.GetCommandLineArgs().Contains("--verify");
    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        DataContext = vm;
        Pages.SelectionChanged += (_, e) => { if (e.OriginalSource == Pages && SourcePage.IsSelected && SourceCode.Text.Length == 0) Source("source"); };
        for (int i = 0; i < vm.Steps.Length; i++)
        {
            var button = new Button { Tag = i + 1, Content = $"{i + 1:00}\n{vm.Steps[i]}", Padding = new Thickness(2, 9, 2, 9), FontSize = 13 };
            button.Click += Action;
            Pipeline.Children.Add(button);
        }
        RouteBox.SelectedIndex = 0;
        Gallery.SelectedItem = Files.Positive;
        Loaded += async (_, _) => { if (verify) await Verify(); };
        Closing += (_, e) => { if (vm.Busy) { e.Cancel = true; vm.Status = "请等待当前任务结束"; vm.Update(); } };
        Closed += (_, _) => vm.Client.Dispose();
    }

    void BackToLesson(object sender, RoutedEventArgs e)
    {
        Workspace.Visibility = Visibility.Collapsed;
        Lesson.Visibility = Visibility.Visible;
    }

    internal async Task OpenLab(string? source = null, string? marker = null)
    {
        Lesson.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
        if (vm.Original == null)
        {
            var initial = Files.HasNative && File.Exists(Files.Engine) && Files.HasSamples ? Route.Engine :
                Files.HasInk ? Route.Docker : Route.DockerTutorial;
            vm.Busy = true;
            RouteBox.SelectedIndex = (int)initial;
            vm.ChooseMode(initial);
            vm.Busy = false;
            var photo = Files.HasSamples ? Path.Combine(Files.Gallery, Files.Positive) : Files.Bus;
            if (File.Exists(photo)) await Work("读取样本", () => { vm.Select(initial, photo); return Task.CompletedTask; });
        }
        if (source != null)
        {
            Source(source, marker);
            Pages.SelectedItem = SourcePage;
            return;
        }
        Pages.SelectedIndex = 0;
        if (vm.Original == null) { vm.Status = "先选择“打开图片”，再运行推理。"; vm.Update(); }
        else if (vm.Preview == null) await Work("运行推理", () => vm.Predict(12));
    }

    void Highlight()
    {
        foreach (Button b in Pipeline.Children)
        {
            if ((int)b.Tag == vm.Step) b.Style = (Style)Resources["action"];
            else b.ClearValue(StyleProperty);
        }
    }

    async Task Work(string label, Func<Task> action)
    {
        if (vm.Busy) return;
        vm.Busy = true; vm.Status = label + " …"; vm.Update();
        try
        {
            await action();
            vm.Status = label + "完成     /     " + vm.Routes[(int)vm.Mode] + "     ·     点击底部步骤查看中间结果";
        }
        catch (Exception e)
        {
            vm.Status = "操作失败，详见操作日志    " + e.Message;
            vm.Log(e.ToString());
            RouteBox.SelectedIndex = (int)vm.Mode;
            Gallery.SelectedItem = vm.Selected;
        }
        finally
        {
            Highlight(); vm.Busy = false; vm.Update();
        }
    }

    async Task Show(Route mode, string file)
    {
        vm.Select(mode, file);
        RouteBox.SelectedIndex = (int)mode;
        Gallery.SelectedItem = file;
        await vm.Predict(vm.Step);
    }

    async void RouteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || vm.Busy || RouteBox.SelectedIndex < 0) return;
        var route = (Route)RouteBox.SelectedIndex;
        await Work("切换路径", async () =>
        {
            if (Inference.Remote(route)) await vm.Load(route);
            if (vm.Original == null) { vm.ChooseMode(route); return; }
            var file = Inference.Id(route) == "demo" && File.Exists(Files.Bus) ? Files.Bus : vm.Selected == Files.Bus && Files.HasSamples ? Files.Positive : vm.Selected;
            await Show(route, file);
        });
    }

    async void SampleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !vm.Busy && Gallery.SelectedItem is string file)
            await Work("读取样本", () => Show(vm.Mode, file));
    }

    async void Action(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        if (button.Tag is "return") { Pages.SelectedIndex = 0; return; }
        if (button.Tag is "source" or "Lab" or "TensorRT" or "Interop" or "Inference" or "main" or "Dockerfile" or "compose")
        {
            Source((string)button.Tag); Pages.SelectedItem = SourcePage; return;
        }
        await Work(button.Content.ToString()!.Replace("\n", " "), async () =>
        {
            switch (button.Tag)
            {
                case int step: await vm.Predict(step); break;
                case "full": await vm.Predict(12); break;
                case "repeat": await vm.Predict(vm.Step); break;
                case "next": await vm.Predict(vm.Step % 12 + 1); break;
                case "positive":
                case "blank":
                    if (!Files.HasSamples) throw new InvalidOperationException("未安装白墨样本，请点击打开图片。");
                    var route = vm.Mode is Route.Tutorial or Route.DockerTutorial ? Route.Engine : vm.Mode;
                    await Show(route, button.Tag.Equals("positive") ? Files.Positive : Files.Blank); break;
                case "forward":
                case "back":
                    int n = vm.Images.Length;
                    if (n == 0) throw new InvalidOperationException("图库为空，请点击打开图片。");
                    int index = (Gallery.SelectedIndex + (button.Tag.Equals("forward") ? 1 : -1) + n) % n;
                    await Show(vm.Mode, vm.Images[index]); break;
                case "open":
                    var dlg = new OpenFileDialog { InitialDirectory = Files.Gallery, Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp" };
                    if (dlg.ShowDialog(this) == true) await Show(vm.Mode, dlg.FileName); break;
                case "health": await vm.Check(); break;
                case "engine": await vm.Load(Route.Engine); break;
                case "demo": await vm.Load(Route.Tutorial); break;
                case "ink": await vm.Load(Route.Local); break;
                case "switch": await vm.Load(Route.DockerTutorial); break;
                case "rollback": await vm.Load(Route.Docker); break;
                case "bench": await vm.Benchmark(); break;
                case "fault": await vm.Fault(); break;
                default: await vm.Command((string)button.Tag); break;
            }
        });
    }

    void Source(string id, string? marker = null)
    {
        bool follow = id == "source";
        if (follow) id = vm.Step == 6 && vm.Mode == Route.Engine ? "TensorRT" : "Lab";
        string file = Files.Source(id);
        var path = Files.At(file);
        if (!File.Exists(path)) { SourceCode.Text = "找不到 " + path; return; }
        var lines = File.ReadAllLines(path);
        if (follow) marker = vm.Code.Split('›')[1].Trim();
        int n = marker == null ? 0 : Files.Locate(lines, marker);
        n = Math.Max(0, n);
        SourceTitle.Text = marker == null ? file : $"{(follow ? vm.Title : "Docker 入门课")}     /     {file}     L{n + 1}";
        var numbered = lines.Select((line, i) => $"{i + 1,4}    {line}").ToArray();
        SourceCode.Text = string.Join("\r\n", numbered);
        int start = SourceCode.Text.IndexOf(numbered[n], StringComparison.Ordinal);
        SourceCode.Dispatcher.InvokeAsync(() =>
        {
            SourceCode.Focus();
            SourceCode.UpdateLayout();
            SourceCode.Select(start, numbered[n].Length);
            if (n < SourceCode.LineCount) SourceCode.ScrollToLine(Math.Max(0, n - 4));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void ScrollLog(object sender, TextChangedEventArgs e) => ((TextBox)sender).ScrollToEnd();
}
