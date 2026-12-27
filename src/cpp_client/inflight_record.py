#!/usr/bin/env python3
"""INFLIGHT 一致性门录制:fork 控制器(ctl_step_ms=20)驾驶,逐步落盘
原始遥测 JSON + 12/13 维策略视角 obs(8 状态 + 可选 target/10 + 在飞
[a_{k-1}.steer/thr, a_{k-2}.steer/thr]) + 2/3D 动作 + speed_target 到 jsonl,
供 C++ dkcpp gate2 离线回放对齐。--speed-target/--enable-brake 支持 SPEEDCMD。

在飞历史维护镜像训练侧:用 rl_train.inflight_pair(recent)——与
ActionDelayWrapper._augment 同一函数,顺序 [最新, 次新]。

--unit 模式(不起 sim):用 mock env 构造 ActionDelayWrapper(obs_inflight=True),
同一动作序列分别走 (a) wrapper._augment (b) 本脚本的 recent+inflight_pair 路径,
断言 12 维观测逐位一致;不过则退出码 1。先跑 --unit 再放量录制。

--steer-governor(STEERGOV,别名 --speed-governor):模型为 1D steer(obs 13D,需 --speed-target),
录制循环用共享 SpeedGovernor(kp=1,ki=0.5,dt=0.02,reset 清积分)按最近 info 的
forward_vel/speed_target 展开 [steer,throttle,brake] 后 take_action(自动开启 enable_brake)。
jsonl 的 action 仍存模型原始 1D 输出(供 ONNX 全维 steer 对比),obs inflight 存实际发出的
展开后 steer/throttle。C++ 侧配 dkcpp gate2 ... --speed-governor 回放。

用法(需先有 sim 在跑):
  python3 src/cpp_client/inflight_record.py --port 9621 \
      --model outputs/rl_export/inflight_gate_model.zip \
      --out outputs/inflight_replay.jsonl --steps 600 --seed 8100 --episodes 2
"""

import argparse
import copy
import json
import os
import sys

import numpy as np

sys.path.insert(0, "/Users/hwp/Dev/DKC/GymDonkeyCar")
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, "src")

from rl_train import inflight_pair  # noqa: E402
from speed_governor import SpeedGovernor  # noqa: E402

SPAWN = {"node_min": 5, "node_max": 245, "lateral_offset": 1.0, "heading_noise": 8.0}


def unit_check():
    """mock env 驱动 wrapper,对比 wrapper._augment 与录制路径的 recent 维护。"""
    import gymnasium as gym

    from rl_train import ActionDelayWrapper

    class MockEnv(gym.Env):
        metadata = {"render_modes": []}

        def __init__(self, base_obs=8, act_dim=2):
            self.observation_space = gym.spaces.Box(-np.inf, np.inf, (base_obs,), dtype=np.float32)
            self.action_space = gym.spaces.Box(-1.0, 1.0, (act_dim,), dtype=np.float32)
            self.t = 0

        def reset(self, *, seed=None, options=None):
            self.t = 0
            return np.full(self.observation_space.shape[0], self.t, dtype=np.float32), {}

        def step(self, action):
            self.t += 1
            return np.full(self.observation_space.shape[0], self.t, dtype=np.float32), 0.0, False, False, {}

    rng = np.random.default_rng(0)

    def run_case(delay, jitter, base_obs=8, act_dim=2):
        wrapped = ActionDelayWrapper(MockEnv(base_obs, act_dim), delay=delay, jitter=jitter,
                                     obs_inflight=True)
        buf = [None] * delay
        maxlen = max(delay + (jitter or 0), 2)
        obs_w, _ = wrapped.reset()
        wrapper_obs = [np.asarray(obs_w, dtype=np.float32).copy()]
        rec_obs = [np.concatenate([np.full(base_obs, 0, np.float32),
                                   *inflight_pair(buf)]).astype(np.float32)]
        for _ in range(12):
            action = rng.uniform(-1, 1, size=act_dim).astype(np.float32)
            buf.append(np.asarray(action, dtype=np.float32).copy())
            if len(buf) > maxlen:
                del buf[0]
            obs, *_ = wrapped.step(action)
            wrapper_obs.append(np.asarray(obs, dtype=np.float32).copy())
            rec_obs.append(np.concatenate([np.zeros(base_obs, np.float32),
                                           *inflight_pair(buf)]).astype(np.float32))

        for i, (w, r) in enumerate(zip(wrapper_obs, rec_obs)):
            if not np.array_equal(w[base_obs:], r[base_obs:]):
                print("[unit] FAIL delay=%d jitter=%d frame %d wrapper=%s rec=%s"
                      % (delay, jitter, i, w[base_obs:], r[base_obs:]))
                return False
        assert wrapper_obs[0].shape == (base_obs + 4,)
        print("[unit] PASS base=%d act=%d delay=%d jitter=%d frames=%d obs=%d"
              % (base_obs, act_dim, delay, jitter, len(wrapper_obs), wrapper_obs[0].shape[0]))
        return True

    ok = True
    for args in [(1, 3, 8, 2), (1, 0, 8, 2), (2, 0, 8, 2), (1, 1, 8, 2),
                 (1, 3, 9, 3), (0, 0, 9, 3)]:
        ok = run_case(*args) and ok
    return 0 if ok else 1


def validate_record_args(args):
    if getattr(args, "steer_governor", False):
        if args.speed_target is None or args.speed_target <= 0:
            raise ValueError("--steer-governor 录制需要正数 --speed-target(模型为 13D obs)")


def record(args):
    validate_record_args(args)
    from gym_donkeycar.envs.donkey_sim import DonkeyUnitySimContoller
    from stable_baselines3 import PPO

    conf = {
        "exe_path": args.sim_path,
        "host": "127.0.0.1",
        "port": args.port,
        "level": "mountain_track",
        "max_cte": 2.5,
        "sync_mode": False,
        "state_obs": True,
        "spawn_cfg": dict(SPAWN),
        "start_delay": 3.0,
        "sim_args": ["--rl"],
        "ctl_step_ms": 20,
        "cam_resolution": (120, 160, 3),
        "log_level": 20,
        "headless": False,  # 录制一致性门有窗即可(遮挡不影响遥测)
        # 注意:obs_inflight 不进 conf——增强在录制循环侧(策略视角),
        # 与训练侧 ActionDelayWrapper 同构;fork 层只负责 base8(+target/10)。
    }
    if args.enable_brake or getattr(args, "steer_governor", False):
        # 1D+PI 需要把 PI brake 第三维真正发到 sim;模型本身仍只输出 1D steer
        conf["enable_brake"] = True
    if args.speed_target is not None:
        conf["speed_target"] = args.speed_target
    ctl = DonkeyUnitySimContoller(conf=conf)
    handler = ctl.handler
    ctl.wait_until_loaded()

    stash = {}
    orig = handler.fns["telemetry"]

    def wrapped(message):
        orig(message)
        stash[handler.steps_since_reset] = copy.deepcopy(message)

    handler.fns["telemetry"] = wrapped

    model = PPO.load(args.model, device="cpu")
    expected_obs = (9 if args.speed_target is not None else 8) + 4
    if model.observation_space.shape != (expected_obs,):
        raise SystemExit("record model obs %s != expected %d" % (model.observation_space.shape, expected_obs))
    steer_gov = getattr(args, "steer_governor", False)
    expected_act = 1 if steer_gov else (3 if args.enable_brake else 2)
    if model.action_space.shape != (expected_act,):
        raise SystemExit("record model act %s != expected %d(steer-governor=%s enable-brake=%s)"
                         % (model.action_space.shape, expected_act, steer_gov, args.enable_brake))
    gov = SpeedGovernor(args.speed_target, kp=1.0, ki=0.5, dt=0.02) if steer_gov else None
    if gov is not None:
        print("[record] steer-governor 开启:模型只出 1D steer,kp=%.4g ki=%.4g dt=%.4g target=%.4g"
              % (gov.kp, gov.ki, gov.dt, gov.target))

    out = open(args.out, "w")
    recorded = 0

    def emit(obs_pol, action, frame, ep, step, target):
        nonlocal recorded
        rec = {
            "ep": int(ep),
            "telemetry": stash[frame],
            "obs": np.asarray(obs_pol, dtype=np.float64).tolist(),
            "action": np.asarray(action, dtype=np.float64).tolist(),
            "speed_target": (float(target) if target is not None else None),
            "frame": int(frame),
            "step": int(step),
        }
        out.write(json.dumps(rec) + "\n")
        recorded += 1

    for ep in range(args.episodes):
        seed = args.seed + ep
        handler.reset(seed=seed)
        if gov is not None:
            gov.reset()
        obs_b, _, _, info = handler.observe()
        frame_key = handler.steps_since_reset  # observe 后立刻捕获(predict 期间会前进)
        assert frame_key == 1
        recent = []  # 旧→新,只留最近 2 个
        obs_pol = np.concatenate([np.asarray(obs_b, dtype=np.float32),
                                  *inflight_pair(recent)]).astype(np.float32)
        action, _ = model.predict(obs_pol, deterministic=True)
        emit(obs_pol, action, frame_key, ep, 0, info.get("speed_target"))

        step = 0
        done = False
        while step < args.steps and not done:
            if gov is not None:
                fv, tgt = info.get("forward_vel"), info.get("speed_target")
                if fv is None or tgt is None:
                    raise RuntimeError("steer-governor 需要 info['forward_vel'] 与 info['speed_target']")
                # 用产生当前模型输入的最近 info 展开 3D;inflight 记这条实际发出的 3D 命令
                send_action = gov.update(fv, float(action[0]), target=tgt)
            else:
                send_action = action
            recent.append(np.asarray(send_action, dtype=np.float32).copy())
            del recent[:-2]  # maxlen=2
            ctl.take_action(send_action)
            obs_b, _, done, info = handler.observe()
            step += 1
            frame_key = handler.steps_since_reset  # TOCTOU 修复:predict 前捕获帧号
            assert frame_key == step + 1
            obs_pol = np.concatenate([np.asarray(obs_b, dtype=np.float32),
                                      *inflight_pair(recent)]).astype(np.float32)
            action, _ = model.predict(obs_pol, deterministic=True)
            emit(obs_pol, action, frame_key, ep, step, info.get("speed_target"))
        print("[record] ep%d done=%s steps=%d" % (ep, done, step))

    out.close()
    print("[record] frames=%d -> %s" % (recorded, args.out))
    ctl.quit()
    return 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--unit", action="store_true", help="离线 wrapper 等价单测(不起 sim)")
    ap.add_argument("--port", type=int, default=9621)
    ap.add_argument("--sim-path", default="build/donkey_sim.app/Contents/MacOS/donkey_sim")
    ap.add_argument("--model", required=False)
    ap.add_argument("--out", default="outputs/inflight_replay.jsonl")
    ap.add_argument("--steps", type=int, default=600)
    ap.add_argument("--episodes", type=int, default=2)
    ap.add_argument("--seed", type=int, default=8100)
    ap.add_argument("--speed-target", type=float, default=None,
                    help="固定目标速度(写入 conf 与 jsonl speed_target,模型需对应 9+4=13 维)")
    ap.add_argument("--enable-brake", action="store_true", default=False,
                    help="模型为 3D [steer,throttle,brake] 且环境开启 enable_brake")
    ap.add_argument("--steer-governor", "--speed-governor", dest="steer_governor",
                    action="store_true", default=False,
                    help="1D steer 模型 + dt=0.02 PI 纵向展开(隐含 enable_brake,需 --speed-target;jsonl action 仍为 1D)")
    args = ap.parse_args()

    if args.unit:
        sys.exit(unit_check())
    if args.speed_target is not None and args.speed_target <= 0:
        ap.error("--speed-target must be > 0")
    try:
        validate_record_args(args)
    except ValueError as exc:
        ap.error(str(exc))
    if not args.model:
        ap.error("--model required (unless --unit)")
    sys.exit(record(args))


if __name__ == "__main__":
    main()
