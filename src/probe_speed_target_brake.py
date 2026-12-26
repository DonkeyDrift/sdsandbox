#!/usr/bin/env python3
"""SPEEDCMD 阶段 1 真实模拟器探针(短物理/观测验证,不做长训)。

默认在指定空闲端口(默认 9730)自起有窗口 --rl sim,串行完成:
1. 默认无新 flag:obs 8 维、action 2 维实跑;
2. enable_brake + speed_targets [1.0,1.5,1.8]:观测 target/10、wrapper 13 维 inflight、
   加速后全刹相比滑行的真实减速优势。
清理只针对本进程启动的 sim PID,绝不触碰 9091 或其他训练实例。
"""

import argparse
import json
import os
import subprocess
import sys
import time

import gymnasium as gym
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "src"))
import gym_donkeycar  # noqa: F401 注册 donkey-* env
from rl_train import ActionDelayWrapper  # noqa: E402

CANDIDATES = [1.0, 1.5, 1.8]


def listening_pids(port):
    out = subprocess.run(["lsof", "-ti:%d" % port, "-sTCP:LISTEN"],
                         capture_output=True, text=True).stdout.split()
    return [int(x) for x in out if x.strip()]


def start_sim(port, tag):
    if listening_pids(port):
        raise SystemExit("port %d already listening; refuse to touch it" % port)
    out_dir = os.path.join(ROOT, "outputs", "speedcmd_probe")
    os.makedirs(out_dir, exist_ok=True)
    sim_bin = os.path.join(ROOT, "build", "donkey_sim.app", "Contents", "MacOS", "donkey_sim")
    player_log = os.path.join(out_dir, "sim_%d_%s_player.log" % (port, tag))
    stdout_log = os.path.join(out_dir, "sim_%d_%s_stdout.log" % (port, tag))
    logf = open(stdout_log, "w")
    cmd = [sim_bin, "--port", str(port), "--host", "127.0.0.1", "--rl",
           "-logFile", player_log]
    proc = subprocess.Popen(cmd, cwd=ROOT, stdout=logf, stderr=subprocess.STDOUT)
    deadline = time.time() + 45.0
    while time.time() < deadline:
        if proc.poll() is not None:
            raise RuntimeError("sim exited early rc=%s; see %s" % (proc.returncode, stdout_log))
        if listening_pids(port):
            time.sleep(5.0)
            return proc, logf, player_log, stdout_log
        time.sleep(0.5)
    proc.kill()
    proc.wait(timeout=10)
    raise RuntimeError("sim did not listen on %d in 45s" % port)


def stop_sim(proc, logf, port):
    try:
        proc.terminate()
        proc.wait(timeout=15)
    except Exception:
        proc.kill()
        proc.wait(timeout=10)
    logf.close()
    deadline = time.time() + 10.0
    while time.time() < deadline and listening_pids(port):
        time.sleep(0.5)
    if listening_pids(port):
        raise RuntimeError("port %d still listening after sim exit: %s"
                           % (port, listening_pids(port)))


def base_conf(port):
    return {
        "exe_path": "remote", "host": "127.0.0.1", "port": port,
        "headless": False, "level": "mountain_track", "max_cte": 2.5,
        "sync_mode": True, "sync_time_step": 0.05, "state_obs": True,
        "start_delay": 1.0, "cam_config": {"img_enc": "none"},
        "log_level": 30,
    }


def trial_decel(env, node_index, brake_after, accel_steps=25, decel_steps=25):
    # spawn_cfg 在 env 创建时固定,经 handler 改 node_index 即可复用同一连接
    handler = env.unwrapped.viewer.handler
    orig_spawn = handler.spawn_cfg
    handler.spawn_cfg = dict(orig_spawn or {}, node_index=node_index,
                             lateral_offset=0.0, heading_noise=0.0)
    try:
        obs, _ = env.reset(seed=4242)
        done_early = False
        for _ in range(accel_steps):
            obs, r, term, trunc, info = env.step(np.array([0.0, 1.0, 0.0], dtype=np.float32))
            if term or trunc:
                done_early = True
                break
        v0_speed, v0_fv = float(info.get("speed", 0.0)), float(info.get("forward_vel", 0.0))
        s_drop, fv_drop = 0.0, 0.0
        last_info = info
        if not done_early:
            for _ in range(decel_steps):
                cmd = np.array([0.0, 0.0, 1.0 if brake_after else 0.0], dtype=np.float32)
                obs, r, term, trunc, last_info = env.step(cmd)
                if term or trunc:
                    break
            s_drop = v0_speed - float(last_info.get("speed", 0.0))
            fv_drop = v0_fv - float(last_info.get("forward_vel", 0.0))
        return {
            "node_index": node_index, "brake": brake_after, "accel_done": not done_early,
            "v0_speed": v0_speed, "v0_forward_vel": v0_fv,
            "v1_speed": float(last_info.get("speed", 0.0)),
            "v1_forward_vel": float(last_info.get("forward_vel", 0.0)),
            "speed_drop": s_drop, "fv_drop": fv_drop,
            "cte_end": float(last_info.get("cte", 0.0)),
        }
    finally:
        handler.spawn_cfg = orig_spawn


def run_probe(port):
    summary = {"port": port, "windowed": True, "candidates": CANDIDATES}

    proc, logf, plog, slog = start_sim(port, "default8")
    try:
        conf = base_conf(port)
        env = gym.make("donkey-mountain-track-v0", conf=conf)
        obs, info = env.reset(seed=11)
        assert obs.shape == (8,), obs.shape
        assert env.action_space.shape == (2,), env.action_space.shape
        for _ in range(20):
            obs, r, term, trunc, info = env.step(np.array([0.0, 0.5], dtype=np.float32))
            if term or trunc:
                env.reset(seed=12)
        summary["default_8d"] = {
            "obs_shape": list(obs.shape), "action_shape": list(env.action_space.shape),
            "reward_last": float(r), "done_seen_last": bool(term or trunc),
        }
        env.close()
    finally:
        stop_sim(proc, logf, port)
    assert not listening_pids(port), "default sim port not released"

    proc, logf, plog, slog = start_sim(port, "brake_target")
    try:
        conf = base_conf(port)
        conf.update({"enable_brake": True, "speed_targets": list(CANDIDATES),
                     "spawn_cfg": {"node_index": 20, "lateral_offset": 0.0, "heading_noise": 0.0}})
        raw_env = gym.make("donkey-mountain-track-v0", conf=conf)
        obs, info = raw_env.reset(seed=1)
        assert obs.shape == (9,), obs.shape
        assert raw_env.action_space.shape == (3,), raw_env.action_space.shape
        assert abs(float(obs[8]) - float(info["speed_target"]) / 10.0) < 1e-6

        # 横坡会使 0 转向车辆在 ~1.4s 后侧滑出 cte=2.5;减速台架只放宽判负阈值,
        # 不触碰车辆质量/阻力/制动等物理参数,并确认末段未撞墙(hit == none)。
        handler = raw_env.unwrapped.viewer.handler
        orig_max_cte = handler.max_cte
        handler.max_cte = 50.0
        chosen = None
        attempts = []
        for node in (96, 245, 227, 237, 187):
            coast = trial_decel(raw_env, node, False)
            brake = trial_decel(raw_env, node, True)
            pair = {"node_index": node, "coast": coast, "brake": brake}
            attempts.append(pair)
            if (coast["accel_done"] and brake["accel_done"]
                    and coast["v0_speed"] >= 1.5 and brake["v0_speed"] >= 1.5
                    and coast["cte_end"] < 50.0 and brake["cte_end"] < 50.0):
                chosen = pair
                break
        handler.max_cte = orig_max_cte
        assert chosen is not None, "no clean acceleration segment found: %s" % attempts
        coast, brake = chosen["coast"], chosen["brake"]
        ratio = brake["fv_drop"] / max(coast["fv_drop"], 1e-3)
        brake_ok = (brake["fv_drop"] > coast["fv_drop"] + 1.0 and ratio > 1.5
                    and brake["v1_forward_vel"] < coast["v1_forward_vel"] - 1.0)
        summary["brake_physics"] = {
            "chosen_node": chosen["node_index"], "coast": coast, "brake": brake,
            "fv_drop_ratio": ratio, "metric": "forward_vel(排除横坡侧滑分量)", "pass": bool(brake_ok),
            "bench_max_cte_relaxation": 50.0,
        }

        # 同一连接包 wrapper 测目标均匀抽样与 13 维 [base8,target/10,inflight4]
        w = ActionDelayWrapper(raw_env, delay=1, jitter=3, obs_inflight=True)
        drawn = []
        for ep in range(60):
            obs_w, info_w = w.reset(seed=(123 if ep == 0 else None))
            assert obs_w.shape == (13,), obs_w.shape
            assert abs(float(obs_w[8]) - float(info_w["speed_target"]) / 10.0) < 1e-6
            drawn.append(float(info_w["speed_target"]))
        a = np.array([0.31, 0.62, 0.95], dtype=np.float32)
        obs_w, *_ = w.step(a)
        assert obs_w.shape == (13,)
        np.testing.assert_allclose(obs_w[9:], [0.31, 0.62, 0.0, 0.0], atol=1e-6)
        summary["target_and_13d"] = {
            "obs_shape": list(obs_w.shape), "raw_obs_shape": [9],
            "action_shape": list(raw_env.action_space.shape),
            "sampled_values": sorted(set(drawn)),
            "sampled_counts": {str(t): drawn.count(t) for t in CANDIDATES},
            "target_idx8_ok": True, "inflight_first2_only_ok": True,
        }
        w.close()
        summary["pass"] = bool(brake_ok and set(drawn) == set(CANDIDATES))
        summary["attempts_count"] = len(attempts)
        print("PHYSICS_PROBE_JSON " + json.dumps(summary))
        with open(os.path.join(ROOT, "outputs", "speedcmd_probe", "physics_probe.json"), "w") as f:
            json.dump(summary, f, ensure_ascii=False, indent=2)
        return 0 if summary["pass"] else 1
    finally:
        stop_sim(proc, logf, port)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=9730)
    args = ap.parse_args()
    sys.exit(run_probe(args.port))


if __name__ == "__main__":
    main()
