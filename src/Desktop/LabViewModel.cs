using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;

namespace VisionDeployLab;

internal sealed class LabViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Update(string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public Inference Client { get; } = new();
    public string[] Routes { get; } = [
        "白墨分割   /   TensorRT · GPU", "白墨分割   /   ONNX · CPU", "白墨分割   /   Docker · CPU",
        "入门检测   /   ONNX · CPU", "入门检测   /   Docker · CPU"
    ];
    public string[] Steps { get; } = [
        "解码","缩放补边","通道转换","归一化","排列张量","模型前向","解析候选","置信过滤","重叠去重","坐标还原","生成掩膜","结果叠加"
    ];
    static readonly string[] Notes = [
        "用 OpenCV 将压缩字节解码为 BGR。对照 size 字段确认宽、高顺序。",
        "最长边缩放至 640，短边补灰色 114。换公交车图观察左右各 80 像素的边距。",
        "左至右显示 R、G、B 三个通道。用 rgb_center 核对中心像素，避免红蓝通道颠倒。",
        "每个通道除以 255。比较 rgb_center 和 float_center，显示用原色预览。",
        "平铺三个通道，输入为 1 × 3 × 640 × 640。每个 FP32 占 4 字节，共 4,915,200 字节。",
        "TensorRT 绑定显存后提交 CUDA 流并同步，ONNX 使用 Session::Run。观察 outputs。",
        "每列是一条预测。读取中心点、宽高与类别分数，比较 top_score 和当前阈值。",
        "黄色框是过线的候选。将置信度调高再执行此步，观察 filtered 的变化。",
        "按得分降序保留框。与同类已选框的交并比超过阈值时丢弃，比较 filtered 与 kept。",
        "先减去补边，再除以缩放比例并裁到原图。框坐标使用原图像素。",
        "将 32 个系数与原型相乘，放大、去补边、按框裁切。白色表示 logit 大于 0 的区域。",
        "绿色显示白墨残留，黄色为检测框。切换到第 11 步检查二值掩膜，或提高分数阈值重新运行。"
    ];
    public string[] Images { get; } = Directory.Exists(Files.Gallery) ? Directory.GetFiles(Files.Gallery, "*.jpg").Select(f => Path.GetFileName(f)).Order().ToArray() : [];
    public string Endpoint => $"当前环境    127.0.0.1:{Client.Target.Port}";
    public void ChangeEnvironment(LabEnvironment target)
    {
        Client.Target = target;
        Server = "尚未检查";
        if (Inference.Remote(Mode))
        {
            Counts = "环境已切换，请重新运行";
            Preview = null; Times = Details = Instances = "";
        }
        Log($"选择环境 {target.Project}   {target.Address}");
        Update();
    }
    public string GalleryTitle => $"验证图库   /   {Images.Length:N0} 张";
    public Route Mode { get; private set; }
    public void ChooseMode(Route route) { Mode = route; Update(); }
    public string Selected { get; private set; } = Files.Positive;
    public string FileLabel => Path.GetFileName(Selected);
    public float Confidence { get; set { field = value; Update(nameof(Confidence)); } } = .25f;
    public float Iou { get; set { field = value; Update(nameof(Iou)); } } = .45f;
    public int Step { get; private set; } = 12;
    public string Title => $"{Step:00}   {Steps[Step - 1]}";
    public string Note => Inference.Id(Mode) == "demo" && Step >= 11 ?
        "入门模型只有检测头，跳过掩膜合成。黄框与列表的类别、分数一一对应。" : Notes[Step - 1];
    public string Code => Step == 6 && Mode == Route.Engine ? "TensorRT.cpp   ›   enqueueV3" :
        "Lab.cpp   ›   " + new[] { "imdecode", "resize", "cvtColor", "convertTo", "split", "session.Run", "ranked", "remove_if", "keep", "roi", "logits", "addWeighted" }[Step - 1];
    public BitmapSource? Original { get; private set; }
    public BitmapSource? Preview { get; private set; }
    public string Details { get; private set; } = "";
    public string Counts { get; private set; } = "等待推理";
    public string Instances { get; private set; } = "";
    public string Times { get; private set; } = "";
    public string Status { get; set; } = "正在初始化";
    public string Logs { get; private set; } = "";
    public string Server { get; private set; } = "尚未检查";
    public string ModelInfo { get; private set; } = Files.Engine + "\n" + Files.Gallery;
    public string Report { get; private set; } = "运行对照实验后，在此查看相同输入的分阶段计时。";
    public string Guide { get; } = File.Exists(Files.At("docs/guide.md")) ? File.ReadAllText(Files.At("docs/guide.md")) : "";
    public bool Busy { get; set; }
    public bool Available => !Busy;
    private byte[] bytes = [];
    private string[] classes = File.Exists(Files.At("results/python.json")) ? Files.Python["classes"]!.Deserialize<string[]>()! : [];

    public void Log(string message)
    {
        Logs += $"[{DateTime.Now:HH:mm:ss}]  {message}\n";
        if (Logs.Length > 40000) Logs = Logs[^32000..];
        Update(nameof(Logs));
    }

    internal static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        bitmap.Freeze();
        return bitmap;
    }

    // 统一入口先检查文件大小和像素尺寸，再解码。文件路径只留在本机。
    internal static (byte[] Data, BitmapSource Frame) ReadPhoto(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is 0 or > 8388608) throw new InvalidDataException("请选择非空的图片，文件不能超过 8 MiB。");
        var data = new byte[file.Length];
        file.ReadExactly(data);
        using var buffer = new MemoryStream(data);
        var header = BitmapFrame.Create(buffer, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if ((long)header.PixelWidth * header.PixelHeight > 16000000) throw new InvalidDataException("图片超过 1600 万像素，请缩小后重试。");
        return (data, Decode(data));
    }

    public void Select(Route route, string filename)
    {
        var (input, image) = ReadPhoto(Path.Combine(Files.Gallery, filename));
        Mode = route; Selected = filename; bytes = input; Original = image;
        Preview = null; Counts = "等待执行"; Times = Details = Instances = "";
        Update();
    }

    public async Task<JsonObject> Predict(int step)
    {
        if (bytes.Length == 0) throw new InvalidOperationException("请先打开一张图片。");
        Step = step;
        Preview = null; Counts = "等待结果"; Times = Details = Instances = "";
        Update();
        Log($"{Routes[(int)Mode]}   {FileLabel}   step={step}  conf={Confidence:F2}  iou={Iou:F2}");
        var j = await Client.Run(Mode, bytes, Confidence, Iou, step);
        Preview = Decode(Convert.FromBase64String(j["png"]!.ToString()));
        j.Remove("png"); j.Remove("mask");
        j["conf"] = Confidence; j["iou"] = Iou;
        Counts = step < 7 ? $"输入  {j["size"]![0]} × {j["size"]![1]}" :
            $"候选  {j["raw_count"]}    /    过线  {j["filtered"]?.ToString() ?? "—"}    /    保留  {j["kept"]?.ToString() ?? "—"}";
        Times = $"调用  {Num(j, "roundtrip_ms"):F1} ms";
        if (step >= 6) Times = $"前处理  {Num(j, "pre_ms"):F1}    前向  {Num(j, "infer_ms"):F1}    后处理  {(step >= 10 ? Num(j, "post_ms").ToString("F1") : "—")}    /    " + Times;
        if (j["instances"] is JsonArray rows)
        {
            Instances = rows.Count == 0 ? "当前阈值下未检出目标" : string.Join("\n", rows.Select((item, index) =>
            {
                var r = item!;
                int id = r["class_id"]!.GetValue<int>();
                var label = Label(Mode, id);
                var box = string.Join(", ", r["box"]!.AsArray().Select(n => n!.GetValue<double>().ToString("F0")));
                var area = step >= 11 && Inference.Id(Mode) != "demo" ? $"    {r["area"]} px²" : "";
                return $"{index + 1:00}    {label}    {Num(r, "score"):P1}{area}    [{box}]";
            }));
        }
        var field = new[] { "size", "letterbox", "rgb_center", "float_center", "input_bytes", "outputs", "top_score", "filtered", "kept", "instances", "instances", "instances" }[step - 1];
        var value = j[field];
        j.Remove(field);
        j.Insert(0, field, value);
        Details = Pretty(j); Log(Counts + "    " + Times); Update();
        return j;
    }

    public static string Pretty(JsonNode j) => j.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    public static double Num(JsonNode j, string key) => j[key]!.GetValue<double>();

    public string Label(Route route, int id) =>
        Inference.Id(route) == "demo" ? classes.ElementAtOrDefault(id) ?? $"类别 {id}" : "白墨残留";

    public async Task Load(Route route)
    {
        Log(Inference.Remote(route) ? "PUT /model/load?id=" + Inference.Id(route) : "LoadVision   " + Inference.Id(route));
        var model = await Client.Load(route);
        ModelInfo = Pretty(model);
        if (Inference.Remote(route)) Server = $"就绪   /   {model["model"]}";
        Log(ModelInfo); Update();
    }

    public async Task<JsonObject> Check()
    {
        Log("GET /health");
        try
        {
            var j = await Client.Request(HttpMethod.Get, "health");
            Server = j["ready"]!.GetValue<bool>() ? $"就绪   /   {j["model"]}" : "进程在线，模型未加载";
            Log(Pretty(j));
            return j;
        }
        catch { Server = "未连接"; throw; }
        finally { Update(); }
    }

    public async Task Fault()
    {
        var old = await Client.Request(HttpMethod.Get, "model/info");
        foreach (var (method, path, data) in new (HttpMethod, string, byte[]?)[]{
            (HttpMethod.Put,"model/load?id=missing",null),(HttpMethod.Post,"predict",new byte[]{1,2,3})
        })
        {
            Log($"{method} /{path}");
            try { await Client.Request(method, path, data); throw new InvalidOperationException("错误请求被接受"); }
            catch (HttpRequestException e) when ((int?)e.StatusCode == 422) { Log(e.Message); }
        }
        var now = await Client.Request(HttpMethod.Get, "model/info");
        if (!JsonNode.DeepEquals(now, old)) throw new InvalidOperationException("模型状态发生变化");
        var test = await Client.Request(HttpMethod.Post, "predict?preview=0&model=" + now["model"], bytes);
        Log($"原模型 {now["model"]} 仍可完成推理，实例数 {test["instances"]!.AsArray().Count}");
    }

    public async Task<string> Command(string name)
    {
        var target = Client.Target;
        var command = name == "export" ? "-B scripts/export.py" : target.Command(name);
        var pythonFile = Files.At("python.local.txt");
        var python = Environment.GetEnvironmentVariable("VISION_PYTHON")
            ?? (File.Exists(pythonFile) ? File.ReadAllText(pythonFile).Trim() : "python");
        string exe = name == "export" ? python : "docker";
        Log($"> {exe} {command}");
        var info = new ProcessStartInfo(exe, command)
        {
            WorkingDirectory = Files.Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        info.Environment["LAB_PORT"] = target.Port.ToString();
        info.Environment["LAB_IMAGE"] = target.Image;
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        using var process = Process.Start(info)!;
        var output = new StringBuilder();
        async Task Read(StreamReader reader)
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                if (reader == process.StandardOutput && name is "image" or "state") output.AppendLine(line);
                else Log(line);
            }
        }
        await Task.WhenAll(Read(process.StandardOutput), Read(process.StandardError), process.WaitForExitAsync());
        if (process.ExitCode != 0) throw new InvalidOperationException($"命令退出码 {process.ExitCode}，请查看操作日志");
        if (name == "start") await Check();
        if (name is "stop" or "down") Server = "已停止";
        if (name == "export") { classes = Files.Python["classes"]!.Deserialize<string[]>()!; ModelInfo = Pretty(Files.Python["demo"]!); }
        Update();
        return output.ToString().Trim();
    }

    public async Task Benchmark()
    {
        var table = new StringBuilder("路径                 加载预热    首次调用    前处理      前向    后处理    热调用   实例\n");
        var samples = new JsonObject();
        var old = await Client.Request(HttpMethod.Get, "model/info");
        try
        {
            foreach (var route in Enum.GetValues<Route>())
            {
                bool demo = Inference.Id(route) == "demo";
                var data = demo ? File.ReadAllBytes(Files.Bus) : File.ReadAllBytes(Path.Combine(Files.Gallery, Files.Positive));
                Log("测量  " + Routes[(int)route]);
                var info = await Client.Load(route);
                var records = new JsonArray();
                for (int i = 0; i < 4; i++) records.Add(await Client.Run(route, data, .25f, .45f, 12, false));
                samples[route.ToString()] = records;
                double Mean(string key) => records.Skip(1).Average(r => Num(r!, key));
                var label = new[] { "Ink TensorRT", "Ink ONNX", "Ink Docker", "Bus ONNX", "Bus Docker" }[(int)route];
                table.AppendLine($"{label,-20}{Num(info, "load_ms"),8:F1}{Num(records[0]!, "roundtrip_ms"),12:F1}{Mean("pre_ms"),10:F1}{Mean("infer_ms"),10:F1}{Mean("post_ms"),10:F1}{Mean("roundtrip_ms"),10:F1}{records[3]!["instances"]!.AsArray().Count,6}");
                Report = table.ToString(); Update(nameof(Report));
            }
            var bus = Files.Python["bus"]!.AsArray();
            samples["Python"] = bus.DeepClone();
            double Py(string k) => bus.Skip(1).Average(r => Num(r!["speed"]!, k));
            table.AppendLine($"{"Bus Python PT",-20}{"-",8}{Num(bus[0]!, "ms"),12:F1}{Py("preprocess"),10:F1}{Py("inference"),10:F1}{Py("postprocess"),10:F1}{bus.Skip(1).Average(r => Num(r!, "ms")),10:F1}{bus[3]!["boxes"]!.AsArray().Count,6}");
            Report = table.ToString();
            File.WriteAllText(Files.At("results/benchmark.json"), Pretty(samples));
        }
        finally
        {
            await Load(old["model"]?.ToString() == "demo" ? Route.DockerTutorial : Route.Docker);
        }
    }
}
