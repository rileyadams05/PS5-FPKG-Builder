namespace LibProsperoPkg.Remake.Gui.ViewModels;

internal sealed record ComboOption<T>(string Text, T Value)
{
	public override string ToString()
	{
		return Text;
	}
}
