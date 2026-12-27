// DonkeySim C++ 推理客户端:量化异步控制协议,五道验证闸。
//   dkcpp gate1  --port 9301 --ctl-step 20           骨架探针
//   dkcpp gate2  --jsonl outputs/cpp_replay.jsonl --onnx m.onnx   一致性回放
//   dkcpp gate3  --port 9301 --ctl-step 10 --seconds 60 --onnx m.onnx [--policy sine]
//   dkcpp gate4  --port 9301 --onnx m.onnx --ctl-step 20 --episodes 10 --seed-base 8100 [--speed-target 1.5] [--trace <dir>]
//   dkcpp gate5  --port 9301 --onnx m.onnx --ctl-step 10 --seconds 600
#include <algorithm>
#include <array>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <deque>
#include <fstream>
#include <iostream>
#include <memory>
#include <numeric>
#include <sstream>
#include <string>
#include <thread>
#include <vector>

#ifdef __APPLE__
#include <mach/mach.h>
#endif

#include <nlohmann/json.hpp>

#include "fail_trace.hpp"
#include "obs.hpp"
#include "policy.hpp"
#include "sim_client.hpp"

using json = nlohmann::json;
using Clock = std::chrono::steady_clock;

static double now_ms() {
    return std::chrono::duration<double, std::milli>(Clock::now().time_since_epoch()).count();
}

static double percentile(std::vector<double> v, double p) {
    if (v.empty()) return 0.0;
    std::sort(v.begin(), v.end());
    size_t idx = static_cast<size_t>(std::ceil(p / 100.0 * v.size()));
    if (idx == 0) idx = 1;
    return v[std::min(idx, v.size()) - 1];
}

static double rss_mb() {
#ifdef __APPLE__
    struct task_basic_info_64 info;
    mach_msg_type_number_t sz = TASK_BASIC_INFO_64_COUNT;
    if (task_info(mach_task_self(), TASK_BASIC_INFO_64, (task_info_t)&info, &sz) == KERN_SUCCESS)
        return info.resident_size / 1048576.0;
#endif
    return -1.0;
}

static void send_control(dk::SimClient& c, double steer, double throttle, double brake) {
    char buf[160];
    std::snprintf(buf, sizeof(buf),
                  R"({"msg_type":"control","steering":"%.4f","throttle":"%.4f","brake":"%.4f"})",
                  steer, throttle, brake);
    c.send_raw(buf);
    c.send_raw("\n");
}

// 握手:等 car_loaded -> 刹车 -> car_config(含 ctl_step_ms)-> cam_config(img_enc none)。
static void handshake(dk::SimClient& c, int ctl_step_ms) {
    double deadline = now_ms() + 15000;
    bool loaded = false;
    while (now_ms() < deadline && !loaded) {
        json j = c.next_json();
        if (j.is_discarded()) continue;
        std::string mt = j.value("msg_type", "");
        if (mt == "need_car_config" || mt == "car_loaded") loaded = mt == "car_loaded";
    }
    if (!loaded) throw std::runtime_error("car_loaded not received (sim in track scene?)");

    send_control(c, 0, 0, 1.0);
    json cc = {{"msg_type", "car_config"},
               {"body_style", "car01"},
               {"body_r", "255"},
               {"body_g", "0"},
               {"body_b", "255"},
               {"car_name", "dkcpp"},
               {"rl_mode", "1"}};
    if (ctl_step_ms > 0) cc["ctl_step_ms"] = std::to_string(ctl_step_ms);
    c.send_json(cc);
    json cam = {{"msg_type", "cam_config"},
                {"fov", "150"},
                {"fish_eye_x", "0.0"},
                {"fish_eye_y", "0.0"},
                {"img_w", "160"},
                {"img_h", "120"},
                {"img_d", "3"},
                {"img_enc", "none"},
                {"offset_x", "0.0"},
                {"offset_y", "3.0"},
                {"offset_z", "0.0"},
                {"rot_x", "90.0"}};
    c.send_json(cam);
    std::this_thread::sleep_for(std::chrono::milliseconds(300));
}

static void drain(dk::SimClient& c, double seconds) {
    double until = now_ms() + seconds * 1000.0;
    c.next_json();  // 确保至少阻塞到下一帧,避免忙等
    while (now_ms() < until) {
        try {
            c.next_json();
        } catch (...) {
            break;
        }
    }
    // reset 落地窗口结束前清空可能积压的非遥测事件,防旧局 DQ/漏检查点串入新局
    c.take_non_telemetry();
}

static void send_reset(dk::SimClient& c, long seed, double lateral) {
    send_control(c, 0, 0, 1.0);
    char buf[256];
    std::snprintf(buf, sizeof(buf),
                  R"({"msg_type":"reset_car","node_min":"5","node_max":"245","lateral_offset":"%.3f","heading_noise":"8.0","seed":"%ld"})",
                  lateral, seed);
    c.send_raw(buf);
    c.send_raw("\n");
}

// fork send_reset_car 的 lateral_offset 随机化:random.Random((seed,"lat")).uniform(-1,1)
// Python MT19937 无法廉价复刻,启动时调用同目录 lat_offsets.py 预计算。
static std::vector<double> lateral_offsets(long seed_base, int n) {
    std::vector<double> out;
    std::string cmd = "python3 src/cpp_client/lat_offsets.py " + std::to_string(seed_base) +
                      " " + std::to_string(n) + " 2>/dev/null";
    FILE* f = popen(cmd.c_str(), "r");
    if (!f) return out;
    double v;
    while (fscanf(f, "%lf", &v) == 1) out.push_back(v);
    pclose(f);
    return out;
}

struct Args {
    int port = 9091;
    int ctl_step = 0;
    double seconds = 60;
    std::string onnx, jsonl, policy = "idle";
    int episodes = 10;
    long seed_base = 8100;
    int max_steps = 2500;
    bool obs_inflight = false;  // INFLIGHT 实验:观测含在飞指令
    bool has_speed_target = false;
    double speed_target = 1.5;
    bool speed_governor = false;  // SPEEDGOV:仅 gate4,模型出 steer + PI 纵向接管油门/刹车
    bool cte_guard = false;       // SPEEDGUARD:仅 gate4 且须配 --speed-governor,CTE 风险减速守卫
    double gov_kp = 1.0;
    double gov_ki = 0.5;
    double gov_dt = 0.02;
    std::string trace;  // FAILTRACE:仅 gate4,非空时每局写 <trace>/ep_<e>_seed_<seed>.jsonl
};

static Args parse_args(int argc, char** argv) {
    Args a;
    for (int i = 2; i < argc; ++i) {
        std::string k = argv[i];
        auto next = [&]() { return std::string(argv[++i]); };
        if (k == "--port") a.port = std::stoi(next());
        else if (k == "--ctl-step") a.ctl_step = std::stoi(next());
        else if (k == "--seconds") a.seconds = std::stod(next());
        else if (k == "--onnx") a.onnx = next();
        else if (k == "--jsonl") a.jsonl = next();
        else if (k == "--policy") a.policy = next();
        else if (k == "--episodes") a.episodes = std::stoi(next());
        else if (k == "--seed-base") a.seed_base = std::stol(next());
        else if (k == "--max-steps") a.max_steps = std::stoi(next());
        else if (k == "--obs-inflight") a.obs_inflight = true;
        else if (k == "--speed-target") { a.speed_target = std::stod(next()); a.has_speed_target = true; }
        else if (k == "--speed-governor") a.speed_governor = true;
        else if (k == "--cte-guard") a.cte_guard = true;
        else if (k == "--gov-kp") a.gov_kp = std::stod(next());
        else if (k == "--gov-ki") a.gov_ki = std::stod(next());
        else if (k == "--gov-dt") a.gov_dt = std::stod(next());
        else if (k == "--trace") a.trace = next();
        else throw std::runtime_error("unknown arg: " + k);
    }
    if (a.has_speed_target && a.speed_target <= 0.0)
        throw std::runtime_error("--speed-target must be > 0");
    if (a.gov_dt <= 0.0)
        throw std::runtime_error("--gov-dt must be > 0");
    return a;
}

static void setup_obs(dk::ObsState& st, const Args& a, int64_t model_obs_dim = 0) {
    if (model_obs_dim != 0) {
        st.obs_inflight = (model_obs_dim == 12 || model_obs_dim == 13);
        st.has_speed_target = (model_obs_dim == 9 || model_obs_dim == 13);
    } else {
        st.obs_inflight = a.obs_inflight;
        st.has_speed_target = a.has_speed_target;
    }
    st.speed_target = a.speed_target;
    st.clear_episode();
}

// 读取下一帧 telemetry,并把此前到达的非遥测事件按序先喂给 st,再处理当前 telemetry:
// 与 fork 接收线程的消息先后顺序一致,且保证 missed_checkpoint/DQ 不会漏进成功局统计。
static nlohmann::json next_telemetry_synced(dk::SimClient& c, dk::ObsState& st) {
    nlohmann::json t = c.next_telemetry();
    for (const auto& ev : c.take_non_telemetry()) st.on_non_telemetry(ev);
    st.on_telemetry(t);
    return t;
}

// ---------------- gate1:骨架探针 ----------------
static int gate1(const Args& a) {
    dk::SimClient c("127.0.0.1", static_cast<uint16_t>(a.port));
    handshake(c, a.ctl_step);
    std::cout << "[gate1] connected, car_loaded, car_config(ctl_step_ms=" << a.ctl_step
              << ") + cam_config(img_enc none) sent\n";

    send_reset(c, 8100, 1.0);
    drain(c, 1.2);
    dk::ObsState probe_st;
    json t0 = next_telemetry_synced(c, probe_st);
    std::cout << "[gate1] post-reset frame: cte=" << t0.value("cte", -999.0)
              << " speed=" << t0.value("speed", -1.0)
              << " pos=(" << t0.value("pos_x", 0.0) << "," << t0.value("pos_y", 0.0)
              << "," << t0.value("pos_z", 0.0) << ")\n";

    const char* need[] = {"cte", "speed", "vel_x", "gyro_z", "yaw", "activeNode",
                          "totalNodes", "frame_id", "collision_impulse", "flipped",
                          "stuck_time", "lap", "hit", "pos_x", "roll", "pitch"};
    bool missing = false;
    for (const char* k : need) {
        if (!t0.contains(k)) {
            std::cout << "[gate1] MISSING field: " << k << "\n";
            missing = true;
        }
    }
    std::cout << "[gate1] field presence: " << (missing ? "FAIL" : "all present") << "\n";

    const int N = 300;
    std::vector<double> inter, proc;
    inter.reserve(N);
    proc.reserve(N);
    long prev_fid = t0.value("frame_id", -1L);
    bool fid_ok = true;
    double arrive = now_ms();
    for (int i = 0; i < N; ++i) {
        json t = next_telemetry_synced(c, probe_st);
        double t1 = now_ms();
        inter.push_back(t1 - arrive);
        arrive = t1;
        long fid = t.value("frame_id", -1L);
        if (fid != prev_fid + 1) fid_ok = false;
        prev_fid = fid;
        send_control(c, 0, 0, 0);
        proc.push_back(now_ms() - t1);
    }
    auto report = [&](const char* name, const std::vector<double>& v) {
        double mean = std::accumulate(v.begin(), v.end(), 0.0) / v.size();
        double var = 0;
        for (double x : v) var += (x - mean) * (x - mean);
        std::cout << "[gate1] " << name << " n=" << v.size() << " mean=" << mean
                  << " std=" << std::sqrt(var / v.size()) << " p50=" << percentile(v, 50)
                  << " p95=" << percentile(v, 95) << " p99=" << percentile(v, 99) << "\n";
    };
    report("telemetry inter-arrival (ms)", inter);
    report("client proc recv->send (ms)", proc);
    std::cout << "[gate1] frame_id monotonic +1: " << (fid_ok ? "OK" : "FAIL") << "\n";
    return missing || !fid_ok ? 1 : 0;
}

// PI 纵向速度控制器:gate2(1D+--speed-governor 回放)与 gate4 共用同一公式。
struct SpeedGovernor {
    double target = 1.5;
    double kp = 1.0;
    double ki = 0.5;
    double dt = 0.02;
    static constexpr double kGuardCteThreshold = 1.2;
    static constexpr double kGuardSlope = 0.6;
    static constexpr double kGuardMinTarget = 0.8;

    bool cte_guard = false;
    double effective_target = 1.5;
    double integral = 0.0;

    void reset() { integral = 0.0; }

    std::array<double, 2> update(double forward_vel, double cte = 0.0) {
        if (cte_guard) {
            effective_target = std::min(target, std::max(kGuardMinTarget, target - kGuardSlope * std::max(0.0, std::fabs(cte) - kGuardCteThreshold)));
        } else {
            effective_target = target;
        }
        const double err = effective_target - forward_vel;
        integral = std::clamp(integral + err * dt, -2.0, 2.0);
        const double u = kp * err + ki * integral;
        if (u >= 0.0) return {std::min(1.0, u), 0.0};
        return {0.0, std::min(1.0, -u)};
    }
};

// ---------------- gate2:一致性回放 ----------------
static int gate2(const Args& a) {
    if (a.onnx.empty() || a.jsonl.empty()) throw std::runtime_error("gate2 needs --onnx and --jsonl");
    dk::Policy policy(a.onnx);
    std::ifstream in(a.jsonl);
    if (!in) throw std::runtime_error("cannot open " + a.jsonl);

    dk::ObsState st;
    setup_obs(st, a, policy.obs_dim());
    const bool use_pi_gov = a.speed_governor && policy.act_dim() == 1;
    SpeedGovernor gov;
    gov.kp = a.gov_kp;
    gov.ki = a.gov_ki;
    gov.dt = a.gov_dt;
    gov.target = st.speed_target;
    // 返回 inflight 更新后的本步 steer/throttle:pi 模式 steer 用录制侧原始 1D 输出,
    // throttle 用本侧同公式 PI 展开值(在 obs 比对之后调用,下一行 obs 才看到它)。
    auto advance_inflight = [&](const std::vector<double>& exp_act) {
        if (exp_act.empty()) throw std::runtime_error("empty recorded action");
        const float steer = static_cast<float>(exp_act[0]);
        if (use_pi_gov) {
            gov.target = st.speed_target;
            const auto tb = gov.update(st.forward_vel);
            st.record_action(steer, static_cast<float>(tb[0]));
        } else {
            const float thr = exp_act.size() > 1 ? static_cast<float>(exp_act[1]) : 0.0f;
            st.record_action(steer, thr);
        }
    };
    const int expect_dim = static_cast<int>(policy.obs_dim());
    std::cout << "[gate2] obs_dim=" << expect_dim << " action_dim=" << policy.act_dim()
              << " speed_target=" << st.speed_target
              << (use_pi_gov ? " speed_governor=on(1d steer only,pi inflight)" : "") << "\n";
    std::string line;
    long n = 0, obs_fail = 0, act_fail = 0;
    double max_obs_diff = 0, max_act_diff = 0;
    int cur_ep = -1;
    long last_frame_id = -1;
    while (std::getline(in, line)) {
        if (line.empty()) continue;
        json rec = json::parse(line, nullptr, false);
        if (rec.is_discarded() || !rec.contains("telemetry")) continue;
        if (rec.contains("ep") && rec["ep"].get<int>() != cur_ep) {
            cur_ep = rec["ep"].get<int>();
            st.clear_episode();  // 也清零在飞历史;目标速度在下一行按需覆盖
            gov.reset();         // PI 积分与每局状态同步清零
            last_frame_id = -1;
        }
        if (st.has_speed_target && rec.contains("speed_target") &&
            !rec["speed_target"].is_null()) {
            st.speed_target = rec["speed_target"].get<double>();
        }
        // 录制侧已知工件:异步模式 ep 尾部偶发同 (ep,frame_id) 重复行,其 telemetry
        // 相对该行 obs 是陈旧键(观测态已前进)——C++ 无法重建该态,跳过 obs 对比,
        // 但仍推进在飞历史(下一行 obs 期望包含本行动作)。
        long fid = rec["telemetry"].contains("frame_id") ? rec["telemetry"]["frame_id"].get<long>() : -1;
        if (fid >= 0 && fid == last_frame_id) {
            auto exp_act_skip = rec["action"].get<std::vector<double>>();
            // 重复帧跳过 obs 比对,但仍按同一规则推进在飞历史(PI 模式同步积分推进)
            advance_inflight(exp_act_skip);
            n++;
            continue;
        }
        if (fid >= 0) last_frame_id = fid;
        st.on_telemetry(rec["telemetry"]);
        auto obs = st.obs_vector();
        auto exp_obs = rec["obs"].get<std::vector<double>>();
        if (static_cast<int>(obs.size()) != expect_dim ||
            static_cast<int>(exp_obs.size()) != expect_dim) {
            std::cout << "[gate2] dim mismatch at frame " << n << ": cpp=" << obs.size()
                      << " rec=" << exp_obs.size() << " expect=" << expect_dim << "\n";
            return 1;
        }
        double d = 0;
        for (int i = 0; i < expect_dim; ++i) d = std::max(d, std::fabs(obs[i] - exp_obs[i]));
        max_obs_diff = std::max(max_obs_diff, d);
        if (d > 1e-4) {
            obs_fail++;
            if (obs_fail <= 5) {
                std::cout << "[gate2] fail#" << obs_fail << " frame=" << n
                          << " ep=" << cur_ep << " step=" << (rec.contains("step") ? rec["step"].get<int>() : -1)
                          << " diffs:";
                for (int i = 0; i < expect_dim; ++i)
                    std::cout << " d" << i << "=" << (obs[i] - exp_obs[i]);
                std::cout << "\n";
            }
        }

        auto act = policy.infer(obs);
        auto exp_act = rec["action"].get<std::vector<double>>();
        if (static_cast<int>(exp_act.size()) != policy.act_dim() ||
            static_cast<int>(act.size()) != policy.act_dim()) {
            std::cout << "[gate2] action dim mismatch at frame " << n
                      << ": cpp=" << act.size() << " rec=" << exp_act.size()
                      << " model=" << policy.act_dim() << "\n";
            return 1;
        }
        double ad = 0.0;
        for (size_t i = 0; i < act.size(); ++i)
            ad = std::max(ad, std::fabs(static_cast<double>(act[i]) - exp_act[i]));
        max_act_diff = std::max(max_act_diff, ad);
        if (ad > 1e-4) act_fail++;
        // 在飞历史记【录制侧动作】(非本侧推断):两侧共享同一历史,obs 段测纯构造
        // 一致性;动作段单独测推断数值一致性。若记推断动作,1e-4 级浮点噪声会经
        // 在飞槽反馈放大成轨迹级分叉(帧 840 起 1e-4 → 1.72 案例),门失去意义。
        // 注意必须在上面 obs 比对之后更新 PI 与 inflight,与 Python 录制循环同序。
        advance_inflight(exp_act);
        n++;
    }
    std::cout << "[gate2] frames=" << n << " max_obs_diff=" << max_obs_diff
              << " (tol 1e-4, fails=" << obs_fail << ")\n";
    std::cout << "[gate2] max_act_diff=" << max_act_diff << " (tol 1e-4, fails=" << act_fail
              << ")\n";
    bool ok = n > 0 && obs_fail == 0 && act_fail == 0;
    std::cout << "[gate2] verdict: " << (ok ? "PASS" : "FAIL") << "\n";
    return ok ? 0 : 1;
}

// ---------------- gate3:性能门 ----------------
static int gate3(const Args& a) {
    if (a.onnx.empty()) throw std::runtime_error("gate3 needs --onnx");
    dk::Policy policy(a.onnx);
    dk::SimClient c("127.0.0.1", static_cast<uint16_t>(a.port));
    handshake(c, a.ctl_step);
    std::cout << "[gate3] ctl_step_ms=" << a.ctl_step << " policy=" << a.policy
              << " (onnx infer included, action overridden)\n";
    send_reset(c, 8100, 1.0);
    drain(c, 1.2);

    dk::ObsState st;
    setup_obs(st, a, policy.obs_dim());
    std::vector<double> proc, infer, cycle;
    double arrive = now_ms(), tstart = arrive;
    long frames = 0;
    double bound = a.ctl_step > 0 ? a.ctl_step : 10.0;
    while ((now_ms() - tstart) / 1000.0 < a.seconds) {
        next_telemetry_synced(c, st);
        double t1 = now_ms();
        cycle.push_back(t1 - arrive);
        arrive = t1;
        auto obs = st.obs_vector();
        double i0 = now_ms();
        auto act = policy.infer(obs);
        (void)act;  // 空载:动作被恒0/正弦覆盖
        infer.push_back(now_ms() - i0);
        double steer = 0.0;
        if (a.policy == "sine") steer = 0.3 * std::sin(2.0 * M_PI * (t1 - tstart) / 2000.0);
        send_control(c, steer, 0.0, 0.0);
        st.record_action(static_cast<float>(steer), 0.0f);  // 在飞历史记实际发出的动作
        proc.push_back(now_ms() - t1);
        frames++;
    }
    double over = 0;
    for (double x : proc)
        if (x > bound) over++;
    std::cout << "[gate3] frames=" << frames << " seconds=" << a.seconds << "\n";
    std::cout << "[gate3] proc(recv->send incl onnx) p50=" << percentile(proc, 50)
              << " p95=" << percentile(proc, 95) << " p99=" << percentile(proc, 99)
              << " over_" << bound << "ms=" << (100.0 * over / frames) << "%\n";
    std::cout << "[gate3] onnx infer p50=" << percentile(infer, 50)
              << " p95=" << percentile(infer, 95) << "\n";
    std::cout << "[gate3] telemetry cycle mean="
              << std::accumulate(cycle.begin(), cycle.end(), 0.0) / cycle.size()
              << " p50=" << percentile(cycle, 50) << " p99=" << percentile(cycle, 99) << "\n";
    bool ok = percentile(proc, 95) < 6.0 && (100.0 * over / frames) < 2.0;
    std::cout << "[gate3] gate(p95<6ms & over<2%): " << (ok ? "PASS" : "FAIL") << "\n";
    return ok ? 0 : 1;
}

// ---------------- gate4:驾驶验收 ----------------
struct EpResult {
    double reward = 0.0;
    int steps = 0;
    double speed_sum = 0.0;
    double mean_speed = 0.0;
    double throttle_sum = 0.0;
    double mean_throttle = 0.0;
    double brake_sum = 0.0;
    double max_brake = 0.0;
    double eff_target_sum = 0.0;
    double min_eff_target = 0.0;
    double mean_eff_target = 0.0;
    double low_n = 0;
    int lap = 0;
    bool missed_checkpoint = false;
    bool dq = false;
    bool aborted = false;
    std::string reason;
    bool parked = false;
    bool crash = false;
    bool success = false;
};

static EpResult run_episode(dk::SimClient& c, dk::Policy& policy, dk::ObsState& st, long seed,
                            double lateral, int max_steps, SpeedGovernor* gov = nullptr,
                            dk::FailTraceWriter* trace = nullptr, int ep_index = 0) {
    send_reset(c, seed, lateral);
    drain(c, 1.0);
    st.clear_episode();
    if (gov != nullptr) gov->reset();
    next_telemetry_synced(c, st);
    auto obs = st.obs_vector();
    EpResult out;
    out.reason = "max_steps";
    dk::TraceGovConfig tcfg;
    tcfg.speed_governor = gov != nullptr;
    tcfg.cte_guard = gov != nullptr && gov->cte_guard;
    tcfg.target = gov != nullptr ? gov->target : st.speed_target;
    if (gov != nullptr) {
        tcfg.kp = gov->kp;
        tcfg.ki = gov->ki;
        tcfg.dt = gov->dt;
    }
    tcfg.guard_cte_threshold = SpeedGovernor::kGuardCteThreshold;
    tcfg.guard_slope = SpeedGovernor::kGuardSlope;
    tcfg.guard_min_target = SpeedGovernor::kGuardMinTarget;
    if (trace != nullptr) trace->open_episode(ep_index, seed);
    while (out.steps < max_steps) {
        auto act = policy.infer(obs);
        if (act.empty()) throw std::runtime_error("policy returned empty action");
        // 1D 无 PI 时 throttle/brake 均为 0:仅用于探针,不用于正式驾驶验收。
        double throttle = act.size() >= 2 ? static_cast<double>(act[1]) : 0.0;
        double brake = act.size() >= 3 ? static_cast<double>(act[2]) : 0.0;
        if (gov != nullptr) {
            const auto tb = gov->update(st.forward_vel, st.cte);
            throttle = tb[0];
            brake = tb[1];
            out.eff_target_sum += gov->effective_target;
            out.min_eff_target = out.steps == 0 ? gov->effective_target
                                                : std::min(out.min_eff_target, gov->effective_target);
        }
        st.record_action(act[0], static_cast<float>(throttle));  // 在飞历史记实际发出的 steer/throttle
        send_control(c, act[0], throttle, brake);
        next_telemetry_synced(c, st);
        bool done = st.over;
        double r = st.calc_reward(done);
        obs = st.obs_vector();
        out.reward += r;
        out.steps++;
        out.speed_sum += st.speed;
        out.throttle_sum += throttle;
        out.brake_sum += brake;
        out.max_brake = std::max(out.max_brake, brake);
        if (std::fabs(st.speed) < 0.2) out.low_n += 1.0;
        out.lap = std::max(out.lap, st.lap);
        if (done) {
            std::ostringstream os;
            os.setf(std::ios::fixed);
            os.precision(2);
            os << "terminated(cte=" << st.cte << " hit=" << st.hit << " flipped=" << st.flipped
               << " missed_ckpt=" << st.missed_checkpoint << " dq=" << st.dq
               << " stuck=" << st.stuck_time << " lap=" << st.lap << " pos=(" << st.x << ","
               << st.y << "," << st.z << "))";
            out.reason = os.str();
        }
        if (trace != nullptr) {
            tcfg.effective_target = gov != nullptr ? gov->effective_target : st.speed_target;
            const std::string reason_line = done ? out.reason
                : (out.steps >= max_steps ? std::string("max_steps") : std::string());
            trace->write_step(out.steps, st, static_cast<double>(act[0]), throttle, brake,
                              tcfg, reason_line);
        }
        if (done) break;
    }
    if (trace != nullptr) trace->close();
    out.missed_checkpoint = st.missed_checkpoint;
    out.dq = st.dq;
    out.aborted = st.aborted;
    out.mean_speed = out.speed_sum / std::max(out.steps, 1);
    out.mean_throttle = out.throttle_sum / std::max(out.steps, 1);
    out.mean_eff_target = out.eff_target_sum / std::max(out.steps, 1);
    if (out.steps == 0) out.min_eff_target = out.mean_eff_target;
    out.parked = out.mean_speed < 1.0;
    out.crash = out.reason.rfind("terminated", 0) == 0;
    out.success = !out.parked && !out.crash && out.steps >= max_steps;
    return out;
}

static int gate4(const Args& a) {
    if (a.onnx.empty()) throw std::runtime_error("gate4 needs --onnx");
    dk::Policy policy(a.onnx);
    dk::SimClient c("127.0.0.1", static_cast<uint16_t>(a.port));
    handshake(c, a.ctl_step);
    auto lats = lateral_offsets(a.seed_base, a.episodes);
    if (static_cast<int>(lats.size()) != a.episodes)
        throw std::runtime_error("lateral offset precompute failed");

    std::cout << "[gate4] model=" << a.onnx << " ctl_step_ms=" << a.ctl_step
              << " episodes=" << a.episodes << " seed_base=" << a.seed_base
              << " max_steps=" << a.max_steps << " obs_dim=" << policy.obs_dim()
              << " action_dim=" << policy.act_dim() << " speed_target=" << a.speed_target
              << "\n";
    dk::ObsState st;
    setup_obs(st, a, policy.obs_dim());
    SpeedGovernor gov;
    gov.target = a.speed_target;
    gov.kp = a.gov_kp;
    gov.ki = a.gov_ki;
    gov.dt = a.gov_dt;
    gov.cte_guard = a.cte_guard;
    SpeedGovernor* gov_ptr = a.speed_governor ? &gov : nullptr;
    std::cout << "[gate4] cte_guard=" << (a.cte_guard ? "on" : "off") << "\n";
    if (a.speed_governor) {
        std::cout << "[gate4] speed_governor=on kp=" << gov.kp << " ki=" << gov.ki
                  << " dt=" << gov.dt << " target=" << gov.target
                  << " cte_guard=" << (gov.cte_guard ? "on" : "off")
                  << " steer_source=act[0]\n";
    } else if (policy.act_dim() == 1) {
        std::cout << "[gate4] WARNING: 1D model without --speed-governor -> throttle=0 brake=0 "
                     "(probe only, not for driving acceptance)\n";
    }
    std::unique_ptr<dk::FailTraceWriter> trace_writer;
    if (!a.trace.empty()) {
        trace_writer = std::make_unique<dk::FailTraceWriter>(a.trace);
        std::cout << "[gate4] failtrace dir=" << a.trace << "\n";
    }
    std::vector<EpResult> eps;
    json per_ep = json::array();
    long seed = a.seed_base;
    for (int e = 0; e < a.episodes; ++e, ++seed) {
        EpResult r = run_episode(c, policy, st, seed, lats[e], a.max_steps, gov_ptr,
                                 trace_writer.get(), e);
        per_ep.push_back({
            {"ep", e}, {"seed", seed}, {"reward", r.reward}, {"steps", r.steps},
            {"speed_sum", r.speed_sum}, {"mean_speed", r.mean_speed},
            {"mean_throttle", r.mean_throttle},
            {"brake_sum", r.brake_sum}, {"mean_brake", r.brake_sum / std::max(r.steps, 1)},
            {"max_brake", r.max_brake},
            {"cte_guard", a.cte_guard},
            {"mean_effective_target", r.mean_eff_target},
            {"min_effective_target", r.min_eff_target},
            {"lowspeed_frac", r.low_n / std::max(r.steps, 1)},
            {"lap", r.lap}, {"missed_checkpoint", r.missed_checkpoint},
            {"dq", r.dq}, {"aborted", r.aborted},
            {"parked", r.parked}, {"crash", r.crash},
            {"success", r.success}, {"reason", r.reason}
        });
        eps.push_back(r);
        std::cout << "[gate4] ep" << e << " seed=" << seed << " reward=" << r.reward
                  << " steps=" << r.steps << " mean_speed=" << r.mean_speed
                  << " mean_throttle=" << r.mean_throttle
                  << " mean_brake=" << (r.brake_sum / std::max(r.steps, 1))
                  << " max_brake=" << r.max_brake
                  << " mean_eff_target=" << r.mean_eff_target
                  << " min_eff_target=" << r.min_eff_target << " lap=" << r.lap
                  << (r.parked ? " PARKED" : "") << " -> " << r.reason << "\n";
    }
    const size_t n = eps.size();
    size_t valid_n = 0, crash_n = 0, parked_n = 0, success_n = 0, crash_valid = 0;
    long laps_all = 0, laps_valid = 0;
    double sum_ms_all = 0, sum_ms_valid = 0, sum_r_valid = 0, sum_steps_valid = 0;
    double sum_eff_target_all = 0;
    for (const auto& e : eps) {
        sum_ms_all += e.mean_speed;
        sum_eff_target_all += e.mean_eff_target;
        laps_all += e.lap;
        if (e.parked) parked_n++;
        else {
            valid_n++;
            sum_ms_valid += e.mean_speed;
            sum_r_valid += e.reward;
            sum_steps_valid += e.steps;
            laps_valid += e.lap;
            if (e.crash) crash_valid++;
        }
        if (e.crash) crash_n++;
        if (e.success) success_n++;
    }
    const double dn = static_cast<double>(std::max<size_t>(n, 1));
    const double dv = static_cast<double>(std::max<size_t>(valid_n, 1));
    const double success_all = success_n / dn;
    const double crash_all = crash_n / dn;
    const double parked_all = parked_n / dn;
    const double mean_speed_all = sum_ms_all / dn;
    const double mean_speed_valid = sum_ms_valid / dv;
    const bool target_15_gate = st.has_speed_target && st.speed_target == 1.5;
    json gate_pass = nullptr;
    if (target_15_gate) {
        gate_pass = (success_all >= 0.80 && crash_all <= 0.20 &&
                     mean_speed_all >= 1.35 && mean_speed_all <= 1.65);
    }

    std::cout << "[gate4] valid " << valid_n << "/" << n
              << " avg_reward=" << sum_r_valid / dv
              << " avg_steps=" << sum_steps_valid / dv
              << " mean_speed_valid=" << mean_speed_valid
              << " mean_speed_all=" << mean_speed_all
              << " cte_guard=" << (a.cte_guard ? "on" : "off")
              << " mean_effective_target_all=" << (sum_eff_target_all / dn)
              << " success_all=" << success_all << " crash_all=" << crash_all
              << " parked_all=" << parked_all << " laps=" << laps_all << "\n";
    json summary = {
        {"n", n}, {"valid_episodes", valid_n},
        {"success_all", success_all}, {"crash_all", crash_all}, {"parked_all", parked_all},
        {"success_rate", success_all}, {"crash_rate_all", crash_all}, {"parked_rate", parked_all},
        {"success_n", success_n}, {"crash_n", crash_n}, {"parked_n", parked_n},
        {"crash_valid", crash_valid}, {"crash_rate_valid", crash_valid / dv},
        {"mean_speed_all", mean_speed_all}, {"mean_speed_valid", mean_speed_valid},
        {"avg_reward_valid", sum_r_valid / dv}, {"avg_steps_valid", sum_steps_valid / dv},
        {"laps", laps_all}, {"laps_valid", laps_valid},
        {"model", a.onnx}, {"has_speed_target", st.has_speed_target},
        {"speed_metric", "speed_magnitude"},
        {"speed_target", st.has_speed_target ? json(st.speed_target) : json(nullptr)},
        {"obs_dim", policy.obs_dim()}, {"action_dim", policy.act_dim()},
        {"ctl_step_ms", a.ctl_step},
        {"seed_base", a.seed_base}, {"max_steps", a.max_steps},
        {"park_epsilon", 1.0}, {"gate_pass", gate_pass},
        {"speed_governor", a.speed_governor},
        {"cte_guard", a.cte_guard},
        {"mean_effective_target_all", sum_eff_target_all / dn},
        {"kp", a.gov_kp}, {"ki", a.gov_ki}, {"dt", a.gov_dt},
        {"per_episode", per_ep},
    };
    std::cout << "GATE4_JSON " << summary.dump() << "\n";
    return 0;
}

// ---------------- gate5:浸泡 ----------------
static int gate5(const Args& a) {
    if (a.onnx.empty()) throw std::runtime_error("gate5 needs --onnx");
    dk::Policy policy(a.onnx);
    dk::SimClient c("127.0.0.1", static_cast<uint16_t>(a.port));
    handshake(c, a.ctl_step);
    auto lats = lateral_offsets(a.seed_base, 64);
    std::cout << "[gate5] soak ctl_step_ms=" << a.ctl_step << " seconds=" << a.seconds
              << " rss0=" << rss_mb() << "MB\n";
    dk::ObsState st;
    setup_obs(st, a, policy.obs_dim());
    long ep = 0, resets = 0;
    double t0 = now_ms(), last_report = t0;
    long frames = 0;
    try {
        while ((now_ms() - t0) / 1000.0 < a.seconds) {
            long seed = a.seed_base + (ep % 64);
            EpResult r = run_episode(c, policy, st, seed, lats[ep % 64], a.max_steps);
            ep++;
            resets++;
            frames += r.steps;
            if (now_ms() - last_report >= 30000) {
                std::cout << "[gate5] t=" << (now_ms() - t0) / 1000.0 << "s frames=" << frames
                          << " resets=" << resets << " rss=" << rss_mb() << "MB\n";
                last_report = now_ms();
            }
        }
    } catch (const std::exception& e) {
        std::cout << "[gate5] DISCONNECT after " << (now_ms() - t0) / 1000.0 << "s: " << e.what()
                  << "\n";
        return 1;
    }
    std::cout << "[gate5] done t=" << (now_ms() - t0) / 1000.0 << "s frames=" << frames
              << " resets=" << resets << " rss=" << rss_mb() << "MB\n";
    return 0;
}

int main(int argc, char** argv) {
    if (argc < 2) {
        std::cerr << "usage: dkcpp gate1|gate2|gate3|gate4|gate5 [opts]\n";
        return 2;
    }
    try {
        std::string mode = argv[1];
        Args a = parse_args(argc, argv);
        if (a.cte_guard) {
            if (mode != "gate4")
                throw std::runtime_error("--cte-guard is only effective for gate4");
            if (!a.speed_governor)
                throw std::runtime_error("--cte-guard requires --speed-governor");
        }
        if (!a.trace.empty() && mode != "gate4")
            throw std::runtime_error("--trace is only effective for gate4");
        if (mode == "gate1") return gate1(a);
        if (mode == "gate2") return gate2(a);
        if (mode == "gate3") return gate3(a);
        if (mode == "gate4") return gate4(a);
        if (mode == "gate5") return gate5(a);
        std::cerr << "unknown mode: " << mode << "\n";
        return 2;
    } catch (const std::exception& e) {
        std::cerr << "[dkcpp] ERROR: " << e.what() << "\n";
        return 1;
    }
}
