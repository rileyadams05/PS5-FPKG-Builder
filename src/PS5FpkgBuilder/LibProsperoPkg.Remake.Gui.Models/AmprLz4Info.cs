using System.Collections.Generic;

namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record AmprLz4Info(bool Detected, string IndexPath, int PackedFileCount, long LogicalBytes, int ChunkCount, int Lz4ChunkCount, int RawChunkCount, int VolumeCount, long VolumeBytes, string BuildId, bool RuntimeProfileExists, bool CrcSidecarExists, bool EmulatorIndexExists, bool RuntimeLibraryExists, IReadOnlyList<string> MissingVolumes, IReadOnlyList<string> Warnings, string? Error)
{
	public bool HasWarnings => Warnings.Count > 0;

	public bool IsComplete
	{
		get
		{
			if (Detected && string.IsNullOrWhiteSpace(Error))
			{
				return MissingVolumes.Count == 0;
			}
			return false;
		}
	}
}
