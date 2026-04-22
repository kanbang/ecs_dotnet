using System.Linq.Expressions;
using System.Reflection;
using Awing.EnvironmentControl.Domain.Configurations;
using LiteDB;

namespace Awing.EnvironmentControl.Infrastructure;

public sealed class EnvironmentControlConfigurationRepository
{
    private static readonly BsonMapper Mapper = CreateMapper();

    public EnvironmentControlConfiguration Load(string databasePath)
    {
        using var database = new LiteDatabase(new ConnectionString
        {
            Filename = databasePath,
            ReadOnly = true,
            Connection = ConnectionType.Shared
        }, Mapper);

        var breeding = ReadSingle<BreedingInformationConfiguration>(database, "BreedingInformationConfig");
        var strategy = ReadSingle<VentilationStrategyConfiguration>(database, "VentilationStrategyConfig");
        var negativePressure = ReadSingle<NegativePressureConfiguration>(database, "NegativePressureConfig");
        var dehumidification = ReadSingle<DehumidificationBusinessConfiguration>(database, "DehumidificationConfig");
        var rectification = ReadSingle<VentilationRectificationConfiguration>(database, "VentilationQuantityRectification");
        var apparentTemperatureCompensation = ReadSingleOrDefault<ApparentTemperatureCompensationConfiguration>(database, "ApparentTemperatureConfig")
            ?? CreateDefaultApparentTemperatureCompensation();
        var airInletTempDiffAdjust = ReadSingleOrDefault<AirInletTempDiffAdjustConfiguration>(database, "AirInletTempDiffAdjust")
            ?? new AirInletTempDiffAdjustConfiguration();
        var fanUnitSettings = ReadMany<FanUnitSettingsGroupConfiguration>(database, "FanUnitSettingsConfig");
        var variableFanSettings = ReadMany<VariableFanSettingsConfiguration>(database, "VariableFanSettings");
        var fanModelAirVolumeContrasts = ReadMany<FanModelAirVolumeContrastConfiguration>(database, "FanModelAirVolumeContrast");
        var variableFanModelAirVolumeContrasts = ReadMany<VariableFanModelAirVolumeContrastConfiguration>(database, "VariableFanModelAirVolumeContrast");
        var stirringFan = ReadSingle<StirringFanBusinessConfiguration>(database, "StirringFanConfig");

        var gasRules = ReadMany<GasRuleConfiguration>(database, "GasConfig");
        var airInletEquipments = ReadMany<AirInletEquipmentConfiguration>(database, "AirInletEquipmentConfig");
        var fanAirInletMappings = ReadMany<FanAirInletMappingConfiguration>(database, "FanAirInletConfig");
        var transitionalLevels = ReadMany<TransitionalVentilationLevelConfiguration>(database, "TransitionalVentilationLevelConfig")
            .OrderBy(item => item.Sort)
            .ToList();
        var longitudinalLevels = ReadMany<LongitudinalVentilationLevelConfiguration>(database, "LongitudinalVentilationConfig")
            .OrderBy(item => ExtractSort(item.LevelName))
            .ToList();
        var ventilationCurves = ReadMany<DayAgeVentilationCurveEntry>(database, "DayAgeVentilationCurve")
            .OrderBy(item => item.DayAge)
            .ToList();
        var respiratoryCurves = ReadMany<DayAgeRespiratoryCurveEntry>(database, "DayAgeRespiratoryCapacityCurve")
            .OrderBy(item => item.DayAge)
            .ToList();
        var temperatureCurves = ReadMany<DayAgeTemperatureCurveEntry>(database, "DayAgeTemperatureCurve")
            .OrderBy(item => item.DayAge)
            .ToList();
        var weatherCurves = ReadMany<DayAgeWeatherCurveEntry>(database, "DayAgeWeatherCurve")
            .OrderBy(item => item.DayAge)
            .ToList();
        var weightCurves = ReadMany<DayAgeWeightCurveEntry>(database, "DayAgeWeightCurve")
            .OrderBy(item => item.DayAge)
            .ToList();

        return new EnvironmentControlConfiguration
        {
            Breeding = breeding,
            Ventilation = new VentilationBusinessConfiguration
            {
                Strategy = strategy,
                NegativePressure = negativePressure,
                Rectification = rectification,
                ApparentTemperatureCompensation = apparentTemperatureCompensation,
                Dehumidification = dehumidification,
                GasRules = gasRules,
                AirInlet = new AirInletBusinessConfiguration
                {
                    TempDiffAdjust = airInletTempDiffAdjust,
                    Equipments = airInletEquipments,
                    LevelMappings = fanAirInletMappings
                },
                TransitionalLevels = transitionalLevels,
                LongitudinalLevels = longitudinalLevels,
                VariableFanSettings = variableFanSettings,
                FanModelAirVolumeContrasts = fanModelAirVolumeContrasts,
                VariableFanModelAirVolumeContrasts = variableFanModelAirVolumeContrasts,
                DayAgeVentilationCurves = ventilationCurves,
                DayAgeRespiratoryCurves = respiratoryCurves,
                DayAgeTemperatureCurves = temperatureCurves,
                DayAgeWeatherCurves = weatherCurves,
                DayAgeWeightCurves = weightCurves
            },
            FanUnitSettings = fanUnitSettings,
            StirringFan = stirringFan
        };
    }

    private static T ReadSingle<T>(LiteDatabase database, string collectionName)
    {
        try
        {
            return database.GetCollection<T>(collectionName).FindAll().First();
        }
        catch (InvalidCastException exception)
        {
            throw CreateMappingException<T>(database, collectionName, exception);
        }
    }

    private static T? ReadSingleOrDefault<T>(LiteDatabase database, string collectionName)
    {
        try
        {
            return database.GetCollection<T>(collectionName).FindAll().FirstOrDefault();
        }
        catch (InvalidCastException exception)
        {
            throw CreateMappingException<T>(database, collectionName, exception);
        }
    }

    private static IReadOnlyList<T> ReadMany<T>(LiteDatabase database, string collectionName)
    {
        try
        {
            return database.GetCollection<T>(collectionName).FindAll().ToList();
        }
        catch (InvalidCastException exception)
        {
            throw CreateMappingException<T>(database, collectionName, exception);
        }
    }

    private static ApparentTemperatureCompensationConfiguration CreateDefaultApparentTemperatureCompensation()
    {
        return new ApparentTemperatureCompensationConfiguration
        {
            HumidityHeat = new HumidityHeatCompensationConfiguration(),
            AirCooling = new AirCoolingCompensationConfiguration()
        };
    }

    private static Exception CreateMappingException<T>(LiteDatabase database, string collectionName, InvalidCastException exception)
    {
        var details = DiagnoseNumericConflicts(database, collectionName, typeof(T)).ToList();
        if (details.Count == 0)
        {
            return new InvalidOperationException(
                $"LiteDB failed to map collection '{collectionName}' to '{typeof(T).Name}'. No numeric type conflict was detected automatically.",
                exception);
        }

        var message = $"""
            LiteDB failed to map collection '{collectionName}' to '{typeof(T).Name}'.
            Detected numeric type mismatches:
            {string.Join(Environment.NewLine, details.Select(item => $"- {item}"))}
            """;

        return new InvalidOperationException(message, exception);
    }

    private static IEnumerable<string> DiagnoseNumericConflicts(LiteDatabase database, string collectionName, Type targetType)
    {
        var documents = database.GetCollection(collectionName)
            .FindAll()
            .Where(value => value.IsDocument)
            .Select(value => value.AsDocument);

        var index = 0;
        foreach (var document in documents)
        {
            foreach (var detail in DiagnoseDocument(document, targetType, $"{collectionName}[{index}]"))
            {
                yield return detail;
            }

            index++;
        }
    }

    private static IEnumerable<string> DiagnoseDocument(BsonDocument document, Type targetType, string path)
    {
        foreach (var property in targetType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var fieldName = property.GetCustomAttribute<ConfigFieldAttribute>()?.Name ?? property.Name;
            if (!document.TryGetValue(fieldName, out var value) || value.IsNull)
            {
                continue;
            }

            var propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

            if (propertyType == typeof(double) && (value.IsInt32 || value.IsInt64 || value.IsDecimal))
            {
                yield return $"{path}.{fieldName}: database type '{GetBsonTypeName(value)}' cannot be mapped to CLR 'double'.";
                continue;
            }

            if (propertyType == typeof(int) && (value.IsDouble || value.IsDecimal || value.IsInt64))
            {
                yield return $"{path}.{fieldName}: database type '{GetBsonTypeName(value)}' cannot be mapped to CLR 'int'.";
                continue;
            }

            if (TryGetCollectionElementType(propertyType, out var elementType) && value.IsArray)
            {
                var array = value.AsArray;
                for (var i = 0; i < array.Count; i++)
                {
                    var item = array[i];
                    if (item.IsDocument)
                    {
                        foreach (var detail in DiagnoseDocument(item.AsDocument, elementType, $"{path}.{fieldName}[{i}]"))
                        {
                            yield return detail;
                        }
                    }
                    else if (elementType == typeof(int) && (item.IsDouble || item.IsDecimal || item.IsInt64))
                    {
                        yield return $"{path}.{fieldName}[{i}]: database type '{GetBsonTypeName(item)}' cannot be mapped to CLR 'int'.";
                    }
                }

                continue;
            }

            if (value.IsDocument && IsComplexType(propertyType))
            {
                foreach (var detail in DiagnoseDocument(value.AsDocument, propertyType, $"{path}.{fieldName}"))
                {
                    yield return detail;
                }
            }
        }
    }

    private static string GetBsonTypeName(BsonValue value)
    {
        if (value.IsInt32) return "Int32";
        if (value.IsInt64) return "Int64";
        if (value.IsDouble) return "Double";
        if (value.IsDecimal) return "Decimal";
        if (value.IsString) return "String";
        if (value.IsBoolean) return "Boolean";
        if (value.IsDateTime) return "DateTime";
        if (value.IsDocument) return "Document";
        if (value.IsArray) return "Array";
        return value.Type.ToString();
    }

    private static bool TryGetCollectionElementType(Type type, out Type elementType)
    {
        if (type.IsArray)
        {
            elementType = type.GetElementType()!;
            return true;
        }

        if (type.IsGenericType)
        {
            var genericDefinition = type.GetGenericTypeDefinition();
            if (genericDefinition == typeof(List<>)
                || genericDefinition == typeof(IReadOnlyList<>)
                || genericDefinition == typeof(IEnumerable<>))
            {
                elementType = type.GetGenericArguments()[0];
                return true;
            }
        }

        elementType = typeof(object);
        return false;
    }

    private static bool IsComplexType(Type type) =>
        type != typeof(string)
        && type != typeof(DateTime)
        && type != typeof(DateTimeOffset)
        && !type.IsPrimitive
        && !type.IsEnum
        && type != typeof(decimal);

    private static int ExtractSort(string? levelName)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return int.MaxValue;
        }

        var digits = new string(levelName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : int.MaxValue;
    }

    private static BsonMapper CreateMapper()
    {
        var mapper = new BsonMapper();
        var configTypes = typeof(EnvironmentControlConfiguration).Assembly
            .GetTypes()
            .Where(type =>
                type.IsClass
                && !type.IsAbstract
                && type.Namespace == typeof(EnvironmentControlConfiguration).Namespace)
            .ToList();

        foreach (var type in configTypes)
        {
            RegisterTypeMapping(mapper, type);
        }

        return mapper;
    }

    private static void RegisterTypeMapping(BsonMapper mapper, Type type)
    {
        var entityMethod = typeof(BsonMapper)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(method => method.Name == nameof(BsonMapper.Entity) && method.IsGenericMethod && method.GetParameters().Length == 0)
            .MakeGenericMethod(type);
        var entityBuilder = entityMethod.Invoke(mapper, null)!;
        var builderType = entityBuilder.GetType();

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var parameter = Expression.Parameter(type, "x");
            var propertyAccess = Expression.Property(parameter, property);
            var delegateType = typeof(Func<,>).MakeGenericType(type, property.PropertyType);
            var lambda = Expression.Lambda(delegateType, propertyAccess, parameter);

            if (property.GetCustomAttribute<ConfigIgnoreAttribute>() is not null)
            {
                var ignoreMethod = builderType
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Single(method => method.Name == "Ignore" && method.IsGenericMethod)
                    .MakeGenericMethod(property.PropertyType);
                ignoreMethod.Invoke(entityBuilder, [lambda]);
                continue;
            }

            if (property.GetCustomAttribute<ConfigFieldAttribute>() is { } fieldAttribute)
            {
                var fieldMethod = builderType
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Single(method => method.Name == "Field" && method.IsGenericMethod)
                    .MakeGenericMethod(property.PropertyType);
                fieldMethod.Invoke(entityBuilder, [lambda, fieldAttribute.Name]);
            }
        }
    }
}

