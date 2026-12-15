#include "Lab.h"
#include <algorithm>
#include <chrono>
#include <cmath>
#include <onnxruntime_cxx_api.h>
#include <opencv2/imgcodecs.hpp>
#include <opencv2/imgproc.hpp>

namespace lab {
using Clock = std::chrono::steady_clock;
static double elapsed(Clock::time_point start) {
    return std::chrono::duration<double, std::milli>(Clock::now() - start).count();
}

class Onnx final : public Backend {
    Ort::Env env{ORT_LOGGING_LEVEL_ERROR, "VisionDeployLab"};
    Ort::Session session{nullptr};

  public:
    explicit Onnx(const std::filesystem::path &file) {
        Ort::SessionOptions options;
        options.SetIntraOpNumThreads(4);
        session = Ort::Session(env, file.c_str(), options);
        if (session.GetInputCount() != 1 || session.GetOutputCount() > 2)
            throw std::runtime_error("仅支持本实验的单输入检测或分割模型");
    }

    std::vector<Tensor> run(std::vector<float> &input) override {
        const int64_t dims[]{1, 3, 640, 640};
        auto memory = Ort::MemoryInfo::CreateCpu(OrtArenaAllocator, OrtMemTypeDefault);
        auto value = Ort::Value::CreateTensor<float>(memory, input.data(), input.size(), dims, 4);
        const char *inputs[]{"images"};
        const char *outputs[]{"output0", "output1"};
        auto values = session.Run(Ort::RunOptions{nullptr}, inputs, &value, 1, outputs, session.GetOutputCount());
        std::vector<Tensor> result;
        for (auto &output : values) {
            auto info = output.GetTensorTypeAndShapeInfo();
            if (info.GetElementType() != ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT)
                throw std::runtime_error("输出必须为 FP32");
            const float *data = output.GetTensorData<float>();
            result.push_back({info.GetShape(), {data, data + info.GetElementCount()}});
        }
        return result;
    }
};

Model::Model(const std::filesystem::path &file, const std::string &name) : id(name) {
    auto start = Clock::now();
#ifdef _WIN32
    if (id == "engine")
        engine = makeTrt(file);
    else
#endif
        engine = std::make_unique<Onnx>(file);
    // 用真实前向预热，核对动态批次在 batch=1 时的输出契约。
    std::vector<float> warmup(3 * 640 * 640);
    for (const auto &output : engine->run(warmup))
        shapes.push_back(output.shape);
    if (id == "demo") {
        if (shapes != std::vector<Shape>{{1, 84, 8400}})
            throw std::runtime_error("检测输出应为 [1,84,8400]");
    } else if (shapes != std::vector<Shape>{{1, 37, 8400}, {1, 32, 160, 160}}) {
        throw std::runtime_error("白墨模型的两个输出与模型说明不符");
    }
    loadMs = elapsed(start);
}
Json Model::info() const {
    return {{"model", id},
            {"ready", true},
            {"device", id == "engine" ? "TensorRT / CUDA" : "ONNX Runtime / CPU"},
            {"input", {1, 3, 640, 640}},
            {"outputs", shapes},
            {"load_ms", loadMs}};
}

static std::string png(const cv::Mat &image) {
    std::vector<unsigned char> bytes;
    cv::imencode(".png", image, bytes);
    static constexpr char alphabet[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    std::string out;
    out.reserve((bytes.size() + 2) / 3 * 4);
    for (size_t i = 0; i < bytes.size(); i += 3) {
        unsigned n = bytes[i] << 16;
        if (i + 1 < bytes.size())
            n |= bytes[i + 1] << 8;
        if (i + 2 < bytes.size())
            n |= bytes[i + 2];
        out += alphabet[n >> 18];
        out += alphabet[(n >> 12) & 63];
        out += i + 1 < bytes.size() ? alphabet[(n >> 6) & 63] : '=';
        out += i + 2 < bytes.size() ? alphabet[n & 63] : '=';
    }
    return out;
}

struct Candidate {
    int index, label;
    float score;
    cv::Rect2f box;
};

// 教学单步从原始字节重放到指定位置。每一步均使用当前输入和阈值。
Json Model::predict(const std::vector<unsigned char> &bytes, float conf, float iou, int step, bool preview) {
    if (!(conf >= .01f && conf <= .99f && iou > 0 && iou <= 1) || step < 1 || step > 12)
        throw std::invalid_argument("阈值或步骤超出范围");
    if (bytes.empty() || bytes.size() > 8 * 1024 * 1024)
        throw std::invalid_argument("图片应在 0 到 8 MiB 之间");
    Json result = info();
    auto start = Clock::now();
    auto image = cv::imdecode(bytes, cv::IMREAD_COLOR);
    if (image.empty() || image.total() > 16000000)
        throw std::invalid_argument("无效图片或超过 1600 万像素");
    result["size"] = {image.cols, image.rows};
    result["step"] = step;
    auto finish = [&](const cv::Mat &view) -> Json {
        if (!result.contains("compute_ms"))
            result["compute_ms"] = elapsed(start);
        if (preview)
            result["png"] = png(view);
        return std::move(result);
    };
    if (step == 1)
        return finish(image);
    // 保留实际取整后的左、上补边，反算框和还原掩膜必须使用这一组偏移。
    const double scale = 640.0 / std::max(image.cols, image.rows);
    int w = std::max(1, cvRound(image.cols * scale)), h = std::max(1, cvRound(image.rows * scale));
    int left = (640 - w) / 2, top = (640 - h) / 2;
    cv::Mat padded(640, 640, CV_8UC3, cv::Scalar::all(114));
    cv::resize(image, padded(cv::Rect(left, top, w, h)), cv::Size(w, h));
    result["letterbox"] = {{"scale", scale}, {"left", left}, {"top", top}, {"width", w}, {"height", h}};
    if (step == 2)
        return finish(padded);
    cv::Mat rgb;
    cv::cvtColor(padded, rgb, cv::COLOR_BGR2RGB);
    auto px = rgb.at<cv::Vec3b>(320, 320);
    result["rgb_center"] = {px[0], px[1], px[2]};
    if (step == 3) {
        cv::Mat channels[3], strip;
        cv::split(rgb, channels);
        cv::hconcat(channels, 3, strip);
        return finish(strip);
    }
    cv::Mat normalized;
    rgb.convertTo(normalized, CV_32F, 1.0 / 255);
    result["float_center"] = {px[0] / 255.f, px[1] / 255.f, px[2] / 255.f};
    if (step == 4)
        return finish(padded);
    std::vector<float> input(3 * 640 * 640);
    // 让 split 直接写入连续的 R、G、B 平面，避免再复制一份 640 × 640 的张量。
    cv::Mat planes[3];
    for (int c = 0; c < 3; ++c)
        planes[c] = cv::Mat(640, 640, CV_32F, input.data() + c * 640 * 640);
    cv::split(normalized, planes);
    result["input_bytes"] = input.size() * sizeof(float);
    if (step == 5)
        return finish(padded);
    result["pre_ms"] = elapsed(start);
    auto forward = Clock::now();
    auto out = engine->run(input);
    result["infer_ms"] = elapsed(forward);
    auto post = Clock::now();
    if (step == 6)
        return finish(padded);
    const bool segment = out.size() == 2;
    const int count = static_cast<int>(out[0].shape[2]);
    const int classes = segment ? 1 : 80;
    // 输出按 [批次, 通道, 候选] 存储。第 i 个候选的通道 c 在 c*count+i。
    const float *data = out[0].data.data();
    std::vector<Candidate> ranked;
    ranked.reserve(count);
    for (int i = 0; i < count; ++i) {
        int label = 0;
        float score = data[4 * count + i];
        for (int c = 1; c < classes; ++c) {
            const float prob = data[(4 + c) * count + i];
            if (prob > score) {
                label = c;
                score = prob;
            }
        }
        float bw = data[2 * count + i], bh = data[3 * count + i];
        ranked.push_back({i, label, score, {data[i] - bw / 2, data[count + i] - bh / 2, bw, bh}});
    }
    std::stable_sort(ranked.begin(), ranked.end(),
                     [](const Candidate &a, const Candidate &b) { return a.score > b.score; });
    result["raw_count"] = count;
    result["top_score"] = ranked.front().score;
    result["top_index"] = ranked.front().index;
    if (step == 7)
        return finish(padded);
    ranked.erase(std::remove_if(ranked.begin(), ranked.end(), [&](const Candidate &c) { return c.score < conf; }),
                 ranked.end());
    result["filtered"] = ranked.size();
    auto boxesView = [&](const std::vector<Candidate> &boxes) {
        for (auto &box : boxes)
            cv::rectangle(padded, box.box, {40, 195, 255}, 1);
        return finish(padded);
    };
    if (step == 8)
        return boxesView(ranked);
    // 仅同类别候选参与抑制，保留索引用于读取与该框配对的 32 个掩膜系数。
    std::vector<Candidate> keep;
    for (const auto &item : ranked) {
        bool duplicate = false;
        for (const auto &other : keep) {
            if (item.label != other.label)
                continue;
            const auto inter = (item.box & other.box).area();
            if (inter > iou * (item.box.area() + other.box.area() - inter)) {
                duplicate = true;
                break;
            }
        }
        if (!duplicate)
            keep.push_back(item);
        if (keep.size() == 300)
            break;
    }
    result["kept"] = keep.size();
    if (step == 9)
        return boxesView(keep);
    Json instances = Json::array();
    cv::Mat unionMask = cv::Mat::zeros(image.size(), CV_8U);
    cv::Mat canvas = image.clone();
    for (auto &candidate : keep) {
        const auto &b = candidate.box;
        auto x = [&](float v) { return std::clamp((v - left) / scale, 0.0, double(image.cols)); };
        auto y = [&](float v) { return std::clamp((v - top) / scale, 0.0, double(image.rows)); };
        const double x1 = x(b.x), y1 = y(b.y), x2 = x(b.x + b.width), y2 = y(b.y + b.height);
        cv::Rect roi(cv::Point(cvRound(x1), cvRound(y1)), cv::Point(cvRound(x2), cvRound(y2)));
        if (roi.empty())
            continue;
        int area = 0;
        if (segment && step >= 11) {
            cv::Mat coefficients(1, 32, CV_32F);
            for (int k = 0; k < 32; ++k)
                coefficients.at<float>(k) = data[(5 + k) * count + candidate.index];
            cv::Mat proto(32, 160 * 160, CV_32F, out[1].data.data());
            cv::Mat logits = coefficients * proto;
            // 不提前二值化。先还原到原图再裁切 ROI，logit > 0 等价于 sigmoid > 0.5。
            cv::Mat expanded, original;
            cv::resize(logits.reshape(1, 160), expanded, {640, 640});
            cv::resize(expanded(cv::Rect(left, top, w, h)), original, image.size());
            cv::Mat binary = original(roi) > 0;
            area = cv::countNonZero(binary);
            if (!area)
                continue;
            unionMask(roi).setTo(255, binary);
            canvas(roi).setTo(cv::Scalar(115, 225, 29), binary);
        }
        instances.push_back(
            {{"class_id", candidate.label}, {"score", candidate.score}, {"box", {x1, y1, x2, y2}}, {"area", area}});
        cv::rectangle(canvas, roi, {30, 184, 255}, 2);
    }
    result["instances"] = instances;
    if (segment && step >= 11)
        cv::addWeighted(canvas, .58, image, .42, 0, canvas);
    result["post_ms"] = elapsed(post);
    result["compute_ms"] = elapsed(start);
    if (segment && step == 11)
        return finish(unionMask);
    if (segment && step == 12 && preview)
        result["mask"] = png(unionMask);
    return finish(canvas);
}
}
