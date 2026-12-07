namespace UFS2Tool;

public sealed record Ufs2Progress(string Stage, long Completed, long Total, string Unit = "bytes")
{
	public long BytesProcessed => Completed;

	public long TotalBytes => Total;
}
