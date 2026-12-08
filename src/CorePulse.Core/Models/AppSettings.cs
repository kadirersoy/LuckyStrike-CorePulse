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

public class AppSettings
{
    public bool IsFirstRun { get; set; } = true;
    public int PollingIntervalMs { get; set; } = 1000;
    public bool MasterAudioAlertEnabled { get; set; } = true;
    public int AudioAlertCooldownSeconds { get; set; } = 15;
    public bool AutoStandbyCleanEnabled { get; set; } = false;
    public int AutoStandbyFreeThresholdPercent { get; set; } = 5;
    public bool StartWithWindows { get; set; } = true;
    public bool BackgroundTelemetryEnabled { get; set; } = false;
    public string Language { get; set; } = "tr";
    public string TrayIconMode { get; set; } = "logo";
    public List<GameHudRule> GameHudRules { get; set; } = new();
    public List<SensorConfigEntry> SensorConfigs { get; set; } = new();
}
