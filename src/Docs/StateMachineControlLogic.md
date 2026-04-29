# 状态机控制逻辑说明

本文档基于 `Awing.EnvironmentControl.Domain` 的当前实现，说明环控系统如何完成以下三件事：

1. 基于环境输入和历史状态做一次状态机决策
2. 把决策展开成未来多个周期的设备命令时间轴
3. 通过“双线程重规划 + 高频派发”的运行模型，实现平滑且精确的实时控制

---

## 1. 系统整体结构

从代码结构上看，系统可以分成四层：

1. 输入与运行层
2. 决策层
3. 规划与合并层
4. 执行调度层

对应的核心类如下：

- `EnvironmentControlRunner`
  运行宿主，负责后台线程、Tick 调度和命令派发
- `EnvironmentControlService`
  单次控制主入口，串起“解析 -> 决策 -> 规划 -> 合并 -> 回写状态”
- `StateMachineDecisionEngine`
  状态机决策入口，负责回答“这一次最终应该执行什么模式/档位/风量”
- `CyclePlanner`
  把本轮决策展开成未来多个周期的候选计划
- `PlanMergeService`
  把旧计划与新候选计划合并成新的已发布计划
- `ControlCommandScheduler`
  把已发布周期压平成命令时间轴，并按真实时间派发到点命令

### 1.1 结构图

```mermaid
flowchart LR
    A[InputSource<br/>实时采集/模拟输入] --> B[EnvironmentControlRunner]

    subgraph Runtime["运行层"]
        B --> C[Tick Thread]
        B --> D[Dispatch Thread]
    end

    subgraph Decision["单次控制链路"]
        C --> E[EnvironmentControlService]
        E --> F[ContextResolver]
        E --> G[StateMachineDecisionEngine]
        G --> G1[DesiredModeResolver]
        G --> G2[AirVolumePipeline]
        G --> G3[SelectionResolver]
        G --> G4[ExecutionTargetResolver]
        G --> G5[VentilationStateMachine]
        E --> H[CyclePlanner]
        E --> I[PlanMergeService]
        E --> J[BuildRuntimeState]
    end

    subgraph Execution["执行层"]
        I --> K[Published Cycles]
        K --> L[ControlCommandScheduler]
        D --> L
        L --> M[Due Commands]
        M --> N[风窗/定频风机/变频风机]
    end
```

这张图里有一个关键边界：

- `StateMachineDecisionEngine` 负责算目标
- `CyclePlanner` 负责把目标变成周期和命令
- `PlanMergeService` 负责决定“旧计划哪些还能动、哪些不能动”
- `ControlCommandScheduler` 负责按真实时钟精确派发

也就是说，状态机本身并不直接“驱动设备”，而是先生成一条可执行时间轴，再由调度层按时间执行。

---

## 2. 单次 Tick 的控制主链路

单次控制入口是 `EnvironmentControlService.Tick`。

执行顺序如下：

1. `ToPlanningState`
2. `ToPlan`
3. `Compose`
4. `ContextResolver.Resolve`
5. `StateMachineDecisionEngine.Decide`
6. `CyclePlanner.BuildCandidatePlan`
7. `PlanMergeService.Merge`
8. `ResolveCurrentCycle`
9. `BuildRuntimeState`

### 2.1 单次 Tick 时序图

```mermaid
sequenceDiagram
    participant R as Runner.TickThread
    participant S as EnvironmentControlService
    participant C as ContextResolver
    participant D as StateMachineDecisionEngine
    participant P as CyclePlanner
    participant M as PlanMergeService
    participant Q as Scheduler

    R->>S: Tick(configuration, input, state, options)
    S->>C: Resolve(...)
    C-->>S: ResolvedVentilationContext
    S->>D: Decide(...)
    D-->>S: VentilationDecision
    S->>P: BuildCandidatePlan(...)
    P-->>S: CandidatePlan
    S->>M: Merge(currentPlan, candidatePlan, now, freezeLeadTime)
    M-->>S: PublishedPlan
    S-->>R: TickResult + StateAfter + PlannedCycles
    R->>Q: Initialize / UpdatePlan
```

这条链路中最重要的是两个输出：

- `VentilationDecision`
  表示业务层面此刻希望如何通风
- `PublishedPlan`
  表示经过冻结窗口和周期内调整后的“最终发布时间轴”

---

## 3. 状态机决策层如何工作

`StateMachineDecisionEngine.Decide` 把一次决策拆成五段：

1. 期望模式识别
2. 风量链路计算
3. 执行收敛
4. 执行目标映射
5. 状态机解释

### 3.1 输入对象

状态机决策依赖四类输入：

- `EnvironmentControlConfiguration`
  静态配置，包含曲线、档位、设备组和限制参数
- `EnvironmentControlInput`
  当前时刻的环境观测与控制允许条件
- `VentilationControlState`
  上一拍留下的控制记忆
- `ResolvedVentilationContext`
  本轮根据配置和输入解析出的阈值、曲线值和修正参数

可以把它们理解为：

- `Input`：当前看到了什么
- `State`：上一拍已经做到哪里了
- `Context`：把配置翻译成这一拍能直接用的参数

### 3.2 决策内部结构图

```mermaid
flowchart TD
    A[Configuration + Input + CurrentState + Context]
        --> B[DesiredModeResolver]
    B --> C[AirVolumePipeline]
    C --> D[ExecutionTargetResolver<br/>requested target]
    D --> E[SelectionResolver<br/>模式/档位渐进收敛]
    E --> F[ExecutionTargetResolver<br/>final target]
    F --> G[ResolveExecutionPhase]
    G --> H[VentilationStateMachine.Evaluate]
    H --> I[VentilationDecision]
```

### 3.3 各阶段职责

#### 3.3.1 期望模式识别

由 `StateMachineDesiredModeResolver` 完成，先回答纯业务问题：

- 当前是否应进入 `LongitudinalVentilation`
- 若不进入纵向，是否保持 `MiniVentilation`
- 否则进入 `TransitionalVentilation`

这里算出的只是 `DesiredMode`，不是本拍一定立即执行到的模式。

#### 3.3.2 风量链路计算

由 `StateMachineAirVolumePipeline` 完成，通常分三层：

1. 基础风量
2. 修正后风量
3. 约束后的有效需求风量

其中会考虑：

- 最小通风基准
- 过渡风量插值
- 纵向档位目标风量
- CO2 / NH3 修正
- 除湿修正
- 升降风延时
- 最大/最小变化量限制

#### 3.3.3 执行收敛

由 `StateMachineSelectionResolver` 完成。

它负责把“业务想去哪里”收敛成“这一拍先落到哪里”，主要处理：

- 同模式内的逐档逼近
- 跨模式时的渐进切换
- 趋势状态更新
- 跨模式切换记忆更新

#### 3.3.4 执行目标映射

由 `StateMachineExecutionTargetResolver` 完成，把“模式 + 档位 + 风量”映射成设备侧参数：

- `CycleTimeSeconds`
- `FanOpenDurationSeconds`
- `VariableFanFrequency`
- `AlternateRunCount`
- `AirInletOpeningPercent`
- `AirInletTargets`
- `PlannedAirVolume`

#### 3.3.5 状态机解释

由 `VentilationStateMachine.Evaluate` 完成。

这一步不再改写决策，而是解释：

- 命中了哪个状态节点
- 当前是同模式收敛还是跨模式逼近
- 为什么最终落在这个模式和档位

因此，这里的 `VentilationStateMachine` 更像“渐进切换解释器”，而不是把所有业务规则都塞进去的大状态机。

---

## 4. 渐进切换而不是瞬时跳变

`IncrementalModeTransitionRule` 决定跨模式时“一步怎么走”。

核心思想是避免大跨度跳变，典型规则如下：

- `MiniVentilation -> TransitionalVentilation`
  可以进入过渡一档
- `TransitionalVentilation -> LongitudinalVentilation`
  先逐步推到过渡高档，再切到纵向首档
- `LongitudinalVentilation -> TransitionalVentilation`
  先逐步退出纵向，再回落到过渡高档
- `TransitionalVentilation -> MiniVentilation`
  先逐步退到过渡低档，再切回最小通风
- `MiniVentilation -> LongitudinalVentilation`
  不允许一步直达，必须经过过渡

### 4.1 模式切换图

```mermaid
flowchart TD
    A[Bootstrap] --> B[Mini]
    A --> C[Transitional]
    A --> D[Longitudinal]

    B --> B1[Adjust In Mini]
    C --> C1[Adjust In Transitional]
    D --> D1[Adjust In Longitudinal]

    B --> C2[Step To Transitional]
    C --> B2[Step To Mini]
    C --> D2[Raise Then To Longitudinal]
    D --> C3[Fall Back To Transitional]

    B --> E[Mini To Longitudinal Via Transitional]
    D --> F[Longitudinal To Mini Via Transitional]
```

这种设计的价值是：

- 减少设备动作冲击
- 让风量变化更平滑
- 使运行状态可解释、可追踪

---

## 5. 规划层如何把决策变成时间轴

`CyclePlanner.BuildCandidatePlan` 只做一件事：

把本轮 `VentilationDecision.ExecutionTarget` 向后平铺成 `N` 个未来周期。

当前实现里，`N` 由 `EnvironmentControlPlannerOptions.PlanningCycleCount` 控制，默认来自 `EnvironmentControlRunnerOptions`，通常为 `5`。

### 5.1 候选周期生成图

```mermaid
flowchart LR
    A[VentilationDecision.ExecutionTarget]
        --> B[CyclePlanner]
    B --> C[Cycle1]
    B --> D[Cycle2]
    B --> E[Cycle3]
    B --> F[Cycle4]
    B --> G[Cycle5]

    C --> H[ControlCommands]
    D --> H
    E --> H
    F --> H
    G --> H
```

### 5.2 周期内命令编排原则

`CyclePlanner.BuildCommands` 体现的是执行层时序，而不是业务判断。

关键规则：

- 增风时，小窗先动，风机后动
- 减风时，风机先动，小窗后动
- 变频风机仅在目标频率发生变化时出命令
- 固定风机根据运行模式生成常开、循环或交替命令

### 5.3 单周期命令时序图

```mermaid
sequenceDiagram
    participant T as CycleStart
    participant A as AirInlet
    participant V as VariableFan
    participant F as FixedFan

    alt 增风
        T->>A: t0 设置开度
        T->>V: t0 + AirInletLeadTime 调频
        T->>F: t0 + AirInletLeadTime 开机
    else 减风
        T->>V: t0 调频/降频
        T->>F: t0 关机或缩短开机时长
        T->>A: t0 + AirInletLeadTime 调小开度
    end
```

这意味着系统不是只算一个“目标值”，而是把目标拆成有先后关系的设备动作。

---

## 6. 计划合并层如何平滑重规划

`PlanMergeService.Merge` 负责把：

- 上一版已发布计划
- 本轮新生成的候选计划

合并成一版新的 `PublishedPlan`。

它做三件事：

1. 保留当前活动周期
2. 保留冻结窗口内即将执行的未来周期
3. 用新候选计划替换冻结窗口之后的周期

### 6.1 合并图

```mermaid
flowchart LR
    A[Current Published Plan]
    B[Candidate Plan]

    A --> C[Active Cycle]
    A --> D[Frozen Future Cycles]
    B --> E[Replacement Cycles]

    C --> F[New Published Plan]
    D --> F
    E --> F
```

### 6.2 周期内调整

对当前活动周期，系统并不是完全不能动。

`AdjustActiveCycle` 在满足条件时会做“周期内调整”：

- 仅限非纵向模式
- 新旧周期模式相同
- 当前周期仍存在可改写的固定风机开关结构
- 当前开机时长大于 0
- 新旧 `PlannedAirVolume` 差值足够明显

调整策略：

- 需求升高且风机仍在运行
  延长当前开机时长
- 需求升高但风机已停
  缩短当前周期总时长，让下一周期更早开始
- 需求降低且风机仍在运行
  缩短当前开机时长

这一步特别重要，因为它让系统在不推翻整条已发布时间轴的前提下，仍然能对当前周期做有限度的快速修正。

### 6.3 决策约束到周期内调整的衔接

“周期内动态升降风”不是直接绕过状态机去改风机，而是分成两层完成：

1. 决策层先把理论需求风量收敛成“这一拍允许采用的目标风量”
2. 计划合并层再把这个目标风量翻译成“当前活动周期还能怎么改”

也就是说：

- `ApplyAirVolumeChangeConstraint` 负责升级延时、降级延时、最小变化量、最大变化量
- `AdjustActiveCycle` 负责把“允许后的目标风量”落成开机时长调整或周期时长调整

这里还有一个执行层前提：`AdjustActiveCycle` 只能改动仍处于 `Planned` 的受影响命令。  
如果当前活动周期对应的关机命令已经进入 `Dispatched / Executed`，则该周期只能保持原状，不能再改写关机时刻。

#### 6.3.1 结构图

```mermaid
flowchart TD
    A[EnvironmentControlInput]
    B[VentilationControlState]
    C[ResolvedVentilationContext]

    A --> D[StateMachineAirVolumePipeline]
    B --> D
    C --> D

    D --> E[Requested Base Air Volume]
    E --> F[Corrected Air Volume]
    F --> G[ApplyAirVolumeChangeConstraint]

    G --> G1[UpgradeDelayTime]
    G --> G2[DownGradeDelayTime]
    G --> G3[MinVariation]
    G --> G4[MaxVariation]

    G --> H[Effective Demand Air Volume]
    H --> I[StateMachineExecutionTargetResolver]
    I --> J[Candidate Cycle Plan]

    J --> K[PlanMergeService.Merge]
    K --> L{Active Cycle}
    L -->|No| M[Replace Future Cycles]
    L -->|Yes| N[AdjustActiveCycle]

    N --> N1{Demand Up}
    N --> N2{Demand Down}
    N --> N3{Fan Still Running}

    N1 -->|Yes and Running| O[Extend FanOpenDuration]
    N1 -->|Yes and Stopped| P[Shorten Current Cycle Time]
    N2 -->|Yes and Running| Q[Shorten FanOpenDuration]

    O --> R[RewriteFixedFanCommands]
    P --> S[Earlier Next Cycle Start]
    Q --> R

    R --> T[Published Plan]
    S --> T
    M --> T
```

#### 6.3.2 时序图

```mermaid
sequenceDiagram
    participant In as Poll Input
    participant Dec as Decision Engine
    participant Con as ApplyAirVolumeChangeConstraint
    participant Plan as CyclePlanner
    participant Merge as PlanMergeService
    participant Act as AdjustActiveCycle
    participant Pub as Published Plan

    In->>Dec: input plus previous state
    Dec->>Con: requested and corrected air volume
    Con->>Con: check upgrade and downgrade delay
    Con->>Con: check min and max variation
    Con-->>Dec: effective demand air volume

    Dec-->>Plan: execution target
    Plan-->>Merge: candidate plan

    Merge->>Merge: locate current active cycle
    alt no active cycle
        Merge-->>Pub: merge candidate plan directly
    else active cycle exists
        Merge->>Act: activeCycle plus candidateCycle plus now
        alt demand increases and fan is still running
            Act->>Act: extend fan open duration
            Act->>Act: rewrite turn-off commands
        else demand increases and fan has stopped
            Act->>Act: shorten current cycle time
        else demand decreases and fan is still running
            Act->>Act: shorten fan open duration
            Act->>Act: rewrite turn-off commands
        else other cases
            Act->>Act: keep active cycle unchanged
        end
        Act-->>Merge: adjusted active cycle
        Merge-->>Pub: published plan
    end
```

这两层的边界需要特别注意：

- 决策层回答“理论上这拍该去到多大风量”
- 约束层回答“这拍最多允许变化到哪里”
- 周期内调整层回答“在当前已发布周期里，具体能改哪一个时间参数”

再往下还有一条执行侧红线：  
被重新规划替换掉的只能是仍未派发的未来命令；已经 `Dispatched / Executed` 的逻辑命令，即使新计划时间戳不同，也不能再次进入待派发集合。

---

## 7. 多线程如何实现精确控制

这是当前实现里最容易被忽略、但最关键的一层。

`EnvironmentControlRunner` 启动后会创建两条后台线程：

- `Tick Thread`
  低频执行控制重算
- `Dispatch Thread`
  高频检查命令时间轴并派发到点命令

默认参数位于 `EnvironmentControlRunnerOptions`：

- `TickInterval = 5s`
- `DispatchInterval = 100ms`
- `FreezeLeadTime = 15s`
- `AirInletLeadTime = 5s`

### 7.1 双线程运行图

```mermaid
flowchart TD
    A[Runner Start] --> B[Tick Thread]
    A --> C[Dispatch Thread]

    B --> D[Read Input]
    D --> E[Service Tick]
    E --> F[Merge With Execution Snapshot]
    F --> G[Publish Pending Plan]

    C --> H[Read Pending Plan And Schedule State]
    H --> I{Need Rebuild Schedule}
    I -->|Yes| J[Initialize Or UpdatePlan]
    I -->|No| K[AdvanceTo Now]
    J --> L{Immediate Due Commands}
    L -->|Yes| M[Dispatch Immediately]
    L -->|No| K
    K --> N{Planned And Due}
    N -->|Yes| O[Mark As Dispatched]
    O --> P[Dispatch Commands]
    N -->|No| Q[Sleep 100 ms]
    M --> Q
    P --> Q
```

### 7.2 为什么要拆成两条线程

如果只用一条线程同时负责“重算控制”与“派发命令”，会有三个问题：

1. 决策计算频率不需要太高，但命令派发需要更细粒度
2. 一次 Tick 包含上下文解析、决策、规划、合并，耗时明显高于单次派发检查
3. 如果把派发频率降到和 Tick 一样，设备动作会不够准时

因此当前实现采用：

- 低频线程负责重新规划未来
- 高频线程负责贴着真实时钟执行已发布命令

这是“规划精度”和“执行精度”分离的关键。

### 7.3 精确控制的实现机制

精确性并不是来自单一点，而是来自下面几层叠加：

#### 7.3.1 快照式读写，避免长时间持锁

`EnvironmentControlRunner.TryGetSnapshot` 会在锁内复制：

- `Configuration`
- `InputSource`
- `Options`
- `ControllerState`
- `ScheduleState`
- `NextTickAt`

后台线程后续基于快照执行重逻辑，不长时间占用锁。

这样做的好处是：

- 减少线程互相阻塞
- 避免调度线程因为状态机计算而卡住
- 让高频派发保持稳定节奏

#### 7.3.2 已发布计划与调度状态分离

Tick 线程更新的是“未来计划”；
Dispatch 线程推进的是“命令显式生命周期状态”。

两者通过 `ControlCommandScheduleState` 对接，关键字段只有：

- `Commands`
- `PlanFingerprint`

而 `Commands` 中每一条 `ScheduledControlCommand` 都显式处于 `Planned / Dispatched / Executed / Cancelled` 之一。

这让执行线程不需要依赖数组下标或游标来表达消费进度，而是只推进命令自身状态；同一条命令一旦进入 `Dispatched` 或 `Executed`，后续重规划也不能再把它重新加入待派发集合。

#### 7.3.3 重规划只替换未来命令

`ControlCommandScheduler.UpdatePlan` 会：

- 保留 `updatedAt` 之前已经过去或已进入执行窗口的命令
- 仅替换仍处于 `Planned` 的未来命令
- 把被新计划移除的 `Planned` 命令标记为 `Cancelled`
- 如果重规划把某条未来命令提前到了 `updatedAt` 之前，则在 `UpdatePlan` 当次直接派发

这保证了：

- 不会把旧命令重新插回执行时间轴
- 不会重复派发已经 `Dispatched / Executed` 的逻辑命令
- 当前活动周期被提前结束时，后续周期可以整体前移而不丢命令
- 只有 Dispatch 线程会真正把命令从 `Planned` 推进到 `Dispatched`

#### 7.3.4 冻结窗口抑制抖动

`PlanMergeService` 通过 `FreezeLeadTime` 保留即将执行的未来周期。

作用是：

- 避免刚生成的命令又立刻被下一拍覆盖
- 减少时间轴抖动
- 保证执行层能拿到相对稳定的一段未来命令

#### 7.3.5 高频派发保障时间精度

`Dispatch Thread` 以 `100ms` 周期推进 `AdvanceTo(now)`。

它的职责非常单纯：

- 看当前时刻之前有哪些命令已到点
- 一次性把这些命令作为 `DueCommands` 交给外部
- 把这些命令从 `Planned` 改为 `Dispatched`

因此，控制精度最终落在“命令时间戳 + 高频轮询 + 单消费者状态推进”上，而不是落在状态机的执行频率上。

### 7.4 运行时间轴示意

```mermaid
sequenceDiagram
    participant T as Tick Thread
    participant D as Dispatch Thread

    T->>D: t0 publish new plan
    D->>D: t0 to t0+5s advance every 100 ms
    T->>D: t0+5s publish updated plan
    D->>D: t0+5s to t0+10s advance every 100 ms
    T->>D: t0+10s publish updated plan
    D->>D: keep dispatching due commands
```

这个图表达的是：

- Tick 线程每隔 5 秒更新一次未来计划
- Dispatch 线程在这 5 秒之间持续以更高频率推进命令执行

所以系统既能“跟上环境变化”，又能“按点执行设备动作”。

---

## 8. 运行态回写了哪些关键记忆

每次 Tick 结束后，`EnvironmentControlService.BuildRuntimeState` 会把本轮结果回写到 `EnvironmentControlState`。

重点字段包括：

- `CurrentMode`
- `CurrentLevel`
- `CurrentExecutionPhase`
- `CurrentCycleSequence`
- `CurrentCycleStartTime`
- `CurrentCycleEndTime`
- `PreviousDemandAirVolume`
- `PreviousExecutedAirVolume`
- `CurrentAirInletOpeningPercent`
- `CurrentVariableFanFrequency`
- `CurrentAlternateSlot`
- `CurrentPlanRevision`
- `LastModeOrLevelChangeTimestamp`
- `LastAirVolumeChangeTimestamp`
- `MiniTrend`
- `TranMiniAdjustmentTrend`
- `LongitudinalAdjustmentTrend`
- `CrossModeTransition`
- `PublishedCycles`

这些字段支撑了后续判断：

- 当前是否发生模式/档位切换
- 当前是否属于增风、减风、保持或稳定阶段
- 是否满足升降风延时
- 是否处于跨模式渐进过程中
- 当前已发布时间轴是什么

---

## 9. 推荐源码阅读顺序

如果要从源码角度顺着读，建议按下面顺序：

1. `Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlRunner.cs`
2. `Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlService.cs`
3. `Awing.EnvironmentControl.Domain/Runtime/Context/ContextResolver.cs`
4. `Awing.EnvironmentControl.Domain/Decisions/StateMachine/StateMachineDecisionEngine.cs`
5. `Awing.EnvironmentControl.Domain/Decisions/StateMachine/StateMachineRuleServices.cs`
6. `Awing.EnvironmentControl.Domain/Decisions/StateMachine/VentilationStateMachine.cs`
7. `Awing.EnvironmentControl.Domain/Runtime/Planning/CyclePlanner.cs`
8. `Awing.EnvironmentControl.Domain/Runtime/Planning/PlanMergeService.cs`
9. `Awing.EnvironmentControl.Domain/Runtime/Execution/ControlCommandScheduler.cs`
10. `Awing.EnvironmentControl.Domain/Runtime/Models/VentilationPlanningModels.cs`
11. `Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlRunnerModels.cs`

---

## 10. 一句话总结

这套“状态机控制逻辑”并不是单纯靠一个状态节点树直接驱动设备，而是一条完整的运行流水线：

1. 先由决策层算出本拍目标
2. 再由规划层把目标展开成未来周期和命令时间轴
3. 再由合并层平滑处理活动周期和冻结窗口
4. 最后由双线程运行器用“低频重规划 + 高频派发”把计划稳定而精确地落到设备执行上

---

## 11. 命令状态语义补充

`ControlCommandScheduler` 现在不是靠“游标走到哪里”来隐式表达消费进度，而是显式保存每条逻辑命令的生命周期状态：

- `Planned`
  还在待派发集合里，未来可以被重规划替换、保留或取消。
- `Dispatched`
  已经进入执行世界，调度器已经把它作为到期命令交给外部执行线程；后续重规划不能再把同一条逻辑命令重新放回待派发集合。
- `Executed`
  外部执行确认完成；后续重规划同样不能再把同一条逻辑命令重新放回待派发集合。
- `Cancelled`
  旧的未来计划被撤销，但这不代表这个逻辑动作永远禁止。若后续新计划再次需要同一逻辑动作，可以以新的时间戳重新生成一条新的 `Planned` 命令。

### 11.1 当前去重语义

这里要区分两个键：

- `CommandKey`
  表示一条具体的时间化命令，包含时间戳。
- `LogicalCommandKey`
  表示一条逻辑命令身份，不包含时间戳，只表达“哪个周期、哪个设备、做什么动作”。

`UpdatePlan(...)` 的规则是：

1. 若新计划里的命令 `CommandKey` 已存在，且旧状态还是 `Planned`，则直接复用旧记录。
2. 若新计划里的命令 `LogicalCommandKey` 已存在，并且旧记录里出现过 `Dispatched` 或 `Executed`，则禁止重新生成待派发命令。
3. 若旧记录只有 `Cancelled`，则允许按新的时间戳重新生成一条新的 `Planned` 命令。

### 11.2 已有回归覆盖

当前 harness 已覆盖以下关键边界：

- 活动周期被提前结束后，后续冻结周期整体前移且无空隙
- `Dispatched` 的逻辑命令在重规划后不会二次进入待派发集合
- `Executed` 的逻辑命令在重规划后不会二次进入待派发集合
- `Cancelled` 的逻辑命令可以在后续新计划中重新生成新的待派发命令

这四条一起定义了当前调度器最重要的行为边界：  
只有 `Planned` 会被替换，只有 `Dispatch Thread` 会把命令推进到 `Dispatched`，而一旦进入 `Dispatched / Executed`，同一逻辑命令就不能再被重复派发。
---

## 12. 风量语义：需求链与执行链分离

当前实现把风量语义拆成“需求链”和“执行链”两条明确链路。

### 12.1 四个风量字段

- `RawDemandAirVolume`
  - 理论需求
  - 由基础风量、气体修正、除湿修正等规则得到

- `ConstrainedDemandAirVolume`
  - 过变化约束后的需求
  - `ApplyAirVolumeChangeConstraint(...)` 只作用在这一层

- `SelectedDemandAirVolume`
  - 本拍真正采纳的需求
  - 已经经过模式/档位收敛，可作为下一拍需求约束的基准

- `ExecutedAirVolume`
  - 当前实际执行风量
  - 来自最终 `ExecutionTarget / PlannedAirVolume`

### 12.2 两个历史基准

- `PreviousDemandAirVolume`
  - 只用于下一拍风量变化约束
  - 是 `ApplyAirVolumeChangeConstraint(...)` 的历史基准

- `PreviousExecutedAirVolume`
  - 只用于执行层、周期内调整、统计、UI
  - 表示上一拍实际执行到了多少风量

这两个字段不能混用。

### 12.3 新的链路关系

```mermaid
flowchart LR
    A[RawDemandAirVolume] --> B[ConstrainedDemandAirVolume]
    B --> C[SelectedDemandAirVolume]
    C --> D[Mode and Level Selection]
    D --> E[ExecutionTargetResolver]
    E --> F[ExecutedAirVolume]

    C -. next tick demand baseline .-> G[PreviousDemandAirVolume]
    F -. runtime and in-cycle baseline .-> H[PreviousExecutedAirVolume]
```

### 12.4 图表与执行层如何取值

- 需求曲线读取 `SelectedDemandAirVolume`
- 周期计划、执行曲线、周期内调整读取 `ExecutedAirVolume / PlannedAirVolume`
- `RawDemandAirVolume` 与 `ConstrainedDemandAirVolume` 更适合调试、分析和解释

### 12.5 当前代码位置

- 模型定义：
  - `Awing.EnvironmentControl.Domain/Runtime/Models/VentilationPlanningModels.cs`
  - `Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlTickModels.cs`

- 决策链：
  - `Awing.EnvironmentControl.Domain/Decisions/StateMachine/StateMachineDecisionEngine.cs`
  - `Awing.EnvironmentControl.Domain/Decisions/StateMachine/StateMachineRuleServices.cs`

- 运行态回写：
  - `Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlService.cs`

- 时间线投影：
  - `Awing.EnvironmentControl.App/Services/SimulationTimelineProjectionService.cs`
