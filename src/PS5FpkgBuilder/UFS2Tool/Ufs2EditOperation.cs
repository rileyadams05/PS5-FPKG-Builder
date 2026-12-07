namespace UFS2Tool;

public sealed record Ufs2EditOperation(Ufs2EditKind Kind, string ImagePath, string? SourcePath = null)
{
	public static Ufs2EditOperation Replace(string imagePath, string sourcePath)
	{
		return new Ufs2EditOperation(Ufs2EditKind.ReplaceFile, imagePath, sourcePath);
	}

	public static Ufs2EditOperation AddFile(string imagePath, string sourcePath)
	{
		return new Ufs2EditOperation(Ufs2EditKind.AddFile, imagePath, sourcePath);
	}

	public static Ufs2EditOperation AddDirectory(string imagePath)
	{
		return new Ufs2EditOperation(Ufs2EditKind.AddDirectory, imagePath);
	}

	public static Ufs2EditOperation AddDirectoryTree(string imagePath, string sourcePath)
	{
		return new Ufs2EditOperation(Ufs2EditKind.AddDirectoryTree, imagePath, sourcePath);
	}

	public static Ufs2EditOperation Delete(string imagePath)
	{
		return new Ufs2EditOperation(Ufs2EditKind.Delete, imagePath);
	}
}
