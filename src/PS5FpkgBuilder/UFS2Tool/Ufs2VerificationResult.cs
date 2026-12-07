namespace UFS2Tool;

public sealed record Ufs2VerificationResult(string ImagePath, long ImageSize, string Format, string VolumeName, int BlockSize, int FragmentSize, int FileCount, int DirectoryCount, long LogicalFileBytes, string ManifestSha256, int FsckErrors, int FsckWarnings);
