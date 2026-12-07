using System;
using System.Windows.Input;

namespace LibProsperoPkg.Remake.Gui.ViewModels;

internal sealed class RelayCommand : ICommand
{
	private readonly Action<object?> execute;

	private readonly Predicate<object?>? canExecute;

	public event EventHandler? CanExecuteChanged;

	public RelayCommand(Action execute, Func<bool>? canExecute = null)
		: this(delegate
		{
			execute();
		}, (canExecute == null) ? null : ((Predicate<object?>)((object? _) => canExecute())))
	{
	}

	public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
	{
		this.execute = execute;
		this.canExecute = canExecute;
	}

	public bool CanExecute(object? parameter)
	{
		return canExecute?.Invoke(parameter) ?? true;
	}

	public void Execute(object? parameter)
	{
		execute(parameter);
	}

	public void RaiseCanExecuteChanged()
	{
		this.CanExecuteChanged?.Invoke(this, EventArgs.Empty);
	}
}
