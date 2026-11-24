using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.ViewModels.Infrastructure;

/// <summary>A transient, non-modal message shown at the bottom of the window.</summary>
public sealed partial class ToastViewModel : ObservableObject
{
    private readonly NotificationCenter _owner;

    internal ToastViewModel(NotificationCenter owner, string message, MessageKind kind, string? actionText, Action? action)
    {
        _owner = owner;
        Message = message;
        Kind = kind;
        ActionText = actionText;
        Action = action;
    }

    public string Message { get; }
    public MessageKind Kind { get; }
    public string? ActionText { get; }
    public bool HasAction => ActionText is not null;
    internal Action? Action { get; }
    internal IUiTimer? Timer { get; set; }

    [RelayCommand]
    private void RunAction()
    {
        Action?.Invoke();
        _owner.Dismiss(this);
    }

    [RelayCommand]
    private void Dismiss() => _owner.Dismiss(this);
}

/// <summary>Queue of toasts. At most three are visible; each disappears after a few seconds.</summary>
public sealed class NotificationCenter(ITimerFactory timers)
{
    public ObservableCollection<ToastViewModel> Items { get; } = [];

    public ToastViewModel Show(string message, MessageKind kind = MessageKind.Info, string? actionText = null, Action? action = null)
    {
        var toast = new ToastViewModel(this, message, kind, actionText, action);
        Items.Add(toast);
        while (Items.Count > 3) Dismiss(Items[0]);
        var seconds = kind == MessageKind.Error ? 7 : action is null ? 3.5 : 6;
        toast.Timer = timers.Create(TimeSpan.FromSeconds(seconds), () => Dismiss(toast), repeat: false);
        toast.Timer.Start();
        return toast;
    }

    public void Dismiss(ToastViewModel toast)
    {
        toast.Timer?.Dispose();
        toast.Timer = null;
        Items.Remove(toast);
    }
}
