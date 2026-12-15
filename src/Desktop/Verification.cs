using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VisionDeployLab;

public partial class MainWindow
{
    private static byte[] Pixels(string path)
    {
        using var stream = File.OpenRead(path);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var gray = new FormatConvertedBitmap(image, PixelFormats.Gray8, null, 0);
        var data = new byte[gray.PixelWidth * gray.PixelHeight];
        gray.CopyPixels(data, gray.PixelWidth, 0);
        return data;
    }

    private static JsonObject Compare(JsonArray expected, JsonArray actual, bool python = false)
    {
        if (expected.Count != actual.Count) throw new InvalidDataException("检测数量不一致");
        double maxBox = 0, maxScore = 0;
        for (int i = 0; i < actual.Count; i++)
        {
            var row = actual[i]!;
            var reference = expected[i]!;
            var box = python ? reference : reference["box"]!;
            var label = python ? reference[5]! : reference["class_id"]!;
            var score = python ? reference[4]! : reference["score"]!;
            if (label.GetValue<double>() != row["class_id"]!.GetValue<double>()) throw new InvalidDataException("类别不一致");
            for (int k = 0; k < 4; k++)
                maxBox = Math.Max(maxBox, Math.Abs(box[k]!.GetValue<double>() - row["box"]![k]!.GetValue<double>()));
            maxScore = Math.Max(maxScore, Math.Abs(score.GetValue<double>() - row["score"]!.GetValue<double>()));
        }
        if (maxBox > 1 || maxScore > .01) throw new InvalidDataException("框坐标或得分差异超限");
        return new JsonObject { ["count"] = actual.Count, ["max_box_px"] = maxBox, ["max_score_delta"] = maxScore };
    }

    // 从真实桌面进程调用同一个 ViewModel，覆盖 x64 互操作、PNG 解码、服务切换与回滚。
    private async Task Verify()
    {
        int exit = 1;
        string dir = Files.At("results");
        Directory.CreateDirectory(dir);
        var results = new JsonObject();
        void Save() => File.WriteAllText(Path.Combine(dir, "acceptance.json"), LabViewModel.Pretty(results));
        async Task Snapshot(string name)
        {
            var view = (FrameworkElement)Content;
            await Dispatcher.InvokeAsync(view.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var shot = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            shot.Render(view);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(shot));
            using var output = File.Create(Path.Combine(dir, name + ".png"));
            png.Save(output);
        }
        Route? original = null;
        try
        {
            Lesson.Begin(0, 0, true);
            await Task.Delay(360);
            if (Lesson.Scene.Progress <= 0) throw new InvalidDataException("Animation clock did not start");
            Lesson.Begin(0, 2, true);
            Lesson.Pause(); Lesson.Frame(.4);
            await Snapshot("deploy");
            Lesson.Begin(1, 1, true);
            Lesson.Pause(); Lesson.Frame(.38);
            await Snapshot("request");
            Lesson.Begin(1, 3, true);
            Lesson.Pause(); Lesson.Frame(.43);
            await Snapshot("response");
            await Lesson.Go(1);
            await Snapshot("review");
            // 独立实验只操作指定的新项目，也可在仅含公开模型的检出中验收。
            var option = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--experiment="));
            if (option != null)
            {
                var target = new LabEnvironment(int.Parse(option.Split('=')[1]));
                if (target.IsDefault) throw new InvalidOperationException("独立验收不能使用默认端口。");
                vm.ChangeEnvironment(target);
                if ((await vm.Command("state")).Length != 0) throw new InvalidOperationException("该实验已经存在，请换一个端口。");
                try
                {
                    await Lesson.Go(2);
                    await Lesson.Operate("deploy");
                    if (!Lesson.ContainerState.Text.Contains("运行中")) throw new InvalidDataException(Lesson.Hint.Text);
                    var sample = Files.HasSamples ? Path.Combine(Files.Gallery, Files.Edge) : Files.Bus;
                    if (!Lesson.SetPhoto(sample)) throw new InvalidDataException(Lesson.Hint.Text);
                    await Lesson.Operate("send");
                    await Snapshot("experiment");
                    if (Lesson.OutputPhoto.Source == null || !Lesson.Endpoint.Text.Contains($":{target.Port}/predict"))
                        throw new InvalidDataException(Lesson.Hint.Text);
                    results["experiment"] = new JsonObject { ["project"] = target.Project, ["url"] = Lesson.Endpoint.Text, ["result"] = Lesson.Outcome.Text };
                    Lesson.Score.Value = .99;
                    if (Lesson.OutputPhoto.Source != null) throw new InvalidDataException("阈值变化后仍显示旧图");
                    await Lesson.Operate("send");
                    if (!Lesson.Outcome.Text.Contains("未检出")) throw new InvalidDataException("阈值未生效");
                    if (Files.HasInk && File.Exists(Files.Bus) && File.Exists(Files.At("models/demo.onnx")))
                    {
                        await Lesson.Operate("other");
                        Lesson.Score.Value = .25;
                        if (!Lesson.SetPhoto(Files.Bus)) throw new InvalidDataException(Lesson.Hint.Text);
                        await Lesson.Operate("send");
                        if (!Lesson.Endpoint.Text.Contains("model=demo") || Lesson.OutputPhoto.Source == null)
                            throw new InvalidDataException("通用模型切换后未收到响应");
                        results["switched"] = Lesson.Outcome.Text;
                    }
                    await Lesson.Go(3);
                    await Snapshot("code");
                }
                finally
                {
                    await vm.Command("down");
                }
                if ((await vm.Command("state")).Length != 0) throw new InvalidDataException("实验容器仍存在");
                results["status"] = "passed";
                exit = 0;
                return;
            }
            original = (await vm.Check())["model"]?.ToString() == "demo" ? Route.DockerTutorial : Route.Docker;
            await Lesson.Go(2);
            if (!Lesson.ContainerState.Text.Contains("运行中")) throw new InvalidDataException(Lesson.Hint.Text);
            if (original == Route.DockerTutorial)
            {
                await Lesson.Operate("send");
                if (!Lesson.Received.Text.Contains("409") || Lesson.OutputPhoto.Source != null) throw new InvalidDataException("Expected 409");
                results["wrong_model"] = Lesson.Received.Text;
            }
            if (Environment.GetCommandLineArgs().Contains("--cycle"))
            {
                try
                {
                    await Lesson.Operate("stop");
                    await Lesson.Operate("send");
                    await Snapshot("stopped");
                    if (Lesson.OutputPhoto.Source != null || !Lesson.Received.Text.Contains("没有收到响应"))
                        throw new InvalidDataException("Expected stopped service");
                    results["stopped"] = Lesson.Outcome.Text;
                }
                finally
                {
                    await Lesson.Operate("start");
                }
                if (!Lesson.ContainerState.Text.Contains("运行中")) throw new InvalidDataException(Lesson.Hint.Text);
            }
            await Lesson.Operate("load");
            await Lesson.Operate("send");
            await Snapshot("practice");
            if (!Lesson.Received.Text.Contains("200") || Lesson.OutputPhoto.Source == null) throw new InvalidDataException(Lesson.Hint.Text);
            results["lesson"] = new JsonObject { ["request"] = Lesson.Endpoint.Text, ["sent"] = Lesson.Sent.Text, ["received"] = Lesson.Received.Text };
            await Lesson.Go(3);
            await Snapshot("code");
            for (int i = 0; i < Lesson.Locations.Children.Count; i++)
            {
                Lesson.SelectLocation(i);
                if (Lesson.Excerpt.Text.StartsWith("未找到")) throw new InvalidDataException(Lesson.FileName.Text);
            }
            Lesson.Visibility = Visibility.Collapsed;
            Workspace.Visibility = Visibility.Visible;
            vm.Busy = true;
            await vm.Check();
            await Show(Route.Engine, Files.Positive);
            Highlight();
            vm.Busy = false; vm.Status = "白墨样本   /   TensorRT · GPU     点击下方步骤查看中间结果"; vm.Update();
            await Snapshot("preview");
            Pages.SelectedItem = SourcePage;
            await Dispatcher.InvokeAsync(() => Shell.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            if (!SourceCode.SelectedText.Contains("addWeighted")) throw new InvalidDataException($"Source view {SourceTitle.Text} lines={SourceCode.LineCount} selection={SourceCode.SelectedText}");
            Pages.SelectedIndex = 0;
            vm.Busy = true; vm.Update();
            await vm.Command("ps");
            await vm.Load(Route.Docker);
            foreach (var route in new[] { Route.Engine, Route.Local, Route.Docker })
            {
                var cases = new JsonObject();
                results[route.ToString()] = cases;
                vm.Select(route, Files.Positive);
                var steps = new JsonArray();
                for (int i = 1; i <= 12; i++)
                {
                    var value = await vm.Predict(i);
                    if ((int)value["step"]! != i || vm.Preview == null) throw new InvalidDataException("单步未返回结果");
                    steps.Add(i);
                }
                cases["steps"] = steps;
                foreach (string file in new[] { Files.Positive, Files.Blank, Files.Edge })
                {
                    var input = File.ReadAllBytes(Path.Combine(Files.Gallery, file));
                    var j = await vm.Client.Run(route, input, .25f, .45f, 12);
                    var mask = Convert.FromBase64String(j["mask"]!.ToString());
                    File.WriteAllBytes(Path.Combine(dir, $"{route}-{file}.png"), mask);
                    j.Remove("png"); j.Remove("mask"); cases[file] = j;
                    int count = j["instances"]!.AsArray().Count;
                    if ((file == Files.Positive && count == 0) || (file == Files.Blank && count != 0))
                        throw new InvalidDataException("样本结果异常 " + file);
                    if (route != Route.Engine)
                    {
                        var comparison = Compare(results["Engine"]![file]!["instances"]!.AsArray(), j["instances"]!.AsArray());
                        var baseline = Pixels(Path.Combine(dir, $"Engine-{file}.png"));
                        var pixels = Pixels(Path.Combine(dir, $"{route}-{file}.png"));
                        int union = 0, intersection = 0;
                        if (baseline.Length != pixels.Length) throw new InvalidDataException("掩膜尺寸不同");
                        for (int p = 0; p < pixels.Length; p++)
                        {
                            if ((baseline[p] | pixels[p]) != 0) union++;
                            if ((baseline[p] & pixels[p]) != 0) intersection++;
                        }
                        comparison["different_pixels"] = union - intersection;
                        if (union > 0) comparison["mask_iou"] = (double)intersection / union;
                        j["vs_engine"] = comparison;
                        if (intersection < .99 * union) throw new InvalidDataException("掩膜差异超限");
                    }
                }
                vm.Confidence = .95f;
                if ((await vm.Predict(12))["instances"]!.AsArray().Count != 0) throw new InvalidDataException("阈值未生效");
                vm.Confidence = .25f;
                Save();
            }
            await vm.Fault();
            results["faults"] = "422 x 2, recovery OK";
            await vm.Benchmark();
            foreach (var route in new[] { Route.Tutorial, Route.DockerTutorial })
            {
                await vm.Load(route);
                vm.Select(route, Files.Bus);
                results[route.ToString()] = await vm.Predict(12);
                results[route.ToString()]!["vs_python"] = Compare(Files.Python["bus"]![3]!["boxes"]!.AsArray(),
                    results[route.ToString()]!["instances"]!.AsArray(), true);
                if ((int)results[route.ToString()]!["letterbox"]!["left"]! != 80) throw new InvalidDataException("补边错误");
            }
            await vm.Load(original.Value);
            await vm.Check();
            await vm.Command("logs");
            results["status"] = "passed";
            exit = 0;
        }
        catch (Exception e)
        {
            results["error"] = e.ToString();
            try { if (original != null) await vm.Load(original.Value); } catch (Exception rollback) { vm.Log(rollback.Message); }
        }
        finally
        {
            Save();
            File.WriteAllText(Path.Combine(dir, "verify.log"), vm.Logs + "\n" + vm.Report);
            vm.Busy = false;
            Application.Current.Shutdown(exit);
        }
    }
}
