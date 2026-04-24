# 状态机控制逻辑说明

本文档整理 `Awing.EnvironmentControl.Domain` 中“状态机控制”相关代码的实际执行链路，帮助从业务规则、运行时控制和周期计划三个层面理解系统如何做出控制决策。

## 1. 总体职责划分

运行时一次 Tick 的主入口是 [EnvironmentControlService.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlService.cs)。

这条链路可以概括为：

1. 使用统一输入对象 `EnvironmentControlInput`
2. 从配置和输入中解析上下文 `ResolvedVentilationContext`
3. 基于当前状态 `VentilationControlState` 做状态机决策
4. 把决策结果展开成若干未来周期 `VentilationCyclePlan`
5. 与上一版已发布计划合并，得到新的已发布计划
6. 回写下一拍继续使用的运行状态，并产出事件和命令

对应的核心对象如下：

- `EnvironmentControlService`
  统一的单次控制入口，负责一次 Tick 的完整闭环。
- `StateMachineDecisionEngine`
  状态机决策核心，负责回答“这一拍最终要执行什么模式、什么档位、什么风量”。
- `CyclePlanner`
  把本拍决策展开成未来多个周期的候选计划和设备命令。
- `PlanMergeService`
  把旧计划和新候选计划合并，处理冻结窗口和周期内调整。

## 2. 一次 Tick 的控制时序

一次 Tick 的实际调用顺序如下：

1. `EnvironmentControlService.Tick`
2. `EnvironmentControlService.Compose`
3. `ContextResolver.Resolve`
4. `StateMachineDecisionEngine.Decide`
5. `CyclePlanner.BuildCandidatePlan`
6. `PlanMergeService.Merge`
7. `EnvironmentControlService.BuildRuntimeState`

其中最关键的是第 4 步和第 6 步：

- 第 4 步决定“业务上此刻应该怎么控”
- 第 6 步决定“当前已经发布出去的周期计划，此刻允许怎么改”

这也是“状态机控制”和“周期计划发布”最容易混淆的地方。状态机负责算目标，计划合并负责决定目标何时真正生效。

## 3. 状态机决策的输入是什么

状态机决策使用四类输入：

- `EnvironmentControlConfiguration`
  静态配置，包含曲线、档位、风机组、风窗、变化限制、延时等规则。
- `EnvironmentControlInput`
  当前观测值与控制输入，例如舍内温度、舍外温度、湿度、气体浓度、风速、时间戳。
- `VentilationControlState`
  上一拍遗留的控制记忆，例如当前模式、当前档位、上一拍最终风量、上次风量变化时间、趋势状态等。
- `ResolvedVentilationContext`
  当前拍按日龄和配置解析出来的上下文，例如舒适温度、纵向启动温度、最小通风基准、过渡风量上下限等。

可以把它们理解为：

- `Input` 是“现在看到什么、这一拍拿到什么输入”
- `State` 是“上一拍已经做到哪里”
- `Context` 是“把配置翻译成这一拍可直接使用的阈值和曲线值”

## 4. `StateMachineDecisionEngine` 的五段式决策链

[StateMachineDecisionEngine.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Decisions/StateMachine/StateMachineDecisionEngine.cs) 把决策拆成五段：

1. 期望模式识别
2. 风量链路计算
3. 执行收敛
4. 执行目标映射
5. 状态机解释

### 4.1 期望模式识别

由 `StateMachineDesiredModeResolver.Resolve` 完成。

它先回答一个纯业务问题：此刻系统“应该趋向哪个模式”。

判定规则大体是：

- 满足纵向通风进入条件时，期望模式为 `LongitudinalVentilation`
- 室内温度小于等于舒适温度时，期望模式为 `MiniVentilation`
- 否则为 `TransitionalVentilation`

纵向进入条件包括：

- 允许纵向通风
- 风速满足阈值
- 室外温度满足阈值
- 室内均温高于纵向最低进入条件
- 第一档纵向档位的启动温差也满足

如果当前已经处于纵向模式，还会检查纵向退出温度阈值，防止刚进入就长时间停不下来。

注意：

- 这里的“期望模式”只是业务目标
- 它不代表这一拍一定能直接切过去
- 真正执行时还要经过渐进切换和延时约束

### 4.2 风量链路计算

由 `StateMachineAirVolumePipeline.Calculate` 完成。

它把风量求解拆成三层：

1. 基础风量
2. 修正后风量
3. 实际允许采用的风量

#### 4.2.1 基础风量

按目标模式分别走三条路：

- 最小通风
  使用最小通风基准风量，并结合室温变化和趋势状态尝试按比例增减。
- 过渡通风
  在“舒适温度 -> 纵向启动温度”区间内做线性插值，得到过渡风量。
- 纵向通风
  先按温度选择纵向档位，再取该档位的目标风量。

#### 4.2.2 修正后风量

在基础风量之上依次叠加：

- 气体修正
  CO2、NH3 超限时加风；部分条件下 CO2 偏低时减风。
- 除湿修正
  满足日龄、时间窗、湿度偏差等条件时额外加风。

优先级是：

1. 气体修正
2. 除湿修正
3. 都不命中则保持基础风量

#### 4.2.3 实际允许采用的风量

最后会通过 `ApplyAirVolumeChangeConstraint` 对修正后的风量施加限制：

- 升级延时 `UpgradeDelayTime`
- 降级延时 `DownGradeDelayTime`
- 最大变化量 `MaxVariation`
- 最小变化量 `MinVariation`

这里还有一个关键点：

- 最小通风按 `MiniVentilation` 的变化率参数约束
- 过渡通风按 `TransitionalVentilation` 的变化率参数约束

也就是说，约束采用的是 `desiredMode` 对应的策略，而不是最终状态机落地后的模式。

### 4.3 执行收敛

这一步由 `StateMachineSelectionResolver` 完成，核心目标是把“业务想去哪里”收敛成“这拍实际先执行哪里”。

其职责包括：

- 同模式内逐档逼近
- 跨模式时按渐进规则前进一步
- 维护最小通风/过渡通风/纵向通风的趋势状态
- 记录跨模式切换状态
- 根据当前模式、目标模式和历史状态决定是否允许立即升级或降级

可把它理解为“状态机真正落地的一步”。

### 4.4 执行目标映射

由 `StateMachineExecutionTargetResolver.Resolve` 完成。

它把“最终模式 + 档位 + 风量”翻译成设备侧可执行目标：

- 周期时长 `CycleTimeSeconds`
- 固定风机开机时长 `FanOpenDurationSeconds`
- 变频风机频率 `VariableFanFrequency`
- 交替风机组投入数量 `AlternateRunCount`
- 风窗开度 `AirInletOpeningPercent`
- 风窗明细目标 `AirInletTargets`
- 计划风量 `PlannedAirVolume`

其中：

- 纵向模式一般表现为整周期运行
- 过渡/最小通风会把固定风机拆成常开、循环、交替三类分别计算

此外，`StateMachineDecisionEngine` 会在进入“状态机解释”之前，先根据 `CurrentMode`、`CurrentLevel` 以及 `PreviousFinalDemandAirVolume` 计算 `ExecutionPhase`（增风 / 减风 / 保持 / 稳定）。
也就是说，`ExecutionPhase` 是决策引擎先算出的运行语义，后面的 `VentilationStateMachine` 只负责在已有决策结果的基础上做解释，不单独决定 `ExecutionPhase`。

### 4.5 状态机解释

由 `VentilationStateMachine.Evaluate` 完成。

这一层不再改写决策，只负责解释：

- 当前命中了哪个状态节点
- 本轮是同模式收敛还是跨模式逼近
- 为什么最终落在这个模式和档位

它输出的 `StateMachineEvaluation` 最终会被拼入 `VentilationDecision.Reason`，供日志和 UI 展示。

## 5. `VentilationStateMachine` 的实际语义

[VentilationStateMachine.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Decisions/StateMachine/VentilationStateMachine.cs) 不是一个负责计算全部控制结果的大状态机，而是一个“解释和渐进切换编排器”。

它有四类节点：

- `BootstrapStateNode`
  首拍建态，当前模式为空时使用。
- `MiniVentilationStateNode`
  当前处于最小通风时的解释节点。
- `TransitionalVentilationStateNode`
  当前处于过渡通风时的解释节点。
- `LongitudinalVentilationStateNode`
  当前处于纵向通风时的解释节点。

其基本判断逻辑是：

- 如果 `CurrentMode` 为空，走 `Bootstrap`
- 如果 `CurrentMode == DesiredMode`，解释同模式内收敛
- 如果 `CurrentMode != DesiredMode`，调用 `IncrementalModeTransitionRule` 解释跨模式逐步逼近

换句话说，状态机的重点不是“所有业务条件全写在节点里”，而是：

- 业务条件由各类 resolver 先算完
- 状态机节点负责解释“当前这一步为什么这么走”

## 6. 渐进切换规则

`IncrementalModeTransitionRule` 定义了跨模式切换时“一步怎么走”。

核心原则是避免跨多个模式或档位直接跳变。

典型规则如下：

- 最小通风 -> 过渡通风
  直接落到过渡第一档。
- 过渡通风 -> 纵向通风
  先把过渡档位逐步推向最高档，到了最后一档后再切到纵向第一档。
- 纵向通风 -> 过渡通风
  先把纵向档位逐步退向第一档，再落到过渡最后一档。
- 过渡通风 -> 最小通风
  先把过渡档位逐步退向第一档，到头后再切回最小通风。
- 最小通风 -> 纵向通风
  不允许一步直达，先经过过渡第一档。
- 纵向通风 -> 最小通风
  也不会一步退到底，而是先退纵向档位。

所以系统中的“模式切换”并不是瞬时切换，而是一个可分多拍完成的渐进过程。

## 7. 规划层如何把状态机结果变成命令

[CyclePlanner.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Planning/CyclePlanner.cs) 不再判断业务对错，它只做一件事：把 `VentilationDecision.ExecutionTarget` 展开成多个未来周期。

当前实现是：

- 使用本拍 `ExecutionTarget`
- 向后平铺 `PlanningCycleCount` 个周期
- 每个周期都生成对应的设备命令

命令编排遵循执行层原则：

- 增风时，风窗先动作，风机后动作
- 减风时，风机先动作，风窗后动作
- 变频风机仅在频率发生变化时出命令
- 固定风机按常开、循环、交替三种运行方式生成开关命令

这一步得到的是候选计划，不是最终发布计划。

## 8. `PlanMergeService` 如何处理周期内调整

[PlanMergeService.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Planning/PlanMergeService.cs) 负责把旧计划和新候选计划合并。

它做三件事：

1. 保留当前正在执行的活动周期
2. 保留冻结窗口内即将执行的周期
3. 用新候选计划替换冻结窗口之后的周期

### 8.1 活动周期的周期内调整

如果当前活动周期满足以下条件，会尝试做“周期内调整”：

- 当前活动周期存在
- 新候选周期存在
- 当前不是纵向模式
- 新旧周期模式相同
- 当前周期有可调整的固定风机开机结构

调整策略是：

- 如果需求风量提高
  - 循环风机仍在运行时，优先延长当前开机时长
  - 循环风机已停机时，优先缩短本周期总时长，让下一周期更早开始
- 如果需求风量降低
  - 仅当循环风机仍在运行时，缩短当前开机时长

这正对应你前面提出的“周期内动态提高/降低通风量”的业务目标。

- 当前周期的 `FanOpenDurationSeconds` 大于 0
- 新旧 `PlannedAirVolume` 差值必须 >= 1，否则认为没有实质调整需要

换句话说，“可调整的固定风机结构”在实际代码里还包含两个更具体的门槛：当前周期确实还有可改写的开机时长，并且新旧计划风量差异足够大。

### 8.2 为什么状态机和周期内调整要分开

因为两者回答的问题不同：

- 状态机回答
  “当前业务上应该执行什么风量、什么模式、什么档位”
- 周期内调整回答
  “上一拍已经发布出去的这个周期，此刻还允许改哪些时间参数”

也就是说：

- 状态机算的是目标
- 合并器算的是发布策略

## 9. 运行态状态如何回写

`EnvironmentControlService.BuildRuntimeState` 会把本拍最终结果写回 `EnvironmentControlState`，供下一拍继续使用。

重点字段包括：

- `CurrentMode`
- `CurrentLevel`
- `CurrentExecutionPhase`
- `PreviousFinalDemandAirVolume`
- `LastModeOrLevelChangeTimestamp`
- `LastAirVolumeChangeTimestamp`
- `MiniTrend`
- `TranMiniAdjustmentTrend`
- `LongitudinalAdjustmentTrend`
- `CrossModeTransition`
- `PublishedCycles`

这些字段是下一拍判断以下逻辑的依据：

- 升降风延时是否满足
- 是否仍处于同一个模式/档位
- 最小通风趋势是否连续
- 跨模式渐进切换是否已经开始
- 当前是否还在同一已发布周期中

## 10. 实际阅读源码的推荐顺序

如果要从源码角度理解整套控制逻辑，建议按下面顺序读：

1. [EnvironmentControlService.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlService.cs)
2. [ContextResolver.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Context/ContextResolver.cs)
3. [StateMachineDecisionEngine.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Decisions/StateMachine/StateMachineDecisionEngine.cs)
4. [StateMachineRuleServices.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Decisions/StateMachine/StateMachineRuleServices.cs)
5. [VentilationStateMachine.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Decisions/StateMachine/VentilationStateMachine.cs)
6. [CyclePlanner.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Planning/CyclePlanner.cs)
7. [PlanMergeService.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Planning/PlanMergeService.cs)
8. [VentilationPlanningModels.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/VentilationPlanningModels.cs)

## 11. 当前设计的边界

当前实现的特点是“分层清楚，但决策与计划仍然强相关”。

优点：

- 状态机决策和计划发布边界比以前清晰
- UI、日志、测试都能直接消费中间结果
- 周期内调整可以在不重写决策引擎的前提下独立演进

边界：

- `StateMachineRuleServices` 仍然承担了较多细粒度规则实现
- `StateMachineExecutionTargetResolver` 同时包含了较多设备侧换算细节
- `PlanMergeService` 已经不只是简单合并器，还承担了活动周期改写逻辑

因此当前代码结构更适合这样理解：

- `DecisionEngine`
  负责算目标
- `Planner`
  负责展开未来周期
- `MergeService`
  负责决定当前已发布时间轴如何平滑过渡到新目标

## 12. 一句话总结

这套“状态机控制”并不是一个单独靠状态节点包打天下的控制器，而是一条分层流水线：

- 先由规则服务算出业务目标
- 再由状态机做渐进落地和解释
- 再由规划层生成命令时间轴
- 最后由合并层决定当前周期和未来周期如何平滑发布
