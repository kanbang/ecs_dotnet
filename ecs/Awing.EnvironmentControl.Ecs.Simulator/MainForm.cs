using System.Drawing.Drawing2D;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Ecs.Core.Models;
using Awing.EnvironmentControl.Ecs.Core.Services;
using Awing.EnvironmentControl.Ecs.Core.Simulation;

namespace Awing.EnvironmentControl.Ecs.Simulator;

public sealed class MainForm : Form
{
    private static readonly FontFamily DefaultFontFamily = SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif;
    private static readonly Color AccentBlue = Color.FromArgb(52, 115, 181);
    private static readonly Color AccentPurple = Color.FromArgb(117, 78, 160);
    private static readonly Color AccentOrange = Color.FromArgb(196, 102, 42);
    private static readonly Color AccentGreen = Color.FromArgb(52, 133, 102);
    private static readonly Color AccentRed = Color.FromArgb(181, 71, 71);
    private static readonly Color AccentTeal = Color.FromArgb(40, 130, 145);
    private static readonly Color AccentBrown = Color.FromArgb(121, 88, 65);
    private static readonly Color AccentGold = Color.FromArgb(176, 126, 33);

    private readonly EcsConfigurationService _configurationService = new();
    private readonly EcsSimulationService _simulationService = new();
    private readonly ComboBox _scenarioComboBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button _runButton = new() { Text = "运行模拟", AutoSize = true };
    private readonly Label _statusLabel = new() { AutoSize = true };
    private readonly ListBox _eventListBox = new();
    private readonly ListBox _noteListBox = new();
    private readonly MetricBoardPanel _detailPanel = new() { Dock = DockStyle.Fill };
    private readonly TextBox _reasonTextBox = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly TimelinePanel _timelinePanel = new() { Dock = DockStyle.Fill };
    private readonly ListBox _segmentListBox = new();
    private readonly BarnLayoutPanel _barnLayoutPanel = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _sampleGrid = new() { ReadOnly = true, AutoGenerateColumns = false, AllowUserToAddRows = false };
    private readonly ChartPanel _temperatureChart = new("温度 / 湿度") { Dock = DockStyle.Fill };
    private readonly ChartPanel _airVolumeChart = new("需风 / 计划风量") { Dock = DockStyle.Fill };
    private readonly ChartPanel _gasChart = new("CO2 / NH3 / 负压") { Dock = DockStyle.Fill };
    private readonly string _databasePath;
    private readonly IReadOnlyList<EcsScenarioDefinition> _scenarios;
    private EnvironmentControlConfiguration? _currentConfiguration;

    public MainForm()
    {
        Text = "ECS 通风控制模拟器";
        Width = 1600;
        Height = 980;
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized;

        _databasePath = ResolveDatabasePath();
        _scenarios = ScenarioCatalog.CreateDefaults();
        _scenarioComboBox.DataSource = _scenarios.ToList();
        _scenarioComboBox.DisplayMember = nameof(EcsScenarioDefinition.Name);
        _runButton.Click += (_, _) => RunSimulation();

        BuildLayout();
        ConfigureGrid();
        if (_scenarioComboBox.Items.Count > 0)
        {
            _scenarioComboBox.SelectedIndex = 0;
        }

        RunSimulation();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            BackColor = Color.FromArgb(244, 240, 232),
            Padding = new Padding(4)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));

        root.Controls.Add(BuildLeftPanel(), 0, 0);
        root.Controls.Add(BuildCenterPanel(), 1, 0);
        root.Controls.Add(BuildRightPanel(), 2, 0);
        Controls.Add(root);
    }

    private Control BuildLeftPanel()
    {
        var leftPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(8),
            BackColor = Color.FromArgb(28, 58, 51)
        };

        leftPanel.Controls.Add(CreateCard("数据库", new[]
        {
            new Label
            {
                Text = _databasePath,
                MaximumSize = new Size(320, 0),
                AutoSize = true,
                ForeColor = Color.FromArgb(217, 230, 225)
            },
            _statusLabel
        }));

        leftPanel.Controls.Add(CreateCard("场景", new Control[]
        {
            _scenarioComboBox,
            _runButton
        }));

        _noteListBox.Height = 160;
        leftPanel.Controls.Add(CreateCard("摘要", new Control[] { _noteListBox }));

        _eventListBox.Height = 420;
        leftPanel.Controls.Add(CreateCard("事件", new Control[] { _eventListBox }));
        return leftPanel;
    }

    private Control BuildCenterPanel()
    {
        _segmentListBox.Dock = DockStyle.Fill;
        _reasonTextBox.Dock = DockStyle.Fill;

        var centerPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(4),
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.FromArgb(244, 240, 232)
        };
        centerPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 27));
        centerPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        centerPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 23));

        var topSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        topSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
        topSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        topSplit.Controls.Add(WrapPanel(_detailPanel, "控制细节看板"), 0, 0);
        topSplit.Controls.Add(WrapPanel(_reasonTextBox, "控制决策说明"), 1, 0);

        var bottomSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        bottomSplit.Controls.Add(WrapPanel(_timelinePanel, "当前周期剩余 ON 时间轴"), 0, 0);
        bottomSplit.Controls.Add(WrapPanel(_segmentListBox, "剩余 ON 段"), 1, 0);

        centerPanel.Controls.Add(topSplit, 0, 0);
        centerPanel.Controls.Add(WrapPanel(_barnLayoutPanel, "当前档位风机分区图"), 0, 1);
        centerPanel.Controls.Add(bottomSplit, 0, 2);
        return centerPanel;
    }

    private Control BuildRightPanel()
    {
        var rightPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(4),
            RowCount = 4,
            ColumnCount = 1
        };
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 21));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 21));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 21));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 37));
        rightPanel.Controls.Add(WrapPanel(_temperatureChart, "温度 / 湿度"), 0, 0);
        rightPanel.Controls.Add(WrapPanel(_airVolumeChart, "需风 / 计划风量"), 0, 1);
        rightPanel.Controls.Add(WrapPanel(_gasChart, "CO2 / NH3 / 负压"), 0, 2);
        rightPanel.Controls.Add(WrapPanel(_sampleGrid, "采样点"), 0, 3);
        return rightPanel;
    }

    private void ConfigureGrid()
    {
        _sampleGrid.Dock = DockStyle.Fill;
        _sampleGrid.BackgroundColor = Color.FromArgb(255, 249, 241);
        _sampleGrid.BorderStyle = BorderStyle.None;
        _sampleGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _sampleGrid.MultiSelect = false;
        _sampleGrid.SelectionChanged += (_, _) =>
        {
            if (_sampleGrid.CurrentRow?.DataBoundItem is EcsSimulationSample sample)
            {
                ShowSampleDetails(sample);
            }
        };

        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "时长", DataPropertyName = nameof(EcsSimulationSample.Elapsed), Width = 80 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "模式", DataPropertyName = nameof(EcsSimulationSample.Mode), Width = 88 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "当前档", DataPropertyName = nameof(EcsSimulationSample.Level), Width = 86 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "请求档", DataPropertyName = nameof(EcsSimulationSample.RequestedLevel), Width = 86 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "动作", DataPropertyName = nameof(EcsSimulationSample.DynamicLevelAction), Width = 78 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "舍温", DataPropertyName = nameof(EcsSimulationSample.IndoorTemperature), Width = 72 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "计划风量", DataPropertyName = nameof(EcsSimulationSample.PlannedAirVolume), Width = 90 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "剩余ON", DataPropertyName = nameof(EcsSimulationSample.RemainingOnSeconds), Width = 72 });
        _sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "说明", DataPropertyName = nameof(EcsSimulationSample.Reason), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private void RunSimulation()
    {
        if (_scenarioComboBox.SelectedItem is not EcsScenarioDefinition scenario)
        {
            return;
        }

        try
        {
            _statusLabel.Text = "正在加载配置并运行模拟...";
            var configuration = _configurationService.LoadFromDatabase(_databasePath);
            _currentConfiguration = configuration;
            _barnLayoutPanel.SetCatalog(configuration);
            var result = _simulationService.Run(configuration, scenario);

            _noteListBox.DataSource = result.Notes.ToList();
            _eventListBox.DataSource = result.Events
                .TakeLast(120)
                .Select(item => $"{item.Timestamp:HH:mm:ss} [{UiText.TranslateEventType(item.Type)}] {item.Label} {UiText.TranslateEventDetails(item.Details)}".Trim())
                .ToList();
            _sampleGrid.DataSource = result.Samples.ToList();

            _temperatureChart.SetSeries(
                result.Samples,
                new ChartSeries("舍内温度", AccentOrange, sample => sample.IndoorTemperature),
                new ChartSeries("室外温度", AccentBlue, sample => sample.OutdoorTemperature),
                new ChartSeries("湿度", AccentGreen, sample => sample.Humidity));

            _airVolumeChart.SetSeries(
                result.Samples,
                new ChartSeries("需求风量", AccentPurple, sample => sample.DemandAirVolume),
                new ChartSeries("计划风量", AccentRed, sample => sample.PlannedAirVolume),
                new ChartSeries("进风口%", AccentTeal, sample => sample.AirInletOpeningPercent));

            _gasChart.SetSeries(
                result.Samples,
                new ChartSeries("CO2", Color.FromArgb(91, 44, 111), sample => sample.Co2),
                new ChartSeries("NH3", Color.FromArgb(175, 96, 26), sample => sample.Nh3),
                new ChartSeries("负压", Color.FromArgb(20, 143, 119), sample => sample.Pressure));

            ShowSampleDetails(result.Samples.LastOrDefault());
            _statusLabel.Text = $"已完成：{result.ScenarioName}，样本数={result.Samples.Count}";
        }
        catch (Exception exception)
        {
            _statusLabel.Text = $"运行失败：{exception.Message}";
            _noteListBox.DataSource = new[] { exception.ToString() };
            _eventListBox.DataSource = Array.Empty<string>();
            _sampleGrid.DataSource = Array.Empty<EcsSimulationSample>();
            _temperatureChart.SetSeries(Array.Empty<EcsSimulationSample>());
            _airVolumeChart.SetSeries(Array.Empty<EcsSimulationSample>());
            _gasChart.SetSeries(Array.Empty<EcsSimulationSample>());
            ShowSampleDetails(null);
        }
    }

    private void ShowSampleDetails(EcsSimulationSample? sample)
    {
        _barnLayoutPanel.SetSample(sample);
        _timelinePanel.SetCycle(sample);

        if (sample is null)
        {
            _detailPanel.SetItems(Array.Empty<MetricTile>());
            _segmentListBox.DataSource = Array.Empty<string>();
            _reasonTextBox.Text = string.Empty;
            return;
        }

        var cycleTotalSeconds = Math.Max(1d, (sample.CycleEndTime - sample.CycleStartTime).TotalSeconds);
        var cycleProgress = Math.Clamp(sample.ExecutedCycleVolume / Math.Max(sample.RequiredCycleVolume, 1d), 0d, 1d);
        var onRatio = Math.Clamp(sample.RemainingOnSeconds / cycleTotalSeconds, 0d, 1d);
        var planRatio = Math.Clamp((sample.PlannedAirVolume ?? 0d) / Math.Max(sample.MaxAirVolumeLimit, 1d), 0d, 1d);

        _detailPanel.SetItems(new[]
        {
            new MetricTile("模式 / 动作", $"{UiText.TranslateMode(sample.Mode)} / {UiText.TranslateAction(sample.DynamicLevelAction)}", "当前模式与动作", AccentBlue, 0d),
            new MetricTile("档位路径", $"{sample.Level} <- {sample.RequestedLevel}", "已选档 / 请求档", AccentPurple, 0d),
            new MetricTile("舍内温度", $"{sample.IndoorTemperature:F1} ℃", $"室外 {sample.OutdoorTemperature:F1} ℃  湿度 {sample.Humidity:F1}%", AccentOrange, 0d),
            new MetricTile("气体 / 负压", $"CO2 {sample.Co2} / NH3 {sample.Nh3}", $"实际 {sample.Pressure:F1} Pa  目标 {sample.TargetPressure:F1} Pa", AccentGreen, 0d),
            new MetricTile("需求风量", $"{sample.DemandAirVolume:F0} m3/h", $"最小 {sample.MinimumAirVolume:F0}  温控 {sample.TemperatureAirVolume:F0}", AccentRed, Math.Clamp((sample.DemandAirVolume ?? 0d) / Math.Max(sample.MaxAirVolumeLimit, 1d), 0d, 1d)),
            new MetricTile("平滑 / 计划", $"{sample.SmoothAirVolume:F0} -> {sample.PlannedAirVolume:F0}", $"上限 {sample.MaxAirVolumeLimit:F0} m3/h", AccentTeal, planRatio),
            new MetricTile("周期进度", $"{sample.ExecutedCycleVolume:F0} / {sample.RequiredCycleVolume:F0} m3", $"剩余 {sample.RemainingRequiredVolume:F0} m3", AccentBrown, cycleProgress),
            new MetricTile("剩余 ON", $"{sample.RemainingOnSeconds:F0} s", $"单段 {sample.FanOpenDurationSeconds}s  交替 {sample.AlternateRunCount}", AccentGold, onRatio),
            new MetricTile("变频风机", $"{sample.VariableFanFrequency} Hz", $"风量 {sample.VariableAirVolume:F0} m3/h", AccentBlue, Math.Clamp(sample.VariableFanFrequency / 50d, 0d, 1d)),
            new MetricTile("进风口", $"{sample.AirInletOpeningPercent:F0} %", $"{sample.CycleStartTime:HH:mm:ss} -> {sample.CycleEndTime:HH:mm:ss}", AccentGreen, Math.Clamp((sample.AirInletOpeningPercent ?? 0d) / 100d, 0d, 1d))
        });

        _segmentListBox.DataSource = sample.Segments.Count == 0
            ? new[] { "当前周期后续没有 ON 段。" }
            : sample.Segments.Select((segment, index) =>
            {
                var delay = Math.Max(0d, (segment.StartTime - sample.Timestamp).TotalSeconds);
                var duration = (segment.EndTime - segment.StartTime).TotalSeconds;
                return $"#{index + 1}  延后 {delay,4:F0}s  {segment.StartTime:HH:mm:ss} -> {segment.EndTime:HH:mm:ss}  ON={duration,4:F0}s";
            }).ToArray();

        _reasonTextBox.Text = sample.Reason;
    }

    private static Control WrapPanel(Control inner, string title)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(255, 249, 241),
            Padding = inner is MetricBoardPanel ? new Padding(8) : new Padding(10),
            Margin = new Padding(4)
        };

        var label = new Label
        {
            Text = title,
            Dock = DockStyle.Top,
            Font = new Font(DefaultFontFamily, 12, FontStyle.Bold),
            Height = 28
        };

        panel.Controls.Add(inner);
        panel.Controls.Add(label);
        inner.Dock = DockStyle.Fill;
        return panel;
    }

    private static Panel CreateCard(string title, IEnumerable<Control> controls)
    {
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Width = 330,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 8),
            BackColor = Color.FromArgb(39, 74, 66)
        };

        panel.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            ForeColor = Color.FromArgb(245, 233, 213),
            Font = new Font(DefaultFontFamily, 11, FontStyle.Bold)
        });

        foreach (var control in controls)
        {
            control.Width = 300;
            if (control is Label label)
            {
                label.ForeColor = Color.FromArgb(217, 230, 225);
            }

            panel.Controls.Add(control);
        }

        return panel;
    }

    private static string ResolveDatabasePath()
    {
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "AwingIoT.db")),
            Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "ecs", "AwingIoT.db")),
            Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "AwingIoT.db"))
        };
        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
    }
}

internal sealed record MetricTile(string Title, string Value, string Hint, Color AccentColor, double FillRatio);
internal sealed record ChartSeries(string Name, Color Color, Func<EcsSimulationSample, double?> Selector);

internal static class UiText
{
    public static string TranslateMode(string mode) => mode switch
    {
        "Mini" => "最小通风",
        "Transition" => "过渡通风",
        "Tunnel" => "纵向通风",
        _ => mode
    };

    public static string TranslateAction(string action) => action switch
    {
        "Hold" or "保持" => "保持",
        "DynamicShift" or "动态切档" => "动态切档",
        _ => action
    };

    public static string TranslateEventType(string type) => type switch
    {
        "ModeChanged" => "模式切换",
        "LevelChanged" => "档位变化",
        "CycleReplan" => "周期重排",
        "CycleUpgrade" => "周期升档",
        "CycleDowngrade" => "周期降档",
        _ => type
    };

    public static string TranslateEventDetails(string details) =>
        details
            .Replace("Mini", "最小通风", StringComparison.Ordinal)
            .Replace("Transition", "过渡通风", StringComparison.Ordinal)
            .Replace("Tunnel", "纵向通风", StringComparison.Ordinal);
}

internal sealed class MetricBoardPanel : Panel
{
    private IReadOnlyList<MetricTile> _items = Array.Empty<MetricTile>();

    public MetricBoardPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(255, 253, 248);
    }

    public void SetItems(IReadOnlyList<MetricTile> items)
    {
        _items = items;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        if (_items.Count == 0)
        {
            using var emptyBrush = new SolidBrush(Color.FromArgb(120, 106, 95));
            e.Graphics.DrawString("选择一个采样点以查看控制细节。", Font, emptyBrush, new PointF(16, 16));
            return;
        }

        var columns = 4;
        const float gap = 4f;
        var tileWidth = Math.Max(140f, (Width - ((columns + 1) * gap)) / columns);
        const float tileHeight = 60f;

        for (var index = 0; index < _items.Count; index++)
        {
            var row = index / columns;
            var column = index % columns;
            var rect = new RectangleF(gap + (column * (tileWidth + gap)), gap + (row * (tileHeight + gap)), tileWidth, tileHeight);
            DrawTile(e.Graphics, _items[index], rect);
        }
    }

    private void DrawTile(Graphics graphics, MetricTile item, RectangleF rect)
    {
        using var cardBrush = new SolidBrush(Color.White);
        using var borderPen = new Pen(Color.FromArgb(227, 216, 200), 1);
        using var accentBrush = new SolidBrush(Color.FromArgb(26, item.AccentColor));
        using var accentPen = new Pen(item.AccentColor, 3);
        using var titleBrush = new SolidBrush(Color.FromArgb(102, 88, 74));
        using var valueBrush = new SolidBrush(Color.FromArgb(52, 41, 31));
        using var hintBrush = new SolidBrush(Color.FromArgb(125, 113, 101));
        using var cardPath = DrawingHelpers.CreateRoundedRectangle(rect, 16f);

        graphics.FillPath(cardBrush, cardPath);
        graphics.FillPath(accentBrush, cardPath);
        graphics.DrawPath(borderPen, cardPath);
        graphics.DrawLine(accentPen, rect.Left + 8, rect.Top + 10, rect.Left + 8, rect.Bottom - 10);

        if (item.FillRatio > 0)
        {
            var barRect = new RectangleF(rect.Left + 18, rect.Bottom - 11, Math.Max(0, rect.Width - 36), 4);
            using var barBg = new SolidBrush(Color.FromArgb(237, 231, 220));
            using var barFill = new SolidBrush(item.AccentColor);
            using var bgPath = DrawingHelpers.CreateRoundedRectangle(barRect, 6f);
            graphics.FillPath(barBg, bgPath);
            var fillRect = new RectangleF(barRect.X, barRect.Y, barRect.Width * (float)Math.Clamp(item.FillRatio, 0d, 1d), barRect.Height);
            using var fillPath = DrawingHelpers.CreateRoundedRectangle(fillRect, 6f);
            graphics.FillPath(barFill, fillPath);
        }

        using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
        graphics.DrawString(item.Title, new Font(Font.FontFamily, 8.5f, FontStyle.Bold), titleBrush, new RectangleF(rect.Left + 18, rect.Top + 8, rect.Width - 26, 14), format);
        graphics.DrawString(item.Value, new Font(Font.FontFamily, 11.4f, FontStyle.Bold), valueBrush, new RectangleF(rect.Left + 18, rect.Top + 22, rect.Width - 26, 18), format);
        graphics.DrawString(item.Hint, new Font(Font.FontFamily, 7.8f, FontStyle.Regular), hintBrush, new RectangleF(rect.Left + 18, rect.Top + 40, rect.Width - 26, 14), format);
    }
}

internal sealed class ChartPanel : Panel
{
    private IReadOnlyList<EcsSimulationSample> _samples = Array.Empty<EcsSimulationSample>();
    private IReadOnlyList<ChartSeries> _series = Array.Empty<ChartSeries>();
    private readonly string _chartTitle;

    public ChartPanel(string chartTitle)
    {
        _chartTitle = chartTitle;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(255, 253, 248);
    }

    public void SetSeries(IReadOnlyList<EcsSimulationSample> samples, params ChartSeries[] series)
    {
        _samples = samples;
        _series = series;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using var titleBrush = new SolidBrush(Color.FromArgb(79, 47, 29));
        e.Graphics.DrawString(_chartTitle, new Font(Font.FontFamily, 12, FontStyle.Bold), titleBrush, new RectangleF(12, 8, Width - 24, 24));

        var plotRect = new RectangleF(56, 36, Math.Max(20, Width - 74), Math.Max(20, Height - 72));
        using var borderPen = new Pen(Color.FromArgb(216, 204, 186), 1);
        e.Graphics.DrawRectangle(borderPen, plotRect.X, plotRect.Y, plotRect.Width, plotRect.Height);
        if (_samples.Count < 2 || _series.Count == 0)
        {
            return;
        }

        var values = _series.SelectMany(series => _samples.Select(sample => series.Selector(sample)).Where(value => value.HasValue).Select(value => value!.Value)).ToList();
        if (values.Count == 0)
        {
            return;
        }

        var min = values.Min();
        var max = values.Max();
        if (Math.Abs(max - min) < 0.001)
        {
            max = min + 1;
        }

        using var gridPen = new Pen(Color.FromArgb(239, 228, 213), 1);
        using var axisBrush = new SolidBrush(Color.FromArgb(107, 98, 87));
        for (var i = 0; i < 4; i++)
        {
            var y = plotRect.Top + (plotRect.Height / 3f * i);
            e.Graphics.DrawLine(gridPen, plotRect.Left, y, plotRect.Right, y);
            e.Graphics.DrawString((max - ((max - min) / 3f * i)).ToString("F0"), Font, axisBrush, 4, y - 8);
        }

        foreach (var series in _series)
        {
            using var pen = new Pen(series.Color, 2f);
            PointF? previous = null;
            for (var i = 0; i < _samples.Count; i++)
            {
                var value = series.Selector(_samples[i]);
                if (!value.HasValue)
                {
                    previous = null;
                    continue;
                }

                var x = plotRect.Left + (plotRect.Width * i / Math.Max(_samples.Count - 1f, 1f));
                var y = plotRect.Bottom - (float)((value.Value - min) / (max - min) * plotRect.Height);
                var point = new PointF(x, y);
                if (previous.HasValue)
                {
                    e.Graphics.DrawLine(pen, previous.Value, point);
                }

                previous = point;
            }
        }

        var legendX = plotRect.Left;
        foreach (var series in _series)
        {
            using var pen = new Pen(series.Color, 3f);
            var y = Height - 16;
            e.Graphics.DrawLine(pen, legendX, y, legendX + 18, y);
            e.Graphics.DrawString(series.Name, Font, axisBrush, legendX + 22, y - 9);
            legendX += 120;
        }
    }
}

internal sealed class TimelinePanel : Panel
{
    private EcsSimulationSample? _sample;

    public TimelinePanel()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(255, 253, 248);
    }

    public void SetCycle(EcsSimulationSample? sample)
    {
        _sample = sample;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (_sample is null)
        {
            return;
        }

        var totalSeconds = Math.Max(1d, (_sample.CycleEndTime - _sample.CycleStartTime).TotalSeconds);
        var remainingSeconds = Math.Max(0d, (_sample.CycleEndTime - _sample.Timestamp).TotalSeconds);
        var executedSeconds = Math.Max(0d, (_sample.Timestamp - _sample.CycleStartTime).TotalSeconds);
        var left = 24f;
        var top = 52f;
        var width = Math.Max(120f, Width - 48f);
        var laneHeight = 24f;
        var laneGap = 18f;
        var executedLane = new RectangleF(left, top, width, laneHeight);
        var futureLane = new RectangleF(left, executedLane.Bottom + laneGap, width, laneHeight);
        var densityLane = new RectangleF(left, futureLane.Bottom + laneGap, width, laneHeight);

        using var bgBrush = new SolidBrush(Color.FromArgb(236, 229, 218));
        using var onBrush = new SolidBrush(Color.FromArgb(192, 82, 0));
        using var pastBrush = new SolidBrush(Color.FromArgb(196, 197, 201));
        using var densityBrush = new SolidBrush(Color.FromArgb(57, 140, 112));
        using var borderPen = new Pen(Color.FromArgb(157, 145, 131), 1);
        using var textBrush = new SolidBrush(Color.FromArgb(88, 75, 62));
        using var nowPen = new Pen(Color.FromArgb(31, 58, 147), 2);

        foreach (var lane in new[] { executedLane, futureLane, densityLane })
        {
            using var lanePath = DrawingHelpers.CreateRoundedRectangle(lane, 8f);
            e.Graphics.FillPath(bgBrush, lanePath);
            e.Graphics.DrawPath(borderPen, lanePath);
        }

        var executedRect = new RectangleF(executedLane.Left, executedLane.Top, executedLane.Width * (float)Math.Clamp(executedSeconds / totalSeconds, 0d, 1d), executedLane.Height);
        using (var executedPath = DrawingHelpers.CreateRoundedRectangle(executedRect, 8f))
        {
            e.Graphics.FillPath(pastBrush, executedPath);
        }

        foreach (var segment in _sample.Segments)
        {
            var startRatio = (segment.StartTime - _sample.CycleStartTime).TotalSeconds / totalSeconds;
            var endRatio = (segment.EndTime - _sample.CycleStartTime).TotalSeconds / totalSeconds;
            var rect = new RectangleF(left + (float)(width * startRatio), futureLane.Top, Math.Max(2f, (float)(width * (endRatio - startRatio))), futureLane.Height);
            using var rectPath = DrawingHelpers.CreateRoundedRectangle(rect, 8f);
            e.Graphics.FillPath(onBrush, rectPath);
        }

        var nowX = left + (float)(width * ((_sample.Timestamp - _sample.CycleStartTime).TotalSeconds / totalSeconds));
        e.Graphics.DrawLine(nowPen, nowX, top - 8, nowX, densityLane.Bottom + 10);

        var densityRect = new RectangleF(densityLane.Left, densityLane.Top, densityLane.Width * (float)Math.Clamp(_sample.RemainingOnSeconds / totalSeconds, 0d, 1d), densityLane.Height);
        using (var densityPath = DrawingHelpers.CreateRoundedRectangle(densityRect, 8f))
        {
            e.Graphics.FillPath(densityBrush, densityPath);
        }

        var header = $"周期#{_sample.CycleSequence}  模式={UiText.TranslateMode(_sample.Mode)}  当前档={_sample.Level}  请求档={_sample.RequestedLevel}  动作={UiText.TranslateAction(_sample.DynamicLevelAction)}";
        e.Graphics.DrawString(header, Font, textBrush, new PointF(left, 12));
        e.Graphics.DrawString("已执行区间", Font, textBrush, new PointF(left, executedLane.Top - 18));
        e.Graphics.DrawString("后续 ON 排程", Font, textBrush, new PointF(left, futureLane.Top - 18));
        e.Graphics.DrawString("剩余周期 ON 密度", Font, textBrush, new PointF(left, densityLane.Top - 18));
        e.Graphics.DrawString($"Qdone={_sample.ExecutedCycleVolume:F0} / Qcycle={_sample.RequiredCycleVolume:F0} m3，Qneed={_sample.RemainingRequiredVolume:F0} m3，ONremain={_sample.RemainingOnSeconds:F0}s", Font, textBrush, new PointF(left, densityLane.Bottom + 18));
        e.Graphics.DrawString("周期起点", Font, textBrush, new PointF(left, densityLane.Bottom + 42));
        var rightText = $"周期终点 / 剩余 {remainingSeconds:F0}s";
        var size = e.Graphics.MeasureString(rightText, Font);
        e.Graphics.DrawString(rightText, Font, textBrush, new PointF(left + width - size.Width, densityLane.Bottom + 42));
    }
}

internal sealed class BarnLayoutPanel : Panel
{
    private readonly System.Windows.Forms.Timer _timer;
    private EcsSimulationSample? _sample;
    private float _phase;
    private IReadOnlyList<string> _fixedFanCatalog = Array.Empty<string>();
    private IReadOnlyList<string> _variableFanCatalog = Array.Empty<string>();

    public BarnLayoutPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(255, 253, 248);
        AutoScroll = true;
        _timer = new System.Windows.Forms.Timer { Interval = 120 };
        _timer.Tick += (_, _) =>
        {
            _phase += 0.2f;
            if (_phase > MathF.PI * 2f)
            {
                _phase = 0f;
            }

            Invalidate();
        };
        _timer.Start();
    }

    public void SetSample(EcsSimulationSample? sample)
    {
        _sample = sample;
        Invalidate();
    }

    public void SetCatalog(EnvironmentControlConfiguration configuration)
    {
        _fixedFanCatalog = configuration.FanUnitSettings
            .Select(item => item.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _variableFanCatalog = configuration.Ventilation.TransitionalLevels.SelectMany(level => level.VariableFanUnitList)
            .Concat(configuration.Ventilation.LongitudinalLevels.SelectMany(level => level.VariableFanUnitList))
            .Select(fan => fan.Name ?? fan.ModelName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);

        if (_sample is null || _sample.EquipmentStates.Count == 0)
        {
            using var brush = new SolidBrush(Color.FromArgb(120, 106, 95));
            e.Graphics.DrawString("选择采样点后，可查看该时刻档位下的进风口与风机分区状态。", Font, brush, new PointF(16, 16));
            AutoScrollMinSize = Size.Empty;
            return;
        }

        var zoneData = new[]
        {
            new ZoneLayout("常开区", "定频风机持续运行", ResolveCategoryStates("常开"), false),
            new ZoneLayout("交替区", "按交替槽位轮换运行", ResolveCategoryStates("交替"), false),
            new ZoneLayout("循环区", "按周期剩余 ON 时间参与排程", ResolveCategoryStates("循环"), false),
            new ZoneLayout("变频区", "显示名称与当前频率", ResolveCategoryStates("变频"), true),
            new ZoneLayout("关闭区", "当前档位未使用的定频风机组", ResolveCategoryStates("关闭"), false)
        };

        var contentWidth = Math.Max(280, ClientSize.Width - 40);
        var inletsHeight = 54f;
        var topRowHeight = Math.Max(
            CalculateZoneHeight(zoneData[0].Items.Count, contentWidth / 2f - 18f, false),
            CalculateZoneHeight(zoneData[1].Items.Count, contentWidth / 2f - 18f, false));
        var secondRowHeight = CalculateZoneHeight(zoneData[2].Items.Count, contentWidth - 24f, true);
        var bottomRowHeight = CalculateZoneHeight(zoneData[3].Items.Count, contentWidth - 24f, false);
        var closeHeight = CalculateZoneHeight(zoneData[4].Items.Count, contentWidth - 24f, false);
        var canvasHeight = 16f + 26f + 18f + inletsHeight + 10f + topRowHeight + 10f + secondRowHeight + 10f + bottomRowHeight + 10f + closeHeight + 14f;
        AutoScrollMinSize = new Size(0, (int)Math.Ceiling(canvasHeight + 20f));

        var canvas = new RectangleF(20, 16, contentWidth, Math.Max(220, canvasHeight));
        using var canvasBrush = new SolidBrush(Color.FromArgb(252, 247, 238));
        using var canvasPen = new Pen(Color.FromArgb(188, 175, 159), 1.6f);
        using var canvasPath = DrawingHelpers.CreateRoundedRectangle(canvas, 18f);
        e.Graphics.FillPath(canvasBrush, canvasPath);
        e.Graphics.DrawPath(canvasPen, canvasPath);

        using var titleBrush = new SolidBrush(Color.FromArgb(92, 74, 58));
        using var titleFont = new Font(Font.FontFamily, 10f, FontStyle.Bold);
        using var hintFont = new Font(Font.FontFamily, 8f, FontStyle.Regular);
        var header = $"档位={_sample.Level}  请求={_sample.RequestedLevel}  动作={UiText.TranslateAction(_sample.DynamicLevelAction)}  模式={UiText.TranslateMode(_sample.Mode)}";
        e.Graphics.DrawString(header, titleFont, titleBrush, new PointF(canvas.Left + 14, canvas.Top + 10));
        e.Graphics.DrawString("按当前采样点的控制角色重排风机组，关闭风机由 22 个定频风机全集减去已分配角色自动得出。", hintFont, titleBrush, new PointF(canvas.Left + 14, canvas.Top + 30));

        var inletsArea = new RectangleF(canvas.Left + 12, canvas.Top + 52, canvas.Width - 24, inletsHeight);
        DrawInletSummary(e.Graphics, inletsArea);

        var zonesTop = inletsArea.Bottom + 10;
        var gap = 10f;
        var halfWidth = (canvas.Width - 12 - (gap * 3)) / 2f;

        var left = canvas.Left + 12;
        var right = left + halfWidth + gap;
        var top = zonesTop;
        var middle = top + topRowHeight + gap;
        var bottom = middle + secondRowHeight + gap;

        DrawZone(
            e.Graphics,
            new RectangleF(left, top, halfWidth, topRowHeight),
            zoneData[0]);
        DrawZone(
            e.Graphics,
            new RectangleF(right, top, halfWidth, topRowHeight),
            zoneData[1]);
        DrawZone(
            e.Graphics,
            new RectangleF(left, middle, (halfWidth * 2f) + gap, secondRowHeight),
            zoneData[2]);
        DrawZone(
            e.Graphics,
            new RectangleF(left, bottom, (halfWidth * 2f) + gap, bottomRowHeight),
            zoneData[3]);
        DrawZone(
            e.Graphics,
            new RectangleF(left, bottom + bottomRowHeight + gap, (halfWidth * 2f) + gap, closeHeight),
            zoneData[4]);
    }

    private IReadOnlyList<EcsEquipmentState> ResolveCategoryStates(string category)
    {
        if (_sample is null)
        {
            return Array.Empty<EcsEquipmentState>();
        }

        var fixedStates = _sample.EquipmentStates
            .Where(item => item.Kind is EcsEquipmentKind.SustainFan or EcsEquipmentKind.CirculateFan or EcsEquipmentKind.AlternateFan)
            .ToList();

        if (category == "常开")
        {
            return fixedStates.Where(item => item.Kind == EcsEquipmentKind.SustainFan).OrderBy(item => item.Name).ToList();
        }

        if (category == "循环")
        {
            return fixedStates.Where(item => item.Kind == EcsEquipmentKind.CirculateFan).OrderBy(item => item.Name).ToList();
        }

        if (category == "交替")
        {
            return fixedStates.Where(item => item.Kind == EcsEquipmentKind.AlternateFan).OrderBy(item => item.Name).ToList();
        }

        if (category == "变频")
        {
            return _sample.EquipmentStates.Where(item => item.Kind == EcsEquipmentKind.VariableFan).OrderBy(item => item.Name).ToList();
        }

        if (category == "关闭")
        {
            var activeNames = new HashSet<string>(fixedStates.Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
            return _fixedFanCatalog
                .Where(name => !activeNames.Contains(name))
                .Select((name, index) => new EcsEquipmentState
                {
                    Kind = EcsEquipmentKind.ClosedFan,
                    Name = name,
                    GroupName = "关闭",
                    IsEnabled = true,
                    IsSelected = false,
                    IsActive = false,
                    OutputPercent = 0,
                    Capacity = 0,
                    Detail = "关闭",
                    DisplayOrder = index
                })
                .ToList();
        }

        return Array.Empty<EcsEquipmentState>();
    }

    private void DrawInletSummary(Graphics graphics, RectangleF area)
    {
        using var zoneBrush = new SolidBrush(Color.FromArgb(255, 251, 245));
        using var zonePen = new Pen(Color.FromArgb(218, 208, 193), 1f);
        using var zonePath = DrawingHelpers.CreateRoundedRectangle(area, 14f);
        graphics.FillPath(zoneBrush, zonePath);
        graphics.DrawPath(zonePen, zonePath);

        using var titleBrush = new SolidBrush(Color.FromArgb(92, 74, 58));
        using var titleFont = new Font(Font.FontFamily, 8.8f, FontStyle.Bold);
        using var textFont = new Font(Font.FontFamily, 7.2f, FontStyle.Regular);
        graphics.DrawString("进风口状态", titleFont, titleBrush, new PointF(area.Left + 10, area.Top + 8));

        var inlets = _sample!.EquipmentStates
            .Where(item => item.Kind == EcsEquipmentKind.AirInlet)
            .OrderBy(item => item.DisplayOrder)
            .ToList();

        const float tileWidth = 80f;
        const float tileHeight = 26f;
        const float gap = 6f;
        var tileTop = area.Top + 24f;
        for (var index = 0; index < 8; index++)
        {
            var rect = new RectangleF(area.Left + 10 + (index * (tileWidth + gap)), tileTop, tileWidth, tileHeight);
            DrawInletTile(graphics, rect, index < inlets.Count ? inlets[index] : null, index + 1, textFont);
        }
    }

    private void DrawInletTile(Graphics graphics, RectangleF rect, EcsEquipmentState? item, int index, Font textFont)
    {
        var active = item?.IsActive == true;
        var selected = item?.IsSelected == true;
        var color = Color.FromArgb(50, 134, 168);
        var alpha = active ? (int)(170 + (MathF.Sin(_phase) * 35f)) : selected ? 92 : 52;
        using var fillBrush = new SolidBrush(Color.FromArgb(Math.Clamp(alpha, 32, 220), color));
        using var borderPen = new Pen(selected ? color : Color.FromArgb(191, 182, 170), active ? 1.8f : 1f);
        using var textBrush = new SolidBrush(Color.FromArgb(68, 54, 42));
        using var path = DrawingHelpers.CreateRoundedRectangle(rect, 8f);
        graphics.FillPath(fillBrush, path);
        graphics.DrawPath(borderPen, path);

        var name = item?.Name ?? $"进风口{index:00}";
        var state = item is null ? "空" : active ? "开" : selected ? "待" : "关";
        var value = item is null ? "--" : $"{item.OutputPercent:F0}%";
        graphics.DrawString(name, textFont, textBrush, new RectangleF(rect.Left + 4, rect.Top + 3, rect.Width - 8, 10));
        graphics.DrawString($"{state} {value}", textFont, textBrush, new RectangleF(rect.Left + 4, rect.Top + 13, rect.Width - 8, 10));
    }

    private void DrawZone(Graphics graphics, RectangleF area, ZoneLayout zone)
    {
        using var zoneBrush = new SolidBrush(Color.FromArgb(255, 251, 245));
        using var zonePen = new Pen(Color.FromArgb(218, 208, 193), 1f);
        using var titleBrush = new SolidBrush(Color.FromArgb(92, 74, 58));
        using var titleFont = new Font(Font.FontFamily, 8.8f, FontStyle.Bold);
        using var hintFont = new Font(Font.FontFamily, 7.1f, FontStyle.Regular);
        using var zonePath = DrawingHelpers.CreateRoundedRectangle(area, 14f);
        graphics.FillPath(zoneBrush, zonePath);
        graphics.DrawPath(zonePen, zonePath);

        graphics.DrawString($"{zone.Title}  {zone.Items.Count}", titleFont, titleBrush, new PointF(area.Left + 10, area.Top + 8));
        graphics.DrawString(zone.Hint, hintFont, titleBrush, new PointF(area.Left + 10, area.Top + 24));

        var content = new RectangleF(area.Left + 8, area.Top + 42, area.Width - 16, area.Height - 50);
        DrawEquipmentTiles(graphics, content, zone.Items, zone.Title, zone.VariableZone);
    }

    private void DrawEquipmentTiles(Graphics graphics, RectangleF area, IReadOnlyList<EcsEquipmentState> items, string categoryTitle, bool variableZone)
    {
        if (items.Count == 0)
        {
            using var emptyBrush = new SolidBrush(Color.FromArgb(145, 132, 119));
            using var emptyFont = new Font(Font.FontFamily, 7.2f, FontStyle.Italic);
            graphics.DrawString("当前无设备", emptyFont, emptyBrush, new PointF(area.Left + 4, area.Top + 4));
            return;
        }

        const float tileWidth = 92f;
        const float tileHeight = 44f;
        const float gap = 6f;
        var columns = Math.Max(1, (int)((area.Width + gap) / (tileWidth + gap)));
        for (var index = 0; index < items.Count; index++)
        {
            var row = index / columns;
            var column = index % columns;
            var rect = new RectangleF(area.Left + (column * (tileWidth + gap)), area.Top + (row * (tileHeight + gap)), tileWidth, tileHeight);
            DrawFanTile(graphics, rect, items[index], categoryTitle, variableZone);
        }
    }

    private void DrawFanTile(Graphics graphics, RectangleF rect, EcsEquipmentState item, string categoryTitle, bool variableZone)
    {
        var baseColor = GetCategoryColor(categoryTitle);
        var active = item.IsActive;
        var selected = item.IsSelected;
        var alpha = active ? (int)(165 + (MathF.Sin(_phase) * 40f)) : selected ? 96 : 44;
        using var fillBrush = new SolidBrush(Color.FromArgb(Math.Clamp(alpha, 32, 220), baseColor));
        using var borderPen = new Pen(selected ? baseColor : Color.FromArgb(190, 184, 176), active ? 1.8f : 1f);
        using var textBrush = new SolidBrush(Color.FromArgb(74, 58, 44));
        using var detailBrush = new SolidBrush(Color.FromArgb(116, 100, 85));
        using var nameFont = new Font(Font.FontFamily, 7.1f, FontStyle.Bold);
        using var valueFont = new Font(Font.FontFamily, 7.0f, FontStyle.Bold);
        using var detailFont = new Font(Font.FontFamily, 6.3f, FontStyle.Regular);
        using var path = DrawingHelpers.CreateRoundedRectangle(rect, 10f);
        graphics.FillPath(fillBrush, path);
        graphics.DrawPath(borderPen, path);

        var value = variableZone ? $"{item.OutputPercent:F0} Hz" : $"{item.OutputPercent:F0}%";
        var state = variableZone
            ? (item.OutputPercent > 0 ? "运行" : "待机")
            : active ? "运行" : selected ? "待命" : "关闭";
        if (categoryTitle == "关闭区")
        {
            state = "关闭";
            value = "0%";
        }

        graphics.DrawString(item.Name, nameFont, textBrush, new RectangleF(rect.Left + 5, rect.Top + 4, rect.Width - 10, 11));
        graphics.DrawString($"{state}  {value}", valueFont, textBrush, new RectangleF(rect.Left + 5, rect.Top + 18, rect.Width - 10, 11));
        graphics.DrawString(TrimDetail(item.Detail, variableZone), detailFont, detailBrush, new RectangleF(rect.Left + 5, rect.Top + 30, rect.Width - 10, 10));
    }

    private static string TrimDetail(string detail, bool variableZone)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return variableZone ? "频率跟随风量" : "按当前档位输出";
        }

        return detail.Length <= 14 ? detail : $"{detail[..14]}...";
    }

    private static float CalculateZoneHeight(int itemCount, float zoneWidth, bool variableZone)
    {
        const float tileWidth = 92f;
        const float tileHeight = 44f;
        const float gap = 6f;
        const float headerHeight = 50f;
        const float paddingBottom = 8f;

        var columns = Math.Max(1, (int)(((zoneWidth - 16f) + gap) / (tileWidth + gap)));
        var rows = Math.Max(1, (int)Math.Ceiling(itemCount / (double)columns));
        var bodyHeight = (rows * tileHeight) + ((rows - 1) * gap);
        var minHeight = variableZone ? 100f : 118f;
        return Math.Max(minHeight, headerHeight + bodyHeight + paddingBottom);
    }

    private static Color GetCategoryColor(string category) => category switch
    {
        "常开区" or "常开" => Color.FromArgb(59, 127, 87),
        "循环区" or "循环" => Color.FromArgb(188, 126, 33),
        "交替区" or "交替" => Color.FromArgb(145, 81, 168),
        "关闭区" or "关闭" => Color.FromArgb(148, 149, 151),
        "变频区" or "变频" => Color.FromArgb(204, 92, 53),
        _ => Color.FromArgb(50, 134, 168)
    };

    private sealed record ZoneLayout(string Title, string Hint, IReadOnlyList<EcsEquipmentState> Items, bool VariableZone);
}

internal static class DrawingHelpers
{
    public static GraphicsPath CreateRoundedRectangle(RectangleF rect, float radius)
    {
        var safeRadius = Math.Max(0f, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f));
        var diameter = safeRadius * 2f;
        var path = new GraphicsPath();
        if (diameter <= 0.1f)
        {
            path.AddRectangle(rect);
            path.CloseFigure();
            return path;
        }

        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
