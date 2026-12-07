namespace UFS2Tool;

public static class Ufs2Constants
{
	public const int Ufs1Magic = 72020;

	public const int Ufs2Magic = 424935705;

	public const int CgMagic = 590421;

	public const int SuperblockOffset = 65536;

	public const int SuperblockSize = 8192;

	public const int MaxMntLen = 468;

	public const int MaxVolLen = 32;

	public const int NocsptrsSize = 28;

	public const int FsIdSize = 2;

	public const int DefaultBlockSize = 32768;

	public const int DefaultFragSize = 4096;

	public const int DefaultSectorSize = 512;

	public const int MaxBSize = 65536;

	public const int MaxContig = 16;

	public const int DefaultAvgFileSize = 16384;

	public const int DefaultAvgFilesPerDir = 64;

	public const int DefaultMinFreePercent = 8;

	public const int DefaultInodesPerGroup = 2048;

	public const int Ufs1InodeSize = 128;

	public const int Ufs2InodeSize = 256;

	public const int RootInode = 2;

	public const int DirBlockSize = 512;

	public const int DirectoryEntryHeaderSize = 8;

	public const int DirectoryEntryAlignment = 4;

	public const int MaxNameLen = 255;

	public const byte DtUnknown = 0;

	public const byte DtFifo = 1;

	public const byte DtChr = 2;

	public const byte DtDir = 4;

	public const byte DtBlk = 6;

	public const byte DtReg = 8;

	public const byte DtLnk = 10;

	public const byte DtSock = 12;

	public const byte DtWht = 14;

	public const ushort IfDir = 16384;

	public const ushort IfReg = 32768;

	public const ushort IfLnk = 40960;

	public const ushort PermDir = 365;

	public const ushort PermFile = 365;

	public const int NDirect = 12;

	public const int NIndirect = 3;

	public const int Fs44InodeFmt = 2;

	public const int FsDynamicPostblFmt = -1;

	public const int FsUnclean = 1;

	public const int FsDosoftdep = 2;

	public const int FsNeedsfsck = 4;

	public const int FsSuj = 8;

	public const int FsAcls = 16;

	public const int FsMultilabel = 32;

	public const int FsGjournal = 64;

	public const int FsFlagsUpdated = 128;

	public const int FsNfs4Acls = 256;

	public const int FsMetaCkHash = 512;

	public const int FsTrim = 1024;

	public const int FsOptTime = 0;

	public const int FsOptSpace = 1;

	public const int CgHeaderBaseSize = 168;

	public const int CsumStructSize = 16;
}
