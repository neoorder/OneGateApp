global using Toast = CommunityToolkit.Maui.Alerts.TestToast;

namespace NeoOrder.OneGate.Pages
{
    public partial class SecurityCenterPage
    {
        public Switch PrivacySwitch { get; } = new();

        void InitializeComponent()
        {
            PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IsPrivacyModeEnabled))
                    PrivacySwitch.IsToggled = IsPrivacyModeEnabled;
            };
            PrivacySwitch.Toggled += OnPrivacyModeToggled;
        }

        public Task RefreshForTestAsync() => RefreshAsync();
    }
}

namespace NeoOrder.OneGate.Services
{
    public class WalletAuthorizationService
    {
        public Task<bool> IsBiometricEnabledAsync() => Task.FromResult(false);
    }

    static class DataProtectionService
    {
        public static Task<bool> CheckAvailabilityAsync() => Task.FromResult(false);
    }

    static class SharedOptions
    {
        public static System.Text.Json.JsonSerializerOptions JsonSerializerOptions => System.Text.Json.JsonSerializerOptions.Web;
        public static Uri RpcServerUri => new("https://example.invalid");
    }
}

namespace NeoOrder.OneGate.Services.RPC
{
    public class RpcClient
    {
        public TaskCompletionSource<uint> Height { get; } = new();
        public Task<uint> GetBlockCount() => Height.Task;
    }
}

namespace CommunityToolkit.Maui.Alerts
{
    static class TestToast
    {
        public static Task Show(string text) => Task.CompletedTask;
    }
}

namespace NeoOrder.OneGate.Controls { }
