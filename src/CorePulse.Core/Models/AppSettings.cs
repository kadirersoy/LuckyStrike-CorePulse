namespace CorePulse.Core.Models;

public class SensorConfigEntry
{
    public string SensorId { get; set; } = string.Empty;
    public string CustomName { get; set; } = string.Empty;
    public WidgetType WidgetType { get; set; } = WidgetType.KeyValue;
    public bool IsSelected { get; set; }
    public float? WarningThreshold { get; set; }
    public float? CriticalThreshold { get; set; }
    public bool IsAudioAlertEnabled { get; set; }
    public int SortOrder { get; set; }
}

public class GameHudRule
{
    public string ProcessName { get; set; } = string.Empty;
    public string DashboardId { get; set; } = string.Empty;
    public int BoostPollingMs { get; set; } = 500;
    public bool Enabled { get; set; } = true;
}

public class CardLayoutSetting
{
    public string CardId { get; set; } = string.Empty;
    public bool IsHidden { get; set; }
    public int SpanMode { get; set; } = 1; // 1 = Auto, 2 = 2x, 3 = 3x
    public int SortOrder { get; set; }
    public float CriticalThreshold { get; set; } = 85f;
    public bool AudioAlertEnabled { get; set; }
}

public class CustomHudConfig
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Icon { get; set; } = "🎯";
    public string Style { get; set; } = "dials"; // dials | bars | compact
    public string Position { get; set; } = "top-right";
    public double Opacity { get; set; } = 1.0;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public List<string> SensorKeys { get; set; } = new();
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsMaximized { get; set; }
}

public class AppSettings
{
    public bool IsFirstRun { get; set; } = true;
    public int PollingIntervalMs { get; set; } = 1000;
    public int HistoryRetentionMinutes { get; set; } = 5;
    public double UiZoomFactor { get; set; } = 1.0;
    public bool MasterAudioAlertEnabled { get; set; } = true;
    public int AudioAlertCooldownSeconds { get; set; } = 15;
    public bool AutoStandbyCleanEnabled { get; set; } = false;
    public int AutoStandbyFreeThresholdPercent { get; set; } = 5;
    public bool StartWithWindows { get; set; } = true;
    public bool BackgroundTelemetryEnabled { get; set; } = false;
    public string Language { get; set; } = "tr";
    public string TrayIconMode { get; set; } = "logo";
    public WindowPlacement? MainWindowPlacement { get; set; }
    public List<GameHudRule> GameHudRules { get; set; } = new();
    public List<SensorConfigEntry> SensorConfigs { get; set; } = new();
    public Dictionary<string, CardLayoutSetting> CardSettings { get; set; } = new();
    public List<CustomHudConfig> CustomHuds { get; set; } = new();
}
