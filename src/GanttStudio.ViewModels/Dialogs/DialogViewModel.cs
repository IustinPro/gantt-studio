using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GanttStudio.ViewModels.Dialogs;

/// <summary>Base class for modal dialogs: validation plus a close request the window listens to.</summary>
public abstract partial class DialogViewModel : ObservableObject
{
    public abstract string Title { get; }
    public virtual string AcceptText => "OK";

    [ObservableProperty]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    /// <summary>Raised with true (accepted) or false (cancelled).</summary>
    public event EventHandler<bool>? CloseRequested;

    /// <summary>Returns an error message, or null when the input is valid.</summary>
    protected virtual string? Validate() => null;

    /// <summary>Applies the dialog's result. Returning false keeps the dialog open.</summary>
    protected virtual bool OnAccept() => true;

    public bool Accepted { get; private set; }

    [RelayCommand]
    public void Accept()
    {
        Error = Validate();
        if (Error is not null) return;
        try
        {
            if (!OnAccept()) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Data.ProjectFileException)
        {
            Error = ex.Message;
            return;
        }
        Accepted = true;
        CloseRequested?.Invoke(this, true);
    }

    [RelayCommand]
    public void Cancel() => CloseRequested?.Invoke(this, false);
}
