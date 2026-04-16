using System.Text.RegularExpressions;

namespace Awing.EnvironmentControl.App.ViewModels;

internal sealed record BusinessMetadata(string BusinessMeaning, string DatabaseLocation);

internal static class BusinessMetadataCatalog
{
    private static readonly Regex IndexRegex = new(@"\[\d+\]", RegexOptions.Compiled);

    private static readonly Dictionary<string, string> PropertyNames = new(StringComparer.Ordinal)
    {
        ["BreedingMode"] = "养殖模式",
        ["Batch"] = "批次号",
        ["BatchState"] = "批次状态",
        ["DayAge"] = "日龄",
        ["CurrentQuantity"] = "当前存栏",
        ["AnimalType"] = "动物类型",

        ["OperatingModeCycle"] = "运行模式周期",
        ["VentOperatingMode"] = "通风运行模式",
        ["TranMiniCycleTime"] = "过渡通风最小循环时间",
        ["LongCycleTime"] = "纵向通风循环时间",
        ["AirInletSustainOpen"] = "进风口常开",

        ["MiniVentilation"] = "最小通风策略",
        ["TransitionalVentilation"] = "过渡通风策略",
        ["LongitudinalVentilation"] = "纵向通风策略",
        ["AirVolumeChangeLimit"] = "风量变化限制",
        ["AutoAdjust"] = "自动调节",
        ["MinTempChange"] = "最小温差变化",
        ["MinVariation"] = "最小变化量",
        ["MaxVariation"] = "最大变化量",
        ["AlternateRunNum"] = "交替运行数量",
        ["ExitTempDeviation"] = "退出纵向温差",
        ["OutLowTempLimitDeviation"] = "室外低温限制偏差",
        ["LowIndoorAvgTemp"] = "舍内最低平均温度",
        ["MinWindSpeedLimit"] = "最小风速限制",
        ["FanUnitMinCloseTime"] = "风机最小关闭时间",
        ["FanUnitMinOpenTime"] = "风机最小开启时间",
        ["UpgradeDelayTime"] = "升级延时",
        ["DownGradeDelayTime"] = "降级延时",
        ["EnableNPAirVolume"] = "启用负压风量",

        ["PressureUnit"] = "压力单位",
        ["Transitional"] = "过渡通风负压",
        ["Longitudinal"] = "纵向通风负压",
        ["IsActive"] = "是否启用",
        ["PressureHysteresis"] = "压力回差",
        ["DelayTime"] = "延迟时间",
        ["PerformanceMode"] = "性能模式",
        ["LowTemp"] = "低温点",
        ["LowTempPressure"] = "低温目标负压",
        ["HighTemp"] = "高温点",
        ["HighTempPressure"] = "高温目标负压",
        ["LowTempDiff"] = "低温温差点",
        ["LowTempDiffPressure"] = "低温温差负压",
        ["HighTempDiff"] = "高温温差点",
        ["HighTempDiffPressure"] = "高温温差负压",
        ["TargetPressure"] = "目标负压",

        ["MiniRespiratoryCapacityRect"] = "呼吸量修正值",
        ["MiniVentilationQuantityRect"] = "最小通风量修正值",
        ["ComfortTemperatureRect"] = "舒适温度修正值",
        ["TranVentMinValueRect"] = "过渡最小风量修正值",
        ["TranVentMaxValueRect"] = "过渡最大风量修正值",
        ["StartLongWindTempDeviationRect"] = "纵向启动温差修正值",
        ["IsLongTerm"] = "长期生效",
        ["RectificationDuration"] = "修正持续时长",
        ["StartTime"] = "开始时间",

        ["EnabledStatus"] = "启用状态",
        ["StopDayAge"] = "停止日龄",
        ["StopTime"] = "结束时间",
        ["WHStopDisposeHumidity"] = "湿热补偿时停止除湿",
        ["UnderHeatStopDisposeHumidity"] = "加热时停止除湿",
        ["StartDisposeHumidityDeviation"] = "开始除湿湿度偏差",
        ["StopDisposeHumidityDeviation"] = "停止除湿湿度偏差",
        ["DisposeHumidityAirVolumeAdd"] = "除湿增加风量",
        ["NormallyOpen"] = "常开",

        ["GasType"] = "气体类型",
        ["UpperLimitDeviation"] = "上限偏差",
        ["ExceedUpperLimitAirVolumeAdd"] = "超上限增加风量",
        ["LowerLimitDeviation"] = "下限偏差",
        ["UnderUpperLimitAirVolumeReduce"] = "低于下限减少风量",

        ["Sort"] = "排序",
        ["LevelName"] = "档位名称",
        ["AirVolume"] = "风量数组",
        ["MinOpenDuration"] = "最小开启时长",
        ["FanUnitList"] = "定频风机列表",
        ["VariableFanUnitList"] = "变频风机列表",
        ["VenFanUnitList"] = "纵向定频风机列表",
        ["Name"] = "名称",
        ["TotalAirVolume"] = "总风量",
        ["OperatingMode"] = "运行模式",
        ["ModelName"] = "型号",
        ["OpenFrequency"] = "开启频率",
        ["LevelAirVolume"] = "档位风量",
        ["StartTempDeviation"] = "启动温差",

        ["Points"] = "点位列表",
        ["OutdoorTemp"] = "室外温度",
        ["TargetValue"] = "目标值",
        ["TargetTemperature"] = "目标温度",
        ["ComfortTemperature"] = "舒适温度",
        ["LowAlarmTemperature"] = "低温报警温度",
        ["UpperAlarmTemperature"] = "高温报警温度",
        ["LongUpperAlarmTemperature"] = "纵向高温报警温度",
        ["StartHeatingTemperature"] = "开始加热温度",
        ["StartLongWindTemperature"] = "开始纵向通风温度",
        ["StartRefrigerationTemperature"] = "开始制冷温度",
        ["HumidityHeatCompCoefficient"] = "湿热补偿系数",
        ["AirCoolingCompCoefficient"] = "风冷补偿系数",
        ["CO2UpperLimit"] = "CO2 上限",
        ["CO2LowerLimit"] = "CO2 下限",
        ["NH3UpperLimit"] = "NH3 上限",
        ["HeatStressIndex"] = "热应激指数",
        ["TargetHumidity"] = "目标湿度",
        ["Weight"] = "目标体重",

        ["MinRunTime"] = "最小运行时间",
        ["Fans"] = "搅拌风机列表",
        ["Equipment"] = "设备名称",
        ["SpaceTimeFanSync"] = "与时控风机同步",
        ["SpaceTimeFanAsync"] = "与时控风机异步",
        ["HeatSync"] = "与加热同步",
        ["Continue"] = "连续运行",
        ["RangeModel"] = "区间模式",
        ["RoomTempDiff"] = "按舍内温差模式",
        ["SensorsDiff"] = "按传感器温差模式",
        ["MinSpeed"] = "最小转速",
        ["MaxSpeed"] = "最大转速",
        ["TempZone"] = "温区",
        ["SpeedMinChange"] = "转速最小变化量",
        ["SpeedMaxChange"] = "转速最大变化量",
        ["StartAirVolume"] = "启用风量",
        ["StopAirVolume"] = "停用风量",

        ["FanSettings"] = "风机槽位列表",
        ["FanInfo"] = "风机信息",
        ["Code"] = "编码",
        ["Items"] = "条目列表"
    };

    private static readonly Dictionary<(string GroupKey, string Path), BusinessMetadata> SpecialMetadata = new()
    {
        [("GasRules", "Items[]")] = new("气体规则列表", "GasConfig"),
        [("TransitionalLevels", "Items[]")] = new("过渡通风档位列表", "TransitionalVentilationLevelConfig"),
        [("LongitudinalLevels", "Items[]")] = new("纵向通风档位列表", "LongitudinalVentilationConfig"),
        [("DayAgeVentilationCurves", "Items[]")] = new("日龄通风曲线列表", "DayAgeVentilationCurve"),
        [("DayAgeRespiratoryCurves", "Items[]")] = new("日龄呼吸量曲线列表", "DayAgeRespiratoryCapacityCurve"),
        [("DayAgeTemperatureCurves", "Items[]")] = new("日龄温度曲线列表", "DayAgeTemperatureCurve"),
        [("DayAgeWeatherCurves", "Items[]")] = new("日龄环境曲线列表", "DayAgeWeatherCurve"),
        [("DayAgeWeightCurves", "Items[]")] = new("日龄体重曲线列表", "DayAgeWeightCurve"),
        [("StirringFan", "Fans[]")] = new("搅拌风机列表", "StirringFanConfig.StirringFanConfigList"),
        [("FanUnitSettings", "Items[]")] = new("风机组配置列表", "FanUnitSettingsConfig")
    };

    public static BusinessMetadata GetMetadata(string groupKey, string path)
    {
        var normalizedPath = Normalize(path);
        if (SpecialMetadata.TryGetValue((groupKey, normalizedPath), out var metadata))
        {
            return metadata;
        }

        return new BusinessMetadata(
            GetBusinessMeaning(normalizedPath),
            GetDatabaseLocation(groupKey, normalizedPath));
    }

    private static string Normalize(string path) => IndexRegex.Replace(path, "[]");

    private static string GetBusinessMeaning(string normalizedPath)
    {
        var segment = normalizedPath.Split('.').LastOrDefault() ?? normalizedPath;
        var isList = segment.EndsWith("[]", StringComparison.Ordinal);
        var propertyName = isList ? segment[..^2] : segment;

        if (PropertyNames.TryGetValue(propertyName, out var name))
        {
            return isList && !name.EndsWith("列表", StringComparison.Ordinal) ? $"{name}列表" : name;
        }

        return propertyName;
    }

    private static string GetDatabaseLocation(string groupKey, string normalizedPath) =>
        groupKey switch
        {
            "Breeding" => $"BreedingInformationConfig.{normalizedPath}",
            "Strategy" => $"VentilationStrategyConfig.{normalizedPath}",
            "NegativePressure" => $"NegativePressureConfig.{normalizedPath.Replace("Transitional.", "TVPressureInH2OConfig.", StringComparison.Ordinal).Replace("Longitudinal.", "LVPressureInH2OConfig.", StringComparison.Ordinal)}",
            "GasRules" => PrefixWithoutItems("GasConfig", normalizedPath),
            "Dehumidification" => $"DehumidificationConfig.{normalizedPath}",
            "Rectification" => $"VentilationQuantityRectification.{normalizedPath}",
            "TransitionalLevels" => PrefixWithoutItems("TransitionalVentilationLevelConfig", normalizedPath),
            "LongitudinalLevels" => PrefixWithoutItems("LongitudinalVentilationConfig", normalizedPath),
            "DayAgeVentilationCurves" => PrefixWithoutItems("DayAgeVentilationCurve", normalizedPath),
            "DayAgeRespiratoryCurves" => PrefixWithoutItems("DayAgeRespiratoryCapacityCurve", normalizedPath.Replace("Points", "List", StringComparison.Ordinal)),
            "DayAgeTemperatureCurves" => PrefixWithoutItems("DayAgeTemperatureCurve", normalizedPath),
            "DayAgeWeatherCurves" => PrefixWithoutItems("DayAgeWeatherCurve", normalizedPath),
            "DayAgeWeightCurves" => PrefixWithoutItems("DayAgeWeightCurve", normalizedPath),
            "FanUnitSettings" => PrefixWithoutItems("FanUnitSettingsConfig", normalizedPath),
            "StirringFan" => $"StirringFanConfig.{normalizedPath.Replace("Fans", "StirringFanConfigList", StringComparison.Ordinal)}",
            _ => normalizedPath
        };

    private static string PrefixWithoutItems(string root, string normalizedPath)
    {
        if (normalizedPath == "Items[]")
        {
            return root;
        }

        var suffix = normalizedPath.StartsWith("Items[].", StringComparison.Ordinal)
            ? normalizedPath["Items[].".Length..]
            : normalizedPath;

        return string.IsNullOrWhiteSpace(suffix) ? root : $"{root}.{suffix}";
    }
}
