#include "Lab.h"
#include <NvInferRuntime.h>
#include <cuda_runtime_api.h>
#include <fstream>
#include <mutex>
#include <windows.h>

namespace lab {
namespace {
void check(cudaError_t result) {
    if (result != cudaSuccess)
        throw std::runtime_error(cudaGetErrorString(result));
}

struct Logger final : nvinfer1::ILogger {
    std::string error;
    void log(Severity severity, const char *message) noexcept override {
        if (severity <= Severity::kERROR)
            error = message;
    }
};

struct Stream {
    cudaStream_t value{};
    Stream() { check(cudaStreamCreate(&value)); }
    ~Stream() { cudaStreamDestroy(value); }
};
struct Buffer {
    void *address{};
    ~Buffer() {
        if (address)
            cudaFree(address);
    }
};

// 只绑定本项目已校验过的 batch=1 形状。资源按执行上下文、引擎、运行库逆序释放。
class TensorRT final : public Backend {
    Logger logger;
    std::unique_ptr<nvinfer1::IRuntime> runtime;
    std::unique_ptr<nvinfer1::ICudaEngine> engine;
    std::unique_ptr<nvinfer1::IExecutionContext> context;
    Stream stream;
    Buffer buffers[3];
    std::mutex gate;

  public:
    explicit TensorRT(const std::filesystem::path &path) {
        // WPF 在进程中按绝对路径加载运行库，避免搜索到另一版本。
        auto module = GetModuleHandleW(L"nvinfer_11.dll");
        using Factory = void *(*)(void *, int32_t);
        auto create = reinterpret_cast<Factory>(GetProcAddress(module, "createInferRuntime_INTERNAL"));
        if (!create)
            throw std::runtime_error("未加载 nvinfer_11.dll");
        runtime.reset(static_cast<nvinfer1::IRuntime *>(create(&logger, NV_TENSORRT_VERSION)));
        if (!runtime)
            throw std::runtime_error("TensorRT 初始化失败 " + logger.error);
        std::ifstream input(path, std::ios::binary | std::ios::ate);
        if (!input || input.tellg() <= 0)
            throw std::runtime_error("无法打开 engine 文件");
        std::vector<char> plan(static_cast<size_t>(input.tellg()));
        input.seekg(0);
        if (!input.read(plan.data(), plan.size()))
            throw std::runtime_error("引擎读取不完整");
        engine.reset(runtime->deserializeCudaEngine(plan.data(), plan.size()));
        if (!engine)
            throw std::runtime_error("反序列化失败 " + logger.error);
        context.reset(engine->createExecutionContext());
        if (!context || !context->setInputShape("images", nvinfer1::Dims4{1, 3, 640, 640}))
            throw std::runtime_error("无法设置单张 640 输入");
        const char *names[] = {"images", "output0", "output1"};
        const Shape shapes[] = {{1, 3, 640, 640}, {1, 37, 8400}, {1, 32, 160, 160}};
        for (int i = 0; i < 3; ++i) {
            auto shape = context->getTensorShape(names[i]);
            if (shape.nbDims < 1 || Shape(shape.d, shape.d + shape.nbDims) != shapes[i] ||
                engine->getTensorDataType(names[i]) != nvinfer1::DataType::kFLOAT)
                throw std::runtime_error(std::string(names[i]) + " 的形状或类型与说明不符");
            size_t bytes = sizeof(float);
            for (auto d : shapes[i])
                bytes *= d;
            check(cudaMalloc(&buffers[i].address, bytes));
            if (!context->setTensorAddress(names[i], buffers[i].address))
                throw std::runtime_error("绑定显存失败");
        }
    }
    std::vector<Tensor> run(std::vector<float> &input) override {
        std::lock_guard<std::mutex> guard(gate);
        std::vector<Tensor> output;
        output.push_back({{1, 37, 8400}, std::vector<float>(37 * 8400)});
        output.push_back({{1, 32, 160, 160}, std::vector<float>(32 * 160 * 160)});
        check(cudaMemcpyAsync(buffers[0].address, input.data(), input.size() * sizeof(float), cudaMemcpyHostToDevice,
                              stream.value));
        if (!context->enqueueV3(stream.value))
            throw std::runtime_error("TensorRT 执行失败 " + logger.error);
        for (int i = 0; i < 2; ++i) {
            auto &data = output[i].data;
            check(cudaMemcpyAsync(data.data(), buffers[i + 1].address, data.size() * sizeof(float),
                                  cudaMemcpyDeviceToHost, stream.value));
        }
        // 同步后再读取结果和停止计时，包含主机与显卡之间的复制。
        check(cudaStreamSynchronize(stream.value));
        return output;
    }
};
}
std::unique_ptr<Backend> makeTrt(const std::filesystem::path &path) { return std::make_unique<TensorRT>(path); }
}
