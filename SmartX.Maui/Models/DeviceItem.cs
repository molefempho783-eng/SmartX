using CommunityToolkit.Mvvm.ComponentModel;

namespace SmartX.Maui.Models;

/// One row in the Command Stream device list. The page keeps these objects
/// and updates them in place on every poll (looked up by MAC in a
/// Dictionary), so the list does not flicker or lose its scroll position
/// (CommunityToolkit, 2024; IIE, 2026).
public partial class DeviceItem : ObservableObject
{
    [ObservableProperty]
    private string mac = string.Empty;

    [ObservableProperty]
    private string location = string.Empty;

    [ObservableProperty]
    private string category = string.Empty;

    [ObservableProperty]
    private string readingSummary = string.Empty;

    [ObservableProperty]
    private string alertReason = string.Empty;

    [ObservableProperty]
    private string lastSeenText = string.Empty;

    [ObservableProperty]
    private bool hasOverride;

    // Normal | Warning | Critical | Offline
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(StatusColor))]
    [NotifyPropertyChangedFor(nameof(StatusBackground))]
    private string status = "Normal";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardBackground))]
    [NotifyPropertyChangedFor(nameof(CardBorder))]
    private bool isSelected;

    public string StatusText => Status switch
    {
        "Critical" => "CRITICAL",
        "Warning" => "WARNING",
        "Offline" => "OFFLINE",
        _ => "OK"
    };

    public Color StatusColor => Status switch
    {
        "Critical" => Color.FromArgb("#991b1b"),
        "Warning" => Color.FromArgb("#92400e"),
        "Offline" => Color.FromArgb("#616161"),
        _ => Color.FromArgb("#2e7d32")
    };

    public Color StatusBackground => Status switch
    {
        "Critical" => Color.FromArgb("#F8CECC"),
        "Warning" => Color.FromArgb("#FFF2CC"),
        "Offline" => Color.FromArgb("#e0e0e0"),
        _ => Color.FromArgb("#D5E8D4")
    };

    public Color CardBackground => IsSelected ? Color.FromArgb("#E8F0FA") : Colors.White;
    public Color CardBorder => IsSelected ? Color.FromArgb("#1F4E79") : Colors.Transparent;

    public void Update(DeviceSnapshot s)
    {
        Mac = s.Mac;
        Location = s.Location;
        Category = s.Category;
        ReadingSummary = string.Join("   ", s.LatestReadings.Select(r => FormatReading(r.Key, r.Value)));
        Status = !s.IsOnline ? "Offline" : s.Severity;
        AlertReason = s.AlertReason ?? string.Empty;
        HasOverride = s.Overrides.Count > 0;
        LastSeenText = s.LastSeen is DateTime seen ? $"seen {seen.ToLocalTime():HH:mm:ss}" : "never seen";
    }

    public static string FormatReading(string type, double value) => type switch
    {
        "Moisture" => $"{value:0.#}% moisture",
        "Wattage" => $"{value:0} W",
        "Valve" => value != 0 ? "valve open" : "valve closed",
        "Relay" => value != 0 ? "relay on" : "relay off",
        _ => $"{type} {value:0.##}"
    };
}

/* Reference List
CommunityToolkit, 2024. ObservableProperty attribute. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/communitytoolkit/mvvm/generators/observableproperty> [Accessed 19 October 2026].

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
