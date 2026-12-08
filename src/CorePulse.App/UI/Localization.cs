namespace CorePulse.App.UI;

public static class Loc
{
    public static string CurrentLang { get; set; } = "tr";
    public static bool IsEn => string.Equals(CurrentLang, "en", StringComparison.OrdinalIgnoreCase);

    public static string T(string tr, string en) => IsEn ? en : tr;
}
