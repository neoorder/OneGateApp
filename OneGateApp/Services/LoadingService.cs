using CommunityToolkit.Maui.Alerts;
using NeoOrder.OneGate.Controls;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace NeoOrder.OneGate.Services;

public partial class LoadingService(params Func<Task>[] loadActions) : ICommand, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? CanExecuteChanged;
    public event EventHandler? Loaded;

    public bool IsLoading { get; private set { field = value; OnPropertyChanged(); } }
    public bool IsReloading { get; private set { field = value; OnPropertyChanged(); } }
    public bool HasError { get; private set { field = value; OnPropertyChanged(); } }
    internal bool ShowErrorToast { get; init; } = true;
    internal bool RefreshPending { get; private set; }

    // Page invalidations must survive an in-flight load. Repeated taps still use BeginLoad.
    internal void RequestRefresh()
    {
        if (IsLoading) RefreshPending = true;
        else BeginLoad();
    }

    void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public async void BeginLoad(bool reload = false)
    {
        if (IsLoading) return;
        IsLoading = true;
        if (reload) IsReloading = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            do
            {
                RefreshPending = false;
                HasError = false;
                try
                {
                    await Task.WhenAll(loadActions.Select(p => p()));
                    if (!RefreshPending) Loaded?.Invoke(this, EventArgs.Empty);
                }
                catch (Exception ex)
                {
                    HasError = true;
                    if (ShowErrorToast) await Toast.Show(ex.Message);
                }
            } while (RefreshPending);
        }
        finally
        {
            IsLoading = false;
            if (reload) IsReloading = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    bool ICommand.CanExecute(object? parameter)
    {
        return !IsLoading;
    }

    void ICommand.Execute(object? parameter)
    {
        BeginLoad(true);
    }
}
