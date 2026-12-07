using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LibProsperoPkg.Remake.Gui.Services;
using LibProsperoPkg.Remake.Gui.ViewModels;

namespace LibProsperoPkg.Remake.Gui.UI;

public partial class MainWindow : Window
{
	private readonly MainViewModel viewModel;

	private bool shouldAutoScrollLog = true;

	public MainWindow()
	{
		InitializeComponent();
		viewModel = new MainViewModel();
		DataContext = viewModel;
		PasscodeBox.Password = viewModel.Passcode;
		Loaded += MainWindow_Loaded;
	}

	private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
	{
		Loaded -= MainWindow_Loaded;
		AttachLogScrollViewer();
		UpdateInfo? updateInfo = await new GitHubUpdateService().CheckAsync();
		if (updateInfo != null)
		{
			UpdateDialog updateDialog = new UpdateDialog(updateInfo, viewModel.CurrentLanguageCode);
			updateDialog.Owner = this;
			updateDialog.ShowDialog();
		}
	}

	private void PasscodeBox_PasswordChanged(object sender, RoutedEventArgs e)
	{
		if (sender is PasswordBox passwordBox)
		{
			viewModel.Passcode = passwordBox.Password;
		}
	}

	private async void SourceTextBox_LostFocus(object sender, RoutedEventArgs e)
	{
		await viewModel.RefreshSourceContextAsync();
	}

	private void PlayGoChunks_LostFocus(object sender, RoutedEventArgs e)
	{
		viewModel.RefreshPlayGo();
	}

	private void PackageTextBox_LostFocus(object sender, RoutedEventArgs e)
	{
		viewModel.ReadPackageContext();
	}

	private void LogTextBox_TextChanged(object sender, TextChangedEventArgs e)
	{
		if (sender is not TextBox textBox || !shouldAutoScrollLog)
		{
			return;
		}
		Dispatcher.BeginInvoke((Action)delegate
		{
			if (shouldAutoScrollLog)
			{
				textBox.ScrollToEnd();
			}
		}, DispatcherPriority.Background);
	}

	private void AttachLogScrollViewer()
	{
		LogTextBox.ApplyTemplate();
		ScrollViewer? scrollViewer = FindVisualChild<ScrollViewer>(LogTextBox);
		if (scrollViewer != null)
		{
			scrollViewer.ScrollChanged += LogScrollViewer_ScrollChanged;
		}
	}

	private void LogScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
	{
		if (sender is ScrollViewer scrollViewer && (!(e.ExtentHeightChange > 0.0) || !(Math.Abs(e.VerticalChange) < 0.01) || !shouldAutoScrollLog))
		{
			double num = Math.Max(0.0, scrollViewer.ExtentHeight - scrollViewer.ViewportHeight);
			shouldAutoScrollLog = scrollViewer.VerticalOffset >= num - 2.0;
		}
	}

	private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			DependencyObject child = VisualTreeHelper.GetChild(parent, i);
			if (child is T result)
			{
				return result;
			}
			T? val = FindVisualChild<T>(child);
			if (val != null)
			{
				return val;
			}
		}
		return null;
	}
}
