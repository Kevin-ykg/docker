# 一次部署与一次检测分别发生了什么

## 两条路径

~~~mermaid
flowchart LR
  A[WPF 动手页] -->|管理命令| B[Docker Compose]
  B -->|构建| C[镜像]
  C -->|启动| D[容器内 C++ 服务]
  E[本机 models 文件夹] -->|只读挂载| D
  A -->|HTTP 图片字节| F[127.0.0.1 上的实验端口]
  F -->|映射到 8080| D
  D -->|预测| G[ONNX Runtime CPU]
  G -->|检测框与掩膜| D
  D -->|JSON 响应| A
~~~

部署时，桌面端运行本机 docker 进程。服务就绪后，图片直接通过 HTTP 发送。模型不会随图片反复上传。停止桌面窗口不会停止容器，停止容器也不会关闭窗口。

## 代码导览

| 想弄清的问题 | 查看位置 |
| --- | --- |
| 如何播放和暂停 | [DockerLesson.xaml.cs](../src/Desktop/DockerLesson.xaml.cs) 管理章节、进度与导航，[LessonScene.cs](../src/Desktop/LessonScene.cs) 绘制矢量动画 |
| 按钮怎样选择目标 | [Practice.cs](../src/Desktop/Practice.cs) 管理实操，[LabEnvironment.cs](../src/Desktop/LabEnvironment.cs) 把端口映射为项目、镜像和地址 |
| 如何构建或启动 | [LabViewModel.cs](../src/Desktop/LabViewModel.cs) 运行固定命令并记录日志，[Dockerfile](../docker/Dockerfile) 负责分阶段构建，[compose.yaml](../docker/compose.yaml) 定义挂载和端口 |
| 图片怎样传递 | [Inference.cs](../src/Desktop/Inference.cs) 发送编码图片，接收 JSON 或调用本机 DLL |
| 谁执行检测 | [main.cpp](../src/Server/main.cpp) 解析请求，[Lab.cpp](../src/Core/Lab.cpp) 完成预处理、前向和后处理 |
| 谁释放资源 | [Interop.cpp](../src/Core/Interop.cpp) 管理本机模型，[TensorRT.cpp](../src/Core/TensorRT.cpp) 管理执行上下文、流和缓冲区 |
| 如何验收 | [Verification.cs](../src/Desktop/Verification.cs) 在真实 WPF 进程中调用同一套操作，保存画面与结果 |

## 实验隔离

默认项目 vision-deploy-lab 使用 8787。以 8788 为例，应用把项目名设为 vision-lab-8788，镜像标签设为 visiondeploylab:lab-8788，宿主端口设为 8788。不同项目拥有独立的网络、容器和已加载的模型会话，容器内端口均为 8080。两套服务共用本机 Docker 引擎、算力和只读模型目录。独立标签允许构建缓存复用相同镜像层。修改共享模型文件会影响各环境下次加载，严格版本隔离需要拆分模型目录。

在项目根目录执行下面的命令，可重现实操页的操作。它们只管理示例端口。完成后关闭该 PowerShell 会话，避免环境变量影响手工启动的其他服务。

~~~powershell
$env:LAB_PORT = '8788'
$env:LAB_IMAGE = 'visiondeploylab:lab-8788'
docker compose -p vision-lab-8788 -f docker/compose.yaml up -d --build --wait
docker compose -p vision-lab-8788 -f docker/compose.yaml ps
Invoke-RestMethod http://127.0.0.1:8788/health
docker compose -p vision-lab-8788 -f docker/compose.yaml logs --tail 20
~~~

## HTTP 约定

| 请求 | 作用 | 观察点 |
| --- | --- | --- |
| GET /health | 当前进程和模型 | ready、model、device、input、outputs |
| GET /ready | Compose 就绪探针 | 有可用模型返回 200，否则 503 |
| GET /model/info | 查看模型信息 | load_ms 包含预热 |
| PUT /model/load?id=demo | 换模型 | 允许 demo 和 ink，切换影响同一容器所有客户端 |
| POST /predict | 接收单图 | application/octet-stream，请求体直接放原始编码字节 |

~~~powershell
$base = 'http://127.0.0.1:8788'
Invoke-RestMethod -Method Put -Uri "$base/model/load?id=demo"
$result = Invoke-RestMethod -Method Post -Uri "$base/predict?model=demo&step=12&conf=0.25&iou=0.45&preview=0" -InFile '.\models\bus.jpg' -ContentType 'application/octet-stream'
$result.instances | ConvertTo-Json -Depth 5
~~~

- 图片最多 8 MiB，解码后最多 1600 万像素。仅面向可信本机输入。容器没有设计公网身份验证或多租户隔离。
- step 为 1 至 12，表示从原始图片运行到哪一步。conf 为 0.01 至 0.99，iou 大于 0 且不超过 1。preview 默认启用，0 关闭图像返回。
- 检测输出是 `[1,84,8400]`。白墨分割输出是 `[1,37,8400]` 与 `[1,32,160,160]`。输入名 images，输出名 output0 和可选 output1。任意 ONNX 文件不会自动适配这些布局。
- instances 的 box 为原图像素坐标 x1、y1、x2、y2。area 为实例掩膜像素数，纯检测时为 0。png 与 mask 为 Base64 编码的 PNG，mask 仅在完整分割预览返回。
- 收发字节数仅计消息体。桌面往返包含序列化、互操作和响应解析，独立端口还包括发图前的服务身份检查。pre_ms、infer_ms、post_ms 是 C++ 内部分段计时。

## 进阶断点

在解决方案中选择 x64 与桌面启动项目，启用托管和本机调试。沿工作台的 Predict → Inference.Run → PredictVision → Model::predict 单步。P/Invoke 使用宽字符路径，输入字节归 C# 所有，C++ 在同步调用结束前用完。线程本地返回字符串归 DLL 所有，托管端在同线程立即复制。模型切换先创建和预热新会话，再替换当前会话。HTTP 请求保留当前会话的共享指针，切换期间要预留两份模型的内存。
