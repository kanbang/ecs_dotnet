# ECS 通风控制实现

本目录包含一套独立于主应用的 .NET 9 通风控制实现与可视化场景模拟测试。

## 目录结构

- `Awing.EnvironmentControl.Ecs.Core`
  - 控制核心与场景仿真引擎
  - 复用现有 `Awing.EnvironmentControl.Domain` 的控制器、周期计划与配置对象
  - 复用现有 `Awing.EnvironmentControl.Infrastructure` 的 `EnvironmentControlConfigurationRepository`
- `Awing.EnvironmentControl.Ecs.Simulator`
  - WinForms 可视化模拟器
  - 用于加载 `AwingIoT.db`、选择场景、运行仿真并查看曲线/事件/样本

## 数据来源

- 配置数据库：`AwingIoT.db`
- 控制说明书：`环控器详细控制逻辑说明书.md`

## 构建

先构建核心：

```powershell
dotnet build .\Awing.EnvironmentControl.Ecs.Core\Awing.EnvironmentControl.Ecs.Core.csproj --no-restore -v minimal
```

再构建模拟器：

```powershell
dotnet build .\Awing.EnvironmentControl.Ecs.Simulator\Awing.EnvironmentControl.Ecs.Simulator.csproj --no-restore -v minimal
```

首次需要还原时，可执行：

```powershell
dotnet restore .\Awing.EnvironmentControl.Ecs.Core\Awing.EnvironmentControl.Ecs.Core.csproj --ignore-failed-sources
dotnet restore .\Awing.EnvironmentControl.Ecs.Simulator\Awing.EnvironmentControl.Ecs.Simulator.csproj --ignore-failed-sources
```

## 运行模拟器

```powershell
dotnet run --project .\Awing.EnvironmentControl.Ecs.Simulator\Awing.EnvironmentControl.Ecs.Simulator.csproj --no-build
```

## 说明

- 控制核心和 UI 测试项目已经分离，UI 不承载控制决策本身。
- 当前 `ecs` 解决方案文件可保留用于工程组织，但在本环境里直接对两个项目分别构建更稳定。
