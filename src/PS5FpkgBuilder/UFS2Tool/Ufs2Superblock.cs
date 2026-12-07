using System;
using System.IO;
using System.Text;

namespace UFS2Tool;

public class Ufs2Superblock
{
	public int FirstDataBlock { get; set; }

	public int SuperblockLocation { get; set; }

	public int CblkNo { get; set; }

	public int IblkNo { get; set; }

	public int DblkNo { get; set; }

	public int CgOffset { get; set; }

	public int CgMask { get; set; }

	public int FSize { get; set; }

	public int BSize { get; set; }

	public int FragsPerBlock { get; set; }

	public int CylGroupSize { get; set; }

	public int InodesPerGroup { get; set; }

	public int NumCylGroups { get; set; }

	public long TotalBlocks { get; set; }

	public long TotalDataBlocks { get; set; }

	public int TotalInodes { get; set; }

	public long FreeBlocks { get; set; }

	public long FreeFragments { get; set; }

	public long FreeInodes { get; set; }

	public long Directories { get; set; }

	public long NumClusters { get; set; }

	public int Magic { get; set; }

	public int FsId0 { get; set; }

	public int FsId1 { get; set; }

	public int SectorSize { get; set; }

	public long Time { get; set; }

	public string VolumeName { get; set; } = "";

	public string MountPoint { get; set; } = "";

	public int Flags { get; set; }

	public int InodeSize { get; set; }

	public int BShift { get; set; }

	public int FShift { get; set; }

	public int BMask { get; set; }

	public int FMask { get; set; }

	public int FragShift { get; set; }

	public int MinFreePercent { get; set; } = 8;

	public int Optimization { get; set; }

	public int MaxContig { get; set; }

	public int MaxBpg { get; set; }

	public int AvgFileSize { get; set; }

	public int AvgFilesPerDir { get; set; }

	public int MaxSymlinkLen { get; set; }

	public long QBMask { get; set; }

	public long QFMask { get; set; }

	public int OldInodeFmt { get; set; }

	public long MaxFileSize { get; set; }

	public long SbBlockLoc { get; set; }

	public int MaxBSize { get; set; }

	public int ContigSumSize { get; set; }

	public int CgSize { get; set; }

	public int CsSize { get; set; }

	public long CsAddr { get; set; }

	public long ProviderSize { get; set; }

	public long MetaSpace { get; set; }

	public bool IsValid
	{
		get
		{
			if (Magic != 424935705)
			{
				return Magic == 72020;
			}
			return true;
		}
	}

	public bool IsUfs1 => Magic == 72020;

	public bool IsUfs2 => Magic == 424935705;

	public void WriteTo(BinaryWriter writer)
	{
		byte[] buffer = new byte[8192];
		using MemoryStream memoryStream = new MemoryStream(buffer);
		using BinaryWriter binaryWriter = new BinaryWriter(memoryStream, Encoding.ASCII);
		binaryWriter.Write(FirstDataBlock);
		binaryWriter.Write(0);
		binaryWriter.Write(SuperblockLocation);
		binaryWriter.Write(CblkNo);
		binaryWriter.Write(IblkNo);
		binaryWriter.Write(DblkNo);
		binaryWriter.Write(CgOffset);
		binaryWriter.Write(CgMask);
		binaryWriter.Write((int)(Time & 0xFFFFFFFFu));
		binaryWriter.Write((int)(TotalBlocks & 0xFFFFFFFFu));
		binaryWriter.Write((int)(TotalDataBlocks & 0xFFFFFFFFu));
		binaryWriter.Write(NumCylGroups);
		binaryWriter.Write(BSize);
		binaryWriter.Write(FSize);
		binaryWriter.Write(FragsPerBlock);
		binaryWriter.Write(MinFreePercent);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(BMask);
		binaryWriter.Write(FMask);
		binaryWriter.Write(BShift);
		binaryWriter.Write(FShift);
		binaryWriter.Write((MaxContig > 0) ? MaxContig : FragsPerBlock);
		binaryWriter.Write((MaxBpg > 0) ? MaxBpg : InodesPerGroup);
		binaryWriter.Write(FragShift);
		int num = ((SectorSize > 0) ? SectorSize : 512);
		binaryWriter.Write(Log2(FSize / num));
		binaryWriter.Write(8192);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		int num2 = ((Magic == 72020) ? 4 : 8);
		binaryWriter.Write(BSize / num2);
		int num3 = ((Magic == 72020) ? 128 : 256);
		binaryWriter.Write(BSize / num3);
		binaryWriter.Write(FSize / num);
		binaryWriter.Write(Optimization);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(FsId0);
		binaryWriter.Write(FsId1);
		binaryWriter.Write((int)(CsAddr & 0xFFFFFFFFu));
		binaryWriter.Write(CsSize);
		binaryWriter.Write(CgSize);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(NumCylGroups);
		binaryWriter.Write(1);
		binaryWriter.Write(InodesPerGroup);
		binaryWriter.Write(CylGroupSize);
		binaryWriter.Write((int)(Directories & 0xFFFFFFFFu));
		binaryWriter.Write((int)(FreeBlocks & 0xFFFFFFFFu));
		binaryWriter.Write((int)(FreeInodes & 0xFFFFFFFFu));
		binaryWriter.Write((int)(FreeFragments & 0xFFFFFFFFu));
		binaryWriter.Write((byte)0);
		binaryWriter.Write((byte)1);
		binaryWriter.Write((byte)0);
		binaryWriter.Write((byte)128);
		byte[] array = new byte[468];
		Encoding.ASCII.GetBytes(MountPoint, 0, Math.Min(MountPoint.Length, 467), array, 0);
		binaryWriter.Write(array);
		byte[] array2 = new byte[32];
		Encoding.ASCII.GetBytes(VolumeName, 0, Math.Min(VolumeName.Length, 31), array2, 0);
		binaryWriter.Write(array2);
		binaryWriter.Write(0L);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		memoryStream.Position = 728L;
		for (int i = 0; i < 32; i++)
		{
			binaryWriter.Write(0);
		}
		memoryStream.Position = 856L;
		binaryWriter.Write(0);
		binaryWriter.Write((MaxBSize > 0) ? MaxBSize : BSize);
		binaryWriter.Write(0L);
		binaryWriter.Write(ProviderSize);
		binaryWriter.Write(MetaSpace);
		binaryWriter.Write(0L);
		memoryStream.Position = 896L;
		for (int j = 0; j < 12; j++)
		{
			binaryWriter.Write(0L);
		}
		binaryWriter.Write(SbBlockLoc);
		binaryWriter.Write(SbBlockLoc);
		binaryWriter.Write(Directories);
		binaryWriter.Write(FreeBlocks);
		binaryWriter.Write(FreeInodes);
		binaryWriter.Write(FreeFragments);
		binaryWriter.Write(NumClusters);
		binaryWriter.Write(0L);
		binaryWriter.Write(0L);
		binaryWriter.Write(0L);
		binaryWriter.Write(Time);
		binaryWriter.Write(TotalBlocks);
		binaryWriter.Write(TotalDataBlocks);
		binaryWriter.Write(CsAddr);
		binaryWriter.Write(0L);
		binaryWriter.Write(0);
		for (int k = 0; k < 20; k++)
		{
			binaryWriter.Write(0);
		}
		binaryWriter.Write(AvgFileSize);
		binaryWriter.Write(AvgFilesPerDir);
		binaryWriter.Write(0);
		binaryWriter.Write(Time);
		binaryWriter.Write(0);
		for (int l = 0; l < 21; l++)
		{
			binaryWriter.Write(0);
		}
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(Flags);
		binaryWriter.Write(ContigSumSize);
		binaryWriter.Write(MaxSymlinkLen);
		binaryWriter.Write(OldInodeFmt);
		binaryWriter.Write(MaxFileSize);
		binaryWriter.Write(QBMask);
		binaryWriter.Write(QFMask);
		binaryWriter.Write(0);
		binaryWriter.Write(-1);
		binaryWriter.Write(1);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(Magic);
		writer.Write(buffer);
	}

	public static Ufs2Superblock ReadFrom(BinaryReader reader)
	{
		using MemoryStream memoryStream = new MemoryStream(reader.ReadBytes(8192));
		using BinaryReader binaryReader = new BinaryReader(memoryStream, Encoding.ASCII);
		Ufs2Superblock ufs2Superblock = new Ufs2Superblock
		{
			FirstDataBlock = binaryReader.ReadInt32()
		};
		binaryReader.ReadInt32();
		ufs2Superblock.SuperblockLocation = binaryReader.ReadInt32();
		ufs2Superblock.CblkNo = binaryReader.ReadInt32();
		ufs2Superblock.IblkNo = binaryReader.ReadInt32();
		ufs2Superblock.DblkNo = binaryReader.ReadInt32();
		ufs2Superblock.CgOffset = binaryReader.ReadInt32();
		ufs2Superblock.CgMask = binaryReader.ReadInt32();
		int num = binaryReader.ReadInt32();
		binaryReader.ReadInt32();
		binaryReader.ReadInt32();
		ufs2Superblock.NumCylGroups = binaryReader.ReadInt32();
		ufs2Superblock.BSize = binaryReader.ReadInt32();
		ufs2Superblock.FSize = binaryReader.ReadInt32();
		ufs2Superblock.FragsPerBlock = binaryReader.ReadInt32();
		ufs2Superblock.MinFreePercent = binaryReader.ReadInt32();
		binaryReader.ReadInt32();
		binaryReader.ReadInt32();
		ufs2Superblock.BMask = binaryReader.ReadInt32();
		ufs2Superblock.FMask = binaryReader.ReadInt32();
		ufs2Superblock.BShift = binaryReader.ReadInt32();
		ufs2Superblock.FShift = binaryReader.ReadInt32();
		ufs2Superblock.MaxContig = binaryReader.ReadInt32();
		ufs2Superblock.MaxBpg = binaryReader.ReadInt32();
		ufs2Superblock.FragShift = binaryReader.ReadInt32();
		int num2 = binaryReader.ReadInt32();
		if (num2 >= 0 && num2 < 30 && ufs2Superblock.FSize > 0)
		{
			int num3 = ufs2Superblock.FSize / (1 << num2);
			if (num3 >= 512)
			{
				ufs2Superblock.SectorSize = num3;
			}
		}
		memoryStream.Position = 128L;
		ufs2Superblock.Optimization = binaryReader.ReadInt32();
		memoryStream.Position = 144L;
		ufs2Superblock.FsId0 = binaryReader.ReadInt32();
		ufs2Superblock.FsId1 = binaryReader.ReadInt32();
		memoryStream.Position = 156L;
		ufs2Superblock.CsSize = binaryReader.ReadInt32();
		ufs2Superblock.CgSize = binaryReader.ReadInt32();
		memoryStream.Position = 184L;
		ufs2Superblock.InodesPerGroup = binaryReader.ReadInt32();
		ufs2Superblock.CylGroupSize = binaryReader.ReadInt32();
		memoryStream.Position = 212L;
		byte[] bytes = binaryReader.ReadBytes(468);
		ufs2Superblock.MountPoint = Encoding.ASCII.GetString(bytes).TrimEnd('\0');
		memoryStream.Position = 680L;
		byte[] bytes2 = binaryReader.ReadBytes(32);
		ufs2Superblock.VolumeName = Encoding.ASCII.GetString(bytes2).TrimEnd('\0');
		memoryStream.Position = 860L;
		ufs2Superblock.MaxBSize = binaryReader.ReadInt32();
		memoryStream.Position = 872L;
		ufs2Superblock.ProviderSize = binaryReader.ReadInt64();
		ufs2Superblock.MetaSpace = binaryReader.ReadInt64();
		memoryStream.Position = 1000L;
		ufs2Superblock.SbBlockLoc = binaryReader.ReadInt64();
		memoryStream.Position = 1008L;
		ufs2Superblock.Directories = binaryReader.ReadInt64();
		ufs2Superblock.FreeBlocks = binaryReader.ReadInt64();
		ufs2Superblock.FreeInodes = binaryReader.ReadInt64();
		ufs2Superblock.FreeFragments = binaryReader.ReadInt64();
		ufs2Superblock.NumClusters = binaryReader.ReadInt64();
		memoryStream.Position = 1072L;
		ufs2Superblock.Time = binaryReader.ReadInt64();
		ufs2Superblock.TotalBlocks = binaryReader.ReadInt64();
		ufs2Superblock.TotalDataBlocks = binaryReader.ReadInt64();
		ufs2Superblock.CsAddr = binaryReader.ReadInt64();
		memoryStream.Position = 1196L;
		ufs2Superblock.AvgFileSize = binaryReader.ReadInt32();
		ufs2Superblock.AvgFilesPerDir = binaryReader.ReadInt32();
		memoryStream.Position = 1312L;
		ufs2Superblock.Flags = binaryReader.ReadInt32();
		ufs2Superblock.ContigSumSize = binaryReader.ReadInt32();
		ufs2Superblock.MaxSymlinkLen = binaryReader.ReadInt32();
		ufs2Superblock.OldInodeFmt = binaryReader.ReadInt32();
		ufs2Superblock.MaxFileSize = binaryReader.ReadInt64();
		ufs2Superblock.QBMask = binaryReader.ReadInt64();
		ufs2Superblock.QFMask = binaryReader.ReadInt64();
		memoryStream.Position = 1372L;
		ufs2Superblock.Magic = binaryReader.ReadInt32();
		if (ufs2Superblock.Magic == 72020 && ufs2Superblock.Time == 0L)
		{
			ufs2Superblock.Time = num;
		}
		return ufs2Superblock;
	}

	private static int Log2(int value)
	{
		int num = 0;
		while (value > 1)
		{
			value >>= 1;
			num++;
		}
		return num;
	}
}
