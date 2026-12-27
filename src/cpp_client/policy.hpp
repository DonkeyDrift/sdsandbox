// ONNX Runtime(C API)策略推理封装:obs(1xN float32) -> [steering(, throttle(, brake))]。
// N 从模型输入 shape 自动读取(8/9/12/13),动作维从输出 shape 自动读取(1/2/3;1D 仅 steer),
// 与 src/export_onnx.py 的导出一致("obs"/"action"),单线程执行配置优先低延迟。
#pragma once

#include <array>
#include <cstdint>
#include <stdexcept>
#include <string>
#include <vector>

#include <onnxruntime_c_api.h>

namespace dk {

class Policy {
public:
    explicit Policy(const std::string& model_path) {
        api_ = OrtGetApiBase()->GetApi(ORT_API_VERSION);
        OrtStatus* st = api_->CreateEnv(ORT_LOGGING_LEVEL_WARNING, "dkcpp", &env_);
        check(st);
        OrtSessionOptions* opts = nullptr;
        st = api_->CreateSessionOptions(&opts);
        check(st);
        check(api_->SetIntraOpNumThreads(opts, 1));
        check(api_->SetInterOpNumThreads(opts, 1));
        check(api_->SetSessionGraphOptimizationLevel(opts, ORT_ENABLE_ALL));
#ifdef _WIN32
        std::wstring wpath(model_path.begin(), model_path.end());
        st = api_->CreateSession(env_, wpath.c_str(), opts, &sess_);
#else
        st = api_->CreateSession(env_, model_path.c_str(), opts, &sess_);
#endif
        check(st);
        api_->ReleaseSessionOptions(opts);

        st = api_->CreateCpuMemoryInfo(OrtArenaAllocator, OrtMemTypeDefault, &meminfo_);
        check(st);

        size_t n_in = 0, n_out = 0;
        check(api_->SessionGetInputCount(sess_, &n_in));
        check(api_->SessionGetOutputCount(sess_, &n_out));
        if (n_in != 1 || n_out < 1)
            throw std::runtime_error("unexpected onnx io counts: in=" +
                                     std::to_string(n_in) + " out=" + std::to_string(n_out));

        obs_dim_ = read_last_dim(true);
        if (obs_dim_ != 8 && obs_dim_ != 9 && obs_dim_ != 12 && obs_dim_ != 13)
            throw std::runtime_error("unexpected obs last dim=" + std::to_string(obs_dim_));
        act_dim_ = read_last_dim(false);
        if (act_dim_ != 1 && act_dim_ != 2 && act_dim_ != 3)
            throw std::runtime_error("unexpected action last dim=" + std::to_string(act_dim_));
    }

    ~Policy() {
        if (meminfo_) api_->ReleaseMemoryInfo(meminfo_);
        if (sess_) api_->ReleaseSession(sess_);
        if (env_) api_->ReleaseEnv(env_);
    }
    Policy(const Policy&) = delete;
    Policy& operator=(const Policy&) = delete;

    int64_t obs_dim() const { return obs_dim_; }
    int64_t act_dim() const { return act_dim_; }

    std::vector<float> infer(const float* obs, int64_t n) {
        if (n != obs_dim_)
            throw std::runtime_error("obs dim mismatch: got " + std::to_string(n) +
                                     " model expects " + std::to_string(obs_dim_));
        std::array<int64_t, 2> shape{1, obs_dim_};
        OrtValue* tensor = nullptr;
        OrtStatus* st = api_->CreateTensorWithDataAsOrtValue(
            meminfo_, const_cast<float*>(obs), static_cast<size_t>(obs_dim_) * sizeof(float),
            shape.data(), shape.size(), ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &tensor);
        check(st);

        const char* in_names[] = {"obs"};
        const char* out_names[] = {"action"};
        OrtValue* outs[1] = {nullptr};
        st = api_->Run(sess_, nullptr, in_names, &tensor, 1, out_names, 1, outs);
        api_->ReleaseValue(tensor);
        check(st);

        void* raw = nullptr;
        st = api_->GetTensorMutableData(outs[0], &raw);
        check(st);
        const float* data = static_cast<const float*>(raw);
        std::vector<float> action(data, data + act_dim_);
        api_->ReleaseValue(outs[0]);
        return action;
    }

    std::vector<float> infer(const std::vector<float>& obs) {
        return infer(obs.data(), static_cast<int64_t>(obs.size()));
    }

private:
    int64_t read_last_dim(bool input) {
        OrtTypeInfo* typeinfo = nullptr;
        OrtStatus* st = input ? api_->SessionGetInputTypeInfo(sess_, 0, &typeinfo)
                              : api_->SessionGetOutputTypeInfo(sess_, 0, &typeinfo);
        check(st);
        const OrtTensorTypeAndShapeInfo* tinfo = nullptr;
        st = api_->CastTypeInfoToTensorInfo(typeinfo, &tinfo);
        check(st);
        size_t n_dim = 0;
        st = api_->GetDimensionsCount(tinfo, &n_dim);
        check(st);
        std::vector<int64_t> dims(n_dim);
        st = api_->GetDimensions(tinfo, dims.data(), n_dim);
        check(st);
        api_->ReleaseTypeInfo(typeinfo);
        if (n_dim != 2 || (dims[0] != 1 && dims[0] != -1))
            throw std::runtime_error("expected rank-2 model io, got dims=" + std::to_string(n_dim));
        return dims[1];
    }

    void check(OrtStatus* st) {
        if (st != nullptr) {
            std::string msg = api_->GetErrorMessage(st);
            api_->ReleaseStatus(st);
            throw std::runtime_error("onnxruntime: " + msg);
        }
    }

    const OrtApi* api_ = nullptr;
    OrtEnv* env_ = nullptr;
    OrtSession* sess_ = nullptr;
    OrtMemoryInfo* meminfo_ = nullptr;
    int64_t obs_dim_ = 8;
    int64_t act_dim_ = 2;
};

}  // namespace dk
