#!/usr/bin/env python3
"""RL 训练入口:PPO/SAC + sdsandbox DonkeySim 新协议(同步步进/状态量观测/随机出生)。

每个 worker 起一个独立 sim 实例(--rl 模式),端口 port_base+rank:
  python3 src/rl_train.py                       # 默认:PPO、2 env、同步步进、状态量观测
  python3 src/rl_train.py --envs 4 --steps 500000
  python3 src/rl_train.py --resume outputs/rl_ppo.zip --steps 500000   # 断点续训(曲线还在涨就接着训)
  python3 src/rl_train.py --algo sac --envs 1 --steps 100000           # 平台期后换样本效率更高的 SAC
  python3 src/rl_train.py --vision --envs 1     # 图像观测(CNN),sim 需出窗口渲染
"""

import argparse
import glob
import os
import types

import numpy as np
import torch as th
import torch.nn.functional as F
import gymnasium as gym
import gym_donkeycar  # noqa: F401 注册 donkey-* env
from gymnasium import spaces
from stable_baselines3 import PPO, SAC
from stable_baselines3.common.callbacks import BaseCallback, CallbackList, CheckpointCallback, EvalCallback
from stable_baselines3.common.utils import explained_variance, FloatSchedule
from stable_baselines3.common.vec_env import SubprocVecEnv, VecMonitor

try:
    from speed_governor import SpeedGovernor
except ImportError:
    from .speed_governor import SpeedGovernor

SPAWN_DEFAULT = {
    "node_min": 5,
    "node_max": 245,
    "lateral_offset": 1.0,
    "heading_noise": 8.0,
}


def parse_args():
    parser = argparse.ArgumentParser(description="RL training against sdsandbox DonkeySim")
    parser.add_argument("--algo", choices=["ppo", "sac"], default="ppo", help="PPO(默认,适合多env) / SAC(平台期精修,样本效率高)")
    parser.add_argument("--run-name", default="run", help="运行实例名:best/ckpt 目录按名隔离(并行多训练必须不同名)")
    parser.add_argument("--resume", default=None, help="从已有模型继续训练(如 outputs/rl_ppo.zip)")
    parser.add_argument("--lr", type=float, default=None,
                        help="覆盖学习率(续训已收敛模型建议 1e-4,默认按算法内置)")
    parser.add_argument("--ent-coef", type=float, default=None,
                        help="覆盖 PPO 熵系数(默认 0.01;策略退化时可降到 0.003)")
    parser.add_argument("--epochs", type=int, default=None,
                        help="PPO n_epochs(默认 10;视觉叠帧 CNN 更新重,2-4 档换吞吐)")
    parser.add_argument("--envs", type=int, default=2, help="并行训练 sim/worker 数")
    parser.add_argument("--eval-envs", type=int, default=1, help="评测专用 sim 数(0=关闭自动评测/最佳模型保存)")
    parser.add_argument("--eval-freq", type=int, default=2500, help="评测间隔(回调次数,4 env 时约每 1 万环境步)")
    parser.add_argument("--train-time-limit", type=int, default=2500,
                        help="训练 episode 步数上限(默认 2500):强策略永不撞墙时强制回合循环,刷新随机出生")
    parser.add_argument("--steps", type=int, default=20000, help="本次训练总步数(续训时累计)")
    parser.add_argument("--port-base", type=int, default=9101, help="首个 sim 端口,worker i 用 port_base+i")
    parser.add_argument("--sim-path", default="build/donkey_sim.app/Contents/MacOS/donkey_sim", help="sim 可执行文件路径")
    parser.add_argument("--sync", dest="sync_mode", action="store_true", default=True, help="同步步进(默认)")
    parser.add_argument("--async-mode", dest="sync_mode", action="store_false", help="异步遥测模式")
    parser.add_argument("--state-obs", dest="state_obs", action="store_true", default=True, help="状态量观测(默认)")
    parser.add_argument("--vision", dest="state_obs", action="store_false", help="图像观测(CNN 策略)")
    parser.add_argument("--frame-stack", type=int, default=0,
                        help="视觉观测叠帧 N(仅 --vision):观测变 (3N,120,160),时序信息单因子;"
                             "注意与单帧模型不兼容(conv 输入通道数变),需从头训")
    parser.add_argument("--cam-res", type=int, nargs=2, default=(120, 160),
                        metavar=("H", "W"), help="相机分辨率(默认 120 160 兼容基线;分辨率路线用 240 320)")
    parser.add_argument("--cam-dr", dest="cam_dr", action="store_true", default=False,
                        help="相机位姿域随机化(仅 --vision):每 reset 重发 cam_config,"
                             "offset ±2cm / rot ±1°(P3 因子 2,纯客户端)")
    parser.add_argument("--crash-penalty", type=float, default=0.0,
                        help="非截断终止统一扣固定奖励(默认 0=旧行为,保护状态量基线;"
                             "P3 叠帧重试用 50)")
    parser.add_argument("--no-progress-timeout", type=float, default=0.0,
                        help="奖励 v2(杀停车):滑动窗(秒)内累计位移 < --no-progress-dist 即终止"
                             "并同罚 crash_penalty(默认 0=关;P3 用 10)")
    parser.add_argument("--no-progress-dist", type=float, default=1.0,
                        help="无进展判定的窗内位移下限(米,默认 1.0)")
    parser.add_argument("--speed-bonus", type=float, default=0.0,
                        help="FASTSAFE 速度杠杆(奖励速度项):每步 reward += k*max(forward_vel,0)。"
                             "默认 0=不包装不加回调,与旧行为逐位一致(保护历史基线);流 C 用 0.5")
    parser.add_argument("--enable-brake", action="store_true", default=False,
                        help="三维动作 [steer, throttle, brake],brake ∈ [0,1](默认关=二维动作)")
    speed_group = parser.add_mutually_exclusive_group()
    speed_group.add_argument("--speed-target", type=float, default=None,
                             help="固定目标速度(米/秒),观测在 base8 后追加 target/10")
    speed_group.add_argument("--speed-targets", type=float, nargs="+", default=None,
                             help="每 reset 均匀抽样目标速度候选列表(预注册用 1.0 1.5 1.8)")
    parser.add_argument("--speed-track-reward", action="store_true", default=False,
                        help="非终止步奖励替换为 center*track*weight(需 --speed-target 或 --speed-targets;"
                             "与 --speed-bonus 互斥,不开 no_progress)")
    parser.add_argument("--speed-track-weight", type=float, default=1.0,
                        help="--speed-track-reward 权重(默认 1.0)")
    parser.add_argument("--img-enc", default="none", help="无图像观测时的 cam_config img_enc(默认 none)")
    parser.add_argument("--time-step", type=float, default=0.05, help="同步步进步长(秒)")
    parser.add_argument("--spawn", dest="spawn", action="store_true", default=True, help="随机出生到赛道节点(默认)")
    parser.add_argument("--no-spawn", dest="spawn", action="store_false", help="复位回出生点")
    parser.add_argument("--spawn-lateral", type=float, default=1.0, help="出生横向偏移幅度(米,救车课程用 1.8)")
    parser.add_argument("--spawn-heading", type=float, default=8.0, help="出生朝向噪声(度)")
    parser.add_argument("--spawn-node-min", type=int, default=5, help="出生节点范围下限(针对性课程用)")
    parser.add_argument("--spawn-node-max", type=int, default=245, help="出生节点范围上限")
    parser.add_argument("--cam-fps", type=float, default=0.0,
                        help="异步训练遥测/控制频率(Hz,0=默认20):异步鲁棒微调用 40")
    parser.add_argument("--ctl-step", type=int, default=0,
                        help="量化异步控制步长(毫秒,相位协议):>0 时控制应用/遥测对齐物理网格边界,"
                             "动作-观测配对与同步 time_step 同构(异步训练配 --async-mode 用)")
    parser.add_argument("--keep-gfx", dest="keep_gfx", action="store_true", default=False,
                        help="异步状态量训练用 -batchmode 离屏渲染(不弹窗但主循环全速,量化遥测需要;headless 下异步流可能 ~1fps)")
    parser.add_argument("--freeze-actor-steps", type=int, default=0,
                        help="SAC 热启动专用:前 N 步冻结 actor 只训 critic(critic 冷启动保护),N 步后解冻")
    parser.add_argument("--max-cte", type=float, default=2.5, help="出界 cross-track 误差阈值")
    parser.add_argument("--action-hold-prob", type=float, default=0.0,
                        help="控制延迟课程:每步以该概率保持上一动作(异步相位差模拟,Phase2 用 0.3)")
    parser.add_argument("--action-hold-max", type=int, default=2,
                        help="控制延迟课程:单次最多连续保持 1..N 个物理步")
    parser.add_argument("--action-delay", type=int, default=0,
                        help="真·动作延迟(步):执行 N 步之前的动作,当前动作入队——精确模拟量化异步协议 "
                             "(ctl_step_ms)的固有死时间;1 = 延迟一步(与 --ctl-step 50 协议等价)")
    parser.add_argument("--action-jitter", type=int, default=0,
                        help="延迟抖动域随机(需配 --action-delay):每步从最近 K 个动作里均匀随机执行一个,"
                             "覆盖真实异步的时钟抖动/控制丢帧(策略动作偶发被跳过或重复)")
    parser.add_argument("--obs-inflight", action="store_true", default=False,
                        help="INFLIGHT 实验:观测追加策略最近 2 步 steer/throttle,8→12 维"
                             "(有 speed_target 时 9→13 维);需配 --action-delay")
    parser.add_argument("--steer-governor", action="store_true", default=False,
                        help="STEERGOV:PPO 只输出 1D steer,训练 wrapper 内用 PI(kp=1,ki=0.5,dt=args.time_step) "
                             "展开为 [steer,throttle,brake] 再整体过 delay/jitter;隐含 enable_brake "
                             "与 obs_inflight(观测 13D),需配 speed_target(s) 与 speed-track-reward")
    parser.add_argument("--seed", type=int, default=1, help="训练/出生随机种子")
    parser.add_argument("--save", default=None, help="最终模型保存路径(默认 outputs/rl_<algo>.zip)")
    parser.add_argument("--tb", default="outputs/rl_tb", help="tensorboard 日志目录")
    parser.add_argument("--bc-lambda", type=float, default=0.0,
                        help="PPO+BC 混合正则权重 λ(默认 0=关;仅 --vision --algo ppo)。"
                             "损失 = PPO loss + λ·MSE(π_mean(s_human), a_human)")
    parser.add_argument("--bc-data", default="outputs/bc_human_data",
                        help="人驾 BC 数据目录(bc_*.npz,键 image/steer/throttle)")
    parser.add_argument("--bc-batch", type=int, default=256,
                        help="每 minibatch 掺入的人驾小批量大小")
    parser.add_argument("--bc-anneal-from", type=int, default=50000,
                        help="λ 线性退火起点(环境步)")
    parser.add_argument("--bc-anneal-to", type=int, default=100000,
                        help="λ 线性退火终点(步,降到 0)")
    return parser.parse_args()


def validate_speed_args(args):
    st = getattr(args, "speed_target", None)
    sts = getattr(args, "speed_targets", None)
    if st is not None and sts is not None:
        raise ValueError("--speed-target 与 --speed-targets 互斥")
    if st is not None and st <= 0:
        raise ValueError("--speed-target 必须 > 0")
    if sts is not None and (len(sts) == 0 or any(v <= 0 for v in sts)):
        raise ValueError("--speed-targets 必须是非空正数列表")
    if getattr(args, "steer_governor", False):
        if st is None and sts is None:
            raise ValueError("--steer-governor 需要 --speed-target 或 --speed-targets")
        if not getattr(args, "speed_track_reward", False):
            raise ValueError("--steer-governor 需要 --speed-track-reward")
        if getattr(args, "algo", "ppo") != "ppo":
            raise ValueError("--steer-governor 当前仅支持 --algo ppo")
        if not getattr(args, "state_obs", True):
            raise ValueError("--steer-governor 仅支持状态量观测(13D)")
        if getattr(args, "time_step", 0.05) <= 0:
            raise ValueError("--steer-governor 要求 --time-step > 0 作为 PI dt")
        args.enable_brake = True
        args.obs_inflight = True
    if getattr(args, "speed_track_reward", False):
        if st is None and sts is None:
            raise ValueError("--speed-track-reward 需要 --speed-target 或 --speed-targets")
        if getattr(args, "speed_bonus", 0.0) > 0:
            raise ValueError("--speed-track-reward 与 --speed-bonus 互斥")
        if getattr(args, "no_progress_timeout", 0.0) > 0:
            raise ValueError("--speed-track-reward 不与 --no-progress-timeout 叠加")
        if getattr(args, "speed_track_weight", 1.0) <= 0:
            raise ValueError("--speed-track-weight 必须 > 0")


def override_learning_rate(model, lr):
    """覆盖续训学习率:SB3 _update_learning_rate 读 lr_schedule 而非 learning_rate 字段。"""
    lr = float(lr)
    model.learning_rate = lr
    model.lr_schedule = FloatSchedule(lr)
    opts = []
    for owner in (model.policy, getattr(model.policy, "actor", None),
                  getattr(model.policy, "critic", None)):
        opt = getattr(owner, "optimizer", None)
        if opt is not None and all(opt is not seen for seen in opts):
            opts.append(opt)
    for opt in opts:
        for group in opt.param_groups:
            group["lr"] = lr


def load_resume_model(ctor, path, env, args):
    # 显式传 seed=args.seed:SB3 load 在 _setup_model 前写入 self.seed 并据此 set_random_seed,
    # 不沿用 checkpoint 里的旧 seed(如 A 的 init 模型 seed=0)。
    return ctor.load(path, env=env, tensorboard_log=args.tb, verbose=1, seed=args.seed)


def make_env(rank: int, args, spawn_cfg, headless, img_enc, time_limit=None):
    port = args.port_base + rank

    def _init():
        conf = {
            "exe_path": args.sim_path,
            "host": "127.0.0.1",
            "port": port,
            "headless": headless,
            "level": "mountain_track",
            "max_cte": args.max_cte,
            "sync_mode": args.sync_mode,
            "sync_time_step": args.time_step,
            "state_obs": args.state_obs,
            "spawn_cfg": spawn_cfg,
            "raise_on_stale": True,
            "start_delay": 6.0,
            "sim_args": ["--rl"],
            "cam_config": {"img_enc": img_enc},
        }
        if not args.state_obs:
            conf["cam_resolution"] = (args.cam_res[0], args.cam_res[1], 3)
            conf["headless_keep_gfx"] = True  # 视觉用 -batchmode 离屏渲染:无窗口、无遮挡休眠
        elif args.keep_gfx:
            conf["headless_keep_gfx"] = True  # 量化异步训练:主循环全速,边界遥测不依附渲染
        if args.cam_fps > 0:
            conf["cam_config"]["fps"] = args.cam_fps  # 数值型:fork 有 fps>0 数值比较
        if args.ctl_step > 0:
            conf["ctl_step_ms"] = args.ctl_step  # 量化异步控制(相位协议)
        if args.crash_penalty > 0:
            conf["crash_penalty"] = args.crash_penalty  # 非截断终止统一扣分(默认关)
        if args.no_progress_timeout > 0:
            conf["no_progress_timeout"] = args.no_progress_timeout  # 奖励 v2 杀停车
            conf["no_progress_dist"] = args.no_progress_dist
        if getattr(args, "enable_brake", False) or getattr(args, "steer_governor", False):
            conf["enable_brake"] = True
        if getattr(args, "speed_target", None) is not None:
            conf["speed_target"] = args.speed_target
        elif getattr(args, "speed_targets", None) is not None:
            conf["speed_targets"] = list(args.speed_targets)
        env = gym.make("donkey-mountain-track-v0", conf=conf)
        if time_limit:
            # TimeLimit 放在 ActionDelay/SpeedTrackReward 内侧:截断步 truncated=True 与
            # 原始奖励先传给内层/外层 wrapper,SpeedTrackRewardWrapper 才能保留截断步奖励;
            # 观测向量不变,ActionDelay 的队列/延迟语义不变。
            env = gym.wrappers.TimeLimit(env, max_episode_steps=time_limit)
        if args.cam_dr:
            if args.state_obs:
                raise SystemExit("--cam-dr 仅视觉观测适用")
            env = CamDRWrapper(env)  # 必须在帧stack/延迟包装之内层(直接包原生 env)
        if args.action_hold_prob > 0:
            env = StickyActionWrapper(env, hold_prob=args.action_hold_prob,
                                      hold_max=args.action_hold_max)
        steer_governor = getattr(args, "steer_governor", False)
        gov = SpeedGovernor(None, dt=args.time_step) if steer_governor else False
        if args.action_delay > 0 or getattr(args, "obs_inflight", False) or steer_governor:
            env = ActionDelayWrapper(env, delay=args.action_delay, jitter=args.action_jitter,
                                     obs_inflight=(getattr(args, "obs_inflight", False) or steer_governor),
                                     speed_governor=gov)
        if args.speed_bonus > 0:
            env = SpeedBonusWrapper(env, k=args.speed_bonus)  # FASTSAFE 速度杠杆(默认不包装)
        if getattr(args, "speed_track_reward", False):
            env = SpeedTrackRewardWrapper(env, weight=args.speed_track_weight, max_cte=args.max_cte)
        return env

    return _init


class StickyActionWrapper(gym.Wrapper):
    """控制延迟课程(Phase 2 异步鲁棒):每步以 hold_prob 概率保持上一动作,
    单次连续保持 1..hold_max 个物理步。同步模式内模拟实时控制的相位抖动——
    真实异步 20Hz 下动作实际作用于 5 个物理步、且遥测往返有相位差,
    直接训出的策略对 delay 敏感(冠军异步必撞);先在同步里注入 delay 再续训。"""

    def __init__(self, env, hold_prob=0.3, hold_max=2):
        super().__init__(env)
        self.hold_prob = hold_prob
        self.hold_max = hold_max
        self._held_action = None
        self._hold_remaining = 0

    def reset(self, **kwargs):
        self._held_action = None
        self._hold_remaining = 0
        return self.env.reset(**kwargs)

    def step(self, action):
        if self._hold_remaining > 0 and self._held_action is not None:
            action = self._held_action
            self._hold_remaining -= 1
        else:
            self._held_action = action
            if self.env.unwrapped.np_random.random() < self.hold_prob:
                self._hold_remaining = int(self.env.unwrapped.np_random.integers(1, self.hold_max + 1))
        return self.env.step(action)


class ActionDelayWrapper(gym.Wrapper):
    """真·动作延迟:执行 N 步之前收到的动作,当前动作入队(先进先出)。
    与量化异步协议(ctl_step_ms)的固有死时间逐步同构:策略对 o_k 出的动作
    在 o_{k+1} 时刻应用、o_{k+2} 才可见(s_k = post-a_{k-2})。
    队初的 None 执行零动作(sim 复位后控制即零)。注意与 StickyActionWrapper
    的区别:后者是"保持并丢弃"奇数步动作,不是延迟——本类才是延迟语义。
    jitter>0(域随机):每步从最近 jitter 个已入队动作里均匀随机执行一个,
    覆盖真实异步的时钟抖动与控制丢帧(动作偶发被重复执行或跳过)。
    obs_inflight=True(INFLIGHT 实验):观测追加策略最近 2 步输出的 steer/throttle
    [a_{k-1}.steer, a_{k-1}.thr, a_{k-2}.steer, a_{k-2}.thr];3D 动作也只取 [:2]。
    无目标速度时 8→12 维,有目标速度(fork 已加 target/10 成 9 维)时 9→13 维。
    增强发生在 wrapper 层(策略视角),非 fork 层(延迟动作视角)——
    策略要看到的是自己输出了什么,不是延迟后执行了什么。
    speed_governor=True(或传 SpeedGovernor 实例):策略 action_space 变为 1D steer,
    每次决策先用最近观测的 forward_vel/speed_target 算 PI 得到 3D 动作再入延迟队列,
    inflight 段对应缓冲中的实际 3D 命令的 steer/throttle;reset 清空 PI 积分。
    dt 为控制周期:训练由 make_env 显式传 dt=args.time_step(同步 0.05s);直接传
    speed_governor=True 或 rl_eval/C++ 默认仍为 dt=0.02(适配 20ms 部署控制周期)。"""
    def __init__(self, env, delay=1, jitter=0, obs_inflight=False, speed_governor=False):
        super().__init__(env)
        self.delay = delay
        self.jitter = jitter
        self.obs_inflight = bool(obs_inflight)
        self.governor = (speed_governor if isinstance(speed_governor, SpeedGovernor)
                         else SpeedGovernor(None) if speed_governor else None)
        self._buf = None
        self._last_obs = None
        self._last_info = {}
        if self.governor is not None:
            if tuple(env.action_space.shape) != (3,):
                raise ValueError("speed_governor 要求内层环境动作空间为 3D [steer,throttle,brake]")
            self.action_space = gym.spaces.Box(
                low=-1.0, high=1.0, shape=(1,), dtype=np.float32)
            print("[ActionDelayWrapper] speed_governor=on kp=%.4g ki=%.4g dt=%.4g action_shape=(1,)"
                  % (self.governor.kp, self.governor.ki, self.governor.dt), flush=True)
        if self.obs_inflight:
            n = env.observation_space.shape[0]
            self.observation_space = gym.spaces.Box(
                low=-np.inf, high=np.inf, shape=(n + 4,), dtype=np.float32)

    def _fresh(self):
        import collections
        base = self.delay + (self.jitter or 0)
        # obs_inflight 需要至少 2 个历史槽,否则 delay+jitter<2 时 a_{k-2} 恒零
        maxlen = max(base, 2) if (self.obs_inflight or self.delay == 0) else base
        self._buf = collections.deque([None] * self.delay, maxlen=maxlen)

    def reset(self, **kwargs):
        self._fresh()
        if self.governor is not None:
            self.governor.reset()
        out = self.env.reset(**kwargs)  # gymnasium: (obs, info)
        if isinstance(out, tuple) and len(out) == 2:
            obs, info = out
            self._last_obs, self._last_info = obs, (info or {})
            if self.obs_inflight:
                return self._augment(obs), info
            return out
        self._last_obs, self._last_info = out, {}
        return out

    def _apply_governor(self, steer):
        info = self._last_info or {}
        obs = self._last_obs
        target = info.get("speed_target")
        if target is None and obs is not None and len(obs) >= 9:
            target = float(obs[8]) * 10.0
        fv = info.get("forward_vel")
        if fv is None and obs is not None and len(obs) >= 3:
            fv = float(obs[2]) * 10.0
        if fv is None:
            raise RuntimeError("speed_governor 缺少 forward_vel(info 与 obs[2] 均不可用)")
        return self.governor.update(fv, float(steer), target=target)

    def _augment(self, obs):
        """追加 [a_{k-1}, a_{k-2}](策略最近 2 步输出;不足补零)。
        调用时机:step(a_k) 内 append(a_k) 之后,返回给决策 k+1 的观测
        含 [a_k, a_{k-1}] —— 即任务书口径"决策 k 视角在飞指令 a_{k-1}, a_{k-2}"
        (最新发出的在前)。C++ obs.hpp::record_action 镜像同一顺序。"""
        a_prev, a_prev2 = inflight_pair(list(self._buf))
        return np.concatenate([np.asarray(obs, dtype=np.float32), a_prev, a_prev2])

    def step(self, action):
        if self._buf is None:
            self._fresh()
        if self.governor is not None:
            queued = self._apply_governor(np.asarray(action, dtype=np.float32).reshape(-1)[0])
        else:
            queued = np.asarray(action, dtype=np.float32).copy()
        self._buf.append(queued)
        if self.delay == 0 and not self.jitter:
            old = queued if self.governor is not None else action
        elif self.jitter and len(self._buf) > 1:
            k = min(self.jitter, len(self._buf) - 1)
            idx = int(self.env.unwrapped.np_random.integers(0, k))
            old = list(self._buf)[-2 - idx]  # 延迟 1..jitter(不含 0,贴近真实协议)
        else:
            old = self._buf[0]
        if old is None:
            old = np.zeros(3, dtype=np.float32) if self.governor is not None else np.zeros_like(action)
        out = self.env.step(old)  # gymnasium: (obs, reward, terminated, truncated, info)
        if isinstance(out, tuple) and len(out) == 5:
            self._last_obs, self._last_info = out[0], (out[4] or {})
        if self.obs_inflight:
            obs, reward, terminated, truncated, info = out
            out = (self._augment(obs), reward, terminated, truncated, info)
        return out


def inflight_pair(recent):
    """INFLIGHT 共享增广:recent 为旧→新的动作列表(step 内 append(a_k) 之后),
    返回 [最新, 次新] = ([a_k], [a_{k-1}]),None/不足补零。
    决策 k+1 的观测含 [a_k, a_{k-1}] ≡ 任务书"决策 k 视角在飞 [a_{k-1}, a_{k-2}"]。
    wrapper._augment 与 inflight_record.py 复用本函数保证两侧同序;3D 动作截取 [:2]。"""
    a_prev = (np.asarray(recent[-1], dtype=np.float32)[:2]
              if len(recent) >= 1 and recent[-1] is not None else np.zeros(2, dtype=np.float32))
    a_prev2 = (np.asarray(recent[-2], dtype=np.float32)[:2]
               if len(recent) >= 2 and recent[-2] is not None else np.zeros(2, dtype=np.float32))
    return a_prev, a_prev2


class SpeedBonusWrapper(gym.Wrapper):
    """FASTSAFE 速度杠杆(任务书三选一之 (i) 奖励速度项):
    每步 reward += k * max(forward_vel, 0)。forward_vel 取自 fork step info
    (米/秒,前向分量;倒车不加分)。仅 --speed-bonus >0 时插入,默认不包装——
    与旧行为逐位一致,保护全部历史基线可复现性。"""

    def __init__(self, env, k=0.5):
        super().__init__(env)
        self.k = float(k)

    def step(self, action):
        obs, reward, terminated, truncated, info = self.env.step(action)
        fv = float(info.get("forward_vel", 0.0) or 0.0)
        if fv > 0.0:
            reward = reward + self.k * fv
        return obs, reward, terminated, truncated, info


class SpeedTrackRewardWrapper(gym.Wrapper):
    """非终止步奖励替换为 weight*center*track,终止步原样保留内层奖励。"""

    def __init__(self, env, weight=1.0, max_cte=2.5):
        super().__init__(env)
        self.weight = float(weight)
        self.max_cte = float(max_cte)

    def step(self, action):
        obs, reward, terminated, truncated, info = self.env.step(action)
        if not terminated and not truncated:
            target = info.get("speed_target")
            if target is None:
                raise RuntimeError("speed-track reward requires info['speed_target']")
            target = float(target)
            cte = float(info.get("cte", 0.0) or 0.0)
            fv = float(info.get("forward_vel", 0.0) or 0.0)
            center = max(0.0, 1.0 - abs(cte) / self.max_cte)
            track = max(0.0, 1.0 - abs(fv - target) / target)
            reward = self.weight * center * track
        return obs, reward, terminated, truncated, info


class TargetTrackCallback(BaseCallback):
    """SPEEDCMD 每 50k 环境步窗口统计目标速度跟踪与低速停车比例。"""

    LOW_SPEED_EPS = 0.2

    def __init__(self, interval=50000):
        super().__init__()
        self.interval = interval
        self._reset_window()

    def _reset_window(self):
        self._fv_sum, self._tgt_sum, self._mae_sum = 0.0, 0.0, 0.0
        self._fv_n = 0
        self._low_n = 0
        self._eps, self._crash = 0, 0
        self._ep_lens, self._ep_rews = [], []
        self._tgt_hist, self._tgt_last, self._tgt_switches = {}, {}, 0
        self._next_report = self.interval

    def _flush_window(self):
        ms = self._fv_sum / max(1, self._fv_n)
        mt = self._tgt_sum / max(1, self._fv_n)
        mae = self._mae_sum / max(1, self._fv_n)
        low = self._low_n / max(1, self._fv_n)
        cr = self._crash / max(1, self._eps)
        ml = float(np.mean(self._ep_lens)) if self._ep_lens else 0.0
        mr = float(np.mean(self._ep_rews)) if self._ep_rews else 0.0
        hist_s = ",".join("%s:%d" % (k, self._tgt_hist[k]) for k in sorted(self._tgt_hist))
        print("[SPEEDCMD] step=%d mean_speed=%.4f target=%.4f MAE=%.4f lowspeed_frac=%.4f "
              "eps=%d crash_rate=%.4f ep_len=%.1f ep_rew=%.2f targets={%s} tgt_switches=%d"
              % (self.num_timesteps, ms, mt, mae, low, self._eps, cr, ml, mr, hist_s, self._tgt_switches),
              flush=True)
        for key, val in (("mean_speed", ms), ("target", mt), ("MAE", mae),
                         ("lowspeed_frac", low), ("crash_rate", cr),
                         ("ep_len", ml), ("ep_rew", mr), ("tgt_switches", self._tgt_switches)):
            self.logger.record("speedcmd/" + key, val)
        self._reset_window()

    def _on_training_end(self) -> None:
        # 短烟训/尾段未满 interval 时也留下目标分布证据;满窗口刚重置后 _fv_n==0 不重复打印
        if self._fv_n > 0:
            self._flush_window()

    def _on_step(self) -> bool:
        for i, info in enumerate(self.locals.get("infos", [])):
            fv = info.get("forward_vel")
            tgt = info.get("speed_target")
            if fv is not None and tgt is not None:
                fv_f, tgt_f = float(fv), float(tgt)
                self._fv_sum += fv_f
                self._tgt_sum += tgt_f
                self._mae_sum += abs(fv_f - tgt_f)
                self._fv_n += 1
                if abs(fv_f) < self.LOW_SPEED_EPS:
                    self._low_n += 1
            if tgt is not None:
                tk = "%g" % round(float(tgt), 6)
                self._tgt_hist[tk] = self._tgt_hist.get(tk, 0) + 1
                prev_t = self._tgt_last.get(i)
                if prev_t is not None and prev_t != tk:
                    self._tgt_switches += 1
                self._tgt_last[i] = tk
            ep = info.get("episode")
            if ep is not None:
                self._eps += 1
                self._ep_lens.append(float(ep.get("l", 0)))
                self._ep_rews.append(float(ep.get("r", 0)))
                if not info.get("TimeLimit.truncated", False):
                    self._crash += 1
        if self.num_timesteps >= self._next_report:
            self._flush_window()
            n = self.interval
            self._next_report = self.num_timesteps - (self.num_timesteps % self.interval) + n
        return True


class SpeedTrackCallback(BaseCallback):
    """FASTSAFE Pareto 轨迹:每 interval 环境步打印 (mean_speed, crash, ep_len, ep_rew)
    窗口聚合——从 infos 读 forward_vel(逐步)与 VecMonitor episode 终止统计,
    不起 eval env、零额外 sim 开销。crash 判定:episode 结束且 SB3 写入的
    info['TimeLimit.truncated'] 为假(SubprocVecEnv 每步都写该键)。
    同时给金丝雀门(ep_len ≥ 对照 80%)提供直接可读的 stdout 口径。"""

    def __init__(self, interval=50000, bonus_k=0.0):
        super().__init__()
        self.interval = interval
        self.bonus_k = bonus_k
        self._fv_sum, self._fv_n = 0.0, 0
        self._eps, self._crash = 0, 0
        self._ep_lens, self._ep_rews = [], []
        self._next_report = interval

    def _on_step(self) -> bool:
        for info in self.locals.get("infos", []):
            fv = info.get("forward_vel")
            if fv is not None:
                self._fv_sum += float(fv)
                self._fv_n += 1
            ep = info.get("episode")
            if ep is not None:
                self._eps += 1
                self._ep_lens.append(float(ep.get("l", 0)))
                self._ep_rews.append(float(ep.get("r", 0)))
                if not info.get("TimeLimit.truncated", False):
                    self._crash += 1
        if self.num_timesteps >= self._next_report:
            ms = self._fv_sum / max(1, self._fv_n)
            mean_len = float(np.mean(self._ep_lens)) if self._ep_lens else 0.0
            mean_rew = float(np.mean(self._ep_rews)) if self._ep_rews else 0.0
            print("[FASTSAFE] step=%d mean_speed=%.3f eps=%d crash=%d crash_rate=%.3f "
                  "ep_len=%.1f ep_rew=%.1f k=%.2f"
                  % (self.num_timesteps, ms, self._eps, self._crash,
                     self._crash / max(1, self._eps), mean_len, mean_rew, self.bonus_k),
                  flush=True)
            self.logger.record("speed/mean_speed", ms)
            self.logger.record("speed/crash_rate", self._crash / max(1, self._eps))
            self.logger.record("speed/ep_len", mean_len)
            self._fv_sum, self._fv_n = 0.0, 0
            self._eps, self._crash = 0, 0
            self._ep_lens, self._ep_rews = [], []
            self._next_report += self.interval
        return True


class ActorUnfreezeCallback(BaseCallback):
    """SAC 热启动:N 步后解冻 actor(critic 冷启动保护期结束)。"""

    def __init__(self, unfreeze_at):
        super().__init__()
        self.unfreeze_at = unfreeze_at
        self._done = False

    def _on_step(self):
        if not self._done and self.model.num_timesteps >= self.unfreeze_at:
            for p in self.model.policy.actor.parameters():
                p.requires_grad_(True)
            self._done = True
            print("[rl_train] num_timesteps=%d:actor 已解冻" % self.model.num_timesteps)
        return True


class CamDRWrapper(gym.Wrapper):
    """相机位姿域随机化(P3 因子 2,纯客户端):每次 reset 把相机外参抖动
    offset x/y/z ±2cm、rot x/y/z ±1° 重发 cam_config。仿真侧 SetConfig 对非零
    值生效、零值保持默认——重采避开精确零。需在帧stack等包装之外(直接包原生 env)。"""

    def __init__(self, env, pos_jitter=0.02, rot_jitter=1.0):
        super().__init__(env)
        self.pos_jitter = pos_jitter
        self.rot_jitter = rot_jitter

    def reset(self, **kwargs):
        obs, info = self.env.reset(**kwargs)
        u = self.env.unwrapped
        handler = getattr(getattr(u, "viewer", None), "handler", None)
        if handler is None:
            raise RuntimeError("CamDRWrapper 找不到 viewer.handler")
        rng = u.np_random

        def draw(scale):
            v = 0.0
            while v == 0.0:
                v = float(rng.uniform(-scale, scale))
            return v

        handler.send_cam_config(
            offset_x=draw(self.pos_jitter), offset_y=draw(self.pos_jitter),
            offset_z=draw(self.pos_jitter),
            rot_x=draw(self.rot_jitter), rot_y=draw(self.rot_jitter),
            rot_z=draw(self.rot_jitter))
        return obs, info


def load_bc_dataset(data_dir, out_hw=(120, 160)):
    """加载人驾 BC 数据并降采样到策略观测分辨率。

    返回 (obs_uint8_chw, acts_float32)：
      obs: (N, 3, H, W) uint8——按 batch 再 /255，省内存；
      acts: (N, 2) float32，列 = (steer, throttle)。
    训练与探针共用本函数，保证两侧输入完全同源。
    """
    paths = sorted(glob.glob(os.path.join(data_dir, "bc_*.npz")))
    if not paths:
        raise FileNotFoundError("bc 数据未找到: %s/bc_*.npz" % data_dir)
    obs_list, act_list = [], []
    for p in paths:
        d = np.load(p)
        obs_list.append(np.asarray(d["image"]))
        act_list.append(np.stack([d["steer"], d["throttle"]], axis=1).astype(np.float32))
    imgs = np.concatenate(obs_list, axis=0)  # N,H,W,3 uint8
    acts = np.concatenate(act_list, axis=0)
    t = th.from_numpy(imgs).permute(0, 3, 1, 2).float().div_(255.0)  # N,3,H,W in [0,1]
    t = F.interpolate(t, size=out_hw, mode="bilinear", antialias=True)
    obs = (t.clamp(0.0, 1.0) * 255.0).round().to(th.uint8).contiguous().numpy()
    return obs, acts


class PPOBC(PPO):
    """demo-augmented PPO：每轮更新掺人驾 (s_h, a_h) 小批量，
    loss = PPO loss + λ·MSE(π_mean(s_h), a_h)，λ 可线性退火。

    λ<=0 时 train() 直接走父类，保证与原版 PPO 逐位一致（探针②）。
    BC 输入走 features_extractor(0..1 float CHW)，绕过 preprocess_obs
    的 uint8 /255，避免二次除法。
    """

    def __init__(self, *args, bc_lambda=0.0, bc_data_dir="outputs/bc_human_data",
                 bc_batch=256, bc_anneal_from=50000, bc_anneal_to=100000, **kwargs):
        super().__init__(*args, **kwargs)
        self.bc_lambda = float(bc_lambda)
        self.bc_data_dir = bc_data_dir
        self.bc_batch = int(bc_batch)
        self.bc_anneal_from = int(bc_anneal_from)
        self.bc_anneal_to = int(bc_anneal_to)
        # 懒加载：λ=0 路径不触碰数据，保证与 PPO 训练流零差异
        self._bc_obs = None
        self._bc_acts = None
        self._bc_rng = np.random.default_rng(int(kwargs.get("seed", 0) or 0))

    def save(self, path, exclude=None, include=None):
        # 大数组不进 zip（BC 数据每轮从磁盘重载即可）
        # 注:resume 路径下 self 是 MethodType 绑到 PPO 实例的对象,super() 二参形式
        # 会 TypeError(super(type, obj): obj must be an instance)——与 train() 同款,
        # 显式走 PPO.save。金丝雀 zip 丢失案(v3anchor_main 110k 崩溃存档失败)。
        # resume 绑定的方法(train/save/_current_lambda/_ensure_bc_data 等)必须排除:
        # cloudpickle 对 MethodType 按 __self__ 拉进整个实例,绕过 SB3 的按名排除,
        # 把 env(SubprocVecEnv→mp.Process→AuthenticationString)拖进序列化直接崩
        # (v3anchor_main_full 125k ckpt 案)。这些方法每次 resume 都重新绑定,无需入 zip。
        exclude = list(exclude or []) + ["_bc_obs", "_bc_acts"]
        exclude += [k for k, v in self.__dict__.items() if isinstance(v, types.MethodType)]
        return PPO.save(self, path, exclude=exclude, include=include)

    def _current_lambda(self):
        if self.bc_lambda <= 0:
            return 0.0
        t = self.num_timesteps
        if t < self.bc_anneal_from:
            return float(self.bc_lambda)
        if t >= self.bc_anneal_to:
            return 0.0
        frac = (t - self.bc_anneal_from) / max(1, self.bc_anneal_to - self.bc_anneal_from)
        return float(self.bc_lambda) * (1.0 - frac)

    def _ensure_bc_data(self):
        if self._bc_obs is None:
            self._bc_obs, self._bc_acts = load_bc_dataset(self.bc_data_dir)
            print("[PPOBC] 加载人驾数据 %d 对 -> obs %s acts %s"
                  % (len(self._bc_obs), self._bc_obs.shape, self._bc_acts.shape))

    def _sample_bc_batch(self):
        self._ensure_bc_data()
        n = len(self._bc_obs)
        idx = self._bc_rng.integers(0, n, size=self.bc_batch)
        obs = th.as_tensor(self._bc_obs[idx], device=self.policy.device).float().div_(255.0)
        acts = th.as_tensor(self._bc_acts[idx], device=self.policy.device)
        return obs, acts

    def _bc_mean_loss(self, obs01, acts):
        """MSE(π_mean(s), a)。走 features_extractor + mlp_extractor + action_net
        的与 evaluate_actions 相同的 mean 路径（dist.mode() = 高斯均值，不含采样）。"""
        features = self.policy.features_extractor(obs01)
        latent_pi, _ = self.policy.mlp_extractor(features)
        dist = self.policy._get_action_dist_from_latent(latent_pi)
        return F.mse_loss(dist.mode(), acts)

    def train(self) -> None:
        lam = self._current_lambda()
        if lam <= 0:
            # 显式基类调用:resume 路径经 MethodType 绑定到 PPO 实例,self 不是
            # PPOBC 子类实例,super() 零参形式会 TypeError
            return PPO.train(self)

        # ---- PPO.train() 蓝本 + BC 项 ----
        self.policy.set_training_mode(True)
        self._update_learning_rate(self.policy.optimizer)
        clip_range = self.clip_range(self._current_progress_remaining)
        if self.clip_range_vf is not None:
            clip_range_vf = self.clip_range_vf(self._current_progress_remaining)

        entropy_losses = []
        pg_losses, value_losses, bc_losses = [], [], []
        clip_fractions = []

        continue_training = True
        for epoch in range(self.n_epochs):
            approx_kl_divs = []
            for rollout_data in self.rollout_buffer.get(self.batch_size):
                actions = rollout_data.actions
                if isinstance(self.action_space, spaces.Discrete):
                    actions = rollout_data.actions.long().flatten()

                values, log_prob, entropy = self.policy.evaluate_actions(rollout_data.observations, actions)
                values = values.flatten()
                advantages = rollout_data.advantages
                if self.normalize_advantage and len(advantages) > 1:
                    advantages = (advantages - advantages.mean()) / (advantages.std() + 1e-8)

                ratio = th.exp(log_prob - rollout_data.old_log_prob)
                policy_loss_1 = advantages * ratio
                policy_loss_2 = advantages * th.clamp(ratio, 1 - clip_range, 1 + clip_range)
                policy_loss = -th.min(policy_loss_1, policy_loss_2).mean()
                pg_losses.append(policy_loss.item())
                clip_fraction = th.mean((th.abs(ratio - 1) > clip_range).float()).item()
                clip_fractions.append(clip_fraction)

                if self.clip_range_vf is None:
                    values_pred = values
                else:
                    values_pred = rollout_data.old_values + th.clamp(
                        values - rollout_data.old_values, -clip_range_vf, clip_range_vf
                    )
                value_loss = F.mse_loss(rollout_data.returns, values_pred)
                value_losses.append(value_loss.item())

                if entropy is None:
                    entropy_loss = -th.mean(-log_prob)
                else:
                    entropy_loss = -th.mean(entropy)
                entropy_losses.append(entropy_loss.item())

                loss = policy_loss + self.ent_coef * entropy_loss + self.vf_coef * value_loss

                # ---- BC 正则（本轮唯一新增）----
                bc_obs, bc_acts = self._sample_bc_batch()
                bc_loss = self._bc_mean_loss(bc_obs, bc_acts)
                bc_losses.append(bc_loss.item())
                loss = loss + lam * bc_loss

                with th.no_grad():
                    log_ratio = log_prob - rollout_data.old_log_prob
                    approx_kl_div = th.mean((th.exp(log_ratio) - 1) - log_ratio).cpu().numpy()
                    approx_kl_divs.append(approx_kl_div)

                if self.target_kl is not None and approx_kl_div > 1.5 * self.target_kl:
                    continue_training = False
                    if self.verbose >= 1:
                        print("Early stopping at step %d due to reaching max kl: %.2f" % (epoch, approx_kl_div))
                    break

                self.policy.optimizer.zero_grad()
                loss.backward()
                th.nn.utils.clip_grad_norm_(self.policy.parameters(), self.max_grad_norm)
                self.policy.optimizer.step()

            self._n_updates += 1
            if not continue_training:
                break

        explained_var = explained_variance(self.rollout_buffer.values.flatten(),
                                           self.rollout_buffer.returns.flatten())
        self.logger.record("train/entropy_loss", np.mean(entropy_losses))
        self.logger.record("train/policy_gradient_loss", np.mean(pg_losses))
        self.logger.record("train/value_loss", np.mean(value_losses))
        self.logger.record("train/approx_kl", np.mean(approx_kl_divs))
        self.logger.record("train/clip_fraction", np.mean(clip_fractions))
        self.logger.record("train/loss", loss.item())
        self.logger.record("train/explained_variance", explained_var)
        self.logger.record("train/bc_loss", np.mean(bc_losses) if bc_losses else 0.0)
        self.logger.record("train/bc_lambda", lam)
        if hasattr(self.policy, "log_std"):
            self.logger.record("train/std", th.exp(self.policy.log_std).mean().item())
        self.logger.record("train/n_updates", self._n_updates, exclude="tensorboard")
        self.logger.record("train/clip_range", clip_range)
        if self.clip_range_vf is not None:
            self.logger.record("train/clip_range_vf", clip_range_vf)


def _close_vec_env(env):
    """收尾关闭 VecEnv。中断时 worker 可能卡在同步步进的 sim 等待上,优雅 close 会
    在 pipe.recv() 死等(gymnasium 对 idle worker 的 close 无超时);先给 10s 优雅窗口,
    不行就强制 terminate。terminate 路径 worker 的 sim 子进程会成为孤儿,
    按端口清理(运维铁律)。"""
    if env is None:
        return
    for kwargs in ({"timeout": 10}, {"terminate": True}):
        try:
            env.close(**kwargs)
            return
        except Exception:
            continue


def main():
    args = parse_args()
    try:
        validate_speed_args(args)
    except ValueError as exc:
        raise SystemExit(str(exc))
    spawn_cfg = {"node_min": args.spawn_node_min, "node_max": args.spawn_node_max,
                 "lateral_offset": args.spawn_lateral, "heading_noise": args.spawn_heading} if args.spawn else None
    save_path = args.save or ("outputs/rl_%s.zip" % args.algo)
    if args.resume and os.path.abspath(save_path) == os.path.abspath(args.resume):
        # 续训时默认保存路径与来源相同会把结果写回源文件;一旦中途/末尾保存,
        # 源模型的步数计数与权重被污染,后续续训全部错位(2026-10-18 踩过)。
        save_path = "outputs/rl_%s_resumeout.zip" % args.algo
        print("[rl_train] 警告: --save 与 --resume 同源,自动改为 %s" % save_path)

    # vision 模式必须出窗口:sim 的 headless 是 -batchmode -nographics,无图形设备相机渲染不出图
    headless = args.state_obs
    img_enc = "JPG" if not args.state_obs else args.img_enc

    print("[rl_train] %d 个训练 worker + %d 个评测 worker,sim 端口分配:" % (args.envs, args.eval_envs))
    for rank in range(args.envs + args.eval_envs):
        print("  port %d -> %s" % (args.port_base + rank, "train[%d]" % rank if rank < args.envs else "eval"))
    print("[rl_train] algo=%s sync_mode=%s state_obs=%s img_enc=%s spawn=%s resume=%s seed=%d"
          % (args.algo, args.sync_mode, args.state_obs, img_enc, spawn_cfg, args.resume, args.seed))
    print("[rl_train] speedcmd: enable_brake=%s speed_target=%s speed_targets=%s "
          "speed_track_reward=%s speed_track_weight=%.3f obs_inflight=%s action_delay=%d action_jitter=%d "
          "steer_governor=%s"
          % (args.enable_brake, args.speed_target, args.speed_targets, args.speed_track_reward,
             args.speed_track_weight, args.obs_inflight, args.action_delay, args.action_jitter,
             args.steer_governor))

    envs = SubprocVecEnv([make_env(rank, args, spawn_cfg, headless, img_enc,
                                   time_limit=args.train_time_limit) for rank in range(args.envs)])
    envs = VecMonitor(envs)
    if args.frame_stack > 0:
        if args.state_obs:
            raise SystemExit("--frame-stack 仅视觉观测适用")
        from stable_baselines3.common.vec_env import VecFrameStack, VecTransposeImage
        # 环境原始观测是 channel-last (H,W,C=3):必须先 VecTransposeImage 成 CHW,
        # 再 VecFrameStack(channels_order='first') 才会沿通道拼出 (3N,H,W);
        # 直接叠帧会沿高度拼成 (N*H,W,3),被 SB3 误判为 3 通道长图(2026-10-19 踩过)。
        envs = VecFrameStack(VecTransposeImage(envs), n_stack=args.frame_stack, channels_order="first")
        print("[rl_train] 视觉叠帧 x%d,观测 (3x%d,120,160)——从头训(与单帧模型通道不兼容)" % (
            args.frame_stack, args.frame_stack))

    policy = "MlpPolicy" if args.state_obs else "CnnPolicy"
    use_bc = args.bc_lambda > 0
    if use_bc:
        if args.state_obs or args.algo != "ppo":
            raise SystemExit("--bc-lambda 仅支持 --vision --algo ppo")
    if args.resume:
        ctor = PPO if args.algo == "ppo" else SAC
        model = load_resume_model(ctor, args.resume, envs, args)
        if args.lr is not None:
            override_learning_rate(model, args.lr)
        print("[rl_train] resumed from %s lr=%s" % (args.resume, args.lr))
        if use_bc:
            # V3-ANCHOR: 续训 + BC 正则。先按 PPO 加载(保留全部 PPO 状态),
            # 再绑定 PPOBC 的 BC 方法。λ=0 时 PPOBC.train() 走 super().train()
            # 即 PPO.train(),与纯续训逐位一致(探针②)。
            import types as _types
            model.bc_lambda = args.bc_lambda
            model.bc_data_dir = args.bc_data
            model.bc_batch = args.bc_batch
            model.bc_anneal_from = args.bc_anneal_from
            model.bc_anneal_to = args.bc_anneal_to
            model._bc_obs = None
            model._bc_acts = None
            model._bc_rng = np.random.default_rng(int(getattr(model, "seed", 0) or 0))
            for _m in ("_current_lambda", "_ensure_bc_data", "_sample_bc_batch",
                       "_bc_mean_loss", "train", "save"):
                setattr(model, _m, _types.MethodType(getattr(PPOBC, _m), model))
            print("[rl_train] PPOBC 续训: λ=%s data=%s anneal=%d→%d"
                  % (args.bc_lambda, args.bc_data, args.bc_anneal_from, args.bc_anneal_to))
    elif use_bc:
        model = PPOBC(
            policy, envs,
            n_steps=512, batch_size=128, gamma=0.99, gae_lambda=0.95,
            n_epochs=args.epochs if args.epochs is not None else 10,
            ent_coef=args.ent_coef if args.ent_coef is not None else 0.01,
            learning_rate=args.lr if args.lr is not None else 3e-4,
            seed=args.seed, tensorboard_log=args.tb, verbose=1,
            bc_lambda=args.bc_lambda, bc_data_dir=args.bc_data,
            bc_batch=args.bc_batch,
            bc_anneal_from=args.bc_anneal_from, bc_anneal_to=args.bc_anneal_to,
        )
        print("[rl_train] PPOBC: λ=%.3f anneal %d→%d batch=%d data=%s"
              % (args.bc_lambda, args.bc_anneal_from, args.bc_anneal_to,
                 args.bc_batch, args.bc_data))
    elif args.algo == "ppo":
        model = PPO(
            policy, envs,
            n_steps=512, batch_size=128, gamma=0.99, gae_lambda=0.95,
            n_epochs=args.epochs if args.epochs is not None else 10,
            ent_coef=args.ent_coef if args.ent_coef is not None else 0.01,
            learning_rate=args.lr if args.lr is not None else 3e-4,
            seed=args.seed, tensorboard_log=args.tb, verbose=1,
        )
    else:
        model = SAC(
            policy, envs,
            buffer_size=50000, learning_starts=1000, batch_size=256,
            gamma=0.99, train_freq=1, gradient_steps=1,
            learning_rate=args.lr if args.lr is not None else 3e-4,
            seed=args.seed, tensorboard_log=args.tb, verbose=1,
        )

    # save_freq 是 vec-step 粒度(=步数/envs):换算成每 ~25k 环境步一档,长跑墙钟可预期
    ckpt_freq = max(1, 25000 // args.envs)
    callbacks = [CheckpointCallback(save_freq=ckpt_freq, save_path="outputs/rl_ckpt_%s/" % args.run_name,
                                    name_prefix=args.algo)]
    if args.speed_bonus > 0:
        callbacks.append(SpeedTrackCallback(interval=50000, bonus_k=args.speed_bonus))
        print("[rl_train] FASTSAFE speed bonus k=%.2f,每 %d 步打印 (mean_speed, crash) 轨迹"
              % (args.speed_bonus, 50000))
    if args.speed_track_reward:
        callbacks.append(TargetTrackCallback(interval=50000))
        print("[rl_train] SPEEDCMD target track reward weight=%.2f,每 50000 步打印跟踪指标"
              % args.speed_track_weight)
    if args.eval_envs > 0:
        # 评测环境限时 2000 步(100s 仿真):600 步上限会被饱和型策略打满无法区分,
        # 且 evaluate_policy 无步数预算必须有上限兜底
        eval_env = SubprocVecEnv([make_env(args.envs, args, spawn_cfg, headless, img_enc, time_limit=2000)
                                  for _ in range(args.eval_envs)])
        eval_env = VecMonitor(eval_env)
        if args.frame_stack > 0:
            from stable_baselines3.common.vec_env import VecFrameStack, VecTransposeImage
            eval_env = VecFrameStack(VecTransposeImage(eval_env), n_stack=args.frame_stack, channels_order="first")
        callbacks.append(EvalCallback(
            eval_env, best_model_save_path="outputs/rl_best_%s/" % args.run_name,
            log_path="outputs/rl_best_%s/" % args.run_name,
            eval_freq=args.eval_freq, n_eval_episodes=3, deterministic=True,
        ))
        print("[rl_train] 自动评测开启:每 %d 次回调评 3 局,最佳模型存 outputs/rl_best_%s/" % (args.eval_freq, args.run_name))

    if args.freeze_actor_steps > 0:
        if args.algo != "sac":
            raise SystemExit("--freeze-actor-steps 仅 SAC 热启动适用")
        for p in model.policy.actor.parameters():
            p.requires_grad_(False)
        print("[rl_train] actor 已冻结,前 %d 步单训 critic" % args.freeze_actor_steps)
        callbacks.append(ActorUnfreezeCallback(args.freeze_actor_steps))

    try:
        model.learn(args.steps, callback=CallbackList(callbacks), reset_num_timesteps=not bool(args.resume),
                    tb_log_name=args.run_name)
        model.save(save_path)
        print("[rl_train] done, model saved to %s" % save_path)
    except BaseException as exc:
        # 异常/中断(含 KeyboardInterrupt、EvalCallback EOFError)也落盘保命存档,
        # 否则崩溃发生在第一个存档点之前 = 全部白跑(2026-10-18 踩过)
        crash_path = save_path + ".crash"
        try:
            model.save(crash_path)
            print("[rl_train] 异常 %r:已保存保命存档 %s" % (exc, crash_path))
        except Exception:
            print("[rl_train] 异常 %r:保命存档也失败" % (exc,))
        raise
    finally:
        _close_vec_env(envs)
        if args.eval_envs > 0:
            _close_vec_env(eval_env)


if __name__ == "__main__":
    main()
