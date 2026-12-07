using System.Collections.Generic;

namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record PlayGoStatus(PlayGoStatusKind Kind, IReadOnlyList<string> Found, IReadOnlyList<string> Missing)
{
	public string Message(int chunkCount)
	{
		return Kind switch
		{
			PlayGoStatusKind.Prepared => "PlayGo preparado encontrado; o layout existente será preservado.", 
			PlayGoStatusKind.Partial => "PlayGo parcial; faltando: " + string.Join(", ", Missing), 
			_ => $"PlayGo automático: 1 cenário / {chunkCount} chunk(s).", 
		};
	}
}
