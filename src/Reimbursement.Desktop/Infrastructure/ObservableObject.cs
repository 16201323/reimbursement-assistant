using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Reimbursement.Desktop.Infrastructure;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; Notify(name); return true;
    }
}

public sealed class RelayCommand(Action<object?> execute, Predicate<object?>? enabled = null) : ICommand
{
    public bool CanExecute(object? parameter) => enabled?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) { if (CanExecute(parameter)) execute(parameter); }
    public event EventHandler? CanExecuteChanged { add => CommandManager.RequerySuggested += value; remove => CommandManager.RequerySuggested -= value; }
    // 显式通知 WPF 重新评估可执行状态：集合变化或识别完成后刷新按钮可用态。
    public void NotifyCanExecuteChanged() => CommandManager.InvalidateRequerySuggested();
}
