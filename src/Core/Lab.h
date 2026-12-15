#pragma once
#include "json.hpp"
#include <filesystem>
#include <memory>
#include <string>
#include <vector>

namespace lab {
using Json = nlohmann::json;
using Shape = std::vector<int64_t>;
struct Tensor {
    Shape shape;
    std::vector<float> data;
};

// 推理后端只接收单张 RGB NCHW 浮点输入，输出由调用者持有。
struct Backend {
    virtual ~Backend() = default;
    virtual std::vector<Tensor> run(std::vector<float> &input) = 0;
};
#ifdef _WIN32
std::unique_ptr<Backend> makeTrt(const std::filesystem::path &file);
#endif

class Model {
    std::unique_ptr<Backend> engine;
    std::string id;
    std::vector<Shape> shapes;
    double loadMs;

  public:
    Model(const std::filesystem::path &file, const std::string &name);
    Json info() const;
    // 输入为单张编码图片。conf 为分数下限，iou 为同类去重阈值。step 是 1 到 12 的停止位置。
    // instances.box 按原图像素返回左上、右下坐标，area 只统计该实例掩膜中的前景像素。
    Json predict(const std::vector<unsigned char> &bytes, float conf, float iou, int step, bool preview = true);
};
}
