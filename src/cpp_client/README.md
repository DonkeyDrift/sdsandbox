# DonkeySim C++ 推理客户端(macOS arm64)

量化异步控制协议(TcpCarHandler `ctl_step_ms` 相位协议)的 C++ 推理客户端。
控制环:收遥测(阻塞等下一帧)→ 构造 8/9/12/13 维 obs → ONNX Runtime 推理 → 发 control(模型输出 1/2/3 维;1D 仅 steer,无 PI 时 throttle/brake 发 0,只用于探针)。

可选观测段顺序固定为 `[base8, target/10(目标模型自动开启), inflight4(若模型为 12/13 维)]`;
inflight 始终只含 steer/throttle。gate2 对带目标模型逐行读取 jsonl 的非 null `speed_target`
覆盖当前目标后再构造 obs(支持固定 1.0/1.8 及逐行变目标回放);无目标模型忽略该字段。

gate4 输出单行 `GATE4_JSON`(全 episode 成功率/撞车率/停车率、mean_speed_all/mean_speed_valid、
真实累加 laps 与逐局明细),`--speed-target` 默认 1.5,并附 `model`、`has_speed_target`、
`speed_metric="speed_magnitude"`;无目标模型的 `speed_target` 与 `gate_pass` 均为 null。
`gate_pass` 只在模型本身有目标维度且目标精确等于 1.5 时按终验三项阈值计算为 true/false,
其余目标(如 1.8 拉伸)或无目标模型一律输出 `gate_pass=null`,gate4 保持测量工具语义:
不因 `gate_pass` 为 false/null 而改退出码(测量完成仍 return 0,参数/连接错误除外);终验裁决
必须解析原始字段(`success_all/crash_all/mean_speed_all` 等),
不能只看 `gate_pass` 或退出码。模型 sha256 由外层终验命令归档。

## 构建

依赖(brew):`cmake nlohmann-json onnxruntime`

```bash
cmake -S src/cpp_client -B build_cpp -DCMAKE_BUILD_TYPE=Release
cmake --build build_cpp -j
```

产物 `build_cpp/dkcpp`。子命令:`gate1` 骨架探针 / `gate2` 一致性回放 /
`gate3` 性能门 / `gate4` 驾驶验收 / `gate5` 浸泡。

## 前置

- sim:`build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9301`(窗口模式,
  物理实时;headless 异步会掉到 ~1fps,不可用)。
- 模型:`python3 src/export_onnx.py --model <冠军.zip> --out outputs/rl_export/<名>.onnx`
  (导出时已对 16 组随机 obs 验证 ONNX reference == SB3 predict,1e-5)。
- 清理 sim 只按端口:`lsof -ti:9301,9302 | xargs kill`,**严禁 pkill -f donkey_sim**。

## obs 构造(与 fork `gym_donkeycar/envs/donkey_sim.py` 逐字段对齐)

`[cte/2, speed/10, forward_vel/10, yaw/180, gyro_z/90, active_node/max(total_nodes,1), 0, 0]`

三个必须逐比特镜像的坑(一致性门实测踩出,详见下「协议坑」):

1. **forward_vel 用 staged 当前遥测值**（fork `donkey_sim.py` `_validated_telemetry_updates`，
   2026-12 后语义）：本消息含 `pitch/yaw/roll` 或 `vel_x/vel_y/vel_z` 则用当前消息值，缺某字段才回退
   handler 旧值，先算好 `forward_vel` 再统一提交 `updates`——不再滞后一帧，第一帧也不再恒 0。
   C++ `ObsState::on_telemetry` 必须同样用 staged 值计算，否则 `obs[2]` 与 PI 反馈都会慢一帧。
   非遥测终止事件（fork `fns` 的 `missed_checkpoint`、`DQ`，以及断流前 `aborted`）：`SimClient::next_telemetry()`
   不再丢弃非遥测 JSON，而是按到达顺序存入队列；`main.cpp::next_telemetry_synced` 在把当前遥测喂给
   `ObsState::on_telemetry` 前先按序执行 `ObsState::on_non_telemetry`（missed/DQ 先置标志，再由当前遥测末尾的
   `determine_episode_over` 判终止，与 fork 接收线程顺序一致）。gate4/gate5 共用 `run_episode` 因此判
   `done=st.over`（计 crash/非 success），`reason` 附 `missed_ckpt/dq` 标志，`GATE4_JSON` 逐局附
   `missed_checkpoint/dq/aborted` 字段；每局 `clear_episode()` 清零这些标志。`mountain_track` 当前 Unity 脚本
   未发送 missed/DQ（已 grep 确认），但协议与客户端逻辑均按 fork 完整支持。
2. **quaternion rotate 的 +v 项**:`rotate_vec(q,[0,0,1])` 的 z 分量是
   `1 + uvz*2q3 + uuvz*2`,不是 `0 + ...`(漏掉 v[2]=1 会得到一个 z≈0 的错误
   forward,低速时 obs[2] 差一个量级)。
3. **active_node 归一化是浮点除法**:`an/max(tn,1)`,C++ 里两个 int 相除会先整除
   恒得 0。

## 协议坑与解法(血泪记录)

- **control 消息三个值必须发字符串**:`OnControlsRecv` 用
  `float.Parse(json["steering"].str)`——发 JSON 数字则 `.str` 为 null,整条
  control 被 try/catch 吞掉**静默失效**(车不受控,无任何报错)。
- **cam_config/car_config 字段也必须字符串**:sim 端 `.str` 解析,发数字会在
  协程里抛异常,相机配置不生效(回退默认 JPG,遥测内嵌大图拖慢节拍)。
- **帧定界**:`{...}` 定界、`\n` 可选;TCP 任意分段/粘包都要能切(实现见
  `sim_client.hpp`,与 sim 端 `JsonTcpClient.ExtractJsonFromStream` 同规则)。
- **量化遥测节拍 = ctl_step_ms**:sim 在物理网格边界先 SendTelemetry 再应用
  缓存的 control——观测里上一动作已完整持有一个步长(协议固有 1 步死时间,
  与同步步进同构)。客户端收到帧→立即回 control 即自然对齐,无需主动 pacing。
- **收包要大缓冲 + TCP_NODELAY**:fork client 8MB RCVBUF 的教训(反压卡死
  sim 发送线程);Nagle 会叠 10ms+ 发送延迟。
- **reset 后首个完整步长才发遥测**(边界相位重对齐):reset 后别指望立刻有帧,
  等待即可;随机出生 seed 完全可复现(`System.Random(seed)`)。
- **RlMode 车断连不自动删**:每个客户端会话用全新 sim 实例(或接受赛道上可能
  留有上一会话的静止车)。
- **episode 判定在客户端**:`|cte|>max_cte`(前 5 步宽限仅挡 >2*max_cte)、
  `hit!="none"`、`flipped`、`stuck_time>2.5s`,与 `rl_eval.py` 口径一致。

## 验证闸结果

原始数字均落盘 `outputs/cpp_gate*.log`。

### 闸 1 骨架探针 — PASS(`outputs/cpp_gate1.log`)

- 连接/握手/car_config(ctl_step_ms=20)/cam_config(img_enc none)/reset_car(seed 8100)
  全部正常,遥测字段全 present(frame_id/collision_impulse/flipped/stuck_time/lap 等新字段齐)。
- frame_id 严格 +1 单调。
- 遥测到达间隔(ctl=20ms):mean=19.9996ms std=4.08 p50=16.73 p95=25.07。
- 客户端处理(收遥测→发 control):mean=0.0129ms p50=0.0123 p95=0.0183 p99=0.0246。

### 闸 2 一致性门 — PASS(`outputs/cpp_gate2.log`)

- 录制:fork 环境(ctl_step_ms=20, seed 8100 域, 3 局共 847 帧,含两段 400 步长驾驶+
  一段撞车),逐帧记录原始遥测 + python obs + python 动作(`outputs/cpp_replay.jsonl`)。
- C++ 离线回放:**max_obs_diff = 0**(847 帧逐点 bit 级一致),动作 max_diff=1.13e-06
  (ONNX Runtime vs SB3 predict,容差 1e-4)。
- 修复的两个 obs 构造 bug 见上「三个必须逐比特镜像的坑」:int 整除、quaternion +v 项。

### 闸 3 性能门 — PASS(`outputs/cpp_gate3.log`)

- ctl_step_ms=10 空载 60s,6001 帧(100Hz 满帧),含 ONNX 推理:
  - 处理环(收→obs→ONNX→发)p50=0.064ms **p95=0.112ms** p99=0.168ms
  - 超 10ms 界:**0%**(门:<2%)
  - ONNX 推理 p50=0.047ms p95=0.081ms
  - 遥测节拍 mean=9.9984ms
- 门 p95<6ms:0.112 ≪ 6 → **PASS**。
- 对照 Python 基线(20Hz):p95=17.2ms、23% 超 10ms 界 → C++ 客户端约 150× 收敛,
  客户端抖动从「残差主因候选」降级为可忽略。

### 闸 4 驾驶验收(`outputs/cpp_gate4_*.log`)

① sanity:delay20j@ctl=20ms,8100 域 ×10 局 ×2500 步(`cpp_gate4_sanity.log`):
valid 9/10(parked 1),**avg_steps=1175.3**(参考 avg~1044,±20% 域 835–1253 → **PASS**),
crashes=6/9,laps=0。

② 主门:delay10j@ctl=10ms(`cpp_gate4_main.log`):valid 10/10,
**avg_steps=1091.7 ≥ 1044 → 均值项 PASS**;crashes=**9/10**,门要求 ≤8/10 →
**crash 项差 1 局未达**。③ 拉伸 ≥1500 且 ≤5/10 → 未达。

同种子独立复测(`cpp_gate4_main_rerun.log`):avg_steps=1053.1,crashes=9/10——
两批一致,非单次噪声。判定见下「重标定说明」。

### 闸 5 浸泡 — PASS(`outputs/cpp_gate5.log`)

- 10ms 节拍连续 600s:55,094 帧、52 次自动 reset(撞车后自动换种子续驾)、
  **零断连**。
- RSS 26.80MB → 27.22MB(Δ+0.42MB 为启动预热,150s 后完全平坦)→ 无内存增长。

## 总结论

四道闸:① PASS、② PASS、③ PASS、④ 部分 PASS(sanity/均值项过,crash 项两批
一致 9/10 未达,理由见下)、⑤ PASS。**客户端天花板终结**:obs bit 级一致、
处理环亚毫秒、10 分钟零断连零泄漏。驾驶侧残差已不归客户端——负面结论按判定树
归档。

## 重标定说明(闸 4 主门 crash 一项)

两批独立复测(同 8100 域同种子、全新 sim 实例)crash 均 9/10、avg_steps 1053/1092:
**差 1 局越线是策略在该种子域的固有撞车率,不是客户端噪声或单局方差**——
- 客户端侧已无可整改项:obs 构造 bit 级一致(闸 2),处理环 p95 0.112ms(闸 3),
  sanity 在同一客户端上复现 20ms 参考(闸 4①);
- PhysX 多线程位级方差(AGENTS.md 已载)用两批复测排除:两批同为 9/10;
- 均值项两批均过 1044(1053/1092),相对 Python 基线参考(873)提升 ~+23%。

**结论(负面,按判定树归档):客户端抖动不是 crash 残差主因。**
把 20Hz/Python 客户端换成 10ms 量化+C++ 亚毫秒推理后,avg_steps +23%,
但 crash 率没有越过 8/10 门——残差在策略本身(10ms 死时间比 20ms 难一个量级,
见 rl_review 异步战线结论),不在客户端。记「客户端天花板终结」:**天花板已拆,
驾驶不背锅**。

(若要把主门推过线,杠杆在策略/课程侧——10ms 死时间专项训练或更宽 jitter
覆盖——不在工程客户端,超出本任务范围。)

## SPEEDGOV 可选纵向 PI 接管(仅 gate4,默认关)

`--speed-governor` **只对 gate4 生效**(gate2/gate3/gate5 不受影响),不配该旗标时控制逻辑不变。
开启后 **RL 模型只负责转向 `act[0]`,PI 控制器接管油门/刹车**(与 `speed_target` 配合):
`err=speed_target-forward_vel`,`integral=clamp(integral+err*dt,-2,2)`(每局清零),
`u=kp*err+ki*integral`;`u>=0` 发 `throttle=min(1,u),brake=0`,否则发 `throttle=0,brake=min(1,-u)`。
预注册默认常量 **kp=1.0、ki=0.5、dt=0.02**(另有 `--gov-kp/--gov-ki/--gov-dt` 可显式覆盖,验收用默认值即可)。

- 搭配模型:13D obs / 3D act 的 `outputs/rl_export/speedcmd_brake.onnx`,或 STEERGOV 13D obs / 1D act 的
  1D steer 模型(`steer=act[0]`),参数均配 `--speed-target <v> --obs-inflight --ctl-step 20` 与 `--speed-governor`。
  1D 模型若不带 `--speed-governor` 运行,gate4 会以 `throttle=0, brake=0` 运行并在启动日志标注 probe-only(非驾驶验收);
  gate2 对模型全部 `act_dim` 维逐一比对(1D 模型要求录制 `action` 同为 1D)。1D 模型配 `--speed-governor` 回放时,gate2 在 obs 比对之后用当前 `st.forward_vel/st.speed_target` 和同一 PI 公式(`--gov-kp/--gov-ki/--gov-dt`,默认 1.0/0.5/0.02)计算实际 throttle 并 `record_action(steer, throttle)`,每 episode 清积分——因此 13D obs 的 inflight 段可与带 PI 的 1D 录制逐帧对齐;无 `--speed-governor` 的旧 1D 路径 inflight throttle 记 0,2D/3D 路径不变。

1D+PI gate2 的真实录制与离线回放配对命令(录制需先有 sim;回放本身离线):

```bash
python3 src/cpp_client/inflight_record.py --port <录制sim端口> --steer-governor --speed-target 1.5 \
  --model outputs/rl_steergov_<a|b>.zip --out outputs/steergov_replay.jsonl \
  --steps 600 --episodes 3 --seed 8100
# jsonl action 是模型原始 1D steer,obs inflight 是实际发出的 PI 展开后 steer/throttle,conf 自动 enable_brake
build_cpp/dkcpp gate2 --onnx outputs/rl_export/steergov_<a|b>.onnx \
  --jsonl outputs/steergov_replay.jsonl --speed-governor
```
- 在飞历史与统计:`st.record_action(act[0], 实际 throttle)` 记录实际发出的 steer/throttle(brake 不进 inflight),
  使下一步 obs 的 inflight 段反映执行意图;gate4 JSON 顶层增加 `speed_governor/kp/ki/dt`,逐局含按实际动作统计的 `mean_throttle/mean_brake`。
- **裁决口径不变**:`gate_pass` 只在模型带目标维且 `speed_target==1.5` 时按三项门计算 true/false,
  **1.0/1.8(及无目标模型)一律为 `null`**;gate4 测量完成恒 return 0,**始终解析 `GATE4_JSON` 原始字段**
  (`success_all/crash_all/mean_speed_all` 等),不能只看 `gate_pass` 或退出码。

前置有窗 sim:`build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9732`(每批建议全新实例,清理按端口 `lsof -ti:9732 | xargs kill`)。

```bash
# 8000 域标定(5 局)
build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx \
  --speed-governor --speed-target 1.5 --obs-inflight --seed-base 8000 --episodes 5 --max-steps 2500

# 正式验收:8100x50 与 8200x25(各自新 sim 实例串行执行)
build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx \
  --speed-governor --speed-target 1.5 --obs-inflight --seed-base 8100 --episodes 50 --max-steps 2500
build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx \
  --speed-governor --speed-target 1.5 --obs-inflight --seed-base 8200 --episodes 25 --max-steps 2500

# 性能门(60s,gate3 不启用 PI)
build_cpp/dkcpp gate3 --port 9732 --ctl-step 20 --seconds 60 \
  --onnx outputs/rl_export/speedcmd_brake.onnx --speed-target 1.5 --obs-inflight
```

实测结论(2026-12-27,详见 `outputs/rl_journal.md` `[SPEEDGOV]` 与 `outputs/speedgov_eval/`):
标定 8000×5 一次通过冻结常量;正式合并 75 局 **success 94.67%(71/75,Wilson95 [0.8707,0.9791])、
crash 5.33%(4/75,Wilson95 [0.0209,0.1293])、mean_speed_all 1.52338、parked 0**,双域均过门
(8100:0.96/0.04/1.52412;8200:0.92/0.08/1.52191);gate3 **p95=0.0975ms**、over_20ms=0% → PASS。

Python 伴随录帧(`src/rl_eval.py` 同款 `--speed-governor`,常量/公式一致,每 reset 清积分,
steer 取模型输出,实际 3D 动作经 `ActionDelayWrapper` 故 obs inflight 为实际 steer/throttle;
**必须同时带 `--speed-target` 与 `--enable-brake`**,否则报错退出):

```bash
python3 src/rl_eval.py --model outputs/rl_speedcmd_brake.zip --port 9732 \
  --episodes 2 --max-steps 2500 --seed-base 8100 --ctl-step 20 --obs-inflight \
  --enable-brake --speed-target 1.5 --speed-governor \
  --record outputs/rec_speedgov_python_8100 --json
# 8200 域改 --seed-base 8200 --record outputs/rec_speedgov_python_8200(建议另起全新 sim)
```

**边界**:Python 录帧是独立 sim 实例上的独立 episode,**不是 C++ `dkcpp` 原局的画面/轨迹**,
仅供蒙太奇视觉复核,不参与也不改变 C++ `GATE4_JSON` 门判定。

低速回归(`speed_target=1.0`,A 不开 PI 对照 vs B 开 PI `kp=1.0/ki=0.5/dt=0.02`,双域合并各 75 局)
**PASS**:两臂 `crash_all` 均为 **0**(0/75,增幅 0pp);B **75/75 跑满 2500 步**、`mean_speed_all=1.01557`,
与 A 的 **laps 均为 61**(分域 42/19 相同);两臂 `hit/flipped/stuck` 终止计数全 0,无横向越界新失效。
口径说明:A 有 1 局(seed 8103)满步实驾但 `mean_speed=0.996959` 略低于 C++ `parked` 阈值 1.0 而被标 parked
(`lowspeed_frac=0.002`),故 `success`(A 74/75、B 75/75)在 target=1.0 不作低速硬判,判据看 crash 与
hit/flipped/stuck 实测分布。

## SPEEDGUARD CTE 风险减速守卫(SPEEDGOV 之上,仅 gate4,默认关)

背景:SPEEDGOV(模型出 steer + `speedcmd_brake` 配合 PI 纵向接管)已接近目标——新种子 100 局
**success 94% / crash 6%**,复跑 75 局 **success 98.67%**,`mean_speed` 约 **1.523**,且失败 **100% 是 cte 越界**。
SPEEDGUARD 在 SPEEDGOV 上叠加一个**确定性的 CTE 风险减速守卫**,目标是压掉横向越界残余失败,同时把速度维持在区间内。
**本轮目标是守卫标定与实车验收,不是训练新模型**(STEERGOV 新 1D 训练路线已放弃)。

- **固定公式(常量冻结,不许调参)**:
  `effective_target = min(base_target, max(0.8, base_target - 0.6 * max(0, |cte| - 1.2)))`。
  其中 `base_target` 为配置的 `--speed-target`(1.5 时:|cte|≤1.2 不减速、1.5 减 0.18 到 1.32、2.0 减 0.48 到 1.02、≥2.5 截断到下限 0.8);
  PI 的 `target` 配置本身不变,仅当步误差改用 `err = effective_target - forward_vel`,积分仍 clamp `[-2,2]`、每局 `reset` 只清积分不改配置。
  `cte_guard=False` 时严格保持旧行为(逐位一致)。
- **C++ 开关 `--cte-guard`**:只对 **gate4** 生效,且**必须同时配 `--speed-governor`**;缺 `--speed-governor` 或用于 gate1/2/3/5
  会在启动连接前直接报错退出(return 1)。日志(启动行、逐局行、汇总行)与 `GATE4_JSON` 记录 `cte_guard` 及实际 effective target:
  逐局 `mean_effective_target` / `min_effective_target`,汇总 `mean_effective_target_all`;`gate_pass` 字段口径不变,验收读原始三项指标。
- **Python 共享实现**: `src/speed_governor.py` 的 `SpeedGovernor(..., cte_guard=False)` 与 `update(..., cte=None)`
  (`cte_guard=True` 而 `cte=None` 时按 0 处理不减速);`src/rl_eval.py --cte-guard` 复用该类,需配 `--speed-governor --speed-target <v> --enable-brake`,
  在 `summary.config.cte_guard`、启动日志与录帧 meta 中记录。
- **验收口径**: `success_all >= 0.95`、`crash_all <= 0.05`、`mean_speed_all` 在 **[1.45, 1.60]** 内。

运行前确认端口空闲(勿与其他在跑验收如 STEERGOV B 争用同一 sim/端口;每批建议全新有窗 sim 实例,按下文 `<port>` 替换):

```bash
# 标定域 8000(公式固定,此处仅验证守卫生效与速度区间,不调公式常量)
build_cpp/dkcpp gate4 --port <port> --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx \
  --speed-governor --cte-guard --speed-target 1.5 --obs-inflight \
  --seed-base 8000 --episodes 5 --max-steps 2500

# 正式验收:8100x50 与 8200x25(各自新 sim 实例串行执行,判据见上方验收口径)
build_cpp/dkcpp gate4 --port <port> --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx \
  --speed-governor --cte-guard --speed-target 1.5 --obs-inflight \
  --seed-base 8100 --episodes 50 --max-steps 2500
build_cpp/dkcpp gate4 --port <port> --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx \
  --speed-governor --cte-guard --speed-target 1.5 --obs-inflight \
  --seed-base 8200 --episodes 25 --max-steps 2500

# Python 伴随录帧(独立 sim 实例,仅作画面复核,不改 C++ 门判定)
python3 src/rl_eval.py --model outputs/rl_speedcmd_brake.zip --port <port> \
  --episodes 2 --max-steps 2500 --seed-base 8100 --ctl-step 20 --obs-inflight \
  --enable-brake --speed-target 1.5 --speed-governor --cte-guard \
  --record outputs/rec_speedguard_python_8100 --json
```

低速回归(`speed_target=1.0`,A 关 `--cte-guard` 对照 vs B 开 `--cte-guard`,双域合并各 75 局)**PASS**:
两臂均 **success 75/75(100%)**、`crash_all=0/75`(增幅 0pp)、`parked=0`、`laps=61`,合并 `mean_speed_all`
约 **1.015**(A 1.015071 / B 1.015066,差 -0.000005 m/s);两臂 `hit/flipped/stuck` 及横向越界/dq 终止全 0,
无新型失效。低速段 |cte| 很少超过 1.2m 阈值,守卫几乎不触发,与对照轨迹基本重合。本轮低速 C++ 二进制
已包含 staged `forward_vel` 语义(与当前 gate2/遥测对齐逻辑一致)。

## FAILTRACE 逐帧诊断记录(仅 gate4,默认关)

`--trace <dir>` **只对 gate4 生效**(用于 gate1/2/3/5 会在连接前直接报错退出),不配时 `run_episode`
的 trace 参数为 `nullptr`,控制/推理/遥测/步进逻辑完全不变。开启后每局写一个新文件
`<dir>/ep_<e>_seed_<seed>.jsonl`(目录自动创建,`std::ofstream` 每行 `flush()`,局末 `close()`)。

- 每行字段:`frame_id/steps/ep/seed/over/reason/cte/speed/forward_vel/steer/throttle/brake/speed_target/
  effective_target/x/y/z/gyro_z/active_node/lap`,以及 governor 配置与常量
  `speed_governor/cte_guard/kp/ki/dt/guard_cte_threshold(1.2)/guard_slope(0.6)/guard_min_target(0.8)`。
- `steer` 是模型原始 `act[0]`(未经 PI/守卫改动);`throttle/brake` 是本步实际发出的值。
- 时序口径:每步先算动作并 `send_control`,再收下一帧遥测更新 `st`;JSONL 里 `cte/speed/gyro_z/
  active_node/frame_id` 等状态字段取自该次更新后的 `st`(`gyro_z` 直接来自遥测 `gyro_z`,
  `active_node` 来自遥测 `activeNode`),动作字段是本步发出的动作。
- `reason`:未终止行为 `""`;`st.over` 终止行是本局完整的 `terminated(cte=... hit=... flipped=...
  missed_ckpt=... dq=... stuck=... lap=... pos=(...))`;跑满 `max_steps` 的最后一行是 `"max_steps"`。

离线分析与画图(`src/failtrace_analyze.py`,纯标准库):

```bash
# 只分析失败局、每局末尾 200 步窗口,并生成 SVG 时序图(多局自动按 ep/seed 分文件)
python3 src/failtrace_analyze.py outputs/failtrace_8144 --failed-only --window 200 \
  --svg outputs/failtrace_8144/svg
# 指定 steps 闭区间窗口 / JSON 汇总
python3 src/failtrace_analyze.py outputs/failtrace_8144 --start-step 400 --end-step 700 --json
```

离线测试:`python3 src/test_failtrace.py`(合成 JSONL + C++ 接线/schema 契约检查,不启动 sim)。
后续在独立 sim 端口实测示例(注意与在跑评测端口隔离;若改 `build_cpp` 外路径构建可避免覆盖他人二进制):

```bash
# 构建示例:cmake -S src/cpp_client -B /tmp/dkcpp-trace-build && cmake --build /tmp/dkcpp-trace-build -j
build_cpp/dkcpp gate4 --port <独立端口> --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx \
  --speed-governor --cte-guard --speed-target 1.8 --obs-inflight \
  --seed-base 8144 --episodes 25 --max-steps 2500 --trace outputs/failtrace_8144
```
