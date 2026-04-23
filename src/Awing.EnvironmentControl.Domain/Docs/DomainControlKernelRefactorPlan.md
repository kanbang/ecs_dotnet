# 环控控制内核精简重构方案

本文档用于收敛 `Awing.EnvironmentControl.Domain` 当前控制链路中的重复概念，目标是让系统围绕“统一状态机控制内核”组织，便于验证、模拟、可视化和集成。

## 1. 重构目标

本次重构的核心目标不是改变业务控制逻辑，而是减少概念和类型层级，让控制主链更直观。

期望达到的效果：

- 实时运行、模拟分析、测试验证共用同一条控制入口
- 输入模型统一，不再区分 Scenario / InputFrame / Snapshot
- 周期模型统一，不再区分 PlanningCycle / RuntimeCycle
- 控制核心围绕“Input + State -> Result”组织
- UI、日志、测试、Runner 都消费同一类结果

## 2. 当前主要冗余

### 2.1 单次控制入口重复

当前存在两个对外单次控制入口：

- [EnvironmentControlPlanner.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentControlPlanner.cs)
- [EnvironmentController.cs](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Controllers/EnvironmentController.cs)

两者共享同一条主链：

- 上下文解析
- 状态机决策
- 候选计划生成
- 发布计划合并

区别主要只在于返回结果包装方式不同。

这会导致：

- 依赖注入和构造重复
- NextState 回写逻辑重复
- 周期投影逻辑重复
- 调用方需要理解两套近似入口

### 2.2 输入模型重复

当前存在三套相近输入模型：

- [EnvironmentControlScenario](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlRuntimeModels.cs)
- [EnvironmentControlInputFrame](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlTickModels.cs)
- [EnvironmentControlSnapshot](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/VentilationPlanningModels.cs)

它们都在表达“某一时刻的环境输入条件”，只是来源和命名不同。

这会导致：

- 字段重复
- 转换重复
- 命名理解成本增加
- 控制核心被输入外壳概念稀释

### 2.3 周期模型重复

当前存在两套近似相同的周期模型：

- [VentilationCyclePlan](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/VentilationPlanningModels.cs)
- [EnvironmentControlCycle](/E:/tfs/ESC/codex/src/Awing.EnvironmentControl.Domain/Runtime/Models/EnvironmentControlTickModels.cs)

字段几乎一一对应，当前主要靠投影函数在两者之间来回转换。

这会导致：

- 模型维护重复
- 映射代码重复
- 调用方需要理解“同一周期的两种表达”

## 3. 目标结构

重构后，`Domain` 控制核心应收敛为以下核心概念。

### 3.1 唯一输入模型

保留一个统一输入模型：

- `EnvironmentControlInput`

它同时适用于：

- 实时采集输入
- 模拟输入
- UI 工作台输入
- 测试构造输入

这个模型表达的是：

- 某一时刻
- 当前鸡群条件
- 当前环境观测值
- 当前控制允许条件

### 3.2 唯一跨拍状态

保留：

- `EnvironmentControlState`

它表达控制器跨拍记忆，例如：

- 当前模式
- 当前档位
- 上一拍最终风量
- 上次风量变化时间
- 当前已发布周期
- 趋势状态

### 3.3 唯一单次控制入口

把 `EnvironmentControlPlanner` 和 `EnvironmentController` 收敛为一个统一入口：

- `EnvironmentControlService`

它负责执行一次完整控制闭环：

1. 解析上下文
2. 执行状态机决策
3. 生成候选周期计划
4. 合并发布计划
5. 回写下一拍状态
6. 生成对外命令与可视化事件

### 3.4 唯一周期模型

保留一个统一周期模型：

- `VentilationCycle`

或在过渡阶段先沿用现有名字：

- `VentilationCyclePlan`

无论最终名称如何，语义都应该统一为：

- 既可作为候选计划中的周期
- 也可作为已发布计划中的周期
- 也可作为 UI / Runner / Scheduler 消费的周期

### 3.5 唯一单次输出模型

保留一个统一单次控制结果模型：

- `EnvironmentControlResult`

或者过渡期先继续沿用：

- `EnvironmentControlTickResult`

它应该统一承载：

- 当前输入
- 当前上下文
- 当前决策
- 当前周期
- 全部已发布周期
- 对外命令
- 事件
- 控制器下一拍状态

## 4. 推荐的核心调用形式

统一后的核心控制调用应尽量收敛为：

```csharp
var result = service.Tick(configuration, input, state, options);
```

这里：

- `input` 是统一输入
- `state` 是统一运行状态
- `result` 是统一单次控制输出

从调用方视角看：

- 实时运行：持续调用 `Tick(...)`
- 模拟分析：构造不同输入后调用 `Tick(...)`
- UI 工作台：修改输入后调用 `Tick(...)`
- 测试：构造输入和状态后断言 `result`

## 5. 建议保留和删除的概念

### 5.1 建议保留

- `EnvironmentControlState`
- `StateMachineDecisionEngine`
- `CyclePlanner`
- `PlanMergeService`
- `EnvironmentControlRunner`
- `ControlCommandScheduler`
- `ResolvedVentilationContext`
- `VentilationDecision`

这些对象分别代表：

- 控制器记忆
- 决策核心
- 周期展开
- 发布/周期内调整
- 持续运行宿主
- 命令调度器
- 本拍解析上下文
- 状态机决策结果

### 5.2 建议删除或折叠

- `EnvironmentControlPlanner`
- `EnvironmentController`
  折叠为一个 `EnvironmentControlService`

- `EnvironmentControlScenario`
- `EnvironmentControlInputFrame`
- `EnvironmentControlSnapshot`
  折叠为一个 `EnvironmentControlInput`

- `EnvironmentControlCycle`
- `VentilationCyclePlan`
  折叠为一个统一周期模型

- `EnvironmentControlComposer`
  在统一服务收敛后，不再需要单独保留为一层概念

## 6. 统一后的推荐结构

统一后的结构建议如下：

```text
EnvironmentControlInput
EnvironmentControlState
    -> EnvironmentControlService.Tick(...)
        -> ContextResolver
        -> StateMachineDecisionEngine
        -> CyclePlanner
        -> PlanMergeService
        -> BuildResult
    -> EnvironmentControlResult

EnvironmentControlRunner
    -> 周期性调用 EnvironmentControlService.Tick(...)
    -> 调用 ControlCommandScheduler 派发命令
```

## 7. 为什么 `Snapshot` 也应删除

`EnvironmentControlSnapshot` 当前主要承担的是“内核输入标准化”的角色，但它与 `InputFrame/Scenario` 并没有形成稳定且显著不同的语义边界。

如果继续保留它，会导致：

- 统一输入模型后仍然存在一次额外概念转换
- 控制主链不是从 `Input` 直接进入，而是还要先过一个命名中间层
- 调用方和维护者需要持续区分“输入”和“快照”是否真的不同

当前更合理的方式是：

- 统一输入直接作为内核输入
- 如确实需要内部解析辅助字段，则在 `ContextResolver` 内局部处理
- 不再为此单独抽出一个公开核心模型

## 8. 为什么 `Planner` 和 `Controller` 应合并

从控制语义上看，离线规划和实时控制并不是两套控制器，而是同一控制内核的两种使用方式。

两者本质都在回答：

- 当前输入下，该执行什么控制
- 发布周期应该如何组织
- 下一拍状态是什么

区别只是：

- 是否在外部持续循环调用
- 是否需要调度命令
- 是否要附加一些运行宿主语义

因此：

- `Runner` 应保留
- 单次控制服务应统一

不要同时保留两个单次控制类。

## 9. 为什么周期模型应合并

当前周期模型的真正差异很弱，绝大部分字段完全相同。

如果继续保留两套模型，长期会有三个问题：

1. 字段变更时需要同步维护两份
2. 代码中会不断出现投影函数
3. UI / Scheduler / 日志都会被迫绑定到“某一侧的周期类型”

统一周期模型后，以下组件都能直接消费同一对象：

- `PlanMergeService`
- `CyclePlanner`
- `EnvironmentControlService`
- `EnvironmentControlRunner`
- `ControlCommandScheduler`
- App 层可视化与时间轴服务

## 10. 分阶段迁移方案

为了避免一次改动过大，建议按以下步骤分阶段迁移。

### 第 1 步：统一服务主链

目标：

- 新增 `EnvironmentControlService`
- 把 `EnvironmentControlPlanner` 和 `EnvironmentController` 的公共主链收进该服务
- 先保留旧类作为薄包装层，避免一次改太多外部调用

产物：

- 一个统一单次控制入口
- 旧入口变 façade

### 第 2 步：统一输入模型

目标：

- 引入 `EnvironmentControlInput`
- 让 `Planner/Controller/Runner/App/Simulation` 全部改用统一输入
- 旧 `Scenario/InputFrame/Snapshot` 标记为过渡层

产物：

- 控制入口只接一种输入

### 第 3 步：统一周期模型

目标：

- 选择保留 `VentilationCyclePlan` 或重命名为 `VentilationCycle`
- 移除 `EnvironmentControlCycle`
- 删除 `ToPlanningCycle / ToRuntimeCycle` 一类映射代码

产物：

- 周期只保留一套语义

### 第 4 步：删除旧 façade 和中间概念

目标：

- 删除 `EnvironmentControlPlanner`
- 删除 `EnvironmentController`
- 删除 `EnvironmentControlComposer`
- 删除 `Scenario/InputFrame/Snapshot` 旧类型

产物：

- `Domain` 主链概念显著减少

### 第 5 步：收敛分析层

目标：

- 让 `EnvironmentControlComputationService` 改为基于统一控制结果做解释和展示
- 不再维护第二套接近运行逻辑的推导实现

产物：

- 分析层不再与运行控制链路漂移

## 11. 需要同步改造的模块

本次收敛不会只影响 `Domain`，还需要同步修改以下调用方：

- `Awing.EnvironmentControl.App`
- `Awing.EnvironmentControl.Simulation`
- `Awing.EnvironmentControl.ConsoleDemo`

重点影响点包括：

- 统一输入模型后的构造方式
- 周期模型类型名变化
- 统一服务替代 `Planner/Controller`
- 时间轴、周期快照、模拟工作台对周期模型的消费

## 12. 重构原则

整个收敛过程建议严格遵守以下原则：

- 不改变业务控制规则，只收敛结构
- 每一步都先编译通过，再进入下一步
- 每一步都优先删除映射与包装，再考虑重命名
- 公共语义优先统一，不保留“名字不同但语义一样”的模型
- 保持 Runner 独立，不把持续运行宿主逻辑塞回控制内核

## 13. 一句话总结

重构后的 `Domain` 应尽量收敛为：

```text
统一输入 + 统一状态
    -> 统一控制服务
    -> 统一控制结果
```

其中：

- 状态机决策负责“算目标”
- 周期规划负责“展开周期”
- 计划合并负责“发布和周期内调整”
- Runner 负责“持续运行和调度”

除此之外，尽量不再引入额外同义概念。
