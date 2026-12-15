#include "Lab.h"
#include <mutex>

namespace {
std::unique_ptr<lab::Model> active;
std::mutex gate;

// 每次调用的返回值属于当前线程，托管端必须在下一次调用前复制 UTF-8 字符串。
template <class Action> const char *protect(Action action) {
    thread_local std::string result;
    std::lock_guard<std::mutex> guard(gate);
    try {
        result = action().dump();
    } catch (const std::exception &e) {
        result = lab::Json{{"error", e.what()}}.dump(-1, ' ', false, lab::Json::error_handler_t::replace);
    }
    return result.c_str();
}
}
extern "C" __declspec(dllexport) const char *LoadVision(const wchar_t *file, const char *id) {
    return protect([&] {
        auto next = std::make_unique<lab::Model>(file, id);
        active = std::move(next);
        return active->info();
    });
}
// data 由托管端持有，length 按字节计。接口同步执行，绝不缓存 C# 数组的地址。
extern "C" __declspec(dllexport) const char *PredictVision(const unsigned char *data, int length, float conf, float iou,
                                                           int step, int preview) {
    return protect([&] {
        if (!active)
            throw std::runtime_error("请先加载模型");
        if (!data || length <= 0 || length > 8 * 1024 * 1024)
            throw std::invalid_argument("图像为空或超过 8 MiB");
        return active->predict({data, data + length}, conf, iou, step, preview != 0);
    });
}
extern "C" __declspec(dllexport) void CloseVision() {
    std::lock_guard<std::mutex> guard(gate);
    active.reset();
}
