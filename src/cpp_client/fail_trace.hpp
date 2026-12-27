// FAILTRACE:gate4 可选逐帧诊断 JSONL 记录(默认关闭,不传 writer 时零副作用)。
// 每行 JSON 中的 frame_id/cte/speed/... 取本步 send_control 后收到的遥测状态 st;
// steer/throttle/brake/effective_target 为本步实际发出的动作与守卫目标值。
// 非终止行 reason="",终止行(st.over 或 max_steps 最后一步)reason 为本局完整结束原因。
#pragma once

#include <filesystem>
#include <fstream>
#include <stdexcept>
#include <string>

#include <nlohmann/json.hpp>

#include "obs.hpp"

namespace dk {

struct TraceGovConfig {
    bool speed_governor = false;
    bool cte_guard = false;
    double target = 1.5;
    double effective_target = 1.5;
    double kp = 1.0;
    double ki = 0.5;
    double dt = 0.02;
    double guard_cte_threshold = 1.2;
    double guard_slope = 0.6;
    double guard_min_target = 0.8;
};

class FailTraceWriter {
public:
    explicit FailTraceWriter(const std::string& dir) : dir_(dir) {
        std::error_code ec;
        std::filesystem::create_directories(dir_, ec);
        if (ec) throw std::runtime_error("failtrace: cannot create dir " + dir_ + ": " + ec.message());
    }

    ~FailTraceWriter() { close(); }

    FailTraceWriter(const FailTraceWriter&) = delete;
    FailTraceWriter& operator=(const FailTraceWriter&) = delete;

    void open_episode(int ep, long seed) {
        close();
        ep_ = ep;
        seed_ = seed;
        const std::string path = dir_ + "/ep_" + std::to_string(ep) +
                                 "_seed_" + std::to_string(seed) + ".jsonl";
        ofs_.open(path, std::ios::out | std::ios::trunc);
        if (!ofs_.is_open()) throw std::runtime_error("failtrace: cannot open " + path);
    }

    bool is_open() const { return ofs_.is_open(); }

    void write_step(int steps, const ObsState& st, double steer, double throttle, double brake,
                    const TraceGovConfig& gov, const std::string& reason) {
        if (!ofs_.is_open()) return;
        nlohmann::json j = {
            {"frame_id", st.frame_id},
            {"steps", steps},
            {"ep", ep_},
            {"seed", seed_},
            {"over", st.over},
            {"reason", reason},
            {"cte", st.cte},
            {"speed", st.speed},
            {"forward_vel", st.forward_vel},
            {"steer", steer},
            {"throttle", throttle},
            {"brake", brake},
            {"speed_target", gov.speed_governor ? gov.target : st.speed_target},
            {"effective_target", gov.effective_target},
            {"x", st.x},
            {"y", st.y},
            {"z", st.z},
            {"gyro_z", st.gyro_z},
            {"active_node", st.active_node},
            {"lap", st.lap},
            {"speed_governor", gov.speed_governor},
            {"cte_guard", gov.cte_guard},
            {"kp", gov.kp},
            {"ki", gov.ki},
            {"dt", gov.dt},
            {"guard_cte_threshold", gov.guard_cte_threshold},
            {"guard_slope", gov.guard_slope},
            {"guard_min_target", gov.guard_min_target},
        };
        ofs_ << j.dump() << '\n';
        ofs_.flush();
    }

    void close() {
        if (ofs_.is_open()) {
            ofs_.flush();
            ofs_.close();
        }
    }

private:
    std::string dir_;
    int ep_ = -1;
    long seed_ = 0;
    std::ofstream ofs_;
};

}  // namespace dk
