#include "Lab.h"
#include <cmath>
#include <httplib.h>
#include <iostream>
#include <mutex>

using lab::Json;
using lab::Model;

int main() {
    httplib::Server server;
    server.new_task_queue = [] { return new httplib::ThreadPool(4); };
    server.set_payload_max_length(8 * 1024 * 1024);
    std::shared_ptr<Model> active;
    std::mutex loadLock;
    auto reply = [](auto &res, const Json &value, int status = 200) {
        res.status = status;
        res.set_content(value.dump(), "application/json; charset=utf-8");
    };
    auto load = [&](const std::string &id) {
        std::lock_guard<std::mutex> guard(loadLock);
        if (id != "ink" && id != "demo")
            throw std::invalid_argument("仅可加载 ink 或 demo");
        auto model = std::make_shared<Model>("/models/" + id + ".onnx", id);
        // 预热成功后才切换。正在处理的请求继续拥有此前模型。
        std::atomic_store(&active, model);
        return model->info();
    };
    // 本机优先加载白墨模型。独立部署时只需提供公开检测模型 demo.onnx。
    const char *initial = std::filesystem::exists("/models/ink.onnx") ? "ink" : "demo";
    try {
        std::cout << load(initial).dump() << std::endl;
    } catch (const std::exception &e) {
        std::cerr << e.what() << std::endl;
    }
    auto health = [&](const auto &, auto &res) {
        auto model = std::atomic_load(&active);
        auto info = model ? model->info() : Json{{"ready", false}};
        info["service"] = "vision-deploy-lab";
        reply(res, info);
    };
    server.Get("/health", health);
    server.Get("/model/info", health);
    server.Get("/ready", [&](const auto &, auto &res) {
        bool ready = bool(std::atomic_load(&active));
        reply(res, {{"ready", ready}}, ready ? 200 : 503);
    });
    server.Put("/model/load", [&](const auto &req, auto &res) {
        try {
            reply(res, load(req.get_param_value("id")));
        } catch (const std::exception &e) {
            reply(res, {{"error", e.what()}}, 422);
        }
    });
    server.Post("/predict", [&](const httplib::Request &req, httplib::Response &res) {
        auto model = std::atomic_load(&active);
        if (!model)
            return reply(res, {{"error", "请先加载模型"}}, 409);
        try {
            auto number = [&](const char *key, float fallback) {
                if (!req.has_param(key))
                    return fallback;
                const auto value = req.get_param_value(key);
                size_t used = 0;
                auto v = std::stof(value, &used);
                if (used != value.size())
                    throw std::invalid_argument("数值参数无效");
                return v;
            };
            if (req.has_param("model") && req.get_param_value("model") != model->info()["model"])
                return reply(res, {{"error", "服务模型已变化，请重新加载"}}, 409);
            std::vector<unsigned char> image(req.body.begin(), req.body.end());
            auto step = number("step", 12);
            if (!(step >= 1 && step <= 12 && std::floor(step) == step))
                throw std::invalid_argument("步骤必须为 1–12");
            reply(res, model->predict(image, number("conf", .25f), number("iou", .45f), int(step),
                                      req.get_param_value("preview") != "0"));
        } catch (const std::exception &e) {
            reply(res, {{"error", e.what()}}, 422);
        }
    });
    server.set_logger([](const auto &req, const auto &res) {
        std::cout << req.method << " " << req.target << " -> " << res.status << std::endl;
    });
    return server.listen("0.0.0.0", 8080) ? 0 : 1;
}
