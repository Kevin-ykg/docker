using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace VisionDeployLab;

internal static class Files
{
    public static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
    public static string At(string file) => Path.GetFullPath(Path.Combine(Root, file));
    public static readonly string Gallery = At("../datasets/white_ink/images/val");
    public static readonly string Engine = At("../../YOLO/VisionTensorRT/models/white_ink_residue/residual_yolov8m.b1-4-8.fp32.engine");
    public static readonly string Bus = File.Exists(At("models/bus.jpg")) ? At("models/bus.jpg") : At("../ultralytics/assets/bus.jpg");
    public static bool HasInk => File.Exists(At("models/ink.onnx"));
    public static bool HasNative => File.Exists(Path.Combine(AppContext.BaseDirectory, "VisionCore.dll"));
    public static bool HasSamples => File.Exists(Path.Combine(Gallery, Positive));
    public static int Locate(string[] lines, string marker) =>
        Array.FindIndex(lines, line => line.Replace(" ", "").Contains(marker.Replace(" ", "")));
    public static string Source(string id) => id switch
    {
        "Inference" or "LabViewModel" or "LabEnvironment" => $"src/Desktop/{id}.cs",
        "main" => "src/Server/main.cpp",
        "Dockerfile" => "docker/Dockerfile",
        "compose" => "docker/compose.yaml",
        _ => $"src/Core/{id}.cpp"
    };
    public const string Positive = "Image_20261203180611359_x2800_y1120_aug1.jpg";
    public const string Blank = "Image_20261201153837980_x0_y0_empty.jpg";
    public const string Edge = "Image_20261201153837980_x2240_y1680_aug1.jpg";
    public static JsonNode Python => JsonNode.Parse(File.ReadAllText(At("results/python.json")))!;
}

internal enum Route { Engine, Local, Docker, Tutorial, DockerTutorial }
internal record Exchange(string Url, int Sent, int Status, int Received);

internal sealed class Inference : IDisposable
{
    // 原生端只借用输入数组至调用结束。返回指针属于 DLL 的线程局部存储，须在当前线程立即复制。
    [DllImport("VisionCore", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr LoadVision([MarshalAs(UnmanagedType.LPWStr)] string file, string id);
    [DllImport("VisionCore", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr PredictVision(byte[] data, int length, float conf, float iou, int step, int preview);
    [DllImport("VisionCore", CallingConvention = CallingConvention.Cdecl)]
    private static extern void CloseVision();

    // 每次请求从当前环境得到完整地址，切换实验时无需改变已用过的 HttpClient。
    public LabEnvironment Target { get; set; } = new(LabEnvironment.DefaultPort);
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(60) };
    private string? local;
    private IntPtr runtime;
    public static bool Remote(Route route) => route is Route.Docker or Route.DockerTutorial;
    public static string Id(Route route) => route switch
    {
        Route.Engine => "engine",
        Route.Tutorial or Route.DockerTutorial => "demo",
        _ => "ink"
    };

    private static JsonObject Parse(IntPtr pointer)
    {
        var json = JsonNode.Parse(Marshal.PtrToStringUTF8(pointer)!)!.AsObject();
        if (json["error"] is { } error) throw new InvalidOperationException(error.ToString());
        return json;
    }

    public async Task<JsonObject> Request(HttpMethod method, string path, byte[]? data = null, Action<Exchange>? trace = null)
    {
        // 新端口可能被其他本机程序占用，传图或换模前先核对教学服务标识。
        if (!Target.IsDefault && method != HttpMethod.Get)
        {
            var service = await Request(HttpMethod.Get, "health");
            if (service["service"]?.ToString() != "vision-deploy-lab")
                throw new InvalidOperationException("端口上的服务不属于本项目，请换一个端口。");
        }
        using var req = new HttpRequestMessage(method, new Uri(Target.Address, path));
        if (data != null)
        {
            req.Content = new ByteArrayContent(data);
            req.Content.Headers.ContentType = new("application/octet-stream");
        }
        using var resp = await Http.SendAsync(req).ConfigureAwait(false);
        var body = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        trace?.Invoke(new(req.RequestUri!.AbsoluteUri, data?.Length ?? 0, (int)resp.StatusCode, body.Length));
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}  {System.Text.Encoding.UTF8.GetString(body)}", null, resp.StatusCode);
        return JsonNode.Parse(body)!.AsObject();
    }

    public async Task<JsonObject> Load(Route route)
    {
        string id = Id(route);
        if (Remote(route)) return await Request(HttpMethod.Put, "model/load?id=" + id);
        if (!Files.HasNative) throw new InvalidOperationException("当前构建仅包含 WPF，请选择 Docker 路径。");
        return await Task.Run(() =>
        {
            if (route == Route.Engine && runtime == IntPtr.Zero)
            {
                var settings = JsonNode.Parse(File.ReadAllText(Files.At("../../YOLO/VisionTensorRT/local.settings.json")))!;
                runtime = NativeLibrary.Load(settings["TensorRtLibrary"]!.ToString());
            }
            var result = Parse(LoadVision(route == Route.Engine ? Files.Engine : Files.At($"models/{id}.onnx"), id));
            local = id;
            return result;
        });
    }

    public async Task<JsonObject> Run(Route route, byte[] bytes, float conf, float iou, int step, bool preview = true, Action<Exchange>? trace = null)
    {
        string id = Id(route);
        int show = preview ? 1 : 0;
        bool remote = Remote(route);
        if (!remote && local != id) await Load(route);
        var sw = Stopwatch.StartNew();
        var result = remote
            ? await Request(HttpMethod.Post, FormattableString.Invariant($"predict?model={id}&step={step}&conf={conf}&iou={iou}&preview={show}"), bytes, trace)
            : await Task.Run(() => Parse(PredictVision(bytes, bytes.Length, conf, iou, step, show)));
        result["roundtrip_ms"] = sw.Elapsed.TotalMilliseconds;
        return result;
    }

    public void Dispose()
    {
        if (local != null) CloseVision();
        if (runtime != IntPtr.Zero) NativeLibrary.Free(runtime);
    }
}
