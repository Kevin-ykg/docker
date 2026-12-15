<img align="right" width="84" src="src/Desktop/Assets/VisionDeployLab.png" alt="视觉部署实验室图标">

# Vision Deploy Lab · 视觉部署实验室

一个用中文讲解 Docker 模型部署的 WPF + C++ 教学项目。先看程序怎样打包成镜像、怎样启动容器，再跟一张图片从桌面窗口走到检测服务，最后在自己的电脑上实际操作。

![程序、镜像、容器和只读模型目录](docs/images/deploy.png)

## 第一次打开

Windows x64，安装 .NET 10 SDK。在项目根目录运行以下命令即可打开动画、图解和源码页。无需 GPU 或私有数据。

~~~powershell
dotnet build src/Desktop/VisionDeployLab.csproj -c Release
.\build\app\Release\VisionDeployLab.exe
~~~

| 页面 | 你可以做什么 |
| --- | --- |
| 01 看动画 | 暂停、重播或点选任一步，区分部署和图片往返 |
| 02 图解回顾 | 预测停止容器后会发生什么 |
| 03 动手验证 | 部署新环境、选择本机图片、调置信度、保存结果 |
| 04 对照代码 | 从按钮跳到 Compose、HTTP 和 C++ 源码对应行 |

## 从动画到真实服务

动画中的工业案例使用白墨分割。公开检出使用矢量示意图，实操使用公开 YOLO26n 检测模型。打开 Docker Desktop 的 Linux 容器环境，按 [独立安装步骤](docs/setup.md) 准备运行库、模型和一张公交车样图。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/prepare.ps1 -Portable
py -3.11 -m venv .venv
.\.venv\Scripts\python.exe -m pip install ultralytics==8.4.229 onnx
.\.venv\Scripts\python.exe -B scripts/export.py
.\build\app\Release\VisionDeployLab.exe
~~~

1. 在“动手验证”点击 **新建 / 切换环境**，输入空闲端口，例如 8788。看清项目名、镜像标签和地址，选择 **构建并部署**。
2. 等到左侧显示服务就绪。选择自己的图片，点击 **发送图片**。中间显示本次收发字节数和 HTTP 状态，右侧显示容器返回的标注图。
3. 把最低置信度从 0.25 调到 0.99，重新发送。观察哪些目标消失了。可以保存标注图。
4. 若无人共用当前实验，停止容器后再发一次。窗口和模型文件还在，检测服务接不到请求。启动容器即可恢复。
5. 再开一个端口，分别启动或停止两套环境。输入已有端口再点“选择环境”可以返回原实验。移除实验保留镜像与模型。

![公开模型在独立容器中的实际响应](docs/images/experiment.png)

窗口管理服务时运行 Docker Compose 命令。发图时，桌面端通过 HTTP 把图片内容发给本机实验端口，Docker 将请求转到容器内的 8080。C++ 服务使用已加载的模型，返回检测框、分数和图片。默认的 8787 环境与新实验共享只读模型目录，各自管理容器和网络。

## 进阶路径

| 路径 | 执行位置 | 所需资源 |
| --- | --- | --- |
| 通用检测 | Docker 内的 Linux C++ 服务 | models/demo.onnx |
| 白墨分割 | Docker 或 Windows 本机 ONNX Runtime | 自备 models/ink.onnx |
| 本机 GPU | Windows 原生 DLL 与 TensorRT | 自备匹配设备的引擎与运行库 |

进阶工作台提供 12 步推理、模型导出、故障演练和计时对照。本机 DLL、全图库和性能对照需要额外的开发环境与完整样本。仓库不包含现场图片、训练权重、TensorRT 引擎、第三方二进制或机器专用配置。

- [安装、构建与调试](docs/setup.md)
- [架构、端口、HTTP 与跨语言接口](docs/architecture.md)
- [14 节推理与部署手册](docs/guide.md)
- [测试记录、复核命令与排错](docs/verification.md)
- [参考项目与设计审查](docs/design.md)

仅面向本机可信图片和模型，端口绑定到回环地址。示例导出使用 [Ultralytics](https://github.com/ultralytics/ultralytics)，公交车图片来自该项目随包提供的示例。使用第三方组件或模型时，请核对各自许可证。
