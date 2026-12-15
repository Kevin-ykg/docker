# 从一份新检出开始

## 先打开课堂

在 Windows x64 安装 .NET 10 SDK 和桌面运行时。下面所有命令均在包含 VisionDeployLab.sln 的目录中用 PowerShell 执行。

~~~powershell
dotnet build src/Desktop/VisionDeployLab.csproj -c Release
.\build\app\Release\VisionDeployLab.exe
~~~

这个入口只编译 WPF。看动画、做小测验、查看代码不需要安装显卡工具包。保留检出目录结构，窗口会从工程读取源码和教学手册。上集以白墨检测为例，公开版本使用矢量示意图，真实推理在“动手验证”中进行。

## 让容器能处理新图片

需要 Docker Desktop 的 Linux 容器环境、Compose v2 或更新版本和 x86-64 处理器。先运行 `docker version`，应当同时看到客户端和服务端。首次安装和构建需要网络。

**准备运行库。** 下列脚本从 NuGet 还原 ONNX Runtime 1.24.4，提取 Linux 运行库和头文件，并下载和校验 nlohmann/json 3.11.3。已有缓存时直接复用。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/prepare.ps1 -Portable
~~~

**准备公开模型。** 建议使用独立的 Python 3.11 环境。脚本用 Ultralytics 获取 YOLO26n，导出单张、640 像素、FP32、外部去重的 ONNX，复制示例公交车图，并保存 Python 参考结果。已有环境可直接执行最后一行，替换解释器路径即可。

~~~powershell
py -3.11 -m venv .venv
.\.venv\Scripts\python.exe -m pip install ultralytics==8.4.229 onnx
$env:VISION_PYTHON = (Resolve-Path .\.venv\Scripts\python.exe).Path
& $env:VISION_PYTHON -B scripts/export.py
~~~

确认输出含 `demo`、`[1, 84, 8400]`。已有符合接口要求的检测文件时，也可以直接放在 `models/demo.onnx`，然后手动选图。此时没有 Python 基准数据和内置样图，未提供名称的类别按编号显示。只使用自己信任的模型。公开仓库不含模型、生产样本或本机配置。

**进行第一次部署。** 重新打开程序进入“动手验证”，点“新建 / 切换环境”，输入空闲端口如 8788，点“构建并部署”。左侧从镜像到容器再到模型依次就绪。右侧点“选本机图片”，选择 JPG、PNG 或 BMP，确认图片后手动发送。可把标注结果另存为 PNG。

- “选择环境”仅切换操作目标，不启动、不停止容器。再次输入已有端口就能找回对应实验。
- “构建并部署”先按项目 Dockerfile 构建，再创建或更新该端口的服务。首次构建会安装 Debian 依赖，后续构建可复用缓存。
- “停止容器”保留容器和镜像。“移除当前实验”只处理窗口显示的非默认项目，移除容器及网络，保留镜像和模型。先切换到要删除的实验，核对按钮中的端口再确认。
- 窗口关闭后已启动的容器仍可处理请求。需要收回资源时先停止或移除实验。

## Windows 本机推理扩展

仅在希望调试本机 C++ DLL、TensorRT 和完整白墨案例时需要。仓库使用同一套 [C++ 核心](../src/Core/Lab.cpp) 支持本机与容器。

| 组件 | 本机验证配置 |
| --- | --- |
| IDE | Visual Studio 18，MSVC v145，Windows SDK 10，.NET 桌面开发 |
| 原生依赖 | OpenCV 4.12 x64 vc16，ONNX Runtime 1.24.4，CUDA 12.6 |
| GPU 运行库 | TensorRT 11.0.0.114，使用与目标驱动和硬件匹配的引擎 |
| 调试 | Debug 和 Release 分别复制对应 OpenCV DLL 和 VisionCore.pdb |

从 [Paths.props](../Paths.props) 核对 OpenCvRoot、TrtRoot、CudaRoot 和 OrtRoot。示例假设工程位于 Ultralytics 根目录的下一级。白墨 JPG 放在 `../datasets/white_ink/images/val`，样本名在 [Inference.cs](../src/Desktop/Inference.cs) 中。默认引擎目录是 `../../YOLO/VisionTensorRT/models/white_ink_residue`，需要同名的 `residual_yolov8m.b1-4-8.fp32.engine`、`.onnx` 和 `.json`。同级工程 VisionTensorRT 的 local.settings.json 用 TensorRtLibrary 指定本机 nvinfer_11.dll 绝对路径。替换该布局时同步调整 Files、prepare.ps1 和 Paths.props。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/prepare.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Configuration Debug -Rebuild
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Configuration Release -Rebuild
~~~

默认准备脚本先核对元数据中的 engineSha256、sourceSha256，向 models 复制同源 ONNX，原引擎留在外部目录。服务启动优先读取 ink.onnx，缺少它时加载 demo.onnx。两者都有时可在动手页切换。若已打开窗口，新增文件后重新启动以重新识别环境。

本机可选 `python.local.txt` 只写解释器路径。环境变量 VISION_PYTHON 的优先级更高。两者都未指定时运行 PATH 中的 python。`Start-Lab.ps1` 面向完整本机布局，会尝试启动默认服务。公开版建议使用本文开头的构建命令。
