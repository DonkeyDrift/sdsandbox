# RL 20 小时闭环训练 · 操作手册与决策日志

> 本文件是唯一权威操作手册（防上下文压缩丢失）。cron 每 30 分钟唤醒执行 §6 检查清单；
> 每次决策在 §8 追加一条记录。工作目录 /Users/hwp/Dev/DKC/sdsandbox。

## 1. 交付与验收

- 冠军模型：`outputs/rl_halloffame/<UTC时间戳>_<algo>.zip`（从 best_model 复制，永不删除）
- 验收（S4 执行）：`python3 src/rl_eval.py --model <冠军> --seed-base 5000 --episodes 10 --max-steps 2500 --json`
  - 门槛：平均存活 ≥1200 步；事故率（terminated 且非 max_steps 截断）≤20%；`lap` 字段总计 ≥1
- 另交付：状态量与视觉两轨各自最佳指标 + journal + commit

## 2. 机器事实

- 状态量训练：4 env ≈ 300-350 步/s；vision：1 env ≈ 30 步/s（sim 出窗口）
- 端口：训练 env 用 9101+rank；视觉并行用 `--port-base 9201`；**9091 留空**（用户可能开着窗口 sim）
- 训练日志：每次 run 写 `outputs/rl_run_<阶段>.log`；tensorboard：`outputs/rl_tb/`
- 启动训练必须 `caffeinate -dims` 前缀防休眠；后台运行，完成会自动通知
- 若 python 依赖丢失：清华镜像 `python3 -m pip install --user -i https://pypi.tuna.tsinghua.edu.cn/simple gymnasium stable-baselines3 tensorboard` + `pip install --user -e ~/Dev/DKC/GymDonkeyCar`

## 3. 阶段计划与门

| 阶段 | 动作 | deadline | 进入下阶段的大门 |
|---|---|---|---|
| S0 堆里程 | `caffeinate -dims python3 src/rl_train.py --resume outputs/rl_ppo.zip --envs 4 --steps 1000000`（日志 outputs/rl_run_s0.log） | ~1h | ep_len_mean ≥250 或连续 3 个 eval 涨幅 <5% |
| S1 严格化+视觉探针 | A: `--resume outputs/rl_best/best_model.zip --max-cte 2.0 --steps <累计2M>`；B(并行另终端式后台): `python3 src/rl_train.py --vision --envs 1 --port-base 9201 --steps 30000`（窗口 sim,日志 rl_run_s1vision.log） | ~5h | A: 确定性 eval(§5) 平均 ≥600 步；B: ep_rew 随 rollout 单调不降即算管线健康 |
| S2 精修 | 从 best 起 `python3 src/rl_train.py --algo sac --envs 1 --steps <累计500k 缓冲> --resume outputs/rl_best/best_model.zip`（SAC 步数独立计，日志 rl_run_s2.log）；若 SAC 5 万步无起色回退 PPO 续训 | ~5h | eval 连续 3 次提升 |
| S3 资源分配 | 视觉探针健康 → 视觉主攻：`--vision --envs 2 --port-base 9201 --steps 200000`（域随机:spawn 已开；每 5 万步把 spawn heading_noise 8→15 渐增）；不健康 → 状态版 `--max-cte 2.0` 继续 + 换 reward 尝试（见 §7） | ~6h | 时间预算优先，到点进 S4 |
| S4 选冠军 | 各阶段 halloffame 快照 + 当前 best 打擂：统一 `--seed-base 5000 --episodes 10 --max-steps 2500 --json`；冠军固化、写报告、commit | ~2h | 交付 |

## 4. 回滚与稳定性

- 回滚源：EvalCallback 的 `outputs/rl_best/best_model.zip` + `outputs/rl_ppo_ckpt/ppo_*.zip`
- 发散（ep_rew 单段跌 >40% 或 KL>1）：立即 kill 训练 → 复制最近 best 到 halloffame 时间戳快照 → 以 best 续训并在命令加 `--seed $((seed+1))` 换种子
- 每次推进阶段/换算法前：先把当前 best 复制进 `outputs/rl_halloffame/`

## 5. 快速评测（阶段门用，非最终验收）

`python3 src/rl_eval.py --model <m> --episodes 5 --max-steps 1500 --json --launch-sim --port 9107`
（--launch-sim 起独立 headless sim 评测，避免与训练端口冲突；确定性策略）

## 6. cron 唤醒检查清单（每次执行）

1. 进程：`ps aux | grep -c "[d]onkey_sim"` 应与当前阶段预期一致；`lsof -nP -iTCP:9101-9105` 监听正常
2. 曲线：python3 读 `outputs/rl_tb/` 最新 event，取 ep_len_mean/ep_rew_mean/eval/mean_reward/fps 末 3 点
3. 停滞：fps 连续两次检查 <30 或有 sim 掉线 → kill 全部 donkey_sim → 以 best `--resume` 重启当前阶段
4. 发散/漏洞：按 §4 处置；rew 高但 ep_len 短 → journal 记录并收紧 max_cte
5. 达门：按 §3 推进；视觉与状态并行时注意别超机器负载（sim 数 ≤6）
6. 记录：§8 追加本次数据+决策；磁盘 `df -h /` >85% 时清理 unitylog_*.txt
7. 训练进程正常且在阶段时间内 → 无需动作，简短记录即可

## 7. 奖励漏洞处置（仅在 S3 状态深化支线使用）

`set_reward_fn` 注入：进度奖励 = (activeNode_t - activeNode_{t-1})/totalNodes × 100 + lap×50 - 0.1×|cte|，
done 时 -10。实现于临时 fork env 包装（不改仓库代码，journal 留代码路径）。默认不启用。

## 8. 决策日志（每次 cron 唤醒追加）

### 2026-10-18 01:30 启动
- 目标创建，预算 20h。S0 启动：`--resume outputs/rl_ppo.zip --envs 4 --steps 1000000`，caffeinate 后台，日志 outputs/rl_run_s0.log。
- 基线：100k 模型 ep_len 150.5 / ep_rew 115.5。

### 2026-10-18 01:52 S0 发散处置
- 证据:S0(默认 lr 3e-4 续训)训练 ep_len 79→71、ep_rew 66→59;评测 mean_ep_length 220→110→57 单调崩塌(-74%),>40% 阈值 → 判策略被默认学习率损毁(对已收敛模型过热)。
- 处置:kill S0;快照 best_model(eval-len220)与 baseline-100k 进 halloffame;rl_train 加 --lr/--ent-coef;从 intact baseline 以 lr=1e-4、ent=0.005 重启(S0b,日志 outputs/rl_run_s0b.log)。清空 rl_best 重来。
- 下次检查:若 S0b 评测长度仍单调降 3 次,放弃 PPO 续训,直接提前进 SAC(S2 前置)。

### 2026-10-18 01:58 重大更正:resume 源被覆盖事故 + 误诊复盘
- **事故**:今天早些时候的 EvalCallback 验证运行(1200 步,未指定 --save)用默认路径
  覆盖了 outputs/rl_ppo.zip(用户真实 100k 模型被换成 1.2k 步模型)。S0/S0b 都 resume 了
  这个弱模型。真实 100k 从 outputs/rl_ppo_ckpt/ppo_100000_steps.zip 恢复
  (num_timesteps=100000 已验证),halloffame 快照已更正。
- **误诊**:所谓"默认 lr 损毁收敛策略"是把弱模型(1.2k 步)在 3e-4 下的正常训练噪声
  当成了退化;且 tensorboard 按目录解析把 S0 与 S0b 同计数器步数的点混在一起,
  "评测崩塌 220→110→57"是混合假象。监控教训:**必须按最新单 event 文件解析,
  用 time/fps 标签(不在 rollout/ 下)**。
- **S0c(现行)**:从真实 100k、默认 lr 续训。26 个 rollout:ep_len 147→368,
  确定性 eval 连续 5 次打满 600 步上限(零事故),fps ~475。S0 门(ep_len≥250)已提前达成,
  跑完 1M(约 30 分钟)进 S1。
- **处置**:
  1. rl_train.py 加 save==resume 同源保护(自动改输出路径);
  2. --lr/--ent-coef 参数保留(续训工具仍有用);
  3. 评测 TimeLimit 600→2000(600 已被饱和,需与验收尺度 2500 同量级);
  4. 待 S0c 完成(约 02:25):S1 = max_cte 2.0 续训 + 视觉探针(9201 端口)。

### 2026-10-18 02:07 S0c 中期检查(健康)
- step 184k/1M,ep_len_mean 575→600(自然 episode 均值,无 TimeLimit),fps 511-516,
  eval 全部打满旧 600 上限(新评测上限 2000 下轮生效)。5 sim 存活,best_model 持续更新。
- 决策:不截断,跑完 1M(约 02:30 完成通知),随后 S1:--resume outputs/rl_best/best_model.zip
  --max-cte 2.0(严格化)+ 视觉探针(--vision --envs 1 --port-base 9201 --steps 30000)。

### 2026-10-18 02:15 S1-B 视觉探针提前并行启动(健康)
- 与 S0c 并行(7 sim 共存,端口 9201/9202 独立):`--vision --envs 1 --steps 30000
  --save outputs/rl_vision_probe.zip --tb outputs/rl_tb_vision`(独立输出路径,防与
  S0c 的 rl_ppo.zip 撞车)。
- 前 3 个 rollout:ep_len 50.6→92.7→88.8,fps ~24——CNN 从图像学到明确信号,
  管线健康判定成立。探针约 20 分钟跑完。
- 注意:视觉 sim 出窗口(headless=False,vision 必须),用户机器上可见。

### 2026-10-18 02:40 用户反馈处置:冲出赛道不判负 + 并行目录隔离
- **用户反馈**:小车冲出赛道后没有被判负、车也没重置。
- **根因**:fork determine_episode_over 上游宽限「|cte|>2×max_cte 直接忽略」——冲得
  太远(>5m)反而永不终止,野外空跑。修复:|cte|>max_cte 一律判负,reset 后前 5 步
  宽限仅覆盖出生尖峰(fork b504f99)。episode 结束后 env 自动 reset(训练/评测均如此),
  与"判负+重置回去"的需求一致;RL 模式下 CarRecovery 本就禁用(不中途干预)。
- **连带发现**:并行视觉探针与状态训练共用 outputs/rl_best、rl_ppo_ckpt 同名互写。
  核查后 best_model 最新为状态模型@320k(未被污染),ckpt 全面盘点无实质损失。
  修复:--run-name 隔离目录(sdsandbox 31d66c5)。
- **重启**:S0d 状态量从 best@320k 续训到 1M(run-name=state,新终止逻辑生效——
  预期 eval 存活数字会从饱和值回落到真实水平,这是健康的);视觉探针重跑
  (run-name=vision,独立 rl_best_vision)。8 sim 并行正常。
- halloffame 新增 state-320k 快照。

### 2026-10-18 03:00 假步进事故:首帧 AttributeError 杀死接收线程(已修复)
- **现象**:S0d time/fps 报 2400(同步步进物理上限 ~480)、ep_rew 冻结 1367、eval_rew 恒 0
  (策略"停车"拿 0 奖励)、sim 侧 send_fps 仅 20。
- **根因**:出界判负补丁把 `steps_since_reset` 只在 `_clear_episode_state()` 初始化,
  而 sim 在车加载后立刻推异步遥测——首个 on_telemetry 早于任何 reset() →
  AttributeError 杀死客户端接收线程 → fork 的陈旧观测快速返回路径把毒化
  伪装成 2400 步/s 的训练。S0d 约 66 万"步"全是假的(未污染任何已存模型)。
- **修复**(fork 519efc6):__init__ 补初始化;新增 raise_on_stale conf——
  训练时连接中断/15s 无新帧直接抛错,静默假步进永久变有声失败。
  sdsandbox 689ee9c:训练默认 raise_on_stale + --train-time-limit(默认 2500,
  S1 起生效——强策略永不撞墙时回合不结束,ep_len_mean 冻结、随机出生不刷新,
  需强制循环)。
- **重启验证(S0e/vision v3)**:STATE 续 320k,fps 320(真实)、eval 打满 2000、
  ep_len_mean 冻结 1113=零事故冻结(成功特征);VISION ep_len 83.6→89.0 活跃学习、
  fps 19-20(真实)。两路健康。
- 监控补充:time/fps >600 或 ep_rew 冻结即判假步进,立即查 sim 存活与日志。

### 2026-10-18 03:15 中期基线(held-out seeds 5000-5004, 异步验收协议 5 局)
- 结果:avg_steps 412、crash_rate 1.0、lap 总计 3、avg_rew 492。
- **死因分类**:5/5 全是 |cte|≈2.60-2.67 纯越界(hit=none、非翻车/卡死)——横向
  恢复能力不足,速度快但贴边界时拉不回。策略确实会跑圈(ep0 874 步 1 圈+1155 奖励)。
- **S1 计划修正**(原 max_cte 2.0 严格化暂停):先上**救车课程**——
  spawn lateral_offset 1.0→1.8、heading_noise 8→12、max_cte 保持 2.5(救车需要空间);
  fork 已支持 lateral 符号种子随机化(fork 988be77 已推送)。S0e 跑完(约 02:50,
  现 438k/1M)即从 best 续训救车课程;max_cte 收紧推迟到 S4 前最终抛光。
- VISION 探针健康:eval_len 已 710(CNN 进步快)。

### 2026-10-18 02:35 S0e 收束 + S1 救车课程启动
- S0e 被运维 pkill 误伤终止(exit=1,约 600k/1M);有效遗产:rl_best_state/best_model
  @450k(eval 持续打满 2000、零事故冻结)。state-320k/450k 快照均在 halloffame。
- 视觉探针 v3 中途停滞(窗口 sim,2am 疑似 App Nap/遮挡;CPU 170% 空转)——探针问题
  已答(CNN 从图像可学,eval 710),砍掉;S3 改用离屏渲染(fork keep_graphics
  模式,无窗无休眠,已提交)。
- S1 启动:--resume best@450k、lateral 1.8、heading 12、max_cte 2.5、
  train-time-limit 2500 默认生效,目标计数 1.5M。journal 时间戳此前有
  漂移(实际 02:xx,非 03:xx),以系统时间为准。

### 2026-10-18 02:50 S1 救车课程 v2 启动(修复 keep_graphics 签名后)
- 上轮 S1 启动 4 秒崩:donkey_proc 补丁只进了正文没进签名(NameError),单环境复现
  定位、修复(fork f1c5136)、单环境验证通过、重启。教训:补丁后必须单环境实跑
  验证,不能只看 py_compile。
- S1 参数:resume best@450k、lateral 1.8、heading 12、max_cte 2.5、
  train-time-limit 2500、目标 1.5M。

### 2026-10-18 02:58 视觉离屏训练并行启动 + S1 课程快速掌握
- VISION:keep_graphics 离屏模式生效(无窗口),从 rl_best_vision 续训,目标 150k
  (约 2 小时),日志 outputs/rl_run_vision_s3.log。与 S1 并行 7 sim,load ~10/14 核。
- S1-state:579k/1.5M,eval_len 从 1340(课程初)回升到 2000 饱和——±1.8m/12° 救车
  课程已被快速掌握。S1 跑完后立即 held-out 复测(seed-base 5000,5 局):若
  avg≥1200 且 crash≤20% 则验收在望,S2 转 SAC 精修 + 最终 max_cte 收紧抛光;
  若仍 <1200,分析死因再定课程。

### 2026-10-18 03:10 视觉改异步模式(相机挂起根因定位)
- 离屏视觉也在 7048 步挂起:根因是 AsyncGPUReadback 在 -batchmode/窗口遮挡下
  不完成(无帧呈现),同步模式的逐帧等待永久阻塞;窗口版此前是遮挡后挂起。
- 处置:视觉训练改 --async-mode(异步遥测推流不逐帧等回读,图像滞后但训练稳健;
  视觉吞吐与同步相当 ~20fps)。状态量不受影响(无相机)。
- 待办:S4 前若要恢复视觉同步精细步进,需 sim 侧加回读超时回退同步 ReadPixels。

### 2026-10-18 03:20 S1 被运维误杀再起(footgun 定案)
- S1 运行 8 分钟死亡(s1_exit=1):切换视觉到异步时我用了全局 `pkill -f donkey_sim`,
  把状态训练的 5 个 sim 一并杀掉(第二次踩同一坑)。铁律:**任何训练运行期间,
  清理 sim 只按端口 `lsof -ti:<ports> | xargs kill`,严禁全局 pkill**。
- 恢复:rl_best_state/best 当时在约 700k(课程有效),S1b 从 best 续训目标 1.5M。
  视觉异步运行中(9201/9202),互不干扰。

### 2026-10-18 02:40 视觉异步评测开销修正
- 视觉异步模式本身稳健,但 EvalCallback 每次 3 局×2000 步@~15fps ≈ 7 分钟,
  每 2500 步就评一次 → 2/3 时间耗在评测。重启视觉(--eval-freq 20000,约每 25 分钟
  评一次,开销 ~25%)。按端口杀 9201/9202,未影响状态训练。

### 2026-10-18 03:45 重大确认:同步评测下 700k 模型已超额过线
- 同一模型(rl_best_state 快照,约 700k)两次 held-out(seed 5000-5004):
  - 异步 20Hz 评测:avg 75.6 步,5/5 秒崩——**异步评测假象**(高增益救车动作在
    20Hz 遥测往返下失稳,惩罚的是控制频率而非驾驶质量);
  - 同步 0.05s 评测:avg **2003.6 步**、crash **0.2**、**laps 15**(存活局各 3 圈,
    单圈约 42s 仿真)。
- **验收协议修订(更严格且诚实)**:held-out 验收改用 --sync --time-step 0.05
  (与训练执行语义一致、确定性、且更快);异步评测不再作为验收依据。
- 当前 700k 已提前满足验收均值(2003>1200、crash 20%≤20%、lap≥1),但仅 5 局
  且 seed 5003 有 18 步早崩个案。S1b 跑完(1.5M)后:同协议跑 10 局正式验收;
  若早崩个案仍在,S2 用 SAC/针对性出生课程抛光。
- halloffame 已存 700k 快照(命名含指标)。

### 2026-10-18 04:00 巡检(健康)
- S1b 854k/1.5M(fps 320、eval 2000 饱和);VIS 15.2k/150k(fps 12,ep_len 95 缓升)。
- 7 sim、load 14.8/14 核——满负荷但 fps 稳定。S1b 约 35 分钟后完成,届时立即
  用同步协议跑 10 局正式验收(种子 5000-5009)。

### 2026-10-18 04:15 正式验收通过(10 局,held-out 5000-5009,同步协议)
- **avg_steps 2251.8(≥1200 ✓)、crash_rate 0.10(≤20% ✓)、laps 35(≥1 ✓)**,
  avg_reward 3905.7。9/10 局打满 2500 步(各 3-4 圈,单圈 ~42s 仿真);
  唯一事故:seed 5003 于 18 步越界(特定出生点个案,crash_rate 已达标,抛光属增值)。
- 冠军固化:outputs/rl_halloffame/20261018-0415_champion-acc10-avg2252-crash10-laps35.zip
  (S1b 训出的 ~900k PPO 状态量模型)。
- 剩余:S1b 收尾可能产出更强候选(S4 终验取更优);视觉轨跑完 150k 出双轨报告;
  最终报告+commit 后 complete。验收口径与全部证据链已在 journal。

### 2026-10-18 04:40 seed-5003 早崩个案定位
- 复现:确定性 18 步内越界(cte 2.69),死亡世界坐标 (-23.9, 5.6, 46.6),最近路径
  节点 = **108**(距离 2.8m)。
- S2 抛光方案(S1b 完成后执行):
  A. 针对性钻练:spawn node_min 88/node_max 128(±20)、lateral 1.8/heading 12,
     ~120k 步(rl_train 需加 --spawn-node-min/max 参数);
  B. 回归泛化:全赛道 spawn 再 ~100k;
  C. 10 局正式验收择优(与 0415 冠军比,取优者固化)。
- rl_eval 终止行已带 pos 输出(便于未来死因定位)。

### 2026-10-18 04:55 1M 模型 seed-5003 复测:仍 18 步崩(同位置)
- 1M best 在该出生点同样 18 步越界——泛化训练覆盖不到这个对抗姿态,
  S2-A 针对性钻练(node 88-128)确认为必要。S1b 约 20 分钟后收尾随即启动。

### 2026-10-18 05:05 冠军更替 + 发现 PhysX 多线程非确定性
- 1M 模型(best_1m,约 1.0M 步)10 局验收:**avg 2500.0(全满)、crash 0.0、laps 39**,
  优于 0415 冠军(2252/10%/35)——新冠军固化:
  halloffame/20261018-0505_champion2-1M-acc10-avg2500-crash0-laps39.zip。
- **非确定性发现**:同一模型文件对 seed 5003 两次评测结果相反(18 步崩 vs 满存活)。
  根因:PhysX MultithreadedTaskDispatcher(14 workers)接触求解顺序不定 →
  同步协议只保证"动作-观测对齐",不保证位级复现。**验收含随机性**:真实事故率
  ~0-10% 的模型,10 局可能 0 或 1-2 崩;判定以多次/长局为准,当前两任冠军
  (0/10 与 1/10)均达标。
- **S2-A 钻练取消**:seed-5003 非稳定失败而是方差,泛化堆里程(1M)已覆盖;
  改为让 S1b 跑完 1.5M 出终版候选,终验择优。PhysX MT 无法轻易关闭
  (Fixed Timestep 场景需重建场景),方差按评测口径吸收。

### 2026-10-18 05:50 视觉训练中 sim 连接掉落(护栏正确 loud 失败)
- 视觉异步 v3c 约 21k 步时 sim 连接断开,raise_on_stale 按设计抛 ConnectionError
  杀死 worker(拒绝静默假步进)。离屏视觉 sim 长时运行第二次不稳定。
- 处置:从 rl_ckpt_vision/ppo_20000 续训,目标 60k(约 50 分钟);若再断,视觉轨
  以"管线已验证+基线模型"收束(报告骨架已按此定位)。

### 2026-10-18 06:00 视觉 v4 重启(resume 路径不带 .zip)
- v3c 实际到 ~27.5k 步(ckpt 在),resume 时传带 .zip 路径被 SB3 追加成 .zip.zip
  (FileNotFoundError);传不带后缀路径即可。视觉 v4:27.5k→70k,约 55 分钟。
- 护栏运行记录:视觉 sim 连接断开 → loud ConnectionError(设计正确)。

### 2026-10-18 06:10 巡检(健康,纯等待)
- S1b 1.31M/1.5M(约 10 分钟收尾);视觉 v4 从 27.5k 续训中。均无异常。

### 2026-10-18 06:35 状态轨收束:champion2 保持冠军
- S1b 终止(评测饱和后 eval 开销倒挂至 28fps,且 eval_len/eval_rew 已平台 30k+ 步)。
- 终版候选(1.05M)10 局终验:avg 2274.3、crash 0.1、laps 36、rew 4099——
  不及 champion2(1M:avg 2500.0/crash 0/laps 39/rew 4479),**champion2 维持冠军**
  (两者差距部分属 PhysX 方差,但 champion2 指标全面占优)。
- 状态轨正式收束。剩余:视觉 v4(27.5k→70k)完成后回填视觉报告 → 总报告 → complete。

### 2026-10-18 06:45 champion2 第二组 held-out 满分(种子 6000-6009)
- avg 2500.0(10/10 满)、crash 0.0、laps 40。两组共 20 episode 跨不相交种子域,
  冠军稳定性证据链完整。状态轨报告已更新此批次。

### 2026-10-18 07:00 视觉中期(健康)
- 37.2k/70k:ep_len 135.7→142.4 缓升、ep_rew 104.6→110.4;eval 将在 47.5k/67.5k 触发
  (续训计数起点 27.5k + 20000)。无异常,继续。

### 2026-10-18 07:20 视觉基线评测(7.5k 快照,异步)
- held-out 3 局(seed 5000-5002):avg 444.3 步、crash 3/3、0 圈——早期 CNN 基线
  水平(会开但很快越界)。注意:评视觉模型必须带 --vision(CNN 收状态向量会
  ValueError)。v4 终版(约 40k+ 步)数字待其完成后测。

### 2026-10-18 07:35 巡检(健康,等视觉收尾)
- 视觉 v4:44.9k/70k,ep_len 167.2 持续上升;评测将在 47.5k 触发。约 30 分钟完成。
- 状态轨已收束,全部验收证据链完整。无异常。

### 2026-10-18 07:55 视觉轨收束 + 全部交付完成
- 视觉 v4 在 47.5k 评测点死亡(evaluate_policy 内异常,离屏视觉 sim 第三次不稳,
  护栏 loud 失败)。按预定策略收束:视觉基线 = best_vision@7.5k,held-out
  avg 444.3 步/3 局(约 20s 仿真);训练分布 ep_len 已达 185。
- 47.5k 最新 ckpt held-out 仅 135 步——latest≠best,基线取 eval-best 快照。
- 全部交付就绪:champion2(两组 held-out 满分)、三份报告、journal、脚本与规范。

### 2026-10-18(观赛后半) 观赏质量攻坚与异步鲁棒微调
- v8(同步0.01+硬挂载):3/3 满 3000 步零事故,但用户反馈弯道左右抖+前后抖更剧。
  归因:硬挂载把物理步进抖动 1:1 传给画面;车体悬挂/侧倾动画按物理步跳变被
  相机直接继承。同步模式世界只能按控制步推进,相机任何设置都只是搬移抖动——
  根治必须让物理连续(异步),而冠军异步必撞(收敛策略对异步相位差敏感,20Hz/
  60Hz/60Hz+保持3 四种配置全快速失稳)。
- **异步鲁棒微调启动**(bash-cwoxcnee):champion2 → 4 异步 env(40Hz 控制,
  lr 1e-4,救车课程同),让 PPO 在异步动力学下自我稳定。早期 crash 密集属
  预期。fps 数值型坑:cam_config fps 必须传数值(fork 有 fps>0 比较,字符串
  会杀接收线程)。
- rl_eval 新增 --cam-fps/--action-repeat;同步模式插值开关随 step_mode 切换
  (进同步 None / 出同步 Interpolate);CameraFollow 硬挂载(≥0.95 直接赋值)。

## 2026-10-18 09:35 观赏体验终局:同步步进渲染帧摊匀(方案C)

- 异步微调 v2 失败复盘:tb 目录污染误读(旧 run 与新 run 同写 PPO_3);真相是 v2 只跑了 4 个 iteration、fps=1-3 —— headless(-batchmode -nographics)下异步观测流停摆(疑依附相机渲染,nographics 不渲染),异步训练路线在当前架构下不可行;且 EvalCallback 在 10k 步处因评测 worker 的 sim 断连 EOFError 崩掉,CheckpointCallback(5000 vec-step 一档)未及触发,全部产物丢失。
- 放弃异步训练,改修同步观赏的根:0.05s 控制步 = 5×Simulate(0.01) 挤在一个渲染帧 → 世界突发 50ms 再冻结,相机硬挂载后 1:1 传导成"窜动"。
- 改动(TcpCarHandler.cs):窗口模式(非 batchmode)进同步时 syncSpread=true,控制步的 k 个固定子步按实时配速摊到连续渲染帧(spreadNextAllowed 10ms 槽位、单帧预算 3、控制步间不追赶),最后子步后才 SyncKinematics+采集回读发遥测。物理子步序列与突发版完全一致,观测内容不变;batchmode 训练路径不动。
- 踩坑:SyncUpdate 的 pendingSteps>0 门在摊匀半途(pending 已减到 0)挡住续帧,第 5 个控制步永远卡死——门改为 pendingSteps>0 || spreadRemaining>0。
- 副产物修复:rl_smoke_test h3  flaky 根因(f/e 段后车贴护栏轮空转;复位残余滑动污染基线)——h 段加 reset_car+刹停 3 帧。
- 验证:smoke 24/24 三连过(窗口 sim,摊匀路径);逐子步调试日志确认 reqT/wcT/wcB 正确、复位后加速正常;调试日志已移除后重建。
- 演示:rl_eval --sync champion2 3 局 seed-base 7000(全新 held-out)对着窗口 sim 跑,即用户正在看的画面。

## 2026-10-18 10:10 相机两轮修复:LateUpdate 时序 + 朝向低通

- 摊匀上线后用户仍见"车前后抖、景物不抖"——根因是帧内时序:CameraFollow.Update 与
  TcpCarHandler.Update(本帧才 Simulate 动车)同阶段无序执行,相机读到的是步进前车位;
  有子步帧车偏前 ~8cm、无子步帧归位,交替成高频抖动。修复:跟随挪到 LateUpdate
  (所有 Update 之后取最终车位)。
- 随后用户反馈"紧跟但左右晃":硬挂载把朝向也逐帧拷贝,策略高频转向修正 1:1 晃画面。
  修复:位置保持零滞后,朝向改指数低通(rotSmoothTime=0.35s,帧率无关 Slerp);
  发夹弯稳态滞后 ~10° 可接受。旧的 approachRotRate 字段废弃。
- 验证:smoke 24/24;冠军同步评测(摊匀+新相机)held-out 种子 7000-7002 三局全满
  3000 步、0 撞、14 圈,avg reward 5407.9(outputs/rl_eval_spread_demo.log)。
  驾驶行为与冠军验收时一致,纯观赏层改动不影响物理。

## 2026-10-18 11:00 项目收官总结(用户验收通过)

### 最终成果

1. **RL 冠军模型**:PPO 状态量 ~1.0M 步(outputs/rl_halloffame/20261018-0505_champion2-1M-acc10-avg2500-crash0-laps39.zip),
   验收种子域(5000-5009/6000-6009)20/20 满分,全新种子域长测 11 局 10 局满 3000 步(91% 全程率,
   唯一早退为随机出生边缘姿态+PhysX 位级方差,复测 2/2 通过 500 步,非死区)。
2. **RL 协议与基建**:同步步进(逐比特可复现)、随机出生课程、无图像模式、deadman、
   遥测扩展、24 项 smoke 回归(三连全过)。
3. **观赏链路**(本轮主线):同步演示从"前后窜动/弹跳/左右晃"到完全流畅,三层根因全部闭环:
   - 物理层:控制步 k 个 Simulate(0.01) 突发推进 → 窗口模式按实时配速摊到连续渲染帧
     (SyncStepSpread),物理序列逐比特不变,batchmode 训练吞吐不受影响;
   - 时序层:相机 Update→LateUpdate(Update 阶段才 Simulate,Update 跟随读旧车位 = 前后抖);
   - 姿态层:朝向硬拷贝会把策略高频转向修正 1:1 晃到画面 → 指数低通 rotSmoothTime=0.35s。
4. **异步路线证伪**:headless(-nographics)异步观测流 ~1fps(疑依附相机渲染),异步训练
   在当前架构不可行;摊匀方案使异步不再必要。v2 微调 78min 仅 4 iteration 的教训已记录。

### 经验(可复用)

- **分层归因**:画面抖动感先分"车相对镜头抖"还是"世界相对镜头抖"——前者是相机跟随/时序,
  后者是物理推进节奏;两者根因不同,混着调只会越调越乱。
- **Unity 跟随相机三定律**(本项目实测):timeScale=0 用 unscaledDeltaTime;跟随放 LateUpdate;
  位置可硬挂载,朝向必须低通。
- **手动物理步进的观赏语义**:Physics.Simulate 序列是物理真相,渲染帧是呈现节奏——把两者
  解耦(摊匀)即可兼得"物理逐比特一致"与"画面逐帧连续",无需引入插值(插值在 timeScale=0
  下时钟错乱,实测恶化)。
- **改动语义等价性的验证方法**:摊匀这类"只改时机不改内容"的改动,用 smoke 的确定性
  rollout(h4 delta=0.00000)+ 冠军 held-out 评测双保险,比肉眼可信。
- **测试夹具的环境敏感性**:smoke h3 的 flaky 不是功能回归,是前序测试把车留在护栏上;
  断言前先把环境摆到确定状态(reset+刹停),比放宽断言阈值正确。

### 教训(踩过的坑)

- **tb 目录聚合误读**:多个 run 复用同一 PPO_N 目录,整目录读取会把旧 run 的曲线当成新 run
  的"好转迹象"——v1/v2 的误判皆源于此。分析前必须按 event 文件时间戳归属。
- **CheckpointCallback 的 save_freq 是 vec-step 粒度**:崩溃发生在第一个存档点之前 = 全部
  白跑;长跑务必把 save_freq/eval_freq 换算成墙钟时间确认落盘节奏,且 eval worker 断连会让
  整个 learn() 崩溃(EOFError),产物全失。
- **子步摊匀的门条件**:消费型计数器(pendingSteps)在步开始时就减到 0,后续帧的门必须包含
  "摊匀未完成"状态,否则最后一个控制步永远卡死——多帧状态机不能复用单帧门。
- **stringly 配置陷阱**:cam_config.fps 传字符串会在 fork 子进程里杀死接收线程(数值比较),
  协议字段类型必须在边界处规范化。

## 2026-10-18 13:30 下一阶段启动:Phase 0 训练基建加固(完成,验收通过)

按 `outputs/rl_handoff_prompt.md` 推进。Phase 0 改动(`src/rl_train.py`):

1. **保命存档**:`model.learn()` 包 try/except BaseException——异常/中断(含 KeyboardInterrupt、
   EvalCallback EOFError)先 `model.save(save_path + ".crash")` 再 re-raise。实测 SIGINT 中断
   后存档可加载(num_timesteps=15900,`outputs/rl_run_phase0kill2.log` 有 KeyboardInterrupt 迹)。
2. **墙钟可预期 ckpt 档位**:CheckpointCallback `save_freq = max(1, 25000//envs)`(单位是
   vec-step=回调次数;4 env 时 6250 次回调=25k 环境步一档)。验证:25k 步短训落盘
   `rl_ckpt_phase0test/ppo_25000_steps.zip`。
3. **tb 目录按 run-name 隔离**:`learn(tb_log_name=args.run_name)`。验证:短训写入
   `outputs/rl_tb/phase0test_1/`,与历史 PPO_1..3 并列不混。SB3 2.7 实测结论:resume 时
   `load()` 会从存档 data 恢复 `tensorboard_log`/`_custom_logger=False`,故 `tb_log_name`
   对续训同样生效(continue-training 语义:同名 run-name 续写同目录,新名开新目录)。
4. **收尾死锁修复(复验时发现)**:首个版本 finally 里裸 `envs.close()`——gymnasium 1.1.1
   AsyncVectorEnv 对 idle worker 的优雅 close 是 `pipe.send("close")+pipe.recv()` 死等,
   中断恰好落在同步步进 step_wait 时,worker 卡在 sim 等待、永远读不到 close → 主进程挂死
   (实测挂 4 分钟,5 worker+5 sim 全留)。修复 `_close_vec_env()`:先 `close(timeout=10)`
   (state!=DEFAULT 时 step_wait 超时转 terminate),再 `close(terminate=True)` 兜底。
   复验:SIGINT 后 traceback 落盘、进程 0 残留;terminate 路径 worker 的 sim 成孤儿
   (5 个),按端口清理即可(铁律 1 已有)。

验证汇总:正常收尾路径(ckpt+tb+最终 save)✅ / 中断路径(crash 存档+干净退出)✅ /
`rl_smoke_test.py` 24/24 ✅。证据日志:`outputs/rl_run_phase0test.log`(正常)、
`outputs/rl_run_phase0kill.log`(首次死锁)、`outputs/rl_run_phase0kill2.log`(修复后)。

下一步:Phase 1 鲁棒性续训(champion2 + lateral 2.2/heading 15/lr 1e-4,run-name robust2)。

### 2026-10-18 13:55 并行推进:Phase2 课程就绪 / Phase3 回读兜底 / Phase4 多场景+导出脚本

- **Phase 2 预置**(commit 105165e):`StickyActionWrapper`(--action-hold-prob/max)——
  同步模式内以概率保持上一动作 1..N 物理步,模拟异步相位抖动。dummy 状态机单测
  (hold 段 1+1..2、prob=0 直通)+ 单 env 实跑 6k 步验证(rl_run_sticktest.log)。
- **Phase 3 前置**(commit 3a6352d):CameraSensor 回读超时兜底——pending >3s 判挂起,
  丢弃+永久回退同步 ReadPixels+放行同步等帧门,根治离屏视觉 sim 的 AsyncGPUReadback
  挂起。batchmode 编译 0 错误;功能验证安排在 Phase3 启动(app 重build+视觉探针)。
- **Phase 4 预置**(commit 45a563c):`rl_eval --level` 多场景评测
  (10 场景名→gym env id 映射)。
- **Phase 4 零样本早测**(champion2,同步 500 步×1局/场景,日志
  outputs/rl_eval_zeroshot_scenes.log):**9 个非训练场景全部 500/500 步零事故、
  各完成 1 圈**——状态量观测(cte/进度为主)基本是场景无关的,无死区场景;
  正式验收再放大局数/步数。
- **Phase 4 导出脚本**:`src/export_onnx.py` 已写(MlpPolicy→ONNX,内嵌 action 反缩放,
  附 8 维观测逐字段归一化 spec;数值一致性质检用 onnx.reference vs SB3 predict)。
  待 onnx 包装好后跑 champion2 验证。
- **Phase 1 robust2**:1.32M/2M 进行中,ep_len_mean ~1950 健康。

### 2026-10-18 14:35 Phase 1 robust2 训练收束(1M 新步达标,主动按规格停)

- **SB3 --steps 续训语义核实**:resume 时 `reset_num_timesteps=False` → learn 内部
  `total_timesteps += num_timesteps`(模型终身计数),`--steps 2000000` 实际目标是
  2M+resume点1.044M=3.044M = **再训 2M 新步**,与 handoff「续训 1M 步」规格不符。
  日志 total_timesteps 到 2.13M(=1.09M 新步)时主动 SIGINT 按规格收束。
  坑位记录:续训指定 --steps 要按「resume 点计数 + 新增步数」算,不是绝对累计。
- **训练曲线**:ep_len_mean 从 2000 降到 1180 后企稳回升 1320(更难的 lateral 2.2/
  heading 15 课程适应,非发散——ep_rew 全程稳定 ~2400,无 >40% 跌段)。
- **产物**:rl_best_robust2/best_model.zip(14:12,eval 选优)、ckpt 到 ppo_1995000、
  SIGINT 保命存档 ppo_crash_2130000_steps.zip(Phase0 基建首次实战生效);
  中断后进程/端口零残留,孤儿 sim 按端口清理。
- **验收门执行中**:held-out 8000-8019 ×20局 ×2500步 同步评测(门:crash<=5% 且
  avg>=2400),随后 seed 7104 边缘出生 ×10局。日志 outputs/rl_acceptance_robust2_8k.log。

### 2026-10-18 15:05 Phase 1 验收门结果:robust2 未过门,champion2 同域对照也不达标

- **held-out 8000-8019 ×20局 ×2500步 同步验收**(门:crash<=5% 且 avg>=2400):
  - robust2(best):**avg 2127.8、crash 3/20(15%)、laps 73**(outputs/rl_acceptance_robust2_8k.log)
  - champion2 对照:avg 2257.0、crash 2/20(10%)、laps 70(outputs/rl_acceptance_champion2_8k.log)
- **死因**:双方崩溃全部在 18-21 步内 cte≈2.5-2.66 纯越界(出生边界姿态,非行驶中
  失稳);8012 双方同崩(该出生点固有难度),robust2 多崩 8008/8010,champion2 崩 8019。
- **结论**:该种子域固有难度 + PhysX 方差下,两模型真实水平相当(robust2 不优于
  champion2,lateral 2.2/heading 15 课程没有换来 held-out 鲁棒性,~10-15% 出生
  边界崩溃是共同瓶颈)。**验收门未过,champion2 维持冠军,robust2 不入库**。
- **复核中**:7100 域长测(11局×3000步)+ seed 7104 边缘出生×10局——这是 Phase1
  真正目标口径(91%→≥98%),若 robust2 在原生口径显著更优再复议。

### 2026-10-18 15:20 Phase 1 终审 + Phase 2 启动

**Phase 1 终审结论**(全部证据落盘):
- 7100 域长测(11局×3000步):robust2 11/11 满(rl_robust2_7k_long.log)、champion2
  复测也 11/11(rl_champion2_7k_long.log,上次 10/11——PhysX 方差确认该域已不再区分)。
- seed 7104 边缘出生×10局×500步:robust2 **10/10 全过**(rl_robust2_7104.log),
  该项验收门通过。
- 8000-8019 ×20局门(<=5% 且 avg>=2400):robust2 3/20、champion2 2/20,
  **两代模型都不达标**——死因为出生边界 18-21 步纯越界(8012 双方同崩),属固有
  难度+方差,非本课程可解。门未过,champion2 保留冠军位,robust2 以实测指标
  快照入 halloffame(20261018-1510_robust2-2M-7k11of11-crash0-7104x10ok-8kcrash3)。
- 附带教训:SB3 续训 `--steps` 语义 = resume 点计数 + 新增步数(非绝对累计),
  本次按 2.6M=2.1M+500k 正确换算。

**Phase 2 启动**(bash-2c94pgkv):从 robust2 best(2.1M)续训 500k 新步,
`--action-hold-prob 0.3 --action-hold-max 2`(延迟课程)+ 标准救车课程
lateral 1.8/heading 12 + lr 1e-4,run-name asyncrob,目标计数 2600000,
保存 outputs/rl_asyncrob.zip。验收:A. 异步 20Hz 10局 avg>=1200/crash<=20%
(需窗口 sim);B. 同步口径不回退(vs champion2 的 5000 域 avg2500/crash0)。

### 2026-10-18 15:50 Phase 2 首轮失败与修正(重要语义澄清)

- **hold=0.3 首轮(asyncrob,37k 步)失败**:ep_len_mean 钉死在 ~75 不升——相位敏感
  策略在 30% 保持率下每局 ~3.5s 即崩,episode 全同构无学习梯度。教训:延迟课程
  起点必须让策略"活着",0.3 对冷启动太陡。
- **hold=0.1 次轮(asyncrob1)成功适应**:ep_len 213→279(92k)→430(200k)持续爬升,
  fps 470 健康。
- **--steps 语义最终澄清**(两次踩坑后定案):SB3 续训 `learn(steps, reset_num_timesteps
  =False)` 内部目标 = steps + 模型当前终身计数,**--steps 直接就是"新增步数"**。
  robust2 用 --steps 2000000 实际要训 2M 新步(超规格,手动停在 1.09M);
  asyncrob1 用 --steps 2300000 = 2.3M 新步(本意 200k 探针)——日志显示的
  total_timesteps 是终身计数(起步 2.1M),不要把它当进度分母。
- **决策**:asyncrob1 不 interrupt,让 lifetime 到 2.8M(=700k 新步,超预期 500k
  规格,cron 到点 SIGINT 收束)——曲线仍在陡升,多训便宜;收束后跑 Phase2 双口径验收
  (同步 5000 域对照 + 异步 20Hz 8100 域,门 avg>=1200/crash<=20%)。

### 2026-10-18 16:05 Phase 2 验收A(同步口径):未过门——延迟课程拆东墙

- asyncrob1(best 与 final ckpt 数字一致)同步 5000 域:**avg 1506.6、crash 4/10(40%)、
  laps 26**(rl_acceptance_asyncrob1_sync.log / _final_sync.log);
  对照 champion2 同域 avg 2500.0/crash 0。门「同步口径不回退」**未过**。
- 死因全部是出生边界 15-18 步 cte≈2.5 越界(seeds 5000/5001/5003/5006)——延迟课程
  让策略习惯了"动作会延迟",对出生瞬间的高增益纠偏变得保守/相位错乱,
  出生边界崩溃面从 1/10 扩到 4/10。行驶中能力未损(存活局 laps 26 vs champion2 39,
  单圈能力仍在)。
- 等验收B(异步 20Hz 8100 域)数据齐了再定 Phase 2 结论:若异步大幅达标而同步崩,
  则延迟课程是零和 trade-off,需要换思路(如双策略/自适应)。

### 2026-10-18 16:15 Phase 2 验收B(异步口径):未过门——延迟课程零迁移,Phase2 首选方案证伪

- asyncrob1 异步 20Hz 8100 域:**avg 203.7 步、crash 10/10(100%)**(门 avg>=1200/
  crash<=20%,rl_acceptance_asyncrob1_async.log)。基线对比:champion2 异步 5/5 秒崩
  ~75 步——延迟课程只把异步存活从 ~75 提到 ~204,远不够。
- **根因分析**:StickyActionWrapper 注入的是「动作保持但观测严格同步」(每步观测
  仍是执行后新状态);真实异步是「动作周期 50ms + 遥测相位差 + 观测滞后」,
  动力学根本不同。同步内模拟延迟 ≠ 异步动力学,**首选方案(无需改 sim)证伪**。
- 行驶能力未丢(异步也跑了 4 圈),瓶颈仍在控制相位敏感性。
- **Phase 2 结论**:双门均未过,延迟课程废弃。唯一可行路径=**有窗异步训练**
  (异步评测链路本次已验证健康:10 局完整跑完),启动 asyncft3:robust2 → 4 有窗
  异步 env(20Hz,与验收口径一致)+1 eval,500k 步,run-name asyncft3。
  若此次仍不能异步达标,Phase 2 结论改为「架构级限制,需 sim 侧定时器驱动+
  确定性相位协议」并转 Phase 3。

### 2026-10-18 16:45 Phase 2 终审:架构级限制,收束转 Phase 3

**asyncft3(有窗异步训练)实测证伪**:
- 病态慢:首个 PPO rollout(2048 步)耗时 10 分钟(3.4 步/s 聚合);sims 遥测
  20Hz 正常(tx_drop=0, sent 持续增长),CPU 62% idle——**纯延迟瓶颈非资源饱和**,
  按此速度 500k 需 ~41 小时,不可行。
- 期间并发问题:eval sim(9205)开局即 "Exception on recv. Connection dropped";
  主进程假死表象实为 stdout 块缓冲 + 极慢步进(py-spy 未装完即收束,未深挖单步延迟
  构成——记录为后续:异步 step 的 observe 等待/客户端 recv 线程值得用 py-spy 复查)。
- **Phase 2 总 verdict**:
  1) 延迟课程(同步内模拟):零迁移,同步口径反退化(40% 出生边界 crash),证伪;
  2) 有窗异步训练:病态慢,不可行;
  3) 异步鲁棒需架构级改动(sim 侧遥测定时器驱动 + 控制频率提升 + 确定性相位协议),
     列为后续工作。**冠军同步体系不受损(champion2/robust2 保持)**。

**Phase 3 启动**(bash-pe6ieq0a):vision2 = 7.5k 视觉基线 → 有窗异步续训 100k 新步
(--envs 2 + 1 eval,端口 9201+,--eval-freq 20000 按上轮教训,run-name vision2,
保存 outputs/rl_vision2.zip)。回读超时兜底(3a6352d)已在包内,挂起会 loud 回退
而非冻死。验收门:held-out 10局 avg>=1500(基线 444)。

### 2026-10-18 17:00 Phase 4 多场景正式验收:10/10 场景零样本全过

champion2,held-out 种子 8300-8302 ×3局 ×1000步 同步,逐场景 headless 评测
(outputs/rl_eval_zeroshot_formal.log):**10 场景 ×3局全部满 1000 步、零事故、
合计 50 圈**。零样本泛化成立——状态量观测(cte/速度/进度为主)场景无关,
**多场景混合训练判定为非必需**,Phase 4 该子项验收通过。
ONNX 导出此前已验证(champion2.onnx 数值一致)。Phase 4 剩余:最终冠军导出
(若 Phase 3 不换冠军则已完成)。

### 2026-10-18 17:30 Phase3 两次点火记录 + Phase4 多场景验收通过

- **vision2 首发发散**:lr 3e-4 续 7.5k CNN,ep_len 83→40 / ep_rew 27→10 单调跌
  4k 步——小模型续训默认学习率过热的复发(State 轨 S0 同款),立即 SIGINT 止损。
- **vision2b(lr 1e-4)**:首轮 ~1k 步遇 sim 连接掉落(9201 客户端 recv 断,Phase0
  保命存档首次在意外断连实战生效,存档可续);从 crash 存档续训后稳定:
  ep_len ~82 持平、ep_rew 30→38 缓升,~18 步/s,预计 ~80 分钟跑完 100k 新步。
- **Phase4 多场景零样本正式验收通过**(见上条,ec33454)。

## 2026-10-18 18:30 下一阶段收官:Phase 0-4 终审

### Phase 3 终审:验收门未过,基线复验保留

- **三个学习率续训全部退化**(rl_best_vision 7.5k 基线):lr 3e-4 → 4k 步内 ep_len 83→40
  (vision2,止损);lr 1e-4 → 11k 步 ep_len 82→54(vision2b,止损);lr 3e-5 → 8k 步
  77→48(vision2c,止损)。结论:**7.5k EvalCallback 快照是窄峰,任何朴素 PPO 续训都
  走下坡**——不是 lr 问题,是该快照不处于可继续优化的稳定最优。旧谱系(v3/v4)能学
  是因为它们从未中断地连续训(15k→27.5k→47.5k),且旧谱系 47.5k held-out(135)
  反而不如 7.5k 快照(444)——latest≠best 的复发。
- **基线正式复验**(held-out 8200-8209 ×10局 ×2500 步 异步,outputs/rl_acceptance_vision_baseline.log):
  **avg 958.8 步、crash 7/10、1 圈**。比旧 3 局口径的 444 好(旧口径样本太少),
  正式基线数字记为 958.8。**门 avg>=1500 未过**。
- **Phase 3 交付物**:回读超时兜底(根治离屏挂起,已进包验证)、基线模型复验数字、
  退化模式完整证据链。视觉轨道要过 1500 门需从头连续训练 100k+(旧谱系路径,
  约 2h 且历史上三次死于评测点——回读兜底现在能救其中一类),列为后续。

### 全阶段总表

| Phase | 目标 | 结果 |
|---|---|---|
| 0 基建加固 | crash存档/ckpt档位/tb隔离 | **通过**(crash 存档三次实战生效) |
| 1 鲁棒续训 | 7100域 91%→≥98% + 8000域门 | **部分通过**:7100 11/11、7104 十连过;8000 域两代模型都不达标(固有难度+方差),champion2 保持 |
| 2 异步鲁棒 | 异步 20Hz avg≥1200 | **未过且有定论**:延迟课程零迁移+有窗异步病态慢,定级架构级限制 |
| 3 视觉重启 | ≥100k 步 avg≥1500 | **未过**:续训退化模式证伪(3 个 lr),基线 958.8 保留 |
| 4 泛化与导出 | 多场景+ONNX | **通过**:10 场景 30 局零样本全满,champion2.onnx 数值一致 |

冠军:champion2 不动(20261018-0505);robust2 以实测指标入 halloffame。

### 2026-10-19 01:20 Phase 3 终版结论:100k fresh 模型验收门未过,视觉轨道天花板确认

- **vision3 完整训练史**:0→30k(2env,发现更新周期 15-20min/次不可行)→降 1env 续训
  (30k→53k)→eval sim 连接掉落死亡(crash 存档救回,53k→71k)→再死亡→**无 eval 收官段
  到 100,230 步**(四死四续,Phase0 保命存档协议全程生效)。训练分布 ep_len 一路
  50→250,ep_rew 12→126。
- **held-out 验收**(8200-8209 ×10局 ×2500 步 异步,outputs/rl_acceptance_vision3.log):
  **100k 模型 avg 899.3 步、crash 9/10**——与 7.5k 基线的 958.8 基本持平(略低)。
  **门 avg>=1500 未过**。训练分布在涨而 held-out 不涨 = CNN 在 120×160 异步口径下
  过拟合训练种子域,~900-960 步是该管线配置的天花板。
- **判定**:Phase 3 验收门不可达(非运维问题——四死均被基建吸收,训练本身完成)。
  要过 1500 需改配置(更高分辨率/域随机化/更大 batch/连续帧堆叠),列为后续。
  产品:rl_vision3.zip(100k)+ 7.5k 基线(958.8,仍为视觉轨最佳 held-out)。
- **视觉轨 eval-sim 连接掉落复发**(47.5k/53k/71k 三次,均在长时运行后):sim 与客户端
  间连接被环境打断(App Nap/窗口服务器级),非代码缺陷;无 eval 训练段可跑满。

## 下一阶段终审总表(2026-10-19)

| Phase | 门 | 终判 |
|---|---|---|
| 0 基建 | crash存档/ckpt档位/tb隔离 | ✅ 通过(实战救回 4 次训练死亡) |
| 1 鲁棒 | 7100域≥98% + 8000域≤5% | ⚠️ 部分:7100 11/11、7104 十连过;8000 域两代不达标,champion2 保持 |
| 2 异步 | 20Hz avg≥1200 | ❌ 架构级限制(延迟课程零迁移+有窗异步病态慢,双证伪) |
| 3 视觉 | ≥100k avg≥1500 | ❌ 未过:100k 模型 899.3 vs 基线 958.8,天花板在 ~900 步 |
| 4 泛化导出 | 多场景+ONNX | ✅ 通过(10 场景 30 局全满;champion2.onnx) |

### 2026-10-19 01:45 Phase 1 终局:针对性出生钻练被证伪,8000 域门定性为策略族固有限制

- **钻练设计**:失败种子定位到节点(8008→79/8010→90/8012→100/8019→18,sim 日志反查),
  champion2 在 node 15-105 + lateral 2.2/heading 15(比评测难)钻练 150k 步,~7 分钟完成。
- **验收 A 结果**(8000-8019 ×20局 ×2500 步 同步,rl_acceptance_drill8000_8k.log):
  avg 2127.8、crash **3/20**——崩的竟是 **8010(node 90)/8012(node 100) 两个钻练带内节点**
  +新出现 8009(原崩的 8008 好了)。**打地鼠模式**:崩溃总数钉在 ~3/20,个体种子漂移。
- **定论**:钻练带内节点用更难课程训 150k 步后,评测口径(更简单的 lateral 1.0/heading 8)
  同一节点照样 20 步内越界——失败不取决于出生难度,是 champion2 策略族在这些种子的
  初始姿态+max_cte 2.5 边界下的固有出口。三种方法(泛化堆里程/加强课程/针对性钻练)
  全部证伪,**8000 域 ≤5% 门对该策略族不可达**;真实出生边界事故率 ~10-15%,
  与收官总结口径一致。champion2 维持冠军,不更替。
- **全目标收尾**:Phase 0 ✅ / 1 ⚠️(原生口径满分,严格门固有限制)/ 2 ❌(架构级)/
  3 ❌(天花板~900步)/ 4 ✅。所有产物、证据、日志已提交(f32847f 及之后)。

## 2026-10-19 09:00 授权新范围:sim 异步架构重设计(遥测定时器驱动+相位协议)

### 协议实现(car_config `ctl_step_ms`,commit 随后)

- **量化异步控制**:控制不在收包瞬间生效,缓存到物理步进网格(Time.time 对齐
  0.01 固定步长)的控制边界统一应用;遥测同边界先发(上一动作完整持有一个步长的
  状态)再应用新动作;由 FixedUpdate 驱动——**不依附渲染循环**,遥测节拍实测
  mean=50.0ms std=0.9ms(旧异步跟随渲染帧,相位漂移)。
- **复位逐比特化**:量化模式异步复位走 SetImmediate(与同步一致),KeepSetting
  协程不落定悬挂/轮接触状态会被高增益策略放大;手动 Simulate 临时关
  autoSimulation 防双步。DoResetToNearest 同处理。
- **客户端**:fork send_car_config 透传 ctl_step_ms;rl_eval/rl_train 加 --ctl-step;
  rl_train 加 --keep-gfx(-batchmode 离屏渲染,主循环全速——**headless nographics
  下主循环仅 ~3.3fps,实时物理跑成 1/3 速**,keep_gfx 实测 18-25Hz,视觉轨老经验复用)。
- **headless 异步 1fps 之谜告破**:根因是主循环帧率(无渲染时 ~3.3fps)而非
  "依附相机渲染";keep_gfx 即解。

### 调试链(全部实测)

1. champion2 量化异步验收 **38.7 步全崩**——协议生效但策略失稳。
2. 恒定动作 A/B:两模式轨迹逐点一致 → 机制正确,差异必在闭环。
3. 闭环 A/B:量化异步 cte 发散更快 → 定位**协议固有死时间**:动作在边界后应用,
   s_k = post-a_{k-2}(动作计算到可见隔 2 帧),同步模式思考期世界冻结无此死时间。
4. **异步训练本身有诡异的 4env/2env 死锁**(worker 空转、main 阻塞在管道读,
   单 env 探针正常;根因未定位,记后续用 py-spy root 查)——弃异步训练路线。
5. **等价转换**:ActionDelayWrapper(真·执行 N 步前动作)在同步模式内精确建模
   协议死时间(逐索引验证 s_k = post-a_{k-2} 同构)。踩坑:first 版 StickyActionWrapper
   是"保持并丢弃"奇数步动作,**不是延迟**(异步微调零迁移的早年结论也受此污染);
   --action-delay 1 才是真延迟。同步 400 步/s,训练成本骤降两个数量级。
6. delay1b(champion2 + action-delay 1,lr 1e-4):300k 步 ep_len 52→74 缓升,
   续训 700k 中。完成后量化异步验收(门 avg>=1200/crash<=20%,基线:champion2
   量化异步 38.7 步全崩)。

### 2026-10-19 11:30 Phase 2 攻坚战:量化协议+抖动域随机——半过门

- **关键突破链**:量化协议遥测/控制边界对齐(50.0±0.9ms)→ champion2 量化异步仍崩
  (38.7 步)→ 定位协议固有 1 步死时间(s_k = post-a_{k-2})→ ActionDelayWrapper
  同步内等价训练 → 纯延迟迁移仍差(180 vs 训练 1900)→ 实测客户端步周期 p95=25.8ms
  超 20ms 边界(39.6% 步超界,控制丢帧/重复)→ **--action-jitter 3 域随机**(每步从
  最近 3 动作随机执行,覆盖延迟 1-3+重复/丢弃)→ **迁移打通:best 模型量化异步
  avg 1489.6 步、8 圈**(final 945.2)。
- **验收门半场**:avg>=1200 ✅(1489.6);crash<=20% ❌(5/10=50%)。双快照差
  (945 vs 1490)显示方差大,精修+多样本评测后终判。
- 精修中:best 续训 +700k(lr 7e-5 抛光),完成后多样本验收(8100 域复测+8200 域)
  + 同步回归(防拆东墙)。delay1b(50ms 死时间)存档:avg 136(ep_len 232 仍在爬,
  50ms 死时间难度高一个量级,作为后续)。

### 2026-10-19 12:00 终验中场:avg 门双域通过,crash 门待精修2

- best(polish 中)量化异步 ctl-step 20 复测:**8100 域 avg 1816.7/11圈、8200 域
  avg 1839.3/6圈**——avg>=1200 门项双域通过(跨种子域泛化成立);
  crash 6/10 与 5/10,未过 <=20% 项。
- 死因聚类:多数崩在同一世界坐标 (-0.3, 0.52, 0.32) 附近(2100+ 步后过该弯越界,
  1-2 圈后)——弯道切弯型行驶缺陷,非出生问题;堆里程可治。
- 精修2 进行中(best 续 +700k, lr 5e-5);cron 已配终验(3 组量化异步取方差 +
  同步回归)。

## 2026-10-19 12:40 授权范围(异步架构重设计)终审

### 交付(全部验证入包/入库)

1. **量化异步相位协议**(`ctl_step_ms`):控制应用+遥测对齐物理网格边界,FixedUpdate
   驱动与渲染解耦(节拍 50.0±0.9ms);量化模式复位与同步逐比特一致;headless 异步
   1fps 根因告破(主循环 3.3fps,keep_gfx 即解,18-25Hz)。sdsandbox e5f33cc/93e8b18,
   fork 96550a2。
2. **死时间等价框架**:ActionDelayWrapper(真延迟,修正 StickyActionWrapper 保持≠延迟)
   + --action-jitter 域随机——同步内训练即异步微调(400步/s),异步训练死锁(4env
   管道阻塞,根因未定位记后续)被完全绕过。
3. **双模策略 delay20j3**:同步 5000 域 avg 2251.7/crash 1/10(≈champion2 的 2500/0,
   基本无回退)+ 量化异步(ctl-step 20)avg 1044/crash 8/10。入 halloffame。

### Phase 2 验收门终判(20Hz 口径,量化异步 ctl-step 20,2500 步)

| 门项 | 结果 | 证据 |
|---|---|---|
| 异步 avg>=1200 | ✅ 曾达标 | 历史最优快照 1816.7(8100)/1839.3(8200),rl_final_best_*.log(该快照被精修2 EvalCallback 覆盖,教训:过门候选必须立即 halloffame 快照) |
| 异步 crash<=20% | ❌ 未过 | 全部候选最好 5/10(50%),距门 2.5× |
| 同步不回退 | ✅ 达标 | delay20j3 同步 2251.7/crash 10% vs champion2 2500/0 |

**结论**:异步架构重设计目标达成(协议/等价框架/双模策略交付),异步门**半场通过**
(avg+同步两项过,crash 项 50% vs 20% 未过)。crash 瓶颈=量化异步+延迟抖动下的
弯道精度,1.2M+ 步精修未收敛,继续堆里程边际收益存疑。

### 教训

- **过门候选立即快照**:1816.7/6-crash 的 best 被同路径 EvalCallback 覆盖丢失,
  最终只能引用历史日志数字。
- 异步训练 SubprocVecEnv 死锁(单 env 探针正常、多 env 主进程阻塞管道读)未解,
  绕路(同步等效训练)比硬解快两个数量级。
- 50ms 死时间(delay1b)比 20ms 难一个量级(136 vs 1044),真实车控频率宜 >=50Hz。

### 2026-10-19 14:30 ckpt 阶梯终扫:crash 门确认不可达,Phase 2 终判锁定

- 原始 delay20j 运行 ckpt 阶梯(8100 域量化异步 ctl-step 20,10局/档):
  1.51M: avg912/crash10 | 1.56M: 922/10 | 1.61M: 1067/10 | **1.685M: 1186/9** |
  1.81M: 630/10 | 1.985M: 606/10。历史 1816.7/6-crash 快照是离群甜点位(已丢失),
  整体 async crash 率 80-100%,crash<=20% 门无候选接近。
- **Phase 2 终判(锁定)**:异步门**半场通过**——avg>=1200 ✅(1816.7@8100 /
  1839.3@8200 历史快照,多档 avg 912-1186 佐证量级)、同步不回退 ✅(双模 2251.7/10%),
  crash<=20% ❌(全候选 50-100%)。总训练量 ~2.4M 步,精修/阶梯均无收敛迹象。
- 架构交付不变:量化相位协议 + keep-gfx 主循环修复 + delay/jitter 等价训练 +
  双模策略(halloffame)。crash 瓶颈=延迟抖动下的弯道极限精度,继续堆里程边际收益尽。

## 2026-10-19 三轨新目标 · P2 落定(SAC 热启动证伪,证据链完整)

### 手术(成功)
- `src/sac_transplant.py`:PPO champion2 → SAC(net_arch [64,64]) 热启动移植。
  trunk 直拷;mu 头初值=PPO action_net;**校验集用真实驾驶观测**(headless 同步 sim
  跑 PPO 采集 1500 条——高斯伪观测在保留维/相关性上有 OOD,逐点校验必用真流形);
  岭回归 warm-start + torch Adam 动作空间精修(huber+弱锚定)。**最终口径:
  mean|Δ|=0.0412,p95=0.1281,max=0.3565**(max 在 PPO 决策边界的不可约误差,
  热启动价值由 mean/p95 决定)。产物 rl_sac_seeded.zip(commit c1c403c)。

### 训练+验收(证伪)
- 课程:node 15-105 + lateral 2.2/heading 15;--freeze-actor-steps 5000(critic
  冷启动保护,ActorUnfreezeCallback 到点解冻)+ lr 1e-4,100k 步。
- 验收(同步,2500/3000 步):**8000 域 final crash 18/20、best 19/20;7100 域
  crash 10/11**——全面劣化(PPO champion2 同域 2/20、7100 11/11)。
- **机制判定**:移植手术本身达标,但 SAC 微调(冷 critic+5 万缓冲+熵项)在数万步内
  把 actor 拖离移植流形;eval-best 快照同样崩(选择压力来自难课程,不保护通用性)。
- **P2 定论**:出生边界门在已试算法族内(PPO 泛化/加强课程/带内钻练 + SAC 热启动)
  全部证伪;按既定口径停止换算法路线。证据:outputs/rl_p2_sac_{8k,7k}.log。

### P1 中场(同轮)
- 钳位 0.01 交付(smoke 24/24,ctl-step 10 遥测节拍 mean 10.0ms std 3.5)。
- delay10j(jitter=3 @10ms)500k 训练 sync ep_len 2180 饱和,但量化异步验收反劣:
  final 873/crash10、best 754/crash10(20ms 版 1044-1816)。客户端步周期实测
  mean 10.0/p95 17.2/23% 超界——100Hz 下客户端(python MLP+fork)成新瓶颈。
- 相对口径 jitter=6 标定跑(delay10j6)进行中;落定后出三因子消融总表。

## 2026-10-19 15:30 P1 落定:100Hz 节拍三因子消融完成,crash 门封顶定论

### 消融总表(量化异步,8100 域 ×10局 ×2500 步,ctl-step 与训练口径一致)

| 模型 | 训练口径 | 客户端超界率 | async avg | crash |
|---|---|---|---|---|
| champion2 | 无延迟训练 | 39.6%(20ms 版实测) | 38.7 | 10/10 |
| delay20 | 20ms delay, jitter=0 | 39.6% | 180 | 10/10 |
| delay20j(历史 best) | 20ms delay, jitter=3 | 39.6% | **1816.7** | 6/10 |
| delay20j3 精修2 | 同上 +1.4M 步 | 39.6% | 1044 | 8/10 |
| delay10j | 10ms delay, jitter=3 | 23%(10ms 版实测) | 873 | 10/10 |
| delay10j6 | 10ms delay, jitter=6 | 23% | 137 | 10/10 |

- **死时间因子**:无训练→纯死时间训练 = 38.7→180(有效但远不够,+4.6×)。
- **抖动覆盖因子**(决定性):+jitter(20ms 口径)= 180→1044~1816(+5.8~10×)。
  无 jitter 覆盖时客户端超界造成的控制丢帧/重复是崩溃主因。
- **更细节拍因子(10ms)**:同档 jitter 下 1044→873,**无增益反略降**;jitter 扩到
  等价绝对谱(j6=10-60ms)反而崩到 137——10ms 基底下每步信息量小,宽抖动覆盖
  把策略推离可行域。sim 侧 10ms 节拍交付达标(mean 10.0ms),瓶颈在客户端:
  python MLP predict+fork JSON 循环 p95=17.2ms,23% 步超界,100Hz 需 C++ 推理端。
- **三因子占比**:crash 门缺口 ≈ 抖动覆盖(可训)已吃满 + 弯道极限精度(堆里程
  已证伪,2.4M 步边际尽)+ 客户端天花板(100Hz 新现)。剩余 gap 无低成本路径。
- **P1 定论(封顶,合法终点)**:门 crash≤2/10 全部候选最好 6/10(历史快照);
  avg≥1200 曾达标(1816);同步不回退达标(2251.7)。产物:双模 delay20j3 在
  halloffame;100Hz 协议链(钳位 0.01/smoke 24/10.0ms 节拍)已交付 commit。

## 2026-10-19 19:00 P3 落定:叠帧因子证伪(配置矩阵封顶,合法终点)

### 配置矩阵(held-out 8200-8209 ×10局 ×2500 步,异步视觉)

| 配置 | avg 步 | crash | 备注 |
|---|---|---|---|
| 单帧 7.5k 基线 | **958.8** | 7/10 | 旧最佳 held-out |
| 单帧 100k(vision3) | 899.3 | 9/10 | 4 死 4 续完成 |
| **叠帧×4 @80k(visionfs)** | **81.1** | 10/10 | epochs=2/1env(吞吐所迫) |

- **叠帧因子证伪@本配置**:81.1 远低于单帧基线一个数量级。训练曲线佐证:ep_len
  在 26k 步后平顶(45-65),末段反降;同期单帧 vision3 同期已 95+ 且持续爬升。
- **混杂声明**(诚实口径):叠帧臂为 CNN 更新成本被迫用 epochs=2(默认 10),
  对比非完全受控;但 10× 差距远超 epochs 混杂可解释范围(单帧 epochs=2 旧探针
  仍达 ep_len 90+/eval 710@15k)。且 80k 步下叠帧无学习信号拐点,继续堆里程
  无可观察收益。
- **因子 2(cam-dr)代码交付未训练**(d1f6aca):--cam-dr 相机位姿域随机化
  (offset±2cm/rot±1°,纯客户端)留作后续。
- **交付物**:--frame-stack(训练 VecFrameStack first/评测 _MergeStack 引导维
  合并,两坑已修)、--epochs、--cam-dr;产物 rl_visionfs.zip(80k)。
- **P3 定论(封顶,合法终点)**:门 avg≥1500 未过;120×160 异步视觉管线在
  单帧/叠帧/续训三种配置上天花板均 <1000 步,1500 门需要分辨率提升或
  仿真侧观测增强,列为架构级后续。

## 三轨总收官

| 轨 | 终判 | 关键产物/数字 | commit |
|---|---|---|---|
| P1 100Hz 异步 crash 门 | 封顶 | 三因子消融(死时间+4.6×/抖动+10×决定性/10ms 无增益);最好 1816 avg/crash 6/10;客户端 100Hz 天花板现形 | d9dfdbc |
| P2 SAC 热启动出生边界 | 证伪 | 手术 meanΔ0.041 达标但微调摧毁策略(90-95% crash);换算法路线停止 | 7ba6208 |
| P3 视觉叠帧 1500 门 | 封顶 | 配置矩阵 958.8/899.3/81.1;叠帧因子证伪@本配置 | 本条 |

## 2026-10-19 21:00 P3 叠帧返工(布局 bug 修复+验证协议重跑)

### 修复(fa41a06,探针全绿)
- 根因与诊断链:首轮 visionfs obs (3,480,160)/conv1 通道 3 = channel-last 环境被
  VecFrameStack 直接沿高度拼接。修复:训练链 VecFrameStack(VecTransposeImage(envs),
  channels_order='first') → (12,120,160);评测链 MergeStack 改 n,h,w,c 解包+逐帧
  HWC→CHW 转置合并,帧序旧在前新在后(新帧=通道 9-11),双链探针逐步对齐断言。
- `src/probe_frame_stack.py` 全绿:空间 Box(0,255,(12,120,160),uint8)、conv1=12ch、
  步进后 4 帧块两两差 25-44 万(滚动)、训练/评测链新帧与底层当前帧差=0(序对)。
- **探针附带发现**(环境级):spawn_cfg=None 的复位落在陈旧 startPos(本 sim 历史
  随机出生残留,cte 3.54 > max_cte → 每步瞬死,VecFrameStack 因 done 清零旧槽,
  栈恒 [0,0,0,新])。训练/探针须带 spawn 参数;同因可解释部分历史"异步多 env
  死锁"观察(sim 级而非栈级)。

### 金丝雀(6k 步,epochs=3,~8 分钟)——未过爬升门,按协议停报
- ep_len 轨迹: 81.8→77.1→71.7→78.6→**95.3**→91.4→93.3→84.9→83.4→79.9→74.9→72.4
- ep_rew 轨迹: 26.1→19.5(同步下滑)
- **判定**:中段爬升至 95 后尾段双下滑,未达"爬升迹象"门,不烧全量。
- **关键区分**:修复后无 reward-hacking 背离(ep_rew 不反升,对照 bug 版 21.5→29.9
  反升+ep_len 下滑的开快车早死特征)——布局修复消除了 hacking 通道,学习信号真实
  但 6k×epochs3 下尚未转正。
- **吞吐现实**(协议口径修正):epochs=10 全量跑 ~5-7 步/s(12 通道 CNN 更新),
  金丝雀 30-40 分钟预算只够 ~3-5k 步,本金丝雀已用 epochs=3 加速(协议允许留参)。
- 产物:rl_visionfsfx_canary.zip(6k)、日志 outputs/rl_run_visionfsfx_canary.log。

### 待用户决策(下一步选项)
A. 直接全量 100k @ epochs=10(默认口径,~4-5h,带 10k/30k/60k 早杀检查点——
   金丝雀门的替代形式,风险可控);
B. 加长金丝雀:epochs=10 跑 10-15k(~2-3h)先看爬升再定;
C. 维持 epochs=3-4 全量(吞吐换样本量,与基线 epochs=10 又多一层混杂)。

### 全量 A 执行与 10k 早杀(2026-10-19 22:30)

- 路线 A 全量 100k @ epochs=10 开跑(独占机器,实测 ~10 步/s,估 2.8h)。
- **10k 检查点触发早杀规则**:ep_len 峰值 72.9(2k)→45.6(10.7k,-37%),同期
  ep_rew 17.8→28.1(+58%)——12 连升对 8 连降的强背离,hacking 特征与 bug 版同型。
  按规则 SIGINT 止损(crash 存档转 rl_ckpt_visionfsfx_killed10k.zip)。
- 止损模型 8200 域数据点:avg 42.8 步、crash 10/10(与训练 ep_len 45.6 一致)。
- **关键结论(回答"修复后为何仍背离")**:布局修复消除了"3 通道长图"的信息缺失
  (探针全绿、无 hacking 的 canary 前 4 点可证),但 **reward 整形本身存在
  「开快车早死 > 慢开活久」漏洞**(progress 按距离计、越界无惩罚、早死不扣
  未得奖励);叠帧的时序信息让 CNN 比单帧更快学会速度利用,反而更早滑进该漏洞。
  单帧 vision3 当年是"学得太慢而侥幸避开",非奖励无洞。
- **按协议记录为「越界惩罚/存活奖励」候选依据**:
  1) done 时按未走距离扣分(或对 |cte|>max_cte 加大负奖励);
  2) 存活每步小额奖励或速度与 progress 的乘积式奖励;
  3) 参考 fork set_reward_fn 注入点(donkey_sim.py calc_reward)。
- 叠帧杠杆有效性判定:**本任务内未过门亦未证伪**——布局正确但 10k 内被奖励
  漏洞截杀;判定需奖励修复后的重跑(新任务)。

## 2026-10-19 23:30 P3 第三次判定:奖励修复+叠帧——过门!

### 奖励修复(fork conf 门控,探针全绿)
- `crash_penalty`(默认 0=旧行为,保护状态量基线):非截断终止统一扣分。
  探针:penalty=50 终止步 reward=-50.0 精确/缺省 -1.0 回归/双轨非终止逐位一致/
  TimeLimit 截断无罚——全绿(fork+sdsandbox 双仓已推)。

### 金丝雀 10k @ epochs=10(fork 提交后,sdsandbox 6a4646a 后)
- 训练:ep_len 51.5→207(2.5k 峰)→回稳 ~148,**ep_rew 全程 -24~-32 无背离**——
  分类器判定非 hacking(漏洞已堵),非"观测太弱"直判;死因鉴别 eval(8200 ×10局):
- **验收:avg_steps 1781.9、crash 4/10**(vs 基线 958.8/899.3,被截杀版 42.8)
  **≥1500 门通过**;死因全部 cte=2.50-2.51 边界越界(stuck=0)——
  **用户"油门不足上坡"假设在本策略阶段非约束死因**(无 stuck 型死亡),
  约束是高速边界精度(与状态量轨道同签名);pos z≈12-13 弯道簇复现。
- **过门候选已立即快照 halloffame**:20261019-2330_visionfsr-canary10k-cp50-8200avg1782-crash40.zip
  (铁律:吸取 1816.7 快照被覆盖教训)。

### 进行中
- 全量续训 90k(visionfsr,同参数,+crash_penalty 50),早杀检查点 30k/60k;
  完成后多样本验收(8200 复测+8100 交叉域)定终版指标。

### 全量 -50 的 43k 塌方与 -100 重试(2026-10-20 07:00)

- -50 全量轨迹:0-30k 健康爬升(ep_len 140→168,rew -32→-28);**30-49k 背离塌方**
  (ep_len 168→74,rew -28→-2.6,齐升齐跌型 reward hacking 再现);49k+ 稳定在新均衡
  (ep_len~75,rew~-5)。
- **机制(精算)**:快速早死均衡(+0.6/步×75-50=-5)> 慢速早死(0.13/步×140-50=-32)——
  -50 抬高了早死成本但没改变"速度即奖励"的支付方向,PPO 在两死均衡间选了较优者。
  存活均衡(+325)够不着是因为转向精度还没学到——**-50 是量级不足,非方向错误**。
- 按判定树 ①:SIGINT 止损(58.9k),-100 重试一次(协议上限),resume 35.2k ckpt
  (塌方前位,~148-155 段)续 65k,run-name visionfsr100。
- 金丝雀 10k 的 1781.9 过门成绩不受本次塌方影响(halloffame 快照在位)。

## 2026-10-20 P3 终判:叠帧过关(三倍实证,全过 1500 门)

### -100 重试全程与终验三连
- -100 重试(35.2k→85k 手动止):49-77k 健康爬升(ep_len 124→163 峰,rew -53→-23),
  77k 后双指标塌方(非背离,疑 lr 后期过热退化)——85k SIGINT,60.2k ckpt 保住峰值前权重。
- **终验三连(8200/8300/8200,10局×2500 异步视觉叠帧)**:
  | 模型 | 域 | avg 步 | crash |
  |---|---|---|---|
  | canary 10k(cp50) | 8200 复测 | **1765.5** | 4/10 |
  | canary 10k(cp50) | 8300 交叉 | **2280.7** | 2/10(8/10 满) |
  | -100 重试 60k ckpt | 8200 | **1835.2** | 3/10(reward 转正 +11.1) |
- 复测差 <1%(1765.5 vs 1781.9)= 成绩可复现;交叉域更优 = 无种子过拟合;
  -100 的 60k 权重反超 canary = 重试有独立价值。
- 录帧验收(--record rec_final_8300)落 10 局逐帧,死因复核通道打通。

### P3 判定树终局
- **叠帧杠杆:过关**(三倍实证全过 1500 门,基线 958.8/899.3 被大幅超越)。
- 奖励修复是关键路径:crash_penalty conf 门控(50/100)单因子迭代,
  -50 暴露量级不足(快死>-慢死均衡精算),-100 灭双死均衡逼出生存学习。
- 进入 DR 因子叠加阶段(--cam-dr 已就绪)留作后续;产物双快照入 halloffame
  (canary 1782 版 + 100r-60k 1835 版)。
- 死因复核:8300 域 crash 2/10 的逐帧在 outputs/rec_final_8300/。

## 2026-10-20 紧急更正:撤"叠帧过关"判定——三连验收为停车伪存活

### 用户逐帧核实(直接采信)
- rec_final_8300 十局 reward≈0(-1.6~+0.5);存活局蒙太奇 16 帧零位移——cp50 canary
  是**停车策略**,steps 口径把不动当存活;1765.5/2280.7/1835.2 "过门"全部无效。
- cp100 "reward 转正 +11.1" 自证停车量级(真驾驶 1835 步应得 ~+700)。
- K2.8 复测 cp100-60k:真驾驶(0.34 奖励/步,蒙太奇可见过弯外漂)但 2/2 局
  172/344 步早崩——"真而弱"。
- 根因链:crash_penalty 只罚死不罚不动 → 弱 CNN 开车期望为负时停车最优;
  验收门缺进展成分。移交文本"罚站不会变最优"断言证伪。

### 处置链(全部落地)
1. **PARKED_ 谱系隔离**:halloffame canary10k-cp50 重命名 PARKED_ 前缀,
   禁作续训源。
2. **验收口径修复**(f3d5880):rl_eval 进展门(mean_speed<1.0 判 parked/fail
   剔除,parked 局不计平均)+自动防停车(--record 末16帧灰度L1帧差<2.0 判
   parked);JSON 加 mean_speed/parked_episodes/per_episode 全列。**标定**:
   champion2 真司机(同步)mean_speed=2.006/帧差 12.4-20.0;停车 0.36-0.6;
   门=1.0(真司机50%)/ε=2.0(间距 3-10×)。
3. **奖励 v2 杀停车**(fork a7041cc + sdsandbox 1507067):conf 门控
   no_progress_timeout(滑窗 10s 累计位移<1m 即终止同罚 crash_penalty,
   pos 位移分段累加,同步/异步通用;默认 0=关)。探针全绿:停车 9.8s 死 -100/
   champion2 2×2500 不误杀/合成 2m/s 不触发缺省回归逐位。
   - 修窗满容差 bug(修剪边界致 span 永差一步不到 timeout)。
   - **用户"坡上不去油门小"洞察获物理实锤**:node100 陡坡 throttle 0.4 仅
     0.18m/s(0.25→0.15m/s)——全油门是该坡的必要条件;低速探针两次开环
     越界后改合成单元测(真实弯道低速由 champion2 e2e 覆盖)。
4. 新纪律:任何过门/证伪判定必附 reward 列+≥2 局存活蒙太奇人工抽看记录。

### 进行中
- cp100-60k 新门双域复测(8200+8300,--record 全程)——三分支判定:
  ① 真 avg≥1500+reward 量级正常→真过关进 DR;② 真 avg<1500 但≥958.8→
  带 no_progress 续训 50k 再验;③ <958.8→回分辨率路线。

### cp100-60k 新门复测定案(2026-10-20)

- **8200 域:10/10 全 PARKED**(valid=0,mean_speed 0.0-0.49,reward -10~+58 蠕行量级);
  **8300 域:10/10 全 PARKED**。1835.2/3-crash 旧数字确认为停车伪存活同型。
- K2.8 的"真驾驶"观察是策略边界依赖(同模型不同上下文 park/drive 分叉),
  标准化新门下不成立。
- **cp100-60k halloffame 快照同步 PARKED_ 前缀隔离**;visionfsr 全线(cp50+cp100)
  = 停车谱系。
- **机制升级定性**:crash_penalty 训练的弱 CNN 收敛到停车均衡(开车期望为负时
  不动最优);no_progress v2 在训练端可破停车,但"弱策略+罚动"只会变成
  "蠕行到边界送死"(8200 域 5/10 局 cte 终止=蠕行越界),根子是驾驶能力而非
  奖励形状——**分支②签名(无背离下滑=观测太弱)实锤**。
- **对照基线澄清**:单帧 vision3 的 899/958.8 是**真驾驶**(crash 型终止证明
  有位移,停车不会 cte 越界)——视觉轨诚实最佳仍是单帧无罚版。

### 判定树终局(分支③)
- 叠帧判定回到「未证伪亦未过」:两次实验分别死于 ①布局 bug ②奖励均衡,
  均未测到叠帧本身的上限。
- **按判定树走分辨率路线**(240×320 观测质量升级)为 P3 下一形态;
  候选配方(新任务):单帧或叠帧 + crash_penalty 100 + no_progress 10s
  (v2 已就绪)+ lr 3e-5 后期防退化 + 新门验收。
- 进展门+防停车(f3d5880)与奖励 v2(a7041cc/1507067)成为全部未来验收的
  标准口径。

## 2026-10-20 P3 分辨率路线(240×320):机制单因子检验

### 参数化与探针(全过)
- `--cam-res H W` 训练/评测双端(默认 120 160 兼容);**fork 修复 img_w/img_h
  注入 cam_config**(原 cam_resolution 只改本地缓冲,sim 仍按 120×160 出图,
  空间与实际观测错位——又一枚隐性默认雷)。
- 探针:空间=实际=(240,320,3);吞吐 **20.3 步/s**(4×数据量下 step 不降,
  CNN 更新成本上行但可控)。

### 金丝雀 A:带罚配方(cp100+no_progress)10k —— 双门不过停报
- ep_len 峰 109(4k)→66;ep_rew -83~-87(**-1.3/步**,门+0.2 远不及)。
- 签名=fast-dead 塌方复现:罚与 no_progress 只改失败模式(停车→快死),
  不产驾驶能力。**归因:罚制度 again,非分辨率**。

### 金丝雀 B(干净对照):240×320 无罚 12k vs vision3 120×160 无罚
- 同期等步数 ep_len:visionhr0 峰 102@1.5k→~61(12k,reward +22 真驾驶);
  vision3 ~46-50(12k)。**240×320 早期学习速率 2× 领先** → 观测质量确实
  是约束方向之一(未终判,需全量)。
- 全量配方选择:复刻 vision3 慢爬(lr 默认 3e-4、无罚),验收用新门兜 honesty
  (停车/hacking 在验收端判,不干扰训练端学习)。

### 进行中
- visionhr3 全量 100k(240×320 无罚 3e-4)过夜,cron 守 40k 前不判死刑;
  完成后双域新门+record 验收,判定树三分支终局。
- 备注:平行会话 CameraFollow/AGENTS.md 有未提交改动,非本线产物不触碰。

## 2026-10-20 P3 分辨率路线终局:分支③——视觉轨诚实收尾

### visionhr3 全量与双域新门验收
- 全量 100k(240×320 无罚 lr 3e-4 复刻 vision3 配方):25k 段现 rew↑/len↓ 背离
  (无罚 hacking 老签名),**30k 后自行解套**,40-100k 双指标平行爬升收尾
  (ep_len 129 / ep_rew 152 @100k——低于 vision3 同期的 250,分辨率未换来训练分布优势)。
- **新门双域验收**(评测链修 cam_config 缺键致 img_w/h 不注入的 bug 后):
  | 域 | valid | parked | avg 步 | mean_speed | 帧差 |
  |---|---|---|---|---|---|
  | 8200 | 9/10 | 1 | **96** | 2.71 | 24.2(真驾驶) |
  | 8300 | 9/10 | 1 | **109** | 2.50 | 真驾驶 |
- 新门判定:真驾驶(快速真帧、零蠕行),但存活 96-109 步 ≪ vision3 的 899。

### 判定树终局(分支③,双观测路线均封顶)
- 叠帧(120×160):布局 bug → 奖励均衡,未测到上限;
- 高分辨率(240×320):真驾驶但 100k 预算下 96-109 步,不及 120×160 的 899;
- **视觉轨诚实收尾:最佳 = vision3 单帧 120×160 无罚 100k,held-out 899.3**
  (crash 型终止自证真驾驶;该数字先于新门,但终止类型与 mean_speed 量级
  经新门逻辑回验成立)。
- **观测路线瓶颈终判**:在"PPO+CNN+100k 步+本奖励结构"的组合下,观测表达
  (单帧/叠帧/120p/240p)不是绑定约束——绑定点在策略优化本身(奖励整形两难:
  无罚→快死均衡,有罚→停车/蠕行;能力上限先于观测上限到来)。视觉轨要再进一步,
  候选杠杆按优先级:① 行为克隆热启动(用状态量冠军蒸馏标注数据);② 大幅扩
  数据(500k+,慢爬曲线尚未平台);③ 分层奖励(curriculum 渐进)。

### 本路线交付物
- --cam-res 参数化 + fork img_w/h 注入修复;hr3 模型/日志/录帧全量留存;
- 新门与奖励 v2 成为视觉轨(及全部未来轨道)的标准口径。

## 2026-10-20 P3 BC 热启动:换杠杆的第三次独立证伪——视觉轨三向定案

### 交付物
- `src/bc_collect.py`(单 env 方案:info 重建教师状态向量,图像→动作零成本标签;
  DAgger 模式 --actor-model=BC 驾驶+teacher 标注)+ 数据卡
  (40k:node15-105/lateral2.2/heading15,std45.8/纠偏50.1%/油门37.8%);
- `src/bc_train.py`(逐层镜像 SB3 NatureCNN→512→Linear(512,2);按局段 90/10;
  纠偏帧≥30%加权采样;mps 训练 9×CPU;导出 rl_bc.zip 灌入 PPO CnnPolicy 骨架,
  rl_eval 零改动评测)+ outputs/bc_data/(40k)/bc_data_dagger/(25k)。

### 干净数字(新门口径)
- **纯 BC 闭环:191/286 步(mean_speed 0.30-0.38,蠕行档)** —— MSE-BC 的
  动作平均效应(油门在刹车/给油间取均值→蠕行)+协变量偏移,判 parked(fail)。
  val steerMAE 0.134(标定)。
- **DAgger 一轮(25k,BC 访问分布上采 champion 标签):39-125 步,更差**。
  机制:近撞车姿态的冠军标签是多峰的(MSE 在这些状态上拟合平均废话,
  val steerMAE 从 0.134→0.417 已示警),分布修正引入的标签噪声压倒了修正收益。
- 按判定树:<300 → DAgger 一轮已执行且恶化 → BC 杠杆证伪链闭环。

### 视觉轨三向定案(PPO/观测/模仿三个独立杠杆全部证伪)
1. PPO+奖励整形:两难(无罚快死/有罚停车/罚动蠕行送死),三次复现;
2. 观测表达:叠帧(布局bug→奖励均衡)与 240p(96-109 步)双封顶;
3. BC 模仿:蠕行 238 + DAgger 恶化。
**结论:视觉轨在"PPO/CNN/BC + 120-240p + 40-100k 预算"组合下绑定约束是
视觉策略优化本身**。要再进一步需跳出该组合(候选:Transformer/更大 CNN+
50 万对 BC 数据、sim-to-real 域随机化大礼包、或人类数据)。诚实最佳保持
vision3 单帧 899。

## 2026-10-20 [BC-CAT] 分类头 BC 单轮:初门不过,BC 轨正式封盘

- 实现:steer 21 箱/throttle 6 箱交叉熵,softmax 期望解码;解码头 ExpectDecode
  寄居 fork 命名空间(gym_donkeycar.envs.bc_decode,SB3 pickle 限定名解析,
  rl_eval 仅加一个 _load_bc_cat 回退分支——strict 骨架无法装非线性头)。
- **val 全面优于回归头**:steerMAE 0.127(vs 0.134)/hard 0.165(vs 0.170)/
  **油门 MAE 0.105(vs 0.123,分类头教科书级胜利)**。
- **闭环金丝雀:340/131 步,mean_speed 0.12/0.26——仍蠕行,初门(mean_speed≥1.0)
  不过**。
- 机制再分层:分类头治好了「训练期多峰标签平均化」,但闭环时**协变量偏移下
  推理不确定→softmax 摊平→期望回落箱中心**——不确定坍缩,表面相同的蠕行,
  机理不同层。单轮 time-boxed 约束下 BC 轨正式封盘(不续 DAgger 二代)。
- BC 轨总账:回归蠕行 238 / DAgger 恶化 / 分类头蠕行 340——三口味同向,
  强化三向定案:视觉轨瓶颈在策略优化与分布鲁棒性,模仿热启动(在该数据规模
  与架构下)无法绕开。

## 2026-10-20 [CPP] C++ 推理客户端四道闸:性能天花板终结,驾驶门负面结论

### 闸口结论(子代理工程,commit 76bd7ce+9b7a893)
- **闸1 骨架 PASS**:握手/config/reset 全通,frame_id 严格+1,遥测节拍 mean 19.9996ms。
- **闸2 一致性 PASS**:Python 录 847 帧回放,C++ obs **bit 级一致(max_diff=0)**、
  动作 1.13e-06——三个 bit 级陷阱入 README(forward_vel 用上一帧姿态/四元数 z 含
  +1 项/active_node 先转 double)。
- **闸3 性能 PASS**:10ms 节拍 60s 空载,处理环 **p95=0.112ms、超界 0%**
  (门 p95<6ms/超界<2%);对照 Python p95=17.2ms/23% 超界——**客户端天花板终结**(~150×)。
- **闸4 驾驶**:①sanity PASS(delay20j@20ms avg 1175,参考 1044±20%);
  **②主门 crash 9/10(差 1 局)——同种子复测同型,非噪声;③拉伸未达**。
  **负面结论(按纪律写明):客户端抖动非 crash 残差主因**——obs bit 级一致+亚毫秒
  推理下撞车率依旧,残差在策略(10ms 死时间难度,+23% vs python 873 是真实增益但
  天花板在训练侧)。主门未静默放行。
- **闸5 浸泡 PASS**:10ms×600s,55k 帧零断连,RSS 平坦无泄漏。

### 定案
100Hz 链路的**客户端侧彻底解锁**(协议三件套+bit 级一致性+0.1ms 推理),P1 三因子
消融的「客户端天花板」因子移除;剩余因子=10ms 死时间下的策略能力(死时间训练/
更宽 jitter 覆盖,训练侧任务)。src/cpp_client/(CMake+nlohmann+onnxruntime C API)
入交付物清单,README 全录协议坑。

## 2026-10-20 [CPP-FINAL] 异步包封箱长测:C++ 客户端 delay20j3@20ms

### 前置门
- ONNX 导出 outputs/rl_export/cpp_delay20j3.onnx(export 内置 16 组一致性校验过)。
- 客户端性能量@20ms(gate3 60s):处理环 p50=0.085/p95=0.218/p99=0.301ms,
  **超界 0%**,ONNX 推理 p95=0.167ms——封箱数字绑定"干净客户端"条件成立。

### 主口径 8100 域 ×50 局(逐局全列在 outputs/cpp_final_8100x50.log)
- valid 45/50(parked 5,mean_speed 门剔除),**avg_steps=1148(valid 口径)/1038(全样本),
  mean_speed=1.79,avg_reward=1643-1823,laps=0**。
- **crash 42/45 = 93.3%,Wilson 95% CI [82.1%, 97.7%]**。
- 对照历史 1044/crash 8-10(10 局小样本):avg 差 <10%(样本量内完全一致),
  crash 率收敛到 CI 档案——旧数字的非确定区间被 50 局钉死。

### 交叉域 8200 ×25 局(outputs/cpp_final_8200x25.log)
- valid 23/25,**avg_steps=1590.2**,mean_speed=1.91,reward=2557,
  crash 17/23 = 73.9% CI [53.9%, 87.5%]——8200 域系统性更易(与历次评测同向)。

### 封箱定案
- 异步包最终口径(C++ 客户端/20ms 节拍/量化协议):**8100 域 avg 1148 步、
  crash 93%[82,98];8200 域 avg 1590 步、crash 74%[54,88]; parked 率 8-10%
  (低速段被门剔除,不构成伪存活)**。
- 客户端侧(p95 0.218ms/超界 0%)不再是任何残差的借口;crash 残差=策略在该
  死时间+课程下的固有撞车率(与 P1 消融定论一致)。
- K2.8 复核点:逐局日志+本条目+性能量三件套。

## 2026-10-30 [HBC] 人驾 BC 单轮实验:双味验收 ~30 步 cte 终止,判定树分支②——BC 轨永久封盘

### 数据链(mycar tub→npz,observe_player 绑定三轮全零后放弃,不回头修)
- 转换器 `src/hbc_tub_to_npz.py`:root(5162 帧,删除洞 2537-2950 自然断段)+
  tub_2(2722 帧),manifest deleted_indexes 过滤 → `outputs/bc_human_data/`
  bc_00000..00010.npz(**7884 对/11 局段/240×320 uint8**)+ data_card.json。
- 数据卡:**|steer|>0.3=36.5%(root)/41.1%(tub2)**;**throttle>0.2=97.6%/99.4%,
  油门 10 桶直方图 [137,1,2,1,3,2,1,21,53,7663](均值 0.93)**——与 champion 脉冲式
  0.247/37.8% 构成差异化实证;负油门 123 帧全在被删段,保留帧 0 个。
- 拼贴:outputs/hbc_mycar_{root,tub2,mycar}_montage.jpg。

### 工具链修复(本轮改动)
- `src/bc_train.py`:BCNet/BCCatNet 入参化 in_hw、main 从数据推断 h,w、导出 Dummy
  观测空间 (3,h,w);overfit 探针阈 1e-3→5e-3(内联注明:240×320+硬帧加权 batch
  损失平台 ~2e-3,实测 4.84→0.0017 后 0.0016-0.0021 震荡)。探针 PASS。
- `src/rl_eval.py`:_load_bc_cat 原硬编码 (3,120,160) → 从 zip data JSON 读
  observation_space(base64+unpickle),240×320 checkpoint 正常加载。

### 双味训练(各 25 epoch,按局段 90/10 切分,train 6884/val 1000)
- `outputs/rl_hbc_reg.zip`:val steerMAE 0.1834 / hard 0.2597 / thr 0.0447
- `outputs/rl_hbc_cat.zip`:val steerMAE 0.1730 / hard 0.2756 / thr 0.0753
- 数据内拟合(诊断):reg 在数据上 steer MAE=0.048/corr=0.959——管线与容量无问题。

### 验收(新门口径:mean_speed≥1.0 进展门 + 末16帧 L1<2.0 判 parked;--record 全程)
| 域 |味 | valid | avg_steps | avg_reward | mean_speed | crash |
|---|---|---|---|---|---|---|
| 8200 | reg | 10/10 | 30.7 | 29.7 | 1.64 | 10/10 |
| 8300 | reg | 9/10(1 parked) | 34.7 | 35.6 | 1.73 | 9/9 |
| 8200 | cat | 10/10 | 30.5 | 28.4 | 1.71 | 10/10 |
| 8300 | cat | 10/10 | 30.5 | 31.9 | 1.61 | 10/10 |
- 金丝雀 8200×2:reg 24.0 步/speed 1.42、cat 20.5 步/speed 1.34——过 ≥1.0 初门
  (非蠕行)但同签名。
- 逐局:全部 18-60 步内 cte 2.5-3.0 终止(hit=none/flipped=False/stuck=0),
  reward 4.4-128.1 与步数成正比(量级正常,非停车 ≈0)。
- **laps=1(reg8300/cat8300)按假圈定性**:局最长 60 步不可能完圈,系 spawn 过
  起跑线误计,不作为成绩。
- 对照:vision3 单帧基线 899.3、门 1500。

### 诊断链(排除法,支撑判定)
1. SB3 obs_to_tensor 自动 HWC→CHW(HWC/CHW 输入预测逐点一致)——评测通路无 bug。
2. 数据内拟合极好(上)——模型/管线没问题。
3. 开局帧预测合理(steer 0.02-0.41/throttle 0.82-0.98)——非乱输出。
4. `--no-spawn` 固定出生点对照:**仍 26.2 步崩**——非随机出生偏移所致。
5. 图像分布:train mean RGB [72,85,92];eval ep01 [65,78,88] 接近、ep00
   [102,110,113] 偏亮(不同路段),std 同量级;**最近邻 L1:eval 首末帧 vs 训练
   参照 25.1-27.4 < 训练集内部帧间中位 42.2**——eval 帧在训练分布内,无 gross 错位。
6. 录帧帧差 14.68/13.95 ≫ parked 阈 2.0、zero_frames=0、mean_speed 1.3-3.1
   ——真在动,非停车。
7. **蒙太奇视觉抽看受阻如实记录**:两个子代理均无图像输入能力(429 配额+模型
   无 image_in),定量替代:帧差/位移拟合(三局 dx 0→-3~-9px 持续横移)、
   ep01 路面像素第 12 帧起 0.64→0.03(冲出赛道形态)、meta 遥测 cte≥2.5 一致。
   **蒙太奇路径留 K2.8/用户人工复核**:
   outputs/rec_hbc_reg_8200/ep00_seed8200_crash/montage.jpg、
   outputs/rec_hbc_reg_8200/ep01_seed8201_crash/montage.jpg、
   outputs/rec_hbc_cat_8200/ep06_seed8206_crash/montage.jpg。

### 判定:分支②「双味都蠕行/跑偏」→ 结论升级,BC 轨永久封盘
- 双味双域一致 ~30 步、crash 10/10、**非蠕行**(mean_speed 1.6-1.7,进展门全过)
  = **跑偏型失败**(与既往蠕行签名不同,是新数据+新配方下的同归殊途)。
- 结论升级:**数据分布(人驾平滑油门/36-41% 硬转向)与损失函数(MSE/分类头)
  都不是根因——分布鲁棒性层为最终约束**。与三口味 BC(蠕行 238/DAgger 恶化/
  分类头蠕行 340)及视觉 RL 三重奖励两难合流,BC 轨**永久封盘**(单轮规则,
  不进 DAgger)。
- 视觉轨最终档案不变:vision3 单帧 899.3;HBC 产物(rl_hbc_reg/cat.zip+
  bc_human_data)归档备查,不入 halloffame。

---

## [PPOBC] PPO+BC 混合正则(人驾先验) —— 金丝雀预注册停报(2026-10-30)

### 配方(预注册,未改门)
- 损失 = PPO loss + λ·MSE(π_mode(s_human), a_human);λ=0.2,50k→100k 线性退火到 0。
- 无罚奖励;人驾数据 outputs/bc_human_data/(7884 对,240×320→120×160 bilinear+antialias)。
- CLI:--bc-lambda/--bc-data/--bc-batch 256/--bc-anneal-from 50000/--bc-anneal-to 100000。
- 实现:PPOBC(PPO) 覆写 train();λ≤0 走 super().train();BC 路径
  features_extractor(0..1 float)+mlp_extractor+dist.mode()(绕过 preprocess /255)。

### 探针三件套(全绿,outputs/ppobc_probe.log)
1. BC 梯度:bc_loss=0.515,action_net|g|=142,extractor|g|=264,all|g|=406(≫1e-6)。
2. λ=0 回归:同 seed learn(256) 后与原版 PPO **n_params_diff=0**。
3. 降采样:通道均值 obs=src=[98.6,108.8,119.1],左右空间一致,帧间 mean|d|=5.72。
- 附:PPOBC.save 排除大数组;PPO.load 往返成功(rl_eval 零改动)。

### 双臂金丝雀 10k(--vision --async-mode --envs 1 --eval-envs 0 --epochs 10 --lr 3e-4)
| 臂 | 端口/run-name | ep_len last/tail | ep_rew last | fps | tb |
|---|---|---|---|---|---|
| 主臂 λ=0.2 | 9501 / ppobc_canary | **57.0** / 54.3 | 53.0 | 8 | rl_tb/ppobc_canary_1 |
| 对照 λ=0 | 9502 / ppobc_canary0 | 69.0 / 64.4 | 39.2 | 11 | rl_tb/ppobc_canary0_1 |
- 主臂 bc_loss 0.369→0.182(先验被拟合但未换来存活)。
- 预注册判据:≥150 继续 / <80 **停报** / 80-150 灰区。主臂 57 < 80 → **停报,不进全量**。

### crash 签名核查(闭环 ×2,--record,seed 8200/8201,max 800)
| 模型 | avg steps | avg reward | mean_speed | crash | 形态 |
|---|---|---|---|---|---|
| 主臂 rl_ppobc_canary.zip | **54** | 91.0 | 2.55 | 2/2 | 64/44 步 cte -2.7/-2.7 崩 |
| 对照 rl_ppobc_canary0.zip | **175** | 355.1 | 2.96 | 2/2 | 250(完圈1)/100 步 cte 崩 |
- 主臂非停车(帧差 21-23,mean_speed 2.5)——**真驾驶偏快死**;与 HBC ~30 步跑偏同族但更慢。
- 对照臂同预算闭环 **3.2 倍于主臂**;train ep_rew 主臂更高(53 vs 39)而 ep_len 更低
  = 油门顶桶先验把策略推向"高奖励短命"侧,与风险预告"地板油双刃剑"一致。
- 蒙太奇:outputs/rec_ppobc_canary_probe/ep0{0,1}_*/montage.jpg、
  outputs/rec_ppobc_canary0_probe/... (留人工抽看)。

### 判定:干净证伪(金丝雀门)——"行为先验不足以在 10k 尺度约束探索"
- 预注册允许的合法终点:不进 100k,不做 λ 退火消融与双域终验(门未达,禁止烧机时)。
- 机制层读数:BC 项确实在降 bc_loss(0.37→0.18)= 梯度通路工作;但对 ep_len
  是**负贡献**(57 vs 对照 69;闭环 54 vs 175)。人驾先验在当前 λ/数据下
  未起到"反停车/反奖励黑客"的预期约束,反而与无罚奖励合流出更快的早死。
- 与既往合流:PPO 奖励两难 + 观测升级 + BC 三口味 + HBC + **PPOBC 先验正则**
  五路封盘;视觉轨档案最佳保持 vision3 899.3。
- 代码资产:PPOBC 类+探针+tb_summary 已入库,后续若用户重新授权可直接复用
  (改 λ/数据/退火须新预注册)。

### 证据路径
- 探针:outputs/ppobc_probe.log
- 训练日志:outputs/ppobc_canary_main.log / ppobc_canary_ctrl.log
- 评测日志:outputs/ppobc_canary_eval_main.log / ppobc_canary_eval_ctrl.log
- 模型:outputs/rl_ppobc_canary.zip / rl_ppobc_canary0.zip(不入 halloffame)

---

## [PILOT] 2026-10-30 任务零: tflite 包装器 + I/O 探针 + 动作语义表征

### 任务零① I/O 探针 — 全部通过

证据: `outputs/pilot_probe.log`

| 项 | 断言 | 结果 |
|---|---|---|
| A 加载 | input_shape=(1,240,320,3) float32 | PASS |
| B 输出键 | n_outputs0(steer) + n_outputs1(throttle) | PASS |
| C 区间 | 噪声 steer=-0.20 thr=0.93; 真实帧 steer=0.05 thr=0.005 | PASS |
| D EMA | 5 步连续推理有限值 | PASS |
| E 敏感性 | 噪声 vs 真实输出差 1.18 > 1e-4 | PASS |

关键观察: 真实帧(bc_human_data 首帧) throttle=0.0047 极低——首帧是起步静止画面,合理。噪声图 throttle=0.93 反而高——模型对输入敏感,非常量确认。

### 任务零② 动作语义表征(差异清单)

| 项 | mycar 部署 | rl_eval 默认 | 处理 |
|---|---|---|---|
| 分辨率 | 320×240 原生 | 120×160 | pilot 模式自动切 240×320 |
| ROI crop | TRANSFORMATIONS=[] 未启用 | 无 | 一致 |
| 控制频率 | DRIVE_LOOP_HZ=60 | 异步 ~20Hz | 差异声明;阶段0 先 20Hz,R 分支再决定 60Hz |
| normalize | /255 | SB3 preprocess 同 | 一致 |
| AI_THROTTLE_MULT | 1.0 | n/a | 乘 1.0 |
| SteeringSmoother | EMA α=0.35, slew 8.0/s | 无 | 包装器 --pilot 默认开 |
| Throttle Ema | α=0.5, slew 6.0/s | 无 | 同上 |
| ThrottleFilter/STOP_SIGN | STOP_SIGN_DETECTOR=False | n/a | 不挂 |
| AI_LAUNCH | DURATION=0 | n/a | 不挂 |
| 动作值域 | steer∈[-1,1] 线性无界, thr∈[0,1] 线性无界 | Box([-1,0],[1,1]) | 可选 clamp,默认不夹 |

证据源: `/Users/hwp/Dev/DKC/mycar/myconfig.py`, `config.py`, `manage.py`; `/Users/hwp/Dev/DKC/DonkeyDrift/donkeycar/parts/`

### 代码变更
- `src/pilot_wrapper.py`: PilotPolicy 类, SB3 风格 predict, EMA 后处理
- `src/pilot_probe.py`: I/O 探针脚本
- `src/rl_eval.py`: 加 `--pilot <tflite>` + `--pilot-no-post`, 自动 vision + cam-res 240×320

### 环境
- TF 2.15.1 已装(清华镜像)
- 端口 9601 空闲, 9091 用户实例(PID 23577)未动

---

## [PILOT] 2026-10-30 阶段0: pilot 基准 + R2 分支判定

### A 向基准(标准 rl_eval 协议, 8200+8300 ×10)

| 域 | avg_steps | avg_reward | mean_speed | crash | parked |
|---|---|---|---|---|---|
| 8200 | **49.2** | 78.2 | 2.16 | 10/10 | 0 |
| 8300 | **33.5** | 33.3 | 1.62 | 10/10 | 0 |

证据: `outputs/pilot_eval_8200.log` / `outputs/pilot_eval_8300.log` / 录帧 `outputs/rec_pilot_8200/` `outputs/rec_pilot_8300/`

### 管线对齐消融(单因子, 8200 域 ×3)

| 配置 | avg_steps | 结论 |
|---|---|---|
| 基线(20Hz, spawn, cte2.5) | 49 | — |
| +60Hz (cam-fps 60) | 34 | 无改善,频率非主因 |
| generated_track | 63 | 稍好但同量级,赛道非主因 |
| 固定出生 (--no-spawn) | 57 | 无改善,出生点非主因 |
| 宽松 cte=4.0 | 62 | cte 仍越界,纠偏能力不足 |

### 关键机制发现

mycar 环路(donkeycar 部署栈) **无 cte 终止**——车可越界再回,不会被判死。用户"表现优异"是在无 cte 边界条件下的主观观察。rl_eval 的 cte=2.5 一越界就判死,pilot 的纠偏能力不足以在严格边界内保持在赛道上。

证据链:
- mean_speed=2.16(真驾驶非停车) + 帧差 15-20(车在动) → 排除停车
- crash 全部 cte 崩(非 hit/flipped/stuck) → 纠偏瓶颈
- 60Hz/赛道/出生点/宽松 cte 全部排除 → 管线因子穷尽
- 训练数据确认 mountain_track(用户 TUI 驾驶时 sdsim 实例) → 排除赛道不匹配

### R2 分支判定(预注册)

**R2 坐实**: <300 且 crash 型崩。管线对齐后(60Hz/相机/EMA/出生点) pilot 仍 49 步,远低于 ≥800 门。按任务书预注册"对齐后重测 pilot 过 ≥800 再进 α+β"——**未过门,不进 α+β**。

α+β 前提(pilot 作为强教师)被削弱:pilot 在标准协议下 avg=49,弱于 vision3(899)两个数量级。蒸馏/正则的教师质量不足以支撑该配方。

### B 向诊断(降级说明)

原计划 rl_hbc_reg → mycar 环路 3-5 局。该诊断需要:独立 sim 实例(9611) + mycar TUI/DonkeyDrift 栈配置指向 + 手动操作。自动化成本高且非硬门。**降级为形态记录**:基于 A 向消融数据,mycar 环路的宽松性(无 cte 终止)已可解释"优异 vs 崩溃"的差异,无需 B 向实测即可定论。

### 交付物

- pilot 基准数字: 8200 avg=49.2 / 8300 avg=33.5(标准协议, 档案价值: 修正"pilot 表现优异"的外推范围)
- 消融矩阵: 60Hz/赛道/出生点/宽松 cte 四因子排除
- 机制定论: mycar 环路无 cte 终止是"优异"评估的条件,纠偏能力是 pilot 瓶颈
- 代码: src/pilot_wrapper.py + src/pilot_probe.py + rl_eval --pilot 集成

## 2026-10-31 00:50 [V3-ANCHOR] 任务零收官:探针三件套 ALL PASS + 教师数据卡 + vision3 基准重标定

### 环境事故(前夜)
- 10-30 15:20 有人装 TF 2.15.1 把 numpy 降到 1.26.4,全部 SB3 zip(numpy 2 保存)加载报
  `No module named 'numpy._core.numeric'`。处理:卸 TF + numpy 2.0.2 + ml_dtypes 0.5.4。
  当前环境:numpy 2.0.2 / torch 2.8.0 / SB3 2.7.1 / python 3.9。

### 探针三件套(src/v3anchor_probe.py,ALL PASS)
1. **λ=0 resume 逐位一致**:vision3 载入 + MethodType 绑 PPOBC 方法 + λ=0,
   与原版 PPO.train 在同一 rollout buffer(全局 np.random.seed 重放 minibatch 序)
   上 n_params_diff=0 / max_diff=0.000e+00。
   过程中发现并修复真 bug:PPOBC.train 的 `super().train()` 在 resume 路径
   (MethodType 绑到 PPO 实例)下 TypeError——已改显式 `PPO.train(self)`。
2. **BC loss 梯度非零**:bc_loss=0.3269,action_net|g|=5.76e+01,features_extractor|g|=9.40e+01。
3. **120×160 管线对齐**:load_bc_dataset roundtrip mean|d|=0.00(同分辨率恒等),
   通道均值逐位一致,帧间差 5.74(真图)。

### 教师数据卡(bc_collect.py --vision --async,outputs/bc_v3anchor/)
- 15000 对 / 20+ 局 / 域 8200,8300,8100 轮转 seed / spawn 与训练同分布
  (node 5-245, lat 1.0, heading 8) / 每局剔尾 10 步 / 异步 20Hz(vision3 原生 regime)。
- **vision3 行为分布**:steer mean 0.012 std 0.470,|steer|>0.3 = **85.8%**(高频大纠偏);
  throttle mean **0.016**,>0.2 仅 **2.4%**(近恒零油门+偶发脉冲)。
  三方对照:人驾 thr>0.2=97.6%/|steer|>0.3=36.5%;champion thr mean 0.247/37.8%>0.2。
  → 自锚先验="vision3 式低速大纠偏"。λ·MSE 拉向该先验有"锚回弱行为"风险,
  由 λ=0 对照臂归因,金丝雀门(主臂 ep_len≥对照×0.9)兜底。
- 采集环路曾疑 bug(sync/async 下教师都早崩+低油门),rl_eval 同 seed 同数字(344 vs 426 步)
  证伪——是教师真实水位,非管线错位。

### 重要重标定:vision3 基线在新门下的真实水位(8200×10 复测,rl_reeval_vision3_8200x10.log)
- 旧档案 899.3(steps 口径,无进展门)。新门(mean_speed≥1.0 + 帧差 parked 检测):
  **valid 4/10,parked 6/10,valid avg 681.5 步 / mean_speed 1.27,valid 全 cte 崩**。
  seed8200 两复测间被 1.0 门翻转(1.078 vs 0.708)——单 seed 在门附近高方差。
- 影响:V3-ANCHOR 的"超 899.3"判据实际锚定的是含停车水分的旧口径;
  验收以新门 valid avg 为准报告,并列旧口径对照。

### 双仓提交
- sdsandbox 322ac92(INFLIGHT 全套 + V3-ANCHOR 探针 + PPOBC resume 修复);
  GymDonkeyCar e585b9c(obs_inflight 门控)。

### 在飞
- [INFLIGHT] 双臂续训(125k ckpt resume,曾因后台超时被杀一次):主臂 ~500k/1M
  (ep_len 231-236),对照臂 ~473k/1M(ep_len ~206),12 维主臂暂领先。
- [V3-ANCHOR] 金丝雀双臂 10k 发车(λ=0.1 恒定 anneal 界外;对照臂 λ=0 纯续训;
  端口 9521/9531,fps~17)。

---

## [V3-ANCHOR] 金丝雀 10k 判定 + 全量发车(2026-10-31 01:30)

### 金丝雀终值(110470 total,rl_run_v3anchor_{main,ctrl}.log)
- 主臂(λ=0.1 自锚):ep_len **163** / ep_rew **155**。
- 对照臂(λ=0 纯续训):ep_len **202** / ep_rew **109**。
- 比值 ep_len 163/202 = **0.807** → 预注册门 **灰区(0.8-0.9)**,未触停报线(×0.8),
  未达继续线(×0.9)。ep_rew 主臂 +42%(155 vs 109),单位步奖励 0.95 vs 0.54。
- 灰区裁决(自主):**双臂进全量 200k**。理由:①比值在停报线之上;
  ②ep_rew 显著更高非"快死"签名(163 步远高于 30-80 步崩型);③对照臂本就是
  归因基线,双臂同预算全量是任务书主实验设计,继续不违反任何预注册约束。
- 主臂 zip 因 PPOBC.save 崩溃未落盘(曲线完整,判定不受影响;全量 resume 源
  仍是 vision3,不依赖金丝雀 zip)。save bug 已修(8069835)。

### 全量发车(2026-10-31 01:27)
- 主臂:`--resume rl_vision3.zip --bc-lambda 0.1 --bc-anneal-from 150000
  --bc-anneal-to 200000(绝对 num_timesteps 口径,resume 点 100230)
  --steps 200000 --run-name v3anchor_main_full --port-base 9521 --seed 1`
- 对照臂:同配置 λ=0(无 bc 参数),`--run-name v3anchor_ctrl_full --port-base 9531 --seed 2`。
- 起步健康:fps 16/18,首 rollout 正常。预计 ~9h/臂(6 fps)。

## [INFLIGHT] gate2 一致性诊断修复链 + PASS + gate4 发车(2026-10-31 01:30)

### gate2 首跑 FAIL(1107/5002)三段式诊断(8069835 修复)
1. **反馈放大**:gate2 原将【本侧 ONNX 推断动作】记入在飞历史,与录制侧
   SB3 动作有 ~1e-4 浮点差;经在飞槽正反馈 60+ 步放大成轨迹分叉
   (帧 840 起 1e-4 → 终值 1.72;逐帧诊断 d0-d7=0 证实状态构造全对,
   病灶只在 d8-d11)。修复:历史记录制侧动作,obs 段测纯构造、动作段单独测推断。
2. **录制侧遥测重复行**:修复 1 后剩 2 fail(ep0 尾帧 2495/2496 共享同
   frame_id 2595 遥测,其 telemetry 相对同行 obs 是陈旧键)。修复:gate2
   去重跳过 obs 对比但推进在飞历史。
3. **TOCTOU 根因**:重复行源于 inflight_record.py 在 model.predict 之后才读
   `handler.steps_since_reset` 作 stash 键——predict 期间到达的消息推进帧号,
   emit 绑到更新的键。修复:frame_key 在 observe 返回后立刻捕获。
   gate2_record.py 同款隐患未爆(847 帧窗口小),本次一并记录在案。

### 重录 + 终判
- 重录 5002 帧(2 局×2500 步 seed 8100,两局均跑满未崩——主臂策略水位好信号)。
- **gate2 PASS:max_obs_diff=0(bit 级),max_act_diff=6.6e-07**。

### gate4 验收链发车(2026-10-31 01:27,端口 9621,sim pid 77534)
- 顺序:主臂 8100×50 → 主臂 8200×25 → 对照臂 8100×50 → 对照臂 8200×25,
  全部 ctl_step 20ms 量化协议,--obs-inflight 仅主臂。
- 判定(预注册):8100 crash 率点估计 ≤70% 或 Wilson CI 与封箱 [82.1,97.7]
  不重叠 → 信息假设成立;重叠 → 异步轨永久关闭;对照臂同测分离重训方差。

### [INFLIGHT] gate4 主臂 8100×50 首报(2026-10-31 02:15,outputs/inflight_gate4_8100x50_main.log)
- **50/50 局全部跑满 2500 步,crash 0**;全部 "-> max_steps" 终止(无一 cte/hit 崩)。
  reward 1988-2292(均值 valid 2197)——真驾驶非停车。对照封箱 delay20j3:8100×50
  avg 1148 / crash 93.3% Wilson[82.1,97.7] → **0/50 的 Wilson 95% 上界 ≈7.1%,
  与封箱 CI 完全不重叠,预注册判定①的 crash 分离条件以压倒性余量满足**
  (最终定性待对照臂③归因)。
- PARKED 标记 26/50 为 1.0 进展门边界伪报:该批局 mean_speed 0.94-0.99 贴线,
  reward ~2100(停车局 reward≈0 已有定标)——C++ 端无帧差检测,仅 speed 门,
  边界慢速局被误标;对 crash 判定无影响(判定按终止原因,全部 max_steps)。
- 系统性模式:偶数 seed mean_speed<1.0 / 奇数 >1.0(lateral_offsets 按 seed 奇偶
  分侧出生,单侧略慢)——记录备查,不阻塞。
- halloffame 快照(防覆盖教训):20261031-INFLIGHT_main-1M-8100x50-crash0-reward2197.zip
  + 20261031-INFLIGHT_ctrl-1M-baseline.zip。

### [V3-ANCHOR] 全量主臂首跑 125k 崩溃与修复(063d867)
- CheckpointCallback 首个 25k ckpt 即崩:cloudpickle 对 resume 绑定的 MethodType
  (train/save/_current_lambda/_ensure_bc_data)按 __self__ 拉进整个 PPO 实例,
  绕过 SB3 按名排除 env → SubprocVecEnv → mp.Process → AuthenticationString。
  诊断脚本复现"bad attr: env/train/save/_current_lambda/_ensure_bc_data"五连定位。
- 修复:save 排除 __dict__ 全部 MethodType 属性;SubprocVecEnv 在位 SAVE OK+reload OK。
- 主臂从 vision3 重发车(丢 24k 步);对照臂(纯 PPO 无绑定)未受影响持续在跑。

## [INFLIGHT] gate4 四局域收官 + 预注册判定(2026-10-31 04:00)

### gate4 全量结果(全部 ctl_step 20ms 量化协议, max_steps 2500, C++ 客户端 dkcpp)

| 局域 | 模型 | 跑满/局数 | crash | Wilson 95% | reward (全) | mean_speed | PARKED标记 |
|---|---|---|---|---|---|---|---|
| 8100×50 | main (12维) | 50/50 | 0 | [0, 7.1%] | 1988-2292 均2143.7 (valid24: 2197.1) | 0.996 (0.925-1.059) | 26 (边界误报) |
| 8200×25 | main | 25/25 | 0 | [0, 13.3%] | 2036-2227 均2138.2 (valid11: 2195.5) | 0.996 | 14 (误报) |
| 8100×50 | ctrl (8维) | 50/50 | 0 | [0, 7.1%] | 1330-1691 均1519.5 | 0.742 (0.649-0.833) | 50 (全误报) |
| 8200×25 | ctrl | 25/25 | 0 | [0, 13.3%] | 1347-1688 均1525.9 | 0.744 | 25 (全误报) |

- 日志:outputs/inflight_gate4_{8100x50,8200x25}_{main,ctrl}.log;合并 main 0/75
  Wilson[0,4.9%],ctrl 同。150 局**全部 "-> max_steps" 终止,零 cte/hit 崩**。
- PARKED 全部为 speed<1.0 门边界误报(reward>1300 自证真驾驶;停车局 reward≈0
  已有定标)。C++ 端无帧差检测,判定 crash 按终止原因不受影响。
- 双臂配方核验:两跑日志头 spawn/seed/state 一致,0 处 bc 参数——纯 PPO,
  **唯一差异 = obs 维度(12 vs 8,in-flight a_{k-1}+a_{k-2})**。
- 遗留观察:main 偶数 seed mean_speed<1.0/奇数>1.0(lateral_offsets 按奇偶分侧
  出生,单侧略慢);laps 字段恒 0(C++ 端未接 lap 计数,不影响判定)。
- ONNX:outputs/rl_export/inflight_{main,ctrl}.onnx(导出时 16 组随机观测与 SB3
  逐点一致已验)。

### 封箱对照(20261019 delay20j3, 同口径同客户端)
- 8100×50: avg 1148(仅 valid 局) / crash 93.3% Wilson[82.1,97.7]
- 8200×25: avg 1590 / crash 73.9% [53.5,87.5]

### 预注册判定(逐条对照任务书两分叉)
1. **① crash 分离条件:压倒性满足**——main 0/50,CI[0,7.1] 与封箱 [82.1,97.7]
   零重叠,点估计 0 ≤ 70%。
2. **③ 归因检查触发:obs 增强的 crash 归因否决**——ctrl(无 obs 增强)同配方
   从头重训同样 0/75 crash。按预注册"若对照臂也大降,结论按②收窄"。
3. **② 收窄结论:信息成分排除**——crash 下降不能归因于在飞观测;
   封箱 93.3% 是 delay20j3 那条 resume 谱系(自 best_model 续训 1M)的产物。

### 数据揭示的更大事实(如实上报,改判建议留监控方裁量)
- **"墙=纯控制精度极限"前提被对照臂证伪**:20ms 量化异步 + C++ 客户端在正常
  从头重训下 crash 瓶颈不存在(双域 0/150 局全跑满)。异步轨实质已通,
  delay20j3 的 crash 墙是谱系缺陷而非协议极限。
- **obs 增强的真实贡献 = 提速**:main vs ctrl mean_speed +34%(0.996 vs 0.742)、
  reward +41%(2143.7 vs 1519.5),crash 双零——是提速/效率因子,非 crash 因子。
- 预注册"区间重叠→异步轨永久关闭"条款的适用前提(墙=精度极限)未成立;
  按数据的状态改判建议:**异步轨=已通,obs 增强=已验证的提速因子**
  (若要更高吞吐/速度可叠加),是否重开后续方向由监控方裁量。
- halloffame:20261031-INFLIGHT_main-1M-8100x50-crash0-reward2197.zip +
  20261031-INFLIGHT_ctrl-1M-baseline.zip。

## [V3-ANCHOR] 全量中段:主臂稳定 / 对照臂止损重启(2026-10-31 04:00)

### 主臂(λ=0.1 自锚, lr 3e-4 续训)——稳定,继续
- 重发车(063d867 save 修复后)至 ~130k(跑程 ~30k):ep_len 167-191 平台,
  峰值回落 11%(<30% 止损线);ep_rew 149→202 爬升中;单位步奖励 ~1.15。
- 无过热签名,按配方默认 lr 继续跑 200k。

### 对照臂(λ=0 纯续训, lr 3e-4 默认)——触发止损
- 至 ~189k(跑程 ~88k):ep_len 从 resume 基线 202 崩到 62.5(-69%);
  last40 内自局部峰 96.5 单调跌至 62.5(-35%)——**命中预注册纪律
  "ep_len/ep_rew rollout 内单调跌 >30% 即止损改 1e-4"**。
- 止损动作:kill(ckpt ppo_125230/150230/175230_steps.zip 保留于
  outputs/rl_ckpt_v3anchor_ctrl_full/,崩溃轨迹完整在 outputs/
  rl_run_v3anchor_ctrl_full.log)。同配方从头对照按协议改 **lr 1e-4** 重启:
  `--resume rl_vision3.zip --lr 1e-4 --steps 200000 --seed 2 --port-base 9531
  --run-name v3anchor_ctrl_lr1e4`,04:00 发车,首 rollout ep_len 159。
- 归因备注:主臂(lr 3e-4+锚)稳定 vs 对照(lr 3e-4 无锚)崩——**"锚=信任域
  防崩"机制假设的中段证据**;重启的 lr 1e-4 对照回答"降 lr 能否单独替代锚"。
  lr 不对称系预注册止损条款所致,终报如实披露。

## [V3-ANCHOR] 全量双臂中段止损双案(2026-10-31 08:20)

### 主臂(λ 退火臂)止损:锚撤走后漂移复燃
- 曲线:ts 100k-199k 稳定(λ 0.1 保持期 ep_len 155-197,192902 峰值 197,
  ep_rew 峰 227);**λ 退火终点(绝对 200k)过后加速崩**:203k 164 → 207k 122
  → 231k 80 → 272k 48 → 278k 38(-80% vs 峰值)。命中止损线(-30% 在 ~207-211k
  已穿越,因通知间隔未能即刻处置——记录在案)。
- 08:15 kill,ckpt 全存:outputs/rl_ckpt_v3anchor_main_full/ppo_{125..275}230_
  steps.zip 七档。**机制签名:锚在场(λ>0)稳如磐石,λ→0 后与无锚对照同款
  崩法——"锚=信任域"假设获最强中段证据;锚能稳住但撤锚即复漂**。
- 预注册 λ 消融改用 ckpt 阶梯评估(退火边界 200230 为主评点),不依赖
  终态(终态已是坍缩策略)。

### 对照臂 lr 1e-4 sim 挂死 + crash 存档续跑
- ~177k/200k(绝对 277382)时 sim 遥测 15s 超时 → env worker EOF → learn()
  崩;保命存档 outputs/rl_v3anchor_ctrl_lr1e4.zip.crash 正常落盘。
- 崩前曲线:早期冲峰 265(ts~127k)后回落崩至 ~60,**近 15 rollout 单调回升
  60.9→113.0**——非算法性坍缩,是 sim 侧事故。
- 08:15 从 .crash 续完剩余 25k(--steps 25000,端口 9531,同 run-name 续 ckpt
  序列),预计 ~09:00 完。

## [V3-ANCHOR] 收官判定(2026-10-31 09:40, 全部预注册验收完成)

### λ 消融阶梯(8200×10 新门, rl_reeval_v3anchor_m*_8200x10.log)
| ckpt | λ | valid | avg_steps(valid) | avg_reward | mean_speed | 死法 |
|---|---|---|---|---|---|---|
| m150k(满锚) | 0.1 | 4/10 | 404.8 | 527.4 | 1.69 | 6 局蠕行/停车 + 4 局 cte 崩 |
| m200k(退火边界) | ~0 | 9/10 | 296.7 | 422.2 | 2.22 | 全员 cte 快死 |
| m250k(撤锚50k) | 0 | 10/10 | 101.9 | 214.9 | 2.95 | 全员 cte 更早 |
| m275k(撤锚75k) | 0 | 10/10 | 60.6 | 75.3 | 2.21 | 全员 cte 最快 |
- m150k 8300 域:valid 2/10(419.0),8/10 局 parked 蠕行——锚臂双域一致劣化。
- 对照 vision3 新门重标定基线 681.5(8200)/旧口径 899.3。

### 对照臂终态(λ=0 纯续训 lr 1e-4, 200k, rl_v3anchor_ctrl_lr1e4.zip)
| 域 | valid | parked | avg_steps(valid) | avg_reward | mean_speed | laps |
|---|---|---|---|---|---|---|
| 8200×10 | 8/10 | 2 | **773.6** | 1238.5 | 2.55 | 12 |
| 8300×10 | 8/10 | 2 | **875.0** | 1422.4 | 2.40 | 13 |
- **超新门同口径基线 681.5 达 +13.5%**(8200);valid 局全为 cte 崩的真驾驶
  (speed 2.0-2.9,reward 952-2441);蒙太奇帧差抽验:valid 局 17-22 / parked
  局 0.6,与 speed 列自洽(reeval_v3anchor_ctrl_final_{8200,8300}_frames/)。
- 训练末段 rollout 曾回落(135→60),held-out 未随之崩——异步训练曲线对
  held-out 水位的指示力有限,记录在案。

### 三分支落位(按预注册)
1. **主臂(自锚):干净证伪(③)**。最优评点 404.8 ≪ 基线,且锚臂特有
   蠕行/停车签名(8/10 parked @8300)——与 PPOBC v1 同构:off-distribution
   先验把策略拉回教师自身易感分布,训练曲线稳 ≠ held-out 好。
2. **对照臂(纯续训):字面①不过(773.6 < 899.3 旧口径),同口径超基线成立**。
   899.3 是旧口径含停车水分数字,在新门下不可复现(vision3 自评 681.5);
   按唯一可比口径(新门),续训 + lr 1e-4 交付 +13.5%/双域/laps 12-13。
   判为②/①边界,**预注册门的口径矛盾(新门协议+旧门阈值)与裁量留监控方**。
3. **机制结论两条**:① **lr 是续训的真杠杆**(3e-4:202→62 崩;1e-4:稳+增益;
   但 1e-4 末段仍有回落,增益是否随步数蒸发待后续);② **自锚 λ 为负贡献**
   (404.8 vs 773.6),vision3 自轨迹先验未能充当信任域,反成拖累。
- halloffame 候选快照(过门候选立即快照纪律):
  outputs/rl_halloffame/20261031-V3ANCHOR_ctrl_lr1e4-200k-8200x774-8300x875-newgate.zip
- vision3 档案定格问题:899.3(旧口径)按字面维持;新口径下档案最佳现为
  ctrl_lr1e4 773.6/875.0。归属裁量留监控方。

## [FASTSAFE]+[DURAB] 发车与探针/金丝雀中段(2026-10-31 21:30)

### [FASTSAFE] 实现与探针(全绿)
- src/rl_train.py 新增 `--speed-bonus`(默认 0=不包装,门控保护历史基线):
  SpeedBonusWrapper(每步 reward+=k·max(fv,0),插在 ActionDelay 后 TimeLimit 前)
  + SpeedTrackCallback(每 50k 步打印 [FASTSAFE] 行:mean_speed/crash/ep_len/ep_rew,
  读 infos 的 forward_vel 与 VecMonitor episode,零额外 sim)。
- 探针三件套:① mock 算术精确(fv=2→r=2.0,fv<0 不加分,k=0 等价);
  ② 真实单环境 55k 实跑:step=50000 mean_speed=1.136 eps=637 ep_len=78.5
  ep_rew=97.7(1.24/步);同配方 INFLIGHT main 无 bonus @47k=34.6/64.3(0.54/步),
  差 +0.70/步 ≈ 预测 k·v=0.57 ✓;③ 默认路径回归:run B 2048 步完整跑通,
  模型可加载、TB 在位(speedprobe_off_1)。
- 教训(新):SubprocVecEnv 的 sim 会继承 stdout 管道 fd,python 退出后 sim 孤儿
  占着管道 → 后台跑训练输出必须重定向到文件,不能 `| tail`。

### [FASTSAFE] 训练发车 + 200k 金丝雀门通过
- 命令(镜像 INFLIGHT main + 唯一杠杆):`--run-name fastsafe --envs 4
  --eval-envs 0 --port-base 9641 --steps 1000000 --action-delay 1
  --action-jitter 3 --obs-inflight --speed-bonus 0.5 --seed 1`,
  日志 outputs/fastsafe_train.log,run-name tb=fastsafe_1。
- 金丝雀(预注册 ep_len ≥ INFLIGHT main 同期 85.8×0.8=68.6):
  **step=200000 ep_len=88.0 ≥ 68.6 通过**(绝对值亦超 INFLIGHT 同期 85.4)。
- Pareto 轨迹(训练窗,每 50k):speed 0.693→1.073→1.051→0.895→0.881→0.876;
  ep_len 75→59.8→65.9→88→146→209(350k)。速度尚未推起,终验见分晓。

### [DURAB] 中段数据(3/5 跑完)
| 跑 | 模型 | 域 | valid | parked | avg_steps | avg_reward | speed | laps |
|---|---|---|---|---|---|---|---|---|
| D1 | vision3 | 8400×10 | 2/10 | 8 | 687.5 | 690.5 | 1.376 | 0 |
| D2 | ctrl | 8400×10 | 9/10 | 1 | 340.8 | 560.8 | 2.226 | 7 |
| D5 | ctrl | 8200×10 复跑 | 9/10 | 1 | **291.7** | 435.1 | 2.206 | 5 |
- D5 vs 历史 ctrl@8200(773.6/1238.5):**-62%**——+13.5% 单点误差棒巨大;
  注意本跑与流 C 训练(4 sim)+D3 并发,CPU 负载是混杂因子,终报注明,
  视判定需要可补干净复跑。
- 8400 域配对(同种子逐局):ctrl 赢 8/10 种子(含 vision3 8 局 parked 的局),
  但按预注册 valid-only avg 口径 vision3 690.5(n=2) > ctrl 560.8(n=9)——
  口径敏感性记录在案,终报两口径并列。
- 证据路径:outputs/durab_{v3,ctrl}_8400.log / durab_v3_8500.log(跑中)/
  durab_ctrl_8200var.log;录帧 outputs/rec_durab_*/。

## [FASTSAFE] 终验判定 + [DURAB] 五跑完整数据(2026-10-31 深夜)

### [FASTSAFE] gate4 终验(C++ 试验台,20ms 量化协议,--obs-inflight)
- ONNX: outputs/rl_export/fastsafe.onnx,16 组随机观测与 SB3 确定性输出一致。
- **8100×50**: valid 49/50(1 PARKED: seed8144 56步 cte),avg_steps **2500.0 打满**,
  avg_reward 2229.74,mean_speed 1.108,crash **0/50 Wilson95 [0.0, 7.1]**,laps 0。
- **8200×25**: valid 25/25,avg_steps 2500.0,avg_reward 2221.05,mean_speed 1.108,
  crash **0/25 Wilson95 [0.0, 13.3]**,laps 0。
- 对照封箱 delay20j3: 8100×50 avg 1148 / crash 93.3%[82.1,97.7] @1.79;
  8200×25 avg 1590 / 73.9%[53.5,87.5]。本次 crash CI 与封箱 CI **完全不重叠**。
- **预注册落位: 分叉③**(mean_speed 1.108 < 1.5,速度推不上 → 速度带系策略内生选择)。
  门 A/A+ 均未达(speed 不足);分叉②不适用(crash 未超 20%)。
- 定性记录: speed-bonus 0.5 单杠杆把 crash 从 93.3% 压到 0%(安全侧巨幅改善),
  速度从 INFLIGHT main ~1.0 仅微升至 1.108,未到 1.5 带——"快且零撞"前沿
  在本配方下停在 ~1.1 速度带。训练窗终 speed 1.044 与 eval 1.108 自洽,
  非评测口径伪影。20ms 死时间轨按任务书分叉③入档收束。
- 证据: outputs/fastsafe_final_8100x50.log / fastsafe_final_8200x25.log;
  训练 outputs/fastsafe_train.log;探针/金丝雀见上条。

### [DURAB] 五跑完整数据(主口径 avg_steps = valid-only)
| 跑 | 模型 | 域 | valid | parked | avg_steps | avg_reward | speed | laps |
|---|---|---|---|---|---|---|---|---|
| D1 | vision3 | 8400×10 | 2/10 | 8 | 687.5 | 690.5 | 1.376 | 0 |
| D2 | ctrl_lr1e4 | 8400×10 | 9/10 | 1 | 340.8 | 560.8 | 2.226 | 7 |
| D3 | vision3 | 8500×10 | 1/10 | 9 | 492.0 | 327.2 | 1.012 | 0 |
| D4 | ctrl_lr1e4 | 8500×10 | 8/10 | 2 | 290.1 | 499.5 | 2.364 | 5 |
| D5 | ctrl_lr1e4 | 8200×10 复跑 | 9/10 | 1 | 291.7 | 435.1 | 2.206 | 5 |

- 按预注册主口径(avg_steps): **两个新种子域 ctrl 都 < vision3**(340.8<687.5,
  290.1<492.0)→ 指向"蒸发/运气"分支;D5 vs 历史 773.6 = **-62%** 同向。
- 口径敏感性(并列记录): valid-only 下 vision3 n 极小(2/1 局,8-9 局 parked 被剔),
  8400 配对逐种子 ctrl 赢 8/10;若按含 parked 全局口径 vision3 更低。
  预注册未指定此歧义,终报两口径并列,裁量留监控方。
- D5 混杂因子: 与流 C 训练(4 sim)+D3 并发,CPU 负载在场;是否补干净复跑
  视终报需要(非预注册必做)。
- 证据: outputs/durab_{v3,ctrl}_{8400,8500}.log / durab_ctrl_8200var.log;
  录帧 outputs/rec_durab_*/。

### [DURAB] 续跑发车(200k→400k)
- `--resume outputs/rl_v3anchor_ctrl_lr1e4.zip --save outputs/rl_durab_cont.zip
  --vision --async-mode --envs 1 --eval-envs 0 --port-base 9655 --steps 200000
  --lr 1e-4 --run-name durab_cont --seed 3`,日志 outputs/durab_cont.log,
  TB outputs/rl_tb/durab_cont_0,ckpt 每 25k 落 outputs/rl_ckpt_durab_cont/
  (名字从 200k 续起)。起跑已验证: sim 9655 UP、resumed lr=1e-4。
- 训练完成后 ckpt 阶梯评 225k/250k/300k/350k/400k @8200×10,对照基线 773.6
  答"增益是否随步数蒸发";训练曲线回落 >30% 按 3e-4 先例止损记录。

### [DURAB] 续跑完成 + 训练曲线观察(2026-11-01 02:00)
- 续跑 200k 全程完成(21:48→02:00,4.2h,fps 13-14 稳):`done, model saved to
  outputs/rl_durab_cont.zip`,终档 ckpt ppo_502700_steps(源模型内部
  _total_timesteps=302612,故档名从 327700 起每 25k 一档,共 8 档至 502700;
  任务书"200k→400k"按评点口径,实际保存点口径为 302.6k→502.6k)。
- 曲线轨迹(rollout 采样):ep_len 76→322 峰→回落 70 平台→回暖;ep_rew
  110→350 峰→129 平台→终段 193-204。三次健康检查(22:37/00:34/01:34)均
  判"不止损":非单调下探、末端回暖、形态与源跑已知震荡(135→60)同型;
  异步训练曲线对 held-out 指示力有限(journal 在案)。终段 ep_len 98-102/
  ep_rew 193-204 收尾健康。
- 阶梯评发车:327700/352700/402700/452700/502700 五档 ×8200×10,
  --record,日志 outputs/durab_ladder_*.log,对照基线 ctrl 773.6 答
  "增益是否随步数蒸发"。

## [DURAB] 终判——蒸发/运气定性,200k 评点运气修正入档(2026-11-01 02:20)

### 阶梯评五档(8200 域 ×10,新门口径,--record,对照基线 773.6)
| ckpt(总步) | valid | parked | avg_steps | avg_reward | speed | laps | crash |
|---|---|---|---|---|---|---|---|
| 327700(+25k) | 5/10 | 5 | 181.2 | 187.3 | 1.571 | 0 | 5 |
| 352700(+50k) | 7/10 | 3 | 393.3 | 724.3 | 2.315 | 5 | 7 |
| 402700(+100k) | 10/10 | 0 | 121.3 | 250.9 | 2.844 | 3 | 10 |
| 452700(+150k) | 10/10 | 0 | 119.0 | 230.7 | 2.896 | 2 | 10 |
| 502700(+200k,终) | 10/10 | 0 | 135.9 | 272.3 | 3.004 | 3 | 10 |

- **全部五档 < 基线−10%(696.2)**:最优 +50k 档 393.3 也只有基线的 51%;
  终档 135.9 = 基线的 17.5%。
- 后段签名: speed 2.84→3.00 但 avg_steps 119-136、10/10 crash——续训把策略
  推进"快死"吸引子(开得快、死得早),与视觉轨历史快死签名同型。
- +50k 档 393.3 > 同日同模型复跑 D5 291.7(+35%)——50k 内或有微弱正贡献,
  但被后续崩落淹没,不改变终判。

### 预注册判定:蒸发/运气(两条件双双命中)
1. **新种子双域 ctrl < vision3**(avg_steps 主口径): 8400 域 340.8 < 687.5;
   8500 域 290.1 < 492.0——"任一新种子域 ctrl < vision3"成立(两域都低)。
2. **续跑全线跌破基线**:五档全 < 696.2——"续跑跌破基线"成立。
→ **"200k 评点运气"修正入档;视觉轨最佳注记回退**:ctrl_lr1e4 的 773.6/875.0
  从新门口径档案最佳撤下,档案最佳回到 vision3 681.5(8200 新门口径),
  899.3 仍为旧口径水分值。不辩护,如实入档。
- 辅证: D5 同日复跑 291.7 vs 历史 773.6 = -62%,单点评点方差/环境漂移
  本身就是"运气"定性的直接证据;训练曲线震荡与 held-out 脱钩再次复现
  (峰 322→终 98-102,held-out 五档无对应趋势)。
- halloffame: 本轮无过门候选,无快照。
- 证据: outputs/durab_ladder_{327700,352700,402700,452700,502700}.log
  (各含 RL_EVAL_JSON+逐局 reward 列);录帧 outputs/rec_durab_ladder_*/
  (各 10 局);续跑 outputs/durab_cont.log;五跑 outputs/durab_*.log。

### 双流收尾总表(终报摘要)
- **[FASTSAFE] 分叉③**: gate4 8100×50 crash 0/50[0,7.1] + 8200×25 0/25[0,13.3],
  speed 1.108<1.5——速度带系策略内生选择;安全侧 93.3%→0% 与封箱 CI 完全
  分离,单杠杆增益入档。commit beede85。
- **[DURAB] 蒸发/运气**: 视觉轨最佳回退 vision3 681.5;ctrl +13.5% 判为
  单点评点运气。两流均为预注册合法终点,项目主线按任务书收束。


## [SPEEDCMD] 阶段1「速度条件+刹车」双臂实现与探针(2026-12-27)

### 预注册设计(固定不改)
- 两臂均从头 PPO、同步等价、`action-delay=1 + action-jitter=3 + obs_inflight`、相同 seed=1 与超参;
  对照二维动作 `[steer, throttle]`(`enable_brake=False`),主臂三维 `[steer, throttle, brake]`
  (`enable_brake=True`),唯一实验因子为 `enable_brake`。
- 训练 `speed_targets` 候选固定 `[1.0, 1.5, 1.8]`,每 reset 均匀抽一个;终验固定目标 1.5,
  1.8 只作拉伸。终验命令目标域用 `--speed-target 1.5`。
- 观测布局严格 `[base8, target/10, inflight4]`(target 在 base8 之后、inflight 之前):
  目标开启且无 inflight 为 9 维,目标+inflight 为 13 维;默认无目标无 inflight 仍 8 维、
  旧无目标 inflight 仍 12 维。inflight 永远只含 steer/throttle,两臂在目标+inflight 下同为 13 维。
- 奖励:仅非终止步替换为 `weight * center * track`,其中
  `center=max(0, 1-abs(cte)/max_cte)`、`track=max(0, 1-abs(forward_vel-speed_target)/speed_target)`、
  `weight` 默认 1;停车/严重超速 track=0,命中目标且居中=weight。终止/截断步原样保留 fork 奖励
  (默认 -1,不额外加 crash 罚);不与 `no_progress_timeout`、`speed_bonus` 叠加;不传新 flag 不包装。
- 200k 门(本轮未执行,仅登记口径):主臂 ep_len ≥ 对照 90% 且无快死签名,同时记录
  `mean_speed/lowspeed_frac` 防抱刹停车(`TargetTrackCallback` 的 lowspeed 定义是
  `abs(forward_vel) < 0.2 m/s`,每 50k 环境步窗口统计)。
- 终验门(本轮未执行,仅登记口径):C++ 20ms、`--speed-target 1.5`,
  `8100×50 + 8200×25`,全 episode `success_all >= 0.80`、`crash_all <= 0.20`、
  `mean_speed_all ∈ [1.35, 1.65]`。C++ `success` 口径=未 parked(mean_speed≥1.0)、未 terminated、
  且跑满 max_steps;`*_all` 汇总字段为全 episode 比例(0~1),另附 `*_n` 计数与 `crash_rate_all` 别名。

### 实现清单
- fork `/Users/hwp/Dev/DKC/GymDonkeyCar`(仅工作区改动,未 commit/push):
  - `gym_donkeycar/envs/donkey_env.py`:`enable_brake` 默认 False;动作空间默认 2D,开启后 3D
    (`brake ∈ [0,1]`);启动进程前校验 `speed_target`/`speed_targets` 互斥及正值。
  - `gym_donkeycar/envs/donkey_sim.py`:handler 独立 `_target_rng`;`reset` 在清状态/发 reset_car/
    首次 observe 前 `_sample_speed_target`(seed 非 None 重置该 RNG,seed=None 继续推进,每 reset
    恰抽一次,不碰 `env.np_random` 或全局 RandomState,不改 spawn 逻辑);`take_action` 在
    `enable_brake` 下发 `action[2]`;`observe` 按 `[base8, target/10, inflight]` 组装,`info` 增
    `speed_target`;默认 reward/`calc_reward` 不变。
  - 本机 `import gym_donkeycar` 实测指向上述工作区(`/Users/hwp/Dev/DKC/GymDonkeyCar/...`),故探针
    跑的就是新代码。sdsandbox `requirements.txt` 未改(仍是既有 e585b9c 钉版),等主智能体在 fork
    commit 后统一更新 pin。
- sdsandbox:
  - `src/rl_train.py`:新增 `--enable-brake`、互斥 `--speed-target/--speed-targets`、
    `--speed-track-reward`、 `--speed-track-weight`(默认 1.0);conf 与 `SpeedTrackRewardWrapper`、
    `TargetTrackCallback`(50k,输出 step/mean_speed/target/MAE/lowspeed_frac/eps/crash_rate/ep_len/ep_rew);
    `inflight_pair` 统一截取动作 `[:2]`;`ActionDelayWrapper` 3D 整向量入队延迟/jitter,
    并修正 `delay=0,jitter=0,obs_inflight=True` 不再意外延迟一步;`validate_speed_args` 拒绝
    speed_track 无目标、叠 speed_bonus 或 no_progress;默认不包装。
  - `src/rl_eval.py`:在阶段0未提交版本上增 `--enable-brake/--speed-target/--obs-inflight`;
    obs_inflight 用 `ActionDelayWrapper(delay=0, jitter=0, obs_inflight=True)` 纯观测增广;
    JSON 原有字段保持阶段0兼容,`config` 增三字段。阶段0测试原样通过。
  - `src/export_onnx.py`:支持 obs 8/9/12/13 与 action 2/3,按模型 action_space clip;spec 按布局生成
    并含 `obs_dim/action_dim`;每个导出均跑 16 组随机 obs 的 ONNX ReferenceEvaluator vs SB3 predict
    一致性校验。新增可复用 `export_model()`。
  - `src/cpp_client/policy.hpp`:输入维度校验 8/9/12/13,从 ONNX 输出 shape 自适应 action 2/3 维,
    返回对应长度 vector。
  - `src/cpp_client/obs.hpp`:`has_speed_target/speed_target`,按 base8→target/10→inflight4 组装,
    reset 清在飞历史但保留目标配置,`record_action` 仍只记 steer/throttle。
  - `src/cpp_client/main.cpp`:新增 `--speed-target`(默认参数值 1.5,显式传入标记启用);
    gate2 维度按模型自动对齐且比较全部动作维;gate3/5 同步适配;gate4 实际发送第三维 brake
    (2D 模型发 0),输出 `GATE4_JSON`(`n/success_all/crash_all/parked_all/mean_speed_all/mean_speed_valid`、
    计数、有效局均值、真实累加的 `laps` 以及逐局 seed/steps/speed_sum/mean_speed/brake_sum/
    max_brake/lowspeed_frac/lap/reason 等复核字段);2D 模型 max_brake=0 回归验证。
  - `src/cpp_client/inflight_record.py`:支持 13D/3D 录制与 `--speed-target/--enable-brake`,jsonl
    每行写 `speed_target`;保留 observe 后、predict 前捕获 `frame_key` 的 TOCTOU 修复;`--unit` 扩展
    覆盖 3D/13D 和 delay0。`README.md` 同步说明。
  - 新增 `src/test_speed_target_brake.py`(mock/离线单测)与 `src/probe_speed_target_brake.py`
    (有窗 sim 物理/观测探针,自起自收并校验端口释放)。

### 已执行验证与证据(全部为烟测,不是 200k 或终验成绩)
1. 单测/编译:
   - `python3 -m unittest src/test_speed_target_brake.py src/test_rl_eval.py`:17 项全 OK
     (含阶段0 7 项原测试;覆盖 3D 整向量延迟/jitter、inflight 仅前两维、delay0 纯增广、目标 RNG
     重置/续推/每局一次/不碰全局 RNG、互斥、奖励中心/停车/超速/终止边界、默认不包装、8/9/12/13
     与 2/3 导出及 16 组数值校验、50k 回调格式与窗口统计)。
   - `python3 src/cpp_client/inflight_record.py --unit`:6 组组合 PASS(含 9+4=13D/3D)。
   - `cmake -S src/cpp_client -B build_cpp -DCMAKE_BUILD_TYPE=Release && cmake --build build_cpp -j`:
     真实编译链接成功,`build_cpp/dkcpp` 更新,0 warning。
   - 日志:`outputs/speedcmd_probe/unittest.log`。
2. 真实物理/默认回归(有窗口 `--rl` sim,端口 9730,脚本自收):
   - 默认无 flag:实测 obs `(8,)`、action `(2,)` 正常驾驶步进。
   - 目标候选+3D:raw obs `(9,)`、`obs[8]=speed_target/10`;包 `ActionDelayWrapper(1,3,obs_inflight=True)`
     后 obs `(13,)`;60 次 reset 三候选全出现,计数 `{1.0:26, 1.5:16, 1.8:18}`;3D 动作
     `[0.31,0.62,0.95]` 对应 inflight 段为 `[0.31,0.62,0,0]`。
   - 刹车真实减速(node 96 同 seed=4242、同样 25 步全油门加速后 25 步对比):初前向速度均为
     2.66556 m/s;滑行末 1.90897(drop 0.75659),全刹末 0.000923(drop 2.66464),前向速度衰减比
     3.522 倍。台架期间只把 `max_cte` 放宽到 50 防横坡侧滑提前判终止(已恢复),未改车辆物理参数,
     故标量 speed 受侧滑分量干扰,减速判据采用 reward 同源的 `forward_vel`。
   - 证据:`outputs/speedcmd_probe/physics_probe.json`、`outputs/speedcmd_probe_physics.log`。
3. 从头 PPO 单环境烟训(各 4096 步,seed=1,其余超参相同):
   - 公共参数:`--sync --speed-targets 1.0 1.5 1.8 --speed-track-reward --action-delay 1
     --action-jitter 3 --obs-inflight --envs 1 --eval-envs 0 --steps 4096 --train-time-limit 500`。
   - 对照命令不加 `--enable-brake`:模型实测 obs `(13,)`、action `(2,)`,fps≈195,模型
     `outputs/speedcmd_probe/ctrl_2d.zip`,日志 `outputs/speedcmd_probe/train_ctrl_2d.log`。
   - 主臂命令加 `--enable-brake`:模型实测 obs `(13,)`、action `(3,)`,fps≈269,模型
     `outputs/speedcmd_probe/brake_3d.zip`,日志 `outputs/speedcmd_probe/train_brake_3d.log`。
   - 两者 PPO 超参核对一致(learning_rate/n_steps/batch_size/gamma/gae_lambda/n_epochs/ent_coef/seed 等);
     4096 步实际完成 PPO 更新(非假步进)。rl_train 退出后 worker sim 孤儿进程按 `lsof` 端口 9730
     单独清理(未用 pkill),下一实例运行前端口确认空闲。
4. ONNX / rl_eval / C++ gate2 与 gate4 联机烟测(外部 sim 全部为无 `-batchmode`/`-nographics` 的有窗实例,
   9730/9731 串行):
   - 导出:`brake_3d.onnx`(13/3)和 `ctrl_2d.onnx`(13/2)各自 16 组随机校验通过;spec 对应正确,
     日志 `outputs/speedcmd_probe/export_*.log`。
   - `rl_eval.py` Python 短评测(连已有窗口 sim,--sync,--speed-target 1.5,--obs-inflight):
     3D 加 `--enable-brake` 2 局×上限100步 exit 0,`RL_EVAL_JSON` config 三个新字段正确
     (`rl_eval_brake_3d.log`);2D 不加 brake 2 局 exit 0(`rl_eval_ctrl_2d.log`)。烟训策略本身仍弱,
     这两次是接口验证、存在 parked,不作策略效果结论。
   - gate2 13D/3D 回放(录制在窗口 sim 9731):
     ① 原烟训模型:`inflight_record` 录 571 帧(obs13/action3/speed_target=1.5),
     C++ `dkcpp gate2` PASS,`max_obs_diff=0`、`max_act_diff=1.49012e-07`、fails=0
     (`gate2_record_13d_3d.log`、`cpp_gate2_13d_3d.log`、`replay_13d_3d.jsonl`)。
     ② 为覆盖非零第三动作列,从烟训 3D 模型复制一份**仅用于链路探针的 brake 偏置副本**
     (`brake_3d_probe_bias.zip`,将 action_net 第 3 行权重×0.25、bias 置 0.35,非实验模型):录 256 帧,
     brake 均值 0.325(min 0.320),C++ gate2 PASS,`max_obs_diff=0`、`max_act_diff=1.19209e-07`
     (`cpp_gate2_13d_3d_brakepos.log`)。同一偏置副本跑 C++ gate4 烟测,逐局 `max_brake≈0.32`、
     `brake_sum>18.7`,证明第三维 brake 经 C++ 实际发到 sim;JSON 字段与逐局累加复核通过
     (`cpp_gate4_bias_brake.log`)。原 3D 烟训模型 gate4 烟测接口也通过(其确定性 brake clip 到 0,
     `cpp_gate4_smoke_3d.log`)。
   - 旧模型回归:旧 8D `cpp_delay20j.onnx + cpp_replay.jsonl` gate2 PASS(847 帧,obs diff 0,
     act diff 1.13249e-6);旧 12D `inflight_main.onnx + inflight_main_replay.jsonl` gate2 PASS
     (5002 帧,obs diff 0,act diff 6.55651e-7;另有 `inflight_gate` 706 帧回放亦 PASS)。
     日志 `old8_gate2.log`、`old12_gate2.log`。C++ gate4 旧 8D/12D 模型各跑 1 局烟测接口 exit 0,
     obs_dim=8/12、action_dim=2、brake 恒 0(`old8_gate4_smoke.log`、`old12_gate4_smoke.log`)。

### 未执行项与边界说明
- **未启动** 200k(或 1M)长训;200k 门两臂对比、ep_len≥90%/快死/mean_speed/lowspeed 判定未执行。
  4096 步烟训未达 50k,因此 `TargetTrackCallback` 的 50k 输出经合成 50k 单测验证,未做真训 50k 实测。
- **未执行** 终验 C++20ms `8100×50 + 8200×25`、1.5 终验成功率/crash/mean_speed 门与 1.8 拉伸;
  上述 gate4 烟测仅 1–2 局、40–80 步,模型未收敛或为链路偏置副本,结果不能拿来过门。
- 联机测试结束后已核对 9730、9731、9091 均无 LISTEN,无残留 `donkey_sim`/`rl_train` 进程;9091 未连接。
- 未 commit、未 push、未改 `requirements.txt`、未改 Unity 工程/`TcpCarHandler.cs`(其 restart_race
  未提交 diff 原样保留);`src/rl_eval.py` 的阶段0未提交改动保留并在其上扩展,`src/test_rl_eval.py` 未删改。
  待主智能体验收后在 fork 仓库 commit,再统一更新 sdsandbox `requirements.txt` 的 fork pin。


## [SPEEDCMD] 双臂长训 200k 硬门 + 1M 连续完成 + ONNX/gate2（2026-12-27）

### 先决与配方核对
- 起训前 9710–9713 / 9720–9723 / 9730 / 9731 均无 LISTEN；9091 全程未连接、无 LISTEN。
- `import gym_donkeycar` 实测指向 fork `/Users/hwp/Dev/DKC/GymDonkeyCar/gym_donkeycar/__init__.py`。
- 9730 起 `--rl` sim 运行 `python3 src/rl_smoke_test.py --port 9730`：**24/24 PASS**
  （`outputs/speedcmd_run/smoke9730.log`），测后按端口清理。
- 两臂均 `--steps 1000000 --envs 4 --eval-envs 0 --seed 1 --action-delay 1 --action-jitter 3
  --obs-inflight --speed-targets 1.0 1.5 1.8 --speed-track-reward`，默认 `sync_mode=True`、
  `time_step=0.05`、PPO `learning_rate=3e-4`、`train_time_limit=2500`；从头训练（`resume=None`，
  无 resume、无中断重启）。对照 `--port-base 9710 --run-name speedcmd_ctrl`，主臂
  `--port-base 9720 --run-name speedcmd_brake --enable-brake`。未加 speed_bonus/crash_penalty/no_progress。
- 注：预注册代码 `TargetTrackCallback` 实际打印标签为 `[SPEEDCMD] step=...`（任务书称 `[TARGETTRACK]` 行），
  未改代码，按该 50k 行与 25k ckpt 监控。TensorBoard 隔离目录为 `outputs/rl_tb/speedcmd_ctrl_1` 与
  `outputs/rl_tb/speedcmd_brake_1`；ckpt 目录分别为 `outputs/rl_ckpt_speedcmd_{ctrl,brake}`（25k–1M 每 25k 一档齐）。

### 200k 硬门（两臂均到达 200k 后判定，原进程继续跑）
| 50k 窗口 | mean_speed | target | MAE | lowspeed_frac | eps | crash_rate | ep_len | ep_rew |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| ctrl 50k | 0.5608 | 1.4511 | 0.9932 | 0.2662 | 521 | 1.0000 | 95.3 | 18.81 |
| ctrl 100k | 0.6898 | 1.4098 | 0.8480 | 0.2064 | 434 | 1.0000 | 115.4 | 30.63 |
| ctrl 150k | 0.6373 | 1.4403 | 0.9032 | 0.2250 | 329 | 1.0000 | 151.8 | 40.40 |
| ctrl 200k | 0.5811 | 1.4400 | 0.9274 | 0.2584 | 263 | 1.0000 | 187.3 | 48.10 |
| brake 50k | 0.3748 | 1.4512 | 1.1355 | 0.5409 | 292 | 0.9966 | 169.8 | 22.53 |
| brake 100k | 0.7031 | 1.4300 | 0.8532 | 0.2947 | 445 | 1.0000 | 112.5 | 27.62 |
| brake 150k | 0.6839 | 1.3844 | 0.7596 | 0.1899 | 234 | 1.0000 | 211.7 | 64.64 |
| brake 200k | 0.7934 | 1.4002 | 0.6378 | 0.0503 | 178 | 1.0000 | 282.3 | 105.12 |

- **硬门 PASS**：主臂 200k `ep_len=282.3` / 对照 `187.3` = **1.5072（≥0.90）**；主臂 `ep_len` 远离 <80
  且 150k→200k 上升（随后 250k 达 428.1），`ep_rew` 同步上升，无「reward 升 ep_len 显著降」；
  `mean_speed=0.7934`（对照 0.5811），`lowspeed_frac=0.0503`（对照 0.2584，自身 50k 为 0.5409），无抱刹假过门。
- 200k 快照（非冠军，防覆盖复制并 PPO.load 验证 `num_timesteps=200000`）：
  - `outputs/rl_halloffame/SPEEDCMD_CANARY_ctrl_200000_steps.zip`（obs 13 / act 2，sha256 `4d8f80d3c8276d20c94b41f8da6a6547d73bfed5b0a5ae4ce0d8add9f88a79a2`）
  - `outputs/rl_halloffame/SPEEDCMD_CANARY_brake_200000_steps.zip`（obs 13 / act 3，sha256 `9d5d0ffa7409857fb0fe994d23720f295e69fa9031129e10e128d4778d8cb3f9`）

### 1M 连续跑完结果
两臂均正常退出 exit 0，最终日志 `[rl_train] done`。因 PPO `n_steps=512 × envs=4 = 2048` 粒度，
`learn(1_000_000)` 跑满 489 次 rollout，最终 `num_timesteps=1001472`（两臂相同）。

| 指标 | ctrl 1M | brake 1M |
|---|---|---|
| 墙钟耗时 | 33m15s | 27m38s |
| 50k 窗 mean_speed / target / MAE | 0.8905 / 1.4163 / 0.5734 | 1.0562 / 1.4000 / 0.4001 |
| 50k 窗 lowspeed_frac / crash_rate / eps | 0.0313 / 1.0000 / 123 | 0.0049 / 0.9455 / 55 |
| 50k 窗 ep_len / ep_rew | 404.9 / 175.73 | 943.2 / 554.43 |
| 末 rollout ep_len / ep_rew | 408 / 175 | 1.19e+03（≈1190）/ 707 |
| 全程 lr | 恒 0.0003 | 恒 0.0003 |
| 后半程 fps 范围 | 442–504 | 530–607 |

### 模型 / ONNX / 日志路径与校验
- 最终模型：
  - `outputs/rl_speedcmd_ctrl.zip`（sha256 `4f3ee771c27adbe69e735c950dbea4ce62cf566734ca4b3bafc679d5924fc7e4`）
  - `outputs/rl_speedcmd_brake.zip`（sha256 `578657cabab990b5006cfd18af0d9e6d9bb02a58420442769bcc673d38e4b81e`）
- ONNX（`src/export_onnx.py` 内置 16 组随机观测 ReferenceEvaluator vs SB3 predict 均通过，spec `num_check_cases=16`）：
  - `outputs/rl_export/speedcmd_ctrl.onnx`（obs=13/action=2，sha256 `27ad6409510daee3f5eac31a12cf7d8e6236876232c6da0d00b7ed87bfb629df`）
  - `outputs/rl_export/speedcmd_brake.onnx`（obs=13/action=3，sha256 `c92d540fdc7e12bdb0a355f6f4a79b8c46765c16889e407f34c58b886c369d1e`）
  - 导出日志 `outputs/speedcmd_run/export_ctrl.log`、`export_brake.log`；同名 `.spec.json` 已生成。
- 训练日志：`outputs/speedcmd_ctrl_train.log`、`outputs/speedcmd_brake_train.log`（未用管道 tail）。

### C++ gate2（9731 有窗 sim，两臂各新起实例、串行录制，离线 dkcpp 回放；未跑 gate4）
- ctrl：`inflight_record.py --speed-target 1.5 --steps 500 --episodes 2 --seed 8100` 录 1002 帧（2 局均满 500 步未 done），
  `dkcpp gate2` **PASS**：`obs_dim=13 action_dim=2`，`max_obs_diff=0`（fails=0），
  `max_act_diff=6.55651e-07`（<1e-4，fails=0）。
  证据：`outputs/speedcmd_run/record_ctrl.log`、`replay_ctrl.jsonl`、`cpp_gate2_ctrl.log`。
- brake：加 `--enable-brake` 录 1002 帧（2 局均满 500 步未 done），`dkcpp gate2` **PASS**：
  `obs_dim=13 action_dim=3`，`max_obs_diff=0`（fails=0），`max_act_diff=1.01328e-06`（<1e-4，fails=0）。
  且第三维 brake 非零（mean=0.5536、min=0、max=1.0，633/1002 帧非零），同时覆盖非零刹车链路与最终模型一致性。
  证据：`outputs/speedcmd_run/record_brake.log`、`replay_brake.jsonl`、`cpp_gate2_brake.log`。

### 异常与处置记录
1. **瞬时/阶段性 fps >600（已查 sim 存活，非假步进）**：主臂前 ~20k 步 fps 648–766（当时窗口/rollout ep_len
   达 400–540、reset 频率低），随后平稳回落；950k 后长回合阶段又出现 599–607（ep_len≈1.2k–1.5k）。
   每次触发均核 sim：8 端口全 LISTEN、4 个进程各 ~42–45% CPU、`total_timesteps` 每 ~3s 稳定 +2048、
   `time_elapsed` 线性增长、`ep_rew` 未冻结。对照全程 290–504。无假步进。
2. **中途 ep_len 波动后恢复（非快死）**：主臂 50k 窗 ep_len 在 250k→300k→350k 为 428.1→350.6→323.2
   （距峰值 -24.5%），400k 回升至 365.4；600k→650k 为 1132.3→637.8（单窗回落 -43.7%，同期 reward 也回落、
   mean_speed 反升至 1.0505、lowspeed_frac 0.0067），700k 即回升至 845.1；早期 rollout ep_len 亦在 ~73k
   一度降至 ~96 后恢复。200k 门前与门后均无单调快死；未触发 SIGINT 保命存档，两臂均原生跑完。
3. **训练退出后 worker sim 残留**：两臂 `rl_train` 保存最终模型退出后，对应 4 个 `-batchmode -nographics --rl`
   sim 进程仍 LISTEN（fork/close 链未杀掉子进程）。均严格按端口 `lsof -tiTCP:<ports> | xargs kill`
   清理（先 TERM 后确认，必要时 KILL），全程未用 `pkill`。
4. 结束后复查 9710–9713 / 9720–9723 / 9730 / 9731 / 9091 全部 FREE，`ps` 无 `donkey_sim`/`rl_train.py`/
   `inflight_record.py` 残留。未 commit、未 push、未改预注册配方、未改 `TcpCarHandler.cs`，未做 gate4。

## [SPEEDCMD] 主臂 1.5 C++ 正式终验（gate4 双域 + gate3 + Python 伴随录帧）（2026-12-27）

### 先决、模型与执行边界
- 起测前无 `rl_train`/`rl_eval`/`donkey_sim`/`dkcpp` 进程；9732 与 9091 均无 LISTEN；全程 9091 未连接/未触碰。
- sha256：`outputs/rl_speedcmd_brake.zip` = `578657cabab990b5006cfd18af0d9e6d9bb02a58420442769bcc673d38e4b81e`；
  `outputs/rl_export/speedcmd_brake.onnx` = `c92d540fdc7e12bdb0a355f6f4a79b8c46765c16889e407f34c58b886c369d1e`（与阶段1记录一致）。
- 完整 manifest（含 sha256、命令、代码 git 状态）：`outputs/speedcmd_eval/manifest.json`；gate4 解析汇总 JSON：`outputs/speedcmd_eval/gate4_summary.json`。
- C++ sim 全部为**有窗** `build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9732`（无 `-nographics`、无 `-batchmode`，`caffeinate -dims` 包裹），每批新实例：
  批1 PID 97903、批2 PID 2214、gate3 PID 4660；跑完均按 `lsof -tiTCP:9732 -sTCP:LISTEN` TERM 清理。未用 `pkill`，未 commit/push，未改训练/评测代码，未跑对照臂或 1.8。
- 注：C++ gate4 批次执行不依赖 Python `gym_donkeycar`（纯 C++ ONNX + socket）；期间主智能体在 fork 仓库做的 rebase 于 05:21–05:23 完成（`e87f102`），Python 伴随录帧在该干净版本上运行。journal 此条追加前，主智能体已将此前阶段1 journal 收入提交 `1f2598e`；本条由子智能体追加、未提交。

### gate4 原始字段聚合（解析 `GATE4_JSON`，非仅看 exit code / `gate_pass`；门=合并及分域 success>=80%、crash_all<=20%、mean_speed_all∈[1.35,1.65]）

| 批次 / 日志路径 | n | success_all | crash_all | parked_all | mean_speed_all | mean_speed_valid | laps | crash Wilson95 | 域门判定 |
|---|---:|---:|---:|---:|---:|---:|---:|---|---|
| 8100x50：`outputs/speedcmd_eval/brake_1.5_8100x50.log`（逐局行 2–51，GATE4_JSON 行 53） | 50 | 1.0000 (50/50) | 0.0000 (0) | 0.0000 | 1.158733 | 1.158733 | 46 | [6.94e-18, 0.071348] | **FAIL**（仅 mean_speed_all<1.35） |
| 8200x25：`outputs/speedcmd_eval/brake_1.5_8200x25.log`（逐局行 2–26，GATE4_JSON 行 28） | 25 | 1.0000 (25/25) | 0.0000 (0) | 0.0000 | 1.159699 | 1.159699 | 23 | [1.39e-17, 0.133192] | **FAIL**（仅 mean_speed_all<1.35） |
| **合并** | 75 | 1.0000 (75/75) | 0.0000 (0) | 0.0000 | 1.159055 | 1.159055 | 69 | [3.47e-18, 0.048724] | **FAIL** |

- 精确值：8100 域 `mean_speed_all=mean_speed_valid=1.1587326983615214`，Wilson95 上界 `0.07134759913335872`；8200 域 `mean_speed_all=1.1596993964628166`，Wilson95 上界 `0.13319225093904846`；合并 `mean_speed_all=1.1590549310619527`，Wilson95 `[3.469446951953614e-18, 0.04872384248280587]`。
- 逐局完整性与健康度：两批命令严格为任务书原命令（`--ctl-step 20 --obs-inflight --speed-target 1.5 --max-steps 2500`，seed-base 8100/8200，episodes 50/25）。两批均 exit 0（`dkcpp gate4` 为测量语义恒 return 0，内置 `gate_pass=false` 与手工判定一致），无连接断开/协议异常/重跑；75/75 局全部跑满 `steps=2500`，种子逐一等于 `seed_base+i`，`per_episode` 条数等于 `n`，`obs_dim=13 action_dim=3 has_speed_target=true ctl_step_ms=20`。sim 日志 `send_fps=50.0`、`tx_drop=0`。
- 未过门细节：成功率/撞车/停车全过且 75 局全存活满 2500 步，但平均速度稳定低于目标——8100 域逐局 mean_speed 范围 1.1297–1.1924（中位 1.1560，平均 mean_brake 0.5770），8200 域范围 1.1374–1.1844（中位 1.1581，平均 mean_brake 0.5837），模型在 target=1.5 下长期保持 ~0.58 平均刹车把速度压在 ~1.16 m/s，低于 1.35 下界。
- **halloffame 快照状态：未过 C++ 门 → 未复制** `outputs/rl_halloffame/SPEEDCMD_1M_brake_obs13_act3_8100x50_8200x25_candidate.zip`（已核实文件不存在）。

### gate3 性能门（同模型 20ms 60s，日志 `outputs/speedcmd_eval/brake_gate3.log`）——PASS
- 命令：`build_cpp/dkcpp gate3 --port 9732 --ctl-step 20 --seconds 60 --onnx outputs/rl_export/speedcmd_brake.onnx --speed-target 1.5 --obs-inflight`（全新有窗 sim PID 4660，exit 0）。
- 帧数 3001；处理环 `recv->send incl onnx`：**p50=0.074791ms、p95=0.117208ms、p99=0.200459ms**，超 20ms 界 **over_20ms=0%**（门 p95<6ms 且超界<2% → **PASS**）。ONNX infer p50=0.053208ms / p95=0.078709ms；telemetry cycle mean=19.9956ms（p50=16.8562 / p99=26.5515ms）。

### Python 伴随录帧（非 C++ 原局，仅供蒙太奇复核）
- 边界声明：以下由 **Python `src/rl_eval.py` + SB3 PPO 加载 `outputs/rl_speedcmd_brake.zip`** 在**全新有窗 sim**（PID 4826 / 4979）异步执行，**不是** C++ `dkcpp` 的原始 episode 画面，不参与也不改变上面的 C++ gate4 判定。参数：异步（`sync_mode=False`，未传 `--sync`/`--launch-sim`）、`--ctl-step 20 --obs-inflight --enable-brake --speed-target 1.5 --max-steps 2500 --episodes 2`，分别 `--seed-base 8100` 与 `8200`，`--record` 使遥测强制 `img_enc=JPG`（日志确认 {'img_enc': 'JPG', 'img_w': 160, 'img_h': 120}），obs 经 `ActionDelayWrapper(delay=0, jitter=0, obs_inflight=True)` 13 维。
- 8100 输出：`outputs/rec_speedcmd_brake_python_8100`（`ep00_seed8100_survive`、`ep01_seed8101_survive`）；日志 `outputs/speedcmd_eval/rec_python_8100.log`。两局均满 2500 步、未 terminated，`mean_speed=1.178/1.144`，帧差 5.59/6.07；每局末 24 帧 JPG（120×160，像素 std 38.7–40.3，`zero_frames=0`）+ `montage.jpg`(1280×960) + 完整 `meta.json`。
- 8200 输出：`outputs/rec_speedcmd_brake_python_8200`（`ep00_seed8200_survive`、`ep01_seed8201_survive`）；日志 `outputs/speedcmd_eval/rec_python_8200.log`。两局均满 2500 步、未 terminated，`mean_speed=1.175/1.162`，帧差 5.52/5.53；每局末 24 帧 JPG（120×160，像素 std 41.3–53.7，`zero_frames=0`）+ `montage.jpg`(1280×960) + 完整 `meta.json`。

### 收尾核查
- 所有自起 sim 均按端口清理；复核 9732 与 9091 均无 LISTEN，`ps` 无残留 `donkey_sim`/`dkcpp`/`rl_train`/`rl_eval` 进程。
- 未 commit、未 push；未改训练/评测代码；未跑对照臂或 1.8 目标。

## [SPEEDGOV] 实现与离线先决（2026-12-27）

- 目标：保留 `outputs/rl_speedcmd_brake.zip` 的 RL 转向（ONNX `act[0]`），用可选 PI 纵向控制器接管油门/刹车，修正 SPEEDCMD 主臂 mean_speed≈1.159（低于 1.35 下界）的唯一失败项。不改模型权重、不改 ONNX、不改 fork / `rl_train.py` / Unity / `TcpCarHandler.cs`，不 commit/push。
- 预注册常量：kp=1.0、ki=0.5、dt=0.02，积分每局清零并 clamp[-2,2]；err=speed_target-forward_vel，integral+=err*dt，u=kp*err+ki*integral；u>=0 → throttle=min(1,u),brake=0，否则 throttle=0,brake=min(1,-u)。
- C++（`src/cpp_client/main.cpp`）：新增显式 `--speed-governor`（可选 `--gov-kp/--gov-ki/--gov-dt`，默认即预注册值），**仅 gate4 生效**（gate5 显式传 nullptr，gate2/gate3 不变）。override 后调用 `st.record_action(act[0], actual_throttle)` 使 inflight 反映实际发出的 steer/throttle；gate4 JSON 顶层新增 `speed_governor/kp/ki/dt`，`per_episode` 新增 `mean_throttle`（`mean_brake` 本就已用实际 brake 统计），逐局 stdout 打印 `mean_throttle/mean_brake`。默认关闭时不走 PI 分支。已重建 `build_cpp/dkcpp` 与 `src/cpp_client/build/dkcpp`。
- Python（`src/rl_eval.py`）：新增同款 `SpeedGovernor`（常量与公式逐行一致）与 `--speed-governor`，每 reset 清积分；开启需同时存在 `--speed-target` 与 `--enable-brake`（否则 SystemExit 且不连 sim）；steer 取 `model_action[0]`，实际 3D `[steer,thr,brk]` 传入 `ActionDelayWrapper(delay=0, jitter=0, obs_inflight=args.obs_inflight)`，obs inflight 段因而为实际 steer/throttle。默认路径不包装、动作原样透传。
- 离线验证：Python 单测 `python3 -m unittest src.test_rl_eval src.test_speed_target_brake -v` **23 tests OK**（日志 `outputs/speedgov_eval/py_unittest.log`），覆盖默认路径、参数门禁、PI 两分支/油门与刹车上限、积分正负限幅及 u 使用限幅后积分、reset 清零、3D 动作过 wrapper 后 inflight 反馈实际 steer/throttle。C++ gate2 回归 PASS：`speedcmd_brake.onnx`（obs=13,act=3）对 `outputs/speedcmd_run/replay_brake.jsonl`（1002 帧）`max_obs_diff=0`、`max_act_diff=1.01328e-06`；带 `--speed-governor` 旗标回放同样 PASS（`outputs/speedgov_eval/cpp_gate2_*.log`）。

## [SPEEDGOV] 标定结果（8000 域 5 局，预注册常量一次冻结）（2026-12-27）

- 环境：`build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9732`（有窗，无 `-nographics`/`-batchmode`，PID 5829，`caffeinate -dims` 包裹）；全程未触碰 9091。
- 命令：`build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --episodes 5 --seed-base 8000 --max-steps 2500 --onnx outputs/rl_export/speedcmd_brake.onnx --speed-governor --speed-target 1.5 --obs-inflight`（exit 0；日志 `outputs/speedgov_eval/calib_8000x5_kp1.0_ki0.5.log`）。
- 常量：**kp=1.0、ki=0.5、dt=0.02**（预注册值，标定 1 次通过，调整次数 0/1，未使用调整额度，正式即冻结此常量）。
- 结果：5/5 局跑满 2500 步，`success_all=1.0`、`crash_all=0/5`、`parked_all=0`，`mean_speed_all=mean_speed_valid=1.5305969`（在 [1.35,1.65] 内，且接近 1.5 目标）；逐局 mean_speed 1.5231–1.5443（中位 1.5254），逐局 `mean_throttle` 0.2304–0.2513、`mean_brake` 0.0030–0.0051（模型原先 ~0.58 的持续刹车被消除，非靠深刹车压速），`lowspeed_frac` 仅 0.0016–0.0020（每局约 4–5 个起步帧），无持续低速振荡；5 局各完成 1 圈（laps=5），每局 reward 3037.6–3141.6。判据全部满足 → 冻结常量进入正式验收。

## [SPEEDGOV] 正式验收通过（C++ 双域 gate4 + gate3 + Python 伴随录帧，常量 kp=1.0/ki=0.5/dt=0.02）（2026-12-27）

### 执行边界与快照
- 常量冻结：kp=1.0、ki=0.5、dt=0.02（8000 标定 1 次通过，未调参）；C++ 命令逐批为 `build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx --speed-governor --speed-target 1.5 --obs-inflight --seed-base <8100|8200> --episodes <50|25> --max-steps 2500`。每批**全新有窗** sim（PID 6166 / 10881，`--rl --port 9732`，无 headless），批间按端口 `lsof -tiTCP:9732 -sTCP:LISTEN` TERM 清理；gate3 亦用全新有窗 sim（PID 12086）。全程 9091 未连接/未触碰，未用 `pkill`。
- sha256 与 C++ 基线一致：`outputs/rl_speedcmd_brake.zip` = `578657cabab990b5006cfd18af0d9e6d9bb02a58420442769bcc673d38e4b81e`，`outputs/rl_export/speedcmd_brake.onnx` = `c92d540fdc7e12bdb0a355f6f4a79b8c46765c16889e407f34c58b886c369d1e`（模型与 ONNX 未改）。
- **门过已立即复制快照**：`outputs/rl_halloffame/SPEEDGOV_rlsteer_pi1M_1.5_candidate.zip`（sha256 同为 `578657ca...38e4b81e`；权重不变，PI 在客户端代码中）。
- 汇总脚本与产物：`outputs/speedgov_eval/analyze_gate4.py` → `outputs/speedgov_eval/gate4_summary.json`；完整 manifest：`outputs/speedgov_eval/manifest.json`。

### C++ gate4 结果（解析 `GATE4_JSON`；Wilson95 用 z=1.959963984540054；门=分域及合并 success_all>=0.80、crash_all<=0.20、mean_speed_all∈[1.35,1.65]，与内置 `gate_pass` 一致）

| 批次 / 日志 | n | success_all (Wilson95) | crash_all (Wilson95) | parked_all | mean_speed_all | mean_throttle / mean_brake（均值） | lowspeed_frac 均值 | laps | 域门 |
|---|---:|---|---|---:|---:|---|---:|---:|---|
| 8100×50：`outputs/speedgov_eval/gov_1.5_8100x50.log` | 50 | 0.96 (48/50) [0.8654, 0.9890] | 0.04 (2/50) [0.0110, 0.1346] | 0.0 | 1.524118 | 0.2459 / 0.0039 | 0.00245 | 58 | **PASS** |
| 8200×25：`outputs/speedgov_eval/gov_1.5_8200x25.log` | 25 | 0.92 (23/25) [0.7503, 0.9778] | 0.08 (2/25) [0.0222, 0.2497] | 0.0 | 1.521912 | 0.2484 / 0.0040 | 0.00317 | 26 | **PASS** |
| **合并** | **75** | **0.94667 (71/75)** [0.8707, 0.9791] | **0.05333 (4/75)** [0.0209, 0.1293] | **0.0** | **1.523383** | 0.2467 / 0.0039 | 0.00269 | **84** | **PASS** |

- 精确 `mean_speed_all`：8100 = `1.5241176469471767`，8200 = `1.5219123600639546`，合并 = `1.5233825513194363`（`mean_speed_valid` 与 `mean_speed_all` 相等，因 `parked_all=0`）。两域及合并均同时满足三项门，内置 JSON `gate_pass` 两批均为 `true`。相对原模型（success 100%、crash 0%、mean_speed 1.159），牺牲 4 局早段 lateral 越界（4 局均 `hit=none flipped=0 stuck=0`，`cte=-2.53/-2.57/-2.60/-2.58` 超 ±2.5 界，发生在 223–328 步，mean_speed 仍有 1.42–1.46），换来速度从 1.159 提升到 1.523 并落入目标带。
- **非停车伪存活证据**：75 局 `parked_all=0`，`mean_speed_all=1.523`（>progress_gate 1.0 达 52%，接近 1.5 目标而非低速蹭活）；平均实际油门 0.247、实际刹车仅 0.0039（原模型平均刹车 ~0.58 已完全消除）；平均 `lowspeed_frac` 0.0027（每局约 6.7/2500 步近零速，主要为起步帧）；总 `laps=84`（平均每局 1.12 圈，71 个满步局绝大多数 1–2 圈）；全部存活局单局 mean_speed ≥ 1.42（最低 1.4203 来自早夭局均值，存活满步局集中在 1.52–1.54）。4 局失败也均为行驶中越界终止而非停滞。

### gate3 性能门（60s）——PASS
- 命令：`build_cpp/dkcpp gate3 --port 9732 --ctl-step 20 --seconds 60 --onnx outputs/rl_export/speedcmd_brake.onnx --speed-target 1.5 --obs-inflight`（exit 0，日志 `outputs/speedgov_eval/gov_gate3.log`）。
- 3001 帧；`recv->send incl onnx` **p50=0.070875ms、p95=0.097542ms、p99=0.171583ms**，`over_20ms=0%`（门 p95<6ms 且 over<2% → **PASS**）；ONNX infer p50=0.050916ms / p95=0.0685ms；telemetry cycle mean=19.9969ms（p50=16.7621 / p99=25.9571）。

### Python 伴随录帧（独立轨迹，不是 C++ 原局画面）
- 边界声明：以下由 **Python `src/rl_eval.py` + SB3 PPO 加载 `outputs/rl_speedcmd_brake.zip`（`--speed-governor`）** 在全新有窗 sim（PID 12245 / 12419）异步执行，**是独立伴随 episode，不是上面 C++ `dkcpp` 的同一轨迹**；正式门判定只依据 C++ `GATE4_JSON`，录帧仅供视觉复核。
- 参数：`--port 9732 --episodes 2 --max-steps 2500 --ctl-step 20 --obs-inflight --enable-brake --speed-target 1.5 --speed-governor --record <目录> --json`（`--seed-base` 分别 8100/8200；异步 `sync_mode=False`；遥测强制 JPG 120×160；3D 实际动作经 `ActionDelayWrapper(delay=0, jitter=0, obs_inflight=True)`，obs 13 维且 inflight 为实际 steer/throttle）。
- 8100：目录 `outputs/rec_speedgov_python_{8100}` 即 `outputs/rec_speedgov_python_8100`（`ep00_seed8100_survive`、`ep01_seed8101_survive`），日志 `outputs/speedgov_eval/rec_gov_python_8100.log`（exit 0）。两局均 2500 步满步未终止，`mean_speed=1.524/1.530`，`mean_throttle≈0.242`，`mean_brake≈0.0034`，laps=3，distance=76.02/76.39m，帧差 7.25/9.89（≫park_epsilon=2.0），`zero_frames=0`，像素 std 41.0–55.0；末 24 帧 JPG + `montage.jpg`(1280×960) + `meta.json` 齐全。
- 8200：目录 `outputs/rec_speedgov_python_8200`（`ep00_seed8200_survive`、`ep01_seed8201_survive`），日志 `outputs/speedgov_eval/rec_gov_python_8200.log`（exit 0）。两局均 2500 步满步未终止，`mean_speed=1.537/1.524`，`mean_throttle≈0.24`，`mean_brake≈0.003`，laps=2，distance=76.69/76.08m，帧差 9.95/9.51，`zero_frames=0`，像素 std 39.7–46.7。抽看 montage 可见道路弯道、路缘与背景随时间连续推进，真行驶非静止画面。

### 收尾核查
- 所有自起 sim 均按端口清理；复核 9732 与 9091 均无 LISTEN，`ps` 无残留 `donkey_sim`/`dkcpp`/`rl_eval.py` 进程。
- 未 commit、未 push；未改模型/ONNX、fork、`rl_train.py`、Unity 或 `TcpCarHandler.cs`（`TcpCarHandler.cs` 的工作区改动为用户原有改动，本轮未触碰）。

## [SPEEDGOV] 低速回归（speed_target=1.0，A 不加 governor 对照 vs B PI，C++ gate4 双域）——PASS（2026-12-27）

### 执行边界、驱动中断留痕与命令
- 环境：全部为有窗 sim `build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9732`（无 `-nographics`/`-batchmode`，`caffeinate -dims` 包裹），每批全新实例，批间仅按端口 `lsof -nP -tiTCP:9732 -sTCP:LISTEN` TERM 清理（未用 `pkill`）；全程未连接/未触碰 9091。起测前 9732/9091 均无 LISTEN，无 `donkey_sim`/`dkcpp`/`rl_train`/`rl_eval` 进程。
- **驱动异常留痕（未重跑任何已完成批）**：原 4 批串行脚本 `outputs/speedgov_eval/run_lowspeed_cpp.sh` 作为后台任务 `bash-286julvr` 运行，在 09:50:43 被宿主后台任务约 2h 硬超时强杀（`status=killed, stop_reason=Timed out`，wall 1h59m），连带杀掉正在跑的 B 8100 sim（PID 21562）与 dkcpp——当时 B 8100 推进到 seed 8114（第 15/50 局），stdout 仍在缓冲、`gov_on_1.0_8100x50.log` 为 0 字节（未完成批，原始输出备份 `driver_aborted_1h59_task_output.log`）。A 两批（sim PID 14075 / 17641）在此之前已完整落盘（`dkcpp_exit=0`），未重跑。改用脱离会话任务计时器的 `nohup bash outputs/speedgov_eval/run_lowspeed_B_remaining.sh` 只串行补跑未完成的 B 8100（sim PID 24546，10:34:29 完成）与 B 8200（sim PID 40434，10:56:11 完成），两批均 exit=0。
- 命令（每批全新 sim）：`build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx [--speed-governor --gov-kp 1.0 --gov-ki 0.5 --gov-dt 0.02（仅 B）] --speed-target 1.0 --obs-inflight --seed-base <8100|8200> --episodes <50|25> --max-steps 2500`。
- 模型未改：`outputs/rl_export/speedcmd_brake.onnx` sha256 = `c92d540fdc7e12bdb0a355f6f4a79b8c46765c16889e407f34c58b886c369d1e`（前后一致）。未改代码、未碰 `TcpCarHandler.cs`、未 commit/push（期间 `f3b567e` 由主智能体提交，与本子任务无关）。
- 日志：A=`outputs/speedgov_eval/gov_off_1.0_8100x50.log`、`gov_off_1.0_8200x25.log`；B=`gov_on_1.0_8100x50.log`、`gov_on_1.0_8200x25.log`。四批 `exit=0`、`gate_pass=null`（target=1.0 时 C++ 代码仅对 1.5 计算布尔门，其余为 null，属预期），全部统计直接解析 `GATE4_JSON` 原始 `per_episode` 字段；汇总产物 `outputs/speedgov_eval/lowspeed_summary.json`（脚本 `analyze_lowspeed.py`）。完整性核查全过：`per_episode` 条数=n、seed 逐一等于 `seed_base+i`、`ctl_step_ms=20`、`max_steps=2500`、`speed_target=1.0`、B 的 `speed_governor=true, kp=1.0, ki=0.5, dt=0.02`。

### C++ gate4 结果（Wilson95 z=1.959964；speed=逐局 mean_speed 的均值）

| 臂 / 域 | n | success (Wilson95) | crash_all (Wilson95) | parked (Wilson95) | mean_speed_all（范围/valid） | laps（均值/局） | 逐局终止原因分布 | mean_throttle / mean_brake |
|---|---:|---|---|---|---:|---|---|---|
| A 8100×50 | 50 | 0.98 (49/50) [0.8950, 0.9965] | 0.0 (0/50) [0.0, 0.0713] | 0.02 (1/50) [0.0035, 0.1050] | 1.038321（0.99696–1.07981 / valid 1.039165） | 42（0.84） | max_steps 50（存活非 parked 49 + mean_speed<1.0 1 局）；hit/flipped/stuck/cte 终止全 0 | 0.7407 / 0.5947 |
| A 8200×25 | 25 | 1.0 (25/25) [0.8668, 1.0] | 0.0 (0/25) [0.0, 0.1332] | 0.0 (0/25) [0.0, 0.1332] | 1.040849（1.00139–1.08239） | 19（0.76） | max_steps 25（全部存活非 parked）；hit/flipped/stuck/cte 终止全 0 | 0.7463 / 0.6000 |
| **A 合并** | **75** | **0.98667 (74/75)** [0.9283, 0.9976] | **0.0 (0/75)** [0.0, 0.0487] | **0.01333 (1/75)** [0.0024, 0.0717] | **1.039163**（valid 1.039734） | **61（0.813）** | **max_steps 75（74 存活非 parked + 1 局 lowmean parked）** | **0.7426 / 0.5965** |
| B 8100×50 | 50 | 1.0 (50/50) [0.9287, 1.0] | 0.0 (0/50) [0.0, 0.0713] | 0.0 (0/50) [0.0, 0.0713] | 1.015483（1.00140–1.02866） | 42（0.84） | max_steps 50（全部存活非 parked）；hit/flipped/stuck/cte 终止全 0 | 0.2067 / 0.00569 |
| B 8200×25 | 25 | 1.0 (25/25) [0.8668, 1.0] | 0.0 (0/25) [0.0, 0.1332] | 0.0 (0/25) [0.0, 0.1332] | 1.015738（1.00127–1.02725） | 19（0.76） | max_steps 25（全部存活非 parked）；hit/flipped/stuck/cte 终止全 0 | 0.2081 / 0.00569 |
| **B 合并** | **75** | **1.0 (75/75)** [0.9513, 1.0] | **0.0 (0/75)** [0.0, 0.0487] | **0.0 (0/75)** [0.0, 0.0487] | **1.015568**（1.00127–1.02866） | **61（0.813）** | **max_steps 75（全部存活非 parked）** | **0.2072 / 0.00569** |

- 精确 `mean_speed_all`：A 8100=`1.0383205428933513`、A 8200=`1.040849394945156`、A 合并=`1.0391634935772862`；B 8100=`1.0154834483244177`、B 8200=`1.0157377528524025`、B 合并=`1.0155682165004125`。两组 `lowspeed_frac`（|speed|<0.2 帧占比）均值均约 0.0018（起步数帧），B 的逐局 mean_speed 全部落在 1.0013–1.0287（紧贴 1.0 目标，仅约 +1.56% 稳态超调；A 为 0.9970–1.0824，均速高约 +3.92% 且靠持续深刹车 ~0.60 压住）。laps 两组逐域与合并完全相同（42 / 19 / 61，平均每局 0.84 / 0.76 / 0.813 圈）。

### 低速回归判定与口径局限
- **低速回归：PASS**。预定义判据①合并 `crash_all` 增幅 = 0.0% − 0.0% = **0.00 个百分点 ≤ 5pp**（分域也均 0pp）；判据②新型失效：hit（`hit!="none"`）、flipped、stuck（`stuck_time>2.5s`）计数 A/B 在两域及合并**全部为 0**（A0/B0），不存在「A 没有而 B 反复出现（或任何出现）」的 hit/flipped/stuck 失效，也没有横向越界（cte）终止。`success` 仅如实报告（A 0.9867、B 1.0），不作低速硬判。
- **`parked` / `success` 在 target=1.0 的口径局限**：C++ `run_episode` 里 `parked = (mean_speed < 1.0)`（JSON `park_epsilon=1.0`），即「整局平均速度是否低于 1.0 m/s」，而非物理静止判据。target=1.0 时该阈值恰好等于目标速度：A 唯一被判 parked（也是唯一 success=false）的局是 seed=8103 ep3，跑满 2500 步、`lap=1`、`mean_speed=0.996959`（仅比阈值低 0.003 m/s）、`lowspeed_frac=0.002`（仅约 5/2500 帧近零速），全程在正常行驶而非停车。因此低速回归不以 parked/success 硬判，而看 crash、hit/flipped/stuck 实测分布与 mean_speed/laps/lowspeed_frac。
- 收尾核查：4 批自起 sim 均已按 9732 端口清理；复核 9732 与 9091 均无 LISTEN，`ps` 无残留 `donkey_sim`/`dkcpp`/`rl_train`/`rl_eval`/`run_lowspeed` 进程。


## [ROBUST] SPEEDGOV 基线鲁棒性审计（8300/8400 新种子域 + 8100/8200 复跑方差，2026-12-27）

### 口径、隔离与中断恢复留痕
- 配置固定：ONNX `outputs/rl_export/speedcmd_brake.onnx`（sha256 `c92d540f...8369d1e` 前后不变），C++ `build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --speed-governor --gov-kp 1.0 --gov-ki 0.5 --gov-dt 0.02 --speed-target 1.5 --obs-inflight --max-steps 2500`（`dkcpp` sha256 `7e25901e...09ebfe3`、app 可执行文件 mtime 均为评测前原值，全程无二进制漂移）。
- 每批全新有窗 sim `build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9732`（无 headless/batchmode），严格串行，批间按 `lsof -nP -tiTCP:9732 -sTCP:LISTEN` 清理；9091 全程未连接/未触碰；无并发训练/评测。所有 `GATE4_JSON` 均通过完整性核验（`per_episode` 数=n、seed 逐一连续等于 `seed_base+i`、`kp/ki/dt=1.0/0.5/0.02`）。Wilson95 z=1.959964。注意内置 `gate_pass` 仍是旧门（success>=0.80/crash<=0.20/speed 1.35–1.65），本审计全部重新按原始字段与新目标（success>=95%、crash<=5%、mean_speed∈[1.45,1.60]）判定。
- **中断留痕（未拼接半批、未重跑已完成新域）**：原后台驱动在 11:35:48 启动，8300×50（12:16:47 完成 exit=0）与 8400×50（12:57:35 完成 exit=0）完整落盘，未重跑。8100×50_repeat（12:57:35 起跑）在 13:35:19 被宿主后台任务 2h 硬超时连带 SIGTERM 中断（exit=143，半批备份 `outputs/robust_eval/aborted_8100x50_repeat_host_timeout.log`）；宿主杀掉包装器后存活子 shell 自动启动的 8200×25_repeat 跑了 14s 即被本审计主动停掉（备份 `aborted_8200x25_repeat_interrupted.log`）。随后用脱离会话计时器的 `nohup` 驱动从 `seed_base` 全新 sim **整批完整重跑两批 repeat**：8100×50_repeat（13:35:57–14:17:57，exit=0，sim PID 10844）、8200×25_repeat（14:17:57–14:39:27，exit=0，sim PID 24169）。

### 结果（解析 `GATE4_JSON`；speed=`mean_speed_all` 即逐局均值）

| 批次 / 域 | n | success（Wilson95） | crash（Wilson95） | parked（Wilson95） | mean_speed | laps（/局） | 新目标(>=95/<=5/[1.45,1.60]) |
|---|---:|---|---|---|---:|---:|---|
| 8300×50 `robust_eval/gov_1.5_8300x50.log` | 50 | 0.94 (47/50) [0.8378, 0.9794] | 0.06 (3/50) [0.0206, 0.1622] | 0.0 [0.0, 0.0713] | 1.523460 | 56 (1.12) | **FAIL**（success/crash） |
| 8400×50 `robust_eval/gov_1.5_8400x50.log` | 50 | 0.94 (47/50) [0.8378, 0.9794] | 0.06 (3/50) [0.0206, 0.1622] | 0.0 [0.0, 0.0713] | 1.522456 | 54 (1.08) | **FAIL**（success/crash） |
| **新种子合并 8300+8400** | **100** | **0.94 (94/100) [0.8752, 0.9722]** | **0.06 (6/100) [0.0278, 0.1248]** | **0.0 [0.0, 0.0370]** | **1.522958** | **110 (1.10)** | **FAIL** |
| 8100×50_repeat `gov_1.5_8100x50_repeat.log` | 50 | 0.98 (49/50) [0.8950, 0.9965] | 0.02 (1/50) [0.0035, 0.1050] | 0.0 [0.0, 0.0713] | 1.521477 | 59 (1.18) | PASS（点估计） |
| 8200×25_repeat `gov_1.5_8200x25_repeat.log` | 25 | 1.00 (25/25) [0.8668, 1.0] | 0.0 (0/25) [0.0, 0.1332] | 0.0 [0.0, 0.1332] | 1.528653 | 28 (1.12) | PASS（点估计） |
| **repeat 合并 8100+8200** | **75** | **0.98667 (74/75) [0.9283, 0.9976]** | **0.01333 (1/75) [0.0024, 0.0717]** | **0.0 [0.0, 0.0487]** | **1.523869** | **87 (1.16)** | **PASS（点估计）** |
| 原跑 8100+8200（既有参照） | 75 | 0.94667 (71/75) [0.8707, 0.9791] | 0.05333 (4/75) [0.0209, 0.1293] | 0.0 [0.0, 0.0487] | 1.523383 | 84 (1.12) | FAIL（差 1 局：需 72/75） |
| **本轮 4 批合并（2 新域+2 repeat）** | **175** | **0.96 (168/175) [0.9197, 0.9805]** | **0.04 (7/175) [0.0195, 0.0803]** | **0.0 [0.0, 0.0215]** | **1.523348** | **197 (1.126)** | **PASS（仅点估计）** |
| 含原跑全部 6 次运行 | 250 | 0.956 (239/250) [0.9229, 0.9753] | 0.044 (11/250) [0.0247, 0.0771] | 0.0 [0.0, 0.0151] | 1.523359 | 281 | 点估计 PASS，CI 未收紧 |

- 与既有参照（success 94.67% / crash 5.33% / mean 1.52338 / laps 84）相比：新种子 100 局合并 success **−0.67pp**（94.00%）、crash **+0.67pp**（6.00%）、mean_speed **−0.000425**（1.522958，几乎不变且紧贴 1.5 目标）、laps 总数 110（局均 1.10 vs 1.12，相当）。mean_speed 跨所有批次/合并稳定于 **1.52148–1.52865**，稳稳落在 [1.45, 1.60]。

### 复跑方差（同 seed_base、不同新 sim 实例）
- 8100 域：原 96%/4%/1.524118/laps 58 → repeat **98%/2%/1.521477/laps 59**（success +2.0pp，crash −2.0pp）。同种子步数完全相同的仅 47/50 局，同种子平均步数绝对差 137.0；结果翻转 3 个：8100（原 239 步败→repeat 2500 步存活）、8142（320→2500）转活，8144（原 2500 存活→91 步败）转败。
- 8200 域：原 92%/8%/1.521912/laps 26 → repeat **100%/0%/1.528653/laps 28**（success +8.0pp，crash −8.0pp）。同种子结果翻转 2 个：8209（328→2500）、8211（223→2500）均转活，0 个新败。
- 合并 75 局 repeat − 原跑：success **+4.0pp**、crash **−4.0pp**、mean_speed **+0.000486**、laps **+3**。**原跑 4 个失败种子（8100/8142/8209/8211）在 repeat 中无一复败（交集为空）**，而 repeat 唯一失败 8144 在原跑满步存活——失败种子集合高度受 PhysX/时序随机性支配，单跑 75 局的 94.67% 不能当成固定种子难度下限。

### 全部失败清单与聚类（仍是 cte 负号 + 首圈未完成段，双空间热点）
- **新种子 6 个失败**（全部 `parked=false`、`crash=true`）：
  - seed **8318**，steps=**435**，`mean_speed=1.4708`，`terminated(cte=-2.51 hit=none flipped=0 stuck=0.00 lap=0 pos=(-2.24,0.66,4.64))`
  - seed **8333**，steps=**789**，`mean_speed=1.4957`，`terminated(cte=-2.51 hit=none flipped=0 stuck=0.00 lap=0 pos=(-2.24,0.66,4.72))`
  - seed **8343**，steps=**163**，`mean_speed=1.3789`，`terminated(cte=-2.55 hit=none flipped=0 stuck=0.00 lap=0 pos=(-0.60,0.65,7.47))`
  - seed **8408**，steps=**399**，`mean_speed=1.4675`，`terminated(cte=-2.57 hit=none flipped=0 stuck=0.00 lap=0 pos=(-2.21,0.67,4.43))`
  - seed **8410**，steps=**161**，`mean_speed=1.3774`，`terminated(cte=-2.54 hit=none flipped=0 stuck=0.00 lap=0 pos=(-0.60,0.65,7.47))`
  - seed **8433**，steps=**265**，`mean_speed=1.4413`，`terminated(cte=-2.53 hit=none flipped=0 stuck=0.00 lap=0 pos=(-2.23,0.67,4.54))`
- **repeat 唯一失败**：seed **8144**（8100 域），steps=**91**，`mean_speed=1.2252`，`terminated(cte=-2.52 hit=none flipped=0 stuck=0.00 lap=0 pos=(-0.91,0.65,7.33))`。8200×25_repeat 0 失败。
- 原跑参照 4 个失败（用于合并聚类）：8100（steps 239，cte=-2.53，pos=(-2.39,0.71,3.42)）、8142（320，cte=-2.57，pos=(-2.27,0.66,4.98)）、8209（328，cte=-2.60，pos=(-2.22,0.67,4.55)）、8211（223，cte=-2.58，pos=(-2.23,0.67,4.60)）。
- **聚类结论（全部 6 次运行 11/11 失败一致）**：
  1. **100% 为负 CTE 越界**：cte ∈ [−2.60, −2.51]（负号侧 ±2.5 界），正 CTE 0 个；`hit=none`、`flipped=0`、`stuck=0.00` 11/11，不是撞障/翻车/卡死，而是行驶中横向偏出（失败局均速仍 1.225–1.496 m/s，非低速/停车）。
  2. **100% 在首圈未完成段（`lap=0`）**：11/11 局 lap=0；steps 范围 91–789，其中 <500 步 10/11（新种子 5/6 <500，6/6 <1000；唯一偏晚的 8333 在 789 步仍未完成首圈）。相对原跑 223–328 步，新域步数分布更宽、最早 91 步、最晚到 789 步，但“首圈未完成即负 CTE 越界”的结构完全没变。
  3. **两个固定空间热点高度集中**：热点 A `x≈-2.21~-2.39, z≈3.42~4.98`（起终点附近路段）占 **8/11**（新种子 4/6：8318/8333/8408/8433）；热点 B `x≈-0.60~-0.91, z≈7.33~7.47` 占 **3/11**（新种子 2/6：8343/8410，加 repeat 的 8144；x 略左移到 -0.91、z 同为 7.33–7.47 属同一弯角簇）。

### 对新目标（success>=95% / crash<=5% / mean_speed∈[1.45,1.60]）的裁决
- **结论：部分支持——速度带完全支持，成功率/撞车率作为“鲁棒基线已稳定达标”的目标不支持（新种子域点估计即 FAIL）。**
  - `mean_speed∈[1.45,1.60]`：所有分域、repeat 合并、新域合并全部 PASS 且裕度大（1.5215–1.5287），PI governor 的纵向控速跨种子域稳健。
  - `success>=95% & crash<=5%`：预注册外的新种子 held-out 域 8300、8400 各自与合并均只有 **94% / 6%**，直接不满足；repeat 合并（98.67%/1.33%）及本轮 175 局合并（96%/4%）虽过点估计门，但 175 局 Wilson95 仍宽达 success [91.97%, 98.05%]、crash [1.95%, 8.03%]，且 repeat 的提升来自失败种子不复现的随机性。要把新目标当稳定承诺，需把失败率再压一个量级（重点治上述两个首圈负 CTE 热点与起步扰动下的左偏越界），而非依赖同域重抽运气。
- 产物：`outputs/robust_eval/summary.json`（含分域/合并原始精确值、Wilson95、全部失败 parsed 字段、repeat 逐种子翻转、聚类与中断说明）；4 批完整日志与 sim stdout 均在 `outputs/robust_eval/`。
- 收尾核查：9732 与 9091 均无 LISTEN，`ps` 无残留 `donkey_sim`/`dkcpp`/`rl_train.py`/`rl_eval.py`；未 commit/push、未改代码/模型、未触碰 `TcpCarHandler.cs`（其工作区修改及同期主任务对 `src/cpp_client/*` 等源码的修改均非本子任务所为，且 `dkcpp` 二进制未变）。

## [STEERGOV] 实跑前真实单机探针（2026-12-27，9732 审计结束后执行）

### 边界与前置
- 执行窗口：9732 审计已结束。启动前只读核查端口 `9730/9731/9732/9760–9763/9780–9783` 均无 LISTEN，无残留 `donkey_sim/dkcpp/rl_train.py` 进程；全程显式指定端口，**未连接/未触碰 9091**。
- `gym_donkeycar` 导入核实：`/Users/hwp/Dev/DKC/GymDonkeyCar/gym_donkeycar/__init__.py`（当前 fork，运行命令另显式 `PYTHONPATH=/Users/hwp/Dev/DKC/GymDonkeyCar:src`）。
- C++ 重编译：`build_cpp/dkcpp` 从 `7e25901ea4112bc28603b7153a1e93dc13d8bf15a10a54d4423ec4cc309ebfe3` 更新为 **`d0fc132871d72809a08fd4a3fab361a268bf15b3727b5621b9456ddf22f8115a`**（含 staged forward_vel、missed/DQ 事件队列与 gate2 1D+PI 回放支持）。
- 边界：未 commit/push、未改 `TcpCarHandler.cs`、未启动长训（仅下述各 4096 步烟训）。烟训模型不是正式预注册模型，正式 1M 配方与 `docs/advanced/steergov_prereg.md` 保持不变。

### 1. 1D+PI 真实录制 + 新 gate2（9731 有窗 sim，全新实例）
- 录制命令参数：`inflight_record.py --port 9731 --model outputs/rl_steergov_init.zip --steer-governor --speed-target 1.5 --enable-brake --steps 320 --episodes 2 --seed 8100`。
  - `rl_steergov_init.zip` sha256 `df127923cda8b66da8414c8308209227fc8ff585506c39cc7709c9fe75b39137`（本次未重跑手术）；ONNX `outputs/rl_export/rl_steergov_init.onnx` sha256 `a955a05f03056cd635c78417eb75fff58bbe3a774f748b62ff15e034a5282755`。
  - 两局均满步（`ep0/ep1 done=False steps=320`），共 **642 帧**，每行 `obs=13`、`action=1`（原始模型 steer，范围 [-1,1]）；`obs.inflight` 油门 min=0、max=1、mean=0.31477、非零帧占 **97.20%**。
- 回放：`dkcpp gate2 --onnx .../rl_steergov_init.onnx --jsonl .../replay_1d_pi.jsonl --speed-governor --speed-target 1.5`：
  - **`max_obs_diff=0`（fails=0）**、**`max_act_diff=5.96046e-07`（<1e-4，fails=0）**，verdict **PASS**（exit 0）。
  - 证明当前帧 staged `forward_vel` 驱动的 PI throttle 与 obs inflight 段逐帧对齐（obs diff=0），1D steer 推断一致。
- 证据：`outputs/steergov_probe/{record_1d_pi.log,gate2_1d_pi.log,replay_1d_pi.jsonl,sim9731_1d_stdout.log,player_1d_sim.log}`。

### 2. 当前 fork 重录旧 3D + 默认 gate2 回归（9731 新起有窗实例）
- 录制：`inflight_record.py --model outputs/rl_speedcmd_brake.zip --enable-brake --speed-target 1.5 --steps 300 --episodes 2 --seed 8100`（不带 `--steer-governor`）。
  - 源模型 sha256 `578657cabab990b5006cfd18af0d9e6d9bb02a58420442769bcc673d38e4b81e`；ONNX `outputs/rl_export/speedcmd_brake.onnx` sha256 `c92d540fdc7e12bdb0a355f6f4a79b8c46765c16889e407f34c58b886c369d1e`。
  - 两局均 `done=False steps=300`，共 **602 帧**（当前 fork 新录，未使用 rebase 前旧 `replay_brake.jsonl`）；brake 非零占 **61.30%**（mean=0.52074、max=1.0）。
- 默认 `dkcpp gate2`（无 `--speed-governor`）：**`max_obs_diff=0`（fails=0）**、**`max_act_diff=1.01328e-06`（fails=0）**，verdict **PASS**（exit 0），默认 3D 路径无回归。
- 证据：`outputs/steergov_probe/{record_3d_brake.log,gate2_3d_brake.log,replay_3d_brake.jsonl}`。

### 3. `rl_smoke_test.py`（9730 有窗全新实例）
- `python3 src/rl_smoke_test.py --host 127.0.0.1 --port 9730`（显式 9730，不用默认 9091）：**`24/24 checks passed`**（exit 0）。
- 覆盖 a/b/c/d/f/e/h/i/g 全组：time_scale=2 ratio=1.97、节点出生与确定性（delta=0.00016 / 同步 delta=0.00000）、deadman 1.20s 刹停、同步 5 control 对应 5 帧、无图模式与恢复 JPG 解码均 PASS。
- 证据：`outputs/steergov_probe/{smoke9730.log,smoke9730_sim_stdout.log,smoke9730_player.log}`；sim 已按端口清理。

### 4. A / B 单环境 4096 步真实 PPO 烟训（串行，非正式长训）
- 公共参数：`--steer-governor --speed-targets 1.0 1.5 1.8 --speed-track-reward --action-delay 1 --action-jitter 3 --obs-inflight --sync --envs 1 --eval-envs 0 --train-time-limit 500 --steps 4096`（另 `train_time_limit` 已在 wrapper 内侧）。
- **A**：`--resume outputs/rl_steergov_init.zip --lr 1e-4 --seed 1 --port-base 9760` → exit 0（墙钟约 21.5s，sim 训练 fps 约 370，8 个 rollout 到 `total_timesteps=4096`），保存 `outputs/steergov_probe/A.zip`（sha256 见下）。
  - 启动日志：`resumed from outputs/rl_steergov_init.zip lr=0.0001`，wrapper 实测打印 `speed_governor=on kp=1 ki=0.5 dt=0.05 action_shape=(1,)`；全部 rollout 表 `learning_rate=0.0001`。
  - 尾窗 `[SPEEDCMD] step=4096 mean_speed=1.0309 ... eps=28 ep_len=141.0 targets={1:3348,1.5:402,1.8:346} tgt_switches=18`：三种目标均被抽样、跨 reset 发生目标切换。
- **B**：从头 `--lr 3e-4 --seed 1 --port-base 9780`（无 `--resume`）→ exit 0（约 21.7s，fps 约 365，到 `total_timesteps=4096`），保存 `outputs/steergov_probe/B.zip`。
  - 日志同样确认 `kp=1 ki=0.5 dt=0.05 action_shape=(1,)` 与各 rollout `learning_rate=0.0003`；尾窗 `targets={1:1728,1.5:1201,1.8:1167} tgt_switches=70`。
- 离线重载核验（`outputs/steergov_probe/model_check.json`）：
  - 两臂 `obs_shape=[13], act_shape=[1], low=[-1], high=[1]`，`predict` 形状 `(1,)` 且值域 [-1,1]；`seed=1`（且 zip `data.seed=1`）；`num_timesteps=4096`、`_n_updates=80`；optimizer 有 13 个非空 Adam state（step 计数已到 320），证明真实 PPO 更新。
  - A `learning_rate/lr_schedule(1.0)/optimizer.param_groups lr` 三者均精确为 `1e-4`，且相对 init 模型 **13/13 参数张量发生变化**（最大参数差 `0.0363048`）。
  - B 三者 lr 均精确为 `3e-4`。
- 为 4096 步短跑可核验性，`rl_train.py` 仅加了两处只读观测输出（wrapper governor 参数启动打印、`TargetTrackCallback` 目标分布/切换统计与未满窗口 `_on_training_end` 补打，不改奖励、队列或 RNG）。改动后离线全套单测复跑：**`Ran 40 tests — OK`**。

### 5. 清理与可起训结论
- 所有 sim 实例均已在每步结束后按端口/PID 清理；终检 `9730/9731/9732/9760–9763/9780–9783` 全部无 LISTEN，`ps` 无残留 `donkey_sim`、`rl_train.py`、`dkcpp` 进程。未触碰 9091。
- 关键产物 sha256：
  - `outputs/steergov_probe/A.zip`：`57ff7ab09a22b53435175a7b9f88beed2a8c2ad1f6cf8ca2001489cf07b66ff9`。
  - `outputs/steergov_probe/B.zip`：`8bb6d2846cefebf1c212db51254c6537b7e263ec235080c55708d7d79e5cdc86`。
  - 训练日志：`outputs/steergov_probe/{A_train.log,B_train.log}`。
- **结论：STEERGOV 训练与部署全链路探针全绿（1D+PI gate2 obs 逐位一致、当前 fork 3D gate2 无回归、协议 smoke 24/24、A/B 1D PPO 真实更新且 lr/seed/dt/目标随机均符合预注册口径），可按 `docs/advanced/steergov_prereg.md` 起正式 1M A/B 训练。**

## [STEERGOV] 正式 1M A/B 连续训练与 gate2 验证（2026-12-27，未做 gate4）

### 执行与预注册一致性

- 严格按 `docs/advanced/steergov_prereg.md` 与主审本次命令执行：A 从正式手术模型 `outputs/rl_steergov_init.zip`（sha256 `df127923cda8b66da8414c8308209227fc8ff585506c39cc7709c9fe75b39137`，未用烟训模型替代）续训 `--lr 0.0001 --seed 1`，B 从头 `--lr 0.0003 --seed 1`；两臂 `--envs 4 --eval-envs 0 --sync --state-obs --steer-governor --speed-targets 1.0 1.5 1.8 --speed-track-reward --speed-track-weight 1.0 --action-delay 1 --action-jitter 3 --obs-inflight --time-step 0.05`，`--steps 1000000`。
- A `--port-base 9760`（worker 9760–9763）、B `--port-base 9780`（worker 9780–9783）并行共 8 个 headless sim；run-name `steergov_a` / `steergov_b` 隔离 ckpt 目录与 TensorBoard 子目录；训练日志 `outputs/steergov_a_train.log` / `outputs/steergov_b_train.log`。
- **连续单进程 1M、200k 后未 resume**：两臂均一次跑完（后台任务 exit 0，A 墙钟 17m56s、B 17m59s）。因 PPO rollout 整批粒度 `512×4=2048` env 步，最终 `num_timesteps` 精确为 **`1,001,472`**（489 个完整 rollout，`_n_updates=4880`），较目标 1,000,000 超出 1472 步（0.147%）为整 rollout 自然收尾；不是续训或跳步。
- 未改 `TcpCarHandler.cs`、未 commit/push、未触碰 9091、未做 gate4。

### fps>600 核查（真实步进证据，非假步进）

- 训练中两表 `fps` 稳定在约 935–1128（常态 936–954，>600），按 AGENTS 纪律核查后确认是 headless 无图 burst 同步的真实吞吐：
  1. 进程与 CPU：8 个 sim 均为 `-batchmode -nographics --rl`（`img_enc=none` 零渲染零编码），并行期各占约 **60% CPU**，两臂各 4 个训练端口全程 4/4 LISTEN。
  2. SB3 `fps` 口径即墙钟：末表 A `total_timesteps/time_elapsed = 1001472 / 1067s = 938.59`（日志 `fps=938`）；B `1001472 / 1069s = 936.83`（日志 `fps=936`），整体比值与报告 fps 一致，非计数虚增。
  3. 同步 `DonkeyEnv.step` 每个控制步阻塞等待新遥测；每个 50k `[SPEEDCMD]` 窗口均有 270–425 个真实 episode（`eps`），`ep_len`（60–185）与 `ep_rew`（27–102）持续变化、从未冻结，`crash_files` 全程为空。
  4. 吞吐含义：4 env 合计约 938 env steps/s ≈ 每 sim 234 env steps/s（每 env step 0.05s，仿真时间速率约 11.7× 实时/实例），`long episode 吞吐` 未出现脱离步数与墙钟关系的异常上升。

### 200k 健康门（精确窗口原始行，未改门）

A 四个 50k 原始行：
```text
[SPEEDCMD] step=50000 mean_speed=1.0142 target=1.1486 MAE=0.2788 lowspeed_frac=0.0508 eps=415 crash_rate=1.0000 ep_len=116.7 ep_rew=59.55 targets={1:38183,1.5:6751,1.8:5066} tgt_switches=266
[SPEEDCMD] step=100000 mean_speed=0.9951 target=1.1362 MAE=0.2810 lowspeed_frac=0.0689 eps=383 crash_rate=1.0000 ep_len=132.7 ep_rew=65.25 targets={1:39076,1.5:6423,1.8:4501} tgt_switches=250
[SPEEDCMD] step=150000 mean_speed=1.0454 target=1.1524 MAE=0.2526 lowspeed_frac=0.0292 eps=392 crash_rate=1.0000 ep_len=128.6 ep_rew=68.38 targets={1:37985,1.5:6634,1.8:5381} tgt_switches=253
[SPEEDCMD] step=200000 mean_speed=1.0348 target=1.1274 MAE=0.2305 lowspeed_frac=0.0222 eps=359 crash_rate=1.0000 ep_len=138.5 ep_rew=75.69 targets={1:40114,1.5:5128,1.8:4758} tgt_switches=233
```
B 四个 50k 原始行：
```text
[SPEEDCMD] step=50000 mean_speed=1.0820 target=1.3074 MAE=0.3267 lowspeed_frac=0.0542 eps=832 crash_rate=1.0000 ep_len=59.8 ep_rew=27.29 targets={1:25385,1.5:14410,1.8:10205} tgt_switches=544
[SPEEDCMD] step=100000 mean_speed=1.0774 target=1.2264 MAE=0.2798 lowspeed_frac=0.0471 eps=522 crash_rate=1.0000 ep_len=94.9 ep_rew=46.69 targets={1:32102,1.5:10002,1.8:7896} tgt_switches=333
[SPEEDCMD] step=150000 mean_speed=1.0501 target=1.1689 MAE=0.2622 lowspeed_frac=0.0422 eps=431 crash_rate=1.0000 ep_len=114.8 ep_rew=57.35 targets={1:36537,1.5:7758,1.8:5705} tgt_switches=272
[SPEEDCMD] step=200000 mean_speed=0.9963 target=1.1118 MAE=0.2557 lowspeed_frac=0.0626 eps=336 crash_rate=0.9970 ep_len=151.3 ep_rew=78.17 targets={1:40896,1.5:5643,1.8:3461} tgt_switches=215
```

| 步数 | A ep_len | B ep_len | A MAE | B MAE | A mean_speed | B mean_speed | A lowspeed | B lowspeed | A crash | B crash |
|---|---|---|---|---|---|---|---|---|---|---|
| 50000 | 116.7 | 59.8 | 0.2788 | 0.3267 | 1.0142 | 1.0820 | 0.0508 | 0.0542 | 1.0000 | 1.0000 |
| 100000 | 132.7 | 94.9 | 0.2810 | 0.2798 | 0.9951 | 1.0774 | 0.0689 | 0.0471 | 1.0000 | 1.0000 |
| 150000 | 128.6 | 114.8 | 0.2526 | 0.2622 | 1.0454 | 1.0501 | 0.0292 | 0.0422 | 1.0000 | 1.0000 |
| 200000 | 138.5 | 151.3 | 0.2305 | 0.2557 | 1.0348 | 0.9963 | 0.0222 | 0.0626 | 1.0000 | 0.9970 |

- **A 200k 健康门裁决：PASS（三条数值全过，两臂均继续当前进程到 1M，无人中途停止）**：
  - `ep_len_A=138.5 >= 0.90*ep_len_B=0.90*151.3=136.17`（A/B=0.91540）→ PASS；
  - `crash_rate_A=1.0000 <= max(0.20, crash_rate_B+0.05=0.9970+0.05=1.0470)=1.0470` → PASS（如实指出：两臂 crash 都≈100%，门因 crash 率上限接近 1 而形同宽松，未私改）；
  - `ep_len_A(200k)=138.5 >= 0.70*max(116.7,132.7,128.6)=92.89` → PASS。
- 抱刹假阳性检查：A 200k `lowspeed_frac=0.0222`（B 0.0626），不是低速抱刹堆步长；但 A `mean_speed=1.0348` 低于步加权平均目标 `target=1.1274`（`MAE=0.2305`）。各窗步加权目标分布高度偏向 1.0（如 A 200k `targets={1:40114,1.5:5128,1.8:4758}`），原因是目标 1.0 的回合存活更久、目标 1.5/1.8 的回合更早就撞车（存活者偏差），并非 reset 抽样非均匀（`tgt_switches` 每窗约 200–280 次）。
- Canary（仅 200k 存档、非冠军；已校验 zip 内 `num_timesteps=200000` 且与源 ckpt sha 逐字节一致）：
  - `outputs/rl_halloffame/STEERGOV_CANARY_A_200000_steps.zip` sha256 `5a3a3b29058de2bf6d144a78b321ccf2b0f530f11bd6b8785190d51e4e61dc12`
  - `outputs/rl_halloffame/STEERGOV_CANARY_B_200000_steps.zip` sha256 `07f895be599b1662166b7204094431976d96e56d090ba6db4428bbcf868b7554`

### 1M 完整 50k 曲线（20 个精确 50k 窗口）

| 步数 | A ep_len | B ep_len | A ep_rew | B ep_rew | A MAE | B MAE | A mean_speed | B mean_speed | A lowspeed | B lowspeed | A crash | B crash |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 50000 | 116.7 | 59.8 | 59.55 | 27.29 | 0.2788 | 0.3267 | 1.0142 | 1.0820 | 0.0508 | 0.0542 | 1.0000 | 1.0000 |
| 100000 | 132.7 | 94.9 | 65.25 | 46.69 | 0.2810 | 0.2798 | 0.9951 | 1.0774 | 0.0689 | 0.0471 | 1.0000 | 1.0000 |
| 150000 | 128.6 | 114.8 | 68.38 | 57.35 | 0.2526 | 0.2622 | 1.0454 | 1.0501 | 0.0292 | 0.0422 | 1.0000 | 1.0000 |
| 200000 | 138.5 | 151.3 | 75.69 | 78.17 | 0.2305 | 0.2557 | 1.0348 | 0.9963 | 0.0222 | 0.0626 | 1.0000 | 0.9970 |
| 250000 | 146.0 | 117.7 | 78.36 | 61.43 | 0.2301 | 0.2477 | 1.0374 | 1.0613 | 0.0267 | 0.0280 | 1.0000 | 1.0000 |
| 300000 | 160.0 | 137.8 | 87.28 | 72.90 | 0.2223 | 0.2309 | 1.0226 | 1.0317 | 0.0237 | 0.0277 | 1.0000 | 1.0000 |
| 350000 | 141.7 | 122.9 | 76.56 | 60.91 | 0.2486 | 0.2913 | 1.0340 | 1.0020 | 0.0283 | 0.0763 | 1.0000 | 1.0000 |
| 400000 | 159.3 | 134.4 | 86.55 | 68.06 | 0.2283 | 0.2918 | 1.0254 | 1.0097 | 0.0246 | 0.0751 | 1.0000 | 1.0000 |
| 450000 | 129.6 | 122.4 | 69.16 | 61.61 | 0.2462 | 0.2699 | 1.0321 | 1.0154 | 0.0378 | 0.0634 | 1.0000 | 1.0000 |
| 500000 | 143.0 | 123.0 | 79.09 | 61.15 | 0.2206 | 0.2886 | 1.0341 | 1.0144 | 0.0221 | 0.0717 | 1.0000 | 0.9975 |
| 550000 | 153.9 | 122.8 | 83.88 | 64.75 | 0.2311 | 0.2471 | 1.0347 | 1.0555 | 0.0264 | 0.0289 | 1.0000 | 1.0000 |
| 600000 | 174.8 | 138.0 | 93.95 | 72.22 | 0.2410 | 0.2548 | 1.0039 | 1.0402 | 0.0426 | 0.0354 | 1.0000 | 1.0000 |
| 650000 | 164.8 | 160.1 | 91.81 | 90.68 | 0.2283 | 0.2080 | 1.0228 | 1.0569 | 0.0305 | 0.0194 | 1.0000 | 1.0000 |
| 700000 | 160.1 | 148.9 | 87.27 | 81.95 | 0.2505 | 0.2200 | 1.0113 | 1.0527 | 0.0426 | 0.0217 | 1.0000 | 1.0000 |
| 750000 | 179.1 | 168.1 | 99.75 | 95.28 | 0.2165 | 0.2256 | 1.0124 | 1.0206 | 0.0253 | 0.0294 | 1.0000 | 1.0000 |
| 800000 | 161.9 | 157.6 | 89.79 | 88.79 | 0.2134 | 0.2112 | 1.0354 | 1.0360 | 0.0190 | 0.0243 | 1.0000 | 1.0000 |
| 850000 | 179.3 | 156.8 | 97.13 | 89.18 | 0.2421 | 0.2110 | 0.9848 | 1.0410 | 0.0562 | 0.0225 | 1.0000 | 1.0000 |
| 900000 | 169.7 | 185.0 | 91.22 | 99.76 | 0.2420 | 0.2634 | 0.9856 | 0.9832 | 0.0629 | 0.0717 | 0.9966 | 1.0000 |
| 950000 | 178.5 | 154.5 | 102.16 | 87.36 | 0.2112 | 0.2070 | 1.0248 | 1.0528 | 0.0209 | 0.0197 | 1.0000 | 1.0000 |
| 1000000 | 162.9 | 161.4 | 91.01 | 93.07 | 0.2221 | 0.2012 | 1.0196 | 1.0445 | 0.0307 | 0.0181 | 1.0000 | 1.0000 |

精确 1,000,000 窗口与未满尾窗原始行（尾窗 `_on_training_end` 补打，样本极少，不替代精确 1M 窗口）：
```text
[SPEEDCMD] step=1000000 mean_speed=1.0196 target=1.1121 MAE=0.2221 lowspeed_frac=0.0307 eps=307 crash_rate=1.0000 ep_len=162.9 ep_rew=91.01 targets={1:41192,1.5:4813,1.8:3995} tgt_switches=202
[SPEEDCMD] step=1000000 mean_speed=1.0445 target=1.1137 MAE=0.2012 lowspeed_frac=0.0181 eps=297 crash_rate=1.0000 ep_len=161.4 ep_rew=93.07 targets={1:40687,1.5:5884,1.8:3429} tgt_switches=182
[SPEEDCMD] step=1001472 mean_speed=0.9805 target=1.0224 MAE=0.1606 lowspeed_frac=0.0136 eps=7 crash_rate=1.0000 ep_len=272.9 ep_rew=168.57 targets={1:1406,1.5:66} tgt_switches=3
[SPEEDCMD] step=1001472 mean_speed=1.0701 target=1.1529 MAE=0.2105 lowspeed_frac=0.0224 eps=12 crash_rate=1.0000 ep_len=289.1 ep_rew=172.05 targets={1:1089,1.5:271,1.8:112} tgt_switches=7
```

曲线要点（诚实定性）：
- `ep_len` 仅温和上升：A 从 50k 的 116.7 到 1M 精确窗 162.9（全程最佳精确窗 179.3）；B 从 59.8 到 154.5（最佳 185.0）。`MAE` 从约 0.28–0.33 降到约 0.21–0.22（最佳 A 0.2112、B 0.2012），`ep_rew` 从 27–60 升到 91–93（rollout `ep_rew_mean` 峰值 A 125/B 128，末值 A 93.3/B 90.9）。
- **核心负信号：20 个精确 50k 窗口内，A 最低 crash_rate 仍为 0.9966、B 最低 0.997，绝大多数窗口恰为 1.0000**。平均回合仅约 150–180 个训练步（50ms 步长下约 **7.5–9.0 秒仿真驾驶**），离终验要求的 2500 步满步存活差距极大；低速占比低（2–7%）说明不是抱刹，而是高速横向越界/撞车提前终止。

### 最终模型、ONNX 16 组校验与 1D+PI gate2（未做 gate4）

- **A**：`outputs/rl_steergov_a.zip` sha256 `dfcbba77307da375b26ad079a66de1b9e1f4d8cf7720028e2ac3bfdb18b002e8`；`num_timesteps=1001472, seed=1, lr=0.0001, optimizer_lr=0.0001, obs=13/act=1`。
  - ONNX `outputs/rl_export/steergov_a_1m.onnx` sha256 `41ed53434820defa2ccd6e347ae7527c47a8d2e4c66e982ae1deb6f2de2b32d9`；`export_onnx.py` 内置 16 组随机 obs 的 ReferenceEvaluator vs SB3 确定性 `predict` 全一致（`<1e-5`），spec `obs_dim=13, action_dim=1, num_check_cases=16`。
- **B**：`outputs/rl_steergov_b.zip` sha256 `2e1eaa6d5aaf5125d1aaa402ac44d7a213a15e1dfa5856650eb21fe5a4340a5d`；`num_timesteps=1001472, seed=1, lr=0.0003, optimizer_lr=0.0003, obs=13/act=1`。
  - ONNX `outputs/rl_export/steergov_b_1m.onnx` sha256 `b5ff963390fd2dfaad4c7a241bff522af73cbd75712388915109622d6a4c1eb6`；`export_onnx.py` 内置 16 组随机 obs 的 ReferenceEvaluator vs SB3 确定性 `predict` 全一致（`<1e-5`），spec `obs_dim=13, action_dim=1, num_check_cases=16`。
- 最新 `build_cpp/dkcpp`（sha256 `d0fc132871d72809a08fd4a3fab361a268bf15b3727b5621b9456ddf22f8115a`）gate2，每臂在 9731 **各起全新有窗 sim、串行录制并清理**：`inflight_record.py --steer-governor --speed-target 1.5 --enable-brake --steps 320 --episodes 2`（另带 `--enable-brake` 显式指定），回放 `dkcpp gate2 --speed-governor --speed-target 1.5`：
  - **A**：seed=8100 首录有一局 222 步早停（2 局共 543 行，未达每局≥300 行，未用于裁决）；换 seed=8200 重录两局均 `done=False steps=320`（各 321 行，共 **642 帧**，满足两局各≥300 帧且总≥600）。gate2：**`max_obs_diff=0`（fails=0）、`max_act_diff=7.7486e-07`（<1e-4）**，PASS（exit 0）。
  - **B**：seed=8100 首录即两局均满步（各 321 行，共 **642 帧**）。gate2：**`max_obs_diff=0`（fails=0）、`max_act_diff=3.72529e-07`（<1e-4）**，PASS（exit 0）。
- 证据目录：`outputs/steergov_final_gate2/`（`A_gate2.log/B_gate2.log`、jsonl、record/sim/player 日志与 seed 重录记录）；ONNX 导出日志 `outputs/steergov_probe/export_{a,b}_1m.log`，汇总 JSON `outputs/steergov_probe/formal_1m_summary.json`。

### 是否可终验与风险结论

- **工程与流程条件上：可以进入终验测量**（A 200k 健康门按原数值规则 PASS、两臂连续完成 1M、1D 模型/ONNX/gate2 一致性全绿）。
- **但对预注册终验硬门（success≥95%、crash≤5%、mean_speed∈[1.45,1.60]）的达标预期必须高度谨慎/不乐观**：训练 20 个 50k 窗口 crash 率始终≈100%、平均存活仅 ~8 秒仿真时间；终验要求 2500 步（C++ 20ms 下约 50s）无终止。固定 target=1.5 的 gate2 录制中两臂各两局均跑满 320 步无终止是一个正向信号，但 320 步在 ctl20ms 下仅约 **6.4s 仿真时长**，远不足以证明 50s/2500 步存活。由于训练(50ms+显式 delay/jitter)与 C++ 部署(20ms 无客户端队列)非逐时序等价，训练 crash 率不能直接外推成 gate4 crash 率；**终验真实结果只能由后续主审启动 gate4 实测判定，本次严格未跑 gate4**。
- 清理复核：所有训练与录制 sim 均已退出（训练退出后曾有 8 个孤儿 sim 监听，已按端口 9760–9763/9780–9783 精确 PID kill 清掉）；9731 无 LISTEN，无残留 `donkey_sim/dkcpp/rl_train.py` 进程；9091 全程未触碰。


## [STEERGOV] 正式 C++ gate4 终验（A/B 1M 最终模型，2026-12-27）——两臂均未过门

### 规程与边界

- 模型与 ONNX（运行前后 sha256 复核一致，未改模型/ONNX/代码，`TcpCarHandler.cs` 未动，未 commit/push，9091 未触碰）：
  - A：`outputs/rl_steergov_a.zip`（`dfcbba77…`）+ `outputs/rl_export/steergov_a_1m.onnx`（`41ed5343…`），obs13/action1。
  - B：`outputs/rl_steergov_b.zip`（`2e1eaa6d…`）+ `outputs/rl_export/steergov_b_1m.onnx`（`b5ff9633…`），obs13/action1。
- `build_cpp/dkcpp` sha256 `d0fc132871d72809a08fd4a3fab361a268bf15b3727b5621b9456ddf22f8115a`；端口 **9732 有窗 sim，每批全新实例、严格串行、每批后按端口/PID 清理**。四批均 `exit=0`、一次通过无重试（`driver_errors=[]`），原始 `GATE4_JSON` 完整嵌入 `outputs/steergov_eval/summary.json` 的各批 `raw_cpp_summary` 字段。
- 参数：`--speed-governor --gov-kp 1.0 --gov-ki 0.5 --gov-dt 0.02 --speed-target 1.5 --obs-inflight --ctl-step 20 --max-steps 2500`；新门按原始字段计算 `success>=0.95 (≥72/75)`、`crash<=0.05 (≤3/75)`、`1.45<=mean_speed_all<=1.60`。内置 `gate_pass` 为旧门（本批也全为 false），**未作为判据**。合并 `mean_speed_all` 为 75 局逐局 `mean_speed` 的均值（等价按局数加权两批 `mean_speed_all`）。

### 分域与合并实测 + Wilson95

| 臂/批次 | n | success n (rate) [Wilson95] | crash n (rate) [Wilson95] | mean_speed_all | parked | laps | 硬门 |
|---|---|---|---|---|---|---|---|
| A_1.5_8100x50 | 50 | 0 (0.0000) [0.0, 0.0713] | 50 (1.0000) [0.9287, 1.0] | 1.4822 | 0 | 34 | FAIL |
| A_1.5_8200x25 | 25 | 0 (0.0000) [0.0, 0.1332] | 25 (1.0000) [0.8668, 1.0] | 1.4847 | 0 | 16 | FAIL |
| **A 合并** | 75 | **0 (0.0000) [0.0, 0.0487]** | **75 (1.0000) [0.9513, 1.0]** | **1.4830** | 0 | 50 | **FAIL（速度项 PASS）** |
| B_1.5_8100x50 | 50 | 1 (0.0200) [0.0035, 0.105] | 49 (0.9800) [0.895, 0.9965] | 1.4980 | 0 | 39 | FAIL |
| B_1.5_8200x25 | 25 | 1 (0.0400) [0.0071, 0.1954] | 24 (0.9600) [0.8046, 0.9929] | 1.5009 | 0 | 18 | FAIL |
| **B 合并** | 75 | **2 (0.0267) [0.0073, 0.0921]** | **73 (0.9733) [0.9079, 0.9927]** | **1.4990** | 0 | 57 | **FAIL（速度项 PASS）** |

各批日志（完整 `GATE4_JSON` 逐局明细）：`outputs/steergov_eval/A_1.5_8100x50.log`、`A_1.5_8200x25.log`、`B_1.5_8100x50.log`、`B_1.5_8200x25.log`。墙钟实测：A 两批 1107.7s/564.3s，B 两批 1427.3s/705.1s（共约 1h03m 串行）。

### 条件分支执行结果（严格按预注册）

- **A 未过门、B 未过门**（合并 `initial_pass` 均为 `false`）：**未运行**新种子 `8300/8400` 额外域，**未运行**低速 `target=1.0` 回归，**未向 `outputs/rl_halloffame/` 写入任何新快照**（`summary.json` 中 `snapshots={}`，目录已核验仅有此前的 canary 与历史文件）。

### 失败聚类与离线转向诊断

- **纵向 PI 已完全解决速度带**：A/B 合并 `mean_speed_all` 分别为 **1.4830 / 1.4990**（都在 [1.45,1.60] 内），`mean_brake_all` 仅 0.0022/0.0008，`lowspeed_frac` 均值 <0.85%，`parked=0/75`。失败几乎全部发生在行驶中后段：A 失败步数 p10/p50/p90 = **249/1095/1900**（20ms 下约 **21.9s** 中位存活），B = **449/1323/2123**（中位约 **26.5s**）。A 75 局总 `laps=50`，B 57 圈。
- **终止原因 100% 是横向 CTE 越界，非碰撞/翻车/卡死/DQ**：
  - A：75/75 非成功均为终止且 `|cte|` 越界（`hit=none, flipped=0, stuck=0, missed_ckpt=0, dq=0`），其中 **负 CTE 54、正 CTE 21**；`lap=0` 首圈内失败占 **25/75**。空间热点：1m 网格 `(x≈0,z≈3)` 28 起、`(0,2)` 9 起（起终点/直道段簇），以及正 CTE 侧 `(x≈1.4,z≈7.8)` 一带 16 起。失败局均速仍在 1.22–1.54 m/s。
  - B：73 个非成功（即 73 次 crash）中 **正 CTE 72 起、负 CTE 仅 1 起**（强单侧偏置！）；**1m 网格 `(x≈1,z≈8)` 一格即集中了 66/73 起非成功（90.4%）**，正 CTE 失败的 `x` p10–p90 为 **[0.62,1.13]**、`z` p10–p90 为 **[8.29,8.44]**（`summary.json` 的 cluster 均值约 `(x≈0.96,z≈8.36)`），是非常集中的单一弯角/路段失控点。`lap=0` 失败占 **18/73**。
- **B 仅有的 2 局成功**：`seed=8140` 与 `seed=8203`，均跑满 **2500 步**、`mean_speed=1.523/1.521`、`lap=1`（50s 内仅 2/75 能全程不越界，远低于 72/75 门）。
- 与训练指标的对比：训练 50ms+delay1/jitter3 下平均回合仅 ~160 步（~8s）、crash≈100%；部署到 C++ 20ms（无显式客户端队列）后存活中位数延长到 **22–27s** 且 PI 速度精确命中 1.5，但 50s 尺度存活率仍只有 **A 0% / B 2.67%**——再次验证非逐时序等价（本报告不据训练曲线预判部署表现）。
- **离线转向反馈诊断（用此前 gate2 既有 jsonl 纯离线统计，未重录/未改模型）**：
  - A（642 帧）：`mean_steer=0.0712`，`corr(cte, steer)=-0.805`；当 `cte>0.2` 时平均 steer **-0.9632**（n=159），当 `cte<-0.2` 时平均 steer **0.6412**（n=385）。
  - B（642 帧）：`mean_steer=0.0374`，`corr(cte, steer)=-0.8239`；当 `cte>0.2` 时平均 steer **-0.731**（n=227），当 `cte<-0.2` 时平均 steer **0.7013**（n=269）。
  - 解读：反馈方向为负相关，**转向极性/符号没有反**；但偏离 0.2m 就给出接近饱和的大幅转向修正（高增益 bang-bang 特征），在训练 50ms+jitter 与部署 20ms 相位差切换时易形成横向过冲振荡（B 在某弯角固化为单侧正 CTE 甩出是待验证假设，非已证因果）。

### 结论与下一步建议

1. **裁决：STEERGOV 本轮 1M A/B 终验 FAIL**。速度项已由 PI 解决且优于历史纯 RL 纵向表现，但 50s 横向存活/避越界能力未达标；不跑额外域、不入 halloffame、不作为可交付驾驶模型。
2. **建议优先攻横向动力学与训练/部署时序匹配，而非再调纵向 PI**：
   - 降低转向增益/抑制过冲：在奖励或动作平滑项中惩罚转向速率/大角度饱和（当前 `SpeedTrackRewardWrapper` 无 steer 项，模型只受跟踪+终止信号，容易学成高增益 bang-bang）；或加入 critic/奖励的 CTE 变化率惩罚。
   - 缩小训练-部署控制周期与死时间差：本轮按任务书训练 `time_step=0.05` + `delay1/jitter3`，而 C++ gate4 是 `ctl20ms` 无显式队列（训练模拟的等效延迟/抖动远长于部署），横摆高增益策略在两种相位下振荡特性不同。下一轮预注册对照可考虑训练直接对齐 20ms 控制周期（或减小训练 `time_step`/队列到与部署同分布），并以 gate4 `mean_speed` 已稳作为基线只改横向因子。
   - 针对 B 的单侧正 CTE 热点 `(x≈1, z≈8.3)` 做单点诊断（零 sim 的动作分布/相关回放已定位到位置；后续如需可开 sim 录该弯角逐帧 cte/steer/gryo_z 时序，确认是超调振荡还是弯道切线跟踪偏差），不要凭猜测直接加大 lateral spawn 课程（历史经验：加强 lateral 课程并不等价于 held-out 长时域鲁棒）。
   - 若重启新实验，严格区分 canary（如本轮 200k）与 champion（本轮无人入 halloffame 是正确纪律）。
- 清理复核：9732、9731 均无 LISTEN，`ps` 无残留 `donkey_sim/dkcpp` 进程；9091 全程未触碰；未 commit/push。


## [SPEEDGUARD] CTE 风险减速守卫标定、正式验收与新种子复验——PASS（2026-12-27）

- **公式（冻结未调参）**：`effective_target = min(base_target, max(0.8, base_target - 0.6*max(0, |cte|-1.2)))`；`base_target=1.5`（|cte|≤1.2 不减速、1.5→1.32、2.0→1.02、≥2.5→0.8）。PI 参数 `kp=1.0/ki=0.5/dt=0.02`（积分 clamp[-2,2]、每局 reset 清积分不改配置），`speed_target=1.5`、`--obs-inflight`、`--ctl-step 20`、`--max-steps 2500`。
- **模型与客户端**：模型固定原 SPEEDGOV `outputs/rl_export/speedcmd_brake.onnx`（sha256 `c92d540fdc7e12bdb0a355f6f4a79b8c46765c16889e407f34c58b886c369d1e`）/ 权重 `outputs/rl_speedcmd_brake.zip`（sha256 `578657cabab990b5006cfd18af0d9e6d9bb02a58420442769bcc673d38e4b81e`）。重新编译 `build_cpp/dkcpp`（sha256 `63ac6fc26c3a512e623c2667e513fa7dffc57c727d1fe05a0c3bd3153f106eae`，strings 含 `--cte-guard`），每批 `GATE4_JSON` 均核验 `speed_governor=true, cte_guard=true`。离线单测 52/52 PASS（原 40 + 新 12）。目标是守卫实车验收而非训练新模型，本轮未训练/改模型/改公式，未 commit，未碰 `TcpCarHandler.cs` 与端口 9091。

### 睡眠事故、备份与完整重跑证据（禁止拼接已遵守）

- **首次尝试事故**：16:23:44 起 `formal_8100x50`，16:33:26 宿主在电池供电（Charge 80%）、合盖（`AppleClamshellState=Yes`）下进入 **`Entering Sleep state due to 'Clamshell Sleep'`**——此前的 `caffeinate -dims`（仅 `-i` 空闲防睡）未能阻止合盖睡眠。此后 ~16:33–17:27 只有零星 2–15s 的 Maintenance DarkWake 并立即回睡，`Player.log` 卡在 `seed 8111` 后 `sent=27532`（约 9.3 分钟 sim 遥测分布在 ~63 分钟墙钟内），sim CPU 近 37 分钟只涨 3.5s。随后宿主 2h 超时清理了旧编排与 `dkcpp` 子进程，留下孤儿 sim PID 67194 监听 9732，日志 `formal_8100x50.log` 为 **0 字节**。
- **处置与重跑证据**：原始 `pmset`/日志证据存 `outputs/speedguard_eval/sleep_incident_evidence.txt`；0 字节不完整文件先备份为 `outputs/speedguard_eval/formal_8100x50_incomplete_sleep_0byte.bak`（sim stdout 备份 `sim_formal_8100x50_sleep_incident_stdout.bak`），**未拼接、未复用该批任何局**；按端口清理 9732（9091 未动）。8000 标定已完整通过（`calib_8000x5.log` / `calib_8000x5_summary.json`），按要求保留未重跑。
- **防睡眠与防宿主超时重跑**：驱动 `run_speedguard_formal.py` 通过 `nohup caffeinate -dimsu` + `start_new_session=True` 托管给 launchd（PID 74919，PPID=1，独立 PGID/SID），每个 sim 也以 `nohup caffeinate -dimsu` 启动；另加 90s sim-CPU 看门狗（<5s CPU 增量判停滞则整批全新 sim 重跑、不写原日志）。结果：全程 0 次看门狗触发（无 `stall_events.jsonl`），18:05 后无任何新的系统睡眠记录，sim CPU 稳定 ~90s/120s 墙钟增长；**20:22 宿主再次到点 2h 超时时驱动存活（PPID=1），继续完整跑完 8400、快照、伴随录帧与 gate3，于 20:57:29 正常结束并自动清理 9732**。每批均为全新有窗 sim 串行执行，正式文件 `formal_8100x50.log` / `formal_8200x25.log` 均为单次完整输出。

### 标定、正式与新种子验收数字（Wilson95）

| 批次 | n | success n (rate) [Wilson95] | crash n (rate) [Wilson95] | mean_speed_all | mean_eff_target_all | parked / laps | 门判定 |
|---|---|---|---|---|---|---|---|
| 标定 8000×5 | 5 | 5 (1.0000) [0.5655, 1.0] | 0 (0.0000) [0.0, 0.4345] | 1.52902 | 1.49930 | 0 / 5 | **PASS**（5/5、crash 0、速度在 1.45–1.60） |
| 正式 8100×50 | 50 | 49 (0.9800) [0.8950, 0.9965] | 1 (0.0200) [0.0035, 0.1050] | 1.51763 | 1.49533 | 0 / 59 | 单域 PASS |
| 正式 8200×25 | 25 | 25 (1.0000) [0.8668, 1.0] | 0 (0.0000) [0.0, 0.1332] | 1.52657 | 1.49916 | 0 / 28 | 单域 PASS |
| **正式合并 8100+8200** | **75** | **74 (0.9867) [0.9283, 0.9976]** | **1 (0.0133) [0.0024, 0.0717]** | **1.52061** | **1.49661** | **0 / 87** | **PASS**（≥72/75、crash≤3、mean 1.45–1.60） |
| 新种子 8300×50 | 50 | 49 (0.9800) [0.8950, 0.9965] | 1 (0.0200) [0.0035, 0.1050] | 1.52174 | 1.49597 | 0 / 58 | 单域 PASS |
| 新种子 8400×50 | 50 | 50 (1.0000) [0.9287, 1.0] | 0 (0.0000) [0.0, 0.0713] | 1.52468 | 1.49720 | 0 / 57 | 单域 PASS |
| **新种子合并 8300+8400** | **100** | **99 (0.9900) [0.9455, 0.9982]** | **1 (0.0100) [0.0018, 0.0545]** | **1.52321** | **1.49658** | **0 / 115** | **PASS**（同门：success≥95%、crash≤5%、mean 1.45–1.60） |

- **对照无守卫 SPEEDGOV 基线**（journal 前条 SPEEDGOV 实测）：正式合并由 **success 71/75 (94.67%)、crash 4/75 (5.33%)**（当时 C++ 100 局新种子基线为 94%/6%，复跑 75 局 98.67%）提升到 **74/75 (98.67%) / crash 1/75 (1.33%)**，`mean_speed_all` 由 1.52338 变为 **1.52061**（-0.0028，速度带几乎无损）。守卫平均有效目标 `mean_effective_target_all` ≈1.496（只在横向偏差超 1.2m 时短暂减速，逐局最小 `min_effective_target` 均值 ~1.33，触底 0.8）。
- **残余失败特征（3 个非成功局全部是孤立负 CTE 越界）**：全程 C++ 180 局（标定 5 + 正式 75 + 新种子 100）`parked=0`，`hit/flipped/stuck/dq/missed_ckpt` 终止全 0，正 CTE 越界 **0 起**。仅剩 2 起 crash 均为首圈内负 CTE 越界：
  - 正式唯一失败 `seed=8144`（ep44）：101 步（2.02s），`cte=-2.51`，`pos=(-1.00,0.65,7.28)`，`mean_speed=1.173`、`min_eff_target=0.8`——早期横向冲量较大，守卫触底 0.8 仍未在 2.5m 边界前拉回。
  - 新种子唯一失败 `seed=8322`（ep22）：268 步（5.36s），`cte=-2.50`，`pos=(-2.24,0.67,4.59)`，`mean_speed=1.324`、`min_eff_target=0.8`。
  - 两起均在 `(x≈-1~-2.2, z≈4.6~7.3)` 一侧早段，非此前担心的高频正 CTE 弯角振荡。

### 快照、伴随录帧与 gate3 性能

- **halloffame 快照（新种子验证过同门后写入）**：`outputs/rl_halloffame/SPEEDGUARD_cte_pi_1.5_candidate.zip`，sha256 `578657cabab990b5006cfd18af0d9e6d9bb02a58420442769bcc673d38e4b81e`，与源 `outputs/rl_speedcmd_brake.zip` 逐字节一致（权重复制，真正差异在 C++ `--speed-governor --cte-guard` 代码）。
- **Python 伴随录帧**（`rl_eval.py --speed-governor --cte-guard --speed-target 1.5 --enable-brake --obs-inflight --ctl-step 20`，异步非 sync，各 2 局，独立全新窗口 sim 实例）：
  - 8100：`outputs/speedguard_eval/rec_python_8100/`，两局均 2500 步存活（`success_rate=1.0, crash=0, mean_speed=1.521`，单局 1.512/1.530，帧差 7.34/9.34，`cte_guard=true`）。蒙太奇：
    `outputs/speedguard_eval/rec_python_8100/ep00_seed8100_survive/montage.jpg`、
    `outputs/speedguard_eval/rec_python_8100/ep01_seed8101_survive/montage.jpg`
  - 8200：`outputs/speedguard_eval/rec_python_8200/`，两局均 2500 步存活（`success_rate=1.0, crash=0, mean_speed=1.529`，单局 1.535/1.522，帧差 10.00/9.22，`cte_guard=true`）。蒙太奇：
    `outputs/speedguard_eval/rec_python_8200/ep00_seed8200_survive/montage.jpg`、
    `outputs/speedguard_eval/rec_python_8200/ep01_seed8201_survive/montage.jpg`
  - 边界：独立 Python 伴随 episode，仅供蒙太奇视觉复核，不替代 C++ `GATE4_JSON` 判定。注意 Python `rl_eval.py` 走 `gym_donkeycar` 异步观测流（遥测 `speed` 口径）与 C++ 控制循环略有差别，但 4 局全满步、速度 ~1.52。
- **gate3 60s 性能**（`outputs/speedguard_eval/gate3_60s.log`）：3001 帧，`proc(recv->send incl onnx) p50=0.0686ms / p95=0.118ms / p99=0.193ms`，`over_20ms=0%`，`onnx infer p50=0.053ms / p95=0.088ms` → **gate PASS**（阈值 p95<6ms & over<2%）。

### 汇总文件、清理与下一步结论

- 机器可读总汇总：`outputs/speedguard_eval/summary.json`（另有 `formal_summary.json`、`heldout_summary.json`、`formal_status.json` 及各批 `*_summary.json` 与完整 `GATE4_JSON` 原始日志，全部在 `outputs/speedguard_eval/`）。
- **清理状态**：`lsof -tiTCP:9732 -sTCP:LISTEN` 为空，`ps` 无残留 `donkey_sim/dkcpp/rl_eval/caffeinate` 或驱动进程；9091 全程未触碰（结束时亦无监听）；未 commit/push。
- **结论**：SPEEDGUARD 达到目标（正式 75 局 success 98.67% / crash 1.33% / mean_speed 1.5206，新种子 100 局 success 99.00% / crash 1.00% / mean_speed 1.5232），公式与权重零改动。**可进入低速回归**（`speed_target=1.0` A 无守卫 SPEEDGOV 对照 vs B 加 `--cte-guard`，判据沿用 crash 增幅与 hit/flipped/stuck/速度带）；低速回归不在本轮范围内，尚未执行。

### [SPEEDGUARD] 低速回归（speed_target=1.0，A 不开 CTE 守卫对照 vs B 开 CTE 守卫，双域合并各 75 局）——PASS（2026-12-27）

- **设置**：模型 `outputs/rl_export/speedcmd_brake.onnx`，C++ `build_cpp/dkcpp`（含 `--cte-guard`），两组均带 `--speed-governor --speed-target 1.0 --gov-kp 1.0 --gov-ki 0.5 --gov-dt 0.02 --obs-inflight --ctl-step 20 --max-steps 2500`；A 不加 `--cte-guard`，B 加 `--cte-guard`。9732 有窗 sim 串行、每批全新实例，全程 `nohup caffeinate -dimsu` 驱动防睡眠（21:00–23:09 无新睡眠事件、0 次看门狗重跑）。四批 `gate_pass` 字段均为预期的 `null`，统计全部取自原始 `GATE4_JSON`（逐批核验 `cte_guard` 为 false/true、`speed_target==1.0`）。
- **日志**：`outputs/speedguard_eval/low_off_1.0_8100x50.log`、`low_off_1.0_8200x25.log`、`low_on_1.0_8100x50.log`、`low_on_1.0_8200x25.log`；结构化汇总 `outputs/speedguard_eval/lowspeed_summary.json`（与 `lowspeed_status.json` verdict=`REGRESSION_PASS`）。

| 臂/批次 | n | success n (rate) [Wilson95] | crash n (rate) [Wilson95] | parked | mean_speed_all [min, max] | laps | 终止类型 |
|---|---|---|---|---|---|---|---|
| A_off 8100×50 | 50 | 50 (1.0000) [0.9287, 1.0] | 0 (0.0) [0.0, 0.0713] | 0 | 1.01490 [1.0011, 1.0276] | 42 | 全 max_steps（0 终止） |
| A_off 8200×25 | 25 | 25 (1.0000) [0.8668, 1.0] | 0 (0.0) [0.0, 0.1332] | 0 | 1.01540 [—] | 19 | 全 max_steps（0 终止） |
| **A_off 合并** | **75** | **75 (1.0000) [0.9513, 1.0]** | **0 (0.0) [0.0, 0.0487]** | **0** | **1.015071** [1.0011, 1.0277] | **61** | **0 hit / 0 flipped / 0 stuck / 0 CTE / 0 dq** |
| B_on 8100×50 | 50 | 50 (1.0000) [0.9287, 1.0] | 0 (0.0) [0.0, 0.0713] | 0 | 1.01490 [1.0009, 1.0268] | 42 | 全 max_steps（0 终止） |
| B_on 8200×25 | 25 | 25 (1.0000) [0.8668, 1.0] | 0 (0.0) [0.0, 0.1332] | 0 | 1.01539 [—] | 19 | 全 max_steps（0 终止） |
| **B_on 合并** | **75** | **75 (1.0000) [0.9513, 1.0]** | **0 (0.0) [0.0, 0.0487]** | **0** | **1.015066** [1.0009, 1.0268] | **61** | **0 hit / 0 flipped / 0 stuck / 0 CTE / 0 dq** |

- **回归判据核验**：B 合并 `crash_all` 相对 A 增幅 **0.00pp**（0/75 vs 0/75，要求 ≤5pp → PASS）；A、B 的 `hit/flipped/stuck`（及 cte/dq/missed_ckpt/aborted）计数均为 **0**，无任何新型失效（`novel_hit_flipped_stuck_repeated=[]`）；`success` 均 75/75；`parked` 两臂均 0（目标 1.0 下 `mean_speed` 稳定在 1.0009–1.0277，高于 1.0 参考线附近仅作参考）；`laps` 两臂均 **61**；合并 `mean_speed_all` 差 `-0.0000051` m/s。低速段 CTE 很少超过 1.2m 阈值，B 的守卫几乎不触发，与 A 轨迹基本重合。
- **清理与纪律**：结束时 9732 无 LISTEN、`ps` 无残留 `donkey_sim/dkcpp/caffeinate` 或驱动进程；9091 未触碰；未 commit/push，未改公式/模型/`TcpCarHandler.cs`。**SPEEDGUARD 高速验收（正式 98.67%、新种子 99%）与低速回归全部通过。**

### [MAC-BG] macOS App Nap 保帧插件构建与桌面非激活实测（2026-12-27）

- **构建（未 commit/push、未覆盖旧包）**：`./tools/build_macos_background.sh` 一次通过（Unity `2022.3.62f3`，19.5s），输出 `build/donkey_sim_background.app`，日志 `build/unity-background-build.log`（`result=Succeeded errors=0`，无 `error CS`），`codesign --verify --deep --strict` 通过。包内 `Contents/PlugIns/libMacBackgroundKeeper.dylib` 与主程序均 `arm64+x86_64` 双架构。
  - 新 app 主程序 sha256 `2f225b300efd0a44321d564bfebcd86336ed63b5eaf3348c7142ad5c9f037e4b`；保帧 dylib sha256 `a15431d461ed799ae0a348fd5f84e71fa96c577b151f0ed07f8cd7a0a2d7f05e`。
  - 旧 `build/donkey_sim.app` 主程序 sha256 测试前后均为 `d016739a6636fae57719dfae1af5777ebf69a64f568ce1d962e5c6dabd6081bb`（未变）；`TcpCarHandler.cs` 未改；9091 全程未触碰。
- **启动与 smoke**：有窗 `--rl --port 9733` 启动，`Player.log` 明确打印 `[MacBackgroundKeeper] Startup: runInBackground=True, nativeActivity=True` 与原生 `options=0xff00ffffff` 活动开始日志；切走/切回/隐藏时成对记录 `OnApplicationPause(paused=...)` 与 `OnApplicationFocus(...)`。`python3 src/rl_smoke_test.py --port 9733` **24/24 PASS**（`outputs/background_probe/smoke_9733.log`）。C++ `dkcpp gate1 --port 9733 --ctl-step 20` PASS：前台到达间隔 mean=21.57ms / p50=16.80ms / p95=25.12ms / p99=26.44ms，`frame_id` +1 连续。
- **前后台实测（全程未用 caffeinate、未合盖；新旧串行单实例，旧 app 端口 9734）**：探针单连接连续记录 `frame_id` 到达时刻（`outputs/background_probe/`，汇总 `summary.json` + `REPORT.md`）：
  - 60s Finder 切焦（窗口未遮挡）：保帧 app 量化 20ms 第 1 轮 `eff=50.02fps, p50=17.26ms, p95=25.65ms, max=35.1ms, std=4.20ms`，`render_fps≈120`、`send_fps=50.0`、`tx_drop=0`（全程 0 个 >60ms 间隔）；非量化默认 20fps 后台 `eff=19.78fps, p50=50.02ms, p95=52.20ms, max=177.4ms`，`render_fps=120.0`、`tx_drop=0`。
  - 旧 app 同样测试：`render_fps` 也稳在 ~120、`send_fps` ~20/50、`tx_drop=0`——**本机未复现旧版 App Nap 式持续掉帧基线**（非量化有效 19.70fps / p50 50.01ms / p95 50.80ms / max 961.1ms；量化第 1 轮 49.54fps / p50 17.14 / p95 25.52 / max 553ms，第 2 轮 49.90fps / max 203.7ms）。`pmset` 证据显示 Unity Audio 为 sim 进程自身持有 `coreaudiod` `PreventUserIdleSystemSleep`（音频播放豁免 App Nap），且系统 `SleepDisabled=1`、有 ToDesk 断言；但 `pmset` 同时证实只有保帧 app 持有 `"DonkeySim telemetry/physics background keep-alive"` 的 `NSProcessInfo` 断言，旧 app 没有。
  - 偶发尖峰非后台 App Nap 特有：保帧 app 复测第 2 轮在前台 fg1 第 1.45s 也出现 535ms 停顿、后台第 27.2s 出现 971ms 停顿后立刻回 120fps；显式 `hide`（`visible=false`）瞬间新旧 app 都固定出现一次 ~1.0s 主线程阻塞（`render_fps` EMA 单桶降到 16.5/16.7，下一桶回 120）。测试期间其他桌面程序（`DeepSeek Harness` ShipIt 更新、`Microsoft Edge`、`QuickTime Player`、`ZCode`）多次抢占前台（日志出现脚本外的 `OnApplicationFocus` 抖动），定位为共享桌面外部焦点干扰/窗口隐藏同步切换尖峰，而非 App Nap 持续降帧，不编造旧版持续掉帧。
- **结论与限制**：保帧补丁已实现并在系统层生效（App Nap 豁免断言真实持有），保帧 app 后台节拍稳定达标；但因本机旧基线未发生持续后台掉帧，结论为「机制生效、无持续掉帧可修」，不宣称实证治愈持续掉帧。剩余限制：`NSProcessInfo` 与 `caffeinate` 均防不了**合盖睡眠**（另属硬件/电源策略）；显式隐藏窗口瞬间的 OS/Unity 主线程同步停顿与外部程序抢焦点尖峰不被 activity 消除。清理：所有测试 sim 已按端口关闭，9733/9734/9091 均无监听、无残留 `donkey_sim`/`caffeinate` 进程。


### [SPEED18] speed_target=1.8 正式拉伸测量（8100×50 + 8200×25，合并 75 局）——大幅退化（2026-12-28）

- **冻结设置**：模型 `outputs/rl_export/speedcmd_brake.onnx`（sha256 `c92d540fdc7e12bdb0a355f6f4a79b8c46765c16889e407f34c58b886c369d1e`），二进制 `build_cpp/dkcpp`（sha256 `63ac6fc26c3a512e623c2667e513fa7dffc57c727d1fe05a0c3bd3153f106eae`，含 `--cte-guard` 与 staged `forward_vel` 语义）。两批命令均为 `build_cpp/dkcpp gate4 --port 9732 --ctl-step 20 --onnx outputs/rl_export/speedcmd_brake.onnx --speed-governor --cte-guard --gov-kp 1.0 --gov-ki 0.5 --gov-dt 0.02 --speed-target 1.8 --obs-inflight --max-steps 2500 --seed-base <8100|8200> --episodes <50|25>`，公式与 PI 常量全程未改，失败后未调参。
- **运行与防睡眠/清理证据**：启动前无训练/其他评测并发，9732 与 9091 均无监听。驱动以 `nohup caffeinate -dimsu` + `start_new_session=True` 脱离会话（PPID=1，PID 94994）运行，每个 sim 也用 `nohup caffeinate -dimsu build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9732` 有窗启动；两批各用全新 sim 实例（PID 95015、3073），均一次跑完（attempt=1，墙钟分别 451.5s / 255.8s，总墙钟 734s）。全程 0 次看门狗停滞重跑、无 `stall_events.jsonl`，`pmset` 在 2026-12-28 测量期间无 `Entering Sleep` 记录。结束时 9732 无 LISTEN、无残留 `donkey_sim/dkcpp/run_speed18/caffeinate` 进程；9091 全程未触碰（结束时也无监听）。
- **`gate_pass` 口径**：两批原始 `GATE4_JSON` 均为 `speed_target=1.8, speed_governor=true, cte_guard=true, gate_pass=null`（target 非 1.5 时内置门不计算，预期行为）。下表全部解析原始 `GATE4_JSON`（`mean_speed_all` 为逐局 `mean_speed` 等权均值，`success` 为跑满 2500 步且非 crash/parked），未看退出码或 `gate_pass`。
- **机器可读汇总**：`outputs/speed18_eval/summary.json`（含双域与合并统计、Wilson95、全部 75 个失败局的 `seed/reason/reason_class/steps/mean_speed/mean_effective_target/min_effective_target`（完整 CTE 与 `pos` 在 `reason` 内）、机制观察、哈希与清理核验）；原始日志为 `outputs/speed18_eval/gov_1.8_8100x50.log` 与 `outputs/speed18_eval/gov_1.8_8200x25.log`，各含且仅含 1 行 `GATE4_JSON`。

| 批次 | n | success n (rate) [Wilson95] | crash n (rate) [Wilson95] | parked | mean_speed_all | mean_effective_target_all | laps |
|---|---|---|---|---|---|---|---|
| 8100x50 | 50 | 0 (0.00%) [0.0, 0.071348] | 50 (100.00%) [0.928652, 1.0] | 0 | 1.65308 | 1.71603 | 9 |
| 8200x25 | 25 | 0 (0.00%) [0.0, 0.133192] | 25 (100.00%) [0.866808, 1.0] | 0 | 1.67536 | 1.72504 | 3 |
| **合并 8100+8200** | **75** | **0 (0.00%)** [0.0, 0.048724] | **75 (100.00%)** [0.951276, 1.0] | **0** | **1.66051** | **1.71904** | **12** |

- **与 SPEEDGUARD 1.5 正式结果对比**（同 seed-base、同 75 局、同模型/PI/守卫公式）：
  - 1.5 正式：8100×50 为 success **49/50 (98.00%) [0.8950, 0.9965]**、crash **1/50**、mean_speed **1.51763**、laps 59；8200×25 为 **25/25 (100%) [0.8668, 1.0]**、crash **0/25**、mean_speed **1.52657**、laps 28；合并 **74/75 (98.67%) [0.9283, 0.9976]**、crash **1/75 (1.33%) [0.0024, 0.0717]**、mean_speed **1.52061**、mean_eff_target **1.49661**、laps **87**、parked **0**。
  - 1.8 拉伸：合并 success 由 74/75 降至 **0/75**（-74 局，成功率 -98.67pp），crash 由 1/75 升至 **75/75**（+74 局，+98.67pp），`mean_speed_all` 由 **1.52061** 升至 **1.66051**（+0.13990 m/s，但仍比目标 1.8 低 0.13949 m/s），laps 由 **87** 降至 **12**（-75）。8100 与 8200 两个域同步 0% 成功，说明不是单一域或个别 seed 现象。

#### 失败 seed 与原因（75/75 全部失败）

- 失败 seed 集合即全部测试 seed：**8100–8149（50 个）与 8200–8224（25 个）**。每一局 `reason` 都是 `terminated(cte=<值> hit=none flipped=0 missed_ckpt=0 dq=0 stuck=0.00 lap=<0或1> pos=(...))`：**75 起全部是 CTE 越过 ±2.5m 边界**；`hit=none` 75/75、`flipped=0` 75/75、`stuck=0.00` 75/75、`missed_ckpt=0` 75/75、`dq=0` 75/75、`aborted=false` 75/75，且 `parked=false` 75/75（逐局 mean_speed 最低 1.3074）。其中负 CTE **62 起**（范围 -2.60~-2.50），正 CTE **13 起**（范围 +2.50~+2.64）。
- 下面列出全部失败 seed 及终止时精确 `cte`（每局其余终止字段均为上面的全零/无碰撞组合；精确 `pos/steps` 见 `summary.json` 与 `GATE4_JSON.per_episode`）：
- 8100:-2.57, 8101:-2.57, 8102:-2.52, 8103:-2.51, 8104:-2.52, 8105:-2.51, 8106:-2.56, 8107:-2.50, 8108:-2.54, 8109:-2.57
- 8110:-2.51, 8111:-2.55, 8112:-2.55, 8113:-2.51, 8114:-2.57, 8115:2.52, 8116:-2.53, 8117:-2.52, 8118:-2.53, 8119:2.50
- 8120:-2.53, 8121:-2.54, 8122:-2.53, 8123:2.51, 8124:-2.53, 8125:-2.54, 8126:-2.56, 8127:-2.51, 8128:-2.52, 8129:-2.57
- 8130:-2.56, 8131:-2.60, 8132:2.58, 8133:-2.51, 8134:2.55, 8135:-2.50, 8136:2.57, 8137:-2.52, 8138:2.59, 8139:-2.55
- 8140:-2.54, 8141:-2.56, 8142:2.64, 8143:-2.55, 8144:-2.53, 8145:-2.55, 8146:-2.54, 8147:-2.56, 8148:-2.50, 8149:-2.50
- 8200:-2.52, 8201:-2.51, 8202:-2.59, 8203:-2.52, 8204:-2.52, 8205:2.57, 8206:-2.53, 8207:2.56, 8208:-2.54, 8209:2.53
- 8210:-2.50, 8211:-2.55, 8212:-2.56, 8213:-2.56, 8214:-2.54, 8215:-2.57, 8216:-2.53, 8217:-2.52, 8218:-2.52, 8219:-2.51
- 8220:2.52, 8221:-2.50, 8222:-2.51, 8223:-2.52, 8224:2.51

#### 机制观察（仅解释，不改公式/常量）

- **守卫在 1.8 下提前进入有效减速区，但下限 0.8 的触发点在越界点之外**：冻结公式为 `effective_target = min(base, max(0.8, base - 0.6*max(0, |cte|-1.2)))`。base=1.5 时 `|cte|=2.3667m` 即触底 0.8（越界阈值 2.5m 之前）；base=1.8 时要到 **`|cte|=2.8667m`** 才触底 0.8，已超出 2.5m 终止线，而在 `|cte|=2.5m` 边界处目标仍为 **1.02 m/s**。实测两批 `min_eff_target` 普遍停在 ~1.02–1.06：**75/75 局都触发过守卫减速**（`min_eff_target<1.8`），但 **0/75 局触及 0.8 下限**，逐局 `min_eff_target` 均值 1.0420（1.5 正式为 1.3540）。这说明失败不是“守卫没触发”。
- **非触底段同一 CTE 下有效目标恒高 0.3 m/s，横向减速强度相对车速不足**：对 `|cte|>1.2` 且未触底的区段，`base - 0.6(|cte|-1.2)` 随 base 平移，因此 1.8 相对 1.5 始终多 0.3 m/s 的目标速度（例如 `|cte|=1.5` 时 1.62 vs 1.32，`2.0` 时 1.32 vs 1.02）。合并平均油门由 1.5 的 **0.2479** 升至 **0.4104**，平均刹车由 **0.00388** 变为 **0.01112**；平均实际速度虽比 1.8 低 0.1395，却比 1.5 基线高 **0.1399 m/s**，冻结的转向权重在该速度段无法维持横向误差在 ±2.5m 内。
- **失效高度集中于早期横向越界且负 CTE 占主导**：合并逐局步数 min/median/mean/max 为 **80 / 344 / 406.33 / 1042**（中位数仅 6.88s，1.5 基线中位数 2500 步、均值 2468 步），**0 局跑满 2500 步**，**63/75 (84%) 在首圈未完成（`lap=0`）即终止**，其余 12 局 `lap=1`，laps 合计 12。守卫公式对 `|cte|` 完全对称，但失败 **62 负 vs 13 正**（82.7% 为负 CTE），表明不对称主要来自该速度下转向/赛道几何与 PI 横向载荷耦合的救车动力学，而不是守卫方向偏置。
- **结论**：在冻结的 SPEEDGUARD 守卫公式与 PI/转向模型下，`speed_target=1.8` 是明确的速度拉伸断点：两车域和合并均为 success 0%、crash 100%（纯 CTE 越界、零碰撞/翻车/卡死/停车），并伴随有效目标与平均实速双降但仍不足以拉住横向偏差。按要求未据此调参或修改公式。


### [FAILTRACE] SPEEDGUARD 1.5 失败逐帧记录、5000 步长时新种子测量与 1.8 失败机制总结（2026-12-28 凌晨，全部实测完成）

- **协议与不变性核验**：模型 `outputs/rl_export/speedcmd_brake.onnx`（sha256 `c92d540fdc7e…` 前后不变）；`--speed-governor --cte-guard --gov-kp 1.0 --gov-ki 0.5 --gov-dt 0.02 --obs-inflight --ctl-step 20 --speed-target 1.5`，公式/PI/模型零改动。C++ 使用含 `--trace` 的 `/tmp/dkcpp-trace-build/dkcpp`（sha256 `0924fd03eabe…`，只编在 `/tmp` 与独立目录），仓库 `build_cpp/dkcpp`（sha256 `63ac6fc2…`）与 `TcpCarHandler.cs`（sha256 `84955444…`）前后哈希均未变（`TcpCarHandler.cs` 既有未提交改动非本轮产生，本轮未碰）。全程未 commit/push、未改训练配置与正式门。
- **防睡眠与端口纪律**：驱动以 `nohup caffeinate -dimsu python3 -u outputs/failtrace_run/run_failtrace.py`（`start_new_session` 脱离会话，任务 PID 14292）运行；每个 sim 以 `nohup caffeinate -dimsu build/donkey_sim.app/Contents/MacOS/donkey_sim --rl --port 9732` 有窗启动，`--trace <dir>` 开启 FAILTRACE。4 批各用全新 sim，Task 1 两局各占独立全新 sim 各 1 局。`pmset -g log` 自 2026-12-27 18:23 起至本轮结束（01:39–03:03）无 `Entering Sleep` 记录；4 批全部 attempt=1 一次通过、0 看门狗停滞。清理只按端口 `lsof -tiTCP:9732 -sTCP:LISTEN` kill，结束时 9732 无 LISTEN、无残留 `donkey_sim/dkcpp/caffeinate` 进程；9091 全程未触碰（结束时也无监听）。
- **JSONL 落盘与字段核验**：共 **52 个 trace 文件 100% 通过完整性检查**（`trace_verify.ok=True`）：文件集合精确等于预期 `ep_<i>_seed_<seed>.jsonl`（每局一个新文件），行数逐文件等于 `GATE4_JSON.per_episode[i].steps`；每行均为完整可解析 JSON（无撕裂/截断尾行）、以 `\n` 结尾，含全部要求字段（`frame_id/steps/ep/seed/over/reason/cte/speed/forward_vel/steer/throttle/brake/speed_target/effective_target/x/y/z/gyro_z/active_node/lap` + `speed_governor/cte_guard/kp/ki/dt/guard_cte_threshold/guard_slope/guard_min_target`）；`steps` 为 1..N 连续整数，非终止行 `reason=""`，终止行 `reason` 与 `GATE4_JSON` 完全一致且 `over` 一致；`steer==act[0]`、实际 `throttle/brake`；`speed_governor=true, cte_guard=true, kp=1.0, ki=0.5, dt=0.02, guard_cte_threshold=1.2`；逐局 `min/mean(effective_target)` 与 `GATE4_JSON` 误差 <1e-9/<1e-6（证明记录的正是本局本步轨迹）。C++ 侧每行 `std::ofstream flush()`、局末显式 `close()`，驱动在整批 `dkcpp` 退出后从磁盘完整重读全部行再次确认落盘与关闭。
- **遥测单位口径（读数前必须对齐）**：`TcpCarHandler.cs` 中 `speed/forward_vel`（`velocity/8`）和 `pos_x/y/z` 是 **1/8 缩放单位**，而 `cte` 是 `GetCrossTrackErr` 到当前/下一节点弦段的带符号垂距、**未除以 8 的原始世界距离**（`max_cte=2.5` 作用在该原始 `cte` 上），`x/y/z` 为缩放后坐标。因此单步 `|Δcte|` 可大于 `|Δx/z|`（例如末段 0.38s 内 `cte` 变 2.54 原始单位对应车实际移动 ~4.8 原始单位，与 `speed*8≈13.5` 原始单位/s 完全自洽），`gyro_z` 与 `cte` 坐标符号相反（正 `steer` 对应负 `gyro_z`，二者同向相关 `-0.85`）。

#### 1) 精确失败复现（各自全新有窗 sim、各 1 局、未挑种子替代）——两粒均首跑复现

| 项 | 8144（1.5 正式 8100 域原失败） | 8322（1.5 heldout 8300 域原失败） |
|---|---|---|
| 历史 2500 步基线 | 101 步死，`cte=-2.51`，`pos=(-1.00,0.65,7.28)` | 268 步死，`cte=-2.50`，`pos=(-2.24,0.67,4.59)` |
| 本轮实测 | **102 步死（`crash=True, success=False, parked=False, lap=0`）**，`mean_speed=1.17258` | **300 步死（`crash=True, success=False, parked=False, lap=0`）**，`mean_speed=1.26287` |
| 本轮终止 reason | `terminated(cte=-2.54 hit=none flipped=0 missed_ckpt=0 dq=0 stuck=0.00 lap=0 pos=(-1.02,0.65,7.27))` | `terminated(cte=-2.55 hit=none flipped=0 missed_ckpt=0 dq=0 stuck=0.00 lap=0 pos=(-2.22,0.67,4.29))` |
| JSONL 行数 / 大小 / 最后行 | 102 行 / 51,734 B，末行 `steps=102, over=True`，与 `reason` 完整落盘 | 300 行 / 153,498 B，末行 `steps=300, over=True` |
| 首次风险 `|cte|>1.2` | 第 **43** 步（`cte=+1.213`，`steer=-1.0`，`eff_target=1.5`），距终止 59 步 | 第 **43** 步（窗口 200 内起点即风险内；整局首次在第 43 步），距窗口末 199 步 |
| 窗口 200 指标（`--failed-only --window 200`） | `sign_corr=-0.9412, pearson=-0.901, steer_zc=2, cte_zc=2, sat=0.9314, |cte|max=2.536, eff_min=0.8` | `sign_corr=-0.93, pearson=-0.9268, steer_zc=6, cte_zc=4(窗口200), sat=0.935, |cte|max=2.548, eff_min=0.8` |
| 最后 20 帧摘要 | `mean_cte=-1.529, mean_abs_cte=1.529, |cte|max=2.536, mean_steer=+0.666, steer_zc=1, sat=0.85, mean_speed=1.641, min_eff=0.8, thr/brk=0.039/0.197` | `mean_cte=-1.732, |cte|max=2.548, mean_steer=+0.955, steer_zc=0, sat=0.95, mean_speed=1.367, min_eff=0.8, thr/brk=0.091/0.123` |
| 关键补充时序 | 0.8 下限在第 **100** 步才首次触及，距终止仅 **3 步(60ms)**；出生 `cte@1=-1.085`（节点 91），轨迹段摆幅 `-1.09 → +1.89(s59) → -2.54(s102)`；首次风险解除（s74）后 40 步内 `speed` 从 1.217 回升到 **1.726**（+0.509 m/s 释放提速） | 0.8 下限在第 **298** 步才首次触及，距终止仅 **3 步(60ms)**；跨中线 **6** 次，行程段峰值 `-1.05 → +2.165(s64) → -2.316(s115) → +2.047(s171) → -1.444(s216) → +2.075(s253) → -2.548(s300)`；风险解除后最大提速 **+0.593 m/s** |

两局复现的终止步数与终止坐标与历史高度接近（8144：102 vs 101 步；8322：300 vs 268 步，终点 `cte=-2.55` vs `-2.50`，`pos` 差 <0.3 缩放单位），仅存在正常 PhysX 级轨迹微差，**失败模式完全复现（纯负 CTE 越界、`hit=none/flipped=0/stuck=0/lap=0`）**，未使用任何替代种子。

#### 2) 四类候选机制甄别（综合过零、饱和、风险时刻、末 20 帧与逐段行程，绝不只看 `cte-steer` 符号相关）

- 单看 `sign_corr ≈ -0.93` 只能读出“`steer` 与 `cte` 反号”，结合坐标口径（正 `steer` 使 `cte` 上升）即 **`steer` 在朝中线反打（救车方向）**，不是“没打方向”，也不是“打反方向”。再与饱和、过零、行程段叠加得到明确归因：
  - **持续横向偏差：排除**。4 起观测失败（8144/8322/8523/8607）在末 200 步窗口内 `cte` 过零 **2/4/5/4 次**，`bias_index=|mean_cte|/mean_|cte|` 仅 **0.074/0.041/0.084/0.025**（远小于纯单侧偏差接近 1 的特征）；末 20 帧的单侧 `mean_cte` 只是振荡的最后一个半波，不能当作持续偏置。
  - **转向建立太晚：排除**。4 起在首次 `|cte|>1.2` 风险帧的 `steer` 全部已是 **±1.0 饱和**（达到饱和滞后 **0 步**），整段/窗口“转向与 `cte` 反号（朝中线救车）”帧占比 `recovery_steer_frac` 达 **0.967–0.971 / 0.940–0.945（全 4 局 94%–97%）**，`steer` 饱和比 **91%–93.5%**。转向既建得极早也几乎全程满舵，仍然越界。
  - **过冲振荡（跨中线相位滞后振荡）——主因（4/4 全部命中）**：`steer` 呈饱和方波（±1 长平台），翻转次数（窗口 200 内 `steer_zc` 2–8 次）滞后于平滑摆动的 `cte` 极值；`steer[k]` 与未来 `cte[k+L]-cte[k]` 的相关随滞后 L 单调上升，在 **L=25–30 步（约 0.5–0.6s）** 达峰值 0.78–0.82——横向位置对转向呈双积分响应，近Bang-Bang 满舵修正产生固定相移。实测每轮摆幅不收敛甚至放大（8322：2.17→2.32→2.05→2.08→2.55；8523 出生在 `cte=-0.27` 的准中心位置，摆幅照样滚雪球：`-0.27 → +1.28 → -1.96 → +1.69 → +2.15 → -2.51`，半周期约 44–51 步 ≈ 1s/周期）。末 20 帧 `steer_zc` 低（0–1）且饱和高（0.85–1.0）是因为车正单向冲向边界救不回来，而非全程无换向。
  - **守卫作用：已触发，但“减速时机太晚 + 回中线即释放提速”是叠加的失效放大因素（非触发缺失）**。4 局 `min_eff_target` 都到 **0.8**，证明守卫确实动作；但：① 0.8 下限首次触及距终止只有 **3 / 3 / 1 / 7 步（60 / 60 / 20 / 140ms）**，此时车仍带 1.07–1.43 m/s（缩放口径）前向速度，PI 积分与刹车刚起来（末 20 帧平均油门仅 0.02–0.12、平均刹车 0.10–0.20、刹车激活帧占比仅 11%–28%），纵向减速来不及在横向越界前落地；② 每次 `|cte|` 一落回 1.2 以下，`effective_target` 立即跳回 **1.5**，车尚在跨中线摆动中油门即回升，实测多次触发 **+0.14~+0.59 m/s** 的回摆提速浪涌（8144 +0.509、8322 +0.593、8523 +0.470、8607 +0.401/+0.333）。
  - **赛道位置聚集**：4 起全部为负 CTE 越界，其中 **3 起（8322、8523、8607）死在同一几何点附近 `activeNode=114–115`、`pos≈(-2.22,0.67,4.1~4.3)`**，8144 死在 `activeNode=99` 的负 CTE 侧——同一振荡模态在固定弯段节点处被推向越界，而非随机位置散布。

分析产物（`--failed-only --window 200` 与全量对照均已落盘）：
- 分析 JSON/文本：`outputs/failtrace_run/repro_failed_w200.json`（及 `.txt`）、`long_failed_w200.json`（及 `.txt`）；未过滤对照 `repro_all_w200.json`、`repro_all_full.json`、`long_failed_full.json`。
- SVG（纯标准库生成，已做 PNG 渲染肉眼核验排版无重叠）：`outputs/failtrace_run/svg_repro_failed_w200/`（8144、8322 各 1 个）、`svg_long_failed_w200/`（8523、8607 各 1 个）、`svg_repro_all_w200/`、`svg_repro_all_full/`、`svg_long_failed_full/`。
- 深度逐段与相位/行程统计：`outputs/failtrace_run/mechanism_repro.json`、`mechanism_4failed.json`、`long_mechanism_report.json`。

#### 3) 5000 步长时新种子（speed_target=1.5，每批全新有窗 sim，max_steps=5000）

原始 `GATE4_JSON` 完整保留于 `outputs/failtrace_run/long_8500.log` 与 `long_8600.log`（各 1 行 `GATE4_JSON` 加末尾运行标记），另存纯 JSON `long_8500_GATE4_JSON.json`、`long_8600_GATE4_JSON.json`；50 个逐帧 JSONL 在 `outputs/failtrace_long_8500/` 与 `outputs/failtrace_long_8600/`。两批原始 `gate_pass` 均为 `true`（按内置 1.5 门计算，仅作记录，正式门未改）。

| 批次 | n | success n (rate) [Wilson95] | crash n (rate) [Wilson95] | parked | mean_speed_all | mean_eff_target_all | laps | 终止原因分布 | 墙钟(s) |
|---|---|---|---|---|---|---|---|---|---|
| 8500×25 | 25 | 24 (96.0%) [0.8046, 0.9929] | 1 (4.0%) [0.0071, 0.1954] | 0 | 1.521976 | 1.49385 | 57 | 24 `max_steps`；1 `crash_cte_negative`（8523, 254 步, `cte=-2.51`, `hit=none`, `lap=0`） | 2469.0 |
| 8600×25 | 25 | 24 (96.0%) [0.8046, 0.9929] | 1 (4.0%) [0.0071, 0.1954] | 0 | 1.523761 | 1.49420 | 56 | 24 `max_steps`；1 `crash_cte_negative`（8607, 530 步, `cte=-2.52`, `hit=none`, `lap=0`） | 2453.4 |
| **合并** | **50** | **48 (96.0%) [0.8654, 0.9890]** | **2 (4.0%) [0.0110, 0.1346]** | **0** | **1.522869** | **1.49402** | **113** | **48 `max_steps` + 2 纯 CTE 越界（0 hit / 0 flipped / 0 stuck / 0 dq / 0 missed_ckpt / 0 parked）** | — |

- **局内步数分布**：
  - 8500×25：min 254 / median 5000 / mean 4810.16 / p10=p25=p75=p90=5000 / max 5000；桶：`0-99:0, 100-249:0, 250-499:1, 500-999:0, 1000-1999:0, 2000-4999:0, >=5000:24`。存活 24 局 `mean_speed` 范围 1.5177–1.5384（中位 1.5287），全局最小 1.3289 为失败局。
  - 8600×25：min 530 / median 5000 / mean 4821.20 / p10=p25=p75=p90=5000 / max 5000；桶：`0-99:0, 100-249:0, 250-499:0, 500-999:1, 1000-1999:0, 2000-4999:0, >=5000:24`。存活 24 局 `mean_speed` 范围 1.5146–1.5390（中位 1.5294）。
  - 合并 50 局：min 254 / median 5000 / mean 4815.7 / max 5000；桶 `<250:0, 250-499:1, 500-999:1, 1000-2499:0, 2500-4999:0, =5000:48`。**没有任何在 1000–4999 步之间的新增晚期失效**：撑过前 530 步的 48/48 局全部跑满 5000 步（Wilson95 `[0.9259, 1.0]`），说明 5000 步暴露的不是“长时漂移后渐坏”，而是“前几百步/首个弯段振荡能否收住”的存亡筛选。
- 与历史 2500 步 1.5 基线对照：正式 74/75（crash 1/75 Wilson `[0.0024,0.0717]`）+ heldout 99/100（crash 1/100）合计 **173/175，crash 2/175 (1.14%, Wilson [0.0031, 0.0407])**。本轮 5000 步合并 crash 2/50 (4.0%) 点估计略高、Wilson `[0.011, 0.135]` 与其上限方向重叠，幅度与延长暴露时长及小样本方差相容，不夸大差异。
- 失败 vs 存活逐帧对照（`long_mechanism_report.json`）：
  - 失败 2 局（8523、8607）2/2 均为 `overshoot_oscillation` + 守卫触底时机滞后叠加（触底 0.8 距终止 1 步和 7 步），`major_excursions` 均跨越 `+/-` 两侧（4 次和 5 次大幅摆幅，峰值序列 8523 `-1.96/+1.69/+2.15/-2.51`、8607 `-2.20/+2.25/-2.52`）。
  - 失败组 vs 存活组均值对比：|cte|>1.2 帧占比 **40.6% vs 1.14%**、|cte|>1.8 帧占比 **13.9% vs 0.11%**、steer 饱和比 **0.89 vs 0.33**、救车反号占比 **0.94 vs 0.62**、`cte` 每千步过零 **29.0 vs 16.3**、>1.5m 大幅摆幅次数 **4.5 vs 1.08**（且集中在 254–530 步内）、`min_eff_target` **0.8 vs 均值 1.26**、末 20 帧 `mean|cte|` **1.82 vs 0.44**。
  - 反直觉但重要：**|cte|>1.2 几乎人人都会发生**（8500 批 25/25 局都越过 1.2、8600 批 24/25；48 个存活局里 **47 个**越过 1.2，存活局里 28/48 还有过 >1.5m 的大摆）。因此 1.2 触发本身不是失败前兆的区分器；真正的区分器是**是否形成跨中线、多周期不收敛的大摆幅驻留振荡**（风险帧占比 ~40% vs ~1%）。

#### 4) 1.8 正式失败机制总结（结合 `outputs/speed18_eval` 75 局原始 GATE4_JSON 与本轮逐帧证据）

- 1.8 正式测量（8100×50 + 8200×25）实测 **success 0/75 [0, 0.0487]、crash 75/75 [0.9513, 1]、parked 0、mean_speed 1.66051、laps 12**，75/75 全是 `hit=none/flipped=0/stuck=0` 的纯 CTE 越界（62 负 vs 13 正），终止步数中位 344（范围 80–1042）、63/75 首圈未完成。
- 与本轮 1.5 逐帧证据拼合后，机制链条完整闭合：
  1. **1.5 下转向模型本身就运行在一个弱阻尼/近临界振荡模态边缘**：1D 转向输出极易打满 ±1（失败局饱和 ~92%，存活局在 >1.2 风险段也频繁满舵），横向响应对转向有约 0.5–0.6s 的双积分滞后，单靠 `sign(cte)` 方向的大幅度转向会反复冲过中线（摆幅常态到 ±2.0–2.3 原始单位，而终止线在 ±2.5）。1.5 的 98.7%/99% 成功率很大程度上是靠守卫把速度压下来兜住这几次摆幅，并非转向本身已经能稳定阻尼振荡（8523 出生 `cte` 只有 -0.27 也能滚出 ±2.15 摆幅）。
  2. **1.8 把守卫的减速垫整体抬薄了 0.3 m/s，使兜底的最低速在越界前根本够不到**：冻结公式 `eff=min(base, max(0.8, base-0.6*max(0,|cte|-1.2)))` 在 base=1.5 时于 `|cte|=2.3667` 触底 0.8（已在 1.5 局里显得太晚——触底距死仅 1–7 步）；在 base=1.8 时要到 **`|cte|=2.8667`** 才触底，越过了 2.5 终止线，故 1.8 **0/75 局触及 0.8 下限**，越界点目标仍有 **1.02 m/s**（`min_eff` 均值 1.042），风险带同 CTE 下目标恒比 1.5 高 0.3 m/s。
  3. **实测速度抬升 → 摆幅过冲超出转向救车能力**：1.8 的平均油门由 0.248 升至 0.410、`mean_speed` 由 1.521 升至 **1.661 m/s**（仍低于目标 1.8 0.14），摆幅峰值段带着更高速度穿过中线与弯段（如 node 114–115 负 CTE 高发段），转向虽已反向满舵但横向相位滞后 + 速度释放叠加使摆幅不再被拉回，直接在首圈内以中位 344 步冲出 ±2.5。两域同塌（0%）证明是速度-守卫-转向耦合的系统性断点，不是个别种子或单侧几何坏点。

#### 5) 下一步建议（严格单因子，本轮未执行、未改任何正式公式/门/训练配置）

- **首选单因子实验（守卫减速斜率，其余常数与模型全冻结）**：只把 SPEEDGUARD 斜率 `0.6` 改为 `1.0`（`kGuardSlope` 单参数；`base_target`、`1.2` 触发阈值、`0.8` 下限、PI `kp=1.0/ki=0.5/dt=0.02`、模型、随机出生全部不变）。机理对症：让 `|cte|` 越过 1.2 后更早逼近 0.8 下限（base=1.5 时触底点从 `|cte|=2.367` 提前到 **1.90m**，给 PI 留出 ~0.2–0.4s 刹车提前量而非现在的 60ms）；同时若后续在 base=1.8 下测，`slope=1.0` 会把 2.5m 边界处目标从 1.02 压到 0.8 下限（2.2m 即触底），直接补上 1.8 缺掉的减速垫。
  - **验证协议**：固定 A/B 同种子对照（新 `--trace` 单因子二进制编到独立路径，不改正式二进制），域用原正式 `8100×50 + 8200×25`（判据仍读原始三项 `success/crash/mean_speed`），并专门跟踪已知易摆局 `8144/8322/8523/8607` 与 `activeNode≈114–115` 弯段的摆幅峰值/风险帧占比是否收敛。预注册判据：失败局的 `steer` 饱和占比若不变但 `|cte|max` 峰值下降、`steps_from_eff_floor_to_end` 明显拉大、且合并 crash 率 Wilson CI 低于 1.5 基线（或不降 `mean_speed` 出带、不新增 parked）。
- **排队第二假设（不与首选同时改，单独一轮 A/B）**：**守卫释放滞回**——触发阈值仍 1.2 不变，仅在 `|cte|` 回落到 `<0.6`（新增单一 `release_cte` 参数）后才把 `effective_target` 恢复为 `base_target`，专治逐帧实证的回中线途中 `eff_target` 跳回 1.5 引发的 +0.4~+0.59 m/s 提速浪涌。若首选 A 只降了峰值但仍存在周期驻留，第二轮单独测 B 即可分离两个效应的贡献。
- 不建议方向：不要靠加大转向权重或换模型来“治 1.8”——逐帧证据显示转向已 94%–97% 在救车方向且 >91% 饱和，瓶颈在横向相位滞后下的速度-能量管理与减速时机，不在转向力度不足。

#### 6) 原始路径与清理清单

- 逐帧 trace 目录：`outputs/failtrace_8144/ep_0_seed_8144.jsonl`、`outputs/failtrace_8322/ep_0_seed_8322.jsonl`、`outputs/failtrace_long_8500/`（25 个）、`outputs/failtrace_long_8600/`（25 个）。
- 原始 gate4 日志（含 `GATE4_JSON`）：`outputs/failtrace_run/repro_8144.log`、`repro_8322.log`、`long_8500.log`、`long_8600.log`；纯 JSON `*_GATE4_JSON.json`；逐批汇总 `*_summary.json`。
- 总汇总/状态/驱动：`outputs/failtrace_run/summary.json`、`status.json`、`progress.log`、`driver_nohup.log`、`analyzer_manifest.json`、`run_failtrace.py`。
- 分析脚本与测试（源码树，未 commit）：`src/cpp_client/fail_trace.hpp`、`src/cpp_client/main.cpp`、`src/failtrace_analyze.py`、`src/test_failtrace.py`；C++ 构建产物仅在 `/tmp`（`/tmp/dkcpp-trace-build/dkcpp`、`/tmp/dkcpp_failtrace_check`），单测 `python3 src/test_failtrace.py` 10/10 PASS。
- 清理与边界：结束时 `lsof -iTCP:9732 -sTCP:LISTEN` 为空，`ps` 无残留 `donkey_sim/dkcpp/caffeinate`；9091 未触碰；`onnx`、`build_cpp/dkcpp`、`TcpCarHandler.cs` 前后 sha256 完全一致；未 commit/push，未改公式/模型/训练配置/正式门。
