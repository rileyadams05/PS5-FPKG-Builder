using System;
using System.IO;
using System.Linq;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class PlayGoStatusService
{
	private static readonly string[] ExpectedFiles = new string[3] { "playgo-chunk.dat", "playgo-hash-table.dat", "playgo-ficm.dat" };

	public PlayGoStatus Read(string sourceFolder)
	{
		string sceSys = Path.Combine(sourceFolder, "sce_sys");
		string[] array = ExpectedFiles.Where((string name) => File.Exists(Path.Combine(sceSys, name))).ToArray();
		string[] missing = ExpectedFiles.Except<string>(array, StringComparer.OrdinalIgnoreCase).ToArray();
		return new PlayGoStatus(array.Length switch
		{
			0 => PlayGoStatusKind.Automatic, 
			3 => PlayGoStatusKind.Prepared, 
			_ => PlayGoStatusKind.Partial, 
		}, array, missing);
	}
}
