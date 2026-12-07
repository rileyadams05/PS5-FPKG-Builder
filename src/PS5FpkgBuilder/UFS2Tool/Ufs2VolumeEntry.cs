namespace UFS2Tool;

public sealed record Ufs2VolumeEntry(string Path, string Name, uint InodeNumber, bool IsDirectory, bool IsSymlink, long Size, ushort Mode, uint Uid, uint Gid, long ModifiedTime);
