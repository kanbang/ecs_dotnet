# 环控器设计方案：EnvironmentControlConfiguration 正式字段设计表

本文基于两部分材料整理：

1. 参考实现代码链路
2. 当前 `src/Awing.EnvironmentControl.Domain/Models/EnvironmentControlConfiguration.cs`

目标不是解释现状，而是形成一份后续可直接用于重构的正式字段设计表。

设计原则：

1. 配置项只放“稳定工艺参数”和“设备静态参数”。
2. 运行时中间值不放进配置，而由解析器根据配置与环境输入计算。
3. 明确分离“理论需求风量配置”和“设备实现配置”。
4. 所有与参考实现强相关、但现模型缺失的配置项，必须显式补齐。

---

## 1. 总体结论

当前 `EnvironmentControlConfiguration` 可以保留顶层结构，但 `Ventilation` 节点需要扩展为更完整的业务树。

建议目标结构：

```text
EnvironmentControlConfiguration
|- Breeding
|- Ventilation
|  |- Strategy
|  |- NegativePressure
|  |- Rectification
|  |- ApparentTemperatureCompensation        // 新增
|  |- Dehumidification
|  |- GasRules
|  |- AirInlet                              // 新增
|  |- TransitionalLevels
|  |- LongitudinalLevels
|  |- VariableFanSettings                   // 新增
|  |- FanModelAirVolumeContrasts            // 新增
|  |- VariableFanModelAirVolumeContrasts    // 新增
|  |- DayAgeVentilationCurves
|  |- DayAgeRespiratoryCurves
|  |- DayAgeTemperatureCurves
|  |- DayAgeWeatherCurves
|  |- DayAgeWeightCurves
|- FanUnitSettings
|- StirringFan
```

---

## 2. 字段状态标记

- `保留`：现模型字段可以继续使用。
- `重命名/重释义`：现字段存在，但语义需要改严谨。
- `新增必需`：参考实现依赖，现模型缺失，必须补齐。
- `可选新增`：建议补齐，但当前最小闭环可暂缓。

---

## 3. 顶层结构设计表

| 路径 | 状态 | 类型 | 必需 | 说明 |
| --- | --- | --- | --- | --- |
| `Breeding` | 保留 | `BreedingInformationConfiguration` | 是 | 批次、日龄、存栏等基础生产信息。 |
| `Ventilation` | 保留并扩展 | `VentilationBusinessConfiguration` | 是 | 通风主业务配置根节点。 |
| `FanUnitSettings` | 保留 | `IReadOnlyList<FanUnitSettingsGroupConfiguration>` | 是 | 固定风机组与其包含的风机型号映射。 |
| `StirringFan` | 保留 | `StirringFanBusinessConfiguration` | 是 | 循环风机业务，独立于本文主线。 |

---

## 4. `BreedingInformationConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| `BreedingMode` | 保留 | `string?` | - | 否 | 养殖模式。 | 对通风核心求解非关键。 |
| `Batch` | 保留 | `int` | - | 是 | 批次号。 | |
| `BatchState` | 保留 | `bool` | - | 是 | 批次是否开始。 | 参考实现大量计算会以此短路。 |
| `DayAge` | 重命名/重释义 | `int` | d | 是 | 当前批次基准日龄。 | 若后续支持注入时钟，运行时日龄应由起始时间推导，不建议长期直接把“当前日龄”当静态配置。 |
| `CurrentQuantity` | 保留 | `int` | 只 | 是 | 当前存栏数。 | 参与最小基础风量。 |
| `AnimalType` | 保留 | `string?` | - | 否 | 动物类型。 | 当前通风主逻辑未直接使用。 |

建议说明：

- `BatchStartTime` 不应进入 `EnvironmentControlConfiguration`。
- 它属于环境输入/运行时快照，应由外部系统在规划调用时注入。
- 若后续需要按“批次开始时间 + 当前时刻”自动推导日龄，应在 `EnvironmentControlScenario` / `EnvironmentControlRuntimeState` 侧建模，而不是放进配置库。

---

## 5. `VentilationBusinessConfiguration`

### 5.1 根级字段

| 字段 | 状态 | 类型 | 必需 | 说明 |
| --- | --- | --- | --- | --- |
| `Strategy` | 保留 | `VentilationStrategyConfiguration` | 是 | 模式切换、周期、变化限制等主策略。 |
| `NegativePressure` | 保留 | `NegativePressureConfiguration` | 是 | 目标负压控制策略。 |
| `Rectification` | 保留并扩展 | `VentilationRectificationConfiguration` | 是 | 通风量修正项。 |
| `Dehumidification` | 保留 | `DehumidificationBusinessConfiguration` | 是 | 除湿规则。 |
| `GasRules` | 保留 | `IReadOnlyList<GasRuleConfiguration>` | 是 | CO2/NH3 风量修正规则。 |
| `TransitionalLevels` | 保留 | `IReadOnlyList<TransitionalVentilationLevelConfiguration>` | 是 | 最小/过渡共用档位。 |
| `LongitudinalLevels` | 保留 | `IReadOnlyList<LongitudinalVentilationLevelConfiguration>` | 是 | 纵向档位。 |
| `DayAgeVentilationCurves` | 保留 | `IReadOnlyList<DayAgeVentilationCurveEntry>` | 是 | 过渡上下限、最大风量、纵向档位限制。 |
| `DayAgeRespiratoryCurves` | 保留 | `IReadOnlyList<DayAgeRespiratoryCurveEntry>` | 是 | 呼吸量系数曲线。 |
| `DayAgeTemperatureCurves` | 保留但重释义 | `IReadOnlyList<DayAgeTemperatureCurveEntry>` | 是 | 存的是“偏差曲线”，不是全部最终目标值。 |
| `DayAgeWeatherCurves` | 保留 | `IReadOnlyList<DayAgeWeatherCurveEntry>` | 是 | 气体阈值、湿度、补偿系数等。 |
| `DayAgeWeightCurves` | 保留 | `IReadOnlyList<DayAgeWeightCurveEntry>` | 是 | 当前体重曲线。 |

### 5.2 必须新增的子节点

| 字段 | 状态 | 类型 | 必需 | 说明 |
| --- | --- | --- | --- | --- |
| `ApparentTemperatureCompensation` | 新增必需 | `ApparentTemperatureCompensationConfiguration` | 是 | 参考实现除湿判断依赖湿热补偿开关。 |
| `AirInlet` | 新增必需 | `AirInletBusinessConfiguration` | 是 | 风窗设备静态参数、档位开度映射、温差开窗配置。 |
| `VariableFanSettings` | 新增必需 | `IReadOnlyList<VariableFanSettingsConfiguration>` | 是 | 变频风机最小/最大频率、型号映射。 |
| `FanModelAirVolumeContrasts` | 新增必需 | `IReadOnlyList<FanModelAirVolumeContrastConfiguration>` | 是 | 固定风机型号在不同负压下风量对照。 |
| `VariableFanModelAirVolumeContrasts` | 新增必需 | `IReadOnlyList<VariableFanModelAirVolumeContrastConfiguration>` | 是 | 变频风机型号-频率-负压风量对照。 |

---

## 6. `VentilationStrategyConfiguration`

### 6.1 `OperatingModeCycle`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `VentOperatingMode` | 重命名建议 | `enum` | - | 是 | 通风运行模式。 | 当前 `string? VentOperatingMode` 建议改成枚举。 |
| `TranMiniCycleTime` | 保留 | `int` | s | 是 | 最小/过渡通风周期。 |
| `LongCycleTime` | 保留 | `int` | s | 是 | 纵向通风周期。 |
| `AirInletSustainOpen` | 保留 | `bool` | - | 是 | 风窗是否持续保持开度。 |

建议补充：

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `PlanningHorizonCycles` | 可选新增 | `int` | cycle | 否 | 默认一次规划几个未来周期。 |

### 6.2 `MiniVentilation`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `AutoAdjust` | 保留 | `bool` | - | 是 | 自动调整开关。 |
| `MinTempChange` | 保留 | `double` | `°C` | 是 | 最小温差触发。 |
| `MinVariation` | 保留 | `int` | `%` | 是 | 最小风量变化率。 |
| `MaxVariation` | 保留 | `int` | `%` | 是 | 最大风量变化率。 |

### 6.3 `TransitionalVentilation`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `AutoAdjust` | 保留 | `bool` | - | 是 | 自动调整开关。 |
| `AlternateRunNum` | 保留 | `int` | 台/组 | 是 | 初始交替运行数量。 |
| `MinVariation` | 保留 | `int` | `%` | 是 | 过渡风量最小变化率。 |
| `MaxVariation` | 保留 | `int` | `%` | 是 | 过渡风量最大变化率。 |

### 6.4 `LongitudinalVentilation`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `ExitTempDeviation` | 保留 | `double` | `°C` | 是 | 纵向退出偏差。 |
| `OutLowTempLimitDeviation` | 保留 | `double` | `°C` | 是 | 室外低温限制偏差。 |
| `LowIndoorAvgTemp` | 保留 | `double` | `°C` | 是 | 最低室内平均温度。 |
| `MinWindSpeedLimit` | 保留 | `double` | `m/s` | 是 | 进入纵向最小风速。 |

### 6.5 `AirVolumeChangeLimit`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `FanUnitMinCloseTime` | 保留 | `int` | s | 是 | 风机最小关闭时间。 |
| `FanUnitMinOpenTime` | 保留 | `int` | s | 是 | 风机最小开启时间。 |
| `UpgradeDelayTime` | 保留 | `int` | s | 是 | 升档/增风延时。 |
| `DownGradeDelayTime` | 保留 | `int` | s | 是 | 降档/减风延时。 |
| `EnableNPAirVolume` | 保留 | `bool` | - | 是 | 是否按负压风量求档位。 |

---

## 7. `NegativePressureConfiguration`

当前结构基本可用，但需要强调它的职责是“目标负压解析”，不是“档位风量换算表”。

### 7.1 根字段

| 字段 | 状态 | 类型 | 必需 | 说明 |
| --- | --- | --- | --- | --- |
| `PressureUnit` | 保留 | `string?` | 否 | 压力单位。 |
| `Transitional` | 保留 | `TransitionalNegativePressureConfiguration` | 是 | 过渡/最小阶段负压目标策略。 |
| `Longitudinal` | 保留 | `LongitudinalNegativePressureConfiguration` | 是 | 纵向阶段负压目标策略。 |

### 7.2 `TransitionalNegativePressureConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `IsActive` | 保留 | `bool` | - | 是 | 是否启用。 |
| `PressureHysteresis` | 保留 | `double` | 压差单位 | 是 | 压差滞后。 |
| `DelayTime` | 保留 | `int` | s | 是 | 反应延时。 |
| `PerformanceMode` | 保留 | `string?` | - | 否 | 性能模式。建议改枚举。 |
| `LowTemp` | 保留 | `double` | `°C` | 是 | 低温点。 |
| `LowTempPressure` | 保留 | `double` | 压差单位 | 是 | 低温目标负压。 |
| `HighTemp` | 保留 | `double` | `°C` | 是 | 高温点。 |
| `HighTempPressure` | 保留 | `double` | 压差单位 | 是 | 高温目标负压。 |
| `LowTempDiff` | 保留 | `double` | `°C` | 是 | 低温偏差点。 |
| `LowTempDiffPressure` | 保留 | `double` | 压差单位 | 是 | 低温偏差对应目标负压。 |
| `HighTempDiff` | 保留 | `double` | `°C` | 是 | 高温偏差点。 |
| `HighTempDiffPressure` | 保留 | `double` | 压差单位 | 是 | 高温偏差对应目标负压。 |

### 7.3 `LongitudinalNegativePressureConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `IsActive` | 保留 | `bool` | - | 是 | 是否启用。 |
| `PressureHysteresis` | 保留 | `double` | 压差单位 | 是 | 纵向负压滞后。 |
| `DelayTime` | 保留 | `int` | s | 是 | 延时。 |
| `TargetPressure` | 保留 | `double` | 压差单位 | 是 | 纵向目标负压。 |

---

## 8. `VentilationRectificationConfiguration`

当前模型只覆盖了“通风量修正”中的一部分，而且字段名需要与参考实现运行时用途一一对应。

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| `MiniRespiratoryCapacityRect` | 保留 | `double` | - | 是 | 呼吸量系数修正值。 | 参考实现真正用于最小基础风量。 |
| `MiniVentilationQuantityRect` | 保留但弱化 | `int` | `m3/h` | 否 | 最小通风量修正值。 | 参考主链中未见直接参与需求风量计算。 |
| `ComfortTemperatureRect` | 保留 | `double` | `°C` | 是 | 舒适温度修正值。 | |
| `TranVentMinValueRect` | 保留 | `int` | `m3/h` | 是 | 过渡最小风量修正。 | |
| `TranVentMaxValueRect` | 保留 | `int` | `m3/h` | 是 | 过渡最大风量修正。 | |
| `StartLongWindTempDeviationRect` | 保留 | `double` | `°C` | 是 | 纵向启用温度修正。 | |
| `IsLongTerm` | 保留 | `bool` | - | 是 | 是否长期有效。 | |
| `RectificationDuration` | 保留 | `int` | h | 是 | 修正有效时长。 | |
| `StartTime` | 保留 | `DateTimeOffset?` | - | 否 | 修正开始时刻。 | |

建议新增到同一节点或并列运行时修正节点：

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `TargetTempRectificationSource` | 可选新增 | `enum/string` | - | 否 | 目标温度修正来源。 |
| `FixedTempCompensationPolicy` | 可选新增 | `object` | - | 否 | 固定温补配置来源。 |
| `DayNightTempCompensationPolicy` | 可选新增 | `object` | - | 否 | 昼夜温补配置来源。 |

说明：

- `TargetTempRectificationValue`
- `FixedTempCompValue`
- `DayNightTempCompValue`

在参考系统中是运行时值，不在本文已知的 `VentilationQuantityRectification` 中直接定义。

如果我们的 `EnvironmentControlConfiguration` 要完整承载“目标温度合成来源”，必须给它们配置来源。

---

## 9. `DehumidificationBusinessConfiguration`

当前模型与参考实现高度一致，可保留。

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `EnabledStatus` | 保留 | `bool` | - | 是 | 总开关。 |
| `StartDayAge` | 保留 | `int` | d | 是 | 起始日龄。 |
| `StopDayAge` | 保留 | `int` | d | 是 | 终止日龄。 |
| `StartTime` | 保留 | `string?` | `HH:mm` | 是 | 起始时刻。 |
| `StopTime` | 保留 | `string?` | `HH:mm` | 是 | 终止时刻。 |
| `WHStopDisposeHumidity` | 保留 | `bool` | - | 是 | 湿热补偿时停止除湿。 |
| `UnderHeatStopDisposeHumidity` | 保留 | `bool` | - | 是 | 低于加热阈值时停止除湿。 |
| `StartDisposeHumidityDeviation` | 保留 | `double` | `%RH` | 是 | 除湿启动偏差。 |
| `StopDisposeHumidityDeviation` | 保留 | `double` | `%RH` | 是 | 除湿停止偏差。 |
| `DisposeHumidityAirVolumeAdd` | 保留 | `int` | `%` | 是 | 除湿加风百分比。 |
| `NormallyOpen` | 保留 | `bool` | - | 是 | 是否全天有效。 |

---

## 10. `GasRuleConfiguration`

建议保留现结构，但把 `GasType` 改成枚举。

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `GasType` | 重命名建议 | `enum` | - | 是 | `CO2` / `NH3`。 |
| `StartDayAge` | 保留 | `int` | d | 是 | 生效起始日龄。 |
| `StopDayAge` | 保留 | `int` | d | 是 | 生效结束日龄。 |
| `StartTime` | 保留 | `string?` | `HH:mm` | 是 | 生效起始时刻。 |
| `StopTime` | 保留 | `string?` | `HH:mm` | 是 | 生效结束时刻。 |
| `UpperLimitDeviation` | 保留 | `double` | ppm / mg/m3 | 是 | 上限偏差。 |
| `ExceedUpperLimitAirVolumeAdd` | 保留 | `int` | `%` | 是 | 超上限增风比例。 |
| `LowerLimitDeviation` | 保留 | `double?` | ppm | 条件必需 | CO2 下限偏差。 |
| `UnderUpperLimitAirVolumeReduce` | 保留 | `int?` | `%` | 条件必需 | CO2 低于下限减风比例。 |
| `NormallyOpen` | 保留 | `bool` | - | 是 | 是否全天有效。 |

建议补充约束：

- `NH3` 可不要求下限相关字段。
- `CO2` 必须同时配置下限字段。

---

## 11. `TransitionalVentilationLevelConfiguration`

这部分是最关键的设备实现输入之一，当前结构基本对，但需要加严约束。

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `Sort` | 保留 | `int` | - | 是 | 档位排序。 |
| `LevelName` | 保留 | `string?` | - | 是 | 档位名，如 `档位1`。 |
| `AirVolume` | 重命名建议 | `AirVolumeRangeConfiguration` | `m3/h` | 是 | 普通风量区间 `[min,max]`。 |
| `MinOpenDuration` | 保留 | `int` | s | 是 | 档位最小开启时长。 |
| `FanUnitList` | 保留 | `IReadOnlyList<FanUnitConfiguration>` | - | 是 | 固定风机组集合。 |
| `VariableFanUnitList` | 保留 | `IReadOnlyList<VariableFanUnitConfiguration>` | - | 是 | 变频风机集合。 |

建议新增约束性字段：

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `LevelCode` | 可选新增 | `string` | - | 否 | 稳定标识，不依赖中文档位名。 |

建议说明：

- `AirVolume` 是普通风量区间。
- 负压风量区间不是配置字段，而是运行时由设备对照表推导。

---

## 12. `LongitudinalVentilationLevelConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `LevelName` | 保留 | `string?` | - | 是 | 档位名。 |
| `LevelAirVolume` | 保留 | `int` | `m3/h` | 是 | 纵向档位目标风量。 |
| `StartTempDeviation` | 保留 | `double` | `°C` | 是 | 相对 `TargetStartLongWindTemp` 的启动偏差。 |
| `VenFanUnitList` | 保留 | `IReadOnlyList<FanUnitConfiguration>` | - | 是 | 固定风机组集合。 |
| `VariableFanUnitList` | 保留 | `IReadOnlyList<VariableFanUnitConfiguration>` | - | 是 | 变频风机集合。 |

建议新增：

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `LevelCode` | 可选新增 | `string` | - | 否 | 稳定档位标识。 |

---

## 13. `FanUnitConfiguration`

| 字段 | 状态 | 类型 | 必需 | 说明 |
| --- | --- | --- | --- | --- |
| `Name` | 保留 | `string?` | 是 | 风机组名称。 |
| `TotalAirVolume` | 保留但弱化 | `int` | 是 | 额定总风量。 | 启用负压时实际可被型号对照表覆盖。 |
| `OperatingMode` | 重命名建议 | `enum` | 是 | `Sustain` / `Circulate` / `Alternately`。 |

---

## 14. `VariableFanUnitConfiguration`

当前模型缺了“最大频率”的静态能力描述，所以只能从其他地方补。正式设计建议保留当前节点，但把设备能力放进独立 `VariableFanSettings`。

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `Name` | 保留 | `string?` | - | 是 | 风机名称。 |
| `ModelName` | 保留 | `string?` | - | 是 | 型号名。 |
| `OpenFrequency` | 保留 | `int` | Hz / %频率档 | 是 | 档位初始频率。 |

---

## 15. 曲线配置正式字段表

### 15.1 `DayAgeVentilationCurveEntry`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `DayAge` | 保留 | `int` | d | 是 | 日龄。 |
| `TranVentMinValue` | 保留 | `int` | `m3/h` | 是 | 过渡最小风量原始值。 |
| `TranVentMaxValue` | 保留 | `int` | `m3/h` | 是 | 过渡最大风量原始值。 |
| `MaxValueLimit` | 保留 | `int` | `m3/h` | 是 | 最大风量限制。 |
| `LongVentLevelLimit` | 保留 | `int` | level | 是 | 纵向最高允许档位。 |

### 15.2 `DayAgeRespiratoryCurveEntry`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `DayAge` | 保留 | `int` | d | 是 | 日龄。 |
| `Points` | 保留 | `IReadOnlyList<OutdoorRespiratoryPoint>` | - | 是 | 室外温度到呼吸量系数映射。 |

`OutdoorRespiratoryPoint`：

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `OutdoorTemp` | 保留 | `int` | `°C` | 是 | 室外温度。 |
| `TargetValue` | 保留 | `double` | - | 是 | 呼吸量系数。 |

### 15.3 `DayAgeTemperatureCurveEntry`

这里最容易误解。参考实现中的大多数项是“相对目标温度的偏差”，不是最终目标值。

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `DayAge` | 保留 | `int` | d | 是 | 日龄。 |
| `TargetTemperature` | 保留 | `double` | `°C` | 是 | 原始目标温度。 |
| `ComfortTemperature` | 重命名建议 | `double` | `°C`偏差 | 是 | 建议改名 `ComfortTemperatureDeviation`。 |
| `LowAlarmTemperature` | 重命名建议 | `double` | `°C`偏差 | 是 | 建议改名 `LowAlarmTemperatureDeviation`。 |
| `UpperAlarmTemperature` | 重命名建议 | `double` | `°C`偏差 | 是 | 建议改名 `UpperAlarmTemperatureDeviation`。 |
| `LongUpperAlarmTemperature` | 重命名建议 | `double` | `°C`偏差 | 是 | 建议改名 `LongUpperAlarmTemperatureDeviation`。 |
| `StartHeatingTemperature` | 重命名建议 | `double` | `°C`偏差 | 是 | 建议改名 `StartHeatingTemperatureDeviation`。 |
| `StartLongWindTemperature` | 重命名建议 | `double` | `°C`偏差 | 是 | 建议改名 `StartLongWindTemperatureDeviation`。 |
| `StartRefrigerationTemperature` | 重命名建议 | `double` | `°C`偏差 | 是 | 建议改名 `StartRefrigerationTemperatureDeviation`。 |

### 15.4 `DayAgeWeatherCurveEntry`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `DayAge` | 保留 | `int` | d | 是 | 日龄。 |
| `HumidityHeatCompCoefficient` | 保留 | `double` | - | 是 | 湿热补偿系数。 |
| `AirCoolingCompCoefficient` | 保留 | `double` | - | 是 | 风冷补偿系数。 |
| `CO2UpperLimit` | 保留 | `int` | ppm | 是 | CO2 目标上限。 |
| `CO2LowerLimit` | 保留 | `int` | ppm | 是 | CO2 目标下限。 |
| `NH3UpperLimit` | 保留 | `int` | ppm 或 mg/m3 | 是 | NH3 目标上限。 |
| `HeatStressIndex` | 保留 | `double` | - | 否 | 热应激指数。 |
| `TargetHumidity` | 保留 | `double` | `%RH` | 是 | 目标湿度。 |

### 15.5 `DayAgeWeightCurveEntry`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `DayAge` | 保留 | `int` | d | 是 | 日龄。 |
| `Weight` | 保留 | `double` | kg | 是 | 目标体重。 |

---

## 16. 新增：`ApparentTemperatureCompensationConfiguration`

参考实现中，除湿逻辑依赖湿热补偿是否激活，因此它必须进入正式配置模型。

建议结构：

```csharp
public sealed class ApparentTemperatureCompensationConfiguration
{
    public required HumidityHeatCompensationConfiguration HumidityHeat { get; init; }
    public required AirCoolingCompensationConfiguration AirCooling { get; init; }
}
```

### 16.1 `HumidityHeatCompensationConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `IsActive` | 新增必需 | `bool` | - | 是 | 是否启用湿热补偿。 |
| `StartDayAge` | 新增必需 | `int` | d | 是 | 启用日龄。 |
| `StopDayAge` | 新增必需 | `int` | d | 是 | 停用日龄。 |
| `StartTime` | 新增必需 | `string` | `HH:mm` | 是 | 启用时刻。 |
| `StopTime` | 新增必需 | `string` | `HH:mm` | 是 | 停用时刻。 |
| `CompHumidityUpperLimit` | 新增必需 | `double` | `%RH` | 是 | 补偿湿度上限。 |
| `CompHumidityLowerLimit` | 新增必需 | `double` | `%RH` | 是 | 补偿湿度下限。 |
| `HumidityHysteresis` | 新增必需 | `double` | `%RH` | 是 | 湿度滞后。 |
| `ReactionTime` | 新增必需 | `int` | s | 是 | 反应时间。 |
| `MaxCompensationTemp` | 新增必需 | `double` | `°C` | 是 | 最大补偿温度。 |
| `NormallyOpen` | 新增必需 | `bool` | - | 是 | 全天有效。 |

### 16.2 `AirCoolingCompensationConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `IsActive` | 新增必需 | `bool` | - | 是 | 是否启用风冷补偿。 |
| `IsTunnelVentilationActive` | 新增必需 | `bool` | - | 是 | 仅纵向启用还是全模式启用。 |
| `StartDayAge` | 新增必需 | `int` | d | 是 | 启用日龄。 |
| `StopDayAge` | 新增必需 | `int` | d | 是 | 停用日龄。 |
| `StartTime` | 新增必需 | `string` | `HH:mm` | 是 | 启用时刻。 |
| `StopTime` | 新增必需 | `string` | `HH:mm` | 是 | 停用时刻。 |
| `NormallyOpen` | 新增必需 | `bool` | - | 是 | 全天有效。 |

---

## 17. 新增：`AirInletBusinessConfiguration`

参考实现中风窗控制并不是单一开度百分比，需要三类配置共同参与：

1. 风窗设备静态参数
2. 档位到风窗组开度映射
3. 温差控制模式配置

建议结构：

```csharp
public sealed class AirInletBusinessConfiguration
{
    public required AirInletTempDiffAdjustConfiguration TempDiffAdjust { get; init; }
    public required IReadOnlyList<AirInletEquipmentConfiguration> Equipments { get; init; }
    public required IReadOnlyList<FanAirInletMappingConfiguration> LevelMappings { get; init; }
}
```

### 17.1 `AirInletTempDiffAdjustConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `IsActive` | 新增必需 | `bool` | - | 是 | 是否启用温差开窗控制。 |
| `Variation` | 新增必需 | `int` | 角度或开度步长 | 是 | 每偏差 `x°C` 的开窗变化量。 |
| `MaxVariation` | 新增必需 | `int` | 角度或开度步长 | 是 | 最大变化量。 |
| `TempDiffHysteresis` | 新增必需 | `double` | `°C` | 是 | 温差滞后。 |
| `TempDiffHysteresisTime` | 新增必需 | `int` | s | 是 | 滞后时间。 |
| `TempDiffMinValue` | 新增必需 | `double` | `°C` | 是 | 最小有效温差。 |

### 17.2 `AirInletEquipmentConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `Name` | 新增必需 | `string` | - | 是 | 风窗设备名。 |
| `MaxOpeningAngle` | 新增必需 | `int` | `°` | 是 | 最大开启角度。 |
| `MinOpeningAngle` | 新增必需 | `int` | `°` | 是 | 最小开启角度。 |
| `OpenTime` | 新增必需 | `int` | s | 是 | 从关到开动作时间。 |
| `CloseTime` | 新增必需 | `int` | s | 是 | 从开到关动作时间。 |
| `SecondOpenAngle` | 新增必需 | `double` | `°/s` | 是 | 每秒开启角度。 |
| `SecondCloseAngle` | 新增必需 | `double` | `°/s` | 是 | 每秒关闭角度。 |
| `PullRodCompensationRatio` | 新增必需 | `int` | `%` | 是 | 拉杆补偿比例。 |
| `Quantity` | 新增必需 | `int` | 扇 | 是 | 风窗数量。 |
| `Width` | 新增必需 | `double` | m | 是 | 宽度。 |
| `Height` | 新增必需 | `double` | m | 是 | 高度。 |
| `AirInletMode` | 新增必需 | `enum` | - | 是 | 风窗模式。 |
| `MinOpeningAngleArea` | 新增必需 | `double` | `m2` | 是 | 最小角度有效面积。 |
| `MaxOpeningAngleArea` | 新增必需 | `double` | `m2` | 是 | 最大角度有效面积。 |
| `IsActive` | 新增必需 | `bool` | - | 是 | 是否启用。 |

### 17.3 `FanAirInletMappingConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `VentId` | 新增必需 | `int` | - | 是 | 档位编号。 |
| `LevelName` | 新增必需 | `string` | - | 是 | 档位名。 |
| `VentilationMode` | 新增必需 | `enum` | - | 是 | 过渡/纵向。 |
| `AirInletList` | 新增必需 | `IReadOnlyList<AirInletOpeningItemConfiguration>` | - | 是 | 该档位风窗组开度。 |

---

## 18. 新增：变频与风量对照配置

### 18.1 `VariableFanSettingsConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `Name` | 新增必需 | `string` | - | 是 | 风机名称。 |
| `MinOpenFrequency` | 新增必需 | `int` | Hz / %频率档 | 是 | 最小开启频率。 |
| `MaxOpenFrequency` | 新增必需 | `int` | Hz / %频率档 | 是 | 最大开启频率。 |
| `ModelName` | 新增必需 | `string` | - | 是 | 型号名。 |

### 18.2 `FanModelAirVolumeContrastConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `ModelName` | 新增必需 | `string` | - | 是 | 固定风机型号。 |
| `NegativePressure` | 新增必需 | `int` | 压差单位 | 是 | 负压点。 |
| `AirVolume` | 新增必需 | `int` | `m3/h` | 是 | 普通风量。 |
| `NPAirVolume` | 新增必需 | `int` | `m3/h` | 是 | 该负压点的风量。 |

### 18.3 `VariableFanModelAirVolumeContrastConfiguration`

| 字段 | 状态 | 类型 | 单位 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `ModelName` | 新增必需 | `string` | - | 是 | 变频风机型号。 |
| `Frequency` | 新增必需 | `int` | Hz / %频率档 | 是 | 频率点。 |
| `NegativePressure` | 新增必需 | `int` | 压差单位 | 是 | 负压点。 |
| `AirVolume` | 新增必需 | `int` | `m3/h` | 是 | 普通风量。 |
| `NPAirVolume` | 新增必需 | `int` | `m3/h` | 是 | 负压风量。 |

---

## 19. 与当前模型的一一映射结论

### 19.1 可以直接保留的部分

- `Breeding`
- `Strategy`
- `NegativePressure`
- `Dehumidification`
- `GasRules`
- `TransitionalLevels`
- `LongitudinalLevels`
- 五类日龄曲线
- `FanUnitSettings`

### 19.2 必须改名或改语义的部分

- `VentOperatingMode`：从 `string` 改 `enum`
- `GasType`：从 `string` 改 `enum`
- `FanUnitConfiguration.OperatingMode`：从 `string` 改 `enum`
- `DayAgeTemperatureCurveEntry` 中除 `TargetTemperature` 外的大多数字段，应明确为 `Deviation`
- `TransitionalVentilationLevelConfiguration.AirVolume`：建议改成显式区间对象，而不是匿名数组

### 19.3 当前模型缺失、必须补齐的部分

- `ApparentTemperatureCompensation`
- `AirInlet`
- `VariableFanSettings`
- `FanModelAirVolumeContrasts`
- `VariableFanModelAirVolumeContrasts`

说明：

- `BatchStartTime` 本身不应补到配置模型里。
- 若业务必须按时间推导日龄，需要在环境输入层补“批次开始时间”或“当前精确日龄”。

---

## 20. 推荐的最终 C# 方向

建议后续 `EnvironmentControlConfiguration` 至少演进到下面这个层级：

```csharp
public sealed class EnvironmentControlConfiguration
{
    public required BreedingInformationConfiguration Breeding { get; init; }
    public required VentilationBusinessConfiguration Ventilation { get; init; }
    public required IReadOnlyList<FanUnitSettingsGroupConfiguration> FanUnitSettings { get; init; }
    public required StirringFanBusinessConfiguration StirringFan { get; init; }
}

public sealed class VentilationBusinessConfiguration
{
    public required VentilationStrategyConfiguration Strategy { get; init; }
    public required NegativePressureConfiguration NegativePressure { get; init; }
    public required VentilationRectificationConfiguration Rectification { get; init; }
    public required ApparentTemperatureCompensationConfiguration ApparentTemperatureCompensation { get; init; }
    public required DehumidificationBusinessConfiguration Dehumidification { get; init; }
    public required IReadOnlyList<GasRuleConfiguration> GasRules { get; init; }
    public required AirInletBusinessConfiguration AirInlet { get; init; }
    public required IReadOnlyList<TransitionalVentilationLevelConfiguration> TransitionalLevels { get; init; }
    public required IReadOnlyList<LongitudinalVentilationLevelConfiguration> LongitudinalLevels { get; init; }
    public required IReadOnlyList<VariableFanSettingsConfiguration> VariableFanSettings { get; init; }
    public required IReadOnlyList<FanModelAirVolumeContrastConfiguration> FanModelAirVolumeContrasts { get; init; }
    public required IReadOnlyList<VariableFanModelAirVolumeContrastConfiguration> VariableFanModelAirVolumeContrasts { get; init; }
    public required IReadOnlyList<DayAgeVentilationCurveEntry> DayAgeVentilationCurves { get; init; }
    public required IReadOnlyList<DayAgeRespiratoryCurveEntry> DayAgeRespiratoryCurves { get; init; }
    public required IReadOnlyList<DayAgeTemperatureCurveEntry> DayAgeTemperatureCurves { get; init; }
    public required IReadOnlyList<DayAgeWeatherCurveEntry> DayAgeWeatherCurves { get; init; }
    public required IReadOnlyList<DayAgeWeightCurveEntry> DayAgeWeightCurves { get; init; }
}
```

---

## 21. 一页结论

如果后续目标是让 `Domain` 真的能对齐参考系统，正式字段设计必须保证下面三件事：

1. 理论需求风量配置和设备实现配置分离。
2. 负压风量换算表、变频能力表、风窗映射表必须进入配置模型。
3. 温度相关字段必须区分“原始目标值”和“相对偏差值”，不能继续混名。

按这份字段表调整后，`EnvironmentControlConfiguration` 才能支撑后续把参考代码里的真实逻辑完整迁入。

---

## 22. 配置字段到运行时派生值映射表

这一节只列“最关键、最容易偏掉”的派生值，便于后续把 `Configuration -> RuntimeContext` 做成独立解析器。

| 运行时派生值 | 配置来源 | 主要公式/规则 | 主要用途 |
| --- | --- | --- | --- |
| `OriginalTargetTemp` | `DayAgeTemperatureCurves.TargetTemperature` | 日龄插值 + 分钟插值 | 温度目标基值 |
| `OriginalTargetComfortTemp` | `OriginalTargetTemp` + `DayAgeTemperatureCurves.ComfortTemperatureDeviation` | 原始目标温度 + 舒适温差偏差 | 最小/过渡模式边界 |
| `OriginalTargetStartLongWindTemp` | `OriginalTargetTemp` + `DayAgeTemperatureCurves.StartLongWindTemperatureDeviation` | 原始目标温度 + 纵向启用温差偏差 | 纵向进入阈值基值 |
| `TargetTemp` | `OriginalTargetTemp` + 温度修正来源 | `OriginalTargetTemp + TargetTempRectificationValue + FixedTempCompValue + DayNightTempCompValue` | 当前目标温度 |
| `TargetComfortTemp` | `OriginalTargetComfortTemp` + 温度修正来源 + `Rectification.ComfortTemperatureRect` | 参考实现合成公式 | 最小/过渡分界点 |
| `TargetStartLongWindTemp` | `OriginalTargetStartLongWindTemp` + 温度修正来源 + `Rectification.StartLongWindTempDeviationRect` | 参考实现合成公式 | 纵向启用温度 |
| `OriginalTargetRespiratoryCapacity` | `DayAgeRespiratoryCurves` | 日龄 + 分钟 + 室外温度插值 | 呼吸量系数原始值 |
| `TargetRespiratoryCapacity` | `OriginalTargetRespiratoryCapacity` + `Rectification.MiniRespiratoryCapacityRect` | 原始呼吸量系数 + 修正值 | 最小基础风量、全局最小风量下限 |
| `TranVentMinVentilation` | `DayAgeVentilationCurves.TranVentMinValue` | 日龄插值 + 分钟插值 | 过渡原始下限 |
| `TranVentMaxVentilation` | `DayAgeVentilationCurves.TranVentMaxValue` | 日龄插值 + 分钟插值 | 过渡原始上限 |
| `tranVentMinVolume` | `TranVentMinVentilation` + `Rectification.TranVentMinValueRect` | 参考实现合成公式 | 过渡通风下限 |
| `tranVentMaxVolume` | `TranVentMaxVentilation` + `Rectification.TranVentMaxValueRect` | 参考实现合成公式 | 过渡通风上限 |
| `MaxVentilationLimit` | `DayAgeVentilationCurves.MaxValueLimit` | 日龄插值 + 分钟插值 | 全局风量上限 |
| `LongVentLevelLimit` | `DayAgeVentilationCurves.LongVentLevelLimit` | 按当前日龄取档位限制 | 纵向最高档位限制 |
| `TargetCO2UpperLimit` | `DayAgeWeatherCurves.CO2UpperLimit` | 日龄插值 | 气体上限基值 |
| `TargetCO2LowerLimit` | `DayAgeWeatherCurves.CO2LowerLimit` | 日龄插值 | 气体下限基值 |
| `TargetNH3UpperLimit` | `DayAgeWeatherCurves.NH3UpperLimit` | 日龄插值 | NH3 上限基值 |
| `TargetHumidity` | `DayAgeWeatherCurves.TargetHumidity` | 日龄插值 | 除湿目标湿度 |
| `TargetNegativePressure` | `NegativePressure` + 当前模式 + 当前温差 | 负压控制策略解析 | 负压风量换算输入 |
| `ResolvedTranLevelRange` | `TransitionalLevels` + `EnableNPAirVolume` + 负压风量对照 | 普通风量区间或负压区间 | 过渡档位映射 |
| `ResolvedLongLevelVolume` | `LongitudinalLevels` + `EnableNPAirVolume` + 负压风量对照 | 普通风量或负压风量最近映射 | 纵向档位映射 |
| `AirInletLevelOpening` | `AirInlet.LevelMappings` | 按模式 + 档位取风窗组开度 | 风窗动作计划 |
| `HumidityHeatCompActive` | `ApparentTemperatureCompensation.HumidityHeat` + `DayAgeWeatherCurves.HumidityHeatCompCoefficient` + 环境输入 | 日龄、时段、湿度阈值、滞后、反应时间共同决定 | 除湿禁用判断 |

---

## 23. 最小可落地重构批次

为了避免一次性改太大，建议把模型和逻辑迁移分 4 个批次完成。

### 批次 1：先补齐缺失配置模型

目标：

- 只动配置模型，不动主业务求解。

建议新增：

- `ApparentTemperatureCompensationConfiguration`
- `AirInletBusinessConfiguration`
- `VariableFanSettingsConfiguration`
- `FanModelAirVolumeContrastConfiguration`
- `VariableFanModelAirVolumeContrastConfiguration`
- 温度曲线字段重命名为 `Deviation`

完成标志：

- `EnvironmentControlConfiguration` 能完整承载参考实现所需静态配置。

### 批次 2：抽运行时解析层

目标：

- 建立独立的 `VentilationRuntimeContextResolver`。

负责派生：

- 温度目标族
- 呼吸量系数
- 过渡风量上下限
- 气体阈值
- 湿度目标
- 当前目标负压

完成标志：

- 决策层不再直接碰曲线明细和原始配置细节。

### 批次 3：抽理论需求风量层

目标：

- 建立独立的 `VentilationDemandCalculator`。

负责：

- 模式判定
- 理论需求风量
- 气体/除湿修正
- 同模式延时平滑
- 跨模式逐档切换决策

完成标志：

- 输出仍是“风量 + 模式 + 目标档位”，不涉及设备时长。

### 批次 4：抽设备实现层

目标：

- 建立独立的 `VentilationRealizationSolver` 与 `AirInletActionPlanner`。

负责：

- 负压风量换算
- 档位映射
- `Sustain -> 变频 -> 开启时长 -> 交替数量`
- 风窗先后动作
- 周期内重算与冻结规则

完成标志：

- 设备实现层可以独立测试，不污染理论风量 Domain。

---

## 24. 建议同步调整的命名

为了减少后续误用，建议在模型层直接把几个高风险字段改名。

| 当前名 | 建议名 | 原因 |
| --- | --- | --- |
| `DayAgeTemperatureCurveEntry.ComfortTemperature` | `ComfortTemperatureDeviation` | 参考语义是偏差，不是最终舒适温度。 |
| `DayAgeTemperatureCurveEntry.LowAlarmTemperature` | `LowAlarmTemperatureDeviation` | 同上。 |
| `DayAgeTemperatureCurveEntry.UpperAlarmTemperature` | `UpperAlarmTemperatureDeviation` | 同上。 |
| `DayAgeTemperatureCurveEntry.LongUpperAlarmTemperature` | `LongUpperAlarmTemperatureDeviation` | 同上。 |
| `DayAgeTemperatureCurveEntry.StartHeatingTemperature` | `StartHeatingTemperatureDeviation` | 同上。 |
| `DayAgeTemperatureCurveEntry.StartLongWindTemperature` | `StartLongWindTemperatureDeviation` | 同上。 |
| `DayAgeTemperatureCurveEntry.StartRefrigerationTemperature` | `StartRefrigerationTemperatureDeviation` | 同上。 |
| `VentilationOperatingMode.VentOperatingMode` | `ModePolicy` 或 `OperatingMode` | 避免双重 Mode 命名。 |
| `GasRuleConfiguration.GasType` | `GasKind` | 建议枚举化。 |
| `TransitionalVentilationLevelConfiguration.AirVolume` | `AirVolumeRange` | 避免数组语义模糊。 |
| `FanUnitConfiguration.OperatingMode` | `OperationMode` | 建议枚举化并统一命名。 |

---

## 25. 后续代码改造时的强约束

后面真正改 `Domain` 时，建议把下面几条当成硬约束：

1. `Configuration` 里不放 `TargetTemp`、`TargetComfortTemp`、`TargetStartLongWindTemp` 这类运行时合成值。
2. `Configuration` 里不放“当前需求风量”“当前档位”“当前风窗开度”这类状态值。
3. 任何负压档位风量都必须由型号风量对照表动态推导，不能写死回档位配置。
4. 风窗配置与风机配置必须并列存在，不能只保留一个简化的开度百分比函数。
5. 最小/过渡/纵向的理论风量决策，不得直接混入设备开启时长求解。
