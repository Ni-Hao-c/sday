# sday 实现计划书（v1.2 · 工程落地版）

> **项目代号**：`sday`（基于当前工程 `/Users/admin/Documents/S&box Projects/newgame` 演进）  
> **工程形态**：独立 `Type = "game"`，底座代码自持（复用并按需复制维护 `Code/SandboxPort/`，不继承 `facepunch.sandbox`）  
> **编制日期**：2026-12-08

---

## 1. 已锁定决策与本期范围

| 编号 | 决策项 | 锁定结论 |
|---|---|---|
| D1 | 工程形态 | 独立 `Type = "game"`；需要 Sandbox 能力时直接复制移植到 `Code/SandboxPort/`，无父包耦合 |
| D2 | 内容源节奏 | **本期**使用项目内已有资产（11 把武器、玩家、僵尸/科学家/Rollermine/CombatNpc、内置场景）跑通全部机制；**HL2 挂载资产延后接入**，通过数据目录保证零代码改动接入 |
| D3 | 建造/路障裁减 | **本期不实现路障与 Physgun 冻结规则**，仅在目录与导演/守卫层预留二期扩展点 |
| D4 | 守卫形态 | `GuardNpc : BaseNpc`，前期驻留、后期喘息期沿路径点漫游 |
| D5 | 导演节奏 | L4D2 三态循环（蓄压 `Buildup` → 爆发 `Peak` → 喘息 `Relax`），推进至终局波 `Finale` |
| D6 | 胜负条件 | **胜利**：存活通过终局波 `Finale`；**失败（双败线）**：`GuardNpc` 死亡 **或** 所有已参战玩家同时处于死亡状态（全灭） |
| D7 | 强度与内容解耦 | NPC 使用原生战斗数值，目录只记录校准场标定的 `ThreatEquivalent`（基准僵尸 = 1.0）；导演仅按「角色槽位 × 当量预算」生成 |
| D8 | 角色槽位 | `Melee`（近身）/ `Ranged`（远程驻留）/ `Air`（空中）三分法 + 正交 `IsTank` 标记 |
| D9 | 经济节奏 | 击杀按当量获资源；喘息期开放商店购买武器、弹药与守卫修复；战斗期锁定商店仅展示余额 |
| D10 | 联机规模 | 1–4 人（默认 2–4 人小队调参），全 Host 权威 + `[Sync(SyncFlags.FromHost)]` / RPC |

---

## 2. 现有资产盘点与演进映射

当前 `newgame` 已具备完整可玩的射击与 HUD 底座，可直接承接大部分底层工作：

| 现有模块 | 路径 | 本期处理策略 |
|---|---|---|
| 玩家控制 / 视角 / 死亡布娃娃 / 血迹 | `Code/SandboxPort/Player/` | **直接复用**，微调死亡重生与全灭通知回调 |
| 11 把武器 + 背包槽位 1–5 + 击杀播报 | `Code/SandboxPort/Weapons/`、`Assets/weapons/` | **直接复用**，开局仅发基础武器，其余迁入喘息期商店 |
| 现有僵尸（96 骨 AnimGraph + 爆头 + 布娃娃） | `Code/Npcs/ZombieNpc.cs` | **保留升级**，作为 `Melee` 槽位 `ThreatEquivalent = 1.0` 基准单位 |
| 已移植 NPC（`Scientist` / `Roller` / `CombatNpc`） | `Code/SandboxPort/Npcs/`、`Assets/entities/sents/npc/` | **直接复用**为首期测试池（守卫原型、突进近身、远程位） |
| 静态防御核心 | `Code/World/DefenseCore.cs` | **替换为** `GuardNpc : BaseNpc` |
| 固定 5 波管理器 + 静态配置 | `Code/Core/DefenseGameManager.cs`、`WaveConfig.cs` | **重构为** `MatchSystem` + `DirectorSystem` + `ContentCatalog` |
| 炮塔放置逻辑 | `Code/World/DefenseTurret.cs` | **暂保留或降级为可选道具**（本期主循环聚焦武器 + 守卫续航） |
| 战术 HUD | `Code/UI/DefenseHud.razor(.scss)` | **迭代升级**为导演态指示、守卫血条、队友存活与喘息期商店 UI |

---

## 3. 总体架构与目录规划

### 3.1 三条单向数据流原则

```
                  ┌─────────────────────────────┐
                  │   ContentCatalog (唯一内容源)  │
                  │  NpcEntry / Weapon / Map    │
                  └──────┬──────────────┬───────┘
                         │ 查条目与当量    │ 查价格与武器
                         ▼              ▼
┌──────────────┐   ┌───────────┐   ┌──────────────┐
│ GuardNpc     │◄──┤ Director  │   │ Economy &    │
│ (核心目标)    │   │ (唯一刷怪) │   │ Shop (喘息期) │
└──────┬───────┘   └─────┬─────┘   └──────┬───────┘
       │ 血量/位置         │ 注入 HordeAgent │ 购买/修复
       ▼                 ▼                ▼
┌─────────────────────────────────────────────────┐
│           MatchSystem (唯一胜负/重生权威)          │
│   败线1: Guard死亡 | 败线2: 全队同时死亡 | 胜线: 终局存活 │
└────────────────────────┬────────────────────────┘
                         ▼ 只读同步状态
                  ┌─────────────┐
                  │  SdayHud /  │
                  │  ShopPanel  │
                  └─────────────┘
```

### 3.2 新增代码目录结构（`Code/Sday/`）

保持 `Code/SandboxPort/` 干净独立，所有 `sday` 业务代码统一放在 `Code/Sday/` 下：

```text
Code/Sday/
├── Catalog/
│   ├── NpcEntry.cs              # NPC 目录行（Role / IsTank / ThreatEquivalent / Source）
│   ├── WeaponEntry.cs           # 武器与补给目录行（Price / AmmoPrice / IsStarter）
│   ├── MapEntry.cs              # 地图锚点、守卫路径点、远程固定位
│   └── ContentCatalog.cs        # 唯一内容注册表（支持 JSON 校准当量加载）
├── Match/
│   ├── MatchState.cs            # Lobby / Running / Victory / Defeat + EndReason
│   └── MatchSystem.cs           # Host 权威：双败线判定、延迟重生、局内生命周期
├── Guard/
│   ├── GuardNpc.cs              # BaseNpc 子类：血量/受击/不逃跑/修复接口
│   ├── GuardHoldSchedule.cs     # 驻留调度（首期）
│   └── GuardRoamSchedule.cs     # 漫游调度（喘息期沿路径点巡游）
├── Director/
│   ├── DirectorState.cs         # Buildup / Peak / Relax / Finale
│   ├── DirectorConfig.cs        # 强度衰减、阈值、预算系数、环带半径、终局参数
│   ├── DirectorSystem.cs        # 强度模型 + 三态推进 + 终局波 + 预算抽怪
│   └── SpawnPlacement.cs        # NavMesh 避视线环带 / 远程视线位 / 空中点位采样
├── Npcs/
│   ├── HordeAgent.cs            # 统一附着组件：阵营收编、跨墙趋向守卫、击杀归属、离区回收
│   └── FlyingDroneNpc.cs        # 首期空中验证位（基于引擎 FlyingLayer，后续无缝换 Manhack）
├── Economy/
│   ├── EconomySystem.cs         # 击杀分账（击杀 70% + 团队 30%）、余额同步
│   └── ShopService.cs           # 喘息期购买武器/弹药/修复守卫（Host RPC 校验）
├── Calibration/
│   └── CalibrationRunner.cs     # 控制台自动校准场（测生存时长 × 输出伤害 → 导出 JSON）
└── UI/
    ├── SdayHud.razor(.scss)     # 导演态、终局进度、守卫血条、队友状态、结算卡片
    └── ShopPanel.razor(.scss)   # 喘息期按 [B] 打开的武器/补给/修复商店
```

---

## 4. 核心子系统设计

### 4.1 内容数据目录（`ContentCatalog`）

- **首期内置 NPC 池**（用于验证全部 3 类槽位 + Tank 标记，待 HL2 接入时替换为挂载路径）：
  1. `sday.zombie_base`：`Melee`，基准当量 `1.0`（现有 `ZombieNpc`）
  2. `sday.zombie_runner` / `sday.rollermine`：`Melee`，高移速突进单位
  3. `sday.ranged_gunner`：`Ranged`，基于 `combat_npc.prefab`（固定点位远程压制）
  4. `sday.air_drone`：`Air`，基于引擎 `FlyingLayer` 的轻型空中单位（验证无视地形直扑守卫）
  5. `sday.zombie_tank`：`Melee + IsTank = true`，高血量高伤精英（仅爆发态/终局波按独立 Tank 预算抽取）
- **首期武器池（复用现有 11 把武器）**：
  - 开局自带：`Fists`、`Crowbar`、`Colt1911`（保证零资源可战）；
  - 喘息期商店阶梯定价：`USP` → `Revolver` → `MP5` → `Shotgun` → `M4A1` → `Sniper` → `Grenade` → `RPG`；
  - 通用服务：`补满全部弹药`、`修复守卫 (+25% HP)`。

### 4.2 守卫 NPC（`GuardNpc : BaseNpc`）

- 继承 `Sandbox.Npcs.BaseNpc`，复用内置 `IDamageable`（`Health` / `MaxHealth` / `OnDamaged` / `OnDeath`）与 `NavigationLayer`。
- **关键坑点规避**：
  - 显式设置 `Faction = "sday_guard"` 并覆写 `SetupRelationships()`，禁止继承 `Citizen` 默认的 `Fearful`（避免见僵尸逃跑）。
  - 暴露 Host 权威方法 `Repair(float amount)` 与 `CommandMoveTo(Vector3 waypoint)`。
  - 首期默认使用 `scientist.prefab` 视觉模型骨架（后续换 HL2 市民只改目录配置）。

### 4.3 敌怪统一驱动（`HordeAgent`）

针对实核中发现的两个隐患（**视线外刷怪原地发呆**、**多来源挂载 NPC 阵营互殴**），导演每次刷怪后自动为目标挂载 `HordeAgent`：

1. **阵营统一**：强制收编 `Faction = "sday_horde"`，显式设置对 `"sday_guard"` 与 `Factions.Player` 为 `Disposition.Hostile`，杜绝不同来源 NPC 自相残杀。
2. **持续趋向目标（无视初始视线遮挡）**：
   - 每 `0.5s` 按「守卫距离 + 玩家威胁/距离 × 可调权重」选出当前主目标；
   - 若原生 `BaseNpc` 当前没有可见敌人，主动下发向目标点移动指令或持续注入定向刺激，确保环带背面刷出的僵尸持续向守卫推进。
3. **离区回收**：当守卫漫游离开旧区域超过阈值距离，自动销毁脱节且无视线的 `Ranged` 驻留单位，释放导演人口与预算。
4. **经济与强度回调**：绑定 `OnDied` / `OnDamaged`，向 `EconomySystem` 与 `DirectorSystem` 汇报击杀与伤害事件。

### 4.4 AI 导演系统（`DirectorSystem`）

- **状态流转**：
  ```
  Buildup（蓄压，低密度试探）
     │ Intensity >= PeakThreshold 或达到最大蓄压时长
     ▼
  Peak（爆发，一次性高预算尸潮；达门槛后开启 Tank 抽取）
     │ 本轮爆发预算投完且场内剩余威胁低于阈值（或超时）
     ▼
  Relax（喘息，停止刷怪；开放商店；守卫开始向下一路径点转移）
     │ 喘息倒计时结束（时长随循环轮次递减）
     ├─ 未达目标循环次数（默认 3 轮） ──► 回到 Buildup
     └─ 已达目标循环次数 ──────────────► Finale（终局波）
                                            │ 撑过终局多段高压并清空关键威胁
                                            ▼
                                         Victory
  ```
- **强度模型 `Intensity ∈ [0, 1]`**：
  - 上升因子：`+ 击杀当量速率 × kKill + 玩家总掉血速率 × kPlayerDmg + 守卫掉血占比 × kGuardDmg`；
  - 衰减因子：无新增压力时按 `DecayPerSecond` 自然回落；
  - 全部参数收敛于单一 `DirectorConfig` 对象，方便平衡期集中调参。
- **放置算法（`SpawnPlacement`）**：
  - `Melee`：以守卫为中心在 `[MeleeMinRadius, MeleeMaxRadius]` 环带采样 NavMesh，过滤掉处于任意存活玩家视野锥内且无遮挡的点；若采样全部在视野内则降级取最远可用点；
  - `Ranged`：优先取 `MapEntry.RangedPerches` 中与守卫存在视线且离玩家 > 安全距离的点位，避免贴脸凭空刷怪；
  - `Air`：以守卫为中心高空环带直接生成，不依赖 NavMesh。
- **性能硬上限**：配置 `MaxAliveEnemies`（默认 32）与 `MaxAliveThreat` 上限，防止高压波次帧率崩盘。

### 4.5 对局规则与双败线（`MatchSystem`）

- **玩家重生机制**：
  - 玩家死亡后进入 `RespawnDelay`（默认 `12s`，`Finale` 阶段可微调为 `15s`）倒计时；
  - 倒计时归零且对局仍为 `Running` 时，在守卫附近安全 NavMesh 点（或出生锚点）复活，保留已购武器（弹药补至保底值）。
- **双败线实时裁决（Host 权威）**：
  1. **败线 1（守卫死亡）**：`GuardNpc.Health <= 0` → 立即结束对局，`EndReason = GuardDied`；
  2. **败线 2（全队同时阵亡）**：每次有玩家死亡时，统计当前已参战玩家中存活人数 `aliveCount`；若 `totalPlayers > 0 && aliveCount == 0` → **不等重生倒计时**，立即结束对局，`EndReason = TeamWiped`。
- **胜利裁决**：`DirectorSystem` 完成 `Finale` 终局倒计时并清完终局 Tank/残余威胁（且守卫存活、至少 1 名玩家存活）→ `EndReason = FinaleSurvived`。

### 4.6 经济与喘息期商店（`EconomySystem` / `ShopService`）

- **收入**：击杀敌怪产出 `BaseReward × entry.ThreatEquivalent`（击杀者得 70%，全体存活队友均分 30%，单人局合并为 100%）。
- **支出（仅 `DirectorState == Relax` 开放购买）**：
  - 购买武器：通过 `[Rpc.Host]` 校验余额、喘息态、是否已拥有，成功后调用 `PlayerInventory.Pickup(..., autoEquip: true)`；
  - 购买弹药：补满当前已拥有武器对应弹种的备弹；
  - 修复守卫：为 `GuardNpc` 回复固定比例血量（每轮喘息可设修复次数或递增价格防无脑奶满）。
- **战斗态表现**：商店入口锁定显示「喘息期开放」，HUD 持续可见当前资源余额与下一次喘息预期。

### 4.7 威胁当量校准场（`CalibrationRunner`）

- 独立轻量测试场景 `Assets/scenes/sday_calibration.scene`（封闭平地 + NavMesh）+ 控制台命令：
  - `sday_calibrate <ident>`：自动生成目标 NPC，测量两项指标：
    1. **生存时间 `T_survive`**：以固定参考 DPS（如 `100 DPS` 均匀施伤）直至死亡的耗时；
    2. **输出能力 `D_out`**：对固定无还手标靶在规定窗口（如 `10s`）内造成的实际伤害；
  - 以 `sday.zombie_base` 的 `T_survive × D_out` 为基准 `1.0`，计算比值作为 `ThreatEquivalent`，导出至 `Assets/data/sday_calibration.json` 供 `ContentCatalog` 读取。

---

## 5. 分阶段实施路线与验收标准

总预估 **4.5–5.5 个专注开发日**，每个里程碑均可独立在 Play Mode 实测验收：

| 阶段 | 交付内容 | 验收标准（Play Mode 实测） | 预估 |
|---|---|---|---|
| **M1 骨架与双败线** | `Code/Sday/` 骨架、`ContentCatalog`、`GuardNpc` 驻留版、`MatchSystem` 双败线与延迟重生、`HordeAgent` 阵营/趋向驱动 | 1. 僵尸主动追击并伤害 `GuardNpc`，守卫不逃跑<br>2. 守卫死亡立刻判负<br>3. 玩家全灭立刻判负；有队友存活时阵亡者可延迟重生 | 1 天 |
| **M2 三态导演与终局** | `DirectorSystem`（强度模型 + 蓄压/爆发/喘息 + 终局波）、`SpawnPlacement` 三槽位放置、首期 5 类 NPC 池（含 `FlyingDroneNpc` 与 Tank）、`SdayHud` 升级 | 1. 完整跑通 `蓄压 → 爆发 → 喘息 → ... → 终局波 → 胜利`<br>2. 视线外刷怪稳定奔向守卫，无原地发呆<br>3. 远程/空中/Tank 按槽位规则生成 | 1.5–2 天 |
| **M3 经济商店与校准场** | 开局初始配枪、`EconomySystem`、`ShopService`、`ShopPanel`（`[B]` 键）、`CalibrationRunner` 控制台自动校准与 JSON 导出 | 1. 仅喘息期可购武器/弹药/修守卫，战斗期锁定<br>2. 购买后武器直接进手，经济循环影响胜负<br>3. 运行 `sday_calibrate_all` 生成稳定当量 JSON | 1–1.5 天 |
| **M4 守卫漫游与平衡** | `GuardRoamSchedule`（喘息期沿路径点转移）、旧区远程怪回收、目标权重与强度曲线调优、多人联机同步检查 | 1. 喘息期守卫自动转移阵地，尸潮随行换线<br>2. 10–15 分钟单局节奏无死区，性能稳态达标 | 1 天 |

---

## 6. 风险与二期扩展预留

### 6.1 已知风险与应对

| 风险 | 等级 | 应对策略 |
|---|---|---|
| 现有 `2333.scene` 空间偏小，不利于守卫多点漫游与避视线刷怪 | 中 | M1/M2 先在 `2333.scene` 跑通机制；M4 漫游前扩建测试地图或准备带 3–4 个据点路径点的专用测试场景 |
| 同屏高数量 NPC 导致物理/AnimGraph 开销飙升 | 中 | `DirectorConfig` 设 `MaxAliveEnemies` 硬上限；超出预算时合并为更少但更高当量的单位 |
| 多人同步边界（主机切换、客户端延迟加入全灭判定） | 中 | 仅统计 `Active && HasSpawned` 玩家参与全灭判定；多人联机实测待 M4 专项验证（当前 **Unverified**） |

### 6.2 二期平滑接入预留（无需重构本期代码）

1. **HL2 挂载接入**：
   - 本机安装 HL2 后，在 `newgame.sbproj` 添加 `"Mounts": ["hl2"]`，按需从 Sandbox 移植 `MountPrefabSpawner` 装载逻辑至 `ContentCatalog`；
   - 将 HL2 僵尸/快速僵尸/蚁狮/炮塔/Manhack/蚁狮守卫/HL2 武器/HL2 地图以数据行写入目录并跑一次 `sday_calibrate_all` 即可上线。
2. **路障与 Physgun 接入**：
   - `GuardNpc` 已提供实时位置与半径查询接口；二期只需新增 `BuildingSystem`（以守卫为圆心的动态授权半径 + 路障耐久组件）和从 Sandbox 移植 `Physgun`，并在 `HordeAgent` 阻挡回调中挂接拆障行为即可，不影响导演、目录与经济核心。
