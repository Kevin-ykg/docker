using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace VisionDeployLab;

// 实操页只发真实请求。教学动画与网络调用分开，即使服务离线也可以继续学习。
public partial class DockerLesson
{
    byte[] input = [];
    string inputName = "";
    Route task = Files.HasInk ? Route.Docker : Route.DockerTutorial;
    Route Alternate => task == Route.Docker ? Route.DockerTutorial : Route.Docker;
    LabEnvironment Target => Vm.Client.Target;
    string TaskName => task == Route.Docker ? "白墨分割" : "通用检测";
    bool HasModel => File.Exists(Files.At($"models/{Inference.Id(task)}.onnx"));
    string MappingText => $"本机 {Target.Port}    ⇄    容器 8080";

    void ChooseLab(object sender, RoutedEventArgs e)
    {
        Port.Text = Target.IsDefault ? "8788" : Target.Port.ToString();
        RemoveLab.Visibility = Target.IsDefault ? Visibility.Collapsed : Visibility.Visible;
        RemoveLab.Content = $"移除 {Target.Port} 实验";
        ChooseEnvironment.Visibility = Visibility.Visible;
        Navigation.IsEnabled = LabButton.IsEnabled = Practice.IsEnabled = false;
        Port.Focus();
        Port.SelectAll();
        PreviewPlan();
    }

    void Dismiss(object? sender = null, RoutedEventArgs? e = null)
    {
        ChooseEnvironment.Visibility = Visibility.Collapsed;
        Navigation.IsEnabled = LabButton.IsEnabled = Practice.IsEnabled = true;
    }

    void PortChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) PreviewPlan(); }
    void DefaultLab(object sender, RoutedEventArgs e) => Port.Text = LabEnvironment.DefaultPort.ToString();

    LabEnvironment? PreviewPlan()
    {
        if (!int.TryParse(Port.Text, out int port) || port is < 1024 or > 65535)
        {
            Plan.Text = "请填写 1024 到 65535 之间的整数。";
            return null;
        }
        var target = new LabEnvironment(port);
        Plan.Text = $"项目    {target.Project}\n镜像    {target.Image}\n连接    127.0.0.1:{port}   →   容器内 8080";
        return target;
    }

    async void ApplyLab(object sender, RoutedEventArgs e)
    {
        if (PreviewPlan() is not { } target) return;
        Dismiss();
        await SwitchLab(target, (string)((Button)sender).Tag);
    }

    internal async Task SwitchLab(LabEnvironment target, string action)
    {
        Vm.ChangeEnvironment(target);
        await Operate(action);
    }

    async void RemoveExperiment(object sender, RoutedEventArgs e)
    {
        if (Target.IsDefault || MessageBox.Show(Host,
            $"将停止并移除当前实验 {Target.Project} 的容器和网络。保留镜像与模型，不影响其他端口。", "移除实验",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        Dismiss();
        await Operate("down");
    }

    void Pick(object sender, RoutedEventArgs e)
    {
        int index = int.Parse(((RadioButton)sender).Tag.ToString()!);
        SetPhoto(Path.Combine(Files.Gallery, Samples[index]));
    }
    void PickLocal(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp", Title = "选择要发给本机容器的图片" };
        if (dlg.ShowDialog(Host) != true) return;
        SetPhoto(dlg.FileName);
    }

    internal bool SetPhoto(string path)
    {
        try
        {
            var (data, photo) = LabViewModel.ReadPhoto(path);
            input = data;
            inputName = Path.GetFileName(path);
            foreach (RadioButton choice in InkSamples.Children)
                choice.IsChecked = path == Path.Combine(Files.Gallery, Samples[int.Parse((string)choice.Tag)]);
            InputPhoto.Source = photo;
            InputPhoto.ToolTip = inputName;
            ClearResponse();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FormatException or InvalidDataException)
        {
            input = [];
            InputPhoto.Source = null;
            ClearResponse();
            Hint.Text = "图片无法读取，请换一张 JPG、PNG 或 BMP。" + e.Message;
            return false;
        }
    }
    void ScoreChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsLoaded && !Vm.Busy) ClearResponse();
    }
    void SavePhoto(object sender, RoutedEventArgs e)
    {
        if (OutputPhoto.Source is not BitmapSource bitmap) return;
        var dlg = new SaveFileDialog { FileName = Path.GetFileNameWithoutExtension(inputName) + "-result.png", Filter = "标注图|*.png" };
        if (dlg.ShowDialog(Host) != true) return;
        try
        {
            using var output = dlg.OpenFile();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(output);
            Hint.Text = "已保存标注图    " + dlg.FileName;
        }
        catch (Exception ex) { Hint.Text = "保存失败    " + ex.Message; }
    }

    void ClearResponse()
    {
        OutputPhoto.Source = null;
        SaveImage.IsEnabled = false;
        Send.IsEnabled = input.Length > 0;
        EmptyPhoto.Text = "等待容器返回标注图";
        Sent.Text = input.Length == 0 ? "请先选择图片" : $"待发送   {input.Length:N0} 字节";
        Received.Text = "暂无响应";
        Outcome.Text = input.Length == 0 ? "点击右上方“选本机图片”" : $"{TaskName}    ·    {inputName}    ·    最低置信度 {Score.Value:F2}";
        Outcome.ToolTip = inputName;
        Endpoint.Text = "只发送选中的图片内容，文件路径留在本机。";
    }

    async Task Deploy()
    {
        if (!HasModel) throw new InvalidOperationException("请先按 docs/setup.md 准备 models 目录和推理模型。");
        string state = await Vm.Command("state");
        if (state.Length == 0 && System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners().Any(x => x.Port == Target.Port))
            throw new InvalidOperationException($"端口 {Target.Port} 已被占用，请选择其他端口。");
        await Vm.Command("build");
        Hint.Text = "镜像已构建，正在创建容器、挂载模型、等待检测服务就绪…";
        await Vm.Command("start");
    }

    async Task Inspect()
    {
        ImageState.Text = ContainerState.Text = ModelState.Text = "正在检查…";
        foreach (var button in new[] { LoadModel, Build, Start, Send }) button.ClearValue(StyleProperty);
        LoadModel.Content = "切换到" + TaskName;
        Send.Content = "试发图片，观察连接状态";
        OtherModel.Visibility = File.Exists(Files.At($"models/{Inference.Id(Alternate)}.onnx")) ? Visibility.Visible : Visibility.Collapsed;
        OtherModel.Content = Alternate == Route.Docker ? "换白墨分割" : "换通用检测";
        Build.IsEnabled = Start.IsEnabled = Stop.IsEnabled = LoadModel.IsEnabled = OtherModel.IsEnabled = false;
        string image = await Vm.Command("image");
        ImageState.Text = image.Length == 0 ? "未构建，先创建镜像" : $"已构建    ·    {image}";
        Build.Content = image.Length == 0 ? "构建镜像" : "重新构建镜像";
        Build.IsEnabled = true;
        string json = await Vm.Command("state");
        var container = json.Length == 0 ? null : JsonNode.Parse(json);
        var state = container?["State"]?.ToString();
        bool running = state == "running";
        Start.IsEnabled = image.Length != 0 && HasModel;
        Start.Content = running ? "更新并启动" : "启动容器";
        Stop.IsEnabled = running;
        ContainerState.Text = running ? $"运行中    ·    {container!["ID"]}" :
            container == null ? "尚未创建" : $"未运行    ·    {state}";
        ContainerState.ToolTip = container?["Ports"]?.ToString();
        if (!HasModel)
        {
            ModelState.Text = "缺少模型文件";
            Hint.Text = "请按 docs/setup.md 准备 models/demo.onnx 或 ink.onnx，然后重新打开程序。";
            return;
        }
        if (!running)
        {
            ModelState.Text = "服务离线";
            (image.Length == 0 ? Build : Start).Style = (Style)Resources["go"];
            Hint.Text = image.Length == 0 ? "先构建镜像。完成后还需要启动容器，才有程序接收图片。" :
                "镜像已保存在本机。试着发送一张图观察连接失败，再点“启动容器”后重试。";
            return;
        }
        var health = await Vm.Check();
        bool ok = health["ready"]!.GetValue<bool>();
        bool match = ok && health["model"]!.ToString() == Inference.Id(task);
        ModelState.Text = match ? $"{TaskName}已就绪   ·   CPU" : ok ? $"已加载 {health["model"]}，请切换模型" : "服务在线，未加载模型";
        LoadModel.Content = match ? "重新加载" + TaskName : "切换到" + TaskName;
        LoadModel.IsEnabled = OtherModel.IsEnabled = true;
        (match ? Send : LoadModel).Style = (Style)Resources["go"];
        Send.Content = match ? "发送图片，查看返回结果   →" : "试发图片，观察模型不匹配";
        Hint.Text = match ? "服务正在运行。试着换一张图，或者调整置信度再发一次，无需重复部署。" :
            $"容器已经启动。点“切换到{TaskName}”让服务处理当前任务。";
    }

    async Task SendPhoto()
    {
        ClearResponse();
        EmptyPhoto.Text = "等待响应…";
        Sent.Text = $"发送中   {input.Length:N0} 字节";
        Outcome.Text = "正在通过 HTTP 请求容器检测";
        Exchange? exchange = null;
        try
        {
            var j = await Vm.Client.Run(task, input, (float)Score.Value, .45f, 12, trace: info => exchange = info);
            var rows = j["instances"]!.AsArray();
            var photo = LabViewModel.Decode(Convert.FromBase64String(j["png"]!.ToString()));
            OutputPhoto.Source = photo;
            SaveImage.IsEnabled = true;
            EmptyPhoto.Text = "";
            var top = rows.FirstOrDefault();
            var number = top == null ? "当前阈值未检出目标" :
                $"检出 {rows.Count} 个目标    ·    最高分 {Vm.Label(task, top["class_id"]!.GetValue<int>())} {LabViewModel.Num(top, "score"):P1}";
            OutputPhoto.ToolTip = string.Join("\n", rows.Select(row =>
                $"{Vm.Label(task, row!["class_id"]!.GetValue<int>())}    {LabViewModel.Num(row, "score"):P1}"));
            Outcome.Text = $"{number}    ·    本次往返 {LabViewModel.Num(j, "roundtrip_ms"):F0} 毫秒";
            ModelState.Text = TaskName + "已就绪   ·   CPU";
            Hint.Text = "响应包含位置、分数和图片，所以收到的字节数可能更多。试着停止容器后再发一次，看看哪一步断开了。";
        }
        finally
        {
            if (exchange != null)
            {
                Sent.Text = $"已发送   {exchange.Sent:N0} 字节";
                Received.Text = $"HTTP {exchange.Status}   ·   {exchange.Received:N0} 字节";
                Endpoint.Text = "POST  " + exchange.Url;
                Vm.Log($"{Endpoint.Text}   {exchange.Sent} B → HTTP {exchange.Status}   {exchange.Received} B");
            }
            else
            {
                Sent.Text = "发送未完成";
                Received.Text = "没有收到响应";
                Endpoint.Text = $"请求目标    本机 127.0.0.1 的 {Target.Port} 端口";
            }
        }
    }

    async void LiveClick(object sender, RoutedEventArgs e) => await Operate(((Button)sender).Tag.ToString()!);
    internal async Task Operate(string op)
    {
        if (Vm.Busy) return;
        Vm.Busy = true;
        Navigation.IsEnabled = LabButton.IsEnabled = Practice.IsEnabled = false;
        Mapping.Text = MappingText;
        ActiveLab.Text = $"{Target.Project}   /   端口 {Target.Port}";
        ImageState.ToolTip = Target.Image;
        Hint.Text = op switch
        {
            "deploy" => "正在打包实验镜像。首次构建可能需要几分钟，请等候…",
            "down" => "正在移除当前实验容器和网络…",
            "build" => "正在按 Dockerfile 打包程序和运行库。首次构建需要下载依赖，请稍候。",
            "start" => "正在从镜像启动容器，等待模型加载并通过就绪检查…",
            "stop" => "正在停止本项目的容器。镜像与模型文件将保留。",
            "send" => $"正在向本机 {Target.Port} 端口发送当前图片…",
            "load" or "other" => "正在让容器内的服务加载模型并试跑…",
            _ => "正在读取本机镜像、容器和模型状态…"
        };
        try
        {
            if (op == "send") { await SendPhoto(); return; }
            ClearResponse();
            if (op == "deploy") await Deploy();
            else if (op == "load") await Vm.Load(task);
            else if (op == "other")
            {
                // 服务器预热成功后再切换客户端任务，失败时保留当前选择。
                var next = Alternate;
                await Vm.Load(next);
                task = next;
                ClearResponse();
            }
            else if (op != "refresh") await Vm.Command(op);
            await Inspect();
            if (op == "down") Hint.Text = "此实验的容器和网络已移除，镜像与模型保留。可重新启动，或切回默认环境。";
            if (op == "build")
            {
                Hint.Text = "镜像已构建。点击启动按钮，让容器使用刚构建的镜像。";
                Start.Style = (Style)Resources["go"];
            }
        }
        catch (Exception e)
        {
            Vm.Log(e.ToString());
            if (op == "send")
            {
                EmptyPhoto.Text = "本次没有结果";
                Outcome.Text = e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Conflict } ?
                    "容器收到请求了，当前模型与任务不匹配。" :
                    e is HttpRequestException { StatusCode: null } ? "窗口仍在运行，检测服务没有接通。" : "这次检测未完成。";
                Hint.Text = e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Conflict } ?
                    $"请先切换到{TaskName}。若刚在其他页面更换了模型，先点“刷新状态”。" :
                    "先刷新状态。若容器已停止，点“启动容器”后再发一次。也可在进阶工作台查看操作日志。";
            }
            else if (e is InvalidOperationException)
            {
                Hint.Text = e.Message;
                if (op == "deploy")
                {
                    var reason = Hint.Text;
                    try { await Inspect(); } catch (Exception check) { Vm.Log(check.Message); }
                    Hint.Text = reason;
                }
            }
            else if (e is HttpRequestException or TaskCanceledException)
            {
                ModelState.Text = "服务暂时无法连接";
                Hint.Text = "容器启动后，服务还需要加载模型。稍后刷新状态，若仍连接失败，请到工作台的容器部署页查看服务日志。";
            }
            else
            {
                if (ImageState.Text == "正在检查…") ImageState.Text = "无法读取镜像";
                if (ContainerState.Text == "正在检查…") ContainerState.Text = "无法读取容器";
                ModelState.Text = "状态待确认";
                Hint.Text = "请确认 Docker Desktop 已启动并运行 Linux 容器，再刷新状态。操作详情在进阶工作台的日志里。";
            }
        }
        finally
        {
            Vm.Busy = false; Vm.Update();
            Navigation.IsEnabled = LabButton.IsEnabled = Practice.IsEnabled = true;
        }
    }

}
