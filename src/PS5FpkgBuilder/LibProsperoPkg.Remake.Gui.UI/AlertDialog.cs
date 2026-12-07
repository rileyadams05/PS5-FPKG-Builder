using System.Windows;

namespace LibProsperoPkg.Remake.Gui.UI;

public partial class AlertDialog : Window
{
	public string DialogTitle { get; }

	public string DialogMessage { get; }

	public AlertDialog(string title, string message)
	{
		DialogTitle = title;
		DialogMessage = message;
		InitializeComponent();
		DataContext = this;
		BtnOk.Click += delegate
		{
			Close();
		};
	}
}
