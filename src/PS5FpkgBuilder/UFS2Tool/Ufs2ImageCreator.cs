using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;

namespace UFS2Tool;

public class Ufs2ImageCreator
{
	private struct FileBlockAllocation
	{
		public List<long> DirectBlocks;

		public long IndirectBlockFrag;

		public long DoubleIndirectBlockFrag;

		public long TripleIndirectBlockFrag;

		public int MetadataBlockCount;

		public long LastDataBlockFrag;
	}

	public const int MinBlockSize = 4096;

	public const int MaxBlockSize = 65536;

	public const int MinFragSize = 512;

	public const int MaxFragsPerBlock = 8;

	private const int EstimatedBytesPerDirEntry = 24;

	public int FilesystemFormat { get; set; } = 2;

	public int BlockSize { get; set; } = 32768;

	public int FragmentSize { get; set; } = 4096;

	public int SectorSize { get; set; } = 512;

	public int BytesPerInode { get; set; }

	public int InodesPerGroup { get; set; } = 2048;

	public double SizeSlackPercent { get; set; } = 10.0;

	public long SizeSlackBytes { get; set; } = 10485760L;

	public string VolumeName { get; set; } = "";

	public int MinFreePercent { get; set; } = 8;

	public string OptimizationPreference { get; set; } = "time";

	public int MaxContig { get; set; }

	public int BlocksPerCylGroup { get; set; }

	public int MaxExtentSize { get; set; }

	public int MaxBpg { get; set; }

	public int AvgFileSize { get; set; } = 16384;

	public int AvgFilesPerDir { get; set; } = 64;

	public long SizeOverride { get; set; }

	public bool EraseContents { get; set; }

	public bool Gjournal { get; set; }

	public bool DryRun { get; set; }

	public bool SoftUpdates { get; set; }

	public bool SoftUpdatesJournal { get; set; }

	public bool MultilabelMac { get; set; }

	public bool NoSnapDir { get; set; } = true;

	public bool TrimEnabled { get; set; }

	public string Partition { get; set; } = "";

	public string InputDirectory { get; set; } = "";

	public TextWriter? Output { get; set; }

	public TextWriter? ErrorOutput { get; set; }

	public CancellationToken CancellationToken { get; set; }

	public Action<long, long>? CopyProgress { get; set; }

	public Action<string, long, long, string>? Progress { get; set; }

	private int InodeSizeForFormat
	{
		get
		{
			if (FilesystemFormat != 1)
			{
				return 256;
			}
			return 128;
		}
	}

	private int MagicForFormat
	{
		get
		{
			if (FilesystemFormat != 1)
			{
				return 424935705;
			}
			return 72020;
		}
	}

	public void ValidateParameters()
	{
		if (FilesystemFormat != 1 && FilesystemFormat != 2)
		{
			throw new ArgumentException($"Filesystem format must be 1 (UFS1) or 2 (UFS2). Got: {FilesystemFormat}");
		}
		if (!IsPowerOfTwo(BlockSize))
		{
			throw new ArgumentException($"Block size must be a power of 2. Got: {BlockSize}");
		}
		if (BlockSize < 4096 || BlockSize > 65536)
		{
			throw new ArgumentException($"Block size must be between {4096} and {65536} bytes. Got: {BlockSize}");
		}
		if (!IsPowerOfTwo(FragmentSize))
		{
			throw new ArgumentException($"Fragment size must be a power of 2. Got: {FragmentSize}");
		}
		if (FragmentSize < 512)
		{
			throw new ArgumentException($"Fragment size must be at least {512} bytes. Got: {FragmentSize}");
		}
		if (FragmentSize > BlockSize)
		{
			throw new ArgumentException($"Fragment size ({FragmentSize}) cannot exceed block size ({BlockSize}).");
		}
		int num = BlockSize / FragmentSize;
		if (num > 8)
		{
			throw new ArgumentException($"Block size / fragment size ratio must be 1, 2, 4, or 8. Got: {BlockSize} / {FragmentSize} = {num}");
		}
		if (!IsPowerOfTwo(num))
		{
			throw new ArgumentException($"Block size must be an exact multiple (1x, 2x, 4x, or 8x) of fragment size. Got: {BlockSize} / {FragmentSize} = {num}");
		}
		if (!IsPowerOfTwo(SectorSize) || SectorSize < 512)
		{
			throw new ArgumentException($"Sector size must be a power of 2, at least 512 bytes. Got: {SectorSize}");
		}
		if (FragmentSize < SectorSize)
		{
			throw new ArgumentException($"Fragment size ({FragmentSize}) cannot be smaller than sector size ({SectorSize}).");
		}
		if (MinFreePercent < 0 || MinFreePercent > 99)
		{
			throw new ArgumentException($"Minimum free space must be between 0% and 99%. Got: {MinFreePercent}%");
		}
		if (BytesPerInode < 0)
		{
			throw new ArgumentException($"Bytes per inode must be non-negative. Got: {BytesPerInode}");
		}
		if (AvgFileSize <= 0)
		{
			throw new ArgumentException($"Average file size must be positive. Got: {AvgFileSize}");
		}
		if (AvgFilesPerDir <= 0)
		{
			throw new ArgumentException($"Average files per directory must be positive. Got: {AvgFilesPerDir}");
		}
	}

	private int NormalizeSectorSizeForLayout()
	{
		int sectorSize = SectorSize;
		if (SectorSize != 512)
		{
			int num = SectorSize / 512;
			if (SizeOverride > 0)
			{
				SizeOverride *= num;
			}
			SectorSize = 512;
		}
		return sectorSize;
	}

	private int ComputeFlags()
	{
		int num = 0;
		if (SoftUpdatesJournal)
		{
			SoftUpdates = true;
		}
		if (SoftUpdates)
		{
			num |= 2;
		}
		if (SoftUpdatesJournal)
		{
			num |= 8;
		}
		if (Gjournal)
		{
			num |= 0x40;
		}
		if (MultilabelMac)
		{
			num |= 0x20;
		}
		if (TrimEnabled)
		{
			num |= 0x400;
		}
		return num;
	}

	[SupportedOSPlatform("windows")]
	public void CreateOnDevice(string devicePath)
	{
		if (!DriveIO.IsDevicePath(devicePath))
		{
			throw new ArgumentException("'" + devicePath + "' is not a valid device path. Expected format: \\\\.\\PhysicalDriveN or \\\\.\\X:");
		}
		long deviceSize = DriveIO.GetDeviceSize(devicePath);
		int sectorSize = DriveIO.GetSectorSize(devicePath);
		if (sectorSize > SectorSize)
		{
			(Output ?? Console.Out).WriteLine($"Note: Device sector size ({sectorSize}) is larger than configured ({SectorSize}). Using device sector size.");
			SectorSize = sectorSize;
		}
		(Output ?? Console.Out).WriteLine("Device:      " + devicePath);
		(Output ?? Console.Out).WriteLine($"Device size: {deviceSize:N0} bytes ({deviceSize / 1048576} MB)");
		(Output ?? Console.Out).WriteLine($"Sector size: {SectorSize} bytes");
		ValidateParameters();
		int sectorSize2 = SectorSize;
		long sizeOverride = SizeOverride;
		int num = NormalizeSectorSizeForLayout();
		long num2;
		if (SizeOverride > 0)
		{
			num2 = SizeOverride * 512;
			if (num2 > deviceSize)
			{
				throw new ArgumentException($"Specified size ({num2:N0} bytes) exceeds device size ({deviceSize:N0} bytes).");
			}
		}
		else
		{
			num2 = deviceSize;
		}
		try
		{
			if (num2 < BlockSize * 16)
			{
				throw new ArgumentException($"Device too small ({num2:N0} bytes). Minimum: {BlockSize * 16:N0} bytes (16 blocks).");
			}
			num2 = num2 / FragmentSize * FragmentSize;
			(Output ?? Console.Out).WriteLine($"Usable size: {num2:N0} bytes (aligned to {FragmentSize}-byte fragments)");
			(Output ?? Console.Out).WriteLine();
			PrintNewfsParameters(num2, num);
			if (DryRun)
			{
				(Output ?? Console.Out).WriteLine("Dry run (-N): filesystem was NOT created.");
				return;
			}
			using FileStream deviceStream = DriveIO.OpenDeviceStream(devicePath);
			using AlignedStream alignedStream = new AlignedStream(deviceStream, num, deviceSize);
			if (EraseContents)
			{
				(Output ?? Console.Out).WriteLine("Erasing device contents...");
				long length = Math.Min(num2, deviceSize) / num * num;
				alignedStream.WriteZeros(0L, length);
				(Output ?? Console.Out).WriteLine("Erase complete.");
			}
			WriteFilesystem(alignedStream, num2);
			alignedStream.Flush();
			(Output ?? Console.Out).WriteLine("Filesystem written successfully to device.");
		}
		finally
		{
			SectorSize = sectorSize2;
			SizeOverride = sizeOverride;
		}
	}

	public void CreateImage(string imagePath, long totalSizeBytes)
	{
		ValidateParameters();
		int sectorSize = SectorSize;
		long sizeOverride = SizeOverride;
		int realSectorSize = NormalizeSectorSizeForLayout();
		try
		{
			if (SizeOverride > 0)
			{
				totalSizeBytes = SizeOverride * 512;
			}
			if (totalSizeBytes < BlockSize * 16)
			{
				throw new ArgumentException($"Image too small. Minimum size is {BlockSize * 16} bytes (16 blocks of {BlockSize} bytes).");
			}
			if (totalSizeBytes % FragmentSize != 0L)
			{
				throw new ArgumentException($"Image size ({totalSizeBytes}) must be a multiple of fragment size ({FragmentSize}).");
			}
			PrintNewfsParameters(totalSizeBytes, realSectorSize);
			if (DryRun)
			{
				(Output ?? Console.Out).WriteLine("Dry run (-N): filesystem was NOT created.");
				return;
			}
			using FileStream fileStream = new FileStream(imagePath, FileMode.Create, FileAccess.ReadWrite);
			fileStream.SetLength(totalSizeBytes);
			using AlignedStream alignedStream = new AlignedStream(fileStream, SectorSize, totalSizeBytes);
			WriteFilesystem(alignedStream, totalSizeBytes);
			alignedStream.Flush();
		}
		finally
		{
			SectorSize = sectorSize;
			SizeOverride = sizeOverride;
		}
	}

	private void PrintNewfsParameters(long totalSizeBytes, int realSectorSize = 0)
	{
		if (realSectorSize <= 0)
		{
			realSectorSize = SectorSize;
		}
		int num = BlockSize / FragmentSize;
		long num2 = totalSizeBytes / FragmentSize;
		int inodeSizeForFormat = InodeSizeForFormat;
		int num3 = ComputeInodesPerGroup(totalSizeBytes);
		int num4 = num3 * num;
		int num5 = (int)((num2 + num4 - 1) / num4);
		if (num5 < 1)
		{
			num5 = 1;
		}
		num4 = (int)(num2 / num5);
		num4 = num4 / num * num;
		string value = ((FilesystemFormat == 1) ? "UFS1" : "UFS2");
		(Output ?? Console.Out).WriteLine($"  Format:        {value} (-O {FilesystemFormat})");
		(Output ?? Console.Out).WriteLine($"  Block size:    {BlockSize} bytes (-b)");
		(Output ?? Console.Out).WriteLine($"  Fragment size: {FragmentSize} bytes (-f)");
		(Output ?? Console.Out).WriteLine($"  Sector size:   {realSectorSize} bytes (-S)");
		(Output ?? Console.Out).WriteLine($"  Inode size:    {inodeSizeForFormat} bytes");
		(Output ?? Console.Out).WriteLine($"  Total size:    {totalSizeBytes:N0} bytes ({totalSizeBytes / 1048576} MB)");
		(Output ?? Console.Out).WriteLine($"  Cylinder groups: {num5}");
		(Output ?? Console.Out).WriteLine($"  Frags/group:   {num4}");
		(Output ?? Console.Out).WriteLine($"  Inodes/group:  {num3}");
		(Output ?? Console.Out).WriteLine($"  Min free:      {MinFreePercent}% (-m)");
		(Output ?? Console.Out).WriteLine("  Optimization:  " + OptimizationPreference + " (-o)");
		int num6 = ComputeFlags();
		if (num6 != 0)
		{
			List<string> list = new List<string>();
			if ((num6 & 2) != 0)
			{
				list.Add("SOFTUPDATES");
			}
			if ((num6 & 8) != 0)
			{
				list.Add("SUJ");
			}
			if ((num6 & 0x40) != 0)
			{
				list.Add("GJOURNAL");
			}
			if ((num6 & 0x20) != 0)
			{
				list.Add("MULTILABEL");
			}
			if ((num6 & 0x400) != 0)
			{
				list.Add("TRIM");
			}
			(Output ?? Console.Out).WriteLine("  Flags:         " + string.Join(", ", list));
		}
		if (!string.IsNullOrEmpty(VolumeName))
		{
			(Output ?? Console.Out).WriteLine("  Volume name:   " + VolumeName + " (-L)");
		}
		(Output ?? Console.Out).WriteLine();
	}

	private int ComputeInodesPerGroup(long totalSizeBytes)
	{
		if (BytesPerInode > 0)
		{
			long num = totalSizeBytes / BytesPerInode;
			int num2 = BlockSize / FragmentSize;
			int num3 = InodesPerGroup * num2;
			int num4 = (int)((totalSizeBytes / FragmentSize + num3 - 1) / num3);
			if (num4 < 1)
			{
				num4 = 1;
			}
			int num5 = (int)(num / num4);
			int inodeSizeForFormat = InodeSizeForFormat;
			int num6 = BlockSize / inodeSizeForFormat;
			if (num6 > 0)
			{
				num5 = (num5 + num6 - 1) / num6 * num6;
			}
			return Math.Max(num5, num6);
		}
		return InodesPerGroup;
	}

	private void WriteFilesystem(AlignedStream target, long totalSizeBytes)
	{
		CancellationToken.ThrowIfCancellationRequested();
		int num = BlockSize / FragmentSize;
		long num2 = totalSizeBytes / FragmentSize;
		int inodeSizeForFormat = InodeSizeForFormat;
		int magicForFormat = MagicForFormat;
		int num3 = ComputeInodesPerGroup(totalSizeBytes);
		int num4 = ((BlocksPerCylGroup <= 0) ? (num3 * num) : (BlocksPerCylGroup * num));
		int num5 = (int)((num2 + num4 - 1) / num4);
		if (num5 < 1)
		{
			num5 = 1;
		}
		int bShift = Log2(BlockSize);
		int fShift = Log2(FragmentSize);
		int num6 = AlignUpInt((73728 + FragmentSize - 1) / FragmentSize, num);
		int num7 = num6 + AlignUpInt((8192 + FragmentSize - 1) / FragmentSize, num);
		int num8 = num7 + num;
		int num9 = BlockSize / inodeSizeForFormat;
		int num10 = (num3 + num9 - 1) / num9 * num;
		int num11 = num8 + num10;
		int num12 = 65536;
		int num13 = ((MaxContig > 0) ? MaxContig : Math.Max(1, num12 / BlockSize));
		bool num14 = FilesystemFormat == 1;
		int num15 = (num14 ? 1 : 0) * 4;
		int num16 = (num14 ? 1 : 0) * 2;
		int num17 = (num3 + 7) / 8;
		int num18 = (num4 + 7) / 8;
		int num19 = Math.Min(num13, 16);
		int num20 = 168 + num15 + num16 + num17 + num18 + 4;
		if (num19 > 0)
		{
			int num21 = num4 / num;
			num20 += num19 * 4 + (num21 + 7) / 8;
		}
		int cgSize = AlignUpInt(num20, FragmentSize);
		int num22 = 16;
		int num23 = AlignUpInt(num5 * num22, FragmentSize);
		long csAddr = num11;
		int num24 = (num23 + FragmentSize - 1) / FragmentSize;
		int num25 = (num23 + BlockSize - 1) / BlockSize * num;
		int num26 = num25 - num24;
		long num27 = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		int flags = ComputeFlags();
		int optimization = (OptimizationPreference.Equals("space", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
		int fsId = (int)(num27 & 0xFFFFFFFFu);
		int fsId2 = (int)((num27 >> 16) ^ Environment.ProcessId);
		int num28 = ~(BlockSize - 1);
		int num29 = ~(FragmentSize - 1);
		int num30 = ((magicForFormat == 72020) ? 4 : 8);
		int maxSymlinkLen = 15 * num30;
		int num31 = BlockSize / num30;
		long num32 = (long)BlockSize * 12L - 1;
		long num33 = BlockSize;
		for (int i = 0; i < 3; i++)
		{
			num33 *= num31;
			num32 += num33;
		}
		Ufs2Superblock ufs2Superblock = new Ufs2Superblock
		{
			Magic = magicForFormat,
			BSize = BlockSize,
			FSize = FragmentSize,
			FragsPerBlock = num,
			NumCylGroups = num5,
			CylGroupSize = num4,
			InodesPerGroup = num3,
			TotalBlocks = num2,
			TotalDataBlocks = num2 - num6 - (long)num5 * (long)(num11 - num6) - num24,
			FreeBlocks = 0L,
			FreeFragments = 0L,
			FreeInodes = num5 * num3 - 3,
			Directories = 1L,
			Time = num27,
			VolumeName = VolumeName,
			MountPoint = "/",
			BShift = bShift,
			FShift = fShift,
			BMask = num28,
			FMask = num29,
			FragShift = Log2(num),
			SuperblockLocation = num6,
			CblkNo = num7,
			IblkNo = num8,
			DblkNo = num11,
			CgSize = cgSize,
			CsSize = num23,
			CsAddr = csAddr,
			InodeSize = inodeSizeForFormat,
			SectorSize = SectorSize,
			Flags = flags,
			FsId0 = fsId,
			FsId1 = fsId2,
			MinFreePercent = MinFreePercent,
			Optimization = optimization,
			MaxContig = num13,
			MaxBpg = ((MaxBpg > 0) ? MaxBpg : num3),
			AvgFileSize = AvgFileSize,
			AvgFilesPerDir = AvgFilesPerDir,
			MaxSymlinkLen = maxSymlinkLen,
			QBMask = ~(long)num28,
			QFMask = ~(long)num29,
			OldInodeFmt = 2,
			MaxFileSize = num32,
			SbBlockLoc = 65536L,
			MaxBSize = num12,
			ContigSumSize = num19,
			ProviderSize = num2,
			MetaSpace = (long)num4 * (long)MinFreePercent / 200 / num * num
		};
		byte[] data = SerializeSuperblock(ufs2Superblock);
		target.WriteAligned(data, 65536L);
		if (FilesystemFormat == 2)
		{
			WriteRecoveryBlock(target, ufs2Superblock, num6);
		}
		long num34 = 0L;
		long num35 = 0L;
		long num36 = 0L;
		byte[] array = new byte[num25 * FragmentSize];
		for (int j = 0; j < num5; j++)
		{
			CancellationToken.ThrowIfCancellationRequested();
			long num37 = (long)j * (long)num4;
			long num38 = num37 * FragmentSize;
			int num39 = num4;
			if (j == num5 - 1)
			{
				num39 = (int)(num2 - num37);
			}
			int num40 = num39 - num11;
			if (j == 0)
			{
				num40 -= num25 + num;
			}
			num34 += num40;
			long deviceOffset = num38 + (long)num7 * (long)FragmentSize;
			byte[] data2 = SerializeCylinderGroupHeader(j, num39, num40, num3, num27, num11, num, inodeSizeForFormat, num19, num4, num24, num25, num6);
			target.WriteAligned(data2, deviceOffset);
			int num41 = ((j == 0) ? 3 : 0);
			int value = num3 - num41;
			int value2 = ((j == 0) ? 1 : 0);
			long num42;
			int num43;
			if (j == 0)
			{
				num42 = num40 / num;
				num43 = num26 + num40 % num;
			}
			else
			{
				int num44 = num40 + num6;
				num42 = num44 / num;
				num43 = num44 % num;
			}
			num35 += num42;
			num36 += num43;
			int num45 = j * 16;
			if (num45 + 16 <= array.Length)
			{
				using MemoryStream output = new MemoryStream(array, num45, 16, writable: true);
				using BinaryWriter binaryWriter = new BinaryWriter(output);
				binaryWriter.Write(value2);
				binaryWriter.Write((int)num42);
				binaryWriter.Write(value);
				binaryWriter.Write(num43);
			}
			long deviceOffset2 = num38 + (long)num8 * (long)FragmentSize;
			byte[] data3 = SerializeInodeTable(j, num3, num27, num37 + num11 + num25, inodeSizeForFormat);
			target.WriteAligned(data3, deviceOffset2);
			if (j == 0)
			{
				target.WriteAligned(array, num38 + (long)num11 * (long)FragmentSize);
				long deviceOffset3 = (num37 + num11 + num25) * FragmentSize;
				byte[] data4 = SerializeRootDirectoryBlock();
				target.WriteAligned(data4, deviceOffset3);
			}
			if (j > 0)
			{
				long num46 = num38 + (long)num6 * (long)FragmentSize;
				if (num46 + 8192 <= num38 + (long)num39 * (long)FragmentSize)
				{
					target.WriteAligned(data, num46);
				}
			}
			if (num5 > 10 && (j + 1) % (num5 / 10) == 0)
			{
				int value3 = (int)((long)(j + 1) * 100L / num5);
				(Output ?? Console.Out).Write($"\r  Writing cylinder groups... {value3}%");
			}
			Progress?.Invoke("Writing UFS2 metadata", (long)j + 1L, num5, "groups");
		}
		if (num5 > 10)
		{
			(Output ?? Console.Out).WriteLine("\r  Writing cylinder groups... 100%");
		}
		target.WriteAligned(array, (long)num11 * (long)FragmentSize);
		ufs2Superblock.FreeBlocks = num35;
		ufs2Superblock.FreeFragments = num36;
		data = SerializeSuperblock(ufs2Superblock);
		target.WriteAligned(data, 65536L);
		for (int k = 1; k < num5; k++)
		{
			long num47 = (long)k * (long)num4 * FragmentSize;
			long num48 = num47 + (long)num6 * (long)FragmentSize;
			int num49 = num4;
			if (k == num5 - 1)
			{
				num49 = (int)(num2 - (long)k * (long)num4);
			}
			if (num48 + 8192 <= num47 + (long)num49 * (long)FragmentSize)
			{
				target.WriteAligned(data, num48);
			}
		}
	}

	private byte[] SerializeSuperblock(Ufs2Superblock sb)
	{
		using MemoryStream memoryStream = new MemoryStream(8192);
		using BinaryWriter writer = new BinaryWriter(memoryStream);
		sb.WriteTo(writer);
		byte[] array = memoryStream.ToArray();
		int num = AlignUpInt(array.Length, SectorSize);
		if (num > array.Length)
		{
			Array.Resize(ref array, num);
		}
		return array;
	}

	private void WriteRecoveryBlock(AlignedStream target, Ufs2Superblock sb, int sblkno)
	{
		int num = 20;
		long num2 = 65536 - SectorSize;
		if (num2 < 0)
		{
			return;
		}
		byte[] array = new byte[SectorSize];
		int num3 = SectorSize - num;
		using MemoryStream memoryStream = new MemoryStream(array);
		memoryStream.Position = num3;
		using BinaryWriter binaryWriter = new BinaryWriter(memoryStream);
		binaryWriter.Write(sb.Magic);
		binaryWriter.Write(sb.CylGroupSize);
		int num4 = ((sb.SectorSize > 0) ? sb.SectorSize : 512);
		binaryWriter.Write(Log2(sb.FSize / num4));
		binaryWriter.Write(sblkno);
		binaryWriter.Write(sb.NumCylGroups);
		target.WriteAligned(array, num2);
	}

	private byte[] SerializeCylinderGroupHeader(int cgIndex, int totalFragsInCg, int freeDataFrags, int inodesInCg, long timestamp, int dataStartFrag, int fragsPerBlock, int inodeSize, int contigSumSize, int fragsPerGroup, int csFrags, int csFragsBlk, int sblkno)
	{
		int num = (inodesInCg + 7) / 8;
		int num2 = (fragsPerGroup + 7) / 8;
		int num3 = 168;
		int value;
		int num4;
		int num5;
		if (MagicForFormat == 424935705)
		{
			value = 0;
			num4 = 0;
			num5 = num3;
		}
		else
		{
			value = num3;
			num4 = num3 + 4;
			num5 = num4 + 2;
		}
		int num6 = num5 + num;
		int value2 = num6 + num2;
		int num7 = 0;
		int num8 = 0;
		int num9 = 0;
		if (contigSumSize > 0)
		{
			num7 = totalFragsInCg / fragsPerBlock;
			num8 = AlignUpInt(num6 + (fragsPerGroup + 7) / 8, 4) - 4;
			num9 = num8 + (contigSumSize + 1) * 4;
			int num10 = fragsPerGroup / fragsPerBlock;
			value2 = num9 + (num10 + 7) / 8;
		}
		byte[] array = new byte[AlignUpInt(Math.Max(AlignUpInt(value2, FragmentSize), AlignUpInt(FragmentSize, SectorSize)), SectorSize)];
		using MemoryStream memoryStream = new MemoryStream(array);
		using BinaryWriter binaryWriter = new BinaryWriter(memoryStream);
		int num11 = ((cgIndex == 0) ? 3 : 0);
		int value3 = inodesInCg - num11;
		int num12 = ((cgIndex == 0) ? (csFragsBlk - csFrags) : 0);
		long num13;
		int value4;
		if (cgIndex == 0)
		{
			num13 = freeDataFrags / fragsPerBlock;
			value4 = num12 + freeDataFrags % fragsPerBlock;
		}
		else
		{
			int num14 = freeDataFrags + sblkno;
			num13 = num14 / fragsPerBlock;
			value4 = num14 % fragsPerBlock;
		}
		int value5 = ((cgIndex == 0) ? 1 : 0);
		binaryWriter.Write(0);
		binaryWriter.Write(590421);
		binaryWriter.Write((int)(timestamp & 0xFFFFFFFFu));
		binaryWriter.Write(cgIndex);
		binaryWriter.Write((short)0);
		binaryWriter.Write((short)((MagicForFormat == 72020) ? (inodesInCg / (BlockSize / inodeSize)) : 0));
		binaryWriter.Write(totalFragsInCg);
		binaryWriter.Write(value5);
		binaryWriter.Write((int)num13);
		binaryWriter.Write(value3);
		binaryWriter.Write(value4);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		int[] array2 = new int[8];
		if (num12 > 0 && num12 < fragsPerBlock)
		{
			array2[num12]++;
		}
		int num15 = ((cgIndex == 0) ? (freeDataFrags % fragsPerBlock) : ((freeDataFrags + sblkno) % fragsPerBlock));
		if (num15 > 0 && num15 < fragsPerBlock)
		{
			array2[num15]++;
		}
		for (int i = 0; i < 8; i++)
		{
			binaryWriter.Write(array2[i]);
		}
		binaryWriter.Write(value);
		binaryWriter.Write(num4);
		binaryWriter.Write(num5);
		binaryWriter.Write(num6);
		binaryWriter.Write(value2);
		binaryWriter.Write(num8);
		binaryWriter.Write(num9);
		binaryWriter.Write(num7);
		binaryWriter.Write(inodesInCg);
		int num16 = BlockSize / inodeSize;
		int value6 = ((MagicForFormat == 424935705) ? Math.Min(inodesInCg, 2 * num16) : 0);
		binaryWriter.Write(value6);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(0);
		binaryWriter.Write(timestamp);
		binaryWriter.Write(0L);
		binaryWriter.Write(0L);
		binaryWriter.Write(0L);
		memoryStream.Position = num5;
		byte[] array3 = new byte[num];
		if (cgIndex == 0 && num > 0)
		{
			array3[0] = 7;
		}
		binaryWriter.Write(array3);
		memoryStream.Position = num6;
		byte[] array4 = new byte[num2];
		if (cgIndex > 0)
		{
			for (int j = 0; j < sblkno && j < totalFragsInCg; j++)
			{
				int num17 = j / 8;
				int num18 = j % 8;
				if (num17 < num2)
				{
					array4[num17] |= (byte)(1 << num18);
				}
			}
		}
		int num19 = dataStartFrag;
		if (cgIndex == 0)
		{
			for (int k = dataStartFrag + csFrags; k < dataStartFrag + csFragsBlk; k++)
			{
				int num20 = k / 8;
				int num21 = k % 8;
				if (num20 < num2)
				{
					array4[num20] |= (byte)(1 << num21);
				}
			}
			num19 = dataStartFrag + csFragsBlk + fragsPerBlock;
		}
		for (int l = num19; l < totalFragsInCg; l++)
		{
			int num22 = l / 8;
			int num23 = l % 8;
			if (num22 < num2)
			{
				array4[num22] |= (byte)(1 << num23);
			}
		}
		binaryWriter.Write(array4);
		if (contigSumSize > 0)
		{
			byte[] array5 = new byte[(num7 + 7) / 8];
			for (int m = 0; m < num7; m++)
			{
				int num24 = m * fragsPerBlock;
				bool flag = true;
				for (int n = 0; n < fragsPerBlock; n++)
				{
					int num25 = num24 + n;
					if (num25 >= totalFragsInCg)
					{
						flag = false;
						break;
					}
					int num26 = num25 / 8;
					int num27 = num25 % 8;
					if (num26 >= num2 || (array4[num26] & (1 << num27)) == 0)
					{
						flag = false;
						break;
					}
				}
				if (flag)
				{
					array5[m / 8] |= (byte)(1 << m % 8);
				}
			}
			memoryStream.Position = num9;
			binaryWriter.Write(array5);
			int[] array6 = new int[contigSumSize + 1];
			int num28 = 0;
			for (int num29 = 0; num29 < num7; num29++)
			{
				if ((array5[num29 / 8] & (1 << num29 % 8)) != 0)
				{
					num28++;
				}
				else if (num28 != 0)
				{
					int num30 = Math.Min(num28, contigSumSize);
					array6[num30]++;
					num28 = 0;
				}
			}
			if (num28 != 0)
			{
				int num31 = Math.Min(num28, contigSumSize);
				array6[num31]++;
			}
			memoryStream.Position = num8 + 4;
			for (int num32 = 1; num32 < contigSumSize + 1; num32++)
			{
				binaryWriter.Write(array6[num32]);
			}
		}
		return array;
	}

	private byte[] SerializeInodeTable(int cgIndex, int inodesInCg, long timestamp, long rootDataBlockFrag, int inodeSize)
	{
		byte[] array = new byte[AlignUpInt(inodesInCg * inodeSize, SectorSize)];
		using MemoryStream output = new MemoryStream(array);
		using BinaryWriter binaryWriter = new BinaryWriter(output);
		int num = BlockSize / inodeSize;
		int num2 = ((FilesystemFormat == 1) ? inodesInCg : Math.Min(inodesInCg, 2 * num));
		Random random = new Random(cgIndex + 1);
		for (int i = 0; i < inodesInCg; i++)
		{
			if (cgIndex == 0 && i == 2)
			{
				if (FilesystemFormat == 1)
				{
					WriteUfs1RootInode(binaryWriter, timestamp, rootDataBlockFrag);
				}
				else
				{
					WriteUfs2RootInode(binaryWriter, timestamp, rootDataBlockFrag);
				}
			}
			else if (i < num2)
			{
				byte[] array2 = new byte[inodeSize];
				int num3 = ((FilesystemFormat == 1) ? 108 : 80);
				int num4 = random.Next(1, int.MaxValue);
				array2[num3] = (byte)(num4 & 0xFF);
				array2[num3 + 1] = (byte)((num4 >> 8) & 0xFF);
				array2[num3 + 2] = (byte)((num4 >> 16) & 0xFF);
				array2[num3 + 3] = (byte)((num4 >> 24) & 0xFF);
				binaryWriter.Write(array2);
			}
			else
			{
				binaryWriter.Write(new byte[inodeSize]);
			}
		}
		return array;
	}

	private void WriteUfs2RootInode(BinaryWriter writer, long timestamp, long rootDataBlockFrag)
	{
		Ufs2Inode obj = new Ufs2Inode
		{
			Mode = 16749,
			NLink = 2,
			Uid = 0u,
			Gid = 0u,
			BlkSize = (uint)BlockSize,
			Size = BlockSize,
			Blocks = BlockSize / 512,
			AccessTime = timestamp,
			ModTime = timestamp,
			ChangeTime = timestamp,
			CreateTime = timestamp,
			Generation = 1
		};
		obj.DirectBlocks[0] = rootDataBlockFrag;
		obj.WriteTo(writer);
	}

	private void WriteUfs1RootInode(BinaryWriter writer, long timestamp, long rootDataBlockFrag)
	{
		int num = (int)(timestamp & 0xFFFFFFFFu);
		Ufs1Inode obj = new Ufs1Inode
		{
			Mode = 16749,
			NLink = 2,
			Uid = 0u,
			Gid = 0u,
			Size = BlockSize,
			Blocks = BlockSize / 512,
			AccessTime = num,
			ModTime = num,
			ChangeTime = num,
			Generation = 1
		};
		obj.DirectBlocks[0] = (int)rootDataBlockFrag;
		obj.WriteTo(writer);
	}

	private byte[] SerializeRootDirectoryBlock()
	{
		int num = AlignUpInt(BlockSize, SectorSize);
		byte[] array = new byte[num];
		using MemoryStream memoryStream = new MemoryStream(array);
		using BinaryWriter writer = new BinaryWriter(memoryStream);
		Ufs2DirectoryEntry ufs2DirectoryEntry = new Ufs2DirectoryEntry();
		ufs2DirectoryEntry.Inode = 2u;
		ufs2DirectoryEntry.FileType = 4;
		ufs2DirectoryEntry.NameLength = 1;
		ufs2DirectoryEntry.Name = ".";
		ufs2DirectoryEntry.RecordLength = Ufs2DirectoryEntry.CalculateRecordLength(1, FilesystemFormat == 2);
		ufs2DirectoryEntry.WriteTo(writer);
		int num2 = 512;
		int num3 = (int)(memoryStream.Position % num2);
		int num4 = num2 - num3;
		if (!NoSnapDir)
		{
			Ufs2DirectoryEntry ufs2DirectoryEntry2 = new Ufs2DirectoryEntry();
			ufs2DirectoryEntry2.Inode = 2u;
			ufs2DirectoryEntry2.FileType = 4;
			ufs2DirectoryEntry2.NameLength = 2;
			ufs2DirectoryEntry2.Name = "..";
			ufs2DirectoryEntry2.RecordLength = Ufs2DirectoryEntry.CalculateRecordLength(2, FilesystemFormat == 2);
			ufs2DirectoryEntry2.WriteTo(writer);
			num3 = (int)(memoryStream.Position % num2);
			num4 = num2 - num3;
			Ufs2DirectoryEntry ufs2DirectoryEntry3 = new Ufs2DirectoryEntry();
			ufs2DirectoryEntry3.Inode = 0u;
			ufs2DirectoryEntry3.FileType = 0;
			ufs2DirectoryEntry3.NameLength = 5;
			ufs2DirectoryEntry3.Name = ".snap";
			ufs2DirectoryEntry3.RecordLength = (ushort)num4;
			ufs2DirectoryEntry3.WriteTo(writer);
		}
		else
		{
			Ufs2DirectoryEntry ufs2DirectoryEntry4 = new Ufs2DirectoryEntry();
			ufs2DirectoryEntry4.Inode = 2u;
			ufs2DirectoryEntry4.FileType = 4;
			ufs2DirectoryEntry4.NameLength = 2;
			ufs2DirectoryEntry4.Name = "..";
			ufs2DirectoryEntry4.RecordLength = (ushort)num4;
			ufs2DirectoryEntry4.WriteTo(writer);
		}
		int num5 = 512;
		long position = memoryStream.Position;
		while (position + num5 <= num)
		{
			Ufs2DirectoryEntry ufs2DirectoryEntry5 = new Ufs2DirectoryEntry();
			ufs2DirectoryEntry5.Inode = 0u;
			ufs2DirectoryEntry5.FileType = 0;
			ufs2DirectoryEntry5.NameLength = 0;
			ufs2DirectoryEntry5.Name = "";
			ufs2DirectoryEntry5.RecordLength = (ushort)num5;
			ufs2DirectoryEntry5.WriteTo(writer);
			position = memoryStream.Position;
		}
		return array;
	}

	public static long CalculateDirectorySize(string directoryPath)
	{
		return CalculateDirectorySizes(directoryPath, 0).rawSize;
	}

	public static (long rawSize, long blockAlignedSize, long totalEntries) CalculateDirectorySizes(string directoryPath, int blockSize, CancellationToken cancellationToken = default(CancellationToken), Action<long, long>? progress = null)
	{
		long num = 0L;
		long num2 = 0L;
		long num3 = 0L;
		int num4 = 8;
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(directoryPath);
			foreach (FileSystemInfo item in directoryInfo.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
			{
				cancellationToken.ThrowIfCancellationRequested();
				try
				{
					num3++;
					if (item is FileInfo { Length: var length })
					{
						num += length;
						if (blockSize > 0 && length > 0)
						{
							long num5 = (length + blockSize - 1) / blockSize;
							num2 += num5 * blockSize;
							int num6 = blockSize / num4;
							if (num5 > 12)
							{
								num2 += blockSize;
								long num7 = num5 - 12;
								if (num7 > num6)
								{
									num7 -= num6;
									long num8 = (num7 + num6 - 1) / num6;
									num2 += (1 + num8) * blockSize;
									if (num7 > (long)num6 * (long)num6)
									{
										num7 -= (long)num6 * (long)num6;
										long num9 = (num7 + num6 - 1) / num6;
										long num10 = (num9 + num6 - 1) / num6;
										num2 += (1 + num10 + num9) * blockSize;
									}
								}
							}
						}
					}
					else if (item is DirectoryInfo directoryInfo2 && blockSize > 0)
					{
						int num11 = 2;
						try
						{
							num11 += directoryInfo2.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly).Count();
						}
						catch
						{
						}
						int num12 = num11 * 24;
						int num13 = Math.Max(1, (num12 + blockSize - 1) / blockSize);
						num2 += (long)num13 * (long)blockSize;
					}
					if ((num3 & 0xFF) == 0L)
					{
						progress?.Invoke(num, num3);
					}
				}
				catch (OperationCanceledException)
				{
					throw;
				}
				catch (Exception ex2)
				{
					Console.Error.WriteLine("  Warning: Skipping '" + item.FullName + "': " + ex2.Message);
				}
			}
			progress?.Invoke(num, num3);
			if (blockSize > 0)
			{
				int num14 = 2;
				try
				{
					num14 += directoryInfo.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly).Count();
				}
				catch
				{
				}
				int num15 = num14 * 24;
				int num16 = Math.Max(1, (num15 + blockSize - 1) / blockSize);
				num2 += (long)num16 * (long)blockSize;
			}
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex4)
		{
			Console.Error.WriteLine("  Warning: Could not enumerate directory '" + directoryPath + "': " + ex4.Message);
		}
		return (rawSize: num, blockAlignedSize: num2, totalEntries: num3);
	}

	public static (long rawSize, long diskSize, long totalEntries) CalculateDirectorySizes(string directoryPath, int blockSize, int fragmentSize, int filesystemFormat)
	{
		long num = 0L;
		long diskSize = 0L;
		long num2 = 0L;
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(directoryPath);
			AddSize(ProcessDirectory(directoryInfo));
			foreach (FileSystemInfo item in directoryInfo.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
			{
				try
				{
					num2++;
					if (item is FileInfo { Length: var length })
					{
						num += length;
						if (length > 0)
						{
							AddSize(length);
						}
					}
					else if (item is DirectoryInfo dir)
					{
						AddSize(ProcessDirectory(dir));
					}
				}
				catch (Exception ex)
				{
					Console.Error.WriteLine("  Warning: Skipping '" + item.FullName + "': " + ex.Message);
				}
			}
		}
		catch (Exception ex2)
		{
			Console.Error.WriteLine("  Warning: Could not enumerate directory '" + directoryPath + "': " + ex2.Message);
		}
		return (rawSize: num, diskSize: diskSize, totalEntries: num2);
		static int AddDirEnt(int curdirsize, int namelen)
		{
			int num3 = Dirsiz(namelen);
			if (num3 + curdirsize > (curdirsize + 512 - 1) / 512 * 512)
			{
				curdirsize = (curdirsize + 512 - 1) / 512 * 512;
			}
			curdirsize += num3;
			return curdirsize;
		}
		void AddSize(long x)
		{
			long num3 = 12L * (long)blockSize;
			if (x < num3)
			{
				diskSize += (x + blockSize - 1) / blockSize * blockSize;
			}
			else
			{
				long num4 = (x + num3 - 1) / num3;
				diskSize += blockSize * (num4 - 1);
				diskSize += (x + blockSize - 1) / blockSize * blockSize;
			}
		}
		static int Dirsiz(int namelen)
		{
			return (8 + namelen + 1 + 3) & -4;
		}
		static int ProcessDirectory(DirectoryInfo directoryInfo2)
		{
			int curdirsize = 0;
			curdirsize = AddDirEnt(curdirsize, 1);
			curdirsize = AddDirEnt(curdirsize, 2);
			try
			{
				foreach (FileSystemInfo item2 in directoryInfo2.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
				{
					curdirsize = AddDirEnt(curdirsize, item2.Name.Length);
				}
			}
			catch
			{
			}
			return curdirsize;
		}
	}

	public long CalculateImageSize(long blockAlignedDirectorySize)
	{
		long num = (long)((double)blockAlignedDirectorySize * (1.0 + SizeSlackPercent / 100.0)) + SizeSlackBytes;
		long num2 = BlockSize * 16;
		if (num < num2)
		{
			num = num2;
		}
		return AlignUp(num, FragmentSize);
	}

	public long CreateImageFromDirectory(string imagePath, string directoryPath, long totalSizeBytes = 0L)
	{
		CancellationToken.ThrowIfCancellationRequested();
		if (!Directory.Exists(directoryPath))
		{
			throw new DirectoryNotFoundException("Input directory not found: " + directoryPath);
		}
		bool softUpdates = SoftUpdates;
		bool softUpdatesJournal = SoftUpdatesJournal;
		if (!SoftUpdates)
		{
			SoftUpdatesJournal = false;
		}
		try
		{
			if (totalSizeBytes <= 0)
			{
				Progress?.Invoke("Scanning source dump", 0L, 0L, "bytes");
				var (num, blockAlignedDirectorySize, num2) = CalculateDirectorySizes(directoryPath, BlockSize, CancellationToken, delegate(long bytes, long entries)
				{
					Progress?.Invoke($"Scanning source dump ({entries:N0} entries, {FormatBytes(bytes)})", bytes, 0L, "bytes");
				});
				CancellationToken.ThrowIfCancellationRequested();
				totalSizeBytes = CalculateImageSize(blockAlignedDirectorySize);
				long num3 = num2 + 3;
				int num4 = ComputeInodesPerGroup(totalSizeBytes);
				int num5 = BlockSize / FragmentSize;
				int num6 = num4 * num5;
				long num7 = totalSizeBytes / FragmentSize;
				long num8 = (long)Math.Max(1, (int)((num7 + num6 - 1) / num6)) * (long)num4;
				if (num3 > num8)
				{
					long num9 = (long)(int)((num3 + num4 - 1) / num4) * (long)num6 * FragmentSize;
					if (num9 > totalSizeBytes)
					{
						totalSizeBytes = AlignUp(num9, FragmentSize);
					}
				}
				(Output ?? Console.Out).WriteLine("  Input directory: " + directoryPath);
				(Output ?? Console.Out).WriteLine($"  Directory size:  {num:N0} bytes ({(double)num / 1048576.0:F2} MB)");
				(Output ?? Console.Out).WriteLine($"  Auto-sized to:   {totalSizeBytes:N0} bytes ({totalSizeBytes / 1048576} MB)");
				(Output ?? Console.Out).WriteLine();
				Progress?.Invoke("Source scan complete", num, num, "bytes");
			}
			Progress?.Invoke("Preparing UFS2 image", 0L, 0L, "steps");
			CreateImage(imagePath, totalSizeBytes);
			CancellationToken.ThrowIfCancellationRequested();
			if (!DryRun)
			{
				Progress?.Invoke("Indexing files for copy", 0L, 0L, "entries");
				PopulateFromDirectory(imagePath, directoryPath);
			}
			return totalSizeBytes;
		}
		finally
		{
			SoftUpdates = softUpdates;
			SoftUpdatesJournal = softUpdatesJournal;
		}
	}

	public long MakeFsImage(string imagePath, string directoryPath, long imageSize = 0L, long freeblocks = 0L, int freeblockpc = 0, long freefiles = 0L, int freefilepc = 0, long minimumSize = 0L, long maximumSize = 0L, long roundup = 0L, long makeFsTimestamp = -1L)
	{
		if (!Directory.Exists(directoryPath))
		{
			throw new DirectoryNotFoundException("Input directory not found: " + directoryPath);
		}
		int bytesPerInode = BytesPerInode;
		int blocksPerCylGroup = BlocksPerCylGroup;
		try
		{
			if (imageSize > 0)
			{
				maximumSize = (minimumSize = AlignUp(imageSize, BlockSize));
			}
			if (maximumSize > 0 && AlignUp(minimumSize, BlockSize) > maximumSize)
			{
				throw new ArgumentException($"Minimum size {minimumSize:N0} rounded up to block size {BlockSize} exceeds maximum size {maximumSize:N0}.");
			}
			(long rawSize, long diskSize, long totalEntries) tuple = CalculateDirectorySizes(directoryPath, BlockSize, FragmentSize, FilesystemFormat);
			long item = tuple.rawSize;
			long item2 = tuple.diskSize;
			long num = tuple.totalEntries + 3;
			long num2 = item2;
			num2 += freeblocks;
			num += freefiles;
			if (freefilepc > 0)
			{
				num = num * (100 + freefilepc) / 100;
			}
			if (freeblockpc > 0)
			{
				num2 = num2 * (100 + freeblockpc) / 100;
			}
			int inodeSizeForFormat = InodeSizeForFormat;
			int num3 = BlockSize / FragmentSize;
			int num4 = BlockSize / inodeSizeForFormat;
			int num5 = AlignUpInt((73728 + FragmentSize - 1) / FragmentSize, num3) + AlignUpInt((8192 + FragmentSize - 1) / FragmentSize, num3) + num3;
			int num6;
			if (BytesPerInode > 0)
			{
				num6 = InodesPerGroup;
			}
			else if (num > 0)
			{
				int num7 = InodesPerGroup * num3;
				long num8 = Math.Max(num2 * 120 / 100, (long)BlockSize * 16L) / FragmentSize;
				int num9 = Math.Max(1, (int)((num8 + num7 - 1) / num7));
				num6 = (int)(num / num9);
				num6 = Math.Max((num6 + num4 - 1) / num4 * num4, num4);
			}
			else
			{
				num6 = InodesPerGroup;
			}
			int num10 = (num6 + num4 - 1) / num4 * num3;
			int num11 = num5 + num10;
			bool flag = false;
			if (BlocksPerCylGroup <= 0)
			{
				int num12 = 1;
				if (num > 0 && num6 > 0)
				{
					num12 = Math.Max(1, (int)((num + num6 - 1) / num6));
				}
				long num13 = Math.Max(num2, (long)BlockSize * 16L);
				long num14 = (Math.Max(1L, (num13 + BlockSize - 1) / BlockSize) + num12 - 1) / num12;
				long num15 = Math.Max(1, int.MaxValue / num3);
				if (num14 > num15)
				{
					num14 = num15;
				}
				BlocksPerCylGroup = (int)Math.Max(1L, num14);
				flag = true;
			}
			int num16 = BlocksPerCylGroup * num3;
			int num17 = num16 - num11;
			if (num17 < num3)
			{
				num17 = num3;
			}
			long num18 = num2;
			if (MinFreePercent > 0)
			{
				num18 = num18 * (100 + MinFreePercent) / 100;
			}
			long num19 = (num18 + FragmentSize - 1) / FragmentSize;
			int num20 = AlignUpInt(Math.Max(1, (int)((num19 + num17 - 1) / num17)) * 16, FragmentSize);
			long num21 = AlignUp(((FilesystemFormat == 1) ? 8192 : 65536) + 8192, BlockSize) + num20 + BlockSize;
			num2 = (num19 * num16 + num17 - 1) / num17 * FragmentSize + num21;
			long num22 = (long)BlockSize * 16L;
			if (num2 < num22)
			{
				num2 = num22;
			}
			if (minimumSize > 0 && num2 < minimumSize)
			{
				num2 = minimumSize;
			}
			num2 = AlignUp(num2, BlockSize);
			if (roundup > 0)
			{
				num2 = AlignUp(num2, roundup);
			}
			bool flag2 = false;
			if (BytesPerInode <= 0 && num > 0)
			{
				BytesPerInode = (int)Math.Min(num2 / num + 1, 2147483647L);
				flag2 = true;
			}
			if (maximumSize > 0 && num2 > maximumSize)
			{
				throw new ArgumentException($"Image size ({num2:N0} bytes) exceeds maximum size ({maximumSize:N0} bytes).");
			}
			(Output ?? Console.Out).WriteLine($"  Calculated size of '{imagePath}': {num2:N0} bytes, {num} inodes");
			(Output ?? Console.Out).WriteLine("  Input directory: " + directoryPath);
			(Output ?? Console.Out).WriteLine($"  Directory size:  {item:N0} bytes ({(double)item / 1048576.0:F2} MB)");
			(Output ?? Console.Out).WriteLine($"  Image size:      {num2:N0} bytes ({num2 / 1048576} MB)");
			if (flag2)
			{
				(Output ?? Console.Out).WriteLine($"  Auto density:    {BytesPerInode:N0} bytes/inode");
			}
			if (flag)
			{
				(Output ?? Console.Out).WriteLine($"  Auto maxbpcg:    {BlocksPerCylGroup:N0} blocks/CG");
			}
			(Output ?? Console.Out).WriteLine();
			CreateImage(imagePath, num2);
			if (!DryRun)
			{
				(Output ?? Console.Out).WriteLine("  Populating '" + imagePath + "'");
				PopulateFromDirectory(imagePath, directoryPath);
				(Output ?? Console.Out).WriteLine("  Image '" + imagePath + "' complete");
			}
			return num2;
		}
		finally
		{
			BytesPerInode = bytesPerInode;
			BlocksPerCylGroup = blocksPerCylGroup;
		}
	}

	public void PopulateFromDirectory(string imagePath, string directoryPath)
	{
		if (!Directory.Exists(directoryPath))
		{
			throw new DirectoryNotFoundException("Input directory not found: " + directoryPath);
		}
		int totalFiles;
		long totalBytes;
		long copiedBytes;
		int displayedCompletedFiles;
		int lastProgressPercent;
		using (FileStream fileStream = new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite))
		{
			using BinaryReader reader = new BinaryReader(fileStream);
			using BinaryWriter writer = new BinaryWriter(fileStream);
			fileStream.Position = 65536L;
			Ufs2Superblock ufs2Superblock = Ufs2Superblock.ReadFrom(reader);
			int num = ufs2Superblock.BSize / ufs2Superblock.FSize;
			int inodeSizeForFormat = InodeSizeForFormat;
			long num2 = (long)ufs2Superblock.IblkNo * (long)ufs2Superblock.FSize;
			int dblkNo = ufs2Superblock.DblkNo;
			uint nextInode = 3u;
			int currentCg = 0;
			int cylGroupSize = ufs2Superblock.CylGroupSize;
			int num3 = (ufs2Superblock.CsSize + ufs2Superblock.BSize - 1) / ufs2Superblock.BSize * num;
			int nextDataFragInCg = dblkNo + num3 + num;
			int[] array = new int[ufs2Superblock.NumCylGroups];
			array[0] = nextDataFragInCg;
			long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			List<(string, uint, byte)> list = new List<(string, uint, byte)>();
			int dirCount = 0;
			int filesWritten = 0;
			int[] array2 = new int[ufs2Superblock.NumCylGroups];
			array2[2 / ufs2Superblock.InodesPerGroup] = 1;
			long totalBlocks = ufs2Superblock.TotalBlocks;
			HashSet<long> tailFreeFrags = new HashSet<long>();
			(int, long) tuple = CountFilesAndBytesRecursive(directoryPath);
			totalFiles = tuple.Item1;
			totalBytes = tuple.Item2;
			copiedBytes = 0L;
			displayedCompletedFiles = 0;
			lastProgressPercent = -1;
			if (totalFiles > 0 || totalBytes > 0)
			{
				ReportCopyProgress(0, 0L, force: true);
			}
			ProcessDirectoryContents(fileStream, writer, reader, directoryPath, 2u, ufs2Superblock, num2, inodeSizeForFormat, num, cylGroupSize, dblkNo, ref nextInode, ref nextDataFragInCg, ref currentCg, ref dirCount, ref filesWritten, list, timestamp, array2, array, totalBlocks, tailFreeFrags, 0u, delegate(int completedFiles, long bytesDelta)
			{
				ReportCopyProgress(completedFiles, bytesDelta);
			});
			long rootInodeOffset = num2 + 2L * (long)inodeSizeForFormat;
			long item = ReadRootDataBlockFrag(fileStream, reader, rootInodeOffset, inodeSizeForFormat);
			int num4 = CalculateDirBlocksNeeded(list, ufs2Superblock.BSize, FilesystemFormat == 2);
			List<long> list2 = new List<long> { item };
			for (int num5 = 1; num5 < num4; num5++)
			{
				var (num6, num7) = AllocateDataBlock(num, cylGroupSize, dblkNo, ref nextDataFragInCg, ref currentCg, ufs2Superblock.NumCylGroups, array, totalBlocks);
				list2.Add((long)num7 * (long)cylGroupSize + num6);
			}
			WriteDirBlocks(fileStream, writer, list2, ufs2Superblock.BSize, ufs2Superblock.FSize, 2u, 2u, list);
			long size = (long)num4 * (long)ufs2Superblock.BSize;
			FileBlockAllocation allocation = BuildDirectoryAllocation(fileStream, writer, list2, ufs2Superblock, num, cylGroupSize, dblkNo, ref nextDataFragInCg, ref currentCg, array, totalBlocks);
			int num8 = 0;
			foreach (var item2 in list)
			{
				if (item2.Item3 == 4)
				{
					num8++;
				}
			}
			WriteInodeAtPosition(fileStream, writer, 2u, num2, inodeSizeForFormat, ufs2Superblock.InodesPerGroup, cylGroupSize, ufs2Superblock.FSize, ufs2Superblock.BSize, dblkNo, isDirectory: true, size, allocation, timestamp, (short)(2 + num8));
			PatchCgAndSuperblock(fileStream, reader, writer, ufs2Superblock, nextInode, dirCount, inodeSizeForFormat, num, cylGroupSize, dblkNo, nextDataFragInCg, currentCg, array2, array, tailFreeFrags);
			fileStream.Flush();
			if (totalFiles > 0 || totalBytes > 0)
			{
				long num9 = totalBytes - copiedBytes;
				if (num9 < 0)
				{
					num9 = 0L;
				}
				ReportCopyProgress(filesWritten, num9, force: true);
				(Output ?? Console.Out).WriteLine();
			}
			(Output ?? Console.Out).WriteLine($"  Populated image with {filesWritten} file(s) and {dirCount} directory(ies) from: {directoryPath}");
		}
		void ReportCopyProgress(int completedFiles, long bytesDelta, bool force = false)
		{
			CancellationToken.ThrowIfCancellationRequested();
			if (bytesDelta > 0)
			{
				copiedBytes += bytesDelta;
				if (copiedBytes > totalBytes)
				{
					copiedBytes = totalBytes;
				}
			}
			if (completedFiles > displayedCompletedFiles)
			{
				displayedCompletedFiles = completedFiles;
			}
			CopyProgress?.Invoke(copiedBytes, totalBytes);
			Progress?.Invoke("Copying files into FFPKG", copiedBytes, totalBytes, "bytes");
			if (totalFiles > 0 || totalBytes > 0)
			{
				int num10 = (int)((totalBytes <= 0) ? ((long)displayedCompletedFiles * 100L / totalFiles) : (copiedBytes * 100 / totalBytes));
				if (num10 >= 100 && displayedCompletedFiles < totalFiles)
				{
					num10 = 99;
				}
				if (num10 > 100)
				{
					num10 = 100;
				}
				if (force || num10 != lastProgressPercent)
				{
					(Output ?? Console.Out).Write($"\r  Adding files to image... {num10,3}% ({displayedCompletedFiles:N0}/{totalFiles:N0} files, {FormatBytes(copiedBytes)}/{FormatBytes(totalBytes)})");
					lastProgressPercent = num10;
				}
			}
		}
	}

	private (int totalFiles, long totalBytes) CountFilesAndBytesRecursive(string dirPath)
	{
		int num = 0;
		long num2 = 0L;
		foreach (FileSystemInfo item3 in new DirectoryInfo(dirPath).EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
		{
			CancellationToken.ThrowIfCancellationRequested();
			if (item3 is DirectoryInfo directoryInfo)
			{
				(int totalFiles, long totalBytes) tuple = CountFilesAndBytesRecursive(directoryInfo.FullName);
				int item = tuple.totalFiles;
				long item2 = tuple.totalBytes;
				num += item;
				num2 += item2;
			}
			else if (item3 is FileInfo fileInfo)
			{
				num++;
				num2 += fileInfo.Length;
			}
		}
		return (totalFiles: num, totalBytes: num2);
	}

	private static string FormatBytes(long bytes)
	{
		double num = bytes;
		if (num < 0.0)
		{
			num = 0.0;
		}
		string[] array = new string[5] { "B", "KiB", "MiB", "GiB", "TiB" };
		int num2 = 0;
		while (num >= 1024.0 && num2 < array.Length - 1)
		{
			num /= 1024.0;
			num2++;
		}
		if (num2 != 0)
		{
			return $"{num:0.00} {array[num2]}";
		}
		return $"{num:0} {array[num2]}";
	}

	private void ProcessDirectoryContents(FileStream fs, BinaryWriter writer, BinaryReader reader, string dirPath, uint parentInode, Ufs2Superblock sb, long inodeTableOffset, int inodeSize, int fragsPerBlock, int fragsPerGroup, int dataStartFrag, ref uint nextInode, ref int nextDataFragInCg, ref int currentCg, ref int dirCount, ref int filesWritten, List<(string name, uint inode, byte fileType)> parentEntries, long timestamp, int[] dirsPerCg, int[]? perCgHighWater = null, long totalFrags = 0L, HashSet<long>? tailFreeFrags = null, uint parentDirDepth = 0u, Action<int, long>? onCopyProgress = null)
	{
		uint num = (uint)((ulong)sb.NumCylGroups * (ulong)sb.InodesPerGroup);
		foreach (FileSystemInfo item in new DirectoryInfo(dirPath).EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
		{
			CancellationToken.ThrowIfCancellationRequested();
			if (item is DirectoryInfo directoryInfo)
			{
				if (nextInode >= num)
				{
					throw new InvalidOperationException($"Image is too small: no more inodes available (used {nextInode}, max {num}). " + "Try increasing image size or use fewer files.");
				}
				uint num2 = nextInode++;
				List<(string, uint, byte)> list = new List<(string, uint, byte)>();
				uint num3 = parentDirDepth + 1;
				ProcessDirectoryContents(fs, writer, reader, directoryInfo.FullName, num2, sb, inodeTableOffset, inodeSize, fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextInode, ref nextDataFragInCg, ref currentCg, ref dirCount, ref filesWritten, list, timestamp, dirsPerCg, perCgHighWater, totalFrags, tailFreeFrags, num3, onCopyProgress);
				int num4 = CalculateDirBlocksNeeded(list, sb.BSize, FilesystemFormat == 2);
				List<long> list2 = new List<long>();
				for (int i = 0; i < num4; i++)
				{
					var (num5, num6) = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
					list2.Add((long)num6 * (long)fragsPerGroup + num5);
				}
				WriteDirBlocks(fs, writer, list2, sb.BSize, sb.FSize, num2, parentInode, list);
				long size = (long)num4 * (long)sb.BSize;
				int num7 = 0;
				foreach (var item2 in list)
				{
					if (item2.Item3 == 4)
					{
						num7++;
					}
				}
				FileBlockAllocation allocation = BuildDirectoryAllocation(fs, writer, list2, sb, fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, perCgHighWater, totalFrags);
				WriteInodeAtPosition(fs, writer, num2, inodeTableOffset, inodeSize, sb.InodesPerGroup, fragsPerGroup, sb.FSize, sb.BSize, dataStartFrag, isDirectory: true, size, allocation, timestamp, (short)(2 + num7), num3);
				parentEntries.Add((directoryInfo.Name, num2, 4));
				dirCount++;
				int num8 = (int)(num2 / (uint)sb.InodesPerGroup);
				if (num8 < dirsPerCg.Length)
				{
					dirsPerCg[num8]++;
				}
			}
			else
			{
				if (!(item is FileInfo fileInfo))
				{
					continue;
				}
				if (nextInode >= num)
				{
					throw new InvalidOperationException($"Image is too small: no more inodes available (used {nextInode}, max {num}). " + "Try increasing image size or use fewer files.");
				}
				uint num9 = nextInode++;
				long length = fileInfo.Length;
				int completedFilesBeforeCurrent = filesWritten;
				FileBlockAllocation allocation2 = AllocateAndWriteFile(fs, writer, fileInfo.FullName, length, sb, fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, perCgHighWater, totalFrags, delegate(long bytes)
				{
					onCopyProgress?.Invoke(completedFilesBeforeCurrent, bytes);
				});
				if (tailFreeFrags != null && length > 0 && allocation2.LastDataBlockFrag != 0L)
				{
					long num10 = (length + sb.BSize - 1) / sb.BSize;
					if (num10 <= 12)
					{
						long num11 = (length + sb.FSize - 1) / sb.FSize;
						if (num10 * fragsPerBlock - num11 > 0)
						{
							long lastDataBlockFrag = allocation2.LastDataBlockFrag;
							long num12 = num11 % fragsPerBlock;
							if (num12 == 0L)
							{
								num12 = fragsPerBlock;
							}
							for (long num13 = num12; num13 < fragsPerBlock; num13++)
							{
								tailFreeFrags.Add(lastDataBlockFrag + num13);
							}
						}
					}
				}
				WriteInodeAtPosition(fs, writer, num9, inodeTableOffset, inodeSize, sb.InodesPerGroup, fragsPerGroup, sb.FSize, sb.BSize, dataStartFrag, isDirectory: false, length, allocation2, timestamp);
				parentEntries.Add((fileInfo.Name, num9, 8));
				filesWritten++;
				onCopyProgress?.Invoke(filesWritten, 0L);
			}
		}
	}

	private static (int fragOffset, int cgIndex) AllocateDataBlock(int fragsPerBlock, int fragsPerGroup, int dataStartFrag, ref int nextDataFragInCg, ref int currentCg, int numCylGroups, int[]? perCgHighWater = null, long totalFrags = 0L)
	{
		int num = fragsPerGroup;
		if (totalFrags > 0 && currentCg == numCylGroups - 1)
		{
			long num2 = totalFrags - (long)currentCg * (long)fragsPerGroup;
			if (num2 < num)
			{
				num = (int)num2;
			}
		}
		if (nextDataFragInCg + fragsPerBlock > num)
		{
			currentCg++;
			if (currentCg >= numCylGroups)
			{
				throw new InvalidOperationException("Image is too small: no more cylinder groups available for data.");
			}
			nextDataFragInCg = dataStartFrag;
			num = fragsPerGroup;
			if (totalFrags > 0 && currentCg == numCylGroups - 1)
			{
				long num3 = totalFrags - (long)currentCg * (long)fragsPerGroup;
				if (num3 < num)
				{
					num = (int)num3;
				}
			}
			if (nextDataFragInCg + fragsPerBlock > num)
			{
				throw new InvalidOperationException($"Image is too small: CG {currentCg} has {num - nextDataFragInCg} free frags at offset {nextDataFragInCg}, need {fragsPerBlock}.");
			}
		}
		int item = nextDataFragInCg;
		nextDataFragInCg += fragsPerBlock;
		if (perCgHighWater != null)
		{
			perCgHighWater[currentCg] = nextDataFragInCg;
		}
		return (fragOffset: item, cgIndex: currentCg);
	}

	private FileBlockAllocation BuildDirectoryAllocation(FileStream fs, BinaryWriter writer, List<long> allDataBlocks, Ufs2Superblock sb, int fragsPerBlock, int fragsPerGroup, int dataStartFrag, ref int nextDataFragInCg, ref int currentCg, int[]? perCgHighWater = null, long totalFrags = 0L)
	{
		FileBlockAllocation result = new FileBlockAllocation
		{
			DirectBlocks = ((allDataBlocks.Count <= 12) ? allDataBlocks : allDataBlocks.GetRange(0, 12)),
			IndirectBlockFrag = 0L,
			MetadataBlockCount = 0
		};
		if (allDataBlocks.Count > 12)
		{
			(int fragOffset, int cgIndex) tuple = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
			int item = tuple.fragOffset;
			long num = (result.IndirectBlockFrag = (long)tuple.cgIndex * (long)fragsPerGroup + item);
			result.MetadataBlockCount = 1;
			_ = FilesystemFormat;
			_ = 1;
			byte[] buffer = new byte[sb.BSize];
			using MemoryStream output = new MemoryStream(buffer);
			using BinaryWriter binaryWriter = new BinaryWriter(output);
			for (int i = 12; i < allDataBlocks.Count; i++)
			{
				if (FilesystemFormat == 1)
				{
					binaryWriter.Write((int)allDataBlocks[i]);
				}
				else
				{
					binaryWriter.Write(allDataBlocks[i]);
				}
			}
			fs.Position = num * sb.FSize;
			writer.Write(buffer);
		}
		return result;
	}

	private int AllocateAndWriteSingleIndirectBlock(FileStream fs, BinaryWriter writer, FileStream fileStream, byte[] buffer, int count, Ufs2Superblock sb, long indirectBlockFrag, int fragsPerBlock, int fragsPerGroup, int dataStartFrag, ref int nextDataFragInCg, ref int currentCg, ref long lastDataBlockFrag, int[]? perCgHighWater = null, long totalFrags = 0L, Action<long>? onDataBytesWritten = null)
	{
		_ = FilesystemFormat;
		_ = 1;
		byte[] buffer2 = new byte[sb.BSize];
		using MemoryStream output = new MemoryStream(buffer2);
		using BinaryWriter binaryWriter = new BinaryWriter(output);
		for (int i = 0; i < count; i++)
		{
			(int fragOffset, int cgIndex) tuple = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
			int item = tuple.fragOffset;
			long num = (lastDataBlockFrag = (long)tuple.cgIndex * (long)fragsPerGroup + item);
			if (FilesystemFormat == 1)
			{
				binaryWriter.Write((int)num);
			}
			else
			{
				binaryWriter.Write(num);
			}
			Array.Clear(buffer, 0, buffer.Length);
			int num2 = fileStream.Read(buffer, 0, buffer.Length);
			fs.Position = num * sb.FSize;
			writer.Write(buffer);
			onDataBytesWritten?.Invoke(num2);
		}
		fs.Position = indirectBlockFrag * sb.FSize;
		writer.Write(buffer2);
		return count;
	}

	private FileBlockAllocation AllocateAndWriteFile(FileStream fs, BinaryWriter writer, string filePath, long fileSize, Ufs2Superblock sb, int fragsPerBlock, int fragsPerGroup, int dataStartFrag, ref int nextDataFragInCg, ref int currentCg, int[]? perCgHighWater = null, long totalFrags = 0L, Action<long>? onDataBytesWritten = null)
	{
		FileBlockAllocation result = new FileBlockAllocation
		{
			DirectBlocks = new List<long>(),
			IndirectBlockFrag = 0L,
			DoubleIndirectBlockFrag = 0L,
			TripleIndirectBlockFrag = 0L,
			MetadataBlockCount = 0,
			LastDataBlockFrag = 0L
		};
		if (fileSize == 0L)
		{
			return result;
		}
		long num = (fileSize + sb.BSize - 1) / sb.BSize;
		int num2 = (int)Math.Min(num, 12L);
		int num3 = ((FilesystemFormat == 1) ? 4 : 8);
		int num4 = sb.BSize / num3;
		using FileStream fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read);
		byte[] array = new byte[sb.BSize];
		long lastDataBlockFrag = 0L;
		for (int i = 0; i < num2; i++)
		{
			(int fragOffset, int cgIndex) tuple = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
			int item = tuple.fragOffset;
			long num5 = (long)tuple.cgIndex * (long)fragsPerGroup + item;
			result.DirectBlocks.Add(num5);
			lastDataBlockFrag = num5;
			Array.Clear(array, 0, array.Length);
			int num6 = fileStream.Read(array, 0, array.Length);
			fs.Position = num5 * sb.FSize;
			writer.Write(array);
			onDataBytesWritten?.Invoke(num6);
		}
		long num7 = num - num2;
		if (num7 > 0)
		{
			int num8 = (int)Math.Min(num7, num4);
			(int fragOffset, int cgIndex) tuple2 = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
			int item2 = tuple2.fragOffset;
			long indirectBlockFrag = (result.IndirectBlockFrag = (long)tuple2.cgIndex * (long)fragsPerGroup + item2);
			result.MetadataBlockCount++;
			AllocateAndWriteSingleIndirectBlock(fs, writer, fileStream, array, num8, sb, indirectBlockFrag, fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, ref lastDataBlockFrag, perCgHighWater, totalFrags, onDataBytesWritten);
			num7 -= num8;
		}
		if (num7 > 0)
		{
			(int fragOffset, int cgIndex) tuple3 = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
			int item3 = tuple3.fragOffset;
			long num9 = (result.DoubleIndirectBlockFrag = (long)tuple3.cgIndex * (long)fragsPerGroup + item3);
			result.MetadataBlockCount++;
			int num10 = (int)((num7 + num4 - 1) / num4);
			byte[] buffer = new byte[sb.BSize];
			using MemoryStream output = new MemoryStream(buffer);
			using BinaryWriter binaryWriter = new BinaryWriter(output);
			for (int j = 0; j < num10; j++)
			{
				int num11 = (int)Math.Min(num7, num4);
				(int fragOffset, int cgIndex) tuple4 = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
				int item4 = tuple4.fragOffset;
				long num12 = (long)tuple4.cgIndex * (long)fragsPerGroup + item4;
				result.MetadataBlockCount++;
				if (FilesystemFormat == 1)
				{
					binaryWriter.Write((int)num12);
				}
				else
				{
					binaryWriter.Write(num12);
				}
				AllocateAndWriteSingleIndirectBlock(fs, writer, fileStream, array, num11, sb, num12, fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, ref lastDataBlockFrag, perCgHighWater, totalFrags, onDataBytesWritten);
				num7 -= num11;
			}
			fs.Position = num9 * sb.FSize;
			writer.Write(buffer);
		}
		if (num7 > 0)
		{
			(int fragOffset, int cgIndex) tuple5 = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
			int item5 = tuple5.fragOffset;
			long num13 = (result.TripleIndirectBlockFrag = (long)tuple5.cgIndex * (long)fragsPerGroup + item5);
			result.MetadataBlockCount++;
			long num14 = (long)num4 * (long)num4;
			int num15 = (int)Math.Min((num7 + num14 - 1) / num14, num4);
			byte[] buffer2 = new byte[sb.BSize];
			using MemoryStream output2 = new MemoryStream(buffer2);
			using BinaryWriter binaryWriter2 = new BinaryWriter(output2);
			for (int k = 0; k < num15; k++)
			{
				(int fragOffset, int cgIndex) tuple6 = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
				int item6 = tuple6.fragOffset;
				long num16 = (long)tuple6.cgIndex * (long)fragsPerGroup + item6;
				result.MetadataBlockCount++;
				if (FilesystemFormat == 1)
				{
					binaryWriter2.Write((int)num16);
				}
				else
				{
					binaryWriter2.Write(num16);
				}
				int num17 = (int)Math.Min((num7 + num4 - 1) / num4, num4);
				byte[] buffer3 = new byte[sb.BSize];
				using MemoryStream output3 = new MemoryStream(buffer3);
				using BinaryWriter binaryWriter3 = new BinaryWriter(output3);
				for (int l = 0; l < num17; l++)
				{
					int num18 = (int)Math.Min(num7, num4);
					(int fragOffset, int cgIndex) tuple7 = AllocateDataBlock(fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, sb.NumCylGroups, perCgHighWater, totalFrags);
					int item7 = tuple7.fragOffset;
					long num19 = (long)tuple7.cgIndex * (long)fragsPerGroup + item7;
					result.MetadataBlockCount++;
					if (FilesystemFormat == 1)
					{
						binaryWriter3.Write((int)num19);
					}
					else
					{
						binaryWriter3.Write(num19);
					}
					AllocateAndWriteSingleIndirectBlock(fs, writer, fileStream, array, num18, sb, num19, fragsPerBlock, fragsPerGroup, dataStartFrag, ref nextDataFragInCg, ref currentCg, ref lastDataBlockFrag, perCgHighWater, totalFrags, onDataBytesWritten);
					num7 -= num18;
				}
				fs.Position = num16 * sb.FSize;
				writer.Write(buffer3);
			}
			fs.Position = num13 * sb.FSize;
			writer.Write(buffer2);
		}
		result.LastDataBlockFrag = lastDataBlockFrag;
		return result;
	}

	private static Ufs2DirectoryEntry CreatePaddingDirEntry(int recLen)
	{
		if (recLen > 65535)
		{
			throw new ArgumentException($"Directory entry record length ({recLen}) exceeds maximum ushort value ({ushort.MaxValue}). This indicates a configuration error with DIRBLKSIZ.");
		}
		return new Ufs2DirectoryEntry
		{
			Inode = 0u,
			FileType = 0,
			NameLength = 0,
			Name = "",
			RecordLength = (ushort)recLen
		};
	}

	private void WriteDirBlocks(FileStream fs, BinaryWriter writer, List<long> blockFrags, int blockSize, int fragSize, uint selfInode, uint parentInode, List<(string name, uint inode, byte fileType)> entries)
	{
		List<(uint, byte, string)> list = new List<(uint, byte, string)>
		{
			(selfInode, 4, "."),
			(parentInode, 4, "..")
		};
		foreach (var (item, item2, item3) in entries)
		{
			list.Add((item2, item3, item));
		}
		int num = 0;
		int num2 = 512;
		for (int i = 0; i < blockFrags.Count; i++)
		{
			byte[] buffer = new byte[blockSize];
			using MemoryStream memoryStream = new MemoryStream(buffer);
			using BinaryWriter writer2 = new BinaryWriter(memoryStream);
			while (num < list.Count)
			{
				(uint, byte, string) tuple2 = list[num];
				uint item4 = tuple2.Item1;
				byte item5 = tuple2.Item2;
				string item6 = tuple2.Item3;
				bool isUfs = FilesystemFormat == 2;
				ushort num3 = Ufs2DirectoryEntry.CalculateRecordLength((byte)item6.Length, isUfs);
				int num4 = 8 + item6.Length + 1;
				if (num4 > num2)
				{
					throw new InvalidOperationException($"Directory entry '{item6}' is too large ({num4} bytes) to fit in a DIRBLKSIZ chunk ({num2} bytes). Maximum name length is {num2 - 8 - 1}.");
				}
				int num5 = (int)(memoryStream.Position % num2);
				int num6 = num2 - num5;
				if (num4 > num6)
				{
					if (memoryStream.Position + num6 >= blockSize)
					{
						break;
					}
					CreatePaddingDirEntry(num6).WriteTo(writer2);
					num5 = 0;
					num6 = num2;
				}
				if (memoryStream.Position + num4 > blockSize)
				{
					break;
				}
				bool flag = num == list.Count - 1;
				if (!flag && num + 1 < list.Count)
				{
					string item7 = list[num + 1].Item3;
					int num7 = 8 + item7.Length + 1;
					int num8 = (int)memoryStream.Position + num3;
					int num9 = num8 % num2;
					int num10 = num2 - num9;
					flag = (num7 > num10 && num9 != 0) || num8 + num7 > blockSize;
				}
				if (flag)
				{
					num5 = (int)(memoryStream.Position % num2);
					num6 = num2 - num5;
					num3 = (ushort)num6;
				}
				Ufs2DirectoryEntry ufs2DirectoryEntry = new Ufs2DirectoryEntry();
				ufs2DirectoryEntry.Inode = item4;
				ufs2DirectoryEntry.FileType = item5;
				ufs2DirectoryEntry.NameLength = (byte)item6.Length;
				ufs2DirectoryEntry.Name = item6;
				ufs2DirectoryEntry.RecordLength = num3;
				ufs2DirectoryEntry.WriteTo(writer2);
				num++;
				if (flag && num < list.Count)
				{
					if (memoryStream.Position >= blockSize)
					{
						break;
					}
				}
				else if (flag)
				{
					break;
				}
			}
			if (memoryStream.Position == 0L)
			{
				throw new InvalidOperationException("Directory block allocation error: no entries fit in block. This indicates a bug in directory size calculation.");
			}
			long position = memoryStream.Position;
			int num11 = (int)(position % num2);
			if (num11 != 0)
			{
				CreatePaddingDirEntry(num2 - num11).WriteTo(writer2);
				position = memoryStream.Position;
			}
			while (position + num2 <= blockSize)
			{
				CreatePaddingDirEntry(num2).WriteTo(writer2);
				position = memoryStream.Position;
			}
			fs.Position = blockFrags[i] * fragSize;
			writer.Write(buffer);
		}
		if (num < list.Count)
		{
			throw new InvalidOperationException($"Directory entry write error: only {num} of {list.Count} entries were written across {blockFrags.Count} block(s). " + "This indicates a bug in directory block count calculation.");
		}
	}

	private static int CalculateDirBlocksNeeded(List<(string name, uint inode, byte fileType)> entries, int blockSize, bool isUfs2)
	{
		int num = 512;
		List<(string, int, int)> list = new List<(string, int, int)>
		{
			(".", Ufs2DirectoryEntry.CalculateRecordLength(1, isUfs2), 10),
			("..", Ufs2DirectoryEntry.CalculateRecordLength(2, isUfs2), 11)
		};
		foreach (var entry in entries)
		{
			string item = entry.name;
			int item2 = Ufs2DirectoryEntry.CalculateRecordLength((byte)item.Length, isUfs2);
			int item3 = 8 + item.Length + 1;
			list.Add((item, item2, item3));
		}
		int num2 = 0;
		int num3 = 0;
		while (num3 < list.Count)
		{
			num2++;
			int num4 = 0;
			while (num3 < list.Count)
			{
				var (value, num5, num6) = list[num3];
				if (num6 > num)
				{
					throw new InvalidOperationException($"Directory entry '{value}' is too large ({num6} bytes) to fit in a DIRBLKSIZ chunk ({num} bytes). Maximum name length is {num - 8 - 1}.");
				}
				int num7 = num4 % num;
				int num8 = num - num7;
				if (num6 > num8)
				{
					num4 += num8;
					if (num4 >= blockSize)
					{
						break;
					}
					num8 = num;
				}
				if (num4 + num6 > blockSize)
				{
					break;
				}
				bool flag = num3 == list.Count - 1;
				if (!flag && num3 + 1 < list.Count)
				{
					int item4 = list[num3 + 1].Item3;
					int num9 = num4 + num5;
					int num10 = num9 % num;
					int num11 = num - num10;
					flag = (item4 > num11 && num10 != 0) || num9 + item4 > blockSize;
				}
				if (flag)
				{
					num7 = num4 % num;
					num8 = num - num7;
					num4 += num8;
				}
				else
				{
					num4 += num5;
				}
				num3++;
				if (flag && num4 >= blockSize)
				{
					break;
				}
			}
		}
		return Math.Max(1, num2);
	}

	private void WriteInodeAtPosition(FileStream fs, BinaryWriter writer, uint inodeNum, long inodeTableOffset, int inodeSize, int inodesPerGroup, int fragsPerGroup, int fragSize, int blockSize, int dataStartFrag, bool isDirectory, long size, FileBlockAllocation allocation, long timestamp, short? nlink = null, uint dirDepth = 0u)
	{
		int num = (int)(inodeNum / inodesPerGroup);
		int num2 = (int)(inodeNum % inodesPerGroup);
		long num3 = (long)num * (long)fragsPerGroup * fragSize;
		long num4;
		if (num == 0)
		{
			num4 = inodeTableOffset;
		}
		else
		{
			long num5 = inodeTableOffset / fragSize;
			num4 = num3 + num5 * fragSize;
		}
		long position = num4 + (long)num2 * (long)inodeSize;
		fs.Position = position;
		int num6 = blockSize / fragSize;
		int num7 = fragSize / 512;
		long num8 = ((size > 0) ? ((size + blockSize - 1) / blockSize) : 0);
		long num9;
		if (num8 > 12)
		{
			num9 = num8 * num6;
		}
		else
		{
			num9 = ((size > 0) ? (size / blockSize) : 0) * num6;
			long num10 = ((size > 0) ? (size % blockSize) : 0);
			if (num10 > 0)
			{
				long num11 = (num10 + fragSize - 1) / fragSize;
				num9 += num11;
			}
		}
		long num12 = (long)allocation.MetadataBlockCount * (long)num6;
		long num13 = (num9 + num12) * num7;
		short nLink = (short)(((int?)nlink) ?? ((!isDirectory) ? 1 : 2));
		if (FilesystemFormat == 1)
		{
			int num14 = (int)(timestamp & 0xFFFFFFFFu);
			Ufs1Inode ufs1Inode = new Ufs1Inode
			{
				Mode = (ushort)((isDirectory ? 16384 : 32768) | (isDirectory ? 365 : 365)),
				NLink = nLink,
				Size = size,
				Blocks = (int)num13,
				AccessTime = num14,
				ModTime = num14,
				ChangeTime = num14,
				Generation = 1
			};
			for (int i = 0; i < Math.Min(allocation.DirectBlocks.Count, 12); i++)
			{
				ufs1Inode.DirectBlocks[i] = (int)allocation.DirectBlocks[i];
			}
			if (allocation.IndirectBlockFrag != 0L)
			{
				ufs1Inode.IndirectBlocks[0] = (int)allocation.IndirectBlockFrag;
			}
			if (allocation.DoubleIndirectBlockFrag != 0L)
			{
				ufs1Inode.IndirectBlocks[1] = (int)allocation.DoubleIndirectBlockFrag;
			}
			if (allocation.TripleIndirectBlockFrag != 0L)
			{
				ufs1Inode.IndirectBlocks[2] = (int)allocation.TripleIndirectBlockFrag;
			}
			ufs1Inode.WriteTo(writer);
			return;
		}
		Ufs2Inode ufs2Inode = new Ufs2Inode
		{
			Mode = (ushort)((isDirectory ? 16384 : 32768) | (isDirectory ? 365 : 365)),
			NLink = nLink,
			BlkSize = (uint)blockSize,
			Size = size,
			Blocks = num13,
			AccessTime = timestamp,
			ModTime = timestamp,
			ChangeTime = timestamp,
			CreateTime = timestamp,
			Generation = 1,
			DirDepth = (isDirectory ? dirDepth : 0u)
		};
		for (int j = 0; j < Math.Min(allocation.DirectBlocks.Count, 12); j++)
		{
			ufs2Inode.DirectBlocks[j] = allocation.DirectBlocks[j];
		}
		if (allocation.IndirectBlockFrag != 0L)
		{
			ufs2Inode.IndirectBlocks[0] = allocation.IndirectBlockFrag;
		}
		if (allocation.DoubleIndirectBlockFrag != 0L)
		{
			ufs2Inode.IndirectBlocks[1] = allocation.DoubleIndirectBlockFrag;
		}
		if (allocation.TripleIndirectBlockFrag != 0L)
		{
			ufs2Inode.IndirectBlocks[2] = allocation.TripleIndirectBlockFrag;
		}
		ufs2Inode.WriteTo(writer);
	}

	private long ReadRootDataBlockFrag(FileStream fs, BinaryReader reader, long rootInodeOffset, int inodeSize)
	{
		fs.Position = rootInodeOffset;
		if (FilesystemFormat == 1)
		{
			return Ufs1Inode.ReadFrom(reader).DirectBlocks[0];
		}
		return Ufs2Inode.ReadFrom(reader).DirectBlocks[0];
	}

	private void UpdateInodeSize(FileStream fs, BinaryWriter writer, long inodeOffset, int inodeSize, long newSize, short nlink)
	{
		if (FilesystemFormat == 1)
		{
			fs.Position = inodeOffset + 2;
			writer.Write(nlink);
			fs.Position = inodeOffset + 8;
			writer.Write(newSize);
		}
		else
		{
			fs.Position = inodeOffset + 2;
			writer.Write(nlink);
			fs.Position = inodeOffset + 16;
			writer.Write(newSize);
		}
	}

	private void PatchCgAndSuperblock(FileStream fs, BinaryReader reader, BinaryWriter writer, Ufs2Superblock sb, uint nextInode, int newDirCount, int inodeSize, int fragsPerBlock, int fragsPerGroup, int dataStartFrag, int nextDataFragInCg, int lastCgWithData, int[] dirsPerCg, int[] perCgHighWater, HashSet<long>? tailFreeFrags = null)
	{
		long totalBlocks = sb.TotalBlocks;
		int numCylGroups = sb.NumCylGroups;
		int num = 0;
		int num2 = 1 + newDirCount;
		long num3 = 0L;
		long num4 = 0L;
		int num5 = (sb.CsSize + sb.FSize - 1) / sb.FSize;
		int num6 = (sb.CsSize + sb.BSize - 1) / sb.BSize * fragsPerBlock;
		int num7 = num6 - num5;
		byte[] array = new byte[num6 * sb.FSize];
		for (int i = 0; i < numCylGroups; i++)
		{
			long num8 = (long)i * (long)fragsPerGroup;
			long num9 = num8 * sb.FSize;
			int num10 = fragsPerGroup;
			if (i == numCylGroups - 1)
			{
				num10 = (int)(totalBlocks - num8);
			}
			int num11;
			if (i == 0)
			{
				num11 = (int)Math.Min(nextInode, (uint)sb.InodesPerGroup);
			}
			else
			{
				long num12 = (long)i * (long)sb.InodesPerGroup;
				num11 = (int)((nextInode > num12) ? Math.Min(nextInode - num12, (uint)sb.InodesPerGroup) : 0);
			}
			int num13 = sb.InodesPerGroup - num11;
			num += num13;
			int num14 = ((perCgHighWater[i] > 0) ? (perCgHighWater[i] - dataStartFrag) : 0);
			long num15 = num9 + (long)sb.CblkNo * (long)sb.FSize;
			fs.Position = num15 + 92;
			int num16 = reader.ReadInt32();
			int num17 = reader.ReadInt32();
			reader.ReadInt32();
			int num18 = reader.ReadInt32();
			int num19 = reader.ReadInt32();
			int num20 = reader.ReadInt32();
			byte[] array2 = new byte[(sb.InodesPerGroup + 7) / 8];
			for (int j = 0; j < num11; j++)
			{
				array2[j / 8] |= (byte)(1 << j % 8);
			}
			fs.Position = num15 + num16;
			writer.Write(array2);
			if (MagicForFormat == 424935705 && num11 > 0)
			{
				int num21 = sb.BSize / inodeSize;
				int val = (num11 + num21 - 1) / num21 * num21;
				val = Math.Min(val, sb.InodesPerGroup);
				fs.Position = num15 + 120;
				writer.Write(val);
			}
			int num22 = (fragsPerGroup + 7) / 8;
			byte[] array3 = new byte[num22];
			int superblockLocation = sb.SuperblockLocation;
			if (i > 0)
			{
				for (int k = 0; k < superblockLocation && k < num10; k++)
				{
					array3[k / 8] |= (byte)(1 << k % 8);
				}
			}
			for (int l = dataStartFrag + num14; l < num10; l++)
			{
				array3[l / 8] |= (byte)(1 << l % 8);
			}
			if (i == 0 && num7 > 0)
			{
				int num23 = dataStartFrag + num5;
				int num24 = dataStartFrag + num6;
				for (int m = num23; m < num24 && m < num10; m++)
				{
					array3[m / 8] |= (byte)(1 << m % 8);
				}
			}
			if (tailFreeFrags != null)
			{
				foreach (long tailFreeFrag in tailFreeFrags)
				{
					if (tailFreeFrag >= num8 && tailFreeFrag < num8 + num10)
					{
						int num25 = (int)(tailFreeFrag - num8);
						if (num25 < num22 * 8)
						{
							array3[num25 / 8] |= (byte)(1 << num25 % 8);
						}
					}
				}
			}
			fs.Position = num15 + num17;
			writer.Write(array3);
			if (sb.ContigSumSize > 0 && num20 > 0)
			{
				byte[] array4 = new byte[(num20 + 7) / 8];
				for (int n = 0; n < num20; n++)
				{
					int num26 = n * fragsPerBlock;
					bool flag = true;
					for (int num27 = 0; num27 < fragsPerBlock; num27++)
					{
						int num28 = num26 + num27;
						if (num28 >= num10)
						{
							flag = false;
							break;
						}
						int num29 = num28 / 8;
						int num30 = num28 % 8;
						if (num29 >= num22 || (array3[num29] & (1 << num30)) == 0)
						{
							flag = false;
							break;
						}
					}
					if (flag)
					{
						array4[n / 8] |= (byte)(1 << n % 8);
					}
				}
				fs.Position = num15 + num19;
				writer.Write(array4);
				int[] array5 = new int[sb.ContigSumSize + 1];
				int num31 = 0;
				for (int num32 = 0; num32 < num20; num32++)
				{
					if ((array4[num32 / 8] & (1 << num32 % 8)) != 0)
					{
						num31++;
					}
					else if (num31 != 0)
					{
						array5[Math.Min(num31, sb.ContigSumSize)]++;
						num31 = 0;
					}
				}
				if (num31 != 0)
				{
					array5[Math.Min(num31, sb.ContigSumSize)]++;
				}
				fs.Position = num15 + num18 + 4;
				for (int num33 = 1; num33 < sb.ContigSumSize + 1; num33++)
				{
					writer.Write(array5[num33]);
				}
			}
			int value = ((i < dirsPerCg.Length) ? dirsPerCg[i] : 0);
			int num34 = 0;
			int num35 = 0;
			int num36 = num10 / fragsPerBlock;
			for (int num37 = 0; num37 < num36; num37++)
			{
				int num38 = num37 * fragsPerBlock;
				bool flag2 = true;
				for (int num39 = 0; num39 < fragsPerBlock; num39++)
				{
					int num40 = num38 + num39;
					int num41 = num40 / 8;
					int num42 = num40 % 8;
					if (num41 >= num22 || (array3[num41] & (1 << num42)) == 0)
					{
						flag2 = false;
						break;
					}
				}
				if (flag2)
				{
					num34++;
				}
			}
			for (int num43 = 0; num43 < num36; num43++)
			{
				int num44 = num43 * fragsPerBlock;
				bool flag3 = true;
				int num45 = 0;
				for (int num46 = 0; num46 < fragsPerBlock; num46++)
				{
					int num47 = num44 + num46;
					int num48 = num47 / 8;
					int num49 = num47 % 8;
					if (num48 < num22 && (array3[num48] & (1 << num49)) != 0)
					{
						num45++;
					}
					else
					{
						flag3 = false;
					}
				}
				if (!flag3)
				{
					num35 += num45;
				}
			}
			int num50 = num36 * fragsPerBlock;
			for (int num51 = num50; num51 < num10; num51++)
			{
				int num52 = num51 / 8;
				int num53 = num51 % 8;
				if (num52 < num22 && (array3[num52] & (1 << num53)) != 0)
				{
					num35++;
				}
			}
			num3 += num34;
			num4 += num35;
			fs.Position = num15 + 24;
			writer.Write(value);
			writer.Write(num34);
			writer.Write(num13);
			writer.Write(num35);
			int[] array6 = new int[8];
			for (int num54 = 0; num54 < num36; num54++)
			{
				int num55 = num54 * fragsPerBlock;
				bool flag4 = true;
				for (int num56 = 0; num56 < fragsPerBlock; num56++)
				{
					int num57 = num55 + num56;
					int num58 = num57 / 8;
					int num59 = num57 % 8;
					if (num58 >= num22 || (array3[num58] & (1 << num59)) == 0)
					{
						flag4 = false;
						break;
					}
				}
				if (flag4)
				{
					continue;
				}
				int num60 = 0;
				for (int num61 = 0; num61 < fragsPerBlock; num61++)
				{
					int num62 = num55 + num61;
					int num63 = num62 / 8;
					int num64 = num62 % 8;
					if (num63 < num22 && (array3[num63] & (1 << num64)) != 0)
					{
						num60++;
						continue;
					}
					if (num60 > 0 && num60 < 8)
					{
						array6[num60]++;
					}
					num60 = 0;
				}
				if (num60 > 0 && num60 < 8)
				{
					array6[num60]++;
				}
			}
			int num65 = 0;
			for (int num66 = num50; num66 < num10; num66++)
			{
				int num67 = num66 / 8;
				int num68 = num66 % 8;
				if (num67 < num22 && (array3[num67] & (1 << num68)) != 0)
				{
					num65++;
					continue;
				}
				if (num65 > 0 && num65 < 8)
				{
					array6[num65]++;
				}
				num65 = 0;
			}
			if (num65 > 0 && num65 < 8)
			{
				array6[num65]++;
			}
			fs.Position = num15 + 52;
			for (int num69 = 0; num69 < 8; num69++)
			{
				writer.Write(array6[num69]);
			}
			int num70 = i * 16;
			if (num70 + 16 > array.Length)
			{
				continue;
			}
			using MemoryStream output = new MemoryStream(array, num70, 16, writable: true);
			using BinaryWriter binaryWriter = new BinaryWriter(output);
			binaryWriter.Write(value);
			binaryWriter.Write(num34);
			binaryWriter.Write(num13);
			binaryWriter.Write(num35);
		}
		fs.Position = sb.CsAddr * sb.FSize;
		writer.Write(array);
		sb.FreeBlocks = num3;
		sb.FreeFragments = num4;
		sb.FreeInodes = num;
		sb.Directories = num2;
		byte[] array7 = SerializeSuperblock(sb);
		fs.Position = 65536L;
		fs.Write(array7, 0, array7.Length);
		for (int num71 = 1; num71 < numCylGroups; num71++)
		{
			long num72 = (long)num71 * (long)fragsPerGroup * sb.FSize;
			long num73 = num72 + (long)sb.SuperblockLocation * (long)sb.FSize;
			int num74 = fragsPerGroup;
			if (num71 == numCylGroups - 1)
			{
				num74 = (int)(totalBlocks - (long)num71 * (long)fragsPerGroup);
			}
			if (num73 + 8192 <= num72 + (long)num74 * (long)sb.FSize)
			{
				fs.Position = num73;
				fs.Write(array7, 0, array7.Length);
			}
		}
	}

	private static long AlignUp(long value, int alignment)
	{
		return (value + alignment - 1) / alignment * alignment;
	}

	private static long AlignUp(long value, long alignment)
	{
		return (value + alignment - 1) / alignment * alignment;
	}

	private static int AlignUpInt(int value, int alignment)
	{
		return (value + alignment - 1) / alignment * alignment;
	}

	private static bool IsPowerOfTwo(int value)
	{
		if (value > 0)
		{
			return (value & (value - 1)) == 0;
		}
		return false;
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
