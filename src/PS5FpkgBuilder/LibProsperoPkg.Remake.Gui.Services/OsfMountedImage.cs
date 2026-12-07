using System;
using System.Threading.Tasks;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class OsfMountedImage : IDisposable, IAsyncDisposable
{
	private readonly string executablePath;

	private readonly string mountPoint;

	private readonly IProgress<string> progress;

	private bool disposed;

	public string RootPath { get; }

	public OsfMountedImage(string executablePath, string mountPoint, string rootPath, IProgress<string> progress)
	{
		this.executablePath = executablePath;
		this.mountPoint = mountPoint;
		RootPath = rootPath;
		this.progress = progress;
	}

	public void Dispose()
	{
		if (!disposed)
		{
			disposed = true;
			OsfMountService.TryDismountAsync(executablePath, mountPoint, progress).GetAwaiter().GetResult();
		}
	}

	public async ValueTask DisposeAsync()
	{
		if (!disposed)
		{
			disposed = true;
			await OsfMountService.TryDismountAsync(executablePath, mountPoint, progress);
		}
	}
}
