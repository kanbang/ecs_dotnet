# 环控控制内核精简重构方案

本文档用于收敛 `Awing.EnvironmentControl.Domain` 当前控制链路中的重复概念，并记录“已经完成的收敛”和“仍待完成的收敛”。

目标不是改变业务控制逻辑，而是减少概念层级，让控制主链围绕统一内核组织，便于验证、模拟、可视化和集成。

## 1. 重构目标

期望达到的效果：

- 实时运行、模拟分析、测试验证共用同一条控制入口
- 输入模型统一，不再区分 `Scenario / InputFrame / Snapshot`
- 周期模型统一，不再区分规划态周期和运行态周期
- 控制核心围绕 `Input + State -> Result` 组织
- UI、日志、测试、Runner 尽量消费同一套核心结果模型

## 2. 当前状态总览

### 2.1 已完成

- 已引入统一输入模型 `EnvironmentControlInput`
- 已移除 `EnvironmentControlScenario`、`EnvironmentControlInputFrame`、`EnvironmentControlSnapshot`
- 已统一周期模型为 `VentilationCyclePlan`
- 已移除 `EnvironmentControlCycle`
- 已引入统一单次控制服务 `EnvironmentControlService`
- `Domain / Simulation / App / ConsoleDemo` 主调用链已经改为消费统一输入模型
- 代码中与上述旧模型相关的 `Obsolete` 兼容层已清理

### 2.2 仍待完成

- 分析层 `EnvironmentControlComputationService` 仍是独立的“解释/展开”实现，尚未完全收敛到统一结果模型之上
- 分析层虽然已经改为复用 `EnvironmentControlService.Plan(...)` 作为控制真值来源，但解释变量构造仍偏重、仍有继续拆分空间
- 文档与说明层需要持续强调：分析层负责“解释统一控制结果”，不再维护另一条独立控制主链

## 3. 已完成的收敛项

### 3.1 输入模型已统一

当前统一输入模型为：

- [EnvironmentControlInput](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/VentilationPlanningModels.cs#L54)

当前默认输入工厂为：

- [EnvironmentControlInputFactory](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlRuntimeModels.cs#L7)

以下旧输入概念已删除：

- `EnvironmentControlScenario`
- `EnvironmentControlInputFrame`
- `EnvironmentControlSnapshot`

### 3.2 周期模型已统一

当前统一周期模型为：

- [VentilationCyclePlan](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/VentilationPlanningModels.cs)

运行态 `EnvironmentControlState` 和单拍结果 `EnvironmentControlTickResult` 也都直接引用 `VentilationCyclePlan`：

- [EnvironmentControlState](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlTickModels.cs#L39)
- [EnvironmentControlTickResult](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlTickModels.cs#L75)

以下旧周期概念已删除：

- `EnvironmentControlCycle`

### 3.3 单次控制服务已统一

当前统一单次控制服务为：

- [EnvironmentControlService](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlService.cs)

它负责执行一次完整控制闭环：

1. 解析上下文
2. 执行状态机决策
3. 生成候选周期计划
4. 合并发布计划
5. 回写下一拍状态
6. 生成事件和对外命令视图

## 4. 已完成删除的包装层

以下包装层已经从代码中移除，不再作为当前架构的一部分：

- `EnvironmentControlPlanner`
- `EnvironmentController`
- `EnvironmentControlComposer`

当前 `Runtime/Controllers` 目录下保留的主入口已经收敛为：

- [EnvironmentControlService](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlService.cs)
- [EnvironmentControlRunner](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlRunner.cs)

其中：

- `EnvironmentControlService` 负责统一的单次控制计算
- `EnvironmentControlRunner` 负责持续运行、调度与宿主化执行

## 5. 推荐保留的核心概念

- `EnvironmentControlInput`
- `EnvironmentControlState`
- `EnvironmentControlService`
- `EnvironmentControlTickResult`
- `VentilationCyclePlan`
- `ResolvedVentilationContext`
- `VentilationDecision`
- `StateMachineDecisionEngine`
- `CyclePlanner`
- `PlanMergeService`
- `EnvironmentControlRunner`
- `ControlCommandScheduler`

这些对象分别代表：

- 统一输入
- 跨 Tick 记忆
- 统一控制入口
- 单拍结果
- 统一周期模型
- 本拍上下文解析结果
- 状态机决策结果
- 决策核心
- 周期展开
- 发布与周期内调整
- 持续运行宿主
- 命令调度器

## 6. 推荐继续收敛的概念

### 6.1 统一控制入口继续稳固

当前单次控制入口已经收敛为：

- `EnvironmentControlService`

后续重点不再是删除 façade，而是继续保证：

- `App / Simulation / ConsoleDemo / Runner` 都直接面向统一服务工作
- 新增功能不再回到多入口、多 façade 的设计

### 6.2 分析层与运行层继续对齐

`EnvironmentControlComputationService` 当前已经不再直接重复一套控制主链，而是先调用统一服务获取控制真值，再构建审阅型说明结果。

后续仍可继续推进：

- 继续拆分解释层内部的大型快照与描述项构造
- 进一步减少分析层中的派生中间量重复计算
- 让分析展示更多消费统一控制结果，而不是平行维护另一套推导过程

当前边界应明确为：

- `EnvironmentControlService` 负责产出真实控制结果
- `EnvironmentControlComputationService` 负责基于真实控制结果补充审阅说明与展示中间量

### 6.3 分析层继续收敛

当前 [EnvironmentControlComputationService](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Analysis/EnvironmentControlComputationService.cs) 仍然是一套偏解释型、审阅型的展开逻辑。

建议后续继续推进：

- 让分析层更多基于统一控制结果做解释和展示
- 减少与真实运行控制链并行维护的推导逻辑

## 7. 推荐调用方式

统一后的核心调用应尽量收敛为：

```csharp
var result = service.Tick(configuration, input, state, options);
```

这里：

- `input` 是统一输入
- `state` 是统一运行态
- `result` 是统一单拍控制结果

从调用方视角看：

- 实时运行：持续调用 `Tick(...)`
- 模拟分析：构造不同输入后调用 `Tick(...)`
- UI 工作台：修改输入后调用 `Tick(...)`
- 测试：构造输入和状态后断言 `result`

## 8. 分阶段收敛建议

### 第 1 步：已完成

- 新增 `EnvironmentControlService`
- 把 `Planner / Controller` 的公共主链收进统一服务
- 输入模型统一到 `EnvironmentControlInput`
- 周期模型统一到 `VentilationCyclePlan`
- 移除 `Scenario / InputFrame / Snapshot / EnvironmentControlCycle`

### 第 2 步：已完成

- 删除 `EnvironmentControlPlanner`
- 删除 `EnvironmentController`
- 删除并内联 `EnvironmentControlComposer`

### 第 3 步：进行中

- `EnvironmentControlComputationService` 已改为通过 `EnvironmentControlService.Plan(...)` 获取统一控制真值
- `EnvironmentControlComputationService` 已开始拆分“真值获取 / 分析快照 / 描述项构造”
- 后续仍需继续压缩解释层复杂度，让分析层尽量基于统一控制结果工作

## 9. 涉及模块

本次收敛不仅影响 `Domain`，也已经联动到：

- `Awing.EnvironmentControl.App`
- `Awing.EnvironmentControl.Simulation`
- `Awing.EnvironmentControl.ConsoleDemo`

当前这些模块已经完成的同步点包括：

- 统一输入模型构造
- 周期模型统一消费
- 模拟输入源命名收敛为 `SimulationEnvironmentInputSource`
- 统一服务主链接入

## 10. 一句话总结

当前 `Domain` 已经基本收敛为：

```text
统一输入 + 统一状态
    -> 统一控制服务
    -> 统一控制结果
    -> 统一周期模型
```

仍待继续收敛的主要是：

- 分析解释层：`EnvironmentControlComputationService`
- 文档与说明层对统一控制主链的持续同步
