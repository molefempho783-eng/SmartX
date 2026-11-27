// Landing page code-behind with Shell navigation (Microsoft Docs, 2026).

namespace SmartX.Maui.Pages;

public partial class LandingPage : ContentPage
{
    public LandingPage()
    {
        InitializeComponent();
    }

    // Navigate to sensor registration page (IIE, 2026).
    private async void OnSensorIngestionTapped(object sender, TappedEventArgs e)
    {
        await Shell.Current.GoToAsync("//SensorRegistrationPage");
    }

    // Button variant of the same navigation (Clicked passes EventArgs, the
    // TapGestureRecognizer passes TappedEventArgs, so they need separate
    // handlers) (Microsoft Docs, 2026).
    private async void OnRegisterNavClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//SensorRegistrationPage");
    }

    // Navigate to the live telemetry dashboard (IIE, 2026).
    private async void OnDashboardTapped(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//TelemetryDashboardPage");
    }

    // Part 2: Real-Time Command Stream - tap on the pillar card (IIE, 2026).
    private async void OnCommandStreamTapped(object sender, TappedEventArgs e)
    {
        await Shell.Current.GoToAsync("//CommandStreamPage");
    }

    // Button variant of the same navigation (Microsoft Docs, 2026).
    private async void OnCommandStreamClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//CommandStreamPage");
    }

    // Final PoE pillar - shows the placeholder page (IIE, 2026).
    // Part 3: Network Topology - tap on the pillar card (IIE, 2026).
    private async void OnTopologyTapped(object sender, TappedEventArgs e)
    {
        await Shell.Current.GoToAsync("//NetworkTopologyPage");
    }

    // Button variant of the same navigation (Microsoft Docs, 2026).
    private async void OnTopologyClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//NetworkTopologyPage");
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. .NET MAUI Shell navigation. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/shell/navigation> [Accessed 12 September 2026].
*/