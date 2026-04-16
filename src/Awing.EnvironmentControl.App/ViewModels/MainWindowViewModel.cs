using System.Collections.ObjectModel;
using System.Reflection;
using Awing.EnvironmentControl.Domain.Models;
using Awing.EnvironmentControl.Infrastructure;

namespace Awing.EnvironmentControl.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    public string Title { get; }
    public string Summary { get; }
    public string Status { get; }
    public ObservableCollection<BusinessSectionViewModel> Sections { get; }

    private MainWindowViewModel(EnvironmentControlConfiguration configuration, string databasePath)
    {
        Title = "Environment Control Config Viewer";
        var sections = BuildSections(configuration);
        Summary = $"Batch {configuration.Breeding.Batch}, DayAge {configuration.Breeding.DayAge}, Quantity {configuration.Breeding.CurrentQuantity}, Sections {sections.Count}.";
        Status = $"Source: {databasePath}";
        Sections = new ObservableCollection<BusinessSectionViewModel>(sections);
    }

    public static MainWindowViewModel CreateDefault()
    {
        var root = ResolveWorkspaceRoot(AppContext.BaseDirectory);
        var databasePath = Path.Combine(root, "AwingIoT.db");
        var repository = new EnvironmentControlConfigurationRepository();
        var configuration = repository.Load(databasePath);
        return new MainWindowViewModel(configuration, databasePath);
    }

    private static IReadOnlyList<BusinessSectionViewModel> BuildSections(EnvironmentControlConfiguration configuration)
    {
        return
        [
            new BusinessSectionViewModel(
                "Batch And Resolved Values",
                [
                    CreateGroup("Breeding", configuration.Breeding),
                    CreateGroup("Resolved Profile", configuration.Ventilation.ResolvedProfile)
                ]),
            new BusinessSectionViewModel(
                "Ventilation",
                [
                    CreateGroup("Strategy", configuration.Ventilation.Strategy),
                    CreateGroup("Negative Pressure", configuration.Ventilation.NegativePressure),
                    CreateGroup("Gas Rules", configuration.Ventilation.GasRules),
                    CreateGroup("Dehumidification", configuration.Ventilation.Dehumidification),
                    CreateGroup("Rectification", configuration.Ventilation.Rectification),
                    CreateGroup("Transitional Levels", configuration.Ventilation.TransitionalLevels),
                    CreateGroup("Longitudinal Levels", configuration.Ventilation.LongitudinalLevels),
                    CreateGroup("DayAge Ventilation Curves", configuration.Ventilation.DayAgeVentilationCurves),
                    CreateGroup("DayAge Respiratory Curves", configuration.Ventilation.DayAgeRespiratoryCurves),
                    CreateGroup("DayAge Temperature Curves", configuration.Ventilation.DayAgeTemperatureCurves),
                    CreateGroup("DayAge Weather Curves", configuration.Ventilation.DayAgeWeatherCurves),
                    CreateGroup("DayAge Weight Curves", configuration.Ventilation.DayAgeWeightCurves)
                ]),
            new BusinessSectionViewModel(
                "Stirring Fan",
                [
                    CreateGroup("Stirring Fan Config", configuration.StirringFan)
                ])
        ];
    }

    private static BusinessGroupViewModel CreateGroup(string title, object? value) =>
        new(title, new ObservableCollection<BusinessPropertyRowViewModel>(FlattenObject(title, value)));

    private static IReadOnlyList<BusinessPropertyRowViewModel> FlattenObject(string groupTitle, object? value)
    {
        var rows = new List<BusinessPropertyRowViewModel>();
        FlattenInto(rows, groupTitle, value, null);
        return rows;
    }

    private static void FlattenInto(ICollection<BusinessPropertyRowViewModel> rows, string groupTitle, object? value, string? path)
    {
        if (value is null)
        {
            rows.Add(new BusinessPropertyRowViewModel(groupTitle, path ?? "(empty)", "null"));
            return;
        }

        var type = value.GetType();
        if (IsScalar(type))
        {
            rows.Add(new BusinessPropertyRowViewModel(groupTitle, path ?? type.Name, FormatScalar(value)));
            return;
        }

        if (value is System.Collections.IEnumerable enumerable and not string)
        {
            var index = 0;
            var any = false;
            foreach (var item in enumerable)
            {
                any = true;
                FlattenInto(rows, groupTitle, item, $"{path ?? "Items"}[{index}]");
                index++;
            }

            if (!any)
            {
                rows.Add(new BusinessPropertyRowViewModel(groupTitle, path ?? "Items", "[]"));
            }

            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var nextPath = string.IsNullOrWhiteSpace(path) ? property.Name : $"{path}.{property.Name}";
            FlattenInto(rows, groupTitle, property.GetValue(value), nextPath);
        }
    }

    private static bool IsScalar(Type type)
    {
        var actualType = Nullable.GetUnderlyingType(type) ?? type;
        return actualType.IsPrimitive
            || actualType.IsEnum
            || actualType == typeof(string)
            || actualType == typeof(decimal)
            || actualType == typeof(double)
            || actualType == typeof(float)
            || actualType == typeof(DateTime)
            || actualType == typeof(DateTimeOffset)
            || actualType == typeof(TimeSpan);
    }

    private static string FormatScalar(object value) =>
        value switch
        {
            DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
            double number => number.ToString("0.###"),
            float number => number.ToString("0.###"),
            decimal number => number.ToString("0.###"),
            bool flag => flag ? "true" : "false",
            _ => value.ToString() ?? string.Empty
        };

    private static string ResolveWorkspaceRoot(string current)
    {
        var directory = new DirectoryInfo(current);
        while (directory is not null)
        {
            var databasePath = Path.Combine(directory.FullName, "AwingIoT.db");
            if (File.Exists(databasePath))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Unable to locate LiteDB database from current directory.");
    }
}

public sealed class BusinessSectionViewModel
{
    public BusinessSectionViewModel(string title, IReadOnlyList<BusinessGroupViewModel> groups)
    {
        Title = title;
        Groups = new ObservableCollection<BusinessGroupViewModel>(groups);
    }

    public string Title { get; }
    public ObservableCollection<BusinessGroupViewModel> Groups { get; }
}

public sealed class BusinessGroupViewModel
{
    public BusinessGroupViewModel(string title, ObservableCollection<BusinessPropertyRowViewModel> rows)
    {
        Title = title;
        Rows = rows;
    }

    public string Title { get; }
    public string Header => $"{Title} ({Rows.Count})";
    public ObservableCollection<BusinessPropertyRowViewModel> Rows { get; }
}

public sealed record BusinessPropertyRowViewModel(
    string Group,
    string PropertyPath,
    string Value);
