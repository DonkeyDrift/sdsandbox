# STEERGOV 预注册：PI 纵向闭环内单转向 PPO

状态：**2026-12-27 预注册 1M 训练与正式 C++ gate4 已执行完毕，两臂终验 FAIL（不晋级）**。正式模型 `outputs/rl_steergov_a.zip` / `outputs/rl_steergov_b.zip`（连续单进程 `num_timesteps=1,001,472`，489 个 rollout、200k 后未 resume；训练按主审显式 `--eval-envs 0`）。A 200k 健康门 PASS；200k canary 在 `outputs/rl_halloffame/STEERGOV_CANARY_{A,B}_200000_steps.zip`（非冠军）。正式 gate4（target1.5，合并 75 局）：A `success=0.0 / crash=1.0 / mean_speed=1.4830`，B `success=0.0267 / crash=0.9733 / mean_speed=1.4990`，速度项均达标但 success/crash 硬门均未过 → 按预注册未跑 8300/8400 与低速 target=1.0 额外域，未入 halloffame。全部原始 `GATE4_JSON`、Wilson95 与失败聚类在 `outputs/steergov_eval/summary.json`，详见 `outputs/rl_journal.md` 末尾 gate4 终验章节。

## 1. 冻结语义与 PI 常量

- 策略动作空间：`Box([-1.0], [1.0], shape=(1,), dtype=float32)`，PPO 只输出 `steer`。
- `ActionDelayWrapper(speed_governor=True)`（`src/rl_train.py`）：
  1. 每次决策先按当前模型视角最新 `forward_vel` 与本步 `speed_target` 计算 PI，输出完整 3D `c_k = [steer, throttle, brake]`；
  2. 完整 3D `c_k` 入延迟/jitter 队列（`delay=1, jitter=3` 时每次执行的旧动作必须是队列中某一个完整 3D 向量或初始零向量，绝不跨步拼接 steer/throttle/brake）；
  3. PI `integral` 每局 `reset` 清零。
- PI 增益跨域一致：`kp=1.0, ki=0.5`；**`dt` 是该域的控制周期，不是跨域常量**：
  - **训练（同步 `time_step=0.05`）**：`dt = args.time_step = 0.05`（`rl_train.make_env` 显式构造 `SpeedGovernor(None, dt=args.time_step)` 传入 `ActionDelayWrapper`）。公式 `err*dt` 对应一个 50ms 控制周期的真实积分时间。
  - **部署与 `rl_eval`（20ms / ctl-step 20 控制周期）**：`dt=0.02`（`SpeedGovernor` 类默认值、`rl_eval.py --speed-governor`、C++ `gate4` 默认 `--gov-dt` 均保持 `0.02` 不变）。
  - 这样训练与 20ms 部署在**单位仿真时间内的积分增益 `ki` 一致**（每 1 秒仿真时间积分累加 `∫ err dt` 相同），不会出现训练积分比部署快 2.5 倍。
  - 公式不变：`err = target - forward_vel`；`integral = clamp(integral + err*dt, -2, 2)`；`u = kp*err + ki*integral`；`u >= 0` 时 `throttle=min(1,u), brake=0`，否则 `throttle=0, brake=min(1,-u)`。
- 观测固定 13D：`[base8, target/10, inflight4]`，`--steer-governor` 隐含 `enable_brake=True` 与 `obs_inflight=True`。`inflight4` 沿用既有 `inflight_pair` 口径：队列中最近入队的 2 个 PI 展开后 3D 命令的 `(steer, throttle)`（`step(a_k)` 内 append 后返回的观测含最新两条 `[c_k, c_{k-1}]` 的 `steer/throttle`；brake 不进 inflight）。注意这是**最近发出的控制意图**，在训练 `jitter=3` 下不一定等于该步物理上真正被执行的（延迟/随机抽到的旧）命令。C++ gate4 `st.record_action(act[0], 实际 throttle)` 记录的是最近实际发出的两条 steer/throttle（C++ 无客户端显式延迟队列，发出即意图，但两者在抖动步的实际执行内容不同）。
- PI 反馈 `forward_vel` 与 fork staged 语义一致：当前遥测帧有的 `vel/pitch/yaw/roll` 用当前帧值，不用滞后一帧的 vel/姿态（`src/cpp_client/obs.hpp` 已与 fork `_validated_telemetry_updates` 对齐）。
- 奖励公式不变：`--speed-track-reward`（非终止步 `weight*center*track`，`weight=1.0, max_cte=2.5`；终止/truncated 步保留内层奖励）。`TimeLimit` 已移到 `SpeedTrackRewardWrapper` 与 `ActionDelayWrapper` 内侧，因此到达步数上限时内层先产生 `truncated=True`（并写 `info["TimeLimit.truncated"]`），奖励 wrapper 能正确保留截断步内层奖励而不是误写跟踪奖励；ActionDelay 的观测增广与延迟队列语义不变。不叠加 `--speed-bonus`、`--crash-penalty`、`--no-progress-timeout`。
- `TargetTrackCallback` 只读 `infos`（`forward_vel/speed_target/episode/TimeLimit.truncated`），兼容 1D 动作，每 50k 环境步输出 `[SPEEDCMD]` 窗口指标（`mean_speed/target/MAE/lowspeed_frac/crash_rate/ep_len/ep_rew`）。

## 2. 初始化手术（已离线生成，未训练）

- 脚本：`src/steer_only_init.py`；源模型：`outputs/rl_speedcmd_brake.zip`。
- 源 sha256：`578657cabab990b5006cfd18af0d9e6d9bb02a58420442769bcc673d38e4b81e`。
- 产物：`outputs/rl_steergov_init.zip`，sha256：`df127923cda8b66da8414c8308209227fc8ff585506c39cc7709c9fe75b39137`（2026-12-27 按 dt=控制周期修正后重跑手术生成；网络权重与数值不变，zip 内时间戳导致 sha 更新）。
- 完整 JSON 报告：`outputs/rl_export/rl_steergov_init.report.json`；配套 ONNX：`outputs/rl_export/rl_steergov_init.onnx`（sha256 `a955a05f03056cd635c78417eb75fff58bbe3a774f748b62ff15e034a5282755`）。
- 拷贝规则：`action_net.weight` 第 0 行、`action_net.bias` 第 0 行、`log_std[0]`，以及所有形状一致的网络权重（特征提取、mlp policy/value、value_net）逐位保持；1D 动作只保留 steer，原 throttle/brake 输出行不进入新头。新构造 PPO，`optimizer` 为全新冷启动 Adam（`state` 为空，lr 默认记录 3e-4，A 续训由 `--lr 1e-4` 覆盖），`num_timesteps=0`。
- 手术数值：`log_std` 源 `[-0.46569264, -0.1138467, 0.37200642]` → 新 `[-0.46569264]`。固定 512 个观测逐条单点前向校验转向 mean：最大绝对误差 `4.76837158203125e-07`（保存重载后同值），确定性 `predict` 最大差 `4.172325134277344e-07`，阈值 `<1e-6`；价值输出最大差 `0.0`，非动作头共享权重逐位相等，优化器状态条目 init/重载均为 `0`。

## 3. A / B 两臂配方（均新增 1M 环境步）

共同参数：`--algo ppo --sync --state-obs --envs 4 --eval-envs 1 --eval-freq 2500 --steps 1000000 --time-step 0.05 --steer-governor --speed-targets 1.0 1.5 1.8 --speed-track-reward --speed-track-weight 1.0 --action-delay 1 --action-jitter 3 --obs-inflight --seed 1 --train-time-limit 2500`（其余 SB3 超参沿用 `rl_train.py` 默认：`n_steps=512, batch_size=128, gamma=0.99, gae_lambda=0.95, n_epochs=10, ent_coef=0.01`；出生参数沿用默认 lateral=1.0/heading=8.0/nodes 5..245）。

- **A（手术热启动）**：`--resume outputs/rl_steergov_init.zip --lr 1e-4`。`num_timesteps` 从 0 起，续训 `reset_num_timesteps=False` 后 1M 即新增 1M。`rl_train.py` 的 `--lr` 续训覆盖已修为 `override_learning_rate`（同时重建 `lr_schedule` 并更新 optimizer），修复旧代码只改 `model.learning_rate` 导致 SB3 仍按存档 3e-4 `lr_schedule` 训练的问题。
- **B（从头）**：不传 `--resume`，`--lr 3e-4`（从头默认 lr 也是 3e-4，这里显式写死）。

命令模板（**仅预注册，本轮未执行**）：

```bash
# A: 手术初始化 + lr 1e-4（B 先跑或 A 先跑均可；为早停裁决方便建议 B 先跑或交错保存 200k 点）
python3 src/rl_train.py \
  --resume outputs/rl_steergov_init.zip --lr 1e-4 \
  --run-name steergov_a_init --save outputs/rl_steergov_a.zip \
  --algo ppo --sync --state-obs --envs 4 --eval-envs 1 --eval-freq 2500 \
  --steps 1000000 --time-step 0.05 --port-base 9760 \
  --steer-governor --speed-targets 1.0 1.5 1.8 --speed-track-reward --speed-track-weight 1.0 \
  --action-delay 1 --action-jitter 3 --obs-inflight --seed 1 --train-time-limit 2500 \
  > outputs/steergov_a_train.log 2>&1

# B: 从头 1D + lr 3e-4
python3 src/rl_train.py \
  --lr 3e-4 \
  --run-name steergov_b_scratch --save outputs/rl_steergov_b.zip \
  --algo ppo --sync --state-obs --envs 4 --eval-envs 1 --eval-freq 2500 \
  --steps 1000000 --time-step 0.05 --port-base 9780 \
  --steer-governor --speed-targets 1.0 1.5 1.8 --speed-track-reward --speed-track-weight 1.0 \
  --action-delay 1 --action-jitter 3 --obs-inflight --seed 1 --train-time-limit 2500 \
  > outputs/steergov_b_train.log 2>&1
```

说明：
- `--steps 1000000` 是本次新增步数，A 的 init `num_timesteps=0`，两臂 200k 指标均按各自本次训练进度 200k 对齐。续训经 `load_resume_model` 显式传 `seed=args.seed`（SB3 `load` 在 `_setup_model` 前写入 `self.seed` 并 `set_random_seed`），A 训练 seed 为 `--seed 1`，不沿用 init 模型内的 `seed=0`。
- `CheckpointCallback` 每 25k 环境步保存，200k 对应 `outputs/rl_ckpt_steergov_{a_init,b_scratch}/ppo_200000_steps.zip`。
- `EvalCallback` 在随机 `speed_targets` 下每轮只评 3 局，随机目标使 `best_model` 噪声大；**终验主模型预注册为各臂 1M 最终 `--save` 模型**，不用事后挑 `best_model` 替换。若 200k 健康门判失败，该臂不晋级终验（不做事后换点挽救）。

## 4. 200k 健康门（预注册判据）

数据来源：两臂各自训练日志中 200k 环境步处最近一个完整 50k `[SPEEDCMD]` 窗口（`step` 为 200000 的窗口）及前三个 50k 窗口。因两臂 lr 不同，200k 是早中期健康对比而非最终能力对比。

必须同时满足：
1. `ep_len_A(200k窗口) >= 0.90 * ep_len_B(200k窗口)`（直接对应 `A ep_len >= B 90%`）；
2. **无快死**（用现有日志字段量化，不临时换指标）：
   - A 200k 窗口 `crash_rate_A <= max(0.20, crash_rate_B + 0.05)`；且
   - A 在 50k/100k/150k/200k 四个 50k 窗口的 `ep_len` 不出现「200k 窗口低于前三个窗口最大值 30% 以上」的崩落，即 `ep_len_200k >= 0.70 * max(ep_len_50k, ep_len_100k, ep_len_150k)`。

裁决：任一臂健康门失败则该臂标记 `health_200k=FAIL`、不进入终验正式门（仍可留档观察）；A、B 只有健康门结论分开记录，A 通过不要求 B 也通过健康门（B 的 200k 指标只作为 A 的相对参照与 B 自身晋级判据）。

## 5. 终验门与执行协议（预注册，本轮不执行）

主终验口径与既有 SPEEDGOV 正式验收对齐，便于同域对照：
- 导出 ONNX：`python3 src/export_onnx.py --model outputs/rl_steergov_<a|b>.zip --out outputs/rl_export/steergov_<a|b>.onnx`。
- 用 C++ `dkcpp gate4`（独立 `dkcpp` 二进制，不能与任何其它审计/训练并发）：异步 `--ctl-step 20 --speed-governor --speed-target 1.5 --obs-inflight --gov-kp 1.0 --gov-ki 0.5 --gov-dt 0.02 --max-steps 2500`，1D 模型 steering 取 `act[0]`，PI 纵向接管。
- 种子域：8100 域 50 局（`--seed-base 8100 --episodes 50`）+ 8200 域 25 局（`--seed-base 8200 --episodes 25`），各自使用全新有窗 sim 实例串行运行（与既有 SPEEDGOV 正式门同规程）。评测端口建议 9801（两批间按端口清理，严禁 `pkill -f`）。

终验硬门（**合并 75 局主判 + 分域数据同时报告**）：
- `success_rate = 成功局总数 / 75 >= 0.95`（即至少 72/75，72/75=0.96，71/75=0.9467 不过）；
- `crash_rate = 撞车终止局总数 / 75 <= 0.05`（即最多 3/75，3/75=0.04，4/75=0.0533 不过）；
- `mean_speed_all`（按局数加权两批 `mean_speed_all`）在 `[1.45, 1.60]`（含边界）。

解析纪律：必须解析每批 `GATE4_JSON` 原始字段（`success_n/crash_n/n/mean_speed_all`），不能用 C++ 内置 `gate_pass` 代替——`main.cpp` 现有 `gate_pass` 是上一代 `0.80/0.20/[1.35,1.65]` 阈值，本预注册门是 `0.95/0.05/[1.45,1.60]`。`gate4` 测量本身 return 0 不代表过门。

补充报告（不改变上述 1.5 主门裁决）：`--speed-target 1.0` 与 `--speed-target 1.8` 各自 held-out 探针（报告 success/crash/mean_speed/parked，观察多目标训练下的目标泛化，不在事后把非 1.5 目标换进主门）。

口径边界声明：`rl_eval.py` 当前 `--speed-governor` 在外层用 `SpeedGovernor` 默认 `dt=0.02` 计算，若直接给 `--time-step 0.05` 会再次引入 50ms 控制周期配 20ms dt 的失配。因此**本轮预注册的正式终验以 C++ gate4（ctl20 + `--gov-dt 0.02`，dt 与 20ms 控制周期一致）为唯一硬门**；若要做同步 0.05s 伴随评测，必须把伴随控制周期与 dt 配成一致（或在后续任务给 `rl_eval` 加显式 `dt=time_step` 接线），不得把默认 dt=0.02 的 50ms `rl_eval` 结果当同口径对照。

### 训练与 C++ gate4 非逐时序等价声明（域迁移目标）

明确记录：本实验**不宣称、也不假设训练与 C++ gate4 在逐控制步/逐时序上等价**。两者是「域随机化训练 → 部署协议迁移鲁棒性」关系，差异包括：
1. **控制周期与客户端队列**：训练是同步 `--time-step 0.05`（50ms），并叠加客户端显式 `delay=1, jitter=3` 队列；C++ gate4 是异步 `--ctl-step 20`（20ms 量化遥测/协议固有 1 步相位），**无显式 delay/jitter 队列**。两者的动作死时间、每步保持时长和抖动分布不同。
2. **inflight 含义差异**：训练 inflight 是最近两条**发出的 PI 意图命令**（jitter 下不一定是本步被执行的那条）；C++ gate4 无显式客户端队列，inflight 是最近两条**发出的动作**（其内容也由 PI 实时算出，但两者对应的具体执行历史不同）。
3. **积分控制周期（主审已修正）**：`dt` 等于各域控制周期——训练 `dt=0.05`、C++ gate4 部署 `dt=0.02`（`kp=1.0, ki=0.5` 不变），保证单位仿真时间内积分增益一致；这不消除上述动作序列/延迟差异。
4. **episode 时间预算不同**：训练 `train_time_limit=2500` 步 × `0.05s` = **125s 仿真时长**上限；C++ gate4 `--max-steps 2500` 在 20ms 遥测节拍下约为 **50s 控制时长**（2500×0.02s=50s）。因此 gate4 的 2500 步满步 success 只覆盖约 50s 持续驾驶，不等同于训练 125s 满局存活；如需更长部署 horizon，须另加 `--max-steps` 诊断实验，不在本预注册主门事后改阈值或预算。
5. **帧内 forward_vel 更新**：训练与 C++ 均跟随 rebase 后 fork 的 staged `forward_vel`（当前遥测 vel/姿态，缺失字段回退旧值），PI 反馈不使用上一帧速度。

终验结论只能表述为「该域随机训练产物在指定 20ms C++ 部署协议上的迁移表现」，不能表述为「训练与评测时序等价验证」。
