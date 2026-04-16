using System.Text.RegularExpressions;
using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Infrastructure;

public sealed class MarkdownEnvironmentControlDefinitionLoader
{
    private static readonly Regex HeadingRegex = new(@"^##\s+(?<title>.+)$", RegexOptions.Compiled);
    private static readonly Regex SubHeadingRegex = new(@"^###\s+(?<title>.+)$", RegexOptions.Compiled);
    private static readonly Regex KeyParameterRegex = new(@"^- `(?<name>[^`]+)`：(?<desc>.+)$", RegexOptions.Compiled);

    public IReadOnlyList<ProcessSectionDefinition> Load(string markdownPath)
    {
        var lines = File.ReadAllLines(markdownPath);
        var sections = ParseSections(lines);
        var mappings = ParseMappings(lines);

        return sections
            .Select(section => ApplyMappings(section, mappings))
            .ToList();
    }

    private static IReadOnlyList<ProcessSectionDefinition> ParseSections(IReadOnlyList<string> lines)
    {
        var sections = new List<ProcessSectionDefinition>();
        string? currentTitle = null;
        var currentNormalizedTitle = string.Empty;
        var configParams = new List<ParameterDefinition>();
        var inputParams = new List<ParameterDefinition>();
        var isInKeyParameters = false;

        void FlushCurrent()
        {
            if (string.IsNullOrWhiteSpace(currentTitle))
            {
                return;
            }

            sections.Add(new ProcessSectionDefinition(
                currentTitle,
                currentNormalizedTitle,
                configParams.ToList(),
                inputParams.ToList()));
            configParams.Clear();
            inputParams.Clear();
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].TrimEnd();
            var headingMatch = HeadingRegex.Match(line);
            if (headingMatch.Success)
            {
                var headingTitle = headingMatch.Groups["title"].Value.Trim();
                if (headingTitle.StartsWith("13.", StringComparison.Ordinal))
                {
                    FlushCurrent();
                    break;
                }

                FlushCurrent();
                currentTitle = headingTitle;
                currentNormalizedTitle = NormalizeTitle(headingTitle);
                isInKeyParameters = false;
                continue;
            }

            var subHeadingMatch = SubHeadingRegex.Match(line);
            if (subHeadingMatch.Success)
            {
                var subHeading = subHeadingMatch.Groups["title"].Value.Trim();
                isInKeyParameters = false;

                if (subHeading.Contains("配置参数", StringComparison.Ordinal))
                {
                    var rows = ReadTable(lines, ref i);
                    configParams.AddRange(rows.Select(row => new ParameterDefinition(
                        row[0],
                        row[1],
                        row[2],
                        row[3],
                        ParameterSource.Configuration,
                        Array.Empty<ParameterBinding>())));
                }

                continue;
            }

            if (line.Trim() == "**关键参数**:")
            {
                isInKeyParameters = true;
                continue;
            }

            if (!isInKeyParameters)
            {
                continue;
            }

            var match = KeyParameterRegex.Match(line.Trim());
            if (match.Success)
            {
                var englishName = match.Groups["name"].Value.Trim();
                var description = match.Groups["desc"].Value.Trim();
                inputParams.Add(new ParameterDefinition(
                    ChineseName: ExtractChineseName(description),
                    EnglishName: englishName,
                    DataType: InferDataType(description),
                    Description: description,
                    Source: ParameterSource.RuntimeInput,
                    Bindings: Array.Empty<ParameterBinding>()));
                continue;
            }

            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#####", StringComparison.Ordinal) || line.StartsWith("####", StringComparison.Ordinal))
            {
                isInKeyParameters = false;
            }
        }

        FlushCurrent();
        return sections;
    }

    private static Dictionary<string, Dictionary<string, List<ParameterBinding>>> ParseMappings(IReadOnlyList<string> lines)
    {
        var result = new Dictionary<string, Dictionary<string, List<ParameterBinding>>>(StringComparer.OrdinalIgnoreCase);
        var inMappingSection = false;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].TrimEnd();
            if (!inMappingSection)
            {
                if (line.StartsWith("## 13.", StringComparison.Ordinal))
                {
                    inMappingSection = true;
                }

                continue;
            }

            var subHeadingMatch = SubHeadingRegex.Match(line);
            if (!subHeadingMatch.Success)
            {
                continue;
            }

            var currentNormalizedTitle = NormalizeTitle(subHeadingMatch.Groups["title"].Value.Trim());
            var rows = ReadTable(lines, ref i);
            var byParameter = new Dictionary<string, List<ParameterBinding>>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows)
            {
                var parameter = row[0];
                if (!byParameter.TryGetValue(parameter, out var bindings))
                {
                    bindings = new List<ParameterBinding>();
                    byParameter[parameter] = bindings;
                }

                bindings.Add(new ParameterBinding(row[1], row[2], row[3]));
            }

            result[currentNormalizedTitle] = byParameter;
        }

        return result;
    }

    private static ProcessSectionDefinition ApplyMappings(
        ProcessSectionDefinition section,
        Dictionary<string, Dictionary<string, List<ParameterBinding>>> mappings)
    {
        if (!mappings.TryGetValue(section.NormalizedTitle, out var sectionMappings))
        {
            return section;
        }

        static ParameterDefinition AttachBindings(
            ParameterDefinition parameter,
            Dictionary<string, List<ParameterBinding>> sectionMappings)
        {
            return sectionMappings.TryGetValue(parameter.EnglishName, out var bindings)
                ? parameter with { Bindings = bindings }
                : parameter;
        }

        return section with
        {
            ConfigurationParameters = section.ConfigurationParameters.Select(p => AttachBindings(p, sectionMappings)).ToList(),
            InputParameters = section.InputParameters.Select(p => AttachBindings(p, sectionMappings)).ToList()
        };
    }

    private static List<string[]> ReadTable(IReadOnlyList<string> lines, ref int index)
    {
        var rows = new List<string[]>();

        while (index + 1 < lines.Count && string.IsNullOrWhiteSpace(lines[index + 1]))
        {
            index++;
        }

        if (index + 2 >= lines.Count || !lines[index + 1].TrimStart().StartsWith("|", StringComparison.Ordinal))
        {
            return rows;
        }

        index += 2;
        while (index + 1 < lines.Count)
        {
            var candidate = lines[index + 1].Trim();
            if (!candidate.StartsWith("|", StringComparison.Ordinal))
            {
                break;
            }

            index++;
            var columns = candidate
                .Split('|', StringSplitOptions.TrimEntries)
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .ToArray();

            if (columns.Length >= 4)
            {
                rows.Add(columns.Take(4).ToArray());
            }
        }

        return rows;
    }

    private static string ExtractChineseName(string description)
    {
        var leftParen = description.IndexOf('（');
        return leftParen > 0 ? description[..leftParen].Trim() : description;
    }

    private static string InferDataType(string description)
    {
        if (description.Contains("布尔", StringComparison.Ordinal))
        {
            return "布尔";
        }

        if (description.Contains("温度", StringComparison.Ordinal) ||
            description.Contains("风量", StringComparison.Ordinal) ||
            description.Contains("浓度", StringComparison.Ordinal) ||
            description.Contains("系数", StringComparison.Ordinal) ||
            description.Contains("偏差", StringComparison.Ordinal))
        {
            return "数值";
        }

        return "运行时输入";
    }

    private static string NormalizeTitle(string title)
    {
        var text = Regex.Replace(title, @"^\d+(\.\d+)?\s*", string.Empty);
        text = text.Replace("（包含气体、负压、除湿）", string.Empty, StringComparison.Ordinal);
        return text.Trim();
    }
}
