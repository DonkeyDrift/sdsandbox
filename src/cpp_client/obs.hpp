// 状态观测构造:逐字段镜像 GymDonkeyCar fork 的
// gym_donkeycar/envs/donkey_sim.py —— on_telemetry 的 staged 字段语义、
// observe() 的 base8(+target/10)(+inflight4) 向量、calc_reward、determine_episode_over。
// staged forward_vel:本消息存在 pitch/yaw/roll 或 vel_* 则取当前消息值,缺省才回退旧值,
// 不滞后一帧;missed_checkpoint/DQ/aborted 非遥测事件由 on_non_telemetry 汇入并在终止判定生效。
#pragma once

#include <algorithm>
#include <array>
#include <cmath>
#include <string>
#include <vector>

#include <nlohmann/json.hpp>

namespace dk {

struct ObsState {
    // fork handler 状态
    double cte = 0.0;
    double speed = 0.0;
    double forward_vel = 0.0;
    double x = 0.0, y = 0.0, z = 0.0;
    double gyro_x = 0.0, gyro_y = 0.0, gyro_z = 0.0;
    double vel_x = 0.0, vel_y = 0.0, vel_z = 0.0;
    double roll = 0.0, pitch = 0.0, yaw = 0.0;
    std::string hit = "none";
    bool over = false;
    bool missed_checkpoint = false;
    bool dq = false;
    bool aborted = false;
    long steps_since_reset = 0;
    double collision_impulse = 0.0;
    bool flipped = false;
    double stuck_time = 0.0;
    int lap = 0;
    long frame_id = 0;
    int active_node = 0;
    int total_nodes = 1;
    // rl_eval 参数
    double max_cte = 2.5;
    double stuck_thresh = 2.5;
    // 目标速度:非空时在 base8 后、inflight 前插入 target/10。
    bool has_speed_target = false;
    double speed_target = 1.5;
    // INFLIGHT: 在飞指令入观测。默认关。
    bool obs_inflight = false;
    float inflight[4] = {0.f, 0.f, 0.f, 0.f};  // [a_{k-1}.steer, a_{k-1}.thr, a_{k-2}.steer, a_{k-2}.thr]

    // fork on_telemetry(_validated_telemetry_updates + on_telemetry)语义:
    // 其余字段处理顺序保持,forward_vel 从 staged pitch/yaw/roll/vel 计算。
    void on_telemetry(const nlohmann::json& m) {
        steps_since_reset++;

        if (m.contains("pos_x")) {
            x = m["pos_x"].get<double>();
            y = m["pos_y"].get<double>();
            z = m["pos_z"].get<double>();
        }
        if (m.contains("speed")) speed = m["speed"].get<double>();

        {
            const double st_pitch = m.contains("pitch") ? m["pitch"].get<double>() : pitch;
            const double st_yaw = m.contains("yaw") ? m["yaw"].get<double>() : yaw;
            const double st_roll = m.contains("roll") ? m["roll"].get<double>() : roll;
            const double st_vx = m.contains("vel_x") ? m["vel_x"].get<double>() : vel_x;
            const double st_vy = m.contains("vel_y") ? m["vel_y"].get<double>() : vel_y;
            const double st_vz = m.contains("vel_z") ? m["vel_z"].get<double>() : vel_z;
            const double e0 = st_pitch * M_PI / 180.0;  // pitch
            const double e1 = st_yaw * M_PI / 180.0;    // yaw
            const double e2 = st_roll * M_PI / 180.0;   // roll
            const double cx = std::cos(e0 * 0.5), sx = std::sin(e0 * 0.5);
            const double cy = std::cos(e1 * 0.5), sy = std::sin(e1 * 0.5);
            const double cz = std::cos(e2 * 0.5), sz = std::sin(e2 * 0.5);
            // euler_to_quat(CireNeikual):e = [pitch, yaw, roll]
            const double qx = sz * cx * cy - cz * sx * sy;
            const double qy = cz * sx * cy + sz * cx * sy;
            const double qz = cz * cx * sy - sz * sx * cy;
            const double qw = cz * cx * cy + sz * sx * sy;
            auto cross = [](double ax, double ay, double az, double bx, double by, double bz,
                            double& ox, double& oy, double& oz) {
                ox = ay * bz - az * by;
                oy = az * bx - ax * bz;
                oz = ax * by - ay * bx;
            };
            double uvx, uvy, uvz, uuvx, uuvy, uuvz;
            cross(qx, qy, qz, 0.0, 0.0, 1.0, uvx, uvy, uvz);
            cross(qx, qy, qz, uvx, uvy, uvz, uuvx, uuvy, uuvz);
            const double s = 2.0 * qw;
            const double fx = 0.0 + uvx * s + uuvx * 2.0;
            const double fy = 0.0 + uvy * s + uuvy * 2.0;
            const double fz = 1.0 + uvz * s + uuvz * 2.0;
            forward_vel = fx * st_vx + fy * st_vy + fz * st_vz;
        }

        if (m.contains("gyro_x")) {
            gyro_x = m["gyro_x"].get<double>();
            gyro_y = m["gyro_y"].get<double>();
            gyro_z = m["gyro_z"].get<double>();
        }
        if (m.contains("vel_x")) vel_x = m["vel_x"].get<double>();
        if (m.contains("vel_y")) vel_y = m["vel_y"].get<double>();
        if (m.contains("vel_z")) vel_z = m["vel_z"].get<double>();
        if (m.contains("roll")) roll = m["roll"].get<double>();
        if (m.contains("pitch")) pitch = m["pitch"].get<double>();
        if (m.contains("yaw")) yaw = m["yaw"].get<double>();
        if (m.contains("cte")) cte = m["cte"].get<double>();

        if (m.contains("collision_impulse")) collision_impulse = m["collision_impulse"].get<double>();
        if (m.contains("flipped")) flipped = m["flipped"].get<bool>();
        if (m.contains("stuck_time")) stuck_time = m["stuck_time"].get<double>();
        if (m.contains("lap")) lap = m["lap"].get<int>();
        if (m.contains("frame_id")) frame_id = m["frame_id"].get<long>();
        if (m.contains("activeNode")) active_node = m["activeNode"].get<int>();
        if (m.contains("totalNodes")) total_nodes = m["totalNodes"].get<int>();

        // don't update hit once session over
        if (over) return;
        if (m.contains("hit")) hit = m["hit"].get<std::string>();
        determine_episode_over();
    }

    // 非遥测事件:sim_client.hpp::next_telemetry 不再丢弃,经此汇入 handler 状态。
    // 与 fork on_missed_checkpoint/on_DQ 一致,先置标志,由下一帧 on_telemetry 末尾判终止;
    // 若调用方在事件后立即调用 determine_episode_over 同样生效。
    void on_non_telemetry(const nlohmann::json& m) {
        const std::string mt = m.value("msg_type", std::string());
        if (mt == "missed_checkpoint") missed_checkpoint = true;
        else if (mt == "DQ") dq = true;
        else if (mt == "aborted") { aborted = true; over = true; }
    }

    // fork determine_episode_over(含出生宽限只挡 cte,不吞 hit/missed_checkpoint/DQ)
    void determine_episode_over() {
        const double cte_abs = std::fabs(cte);
        const bool in_spawn_grace = steps_since_reset < 5 && cte_abs <= 2.0 * max_cte;
        if (cte_abs > max_cte && !in_spawn_grace) over = true;
        else if (hit != "none") over = true;
        else if (missed_checkpoint) over = true;
        else if (dq) over = true;
        if (flipped) over = true;
        if (stuck_time > stuck_thresh) over = true;
        if (aborted) over = true;
    }

    // fork observe() 的状态向量(float32 截断前用 double 算,与 numpy 一致)。
    // obs_inflight 时追加 [a_{k-1}, a_{k-2}](最新在前,record_action 维护),
    // 与训练侧 ActionDelayWrapper._augment 顺序逐位一致。
    std::vector<float> obs_vector() const {
        std::vector<float> v = {static_cast<float>(cte / 2.0),
                                static_cast<float>(speed / 10.0),
                                static_cast<float>(forward_vel / 10.0),
                                static_cast<float>(yaw / 180.0),
                                static_cast<float>(gyro_z / 90.0),
                                static_cast<float>(static_cast<double>(active_node) /
                                                    std::max(total_nodes, 1)),
                                0.0f,
                                0.0f};
        if (has_speed_target) {
            v.push_back(static_cast<float>(speed_target / 10.0));
        }
        if (obs_inflight) {
            v.push_back(inflight[0]);
            v.push_back(inflight[1]);
            v.push_back(inflight[2]);
            v.push_back(inflight[3]);
        }
        return v;
    }

    // 记录策略刚发出的动作 a_k:滑动后 inflight = [a_k, a_{k-1}],
    // 使下一次 obs_vector() 返回含 [a_k, a_{k-1}] 的 12 维观测
    // (镜像 wrapper:step(a_k) 内 append 后 _augment 取 [recent[-1], recent[-2]])。
    void record_action(float steer, float throttle) {
        inflight[2] = inflight[0];
        inflight[3] = inflight[1];
        inflight[0] = steer;
        inflight[1] = throttle;
    }

    // fork calc_reward(crash_penalty=0 的 rl_eval 口径)
    double calc_reward(bool done) const {
        if (done) return -1.0;
        if (cte > max_cte) return -1.0;
        if (hit != "none") return -2.0;
        if (forward_vel > 0.0) return (1.0 - std::fabs(cte) / max_cte) * forward_vel;
        return forward_vel;
    }

    // fork _clear_episode_state(reset 后调用)
    void clear_episode() {
        steps_since_reset = 0;
        hit = "none";
        cte = speed = forward_vel = 0.0;
        x = y = z = 0.0;
        gyro_x = gyro_y = gyro_z = 0.0;
        vel_x = vel_y = vel_z = 0.0;
        roll = pitch = yaw = 0.0;
        over = false;
        missed_checkpoint = false;
        dq = false;
        aborted = false;
        collision_impulse = 0.0;
        flipped = false;
        stuck_time = 0.0;
        lap = 0;
        frame_id = 0;
        active_node = 0;
        total_nodes = 1;
        // INFLIGHT: 新局清零在飞历史;目标速度参数跨局保持
        inflight[0] = inflight[1] = inflight[2] = inflight[3] = 0.0f;
    }
};

}  // namespace dk
