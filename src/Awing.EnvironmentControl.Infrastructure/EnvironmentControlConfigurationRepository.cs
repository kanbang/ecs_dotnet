using Awing.EnvironmentControl.Domain.Models;
using LiteDB;

namespace Awing.EnvironmentControl.Infrastructure;

public sealed class EnvironmentControlConfigurationRepository
{
    public EnvironmentControlConfiguration Load(string databasePath)
    {
        using var database = new LiteDatabase(new ConnectionString
        {
            Filename = databasePath,
            ReadOnly = true,
            Connection = ConnectionType.Shared
        });

        var breeding = LoadBreedingInformation(GetDocument(database, "BreedingInformationConfig"));
        var strategy = LoadVentilationStrategy(GetDocument(database, "VentilationStrategyConfig"));
        var negativePressure = LoadNegativePressure(GetDocument(database, "NegativePressureConfig"));
        var dehumidification = LoadDehumidification(GetDocument(database, "DehumidificationConfig"));
        var gasRules = GetDocuments(database, "GasConfig").Select(LoadGasRule).ToList();
        var transitionalLevels = GetDocuments(database, "TransitionalVentilationLevelConfig")
            .Select(LoadTransitionalLevel)
            .OrderBy(x => x.Sort)
            .ToList();
        var longitudinalLevels = GetDocuments(database, "LongitudinalVentilationConfig")
            .Select(LoadLongitudinalLevel)
            .OrderBy(x => ExtractSort(x.LevelName))
            .ToList();
        var ventilationCurves = GetDocuments(database, "DayAgeVentilationCurve").Select(LoadDayAgeVentilationCurve).OrderBy(x => x.DayAge).ToList();
        var respiratoryCurves = GetDocuments(database, "DayAgeRespiratoryCapacityCurve").Select(LoadRespiratoryCurve).OrderBy(x => x.DayAge).ToList();
        var temperatureCurves = GetDocuments(database, "DayAgeTemperatureCurve").Select(LoadTemperatureCurve).OrderBy(x => x.DayAge).ToList();
        var weatherCurves = GetDocuments(database, "DayAgeWeatherCurve").Select(LoadWeatherCurve).OrderBy(x => x.DayAge).ToList();
        var weightCurves = GetDocuments(database, "DayAgeWeightCurve").Select(LoadWeightCurve).OrderBy(x => x.DayAge).ToList();
        var rectification = LoadRectification(GetDocument(database, "VentilationQuantityRectification"));
        var stirring = LoadStirringFan(GetDocument(database, "StirringFanConfig"));

        var breedingConfiguration = new BreedingInformationConfiguration
        {
            BreedingMode = breeding.BreedingMode,
            Batch = breeding.Batch,
            BatchState = breeding.BatchState,
            DayAge = breeding.DayAge,
            CurrentQuantity = breeding.CurrentQuantity,
            AnimalType = breeding.AnimalType
        };

        var ventilationConfiguration = BuildVentilationConfiguration(
            breedingConfiguration,
            strategy,
            negativePressure,
            dehumidification,
            gasRules,
            transitionalLevels,
            longitudinalLevels,
            ventilationCurves,
            respiratoryCurves,
            temperatureCurves,
            weatherCurves,
            weightCurves,
            rectification);

        var stirringConfiguration = new StirringFanBusinessConfiguration
        {
            MinRunTime = stirring.MinRunTime,
            Fans = (stirring.StirringFanConfigList ?? new List<StirringFanItemDocument>())
                .Select(item => new StirringFanItemConfiguration
                {
                    Equipment = item.Equipment,
                    SpaceTimeFanSync = item.SpaceTimeFanSync,
                    SpaceTimeFanAsync = item.SpaceTimeFanAsync,
                    HeatSync = item.HeatSync,
                    Continue = item.Continue,
                    RangeModel = item.RangeModel,
                    RoomTempDiff = item.RoomTempDiff,
                    SensorsDiff = item.SensorsDiff,
                    MinSpeed = item.MinSpeed,
                    MaxSpeed = item.MaxSpeed,
                    TempZone = item.TempZone,
                    SpeedMinChange = item.SpeedMinChange,
                    SpeedMaxChange = item.SpeedMaxChange,
                    StartDayAge = item.StartDayAge,
                    StopDayAge = item.StopDayAge,
                    StartTime = item.StartTime,
                    StopTime = item.StopTime,
                    StartAirVolume = item.StartAirVolume,
                    StopAirVolume = item.StopAirVolume,
                    NormallyOpen = item.NormallyOpen
                })
                .ToList()
        };

        return new EnvironmentControlConfiguration
        {
            Breeding = breedingConfiguration,
            Ventilation = ventilationConfiguration,
            StirringFan = stirringConfiguration
        };
    }

    private static BsonDocument GetDocument(LiteDatabase database, string collectionName) =>
        database.GetCollection(collectionName).FindAll().OfType<BsonDocument>().First();

    private static IReadOnlyList<BsonDocument> GetDocuments(LiteDatabase database, string collectionName) =>
        database.GetCollection(collectionName).FindAll().OfType<BsonDocument>().ToList();

    private static BreedingInformationConfigDocument LoadBreedingInformation(BsonDocument doc) => new()
    {
        BreedingMode = GetString(doc, "BreedingMode"),
        Batch = GetInt(doc, "Batch"),
        BatchState = GetBool(doc, "BatchState"),
        DayAge = GetInt(doc, "DayAge"),
        CurrentQuantity = GetInt(doc, "CurrentQuantity"),
        AnimalType = GetString(doc, "AnimalType")
    };

    private static VentilationStrategyConfigDocument LoadVentilationStrategy(BsonDocument doc) => new()
    {
        VentilationOperatingModeCycle = new VentilationOperatingModeCycleDocument
        {
            VentOperatingMode = GetString(GetDocument(doc, "VentilationOperatingModeCycle"), "VentOperatingMode"),
            TranMiniCycleTime = GetInt(GetDocument(doc, "VentilationOperatingModeCycle"), "TranMiniCycleTime"),
            LongCycleTime = GetInt(GetDocument(doc, "VentilationOperatingModeCycle"), "LongCycleTime"),
            AirInletSustainOpen = GetBool(GetDocument(doc, "VentilationOperatingModeCycle"), "AirInletSustainOpen")
        },
        MiniVentilationStrategy = new MiniVentilationStrategyDocument
        {
            AutoAdjust = GetBool(GetDocument(doc, "MiniVentilationStrategy"), "AutoAdjust"),
            MinTempChange = GetDouble(GetDocument(doc, "MiniVentilationStrategy"), "MinTempChange"),
            MinVariation = GetDouble(GetDocument(doc, "MiniVentilationStrategy"), "MinVariation"),
            MaxVariation = GetDouble(GetDocument(doc, "MiniVentilationStrategy"), "MaxVariation")
        },
        TransitionalVentilationStrategy = new TransitionalVentilationStrategyDocument
        {
            AutoAdjust = GetBool(GetDocument(doc, "TransitionalVentilationStrategy"), "AutoAdjust"),
            AlternateRunNum = GetInt(GetDocument(doc, "TransitionalVentilationStrategy"), "AlternateRunNum"),
            MinVariation = GetDouble(GetDocument(doc, "TransitionalVentilationStrategy"), "MinVariation"),
            MaxVariation = GetDouble(GetDocument(doc, "TransitionalVentilationStrategy"), "MaxVariation")
        },
        LongitudinalVentilationStrategy = new LongitudinalVentilationStrategyDocument
        {
            ExitTempDeviation = GetDouble(GetDocument(doc, "LongitudinalVentilationStrategy"), "ExitTempDeviation"),
            OutLowTempLimitDeviation = GetDouble(GetDocument(doc, "LongitudinalVentilationStrategy"), "OutLowTempLimitDeviation"),
            LowIndoorAvgTemp = GetDouble(GetDocument(doc, "LongitudinalVentilationStrategy"), "LowIndoorAvgTemp"),
            MinWindSpeedLimit = GetDouble(GetDocument(doc, "LongitudinalVentilationStrategy"), "MinWindSpeedLimit")
        },
        AirVolumeChangeLimit = new AirVolumeChangeLimitDocument
        {
            FanUnitMinCloseTime = GetInt(GetDocument(doc, "AirVolumeChangeLimit"), "FanUnitMinCloseTime"),
            FanUnitMinOpenTime = GetInt(GetDocument(doc, "AirVolumeChangeLimit"), "FanUnitMinOpenTime"),
            UpgradeDelayTime = GetInt(GetDocument(doc, "AirVolumeChangeLimit"), "UpgradeDelayTime"),
            DownGradeDelayTime = GetInt(GetDocument(doc, "AirVolumeChangeLimit"), "DownGradeDelayTime"),
            EnableNPAirVolume = GetBool(GetDocument(doc, "AirVolumeChangeLimit"), "EnableNPAirVolume")
        }
    };

    private static NegativePressureConfigDocument LoadNegativePressure(BsonDocument doc) => new()
    {
        PressureUnit = GetString(doc, "PressureUnit"),
        LVPressureInH2OConfig = LoadLongitudinalPressure(GetDocument(doc, "LVPressureInH2OConfig")),
        TVPressureInH2OConfig = LoadTransitionalPressure(GetDocument(doc, "TVPressureInH2OConfig"))
    };

    private static PressureInH2ODocument LoadTransitionalPressure(BsonDocument doc) => new()
    {
        IsActive = GetBool(doc, "IsActive"),
        PressureHysteresis = GetDouble(doc, "PressureHysteresis"),
        DelayTime = GetInt(doc, "DelayTime"),
        PerformanceMode = GetString(doc, "PerformanceMode"),
        LowTemp = GetDouble(doc, "LowTemp"),
        LowTempPressure = GetDouble(doc, "LowTempPressure"),
        HighTemp = GetDouble(doc, "HighTemp"),
        HighTempPressure = GetDouble(doc, "HighTempPressure"),
        LowTempDiff = GetDouble(doc, "LowTempDiff"),
        LowTempDiffPressure = GetDouble(doc, "LowTempDiffPressure"),
        HighTempDiff = GetDouble(doc, "HighTempDiff"),
        HighTempDiffPressure = GetDouble(doc, "HighTempDiffPressure")
    };

    private static LongitudinalPressureInH2ODocument LoadLongitudinalPressure(BsonDocument doc) => new()
    {
        IsActive = GetBool(doc, "IsActive"),
        PressureHysteresis = GetDouble(doc, "PressureHysteresis"),
        DelayTime = GetInt(doc, "DelayTime"),
        TargetPressure = GetDouble(doc, "TargetPressure")
    };

    private static DehumidificationConfigDocument LoadDehumidification(BsonDocument doc) => new()
    {
        EnabledStatus = GetBool(doc, "EnabledStatus"),
        StartDayAge = GetInt(doc, "StartDayAge"),
        StopDayAge = GetInt(doc, "StopDayAge"),
        StartTime = GetString(doc, "StartTime"),
        StopTime = GetString(doc, "StopTime"),
        WHStopDisposeHumidity = GetBool(doc, "WHStopDisposeHumidity"),
        UnderHeatStopDisposeHumidity = GetBool(doc, "UnderHeatStopDisposeHumidity"),
        StartDisposeHumidityDeviation = GetDouble(doc, "StartDisposeHumidityDeviation"),
        StopDisposeHumidityDeviation = GetDouble(doc, "StopDisposeHumidityDeviation"),
        DisposeHumidityAirVolumeAdd = GetDouble(doc, "DisposeHumidityAirVolumeAdd"),
        NormallyOpen = GetBool(doc, "NormallyOpen")
    };

    private static GasConfigDocument LoadGasRule(BsonDocument doc) => new()
    {
        GasType = GetString(doc, "GasType"),
        StartDayAge = GetInt(doc, "StartDayAge"),
        StopDayAge = GetInt(doc, "StopDayAge"),
        StartTime = GetString(doc, "StartTime"),
        StopTime = GetString(doc, "StopTime"),
        UpperLimitDeviation = GetDouble(doc, "UpperLimitDeviation"),
        ExceedUpperLimitAirVolumeAdd = GetDouble(doc, "ExceedUpperLimitAirVolumeAdd"),
        LowerLimitDeviation = GetNullableDouble(doc, "LowerLimitDeviation"),
        UnderUpperLimitAirVolumeReduce = GetNullableDouble(doc, "UnderUpperLimitAirVolumeReduce"),
        NormallyOpen = GetBool(doc, "NormallyOpen")
    };

    private static TransitionalVentilationLevelConfigDocument LoadTransitionalLevel(BsonDocument doc) => new()
    {
        LevelName = GetString(doc, "LevelName"),
        AirVolume = GetIntArray(doc, "AirVolume"),
        MinOpenDuration = GetInt(doc, "MinOpenDuration"),
        FanUnitList = GetArray(doc, "FanUnitList").Select(LoadFanUnit).ToList(),
        VariableFanUnitList = GetArray(doc, "VariableFanUnitList").Select(LoadVariableFanUnit).ToList(),
        Sort = GetInt(doc, "Sort")
    };

    private static LongitudinalVentilationConfigDocument LoadLongitudinalLevel(BsonDocument doc) => new()
    {
        LevelName = GetString(doc, "LevelName"),
        LevelAirVolume = GetDouble(doc, "LevelAirVolume"),
        StartTempDeviation = GetDouble(doc, "StartTempDeviation"),
        VenFanUnitList = GetArray(doc, "VenFanUnitList").Select(LoadFanUnit).ToList(),
        VariableFanUnitList = GetArray(doc, "VariableFanUnitList").Select(LoadVariableFanUnit).ToList()
    };

    private static FanUnitDocument LoadFanUnit(BsonDocument doc) => new()
    {
        Name = GetString(doc, "Name"),
        TotalAirVolume = GetDouble(doc, "TotalAirVolume"),
        OperatingMode = GetString(doc, "OperatingMode")
    };

    private static VariableFanUnitDocument LoadVariableFanUnit(BsonDocument doc) => new()
    {
        Name = GetString(doc, "Name"),
        ModelName = GetString(doc, "ModelName"),
        OpenFrequency = GetDouble(doc, "OpenFrequency")
    };

    private static DayAgeVentilationCurveDocument LoadDayAgeVentilationCurve(BsonDocument doc) => new()
    {
        DayAge = GetInt(doc, "DayAge"),
        TranVentMinValue = GetDouble(doc, "TranVentMinValue"),
        TranVentMaxValue = GetDouble(doc, "TranVentMaxValue"),
        MaxValueLimit = GetDouble(doc, "MaxValueLimit"),
        LongVentLevelLimit = GetDouble(doc, "LongVentLevelLimit")
    };

    private static DayAgeRespiratoryCapacityCurveDocument LoadRespiratoryCurve(BsonDocument doc) => new()
    {
        DayAge = GetInt(doc, "DayAge"),
        List = GetArray(doc, "List").Select(item => new OutdoorRespiratoryPointDocument
        {
            OutdoorTemp = GetDouble(item, "OutdoorTemp"),
            TargetValue = GetDouble(item, "TargetValue")
        }).ToList()
    };

    private static DayAgeTemperatureCurveDocument LoadTemperatureCurve(BsonDocument doc) => new()
    {
        DayAge = GetInt(doc, "DayAge"),
        TargetTemperature = GetDouble(doc, "TargetTemperature"),
        ComfortTemperature = GetDouble(doc, "ComfortTemperature"),
        LowAlarmTemperature = GetDouble(doc, "LowAlarmTemperature"),
        UpperAlarmTemperature = GetDouble(doc, "UpperAlarmTemperature"),
        LongUpperAlarmTemperature = GetDouble(doc, "LongUpperAlarmTemperature"),
        StartHeatingTemperature = GetDouble(doc, "StartHeatingTemperature"),
        StartLongWindTemperature = GetDouble(doc, "StartLongWindTemperature"),
        StartRefrigerationTemperature = GetDouble(doc, "StartRefrigerationTemperature")
    };

    private static DayAgeWeatherCurveDocument LoadWeatherCurve(BsonDocument doc) => new()
    {
        DayAge = GetInt(doc, "DayAge"),
        HumidityHeatCompCoefficient = GetDouble(doc, "HumidityHeatCompCoefficient"),
        AirCoolingCompCoefficient = GetDouble(doc, "AirCoolingCompCoefficient"),
        CO2UpperLimit = GetDouble(doc, "CO2UpperLimit"),
        CO2LowerLimit = GetDouble(doc, "CO2LowerLimit"),
        NH3UpperLimit = GetDouble(doc, "NH3UpperLimit"),
        HeatStressIndex = GetDouble(doc, "HeatStressIndex"),
        TargetHumidity = GetDouble(doc, "TargetHumidity")
    };

    private static DayAgeWeightCurveDocument LoadWeightCurve(BsonDocument doc) => new()
    {
        DayAge = GetInt(doc, "DayAge"),
        Weight = GetDouble(doc, "Weight")
    };

    private static VentilationQuantityRectificationDocument LoadRectification(BsonDocument doc) => new()
    {
        MiniRespiratoryCapacityRect = GetDouble(doc, "MiniRespiratoryCapacityRect"),
        MiniVentilationQuantityRect = GetDouble(doc, "MiniVentilationQuantityRect"),
        ComfortTemperatureRect = GetDouble(doc, "ComfortTemperatureRect"),
        TranVentMinValueRect = GetDouble(doc, "TranVentMinValueRect"),
        TranVentMaxValueRect = GetDouble(doc, "TranVentMaxValueRect"),
        StartLongWindTempDeviationRect = GetDouble(doc, "StartLongWindTempDeviationRect"),
        IsLongTerm = GetBool(doc, "IsLongTerm"),
        RectificationDuration = GetInt(doc, "RectificationDuration"),
        StartTime = GetDateTimeOffset(doc, "StartTime")
    };

    private static StirringFanConfigDocument LoadStirringFan(BsonDocument doc) => new()
    {
        MinRunTime = GetInt(doc, "MinRunTime"),
        StirringFanConfigList = GetArray(doc, "StirringFanConfigList").Select(item => new StirringFanItemDocument
        {
            Equipment = GetString(item, "Equipment"),
            SpaceTimeFanSync = GetBool(item, "SpaceTimeFanSync"),
            SpaceTimeFanAsync = GetBool(item, "SpaceTimeFanAsync"),
            HeatSync = GetBool(item, "HeatSync"),
            Continue = GetBool(item, "Continue"),
            RangeModel = GetBool(item, "RangeModel"),
            RoomTempDiff = GetBool(item, "RoomTempDiff"),
            SensorsDiff = GetBool(item, "SensorsDiff"),
            MinSpeed = GetInt(item, "MinSpeed"),
            MaxSpeed = GetInt(item, "MaxSpeed"),
            TempZone = GetInt(item, "TempZone"),
            SpeedMinChange = GetInt(item, "SpeedMinChange"),
            SpeedMaxChange = GetInt(item, "SpeedMaxChange"),
            StartDayAge = GetInt(item, "StartDayAge"),
            StopDayAge = GetInt(item, "StopDayAge"),
            StartTime = GetString(item, "StartTime"),
            StopTime = GetString(item, "StopTime"),
            StartAirVolume = GetDouble(item, "StartAirVolume"),
            StopAirVolume = GetDouble(item, "StopAirVolume"),
            NormallyOpen = GetBool(item, "NormallyOpen")
        }).ToList()
    };

    private static BsonDocument GetDocument(BsonDocument parent, string key) =>
        parent.TryGetValue(key, out var value) && value.IsDocument ? value.AsDocument : new BsonDocument();

    private static IEnumerable<BsonDocument> GetArray(BsonDocument parent, string key) =>
        parent.TryGetValue(key, out var value) && value.IsArray
            ? value.AsArray.Where(x => x.IsDocument).Select(x => x.AsDocument)
            : Array.Empty<BsonDocument>();

    private static int[] GetIntArray(BsonDocument parent, string key) =>
        parent.TryGetValue(key, out var value) && value.IsArray
            ? value.AsArray.Select(GetInt).ToArray()
            : Array.Empty<int>();

    private static string? GetString(BsonDocument doc, string key) =>
        doc.TryGetValue(key, out var value) && !value.IsNull ? value.AsString : null;

    private static bool GetBool(BsonDocument doc, string key) =>
        doc.TryGetValue(key, out var value) && !value.IsNull && value.AsBoolean;

    private static int GetInt(BsonDocument doc, string key) =>
        doc.TryGetValue(key, out var value) ? GetInt(value) : 0;

    private static int GetInt(BsonValue value)
    {
        if (value.IsNull)
        {
            return 0;
        }

        if (value.IsInt32)
        {
            return value.AsInt32;
        }

        if (value.IsInt64)
        {
            return (int)value.AsInt64;
        }

        if (value.IsDouble)
        {
            return (int)Math.Round(value.AsDouble);
        }

        return int.TryParse(value.ToString(), out var result) ? result : 0;
    }

    private static double GetDouble(BsonDocument doc, string key) =>
        doc.TryGetValue(key, out var value) ? GetDouble(value) : 0;

    private static double? GetNullableDouble(BsonDocument doc, string key) =>
        !doc.TryGetValue(key, out var value) || value.IsNull ? null : GetDouble(value);

    private static double GetDouble(BsonValue value)
    {
        if (value.IsNull)
        {
            return 0;
        }

        if (value.IsDouble)
        {
            return value.AsDouble;
        }

        if (value.IsInt32)
        {
            return value.AsInt32;
        }

        if (value.IsInt64)
        {
            return value.AsInt64;
        }

        if (value.IsDecimal)
        {
            return (double)value.AsDecimal;
        }

        return double.TryParse(value.ToString(), out var result) ? result : 0;
    }

    private static DateTimeOffset? GetDateTimeOffset(BsonDocument doc, string key)
    {
        if (!doc.TryGetValue(key, out var value) || value.IsNull)
        {
            return null;
        }

        if (value.IsDateTime)
        {
            return new DateTimeOffset(value.AsDateTime);
        }

        return DateTimeOffset.TryParse(value.ToString(), out var result) ? result : null;
    }

    private static VentilationBusinessConfiguration BuildVentilationConfiguration(
        BreedingInformationConfiguration breeding,
        VentilationStrategyConfigDocument strategy,
        NegativePressureConfigDocument negativePressure,
        DehumidificationConfigDocument dehumidification,
        IReadOnlyList<GasConfigDocument> gasRules,
        IReadOnlyList<TransitionalVentilationLevelConfigDocument> transitionalLevels,
        IReadOnlyList<LongitudinalVentilationConfigDocument> longitudinalLevels,
        IReadOnlyList<DayAgeVentilationCurveDocument> ventilationCurves,
        IReadOnlyList<DayAgeRespiratoryCapacityCurveDocument> respiratoryCurves,
        IReadOnlyList<DayAgeTemperatureCurveDocument> temperatureCurves,
        IReadOnlyList<DayAgeWeatherCurveDocument> weatherCurves,
        IReadOnlyList<DayAgeWeightCurveDocument> weightCurves,
        VentilationQuantityRectificationDocument rectification)
    {
        var activeTemperature = SelectByDayAge(temperatureCurves, breeding.DayAge, item => item.DayAge);
        var activeWeather = SelectByDayAge(weatherCurves, breeding.DayAge, item => item.DayAge);
        var activeVentilation = SelectByDayAge(ventilationCurves, breeding.DayAge, item => item.DayAge);
        var activeRespiratory = SelectByDayAge(respiratoryCurves, breeding.DayAge, item => item.DayAge);
        var activeWeight = SelectByDayAge(weightCurves, breeding.DayAge, item => item.DayAge);
        var activeRespiratoryValue = activeRespiratory?.List?.FirstOrDefault()?.TargetValue;

        return new VentilationBusinessConfiguration
        {
            Strategy = new VentilationStrategyConfiguration
            {
                OperatingModeCycle = new VentilationOperatingModeCycle
                {
                    VentOperatingMode = strategy.VentilationOperatingModeCycle?.VentOperatingMode,
                    TranMiniCycleTime = strategy.VentilationOperatingModeCycle?.TranMiniCycleTime ?? 0,
                    LongCycleTime = strategy.VentilationOperatingModeCycle?.LongCycleTime ?? 0,
                    AirInletSustainOpen = strategy.VentilationOperatingModeCycle?.AirInletSustainOpen ?? false
                },
                MiniVentilation = new MiniVentilationStrategy
                {
                    AutoAdjust = strategy.MiniVentilationStrategy?.AutoAdjust ?? false,
                    MinTempChange = strategy.MiniVentilationStrategy?.MinTempChange ?? 0,
                    MinVariation = strategy.MiniVentilationStrategy?.MinVariation ?? 0,
                    MaxVariation = strategy.MiniVentilationStrategy?.MaxVariation ?? 0
                },
                TransitionalVentilation = new TransitionalVentilationStrategy
                {
                    AutoAdjust = strategy.TransitionalVentilationStrategy?.AutoAdjust ?? false,
                    AlternateRunNum = strategy.TransitionalVentilationStrategy?.AlternateRunNum ?? 0,
                    MinVariation = strategy.TransitionalVentilationStrategy?.MinVariation ?? 0,
                    MaxVariation = strategy.TransitionalVentilationStrategy?.MaxVariation ?? 0
                },
                LongitudinalVentilation = new LongitudinalVentilationStrategy
                {
                    ExitTempDeviation = strategy.LongitudinalVentilationStrategy?.ExitTempDeviation ?? 0,
                    OutLowTempLimitDeviation = strategy.LongitudinalVentilationStrategy?.OutLowTempLimitDeviation ?? 0,
                    LowIndoorAvgTemp = strategy.LongitudinalVentilationStrategy?.LowIndoorAvgTemp ?? 0,
                    MinWindSpeedLimit = strategy.LongitudinalVentilationStrategy?.MinWindSpeedLimit ?? 0
                },
                AirVolumeChangeLimit = new AirVolumeChangeLimitConfiguration
                {
                    FanUnitMinCloseTime = strategy.AirVolumeChangeLimit?.FanUnitMinCloseTime ?? 0,
                    FanUnitMinOpenTime = strategy.AirVolumeChangeLimit?.FanUnitMinOpenTime ?? 0,
                    UpgradeDelayTime = strategy.AirVolumeChangeLimit?.UpgradeDelayTime ?? 0,
                    DownGradeDelayTime = strategy.AirVolumeChangeLimit?.DownGradeDelayTime ?? 0,
                    EnableNPAirVolume = strategy.AirVolumeChangeLimit?.EnableNPAirVolume ?? false
                }
            },
            NegativePressure = new NegativePressureConfiguration
            {
                PressureUnit = negativePressure.PressureUnit,
                Transitional = new TransitionalNegativePressureConfiguration
                {
                    IsActive = negativePressure.TVPressureInH2OConfig?.IsActive ?? false,
                    PressureHysteresis = negativePressure.TVPressureInH2OConfig?.PressureHysteresis ?? 0,
                    DelayTime = negativePressure.TVPressureInH2OConfig?.DelayTime ?? 0,
                    PerformanceMode = negativePressure.TVPressureInH2OConfig?.PerformanceMode,
                    LowTemp = negativePressure.TVPressureInH2OConfig?.LowTemp ?? 0,
                    LowTempPressure = negativePressure.TVPressureInH2OConfig?.LowTempPressure ?? 0,
                    HighTemp = negativePressure.TVPressureInH2OConfig?.HighTemp ?? 0,
                    HighTempPressure = negativePressure.TVPressureInH2OConfig?.HighTempPressure ?? 0,
                    LowTempDiff = negativePressure.TVPressureInH2OConfig?.LowTempDiff ?? 0,
                    LowTempDiffPressure = negativePressure.TVPressureInH2OConfig?.LowTempDiffPressure ?? 0,
                    HighTempDiff = negativePressure.TVPressureInH2OConfig?.HighTempDiff ?? 0,
                    HighTempDiffPressure = negativePressure.TVPressureInH2OConfig?.HighTempDiffPressure ?? 0
                },
                Longitudinal = new LongitudinalNegativePressureConfiguration
                {
                    IsActive = negativePressure.LVPressureInH2OConfig?.IsActive ?? false,
                    PressureHysteresis = negativePressure.LVPressureInH2OConfig?.PressureHysteresis ?? 0,
                    DelayTime = negativePressure.LVPressureInH2OConfig?.DelayTime ?? 0,
                    TargetPressure = negativePressure.LVPressureInH2OConfig?.TargetPressure ?? 0
                }
            },
            Rectification = new VentilationRectificationConfiguration
            {
                MiniRespiratoryCapacityRect = rectification.MiniRespiratoryCapacityRect,
                MiniVentilationQuantityRect = rectification.MiniVentilationQuantityRect,
                ComfortTemperatureRect = rectification.ComfortTemperatureRect,
                TranVentMinValueRect = rectification.TranVentMinValueRect,
                TranVentMaxValueRect = rectification.TranVentMaxValueRect,
                StartLongWindTempDeviationRect = rectification.StartLongWindTempDeviationRect,
                IsLongTerm = rectification.IsLongTerm,
                RectificationDuration = rectification.RectificationDuration,
                StartTime = rectification.StartTime
            },
            Dehumidification = new DehumidificationBusinessConfiguration
            {
                EnabledStatus = dehumidification.EnabledStatus,
                StartDayAge = dehumidification.StartDayAge,
                StopDayAge = dehumidification.StopDayAge,
                StartTime = dehumidification.StartTime,
                StopTime = dehumidification.StopTime,
                WHStopDisposeHumidity = dehumidification.WHStopDisposeHumidity,
                UnderHeatStopDisposeHumidity = dehumidification.UnderHeatStopDisposeHumidity,
                StartDisposeHumidityDeviation = dehumidification.StartDisposeHumidityDeviation,
                StopDisposeHumidityDeviation = dehumidification.StopDisposeHumidityDeviation,
                DisposeHumidityAirVolumeAdd = dehumidification.DisposeHumidityAirVolumeAdd,
                NormallyOpen = dehumidification.NormallyOpen
            },
            GasRules = gasRules.Select(item => new GasRuleConfiguration
            {
                GasType = item.GasType,
                StartDayAge = item.StartDayAge,
                StopDayAge = item.StopDayAge,
                StartTime = item.StartTime,
                StopTime = item.StopTime,
                UpperLimitDeviation = item.UpperLimitDeviation,
                ExceedUpperLimitAirVolumeAdd = item.ExceedUpperLimitAirVolumeAdd,
                LowerLimitDeviation = item.LowerLimitDeviation,
                UnderUpperLimitAirVolumeReduce = item.UnderUpperLimitAirVolumeReduce,
                NormallyOpen = item.NormallyOpen
            }).ToList(),
            TransitionalLevels = transitionalLevels.Select(item => new TransitionalVentilationLevelConfiguration
            {
                Sort = item.Sort,
                LevelName = item.LevelName,
                AirVolume = item.AirVolume ?? Array.Empty<int>(),
                MinOpenDuration = item.MinOpenDuration,
                FanUnitList = MapFans(item.FanUnitList),
                VariableFanUnitList = MapVariableFans(item.VariableFanUnitList)
            }).ToList(),
            LongitudinalLevels = longitudinalLevels.Select(item => new LongitudinalVentilationLevelConfiguration
            {
                LevelName = item.LevelName,
                LevelAirVolume = item.LevelAirVolume,
                StartTempDeviation = item.StartTempDeviation,
                VenFanUnitList = MapFans(item.VenFanUnitList),
                VariableFanUnitList = MapVariableFans(item.VariableFanUnitList)
            }).ToList(),
            DayAgeVentilationCurves = ventilationCurves.Select(item => new DayAgeVentilationCurveEntry
            {
                DayAge = item.DayAge,
                TranVentMinValue = item.TranVentMinValue,
                TranVentMaxValue = item.TranVentMaxValue,
                MaxValueLimit = item.MaxValueLimit,
                LongVentLevelLimit = item.LongVentLevelLimit
            }).ToList(),
            DayAgeRespiratoryCurves = respiratoryCurves.Select(item => new DayAgeRespiratoryCurveEntry
            {
                DayAge = item.DayAge,
                Points = (item.List ?? new List<OutdoorRespiratoryPointDocument>()).Select(point => new OutdoorRespiratoryPoint
                {
                    OutdoorTemp = point.OutdoorTemp,
                    TargetValue = point.TargetValue
                }).ToList()
            }).ToList(),
            DayAgeTemperatureCurves = temperatureCurves.Select(item => new DayAgeTemperatureCurveEntry
            {
                DayAge = item.DayAge,
                TargetTemperature = item.TargetTemperature,
                ComfortTemperature = item.ComfortTemperature,
                LowAlarmTemperature = item.LowAlarmTemperature,
                UpperAlarmTemperature = item.UpperAlarmTemperature,
                LongUpperAlarmTemperature = item.LongUpperAlarmTemperature,
                StartHeatingTemperature = item.StartHeatingTemperature,
                StartLongWindTemperature = item.StartLongWindTemperature,
                StartRefrigerationTemperature = item.StartRefrigerationTemperature
            }).ToList(),
            DayAgeWeatherCurves = weatherCurves.Select(item => new DayAgeWeatherCurveEntry
            {
                DayAge = item.DayAge,
                HumidityHeatCompCoefficient = item.HumidityHeatCompCoefficient,
                AirCoolingCompCoefficient = item.AirCoolingCompCoefficient,
                CO2UpperLimit = item.CO2UpperLimit,
                CO2LowerLimit = item.CO2LowerLimit,
                NH3UpperLimit = item.NH3UpperLimit,
                HeatStressIndex = item.HeatStressIndex,
                TargetHumidity = item.TargetHumidity
            }).ToList(),
            DayAgeWeightCurves = weightCurves.Select(item => new DayAgeWeightCurveEntry
            {
                DayAge = item.DayAge,
                Weight = item.Weight
            }).ToList(),
            ResolvedProfile = new ResolvedVentilationProfile
            {
                CurrentDayAge = breeding.DayAge,
                CurrentQuantity = breeding.CurrentQuantity,
                ActiveTemperatureCurve = activeTemperature is null ? null : new DayAgeTemperatureCurveEntry
                {
                    DayAge = activeTemperature.DayAge,
                    TargetTemperature = activeTemperature.TargetTemperature,
                    ComfortTemperature = activeTemperature.ComfortTemperature,
                    LowAlarmTemperature = activeTemperature.LowAlarmTemperature,
                    UpperAlarmTemperature = activeTemperature.UpperAlarmTemperature,
                    LongUpperAlarmTemperature = activeTemperature.LongUpperAlarmTemperature,
                    StartHeatingTemperature = activeTemperature.StartHeatingTemperature,
                    StartLongWindTemperature = activeTemperature.StartLongWindTemperature,
                    StartRefrigerationTemperature = activeTemperature.StartRefrigerationTemperature
                },
                ActiveWeatherCurve = activeWeather is null ? null : new DayAgeWeatherCurveEntry
                {
                    DayAge = activeWeather.DayAge,
                    HumidityHeatCompCoefficient = activeWeather.HumidityHeatCompCoefficient,
                    AirCoolingCompCoefficient = activeWeather.AirCoolingCompCoefficient,
                    CO2UpperLimit = activeWeather.CO2UpperLimit,
                    CO2LowerLimit = activeWeather.CO2LowerLimit,
                    NH3UpperLimit = activeWeather.NH3UpperLimit,
                    HeatStressIndex = activeWeather.HeatStressIndex,
                    TargetHumidity = activeWeather.TargetHumidity
                },
                ActiveVentilationCurve = activeVentilation is null ? null : new DayAgeVentilationCurveEntry
                {
                    DayAge = activeVentilation.DayAge,
                    TranVentMinValue = activeVentilation.TranVentMinValue,
                    TranVentMaxValue = activeVentilation.TranVentMaxValue,
                    MaxValueLimit = activeVentilation.MaxValueLimit,
                    LongVentLevelLimit = activeVentilation.LongVentLevelLimit
                },
                ActiveRespiratoryCurve = activeRespiratory is null ? null : new DayAgeRespiratoryCurveEntry
                {
                    DayAge = activeRespiratory.DayAge,
                    Points = (activeRespiratory.List ?? new List<OutdoorRespiratoryPointDocument>()).Select(point => new OutdoorRespiratoryPoint
                    {
                        OutdoorTemp = point.OutdoorTemp,
                        TargetValue = point.TargetValue
                    }).ToList()
                },
                ActiveWeightCurve = activeWeight is null ? null : new DayAgeWeightCurveEntry
                {
                    DayAge = activeWeight.DayAge,
                    Weight = activeWeight.Weight
                },
                ResolvedComfortTemperature = activeTemperature?.ComfortTemperature + rectification.ComfortTemperatureRect,
                ResolvedStartLongWindTemperature = activeTemperature?.StartLongWindTemperature + rectification.StartLongWindTempDeviationRect,
                ResolvedTranVentMinValue = activeVentilation?.TranVentMinValue + rectification.TranVentMinValueRect,
                ResolvedTranVentMaxValue = activeVentilation?.TranVentMaxValue + rectification.TranVentMaxValueRect,
                ResolvedMinVentilationBase = activeWeight is null || activeRespiratoryValue is null
                    ? null
                    : breeding.CurrentQuantity * activeWeight.Weight * (activeRespiratoryValue.Value + rectification.MiniRespiratoryCapacityRect),
                ResolvedCO2UpperLimit = activeWeather?.CO2UpperLimit,
                ResolvedCO2LowerLimit = activeWeather?.CO2LowerLimit,
                ResolvedNH3UpperLimit = activeWeather?.NH3UpperLimit,
                ResolvedTargetHumidity = activeWeather?.TargetHumidity
            }
        };
    }

    private static IReadOnlyList<FanUnitConfiguration> MapFans(IEnumerable<FanUnitDocument>? items) =>
        (items ?? Array.Empty<FanUnitDocument>())
        .Select(item => new FanUnitConfiguration
        {
            Name = item.Name,
            TotalAirVolume = item.TotalAirVolume,
            OperatingMode = item.OperatingMode
        })
        .ToList();

    private static IReadOnlyList<VariableFanUnitConfiguration> MapVariableFans(IEnumerable<VariableFanUnitDocument>? items) =>
        (items ?? Array.Empty<VariableFanUnitDocument>())
        .Select(item => new VariableFanUnitConfiguration
        {
            Name = item.Name,
            ModelName = item.ModelName,
            OpenFrequency = item.OpenFrequency
        })
        .ToList();

    private static T? SelectByDayAge<T>(IReadOnlyList<T> items, int dayAge, Func<T, int> dayAgeSelector) where T : class =>
        items.Where(item => dayAgeSelector(item) <= dayAge).OrderByDescending(dayAgeSelector).FirstOrDefault()
        ?? items.OrderBy(dayAgeSelector).FirstOrDefault();

    private static int ExtractSort(string? levelName)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return int.MaxValue;
        }

        var digits = new string(levelName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : int.MaxValue;
    }
}

internal sealed class BreedingInformationConfigDocument
{
    public string? BreedingMode { get; set; }
    public int Batch { get; set; }
    public bool BatchState { get; set; }
    public int DayAge { get; set; }
    public int CurrentQuantity { get; set; }
    public string? AnimalType { get; set; }
}

internal sealed class VentilationStrategyConfigDocument
{
    public VentilationOperatingModeCycleDocument? VentilationOperatingModeCycle { get; set; }
    public MiniVentilationStrategyDocument? MiniVentilationStrategy { get; set; }
    public TransitionalVentilationStrategyDocument? TransitionalVentilationStrategy { get; set; }
    public LongitudinalVentilationStrategyDocument? LongitudinalVentilationStrategy { get; set; }
    public AirVolumeChangeLimitDocument? AirVolumeChangeLimit { get; set; }
}

internal sealed class VentilationOperatingModeCycleDocument
{
    public string? VentOperatingMode { get; set; }
    public int TranMiniCycleTime { get; set; }
    public int LongCycleTime { get; set; }
    public bool AirInletSustainOpen { get; set; }
}

internal sealed class MiniVentilationStrategyDocument
{
    public bool AutoAdjust { get; set; }
    public double MinTempChange { get; set; }
    public double MinVariation { get; set; }
    public double MaxVariation { get; set; }
}

internal sealed class TransitionalVentilationStrategyDocument
{
    public bool AutoAdjust { get; set; }
    public int AlternateRunNum { get; set; }
    public double MinVariation { get; set; }
    public double MaxVariation { get; set; }
}

internal sealed class LongitudinalVentilationStrategyDocument
{
    public double ExitTempDeviation { get; set; }
    public double OutLowTempLimitDeviation { get; set; }
    public double LowIndoorAvgTemp { get; set; }
    public double MinWindSpeedLimit { get; set; }
}

internal sealed class AirVolumeChangeLimitDocument
{
    public int FanUnitMinCloseTime { get; set; }
    public int FanUnitMinOpenTime { get; set; }
    public int UpgradeDelayTime { get; set; }
    public int DownGradeDelayTime { get; set; }
    public bool EnableNPAirVolume { get; set; }
}

internal sealed class NegativePressureConfigDocument
{
    public string? PressureUnit { get; set; }
    public PressureInH2ODocument? TVPressureInH2OConfig { get; set; }
    public LongitudinalPressureInH2ODocument? LVPressureInH2OConfig { get; set; }
}

internal sealed class PressureInH2ODocument
{
    public bool IsActive { get; set; }
    public double PressureHysteresis { get; set; }
    public int DelayTime { get; set; }
    public string? PerformanceMode { get; set; }
    public double LowTemp { get; set; }
    public double LowTempPressure { get; set; }
    public double HighTemp { get; set; }
    public double HighTempPressure { get; set; }
    public double LowTempDiff { get; set; }
    public double LowTempDiffPressure { get; set; }
    public double HighTempDiff { get; set; }
    public double HighTempDiffPressure { get; set; }
}

internal sealed class LongitudinalPressureInH2ODocument
{
    public bool IsActive { get; set; }
    public double PressureHysteresis { get; set; }
    public int DelayTime { get; set; }
    public double TargetPressure { get; set; }
}

internal sealed class GasConfigDocument
{
    public string? GasType { get; set; }
    public int StartDayAge { get; set; }
    public int StopDayAge { get; set; }
    public string? StartTime { get; set; }
    public string? StopTime { get; set; }
    public double UpperLimitDeviation { get; set; }
    public double ExceedUpperLimitAirVolumeAdd { get; set; }
    public double? LowerLimitDeviation { get; set; }
    public double? UnderUpperLimitAirVolumeReduce { get; set; }
    public bool NormallyOpen { get; set; }
}

internal sealed class DehumidificationConfigDocument
{
    public bool EnabledStatus { get; set; }
    public int StartDayAge { get; set; }
    public int StopDayAge { get; set; }
    public string? StartTime { get; set; }
    public string? StopTime { get; set; }
    public bool WHStopDisposeHumidity { get; set; }
    public bool UnderHeatStopDisposeHumidity { get; set; }
    public double StartDisposeHumidityDeviation { get; set; }
    public double StopDisposeHumidityDeviation { get; set; }
    public double DisposeHumidityAirVolumeAdd { get; set; }
    public bool NormallyOpen { get; set; }
}

internal sealed class TransitionalVentilationLevelConfigDocument
{
    public string? LevelName { get; set; }
    public int[]? AirVolume { get; set; }
    public int MinOpenDuration { get; set; }
    public List<FanUnitDocument>? FanUnitList { get; set; }
    public List<VariableFanUnitDocument>? VariableFanUnitList { get; set; }
    public int Sort { get; set; }
}

internal sealed class LongitudinalVentilationConfigDocument
{
    public string? LevelName { get; set; }
    public double LevelAirVolume { get; set; }
    public double StartTempDeviation { get; set; }
    public List<FanUnitDocument>? VenFanUnitList { get; set; }
    public List<VariableFanUnitDocument>? VariableFanUnitList { get; set; }
}

internal sealed class FanUnitDocument
{
    public string? Name { get; set; }
    public double TotalAirVolume { get; set; }
    public string? OperatingMode { get; set; }
}

internal sealed class VariableFanUnitDocument
{
    public string? Name { get; set; }
    public string? ModelName { get; set; }
    public double OpenFrequency { get; set; }
}

internal sealed class DayAgeVentilationCurveDocument
{
    public int DayAge { get; set; }
    public double TranVentMinValue { get; set; }
    public double TranVentMaxValue { get; set; }
    public double MaxValueLimit { get; set; }
    public double LongVentLevelLimit { get; set; }
}

internal sealed class DayAgeRespiratoryCapacityCurveDocument
{
    public int DayAge { get; set; }
    public List<OutdoorRespiratoryPointDocument>? List { get; set; }
}

internal sealed class OutdoorRespiratoryPointDocument
{
    public double OutdoorTemp { get; set; }
    public double TargetValue { get; set; }
}

internal sealed class DayAgeTemperatureCurveDocument
{
    public int DayAge { get; set; }
    public double TargetTemperature { get; set; }
    public double ComfortTemperature { get; set; }
    public double LowAlarmTemperature { get; set; }
    public double UpperAlarmTemperature { get; set; }
    public double LongUpperAlarmTemperature { get; set; }
    public double StartHeatingTemperature { get; set; }
    public double StartLongWindTemperature { get; set; }
    public double StartRefrigerationTemperature { get; set; }
}

internal sealed class DayAgeWeatherCurveDocument
{
    public int DayAge { get; set; }
    public double HumidityHeatCompCoefficient { get; set; }
    public double AirCoolingCompCoefficient { get; set; }
    public double CO2UpperLimit { get; set; }
    public double CO2LowerLimit { get; set; }
    public double NH3UpperLimit { get; set; }
    public double HeatStressIndex { get; set; }
    public double TargetHumidity { get; set; }
}

internal sealed class DayAgeWeightCurveDocument
{
    public int DayAge { get; set; }
    public double Weight { get; set; }
}

internal sealed class VentilationQuantityRectificationDocument
{
    public double MiniRespiratoryCapacityRect { get; set; }
    public double MiniVentilationQuantityRect { get; set; }
    public double ComfortTemperatureRect { get; set; }
    public double TranVentMinValueRect { get; set; }
    public double TranVentMaxValueRect { get; set; }
    public double StartLongWindTempDeviationRect { get; set; }
    public bool IsLongTerm { get; set; }
    public int RectificationDuration { get; set; }
    public DateTimeOffset? StartTime { get; set; }
}

internal sealed class StirringFanConfigDocument
{
    public int MinRunTime { get; set; }
    public List<StirringFanItemDocument>? StirringFanConfigList { get; set; }
}

internal sealed class StirringFanItemDocument
{
    public string? Equipment { get; set; }
    public bool SpaceTimeFanSync { get; set; }
    public bool SpaceTimeFanAsync { get; set; }
    public bool HeatSync { get; set; }
    public bool Continue { get; set; }
    public bool RangeModel { get; set; }
    public bool RoomTempDiff { get; set; }
    public bool SensorsDiff { get; set; }
    public int MinSpeed { get; set; }
    public int MaxSpeed { get; set; }
    public int TempZone { get; set; }
    public int SpeedMinChange { get; set; }
    public int SpeedMaxChange { get; set; }
    public int StartDayAge { get; set; }
    public int StopDayAge { get; set; }
    public string? StartTime { get; set; }
    public string? StopTime { get; set; }
    public double StartAirVolume { get; set; }
    public double StopAirVolume { get; set; }
    public bool NormallyOpen { get; set; }
}
