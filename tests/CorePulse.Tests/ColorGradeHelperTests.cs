using CorePulse.App.UI;
using CorePulse.Core.Models;
using Xunit;

namespace CorePulse.Tests;

public class ColorGradeHelperTests
{
    private static SensorWebValue Val(string v, float pct = 0) => new() { Value = v, Percent = pct };

    [Theory]
    [InlineData("volt_12v", "12.02", "Emerald")]
    [InlineData("volt_12v", "11.60", "Cyan")]
    [InlineData("volt_12v", "11.42", "Amber")]
    [InlineData("volt_12v", "11.20", "Rose")]
    [InlineData("volt_5v", "5.04", "Emerald")]
    [InlineData("volt_5v", "4.82", "Cyan")]
    [InlineData("volt_5v", "4.76", "Amber")]
    [InlineData("volt_5v", "5.35", "Rose")]
    [InlineData("volt_33v", "3.31", "Emerald")]
    [InlineData("volt_33v", "3.18", "Cyan")]
    [InlineData("volt_33v", "3.14", "Amber")]
    [InlineData("volt_33v", "3.05", "Rose")]
    public void AtxVoltageRails_GradeWithinTolerances(string key, string voltage, string expectedName)
    {
        var brush = ColorGradeHelper.GetBrushForSensor(key, Val(voltage));
        Assert.Same(ExpectedBrush(expectedName), brush);
    }

    [Theory]
    [InlineData("volt_vcore", "1.18", "Emerald")]
    [InlineData("volt_vcore", "1.34", "Cyan")]
    [InlineData("volt_vcore", "1.44", "Amber")]
    [InlineData("volt_vcore", "1.52", "Rose")]
    [InlineData("volt_soc", "1.21", "Emerald")]
    [InlineData("volt_soc", "1.26", "Cyan")]
    [InlineData("volt_soc", "1.35", "Rose")]
    [InlineData("volt_dram", "1.40", "Emerald")]
    [InlineData("volt_dram", "1.45", "Cyan")]
    [InlineData("volt_dram", "1.60", "Rose")]
    public void CoreSocDramVoltages_UseModernSafeThresholds(string key, string voltage, string expectedName)
    {
        var brush = ColorGradeHelper.GetBrushForSensor(key, Val(voltage));
        Assert.Same(ExpectedBrush(expectedName), brush);
    }

    [Theory]
    [InlineData("nvme1_health", "100", 100, "Emerald")]
    [InlineData("nvme2_health", "97", 97, "Emerald")]
    [InlineData("nvme3_health", "94", 94, "Emerald")]
    [InlineData("nvme1_health", "72", 72, "Cyan")]
    [InlineData("nvme1_health", "48", 48, "Amber")]
    [InlineData("nvme1_health", "20", 20, "Rose")]
    [InlineData("ram_free", "45.0", 70, "Emerald")]
    [InlineData("ram_free", "4.0", 6, "Rose")]
    [InlineData("wifi_signal", "%85", 85, "Emerald")]
    [InlineData("wifi_signal", "%35", 35, "Amber")]
    public void InvertedMetrics_GradeHighAsHealthyAndLowAsWarning(string key, string val, float pct, string expectedName)
    {
        var brush = ColorGradeHelper.GetBrushForSensor(key, Val(val, pct));
        Assert.Same(ExpectedBrush(expectedName), brush);
    }

    [Theory]
    [InlineData("cpu_clock", "5225", 100)]
    [InlineData("gpu_clock", "2850", 98)]
    [InlineData("ram_freq", "6000", 100)]
    [InlineData("eth_speed", "1 Gbps", 100)]
    [InlineData("wifi_speed", "2.4 Gbps", 100)]
    public void InformationalSpeedMetrics_NeverTurnRose(string key, string val, float pct)
    {
        var brush = ColorGradeHelper.GetBrushForSensor(key, Val(val, pct));
        Assert.NotSame(ColorGradeHelper.RoseBrush, brush);
        Assert.Same(ColorGradeHelper.CyanBrush, brush);
    }

    [Theory]
    [InlineData("Kapalı")]
    [InlineData("Off")]
    [InlineData("Bağlı Değil")]
    [InlineData("Disconnected")]
    [InlineData("—")]
    public void UnavailableOrOff_ReturnsMutedBrush(string val)
    {
        var brush = ColorGradeHelper.GetBrushForSensor("wifi_signal", Val(val, 0));
        Assert.Same(ColorGradeHelper.MutedBrush, brush);
    }

    [Theory]
    [InlineData("cpu_temp", "50", "Emerald")]
    [InlineData("cpu_temp", "70", "Cyan")]
    [InlineData("cpu_temp", "82", "Amber")]
    [InlineData("cpu_temp", "91", "Rose")]
    [InlineData("gpu_hotspot", "65", "Emerald")]
    [InlineData("gpu_hotspot", "90", "Amber")]
    [InlineData("ram_temp", "38", "Emerald")]
    [InlineData("nvme1_temp", "45", "Emerald")]
    public void ComponentThermals_UseComponentSpecificThresholds(string key, string val, string expectedName)
    {
        var brush = ColorGradeHelper.GetBrushForSensor(key, Val(val));
        Assert.Same(ExpectedBrush(expectedName), brush);
    }

    private static object ExpectedBrush(string name) => name switch
    {
        "Emerald" => ColorGradeHelper.EmeraldBrush,
        "Cyan" => ColorGradeHelper.CyanBrush,
        "Amber" => ColorGradeHelper.AmberBrush,
        "Rose" => ColorGradeHelper.RoseBrush,
        _ => ColorGradeHelper.MutedBrush
    };
}
