using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UFS2Tool;

public class Ufs2Image : IDisposable
{
	public sealed class FindResult(string path, byte fileType, uint inode, long size)
	{
		public string Path { get; } = path;

		public byte FileType { get; } = fileType;

		public uint Inode { get; } = inode;

		public long Size { get; } = size;
	}

	public sealed class DiskUsageEntry(string path, long bytes, long blocks, bool isDirectory)
	{
		public string Path { get; } = path;

		public long Bytes { get; } = bytes;

		public long Blocks { get; } = blocks;

		public bool IsDirectory { get; } = isDirectory;
	}

	public class FsckResult
	{
		public bool Clean { get; set; } = true;

		public bool Modified { get; set; }

		public int Files { get; set; }

		public int Directories { get; set; }

		public long UsedBlocks { get; set; }

		public long FreeBlocks { get; set; }

		public long UsedInodes { get; set; }

		public long FreeInodes { get; set; }

		public double Fragmentation { get; set; }

		public List<string> Messages { get; } = new List<string>();

		public List<string> Warnings { get; } = new List<string>();

		public List<string> Errors { get; } = new List<string>();
	}

	private Stream _stream;

	private BinaryReader _reader;

	private BinaryWriter? _writer;

	private readonly bool _leaveOpen;

	private BinaryWriter Writer => _writer ?? throw new InvalidOperationException("Image is read-only.");

	public Ufs2Superblock Superblock { get; private set; }

	public string ImagePath { get; }

	public bool IsReadOnly { get; }

	public TextWriter? Output { get; set; }

	public Ufs2Image(string imagePath, bool readOnly = false)
		: this(imagePath, readOnly, -1L)
	{
	}

	public Ufs2Image(string imagePath, bool readOnly, long altSuperblockSector)
	{
		ImagePath = imagePath;
		IsReadOnly = readOnly;
		_stream = new FileStream(imagePath, FileMode.Open, readOnly ? FileAccess.Read : FileAccess.ReadWrite);
		_reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);
		if (!readOnly)
		{
			_writer = new BinaryWriter(_stream, Encoding.UTF8, leaveOpen: true);
		}
		try
		{
			long offset = ((altSuperblockSector >= 0) ? (altSuperblockSector * 512) : 65536);
			ReadSuperblock(offset);
		}
		catch
		{
			_writer?.Dispose();
			_reader.Dispose();
			_stream.Dispose();
			throw;
		}
	}

	public Ufs2Image(Stream stream, string imageName, bool leaveOpen = false, long altSuperblockSector = -1L)
	{
		ArgumentNullException.ThrowIfNull(stream, "stream");
		if (!stream.CanRead || !stream.CanSeek)
		{
			throw new ArgumentException("The UFS image stream must be readable and seekable.", "stream");
		}
		_stream = stream;
		_leaveOpen = leaveOpen;
		ImagePath = imageName;
		IsReadOnly = true;
		_reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);
		try
		{
			long offset = ((altSuperblockSector >= 0) ? (altSuperblockSector * 512) : 65536);
			ReadSuperblock(offset);
		}
		catch
		{
			_reader.Dispose();
			if (!_leaveOpen)
			{
				_stream.Dispose();
			}
			throw;
		}
	}

	private void ReadSuperblock(long offset = 65536L)
	{
		if (offset < 0 || offset + 8192 > _stream.Length)
		{
			throw new InvalidDataException($"Superblock offset {offset} is outside the image bounds ({_stream.Length} bytes).");
		}
		_stream.Position = offset;
		Superblock = Ufs2Superblock.ReadFrom(_reader);
		if (!Superblock.IsValid)
		{
			throw new InvalidDataException($"Invalid UFS superblock at offset {offset}. Magic: 0x{Superblock.Magic:X8}, Expected: 0x{424935705:X8} (UFS2) or 0x{72020:X8} (UFS1)");
		}
	}

	public Ufs2Inode ReadInode(uint inodeNumber)
	{
		long num = (long)Superblock.NumCylGroups * (long)Superblock.InodesPerGroup;
		if (inodeNumber >= num)
		{
			throw new ArgumentOutOfRangeException("inodeNumber", $"Inode number {inodeNumber} exceeds total inodes ({num}).");
		}
		int num2 = (int)(inodeNumber / Superblock.InodesPerGroup);
		int num3 = (int)(inodeNumber % Superblock.InodesPerGroup);
		int num4 = (Superblock.IsUfs1 ? 128 : 256);
		long num5 = (long)num2 * (long)Superblock.CylGroupSize * Superblock.FSize + (long)Superblock.IblkNo * (long)Superblock.FSize + (long)num3 * (long)num4;
		if (num5 < 0 || num5 + num4 > _stream.Length)
		{
			throw new InvalidOperationException($"Inode {inodeNumber} offset {num5} is outside the image bounds ({_stream.Length} bytes).");
		}
		_stream.Position = num5;
		if (Superblock.IsUfs1)
		{
			return ConvertUfs1ToUfs2Inode(Ufs1Inode.ReadFrom(_reader));
		}
		return Ufs2Inode.ReadFrom(_reader);
	}

	private static Ufs2Inode ConvertUfs1ToUfs2Inode(Ufs1Inode ufs1)
	{
		Ufs2Inode ufs2Inode = new Ufs2Inode
		{
			Mode = ufs1.Mode,
			NLink = ufs1.NLink,
			Uid = ufs1.Uid,
			Gid = ufs1.Gid,
			Size = ufs1.Size,
			Blocks = ufs1.Blocks,
			AccessTime = ufs1.AccessTime,
			ModTime = ufs1.ModTime,
			ChangeTime = ufs1.ChangeTime,
			ATimeNsec = ufs1.ATimeNsec,
			MTimeNsec = ufs1.MTimeNsec,
			CTimeNsec = ufs1.CTimeNsec,
			Generation = ufs1.Generation,
			Flags = ufs1.Flags,
			DirDepth = ufs1.DirDepth
		};
		for (int i = 0; i < 12; i++)
		{
			ufs2Inode.DirectBlocks[i] = ufs1.DirectBlocks[i];
		}
		for (int j = 0; j < 3; j++)
		{
			ufs2Inode.IndirectBlocks[j] = ufs1.IndirectBlocks[j];
		}
		return ufs2Inode;
	}

	public List<Ufs2DirectoryEntry> ListDirectory(uint dirInodeNumber)
	{
		Ufs2Inode ufs2Inode = ReadInode(dirInodeNumber);
		if (!ufs2Inode.IsDirectory)
		{
			throw new InvalidOperationException($"Inode {dirInodeNumber} is not a directory.");
		}
		List<Ufs2DirectoryEntry> list = new List<Ufs2DirectoryEntry>();
		long num = ufs2Inode.Size;
		for (int i = 0; i < 12; i++)
		{
			if (num <= 0)
			{
				break;
			}
			if (ufs2Inode.DirectBlocks[i] == 0L)
			{
				continue;
			}
			long position = ufs2Inode.DirectBlocks[i] * Superblock.FSize;
			_stream.Position = position;
			long num2 = Math.Min(num, Superblock.BSize);
			long num3 = _stream.Position + num2;
			while (_stream.Position < num3)
			{
				Ufs2DirectoryEntry ufs2DirectoryEntry = Ufs2DirectoryEntry.ReadFrom(_reader);
				if (ufs2DirectoryEntry.RecordLength == 0)
				{
					break;
				}
				if (ufs2DirectoryEntry.Inode != 0)
				{
					list.Add(ufs2DirectoryEntry);
				}
				num -= ufs2DirectoryEntry.RecordLength;
			}
		}
		if (num > 0 && ufs2Inode.IndirectBlocks[0] != 0L)
		{
			num = ReadDirectoryIndirectBlock(ufs2Inode.IndirectBlocks[0], list, num);
		}
		return list;
	}

	private long ReadDirectoryIndirectBlock(long indirectBlockFrag, List<Ufs2DirectoryEntry> entries, long remaining)
	{
		long num = indirectBlockFrag * Superblock.FSize;
		_stream.Position = num;
		int num2 = (Superblock.IsUfs1 ? 4 : 8);
		int num3 = Superblock.BSize / num2;
		for (int i = 0; i < num3; i++)
		{
			if (remaining <= 0)
			{
				break;
			}
			_stream.Position = num + (long)i * (long)num2;
			long num4 = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
			if (num4 == 0L)
			{
				continue;
			}
			long position = num4 * Superblock.FSize;
			_stream.Position = position;
			long num5 = Math.Min(remaining, Superblock.BSize);
			long num6 = _stream.Position + num5;
			while (_stream.Position < num6)
			{
				Ufs2DirectoryEntry ufs2DirectoryEntry = Ufs2DirectoryEntry.ReadFrom(_reader);
				if (ufs2DirectoryEntry.RecordLength == 0)
				{
					break;
				}
				if (ufs2DirectoryEntry.Inode != 0)
				{
					entries.Add(ufs2DirectoryEntry);
				}
				remaining -= ufs2DirectoryEntry.RecordLength;
			}
		}
		return remaining;
	}

	public List<Ufs2DirectoryEntry> ListRoot()
	{
		return ListDirectory(2u);
	}

	public byte[] ReadFile(uint inodeNumber)
	{
		Ufs2Inode ufs2Inode = ReadInode(inodeNumber);
		if (!ufs2Inode.IsRegularFile && !ufs2Inode.IsSymlink)
		{
			throw new InvalidOperationException($"Inode {inodeNumber} is not a regular file or symlink.");
		}
		if (ufs2Inode.Size > int.MaxValue)
		{
			throw new InvalidOperationException($"File too large to read into memory ({ufs2Inode.Size:N0} bytes exceeds {int.MaxValue:N0} byte limit).");
		}
		byte[] array = new byte[ufs2Inode.Size];
		long num = 0L;
		for (int i = 0; i < 12; i++)
		{
			if (num >= ufs2Inode.Size)
			{
				break;
			}
			long num2 = Math.Min(Superblock.BSize, ufs2Inode.Size - num);
			if (ufs2Inode.DirectBlocks[i] == 0L)
			{
				num += num2;
				continue;
			}
			long position = ufs2Inode.DirectBlocks[i] * Superblock.FSize;
			_stream.Position = position;
			ReadFully(array, (int)num, (int)num2);
			num += num2;
		}
		if (num < ufs2Inode.Size && ufs2Inode.IndirectBlocks[0] != 0L)
		{
			num = ReadIndirectBlock(ufs2Inode.IndirectBlocks[0], array, num, ufs2Inode.Size);
		}
		if (num < ufs2Inode.Size && ufs2Inode.IndirectBlocks[1] != 0L)
		{
			num = ReadDoubleIndirectBlock(ufs2Inode.IndirectBlocks[1], array, num, ufs2Inode.Size);
		}
		if (num < ufs2Inode.Size && ufs2Inode.IndirectBlocks[2] != 0L)
		{
			num = ReadTripleIndirectBlock(ufs2Inode.IndirectBlocks[2], array, num, ufs2Inode.Size);
		}
		return array;
	}

	private long ReadIndirectBlock(long indirectBlockFrag, byte[] data, long offset, long fileSize)
	{
		long num = indirectBlockFrag * Superblock.FSize;
		_stream.Position = num;
		int num2 = (Superblock.IsUfs1 ? 4 : 8);
		int num3 = Superblock.BSize / num2;
		for (int i = 0; i < num3; i++)
		{
			if (offset >= fileSize)
			{
				break;
			}
			long num4 = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
			if (num4 == 0L)
			{
				offset += Math.Min(Superblock.BSize, fileSize - offset);
				continue;
			}
			long position = num4 * Superblock.FSize;
			_stream.Position = position;
			int num5 = (int)Math.Min(Superblock.BSize, fileSize - offset);
			ReadFully(data, (int)offset, num5);
			offset += num5;
			_stream.Position = num + (long)(i + 1) * (long)num2;
		}
		return offset;
	}

	private long ReadDoubleIndirectBlock(long doubleIndirectBlockFrag, byte[] data, long offset, long fileSize)
	{
		long num = doubleIndirectBlockFrag * Superblock.FSize;
		_stream.Position = num;
		int num2 = (Superblock.IsUfs1 ? 4 : 8);
		int num3 = Superblock.BSize / num2;
		for (int i = 0; i < num3; i++)
		{
			if (offset >= fileSize)
			{
				break;
			}
			long num4 = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
			if (num4 == 0L)
			{
				offset = Math.Min(offset + (long)num3 * (long)Superblock.BSize, fileSize);
				continue;
			}
			offset = ReadIndirectBlock(num4, data, offset, fileSize);
			_stream.Position = num + (long)(i + 1) * (long)num2;
		}
		return offset;
	}

	private long ReadTripleIndirectBlock(long tripleIndirectBlockFrag, byte[] data, long offset, long fileSize)
	{
		long num = tripleIndirectBlockFrag * Superblock.FSize;
		_stream.Position = num;
		int num2 = (Superblock.IsUfs1 ? 4 : 8);
		int num3 = Superblock.BSize / num2;
		for (int i = 0; i < num3; i++)
		{
			if (offset >= fileSize)
			{
				break;
			}
			long num4 = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
			if (num4 == 0L)
			{
				offset = Math.Min(offset + (long)num3 * (long)num3 * Superblock.BSize, fileSize);
				continue;
			}
			offset = ReadDoubleIndirectBlock(num4, data, offset, fileSize);
			_stream.Position = num + (long)(i + 1) * (long)num2;
		}
		return offset;
	}

	public void WriteSuperblock()
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot write superblock: image is opened read-only.");
		}
		_stream.Position = 65536L;
		Superblock.WriteTo(Writer);
		Writer.Flush();
	}

	public void WriteSuperblockToAll()
	{
		WriteSuperblock();
		for (int i = 1; i < Superblock.NumCylGroups; i++)
		{
			long num = (long)i * (long)Superblock.CylGroupSize * Superblock.FSize;
			long num2 = num + (long)Superblock.SuperblockLocation * (long)Superblock.FSize;
			int num3 = Superblock.CylGroupSize;
			if (i == Superblock.NumCylGroups - 1)
			{
				num3 = (int)(Superblock.TotalBlocks - (long)i * (long)Superblock.CylGroupSize);
			}
			if (num2 + 8192 <= num + (long)num3 * (long)Superblock.FSize)
			{
				_stream.Position = num2;
				Superblock.WriteTo(Writer);
			}
		}
		Writer.Flush();
	}

	public string GetInfo()
	{
		string text = (Superblock.IsUfs1 ? "UFS1" : "UFS2");
		List<string> list = new List<string>();
		if ((Superblock.Flags & 2) != 0)
		{
			list.Add("SOFTUPDATES");
		}
		if ((Superblock.Flags & 8) != 0)
		{
			list.Add("SUJ");
		}
		if ((Superblock.Flags & 0x40) != 0)
		{
			list.Add("GJOURNAL");
		}
		if ((Superblock.Flags & 0x20) != 0)
		{
			list.Add("MULTILABEL");
		}
		if ((Superblock.Flags & 0x400) != 0)
		{
			list.Add("TRIM");
		}
		string value = ((list.Count > 0) ? string.Join(", ", list) : "none");
		string value2 = ((Superblock.Optimization == 1) ? "space" : "time");
		return $"{text} Filesystem Image: {ImagePath}\r\nMagic: 0x{Superblock.Magic:X8} ({(Superblock.IsValid ? ("Valid " + text) : "INVALID")})\r\nBlock Size: {Superblock.BSize} bytes\r\nFragment Size: {Superblock.FSize} bytes\r\nCylinder Groups: {Superblock.NumCylGroups}\r\nInodes Per Group: {Superblock.InodesPerGroup}\r\nTotal Fragments: {Superblock.TotalBlocks}\r\nTotal Size: {Superblock.TotalBlocks * Superblock.FSize / 1048576} MB\r\nFree Blocks: {Superblock.FreeBlocks}\r\nFree Inodes: {Superblock.FreeInodes}\r\nDirectories: {Superblock.Directories}\r\nVolume Name: {Superblock.VolumeName}\r\nMin Free: {Superblock.MinFreePercent}%\r\nOptimization: {value2}\r\nFlags: {value}\r\nLast Modified: {DateTimeOffset.FromUnixTimeSeconds(Superblock.Time):u}";
	}

	public string GetStat(string fsPath)
	{
		uint num = ResolvePath(fsPath);
		Ufs2Inode ufs2Inode = ReadInode(num);
		string value = (ufs2Inode.Mode & 0xF000) switch
		{
			16384 => "Directory", 
			32768 => "Regular File", 
			40960 => "Symbolic Link", 
			4096 => "FIFO", 
			8192 => "Character Device", 
			24576 => "Block Device", 
			49152 => "Socket", 
			_ => "Unknown", 
		};
		ushort num2 = (ushort)(ufs2Inode.Mode & 0xFFF);
		string value2 = FormatSymbolicMode(ufs2Inode.Mode);
		string value3 = ((ufs2Inode.AccessTime != 0L) ? DateTimeOffset.FromUnixTimeSeconds(ufs2Inode.AccessTime).ToString("u") : "-");
		string value4 = ((ufs2Inode.ModTime != 0L) ? DateTimeOffset.FromUnixTimeSeconds(ufs2Inode.ModTime).ToString("u") : "-");
		string value5 = ((ufs2Inode.ChangeTime != 0L) ? DateTimeOffset.FromUnixTimeSeconds(ufs2Inode.ChangeTime).ToString("u") : "-");
		string value6 = ((ufs2Inode.CreateTime != 0L) ? DateTimeOffset.FromUnixTimeSeconds(ufs2Inode.CreateTime).ToString("u") : "-");
		int num3 = 0;
		for (int i = 0; i < 12; i++)
		{
			if (ufs2Inode.DirectBlocks[i] != 0L)
			{
				num3++;
			}
		}
		int num4 = 0;
		for (int j = 0; j < 3; j++)
		{
			if (ufs2Inode.IndirectBlocks[j] != 0L)
			{
				num4++;
			}
		}
		return $"  File: {fsPath}\r\n  Type: {value}\r\n Inode: {num}\r\n  Mode: ({Convert.ToString(num2, 8).PadLeft(4, '0')}/{value2})\r\n Links: {ufs2Inode.NLink}\r\n   Uid: {ufs2Inode.Uid}\r\n   Gid: {ufs2Inode.Gid}\r\n  Size: {ufs2Inode.Size}\r\nBlocks: {ufs2Inode.Blocks}\r\nBlkSiz: {ufs2Inode.BlkSize}\r\nAccess: {value3}\r\nModify: {value4}\r\nChange: {value5}\r\n Birth: {value6}\r\nDirect: {num3}/{12} blocks\r\nIndrct: {num4}/{3} blocks";
	}

	public List<FindResult> Find(string namePattern, string startPath = "/", string? typeFilter = null)
	{
		uint dirInodeNumber = ResolvePath(startPath);
		List<FindResult> list = new List<FindResult>();
		FindRecursive(dirInodeNumber, (startPath == "/") ? "" : startPath, namePattern, typeFilter, list);
		return list;
	}

	private void FindRecursive(uint dirInodeNumber, string currentPath, string namePattern, string? typeFilter, List<FindResult> results)
	{
		foreach (Ufs2DirectoryEntry item in ListDirectory(dirInodeNumber))
		{
			if (!(item.Name == ".") && !(item.Name == ".."))
			{
				string text = currentPath + "/" + item.Name;
				bool flag = string.IsNullOrEmpty(typeFilter);
				if (!flag)
				{
					flag = typeFilter switch
					{
						"f" => item.FileType == 8, 
						"d" => item.FileType == 4, 
						"l" => item.FileType == 10, 
						_ => true, 
					};
				}
				if (flag && GlobMatch(namePattern, item.Name))
				{
					Ufs2Inode ufs2Inode = ReadInode(item.Inode);
					results.Add(new FindResult(text, item.FileType, item.Inode, ufs2Inode.Size));
				}
				if (item.FileType == 4)
				{
					FindRecursive(item.Inode, text, namePattern, typeFilter, results);
				}
			}
		}
	}

	public List<DiskUsageEntry> DiskUsage(string fsPath = "/", int maxDepth = -1, bool summaryOnly = false)
	{
		uint num = ResolvePath(fsPath);
		Ufs2Inode ufs2Inode = ReadInode(num);
		string text = ((fsPath == "/") ? "/" : fsPath.TrimEnd('/'));
		List<DiskUsageEntry> list = new List<DiskUsageEntry>();
		if (ufs2Inode.IsDirectory)
		{
			DiskUsageRecursive(num, text, 0, maxDepth, summaryOnly, list);
		}
		else
		{
			long blocks = ufs2Inode.Blocks;
			list.Add(new DiskUsageEntry(text, ufs2Inode.Size, blocks, isDirectory: false));
		}
		return list;
	}

	private (long bytes, long blocks) DiskUsageRecursive(uint dirInodeNumber, string currentPath, int currentDepth, int maxDepth, bool summaryOnly, List<DiskUsageEntry> results)
	{
		List<Ufs2DirectoryEntry> list = ListDirectory(dirInodeNumber);
		Ufs2Inode ufs2Inode = ReadInode(dirInodeNumber);
		long num = 0L;
		long num2 = ufs2Inode.Blocks;
		foreach (Ufs2DirectoryEntry item3 in list)
		{
			if (!(item3.Name == ".") && !(item3.Name == ".."))
			{
				string currentPath2 = ((currentPath == "/") ? ("/" + item3.Name) : (currentPath + "/" + item3.Name));
				Ufs2Inode ufs2Inode2 = ReadInode(item3.Inode);
				if (item3.FileType == 4)
				{
					(long bytes, long blocks) tuple = DiskUsageRecursive(item3.Inode, currentPath2, currentDepth + 1, maxDepth, summaryOnly, results);
					long item = tuple.bytes;
					long item2 = tuple.blocks;
					num += item;
					num2 += item2;
				}
				else
				{
					num += ufs2Inode2.Size;
					num2 += ufs2Inode2.Blocks;
				}
			}
		}
		if (summaryOnly)
		{
			if (currentDepth == 0)
			{
				results.Add(new DiskUsageEntry(currentPath, num, num2, isDirectory: true));
			}
		}
		else if (maxDepth < 0 || currentDepth <= maxDepth)
		{
			results.Add(new DiskUsageEntry(currentPath, num, num2, isDirectory: true));
		}
		return (bytes: num, blocks: num2);
	}

	private static bool GlobMatch(string pattern, string text)
	{
		int i = 0;
		int num = 0;
		int num2 = -1;
		int num3 = -1;
		while (num < text.Length)
		{
			if (i < pattern.Length && (pattern[i] == '?' || char.ToLowerInvariant(pattern[i]) == char.ToLowerInvariant(text[num])))
			{
				i++;
				num++;
				continue;
			}
			if (i < pattern.Length && pattern[i] == '*')
			{
				num2 = i;
				num3 = num;
				i++;
				continue;
			}
			if (num2 >= 0)
			{
				i = num2 + 1;
				num3++;
				num = num3;
				continue;
			}
			return false;
		}
		for (; i < pattern.Length && pattern[i] == '*'; i++)
		{
		}
		return i == pattern.Length;
	}

	private static string FormatSymbolicMode(ushort mode)
	{
		return string.Create(10, ((mode & 0xF000) switch
		{
			16384 => 'd', 
			32768 => '-', 
			40960 => 'l', 
			4096 => 'p', 
			8192 => 'c', 
			24576 => 'b', 
			49152 => 's', 
			_ => '?', 
		}, mode), delegate(Span<char> span, (char typeChar, ushort mode) state)
		{
			span[0] = state.typeChar;
			span[1] = (((state.mode & 0x100) != 0) ? 'r' : '-');
			span[2] = (((state.mode & 0x80) != 0) ? 'w' : '-');
			span[3] = (((state.mode & 0x40) != 0) ? 'x' : '-');
			span[4] = (((state.mode & 0x20) != 0) ? 'r' : '-');
			span[5] = (((state.mode & 0x10) != 0) ? 'w' : '-');
			span[6] = (((state.mode & 8) != 0) ? 'x' : '-');
			span[7] = (((state.mode & 4) != 0) ? 'r' : '-');
			span[8] = (((state.mode & 2) != 0) ? 'w' : '-');
			span[9] = (((state.mode & 1) != 0) ? 'x' : '-');
		});
	}

	public uint ResolvePath(string path)
	{
		path = path.Trim('/');
		if (string.IsNullOrEmpty(path))
		{
			return 2u;
		}
		string[] array = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
		uint num = 2u;
		string[] array2 = array;
		foreach (string part in array2)
		{
			num = (ListDirectory(num).Find((Ufs2DirectoryEntry e) => e.Name == part) ?? throw new FileNotFoundException($"Path component '{part}' not found in inode {num}.")).Inode;
		}
		return num;
	}

	public void ExtractFile(uint inodeNumber, string outputPath)
	{
		byte[] bytes = ReadFile(inodeNumber);
		string directoryName = Path.GetDirectoryName(outputPath);
		if (!string.IsNullOrEmpty(directoryName))
		{
			Directory.CreateDirectory(directoryName);
		}
		File.WriteAllBytes(outputPath, bytes);
	}

	public void ExtractToDirectory(uint dirInodeNumber, string outputDir)
	{
		Directory.CreateDirectory(outputDir);
		foreach (Ufs2DirectoryEntry item in ListDirectory(dirInodeNumber))
		{
			if (item.Name == "." || item.Name == "..")
			{
				continue;
			}
			string text = Path.Combine(outputDir, item.Name);
			if (item.FileType == 4)
			{
				ExtractToDirectory(item.Inode, text);
			}
			else if (item.FileType == 8)
			{
				ExtractFile(item.Inode, text);
			}
			else if (item.FileType == 10)
			{
				Ufs2Inode ufs2Inode = ReadInode(item.Inode);
				if (ufs2Inode.Size > 0 && ufs2Inode.Size < Superblock.BSize)
				{
					byte[] bytes = ReadFile(item.Inode);
					string contents = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
					File.WriteAllText(text, contents);
				}
			}
		}
	}

	public void Extract(string fsPath, string outputDir)
	{
		uint num = ResolvePath(fsPath);
		Ufs2Inode ufs2Inode = ReadInode(num);
		if (ufs2Inode.IsDirectory)
		{
			ExtractToDirectory(num, outputDir);
			return;
		}
		if (ufs2Inode.IsRegularFile)
		{
			string fileName = Path.GetFileName(fsPath.TrimEnd('/'));
			if (string.IsNullOrEmpty(fileName))
			{
				throw new InvalidOperationException("Cannot determine file name from the given path.");
			}
			string outputPath = Path.Combine(outputDir, fileName);
			Directory.CreateDirectory(outputDir);
			ExtractFile(num, outputPath);
			return;
		}
		throw new InvalidOperationException($"Cannot extract inode {num}: unsupported file type (mode=0x{ufs2Inode.Mode:X4}).");
	}

	public void WriteInode(uint inodeNumber, Ufs2Inode inode)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot write inode: image is opened read-only.");
		}
		long num = (long)Superblock.NumCylGroups * (long)Superblock.InodesPerGroup;
		if (inodeNumber >= num)
		{
			throw new ArgumentOutOfRangeException("inodeNumber", $"Inode number {inodeNumber} exceeds total inodes ({num}).");
		}
		int num2 = (int)(inodeNumber / Superblock.InodesPerGroup);
		int num3 = (int)(inodeNumber % Superblock.InodesPerGroup);
		int num4 = (Superblock.IsUfs1 ? 128 : 256);
		long position = (long)num2 * (long)Superblock.CylGroupSize * Superblock.FSize + (long)Superblock.IblkNo * (long)Superblock.FSize + (long)num3 * (long)num4;
		_stream.Position = position;
		if (Superblock.IsUfs1)
		{
			ConvertUfs2ToUfs1Inode(inode).WriteTo(Writer);
		}
		else
		{
			inode.WriteTo(Writer);
		}
		Writer.Flush();
	}

	private static Ufs1Inode ConvertUfs2ToUfs1Inode(Ufs2Inode ufs2)
	{
		if (ufs2.Blocks > int.MaxValue)
		{
			throw new OverflowException($"Block count {ufs2.Blocks} exceeds UFS1 32-bit limit.");
		}
		for (int i = 0; i < 12; i++)
		{
			if (ufs2.DirectBlocks[i] > int.MaxValue)
			{
				throw new OverflowException($"Direct block pointer {ufs2.DirectBlocks[i]} exceeds UFS1 32-bit limit.");
			}
		}
		for (int j = 0; j < 3; j++)
		{
			if (ufs2.IndirectBlocks[j] > int.MaxValue)
			{
				throw new OverflowException($"Indirect block pointer {ufs2.IndirectBlocks[j]} exceeds UFS1 32-bit limit.");
			}
		}
		Ufs1Inode ufs1Inode = new Ufs1Inode
		{
			Mode = ufs2.Mode,
			NLink = ufs2.NLink,
			Uid = ufs2.Uid,
			Gid = ufs2.Gid,
			Size = ufs2.Size,
			Blocks = (int)ufs2.Blocks,
			AccessTime = (int)ufs2.AccessTime,
			ModTime = (int)ufs2.ModTime,
			ChangeTime = (int)ufs2.ChangeTime,
			ATimeNsec = ufs2.ATimeNsec,
			MTimeNsec = ufs2.MTimeNsec,
			CTimeNsec = ufs2.CTimeNsec,
			Generation = ufs2.Generation,
			Flags = ufs2.Flags,
			DirDepth = ufs2.DirDepth
		};
		for (int k = 0; k < 12; k++)
		{
			ufs1Inode.DirectBlocks[k] = (int)ufs2.DirectBlocks[k];
		}
		for (int l = 0; l < 3; l++)
		{
			ufs1Inode.IndirectBlocks[l] = (int)ufs2.IndirectBlocks[l];
		}
		return ufs1Inode;
	}

	private long WriteToExistingBlocks(Ufs2Inode inode, byte[] newData, long newSize)
	{
		long num = 0L;
		for (int i = 0; i < 12; i++)
		{
			if (num >= newSize)
			{
				break;
			}
			if (inode.DirectBlocks[i] == 0L)
			{
				break;
			}
			long position = inode.DirectBlocks[i] * Superblock.FSize;
			_stream.Position = position;
			int num2 = (int)Math.Min(Superblock.BSize, newSize - num);
			byte[] array = new byte[Superblock.BSize];
			Array.Copy(newData, num, array, 0L, num2);
			_stream.Write(array, 0, array.Length);
			num += num2;
		}
		if (num < newSize && inode.IndirectBlocks[0] != 0L)
		{
			num = WriteIndirectBlock(inode.IndirectBlocks[0], newData, num, newSize);
		}
		if (num < newSize && inode.IndirectBlocks[1] != 0L)
		{
			num = WriteDoubleIndirectBlock(inode.IndirectBlocks[1], newData, num, newSize);
		}
		if (num < newSize && inode.IndirectBlocks[2] != 0L)
		{
			num = WriteTripleIndirectBlock(inode.IndirectBlocks[2], newData, num, newSize);
		}
		return num;
	}

	private long WriteIndirectBlock(long indirectBlockFrag, byte[] data, long offset, long dataSize)
	{
		long position = indirectBlockFrag * Superblock.FSize;
		_stream.Position = position;
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		long[] array = new long[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		}
		for (int j = 0; j < num2; j++)
		{
			if (offset >= dataSize)
			{
				break;
			}
			if (array[j] == 0L)
			{
				break;
			}
			long position2 = array[j] * Superblock.FSize;
			_stream.Position = position2;
			int num3 = (int)Math.Min(Superblock.BSize, dataSize - offset);
			byte[] array2 = new byte[Superblock.BSize];
			Array.Copy(data, offset, array2, 0L, num3);
			_stream.Write(array2, 0, array2.Length);
			offset += num3;
		}
		return offset;
	}

	private long WriteDoubleIndirectBlock(long doubleIndirectBlockFrag, byte[] data, long offset, long dataSize)
	{
		long position = doubleIndirectBlockFrag * Superblock.FSize;
		_stream.Position = position;
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		long[] array = new long[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		}
		for (int j = 0; j < num2; j++)
		{
			if (offset >= dataSize)
			{
				break;
			}
			if (array[j] == 0L)
			{
				break;
			}
			offset = WriteIndirectBlock(array[j], data, offset, dataSize);
		}
		return offset;
	}

	private long WriteTripleIndirectBlock(long tripleIndirectBlockFrag, byte[] data, long offset, long dataSize)
	{
		long position = tripleIndirectBlockFrag * Superblock.FSize;
		_stream.Position = position;
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		long[] array = new long[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		}
		for (int j = 0; j < num2; j++)
		{
			if (offset >= dataSize)
			{
				break;
			}
			if (array[j] == 0L)
			{
				break;
			}
			offset = WriteDoubleIndirectBlock(array[j], data, offset, dataSize);
		}
		return offset;
	}

	private long CountAllocatedBlocks(Ufs2Inode inode)
	{
		long num = 0L;
		for (int i = 0; i < 12; i++)
		{
			if (inode.DirectBlocks[i] != 0L)
			{
				num++;
			}
		}
		if (inode.IndirectBlocks[0] != 0L)
		{
			num += CountIndirectBlocks(inode.IndirectBlocks[0]);
		}
		if (inode.IndirectBlocks[1] != 0L)
		{
			num += CountDoubleIndirectBlocks(inode.IndirectBlocks[1]);
		}
		if (inode.IndirectBlocks[2] != 0L)
		{
			num += CountTripleIndirectBlocks(inode.IndirectBlocks[2]);
		}
		return num;
	}

	private long CountIndirectBlocks(long indirectBlockFrag)
	{
		long position = indirectBlockFrag * Superblock.FSize;
		_stream.Position = position;
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		long num3 = 0L;
		for (int i = 0; i < num2; i++)
		{
			if ((Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64()) != 0L)
			{
				num3++;
			}
		}
		return num3;
	}

	private long CountDoubleIndirectBlocks(long doubleIndirectBlockFrag)
	{
		long position = doubleIndirectBlockFrag * Superblock.FSize;
		_stream.Position = position;
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		long num3 = 0L;
		long[] array = new long[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		}
		for (int j = 0; j < num2; j++)
		{
			if (array[j] != 0L)
			{
				num3 += CountIndirectBlocks(array[j]);
			}
		}
		return num3;
	}

	private long CountTripleIndirectBlocks(long tripleIndirectBlockFrag)
	{
		long position = tripleIndirectBlockFrag * Superblock.FSize;
		_stream.Position = position;
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		long num3 = 0L;
		long[] array = new long[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		}
		for (int j = 0; j < num2; j++)
		{
			if (array[j] != 0L)
			{
				num3 += CountDoubleIndirectBlocks(array[j]);
			}
		}
		return num3;
	}

	private long AllocateBlock(int preferredCg = -1)
	{
		int fragsPerBlock = Superblock.FragsPerBlock;
		int cylGroupSize = Superblock.CylGroupSize;
		int num = ((preferredCg >= 0) ? preferredCg : 0);
		for (int i = 0; i < Superblock.NumCylGroups; i++)
		{
			long num2 = (long)((num + i) % Superblock.NumCylGroups) * (long)cylGroupSize;
			long num3 = num2 * Superblock.FSize + (long)Superblock.CblkNo * (long)Superblock.FSize;
			byte[] array = ReadCgBlock(num3);
			int num4 = ReadCgInt32(array, 96);
			int num5 = ReadCgInt32(array, 20);
			int num6 = ReadCgInt32(array, 28);
			if (num6 <= 0)
			{
				continue;
			}
			int num7 = num5 / fragsPerBlock;
			for (int j = Superblock.DblkNo / fragsPerBlock; j < num7; j++)
			{
				int num8 = j * fragsPerBlock;
				bool flag = true;
				for (int k = 0; k < fragsPerBlock; k++)
				{
					int num9 = num4 + (num8 + k) / 8;
					int num10 = (num8 + k) % 8;
					if (num9 >= array.Length || (array[num9] & (1 << num10)) == 0)
					{
						flag = false;
						break;
					}
				}
				if (flag)
				{
					for (int l = 0; l < fragsPerBlock; l++)
					{
						ClearFragBit(array, num4, num8 + l);
					}
					WriteCgInt32(array, 28, num6 - 1);
					if (Superblock.ContigSumSize > 0)
					{
						ClearClusterBit(array, j);
						RecomputeClusterSummary(array, Superblock.ContigSumSize, num5 / fragsPerBlock);
					}
					_stream.Position = num3;
					_stream.Write(array, 0, array.Length);
					Superblock.FreeBlocks--;
					return num2 + num8;
				}
			}
		}
		return -1L;
	}

	private long AllocateIndirectBlock(long[] pointers, int count, int preferredCg = -1)
	{
		long num = AllocateBlock(preferredCg);
		if (num < 0)
		{
			throw new InvalidOperationException("No free blocks available for indirect block allocation.");
		}
		_ = Superblock.IsUfs1;
		byte[] array = new byte[Superblock.BSize];
		using MemoryStream output = new MemoryStream(array);
		using BinaryWriter binaryWriter = new BinaryWriter(output);
		for (int i = 0; i < count; i++)
		{
			if (Superblock.IsUfs1)
			{
				binaryWriter.Write((int)pointers[i]);
			}
			else
			{
				binaryWriter.Write(pointers[i]);
			}
		}
		_stream.Position = num * Superblock.FSize;
		_stream.Write(array, 0, array.Length);
		return num;
	}

	public void ReplaceFileContent(string fsPath, byte[] newData)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot replace: image is opened read-only.");
		}
		uint num = ResolvePath(fsPath);
		Ufs2Inode ufs2Inode = ReadInode(num);
		if (!ufs2Inode.IsRegularFile)
		{
			throw new InvalidOperationException("Path '" + fsPath + "' is not a regular file.");
		}
		long num2 = newData.Length;
		long num3 = CountAllocatedBlocks(ufs2Inode);
		long val = num3 * Superblock.BSize;
		long num4 = ((num2 == 0L) ? 0 : ((num2 + Superblock.BSize - 1) / Superblock.BSize));
		long num5 = 0L;
		if (num3 > 0 && num2 > 0)
		{
			long newSize = Math.Min(num2, val);
			num5 = WriteToExistingBlocks(ufs2Inode, newData, newSize);
		}
		if (num5 < num2)
		{
			int num6 = (Superblock.IsUfs1 ? 4 : 8);
			int num7 = Superblock.BSize / num6;
			int preferredCg = (int)(num / Superblock.InodesPerGroup);
			int num8 = 0;
			for (int i = 0; i < 12; i++)
			{
				if (ufs2Inode.DirectBlocks[i] == 0L)
				{
					num8 = i;
					break;
				}
				if (i == 11)
				{
					num8 = 12;
				}
			}
			long num9 = num5;
			while (num8 < 12 && num9 < num2)
			{
				long num10 = AllocateBlock(preferredCg);
				if (num10 < 0)
				{
					throw new InvalidOperationException("No free blocks available for file replacement.");
				}
				ufs2Inode.DirectBlocks[num8] = num10;
				num8++;
				int num11 = (int)Math.Min(Superblock.BSize, num2 - num9);
				byte[] array = new byte[Superblock.BSize];
				Array.Copy(newData, num9, array, 0L, num11);
				_stream.Position = num10 * Superblock.FSize;
				_stream.Write(array, 0, array.Length);
				num9 += num11;
			}
			if (num9 < num2 && ufs2Inode.IndirectBlocks[0] == 0L)
			{
				int num12 = (int)Math.Min((num2 - num9 + Superblock.BSize - 1) / Superblock.BSize, num7);
				long[] array2 = new long[num12];
				for (int j = 0; j < num12; j++)
				{
					if (num9 >= num2)
					{
						break;
					}
					long num13 = AllocateBlock(preferredCg);
					if (num13 < 0)
					{
						throw new InvalidOperationException("No free blocks available for file replacement.");
					}
					array2[j] = num13;
					int num14 = (int)Math.Min(Superblock.BSize, num2 - num9);
					byte[] array3 = new byte[Superblock.BSize];
					Array.Copy(newData, num9, array3, 0L, num14);
					_stream.Position = num13 * Superblock.FSize;
					_stream.Write(array3, 0, array3.Length);
					num9 += num14;
				}
				ufs2Inode.IndirectBlocks[0] = AllocateIndirectBlock(array2, num12, preferredCg);
			}
			if (num9 < num2 && ufs2Inode.IndirectBlocks[1] == 0L)
			{
				int num15 = (int)((num2 - num9 + Superblock.BSize - 1) / Superblock.BSize);
				int num16 = (num15 + num7 - 1) / num7;
				long[] array4 = new long[num16];
				for (int k = 0; k < num16; k++)
				{
					if (num9 >= num2)
					{
						break;
					}
					int num17 = Math.Min(num15, num7);
					long[] array5 = new long[num17];
					for (int l = 0; l < num17; l++)
					{
						if (num9 >= num2)
						{
							break;
						}
						long num18 = AllocateBlock(preferredCg);
						if (num18 < 0)
						{
							throw new InvalidOperationException("No free blocks available for file replacement.");
						}
						array5[l] = num18;
						int num19 = (int)Math.Min(Superblock.BSize, num2 - num9);
						byte[] array6 = new byte[Superblock.BSize];
						Array.Copy(newData, num9, array6, 0L, num19);
						_stream.Position = num18 * Superblock.FSize;
						_stream.Write(array6, 0, array6.Length);
						num9 += num19;
					}
					array4[k] = AllocateIndirectBlock(array5, num17, preferredCg);
					num15 -= num17;
				}
				ufs2Inode.IndirectBlocks[1] = AllocateIndirectBlock(array4, num16, preferredCg);
			}
		}
		long num20 = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		ufs2Inode.Size = num2;
		ufs2Inode.ModTime = num20;
		ufs2Inode.ChangeTime = num20;
		long num21 = num4 * Superblock.FragsPerBlock;
		ufs2Inode.Blocks = num21 * (Superblock.FSize / 512);
		if (ufs2Inode.IndirectBlocks[0] != 0L)
		{
			ufs2Inode.Blocks += Superblock.FragsPerBlock * (Superblock.FSize / 512);
		}
		if (ufs2Inode.IndirectBlocks[1] != 0L)
		{
			int num22 = (Superblock.IsUfs1 ? 4 : 8);
			int num23 = Superblock.BSize / num22;
			long num24 = (num4 - 12 - num23 + num23 - 1) / num23;
			if (num24 < 0)
			{
				num24 = 0L;
			}
			ufs2Inode.Blocks += (1 + num24) * Superblock.FragsPerBlock * (Superblock.FSize / 512);
		}
		WriteInode(num, ufs2Inode);
		Superblock.Time = num20;
		WriteSuperblock();
		_stream.Flush();
	}

	public void Replace(string fsPath, string sourcePath)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot replace: image is opened read-only.");
		}
		uint num = ResolvePath(fsPath);
		Ufs2Inode ufs2Inode = ReadInode(num);
		if (ufs2Inode.IsRegularFile)
		{
			byte[] newData = File.ReadAllBytes(sourcePath);
			ReplaceFileContent(fsPath, newData);
			return;
		}
		if (ufs2Inode.IsDirectory)
		{
			if (!Directory.Exists(sourcePath))
			{
				throw new DirectoryNotFoundException("Source directory '" + sourcePath + "' not found.");
			}
			ReplaceDirectoryContents(fsPath, sourcePath, num);
			return;
		}
		throw new InvalidOperationException($"Cannot replace: unsupported file type at '{fsPath}' (mode=0x{ufs2Inode.Mode:X4}).");
	}

	private void ReplaceDirectoryContents(string fsDir, string sourceDir, uint dirInodeNumber)
	{
		foreach (Ufs2DirectoryEntry item in ListDirectory(dirInodeNumber))
		{
			if (!(item.Name == ".") && !(item.Name == ".."))
			{
				string text = fsDir.TrimEnd('/') + "/" + item.Name;
				string text2 = Path.Combine(sourceDir, item.Name);
				if (item.FileType == 8 && File.Exists(text2))
				{
					byte[] newData = File.ReadAllBytes(text2);
					ReplaceFileContent(text, newData);
				}
				else if (item.FileType == 4 && Directory.Exists(text2))
				{
					ReplaceDirectoryContents(text, text2, item.Inode);
				}
			}
		}
	}

	private long AllocateInode(int preferredCg = 0)
	{
		int inodesPerGroup = Superblock.InodesPerGroup;
		int cylGroupSize = Superblock.CylGroupSize;
		for (int i = 0; i < Superblock.NumCylGroups; i++)
		{
			int num = (preferredCg + i) % Superblock.NumCylGroups;
			long num2 = (long)num * (long)cylGroupSize * Superblock.FSize + (long)Superblock.CblkNo * (long)Superblock.FSize;
			byte[] array = ReadCgBlock(num2);
			int num3 = ReadCgInt32(array, 92);
			int num4 = ReadCgInt32(array, 32);
			if (num4 <= 0)
			{
				continue;
			}
			for (int j = 0; j < inodesPerGroup; j++)
			{
				uint num5 = (uint)((long)num * (long)inodesPerGroup + j);
				if (num5 > 1 && (num != 0 || num5 != 2))
				{
					int num6 = num3 + j / 8;
					int num7 = j % 8;
					if (num6 >= array.Length)
					{
						break;
					}
					if ((array[num6] & (1 << num7)) == 0)
					{
						array[num6] |= (byte)(1 << num7);
						WriteCgInt32(array, 32, num4 - 1);
						_stream.Position = num2;
						_stream.Write(array, 0, array.Length);
						Superblock.FreeInodes--;
						return num5;
					}
				}
			}
		}
		return -1L;
	}

	private void FreeInode(uint inodeNumber)
	{
		int inodesPerGroup = Superblock.InodesPerGroup;
		int cylGroupSize = Superblock.CylGroupSize;
		int num = (int)(inodeNumber / inodesPerGroup);
		int num2 = (int)(inodeNumber % inodesPerGroup);
		long num3 = (long)num * (long)cylGroupSize * Superblock.FSize + (long)Superblock.CblkNo * (long)Superblock.FSize;
		byte[] array = ReadCgBlock(num3);
		int num4 = ReadCgInt32(array, 92);
		bool isDirectory = ReadInode(inodeNumber).IsDirectory;
		int num5 = num4 + num2 / 8;
		int num6 = num2 % 8;
		if (num5 < array.Length)
		{
			array[num5] &= (byte)(~(1 << num6));
		}
		Ufs2Inode inode = new Ufs2Inode();
		WriteInode(inodeNumber, inode);
		int num7 = ReadCgInt32(array, 32);
		WriteCgInt32(array, 32, num7 + 1);
		if (isDirectory)
		{
			int num8 = ReadCgInt32(array, 24);
			WriteCgInt32(array, 24, num8 - 1);
		}
		_stream.Position = num3;
		_stream.Write(array, 0, array.Length);
		Superblock.FreeInodes++;
		if (isDirectory)
		{
			Superblock.Directories--;
		}
	}

	private void FreeBlock(long fragNumber)
	{
		int fragsPerBlock = Superblock.FragsPerBlock;
		int cylGroupSize = Superblock.CylGroupSize;
		int num = (int)(fragNumber / cylGroupSize);
		int num2 = (int)(fragNumber % cylGroupSize);
		long num3 = (long)num * (long)cylGroupSize * Superblock.FSize + (long)Superblock.CblkNo * (long)Superblock.FSize;
		byte[] array = ReadCgBlock(num3);
		int freeoff = ReadCgInt32(array, 96);
		for (int i = 0; i < fragsPerBlock; i++)
		{
			SetFragBit(array, freeoff, num2 + i);
		}
		int num4 = ReadCgInt32(array, 28);
		WriteCgInt32(array, 28, num4 + 1);
		if (Superblock.ContigSumSize > 0)
		{
			int blockIndex = num2 / fragsPerBlock;
			SetClusterBit(array, blockIndex);
			int num5 = ReadCgInt32(array, 20);
			RecomputeClusterSummary(array, Superblock.ContigSumSize, num5 / fragsPerBlock);
		}
		_stream.Position = num3;
		_stream.Write(array, 0, array.Length);
		Superblock.FreeBlocks++;
	}

	private void FreeFileBlocks(Ufs2Inode inode)
	{
		for (int i = 0; i < 12; i++)
		{
			if (inode.DirectBlocks[i] != 0L)
			{
				FreeBlock(inode.DirectBlocks[i]);
				inode.DirectBlocks[i] = 0L;
			}
		}
		if (inode.IndirectBlocks[0] != 0L)
		{
			FreeIndirectBlockChain(inode.IndirectBlocks[0], 1);
			inode.IndirectBlocks[0] = 0L;
		}
		if (inode.IndirectBlocks[1] != 0L)
		{
			FreeIndirectBlockChain(inode.IndirectBlocks[1], 2);
			inode.IndirectBlocks[1] = 0L;
		}
		if (inode.IndirectBlocks[2] != 0L)
		{
			FreeIndirectBlockChain(inode.IndirectBlocks[2], 3);
			inode.IndirectBlocks[2] = 0L;
		}
	}

	private void FreeIndirectBlockChain(long indirectFrag, int depth)
	{
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		long position = indirectFrag * Superblock.FSize;
		_stream.Position = position;
		long[] array = new long[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		}
		for (int j = 0; j < num2; j++)
		{
			if (array[j] != 0L)
			{
				if (depth == 1)
				{
					FreeBlock(array[j]);
				}
				else
				{
					FreeIndirectBlockChain(array[j], depth - 1);
				}
			}
		}
		FreeBlock(indirectFrag);
	}

	private void AddDirectoryEntry(uint dirInodeNumber, string name, uint entryInodeNumber, byte fileType)
	{
		Ufs2Inode ufs2Inode = ReadInode(dirInodeNumber);
		if (!ufs2Inode.IsDirectory)
		{
			throw new InvalidOperationException($"Inode {dirInodeNumber} is not a directory.");
		}
		ushort num = Ufs2DirectoryEntry.CalculateRecordLength(name.Length, Superblock.IsUfs2);
		long size = ufs2Inode.Size;
		int bSize = Superblock.BSize;
		if (size <= 0)
		{
			throw new InvalidOperationException($"Directory inode {dirInodeNumber} has no data (size={size}).");
		}
		int num2 = (int)((size - 1) / bSize);
		long num3 = 0L;
		num3 = ((num2 >= 12) ? ReadBlockPointerAt(ufs2Inode, num2) : ufs2Inode.DirectBlocks[num2]);
		if (num3 == 0L)
		{
			throw new InvalidOperationException("Directory has no data blocks.");
		}
		long position = num3 * Superblock.FSize;
		byte[] array = new byte[bSize];
		_stream.Position = position;
		ReadFully(array, 0, bSize);
		int num4 = 512;
		long num5 = size - (long)num2 * (long)bSize;
		if (num5 <= 0)
		{
			num5 = bSize;
		}
		int num6 = ((int)num5 - 1) / num4 * num4;
		int num7 = num6;
		while (num7 < num6 + num4 && num7 < bSize)
		{
			using MemoryStream input = new MemoryStream(array, num7, array.Length - num7);
			using BinaryReader reader = new BinaryReader(input);
			Ufs2DirectoryEntry ufs2DirectoryEntry = Ufs2DirectoryEntry.ReadFrom(reader);
			if (ufs2DirectoryEntry.RecordLength == 0)
			{
				break;
			}
			int num8 = num7 + ufs2DirectoryEntry.RecordLength;
			if (num8 >= num6 + num4 || num8 >= (int)num5)
			{
				ushort num9 = Ufs2DirectoryEntry.CalculateRecordLength(ufs2DirectoryEntry.NameLength, Superblock.IsUfs2);
				int num10 = ufs2DirectoryEntry.RecordLength - num9;
				if (num10 < num)
				{
					break;
				}
				ufs2DirectoryEntry.RecordLength = num9;
				using (MemoryStream output = new MemoryStream(array, num7, num9))
				{
					using BinaryWriter writer = new BinaryWriter(output);
					ufs2DirectoryEntry.WriteTo(writer);
				}
				Ufs2DirectoryEntry ufs2DirectoryEntry2 = new Ufs2DirectoryEntry
				{
					Inode = entryInodeNumber,
					RecordLength = (ushort)num10,
					FileType = fileType,
					NameLength = (byte)name.Length,
					Name = name
				};
				using (MemoryStream output2 = new MemoryStream(array, num7 + num9, num10))
				{
					using BinaryWriter writer2 = new BinaryWriter(output2);
					ufs2DirectoryEntry2.WriteTo(writer2);
				}
				_stream.Position = position;
				_stream.Write(array, 0, bSize);
				return;
			}
			_ = ufs2DirectoryEntry.RecordLength;
			num7 = num8;
			continue;
		}
		if (num5 > 0 && num5 + num4 <= bSize)
		{
			int index = (int)num5;
			Ufs2DirectoryEntry ufs2DirectoryEntry3 = new Ufs2DirectoryEntry
			{
				Inode = entryInodeNumber,
				RecordLength = (ushort)num4,
				FileType = fileType,
				NameLength = (byte)name.Length,
				Name = name
			};
			using (MemoryStream output3 = new MemoryStream(array, index, num4))
			{
				using BinaryWriter writer3 = new BinaryWriter(output3);
				ufs2DirectoryEntry3.WriteTo(writer3);
			}
			_stream.Position = position;
			_stream.Write(array, 0, bSize);
			ufs2Inode.Size += num4;
			ufs2Inode.ModTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			ufs2Inode.ChangeTime = ufs2Inode.ModTime;
			WriteInode(dirInodeNumber, ufs2Inode);
			return;
		}
		int preferredCg = (int)(dirInodeNumber / Superblock.InodesPerGroup);
		long num11 = AllocateBlock(preferredCg);
		if (num11 < 0)
		{
			throw new InvalidOperationException("No free blocks available for directory expansion.");
		}
		byte[] buffer = new byte[bSize];
		for (int i = 0; i < bSize; i += num4)
		{
			if (i != 0)
			{
				continue;
			}
			Ufs2DirectoryEntry ufs2DirectoryEntry4 = new Ufs2DirectoryEntry
			{
				Inode = entryInodeNumber,
				RecordLength = (ushort)num4,
				FileType = fileType,
				NameLength = (byte)name.Length,
				Name = name
			};
			using MemoryStream output4 = new MemoryStream(buffer, 0, num4);
			using BinaryWriter writer4 = new BinaryWriter(output4);
			ufs2DirectoryEntry4.WriteTo(writer4);
		}
		_stream.Position = num11 * Superblock.FSize;
		_stream.Write(buffer, 0, bSize);
		int num12 = (int)(ufs2Inode.Size / bSize);
		if (num12 < 12)
		{
			ufs2Inode.DirectBlocks[num12] = num11;
		}
		else
		{
			int num13 = num12 - 12;
			int num14 = (Superblock.IsUfs1 ? 4 : 8);
			int num15 = Superblock.BSize / num14;
			if (num13 < num15)
			{
				if (ufs2Inode.IndirectBlocks[0] == 0L)
				{
					long[] pointers = new long[1] { num11 };
					ufs2Inode.IndirectBlocks[0] = AllocateIndirectBlock(pointers, 1, preferredCg);
				}
				else
				{
					long num16 = ufs2Inode.IndirectBlocks[0] * Superblock.FSize;
					_stream.Position = num16 + (long)num13 * (long)num14;
					if (Superblock.IsUfs1)
					{
						Writer.Write((int)num11);
					}
					else
					{
						Writer.Write(num11);
					}
				}
			}
		}
		ufs2Inode.Size += bSize;
		ufs2Inode.Blocks += Superblock.FragsPerBlock * (Superblock.FSize / 512);
		long changeTime = (ufs2Inode.ModTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds());
		ufs2Inode.ChangeTime = changeTime;
		WriteInode(dirInodeNumber, ufs2Inode);
	}

	private long ReadBlockPointerAt(Ufs2Inode inode, int blockIndex)
	{
		if (blockIndex < 12)
		{
			return inode.DirectBlocks[blockIndex];
		}
		int num = (Superblock.IsUfs1 ? 4 : 8);
		int num2 = Superblock.BSize / num;
		int num3 = blockIndex - 12;
		if (num3 < num2)
		{
			if (inode.IndirectBlocks[0] == 0L)
			{
				return 0L;
			}
			long num4 = inode.IndirectBlocks[0] * Superblock.FSize;
			_stream.Position = num4 + (long)num3 * (long)num;
			if (!Superblock.IsUfs1)
			{
				return _reader.ReadInt64();
			}
			return _reader.ReadInt32();
		}
		num3 -= num2;
		long num5 = (long)num2 * (long)num2;
		if (num3 < num5)
		{
			if (inode.IndirectBlocks[1] == 0L)
			{
				return 0L;
			}
			int num6 = num3 / num2;
			int num7 = num3 % num2;
			long num8 = inode.IndirectBlocks[1] * Superblock.FSize;
			_stream.Position = num8 + (long)num6 * (long)num;
			long num9 = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
			if (num9 == 0L)
			{
				return 0L;
			}
			_stream.Position = num9 * Superblock.FSize + (long)num7 * (long)num;
			if (!Superblock.IsUfs1)
			{
				return _reader.ReadInt64();
			}
			return _reader.ReadInt32();
		}
		num3 -= (int)num5;
		if (inode.IndirectBlocks[2] == 0L)
		{
			return 0L;
		}
		int num10 = (int)(num3 / num5);
		int num11 = (int)(num3 % num5);
		int num12 = num11 / num2;
		int num13 = num11 % num2;
		long num14 = inode.IndirectBlocks[2] * Superblock.FSize;
		_stream.Position = num14 + (long)num10 * (long)num;
		long num15 = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		if (num15 == 0L)
		{
			return 0L;
		}
		_stream.Position = num15 * Superblock.FSize + (long)num12 * (long)num;
		long num16 = (Superblock.IsUfs1 ? _reader.ReadInt32() : _reader.ReadInt64());
		if (num16 == 0L)
		{
			return 0L;
		}
		_stream.Position = num16 * Superblock.FSize + (long)num13 * (long)num;
		if (!Superblock.IsUfs1)
		{
			return _reader.ReadInt64();
		}
		return _reader.ReadInt32();
	}

	private void RemoveDirectoryEntry(uint dirInodeNumber, string name)
	{
		Ufs2Inode ufs2Inode = ReadInode(dirInodeNumber);
		if (!ufs2Inode.IsDirectory)
		{
			throw new InvalidOperationException($"Inode {dirInodeNumber} is not a directory.");
		}
		long size = ufs2Inode.Size;
		int bSize = Superblock.BSize;
		int num = 512;
		int num2 = (int)((size + bSize - 1) / bSize);
		for (int i = 0; i < num2; i++)
		{
			long num3 = ((i >= 12) ? ReadBlockPointerAt(ufs2Inode, i) : ufs2Inode.DirectBlocks[i]);
			if (num3 == 0L)
			{
				continue;
			}
			long position = num3 * Superblock.FSize;
			byte[] array = new byte[bSize];
			_stream.Position = position;
			ReadFully(array, 0, bSize);
			long num4 = Math.Min(bSize, size - (long)i * (long)bSize);
			for (int j = 0; j < (int)num4; j += num)
			{
				int num5 = j;
				int num6 = -1;
				while (num5 < j + num && num5 < (int)num4)
				{
					using MemoryStream input = new MemoryStream(array, num5, array.Length - num5);
					using BinaryReader reader = new BinaryReader(input);
					Ufs2DirectoryEntry ufs2DirectoryEntry = Ufs2DirectoryEntry.ReadFrom(reader);
					if (ufs2DirectoryEntry.RecordLength == 0)
					{
						break;
					}
					if (ufs2DirectoryEntry.Inode != 0 && ufs2DirectoryEntry.Name == name)
					{
						if (num6 >= 0)
						{
							int num7 = BitConverter.ToUInt16(array, num6 + 4) + ufs2DirectoryEntry.RecordLength;
							if (num7 > 65535)
							{
								throw new InvalidOperationException("Merged record length exceeds maximum.");
							}
							byte[] bytes = BitConverter.GetBytes((ushort)num7);
							array[num6 + 4] = bytes[0];
							array[num6 + 5] = bytes[1];
						}
						else
						{
							array[num5] = 0;
							array[num5 + 1] = 0;
							array[num5 + 2] = 0;
							array[num5 + 3] = 0;
						}
						_stream.Position = position;
						_stream.Write(array, 0, bSize);
						return;
					}
					if (ufs2DirectoryEntry.Inode != 0)
					{
						num6 = num5;
					}
					num5 += ufs2DirectoryEntry.RecordLength;
					continue;
				}
			}
		}
		throw new FileNotFoundException($"Entry '{name}' not found in directory inode {dirInodeNumber}.");
	}

	public void AddFile(string parentFsPath, string localFilePath, string? fsName = null)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot add file: image is opened read-only.");
		}
		string name = fsName ?? Path.GetFileName(localFilePath);
		uint num = ResolvePath(parentFsPath);
		int preferredCg = (int)(num / Superblock.InodesPerGroup);
		long num2 = AllocateInode(preferredCg);
		if (num2 < 0)
		{
			throw new InvalidOperationException("No free inodes available.");
		}
		byte[] array = File.ReadAllBytes(localFilePath);
		long num3 = array.Length;
		long num4 = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		Ufs2Inode ufs2Inode = new Ufs2Inode
		{
			Mode = 33188,
			NLink = 1,
			Size = num3,
			BlkSize = (uint)Superblock.BSize,
			AccessTime = num4,
			ModTime = num4,
			ChangeTime = num4,
			CreateTime = num4,
			Generation = Random.Shared.Next(1, int.MaxValue)
		};
		long num5 = 0L;
		int num6 = 0;
		int num7 = (Superblock.IsUfs1 ? 4 : 8);
		int num8 = Superblock.BSize / num7;
		while (num6 < 12 && num5 < num3)
		{
			long num9 = AllocateBlock(preferredCg);
			if (num9 < 0)
			{
				throw new InvalidOperationException("No free blocks available for file data.");
			}
			ufs2Inode.DirectBlocks[num6++] = num9;
			int num10 = (int)Math.Min(Superblock.BSize, num3 - num5);
			byte[] array2 = new byte[Superblock.BSize];
			Array.Copy(array, num5, array2, 0L, num10);
			_stream.Position = num9 * Superblock.FSize;
			_stream.Write(array2, 0, array2.Length);
			num5 += num10;
		}
		if (num5 < num3)
		{
			int num11 = (int)Math.Min((num3 - num5 + Superblock.BSize - 1) / Superblock.BSize, num8);
			long[] array3 = new long[num11];
			for (int i = 0; i < num11; i++)
			{
				if (num5 >= num3)
				{
					break;
				}
				long num12 = AllocateBlock(preferredCg);
				if (num12 < 0)
				{
					throw new InvalidOperationException("No free blocks available for file data.");
				}
				array3[i] = num12;
				int num13 = (int)Math.Min(Superblock.BSize, num3 - num5);
				byte[] array4 = new byte[Superblock.BSize];
				Array.Copy(array, num5, array4, 0L, num13);
				_stream.Position = num12 * Superblock.FSize;
				_stream.Write(array4, 0, array4.Length);
				num5 += num13;
			}
			ufs2Inode.IndirectBlocks[0] = AllocateIndirectBlock(array3, num11, preferredCg);
		}
		if (num5 < num3)
		{
			int num14 = (int)((num3 - num5 + Superblock.BSize - 1) / Superblock.BSize);
			int num15 = (num14 + num8 - 1) / num8;
			long[] array5 = new long[num15];
			for (int j = 0; j < num15; j++)
			{
				if (num5 >= num3)
				{
					break;
				}
				int num16 = Math.Min(num14, num8);
				long[] array6 = new long[num16];
				for (int k = 0; k < num16; k++)
				{
					if (num5 >= num3)
					{
						break;
					}
					long num17 = AllocateBlock(preferredCg);
					if (num17 < 0)
					{
						throw new InvalidOperationException("No free blocks available for file data.");
					}
					array6[k] = num17;
					int num18 = (int)Math.Min(Superblock.BSize, num3 - num5);
					byte[] array7 = new byte[Superblock.BSize];
					Array.Copy(array, num5, array7, 0L, num18);
					_stream.Position = num17 * Superblock.FSize;
					_stream.Write(array7, 0, array7.Length);
					num5 += num18;
				}
				array5[j] = AllocateIndirectBlock(array6, num16, preferredCg);
				num14 -= num16;
			}
			ufs2Inode.IndirectBlocks[1] = AllocateIndirectBlock(array5, num15, preferredCg);
		}
		long num19 = ((num3 == 0L) ? 0 : ((num3 + Superblock.BSize - 1) / Superblock.BSize));
		long num20 = num19 * Superblock.FragsPerBlock;
		ufs2Inode.Blocks = num20 * (Superblock.FSize / 512);
		if (ufs2Inode.IndirectBlocks[0] != 0L)
		{
			ufs2Inode.Blocks += Superblock.FragsPerBlock * (Superblock.FSize / 512);
		}
		if (ufs2Inode.IndirectBlocks[1] != 0L)
		{
			long num21 = (num19 - 12 - num8 + num8 - 1) / num8;
			if (num21 < 0)
			{
				num21 = 0L;
			}
			ufs2Inode.Blocks += (1 + num21) * Superblock.FragsPerBlock * (Superblock.FSize / 512);
		}
		WriteInode((uint)num2, ufs2Inode);
		AddDirectoryEntry(num, name, (uint)num2, 8);
		Superblock.Time = num4;
		WriteSuperblock();
		_stream.Flush();
	}

	public void AddDirectory(string parentFsPath, string name)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot add directory: image is opened read-only.");
		}
		uint num = ResolvePath(parentFsPath);
		int preferredCg = (int)(num / Superblock.InodesPerGroup);
		long num2 = AllocateInode(preferredCg);
		if (num2 < 0)
		{
			throw new InvalidOperationException("No free inodes available.");
		}
		long num3 = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		int num4 = 512;
		long num5 = AllocateBlock(preferredCg);
		if (num5 < 0)
		{
			throw new InvalidOperationException("No free blocks available for directory.");
		}
		Ufs2Inode ufs2Inode = new Ufs2Inode
		{
			Mode = 16877,
			NLink = 2,
			Size = num4,
			BlkSize = (uint)Superblock.BSize,
			AccessTime = num3,
			ModTime = num3,
			ChangeTime = num3,
			CreateTime = num3,
			Generation = Random.Shared.Next(1, int.MaxValue)
		};
		ufs2Inode.DirectBlocks[0] = num5;
		ufs2Inode.Blocks = Superblock.FragsPerBlock * (Superblock.FSize / 512);
		byte[] buffer = new byte[Superblock.BSize];
		ushort num6 = Ufs2DirectoryEntry.CalculateRecordLength(1, Superblock.IsUfs2);
		Ufs2DirectoryEntry ufs2DirectoryEntry = new Ufs2DirectoryEntry
		{
			Inode = (uint)num2,
			RecordLength = num6,
			FileType = 4,
			NameLength = 1,
			Name = "."
		};
		Ufs2DirectoryEntry ufs2DirectoryEntry2 = new Ufs2DirectoryEntry
		{
			Inode = num,
			RecordLength = (ushort)(num4 - num6),
			FileType = 4,
			NameLength = 2,
			Name = ".."
		};
		using (MemoryStream output = new MemoryStream(buffer, 0, num4))
		{
			using BinaryWriter writer = new BinaryWriter(output);
			ufs2DirectoryEntry.WriteTo(writer);
			ufs2DirectoryEntry2.WriteTo(writer);
		}
		_stream.Position = num5 * Superblock.FSize;
		_stream.Write(buffer, 0, Superblock.BSize);
		WriteInode((uint)num2, ufs2Inode);
		AddDirectoryEntry(num, name, (uint)num2, 4);
		Ufs2Inode ufs2Inode2 = ReadInode(num);
		ufs2Inode2.NLink++;
		ufs2Inode2.ChangeTime = num3;
		WriteInode(num, ufs2Inode2);
		long num7 = (long)(int)((uint)num2 / Superblock.InodesPerGroup) * (long)Superblock.CylGroupSize * Superblock.FSize + (long)Superblock.CblkNo * (long)Superblock.FSize;
		byte[] array = ReadCgBlock(num7);
		int num8 = ReadCgInt32(array, 24);
		WriteCgInt32(array, 24, num8 + 1);
		_stream.Position = num7;
		_stream.Write(array, 0, array.Length);
		Superblock.Directories++;
		Superblock.Time = num3;
		WriteSuperblock();
		_stream.Flush();
	}

	public void Add(string fsPath, string sourcePath)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot add: image is opened read-only.");
		}
		if (File.Exists(sourcePath))
		{
			string parentPath = GetParentPath(fsPath);
			string lastComponent = GetLastComponent(fsPath);
			Output?.WriteLine("  Adding file: " + fsPath);
			AddFile(parentPath, sourcePath, lastComponent);
			return;
		}
		if (Directory.Exists(sourcePath))
		{
			string parentPath2 = GetParentPath(fsPath);
			string lastComponent2 = GetLastComponent(fsPath);
			Output?.WriteLine("  Adding directory: " + fsPath);
			AddDirectory(parentPath2, lastComponent2);
			AddDirectoryContentsRecursive(fsPath, sourcePath);
			return;
		}
		throw new FileNotFoundException("Source path '" + sourcePath + "' not found.");
	}

	private void AddDirectoryContentsRecursive(string fsDir, string sourceDir)
	{
		string[] files = Directory.GetFiles(sourceDir);
		foreach (string text in files)
		{
			string fileName = Path.GetFileName(text);
			string text2 = fsDir.TrimEnd('/') + "/" + fileName;
			Output?.WriteLine("  Adding file: " + text2);
			AddFile(fsDir, text);
		}
		files = Directory.GetDirectories(sourceDir);
		foreach (string text3 in files)
		{
			string fileName2 = Path.GetFileName(text3);
			string text4 = fsDir.TrimEnd('/') + "/" + fileName2;
			Output?.WriteLine("  Adding directory: " + text4);
			AddDirectory(fsDir, fileName2);
			AddDirectoryContentsRecursive(text4, text3);
		}
	}

	public void Delete(string fsPath)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot delete: image is opened read-only.");
		}
		string parentPath = GetParentPath(fsPath);
		string lastComponent = GetLastComponent(fsPath);
		uint num = ResolvePath(parentPath);
		uint num2 = ResolvePath(fsPath);
		Ufs2Inode ufs2Inode = ReadInode(num2);
		long num3 = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		if (ufs2Inode.IsRegularFile)
		{
			FreeFileBlocks(ufs2Inode);
			RemoveDirectoryEntry(num, lastComponent);
			FreeInode(num2);
		}
		else
		{
			if (!ufs2Inode.IsDirectory)
			{
				throw new InvalidOperationException($"Cannot delete: unsupported file type at '{fsPath}' (mode=0x{ufs2Inode.Mode:X4}).");
			}
			DeleteDirectoryContents(num2);
			FreeFileBlocks(ufs2Inode);
			RemoveDirectoryEntry(num, lastComponent);
			FreeInode(num2);
			Ufs2Inode ufs2Inode2 = ReadInode(num);
			ufs2Inode2.NLink--;
			ufs2Inode2.ChangeTime = num3;
			WriteInode(num, ufs2Inode2);
		}
		Superblock.Time = num3;
		WriteSuperblock();
		_stream.Flush();
	}

	private void DeleteDirectoryContents(uint dirInodeNumber)
	{
		foreach (Ufs2DirectoryEntry item in ListDirectory(dirInodeNumber))
		{
			if (!(item.Name == ".") && !(item.Name == ".."))
			{
				Ufs2Inode ufs2Inode = ReadInode(item.Inode);
				if (ufs2Inode.IsDirectory)
				{
					DeleteDirectoryContents(item.Inode);
					FreeFileBlocks(ufs2Inode);
					RemoveDirectoryEntry(dirInodeNumber, item.Name);
					FreeInode(item.Inode);
					Ufs2Inode ufs2Inode2 = ReadInode(dirInodeNumber);
					ufs2Inode2.NLink--;
					ufs2Inode2.ChangeTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
					WriteInode(dirInodeNumber, ufs2Inode2);
				}
				else
				{
					FreeFileBlocks(ufs2Inode);
					RemoveDirectoryEntry(dirInodeNumber, item.Name);
					FreeInode(item.Inode);
				}
			}
		}
	}

	public void Rename(string fsPath, string newName)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot rename: image is opened read-only.");
		}
		if (string.IsNullOrEmpty(newName))
		{
			throw new ArgumentException("New name cannot be empty.", "newName");
		}
		if (newName.Contains('/'))
		{
			throw new ArgumentException("New name cannot contain path separators.", "newName");
		}
		string parentPath = GetParentPath(fsPath);
		string lastComponent = GetLastComponent(fsPath);
		if (!(lastComponent == newName))
		{
			uint dirInodeNumber = ResolvePath(parentPath);
			uint num = ResolvePath(fsPath);
			Ufs2Inode ufs2Inode = ReadInode(num);
			byte fileType = (byte)(ufs2Inode.IsDirectory ? 4 : (ufs2Inode.IsRegularFile ? 8 : (ufs2Inode.IsSymlink ? 10 : 0)));
			RemoveDirectoryEntry(dirInodeNumber, lastComponent);
			AddDirectoryEntry(dirInodeNumber, newName, num, fileType);
			long time = (ufs2Inode.ChangeTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds());
			WriteInode(num, ufs2Inode);
			Superblock.Time = time;
			WriteSuperblock();
			_stream.Flush();
		}
	}

	public void Chmod(string fsPath, ushort mode)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot chmod: image is opened read-only.");
		}
		uint inodeNumber = ResolvePath(fsPath);
		Ufs2Inode ufs2Inode = ReadInode(inodeNumber);
		long num = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		ufs2Inode.Mode = (ushort)((ufs2Inode.Mode & 0xF000) | (mode & 0xFFF));
		ufs2Inode.ChangeTime = num;
		WriteInode(inodeNumber, ufs2Inode);
		Superblock.Time = num;
		WriteSuperblock();
		_stream.Flush();
	}

	public void ChmodAll(ushort fileMode, ushort dirMode)
	{
		if (IsReadOnly)
		{
			throw new InvalidOperationException("Cannot chmod: image is opened read-only.");
		}
		long num = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		Ufs2Inode ufs2Inode = ReadInode(2u);
		ufs2Inode.Mode = (ushort)((ufs2Inode.Mode & 0xF000) | (dirMode & 0xFFF));
		ufs2Inode.ChangeTime = num;
		WriteInode(2u, ufs2Inode);
		ChmodRecursive(2u, fileMode, dirMode, num);
		Superblock.Time = num;
		WriteSuperblock();
		_stream.Flush();
	}

	private void ChmodRecursive(uint dirInodeNumber, ushort fileMode, ushort dirMode, long now)
	{
		foreach (Ufs2DirectoryEntry item in ListDirectory(dirInodeNumber))
		{
			if (!(item.Name == ".") && !(item.Name == ".."))
			{
				Ufs2Inode ufs2Inode = ReadInode(item.Inode);
				if (ufs2Inode.IsDirectory)
				{
					ufs2Inode.Mode = (ushort)((ufs2Inode.Mode & 0xF000) | (dirMode & 0xFFF));
					ufs2Inode.ChangeTime = now;
					WriteInode(item.Inode, ufs2Inode);
					ChmodRecursive(item.Inode, fileMode, dirMode, now);
				}
				else
				{
					ufs2Inode.Mode = (ushort)((ufs2Inode.Mode & 0xF000) | (fileMode & 0xFFF));
					ufs2Inode.ChangeTime = now;
					WriteInode(item.Inode, ufs2Inode);
				}
			}
		}
	}

	private static string GetParentPath(string fsPath)
	{
		string text = fsPath.TrimEnd('/');
		int num = text.LastIndexOf('/');
		if (num <= 0)
		{
			return "/";
		}
		return text.Substring(0, num);
	}

	private static string GetLastComponent(string fsPath)
	{
		string text = fsPath.TrimEnd('/');
		int num = text.LastIndexOf('/');
		if (num < 0)
		{
			return text;
		}
		return text.Substring(num + 1);
	}

	public void GrowFs(long newSizeBytes, bool dryRun = false)
	{
		if (IsReadOnly && !dryRun)
		{
			throw new InvalidOperationException("Cannot grow filesystem: image is opened read-only.");
		}
		Ufs2Superblock superblock = Superblock;
		int fSize = superblock.FSize;
		int bSize = superblock.BSize;
		int fragsPerBlock = superblock.FragsPerBlock;
		int cylGroupSize = superblock.CylGroupSize;
		int inodesPerGroup = superblock.InodesPerGroup;
		int superblockLocation = superblock.SuperblockLocation;
		int cblkNo = superblock.CblkNo;
		int iblkNo = superblock.IblkNo;
		int dblkNo = superblock.DblkNo;
		long totalBlocks = superblock.TotalBlocks;
		long value = totalBlocks * fSize;
		newSizeBytes -= newSizeBytes % fSize;
		long num = newSizeBytes / fSize;
		if (num <= totalBlocks)
		{
			throw new InvalidOperationException($"New size ({newSizeBytes} bytes, {num} frags) must be larger than current size ({value} bytes, {totalBlocks} frags).");
		}
		int numCylGroups = superblock.NumCylGroups;
		int num2 = (int)((num + cylGroupSize - 1) / cylGroupSize);
		if (num2 < 1)
		{
			num2 = 1;
		}
		int csSize = superblock.CsSize;
		int num3 = AlignUp(num2 * 16, fSize);
		int num4 = (csSize + fSize - 1) / fSize;
		int num5 = (num3 + fSize - 1) / fSize;
		long num6 = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		double num7 = 9.5367431640625E-07;
		Console.WriteLine($"growfs: {(double)(num * fSize) * num7:F1}MB ({num} frags) block size {bSize}, fragment size {fSize}");
		Console.WriteLine($"\tusing {num2} cylinder groups of {(double)cylGroupSize * (double)fSize * num7:F2}MB, {cylGroupSize / fragsPerBlock} blks, {inodesPerGroup} inodes.");
		Console.WriteLine($"\tgrowing from {numCylGroups} to {num2} cylinder groups.");
		if (dryRun)
		{
			Console.WriteLine("(dry run - no changes written)");
			return;
		}
		_stream.SetLength(newSizeBytes);
		superblock.TotalBlocks = num;
		superblock.NumCylGroups = num2;
		superblock.CsSize = num3;
		superblock.ProviderSize = num;
		superblock.Time = num6;
		byte[] array = new byte[csSize];
		_stream.Position = superblock.CsAddr * fSize;
		ReadFully(array, 0, csSize);
		byte[] array2 = new byte[(num3 + bSize - 1) / bSize * fragsPerBlock * fSize];
		Array.Copy(array, 0, array2, 0, Math.Min(csSize, array2.Length));
		int num8 = numCylGroups - 1;
		long num9 = (long)num8 * (long)cylGroupSize;
		long num10 = totalBlocks;
		long num11 = Math.Min(num9 + cylGroupSize, num);
		int num12 = (int)(num10 - num9);
		int num13 = (int)(num11 - num9);
		if (num13 > num12)
		{
			long num14 = num9 * fSize + (long)cblkNo * (long)fSize;
			byte[] array3 = ReadCgBlock(num14);
			WriteCgInt32(array3, 20, num13);
			if (superblock.ContigSumSize > 0)
			{
				WriteCgInt32(array3, 112, num13 / fragsPerBlock);
			}
			WriteCgInt32(array3, 8, (int)(num6 & 0xFFFFFFFFu));
			WriteCgInt64(array3, 136, num6);
			int freeoff = ReadCgInt32(array3, 96);
			long num15 = 0L;
			long num16 = 0L;
			int num17 = num12 % fragsPerBlock;
			int num18 = num12;
			if (num17 > 0 && num13 >= (num12 / fragsPerBlock + 1) * fragsPerBlock)
			{
				int num19 = (num12 / fragsPerBlock + 1) * fragsPerBlock;
				SubtractFrsum(array3, num17);
				for (int i = num12; i < num19 && i < num13; i++)
				{
					SetFragBit(array3, freeoff, i);
				}
				if (num19 <= num13)
				{
					num15++;
					num16 -= num17;
					if (superblock.ContigSumSize > 0)
					{
						SetClusterBit(array3, num19 / fragsPerBlock - 1);
					}
				}
				else
				{
					int num20 = num13 % fragsPerBlock;
					if (num20 > 0)
					{
						AddFrsum(array3, num20);
					}
					num16 += num13 - num12;
				}
				num18 = num19;
			}
			else if (num17 > 0)
			{
				SubtractFrsum(array3, num17);
				for (int j = num12; j < num13; j++)
				{
					SetFragBit(array3, freeoff, j);
				}
				int num21 = num13 % fragsPerBlock;
				if (num21 > 0)
				{
					AddFrsum(array3, num21);
				}
				else
				{
					num15++;
					num16 -= num17;
					if (superblock.ContigSumSize > 0)
					{
						SetClusterBit(array3, num13 / fragsPerBlock - 1);
					}
				}
				num16 += num13 - num12;
				num18 = num13;
			}
			for (int k = num18; k + fragsPerBlock <= num13; k += fragsPerBlock)
			{
				for (int l = 0; l < fragsPerBlock; l++)
				{
					SetFragBit(array3, freeoff, k + l);
				}
				num15++;
				if (superblock.ContigSumSize > 0)
				{
					SetClusterBit(array3, k / fragsPerBlock);
				}
			}
			int num22 = num18 + (num13 - num18) / fragsPerBlock * fragsPerBlock;
			if (num22 < num13)
			{
				int num23 = num13 - num22;
				for (int m = num22; m < num13; m++)
				{
					SetFragBit(array3, freeoff, m);
				}
				num16 += num23;
				AddFrsum(array3, num23);
			}
			int num24 = ReadCgInt32(array3, 28);
			int num25 = ReadCgInt32(array3, 36);
			num24 += (int)num15;
			num25 += (int)num16;
			WriteCgInt32(array3, 28, num24);
			WriteCgInt32(array3, 36, num25);
			if (superblock.ContigSumSize > 0)
			{
				RecomputeClusterSummary(array3, superblock.ContigSumSize, num13 / fragsPerBlock);
			}
			superblock.TotalDataBlocks += num13 - num12;
			superblock.FreeBlocks += num15;
			superblock.FreeFragments += num16;
			int dirs = ReadCgInt32(array3, 24);
			int nifree = ReadCgInt32(array3, 32);
			WriteCsumEntry(array2, num8, dirs, num24, nifree, num25);
			_stream.Position = num14;
			_stream.Write(array3, 0, array3.Length);
		}
		if (num2 > numCylGroups)
		{
			Console.Write("super-block backups (for fsck_ffs -b #) at:\n");
			string text = "";
			for (int n = numCylGroups; n < num2; n++)
			{
				long num26 = (long)n * (long)cylGroupSize;
				int num27 = (int)(Math.Min(num26 + cylGroupSize, num) - num26);
				byte[] array4 = InitNewCylinderGroup(n, num27, inodesPerGroup, num6, fragsPerBlock, cylGroupSize, superblockLocation, cblkNo, iblkNo, dblkNo, superblock.ContigSumSize, superblock.CgSize, superblock.Magic);
				long position = num26 * fSize + (long)cblkNo * (long)fSize;
				_stream.Position = position;
				_stream.Write(array4, 0, array4.Length);
				WriteNewInodeTable(n, num26, inodesPerGroup, iblkNo, num6);
				int num28 = ReadCgInt32(array4, 24);
				int num29 = ReadCgInt32(array4, 28);
				int num30 = ReadCgInt32(array4, 32);
				int num31 = ReadCgInt32(array4, 36);
				superblock.FreeBlocks += num29;
				superblock.FreeFragments += num31;
				superblock.FreeInodes += num30;
				superblock.Directories += num28;
				superblock.TotalDataBlocks += num27 - dblkNo + superblockLocation;
				WriteCsumEntry(array2, n, num28, num29, num30, num31);
				long value2 = (num26 + superblockLocation) * fSize / 512;
				string value3 = ((n < num2 - 1) ? "," : "");
				string text2 = $" {value2}{value3}";
				if (text.Length + text2.Length > 76)
				{
					Console.WriteLine(text);
					text = "";
				}
				text += text2;
			}
			if (text.Length > 0)
			{
				Console.WriteLine(text);
			}
		}
		if (num5 > num4 && num2 - numCylGroups >= 2)
		{
			int num32 = (int)(superblock.CsAddr / cylGroupSize);
			long num33 = (long)num32 * (long)cylGroupSize;
			long num34 = num33 * fSize + (long)cblkNo * (long)fSize;
			byte[] array5 = ReadCgBlock(num34);
			int freeoff2 = ReadCgInt32(array5, 96);
			long num35 = superblock.CsAddr - num33;
			for (long num36 = num35; num36 < num35 + num4 && num36 < cylGroupSize; num36++)
			{
				SetFragBit(array5, freeoff2, (int)num36);
			}
			int num37 = num4 / fragsPerBlock;
			int num38 = num4 % fragsPerBlock;
			int num39 = ReadCgInt32(array5, 28) + num37;
			int num40 = ReadCgInt32(array5, 36) + num38;
			WriteCgInt32(array5, 28, num39);
			WriteCgInt32(array5, 36, num40);
			superblock.FreeBlocks += num37;
			superblock.FreeFragments += num38;
			if (superblock.ContigSumSize > 0)
			{
				for (long num41 = num35; num41 + fragsPerBlock <= num35 + num4; num41 += fragsPerBlock)
				{
					SetClusterBit(array5, (int)(num41 / fragsPerBlock));
				}
				int num42 = ReadCgInt32(array5, 20);
				RecomputeClusterSummary(array5, superblock.ContigSumSize, num42 / fragsPerBlock);
			}
			int dirs2 = ReadCgInt32(array5, 24);
			int nifree2 = ReadCgInt32(array5, 32);
			WriteCsumEntry(array2, num32, dirs2, num39, nifree2, num40);
			_stream.Position = num34;
			_stream.Write(array5, 0, array5.Length);
			long num43 = (superblock.CsAddr = (long)numCylGroups * (long)cylGroupSize + dblkNo);
			int num45 = (int)(num43 / cylGroupSize);
			long num46 = (long)num45 * (long)cylGroupSize;
			long num47 = num46 * fSize + (long)cblkNo * (long)fSize;
			byte[] array6 = ReadCgBlock(num47);
			int freeoff3 = ReadCgInt32(array6, 96);
			long num48 = num43 - num46;
			for (long num49 = num48; num49 < num48 + num5 && num49 < cylGroupSize; num49++)
			{
				ClearFragBit(array6, freeoff3, (int)num49);
			}
			int num50 = num5 / fragsPerBlock;
			int num51 = num5 % fragsPerBlock;
			int num52 = ReadCgInt32(array6, 28) - num50;
			int num53 = ReadCgInt32(array6, 36) - num51;
			if (num51 > 0)
			{
				num52--;
				num53 += fragsPerBlock;
			}
			WriteCgInt32(array6, 28, num52);
			WriteCgInt32(array6, 36, num53);
			superblock.FreeBlocks -= num50 + ((num51 > 0) ? 1 : 0);
			superblock.FreeFragments -= num51 - ((num51 > 0) ? fragsPerBlock : 0);
			superblock.TotalDataBlocks -= num5;
			if (superblock.ContigSumSize > 0)
			{
				for (long num54 = num48; num54 + fragsPerBlock <= num48 + num5; num54 += fragsPerBlock)
				{
					ClearClusterBit(array6, (int)(num54 / fragsPerBlock));
				}
				if (num51 > 0)
				{
					ClearClusterBit(array6, (int)((num48 + num5) / fragsPerBlock));
				}
				int num55 = ReadCgInt32(array6, 20);
				RecomputeClusterSummary(array6, superblock.ContigSumSize, num55 / fragsPerBlock);
			}
			if (num51 > 0)
			{
				AddFrsum(array6, fragsPerBlock - num51);
			}
			int dirs3 = ReadCgInt32(array6, 24);
			int nifree3 = ReadCgInt32(array6, 32);
			WriteCsumEntry(array2, num45, dirs3, num52, nifree3, num53);
			_stream.Position = num47;
			_stream.Write(array6, 0, array6.Length);
		}
		else if (num5 > num4)
		{
			superblock.TotalDataBlocks -= num5 - num4;
		}
		_stream.Position = superblock.CsAddr * fSize;
		_stream.Write(array2, 0, Math.Min(array2.Length, num3));
		superblock.MountPoint = "";
		_stream.Position = 65536L;
		superblock.WriteTo(Writer);
		Writer.Flush();
		for (int num56 = 1; num56 < num2; num56++)
		{
			long num57 = (long)num56 * (long)cylGroupSize;
			long num58 = num57 * fSize + (long)superblockLocation * (long)fSize;
			int num59 = cylGroupSize;
			if (num56 == num2 - 1)
			{
				num59 = (int)(num - num57);
			}
			if (num58 + 8192 <= num57 * fSize + (long)num59 * (long)fSize)
			{
				_stream.Position = num58;
				superblock.WriteTo(Writer);
			}
		}
		Writer.Flush();
		ReadSuperblock(65536L);
		Console.WriteLine($"growfs: filesystem grown to {newSizeBytes / 1048576} MB ({num} frags, {num2} cylinder groups).");
	}

	private byte[] ReadCgBlock(long offset)
	{
		int cgSize = Superblock.CgSize;
		byte[] array = new byte[cgSize];
		_stream.Position = offset;
		ReadFully(array, 0, cgSize);
		return array;
	}

	private static int ReadCgInt32(byte[] data, int offset)
	{
		return BitConverter.ToInt32(data, offset);
	}

	private static void WriteCgInt32(byte[] data, int offset, int value)
	{
		Array.Copy(BitConverter.GetBytes(value), 0, data, offset, 4);
	}

	private static void WriteCgInt64(byte[] data, int offset, long value)
	{
		Array.Copy(BitConverter.GetBytes(value), 0, data, offset, 8);
	}

	private static void SetFragBit(byte[] cgData, int freeoff, int fragIndex)
	{
		int num = freeoff + fragIndex / 8;
		int num2 = fragIndex % 8;
		if (num < cgData.Length)
		{
			cgData[num] |= (byte)(1 << num2);
		}
	}

	private static void ClearFragBit(byte[] cgData, int freeoff, int fragIndex)
	{
		int num = freeoff + fragIndex / 8;
		int num2 = fragIndex % 8;
		if (num < cgData.Length)
		{
			cgData[num] &= (byte)(~(1 << num2));
		}
	}

	private static void SetClusterBit(byte[] cgData, int blockIndex)
	{
		int num = ReadCgInt32(cgData, 108);
		if (num != 0)
		{
			int num2 = num + blockIndex / 8;
			int num3 = blockIndex % 8;
			if (num2 < cgData.Length)
			{
				cgData[num2] |= (byte)(1 << num3);
			}
		}
	}

	private static void ClearClusterBit(byte[] cgData, int blockIndex)
	{
		int num = ReadCgInt32(cgData, 108);
		if (num != 0)
		{
			int num2 = num + blockIndex / 8;
			int num3 = blockIndex % 8;
			if (num2 < cgData.Length)
			{
				cgData[num2] &= (byte)(~(1 << num3));
			}
		}
	}

	private static void AddFrsum(byte[] cgData, int size)
	{
		if (size > 0 && size < 8)
		{
			int offset = 52 + size * 4;
			int num = ReadCgInt32(cgData, offset);
			WriteCgInt32(cgData, offset, num + 1);
		}
	}

	private static void SubtractFrsum(byte[] cgData, int size)
	{
		if (size > 0 && size < 8)
		{
			int offset = 52 + size * 4;
			int num = ReadCgInt32(cgData, offset);
			if (num > 0)
			{
				WriteCgInt32(cgData, offset, num - 1);
			}
		}
	}

	private static void RecomputeClusterSummary(byte[] cgData, int contigSumSize, int nclusterblks)
	{
		int num = ReadCgInt32(cgData, 104);
		int num2 = ReadCgInt32(cgData, 108);
		if (num == 0 || num2 == 0)
		{
			return;
		}
		for (int i = 1; i <= contigSumSize; i++)
		{
			WriteCgInt32(cgData, num + i * 4, 0);
		}
		int num3 = 0;
		for (int j = 0; j < nclusterblks; j++)
		{
			int num4 = num2 + j / 8;
			int num5 = j % 8;
			if (num4 < cgData.Length && (cgData[num4] & (1 << num5)) != 0)
			{
				num3++;
			}
			else if (num3 > 0)
			{
				int num6 = Math.Min(num3, contigSumSize);
				int num7 = ReadCgInt32(cgData, num + num6 * 4);
				WriteCgInt32(cgData, num + num6 * 4, num7 + 1);
				num3 = 0;
			}
		}
		if (num3 > 0)
		{
			int num8 = Math.Min(num3, contigSumSize);
			int num9 = ReadCgInt32(cgData, num + num8 * 4);
			WriteCgInt32(cgData, num + num8 * 4, num9 + 1);
		}
	}

	private static void WriteCsumEntry(byte[] csSummary, int cgIndex, int dirs, int nbfree, int nifree, int nffree)
	{
		int num = cgIndex * 16;
		if (num + 16 <= csSummary.Length)
		{
			WriteCgInt32(csSummary, num, dirs);
			WriteCgInt32(csSummary, num + 4, nbfree);
			WriteCgInt32(csSummary, num + 8, nifree);
			WriteCgInt32(csSummary, num + 12, nffree);
		}
	}

	private byte[] InitNewCylinderGroup(int cgIndex, int ndblk, int inodesPerGroup, long timestamp, int fragsPerBlock, int fragsPerGroup, int sblkno, int cblkno, int iblkno, int dblkno, int contigSumSize, int cgSize, int magic)
	{
		int fSize = Superblock.FSize;
		int bSize = Superblock.BSize;
		int num = (Superblock.IsUfs2 ? 256 : 128);
		int num2 = 168;
		int num3 = (inodesPerGroup + 7) / 8;
		int num4 = (fragsPerGroup + 7) / 8;
		int num5 = ((magic != 424935705) ? (num2 + 4 + 2) : num2);
		int num6 = num5 + num3;
		int value = num6 + num4;
		int num7 = 0;
		int num8 = 0;
		int num9 = 0;
		if (contigSumSize > 0)
		{
			num7 = ndblk / fragsPerBlock;
			num8 = AlignUp(num6 + (fragsPerGroup + 7) / 8, 4) - 4;
			num9 = num8 + (contigSumSize + 1) * 4;
			int num10 = fragsPerGroup / fragsPerBlock;
			value = num9 + (num10 + 7) / 8;
		}
		byte[] array = new byte[Math.Max(AlignUp(value, fSize), cgSize)];
		WriteCgInt32(array, 4, 590421);
		WriteCgInt32(array, 8, (int)(timestamp & 0xFFFFFFFFu));
		WriteCgInt32(array, 12, cgIndex);
		WriteCgInt32(array, 20, ndblk);
		int num11 = ndblk - dblkno + sblkno;
		int value2 = num11 / fragsPerBlock;
		int value3 = num11 % fragsPerBlock;
		WriteCgInt32(array, 24, 0);
		WriteCgInt32(array, 28, value2);
		WriteCgInt32(array, 32, inodesPerGroup);
		WriteCgInt32(array, 36, value3);
		WriteCgInt32(array, 92, num5);
		WriteCgInt32(array, 96, num6);
		WriteCgInt32(array, 100, value);
		WriteCgInt32(array, 104, num8);
		WriteCgInt32(array, 108, num9);
		WriteCgInt32(array, 112, num7);
		WriteCgInt32(array, 116, inodesPerGroup);
		int num12 = bSize / num;
		int value4 = ((magic == 424935705) ? Math.Min(inodesPerGroup, 2 * num12) : 0);
		WriteCgInt32(array, 120, value4);
		WriteCgInt64(array, 136, timestamp);
		if (magic == 72020)
		{
			WriteCgInt32(array, 84, num2);
			WriteCgInt32(array, 88, num2 + 4);
		}
		for (int i = 0; i < sblkno && i < ndblk; i++)
		{
			SetFragBit(array, num6, i);
		}
		for (int j = dblkno; j < ndblk; j++)
		{
			SetFragBit(array, num6, j);
		}
		int num13 = num11 % fragsPerBlock;
		if (num13 > 0 && num13 < fragsPerBlock)
		{
			int offset = 52 + num13 * 4;
			WriteCgInt32(array, offset, ReadCgInt32(array, offset) + 1);
		}
		if (contigSumSize > 0)
		{
			byte[] array2 = new byte[(num7 + 7) / 8];
			for (int k = 0; k < num7; k++)
			{
				int num14 = k * fragsPerBlock;
				bool flag = true;
				for (int l = 0; l < fragsPerBlock; l++)
				{
					int num15 = num14 + l;
					if (num15 >= ndblk)
					{
						flag = false;
						break;
					}
					int num16 = num6 + num15 / 8;
					int num17 = num15 % 8;
					if (num16 >= array.Length || (array[num16] & (1 << num17)) == 0)
					{
						flag = false;
						break;
					}
				}
				if (flag)
				{
					array2[k / 8] |= (byte)(1 << k % 8);
				}
			}
			for (int m = 0; m < array2.Length && num9 + m < array.Length; m++)
			{
				array[num9 + m] = array2[m];
			}
			int num18 = 0;
			for (int n = 0; n < num7; n++)
			{
				if ((array2[n / 8] & (1 << n % 8)) != 0)
				{
					num18++;
				}
				else if (num18 > 0)
				{
					int num19 = Math.Min(num18, contigSumSize);
					int offset2 = num8 + num19 * 4;
					WriteCgInt32(array, offset2, ReadCgInt32(array, offset2) + 1);
					num18 = 0;
				}
			}
			if (num18 > 0)
			{
				int num20 = Math.Min(num18, contigSumSize);
				int offset3 = num8 + num20 * 4;
				WriteCgInt32(array, offset3, ReadCgInt32(array, offset3) + 1);
			}
		}
		return array;
	}

	private void WriteNewInodeTable(int cgIndex, long cgStartFrag, int inodesPerGroup, int iblkno, long timestamp)
	{
		Ufs2Superblock superblock = Superblock;
		int num = (superblock.IsUfs2 ? 256 : 128);
		int bSize = superblock.BSize;
		int fSize = superblock.FSize;
		int num2 = bSize / num;
		int num3 = (superblock.IsUfs2 ? Math.Min(inodesPerGroup, 2 * num2) : inodesPerGroup);
		long position = cgStartFrag * fSize + (long)iblkno * (long)fSize;
		int num4 = (superblock.IsUfs2 ? 80 : 108);
		Random random = new Random(cgIndex + 1);
		byte[] array = new byte[inodesPerGroup * num];
		for (int i = 0; i < inodesPerGroup; i++)
		{
			if (i < num3)
			{
				int num5 = random.Next(1, int.MaxValue);
				int num6 = i * num + num4;
				array[num6] = (byte)(num5 & 0xFF);
				array[num6 + 1] = (byte)((num5 >> 8) & 0xFF);
				array[num6 + 2] = (byte)((num5 >> 16) & 0xFF);
				array[num6 + 3] = (byte)((num5 >> 24) & 0xFF);
			}
		}
		_stream.Position = position;
		_stream.Write(array, 0, array.Length);
	}

	private static int AlignUp(int value, int alignment)
	{
		return (value + alignment - 1) / alignment * alignment;
	}

	public FsckResult FsckUfs(bool preen = false, bool debug = false)
	{
		FsckResult fsckResult = new FsckResult();
		Ufs2Superblock superblock = Superblock;
		fsckResult.Messages.Add("** Checking " + (superblock.IsUfs1 ? "UFS1" : "UFS2") + " filesystem image: " + ImagePath);
		if (!superblock.IsValid)
		{
			fsckResult.Errors.Add("BAD SUPER BLOCK: MAGIC NUMBER WRONG");
			fsckResult.Clean = false;
			return fsckResult;
		}
		if (superblock.BSize <= 0 || superblock.FSize <= 0 || superblock.FragsPerBlock <= 0)
		{
			fsckResult.Errors.Add("BAD SUPER BLOCK: INVALID BLOCK/FRAGMENT SIZE");
			fsckResult.Clean = false;
			return fsckResult;
		}
		if (superblock.NumCylGroups <= 0 || superblock.InodesPerGroup <= 0 || superblock.CylGroupSize <= 0)
		{
			fsckResult.Errors.Add("BAD SUPER BLOCK: INVALID CYLINDER GROUP PARAMETERS");
			fsckResult.Clean = false;
			return fsckResult;
		}
		if (superblock.TotalBlocks <= 0)
		{
			fsckResult.Errors.Add("BAD SUPER BLOCK: INVALID TOTAL SIZE");
			fsckResult.Clean = false;
			return fsckResult;
		}
		long num = (long)superblock.NumCylGroups * (long)superblock.InodesPerGroup;
		if (num > int.MaxValue)
		{
			throw new InvalidOperationException($"Filesystem has too many inodes ({num}) for fsck to handle.");
		}
		int num2 = (int)num;
		_ = superblock.IsUfs1;
		long totalBlocks = superblock.TotalBlocks;
		int fragsPerBlock = superblock.FragsPerBlock;
		byte[] array = new byte[num2];
		int[] array2 = new int[num2];
		short[] array3 = new short[num2];
		Dictionary<long, uint> dictionary = new Dictionary<long, uint>();
		fsckResult.Messages.Add("** Phase 1 - Check Blocks and Sizes");
		int num3 = 0;
		int num4 = 0;
		long num5 = 0L;
		for (uint num6 = 0u; num6 < (uint)num2; num6++)
		{
			Ufs2Inode ufs2Inode;
			try
			{
				ufs2Inode = ReadInode(num6);
			}
			catch
			{
				if (debug)
				{
					fsckResult.Messages.Add($"  Cannot read inode {num6}");
				}
				continue;
			}
			if (ufs2Inode.Mode == 0)
			{
				array[num6] = 0;
				continue;
			}
			array3[num6] = ufs2Inode.NLink;
			if (ufs2Inode.IsDirectory)
			{
				array[num6] = 2;
				num4++;
				if (ufs2Inode.Size % 512 != 0L)
				{
					fsckResult.Warnings.Add($"DIRECTORY INODE {num6}: SIZE {ufs2Inode.Size} NOT MULTIPLE OF DIRBLKSIZ ({512})");
					fsckResult.Clean = false;
				}
			}
			else if (ufs2Inode.IsRegularFile)
			{
				array[num6] = 1;
				num3++;
			}
			else
			{
				array[num6] = 3;
				num3++;
			}
			for (int i = 0; i < 12; i++)
			{
				long num7 = ufs2Inode.DirectBlocks[i];
				if (num7 == 0L)
				{
					continue;
				}
				if (num7 < 0 || num7 >= totalBlocks)
				{
					fsckResult.Errors.Add($"INODE {num6}: DIRECT BLOCK {i} OUT OF RANGE ({num7}, max {totalBlocks - 1})");
					fsckResult.Clean = false;
					continue;
				}
				if (dictionary.TryGetValue(num7, out var value))
				{
					fsckResult.Errors.Add($"BLOCK {num7} CLAIMED BY INODE {value} AND INODE {num6} (DUP)");
					fsckResult.Clean = false;
				}
				else
				{
					dictionary[num7] = num6;
				}
				num5++;
			}
			for (int j = 0; j < 3; j++)
			{
				long num8 = ufs2Inode.IndirectBlocks[j];
				if (num8 == 0L)
				{
					continue;
				}
				if (num8 < 0 || num8 >= totalBlocks)
				{
					fsckResult.Errors.Add($"INODE {num6}: INDIRECT BLOCK {j} OUT OF RANGE ({num8}, max {totalBlocks - 1})");
					fsckResult.Clean = false;
					continue;
				}
				if (dictionary.TryGetValue(num8, out var value2))
				{
					fsckResult.Errors.Add($"BLOCK {num8} CLAIMED BY INODE {value2} AND INODE {num6} (DUP)");
					fsckResult.Clean = false;
				}
				else
				{
					dictionary[num8] = num6;
				}
				num5++;
			}
			if (ufs2Inode.NLink <= 0 && ufs2Inode.Mode != 0)
			{
				fsckResult.Warnings.Add($"INODE {num6}: ALLOCATED WITH ZERO LINK COUNT");
				fsckResult.Clean = false;
			}
		}
		if (debug)
		{
			fsckResult.Messages.Add($"  Phase 1: {num3} files, {num4} dirs, {num5} blocks in use");
		}
		fsckResult.Messages.Add("** Phase 2 - Check Pathnames");
		bool[] array4 = new bool[num2];
		array4[2] = true;
		if (array[2] != 2)
		{
			fsckResult.Errors.Add("ROOT INODE IS NOT A DIRECTORY");
			fsckResult.Clean = false;
		}
		else
		{
			HashSet<uint> hashSet = new HashSet<uint>();
			Queue<uint> queue = new Queue<uint>();
			queue.Enqueue(2u);
			hashSet.Add(2u);
			while (queue.Count > 0)
			{
				uint num9 = queue.Dequeue();
				List<Ufs2DirectoryEntry> list;
				try
				{
					list = ListDirectory(num9);
				}
				catch
				{
					fsckResult.Warnings.Add($"CANNOT READ DIRECTORY INODE {num9}");
					fsckResult.Clean = false;
					continue;
				}
				bool flag = false;
				bool flag2 = false;
				foreach (Ufs2DirectoryEntry item in list)
				{
					if (item.Name == ".")
					{
						flag = true;
					}
					if (item.Name == "..")
					{
						flag2 = true;
					}
				}
				if (!flag)
				{
					fsckResult.Warnings.Add($"DIRECTORY INODE {num9}: MISSING '.' ENTRY");
					fsckResult.Clean = false;
				}
				if (!flag2)
				{
					fsckResult.Warnings.Add($"DIRECTORY INODE {num9}: MISSING '..' ENTRY");
					fsckResult.Clean = false;
				}
				Ufs2DirectoryEntry ufs2DirectoryEntry = list.Find((Ufs2DirectoryEntry e) => e.Name == ".");
				if (ufs2DirectoryEntry != null && ufs2DirectoryEntry.Inode != num9)
				{
					fsckResult.Warnings.Add($"DIRECTORY INODE {num9}: '.' POINTS TO INODE {ufs2DirectoryEntry.Inode} (SHOULD BE {num9})");
					fsckResult.Clean = false;
				}
				foreach (Ufs2DirectoryEntry item2 in list)
				{
					if (item2.Name == "." || item2.Name == "..")
					{
						if (item2.Inode < (uint)num2)
						{
							array2[item2.Inode]++;
						}
						continue;
					}
					uint inode = item2.Inode;
					if (inode >= (uint)num2)
					{
						fsckResult.Errors.Add($"DIRECTORY INODE {num9}: ENTRY '{item2.Name}' INODE {inode} OUT OF RANGE");
						fsckResult.Clean = false;
					}
					else if (array[inode] == 0)
					{
						fsckResult.Warnings.Add($"DIRECTORY INODE {num9}: ENTRY '{item2.Name}' REFERENCES UNALLOCATED INODE {inode}");
						fsckResult.Clean = false;
					}
					else
					{
						array4[inode] = true;
						array2[inode]++;
						if (array[inode] == 2 && !hashSet.Contains(inode))
						{
							hashSet.Add(inode);
							queue.Enqueue(inode);
						}
					}
				}
			}
		}
		fsckResult.Messages.Add("** Phase 3 - Check Connectivity");
		int num10 = 0;
		for (uint num11 = 2u; num11 < (uint)num2; num11++)
		{
			if (array[num11] != 0 && !array4[num11])
			{
				num10++;
				fsckResult.Warnings.Add($"UNREF INODE {num11} (MODE=0x{ReadInode(num11).Mode:X4})");
				fsckResult.Clean = false;
				if (preen)
				{
					fsckResult.Messages.Add($"  RECONNECT? (inode {num11} would go to lost+found)");
				}
			}
		}
		if (debug)
		{
			fsckResult.Messages.Add($"  Phase 3: {num10} orphaned inodes");
		}
		fsckResult.Messages.Add("** Phase 4 - Check Reference Counts");
		int num12 = 0;
		for (uint num13 = 2u; num13 < (uint)num2; num13++)
		{
			if (array[num13] != 0)
			{
				int num14 = array2[num13];
				int num15 = array3[num13];
				if (num14 != num15)
				{
					num12++;
					fsckResult.Warnings.Add($"INODE {num13}: LINK COUNT {num15}, SHOULD BE {num14}");
					fsckResult.Clean = false;
				}
			}
		}
		if (debug)
		{
			fsckResult.Messages.Add($"  Phase 4: {num12} link count errors");
		}
		fsckResult.Messages.Add("** Phase 5 - Check Cylinder Groups");
		long num16 = 0L;
		long num17 = 0L;
		long num18 = 0L;
		long num19 = 0L;
		for (int num20 = 0; num20 < superblock.NumCylGroups; num20++)
		{
			long offset = (long)num20 * (long)superblock.CylGroupSize * superblock.FSize + (long)superblock.CblkNo * (long)superblock.FSize;
			byte[] array5;
			try
			{
				array5 = ReadCgBlock(offset);
			}
			catch
			{
				fsckResult.Errors.Add($"CG {num20}: CANNOT READ CYLINDER GROUP HEADER");
				fsckResult.Clean = false;
				continue;
			}
			int num21 = ReadCgInt32(array5, 4);
			if (num21 != 590421)
			{
				fsckResult.Errors.Add($"CG {num20}: BAD MAGIC NUMBER 0x{num21:X} (expected 0x{590421:X})");
				fsckResult.Clean = false;
				continue;
			}
			int num22 = ReadCgInt32(array5, 12);
			if (num22 != num20)
			{
				fsckResult.Warnings.Add($"CG {num20}: CG INDEX MISMATCH ({num22} != {num20})");
				fsckResult.Clean = false;
			}
			int num23 = ReadCgInt32(array5, 24);
			int num24 = ReadCgInt32(array5, 28);
			int num25 = ReadCgInt32(array5, 32);
			int num26 = ReadCgInt32(array5, 36);
			num19 += num23;
			num16 += num24;
			num17 += num25;
			num18 += num26;
			int num27 = ReadCgInt32(array5, 92);
			int num28 = 0;
			int num29 = 0;
			for (int num30 = 0; num30 < superblock.InodesPerGroup; num30++)
			{
				uint num31 = (uint)((long)num20 * (long)superblock.InodesPerGroup + num30);
				if (num31 >= (uint)num2)
				{
					break;
				}
				int num32 = num27 + num30 / 8;
				int num33 = num30 % 8;
				bool flag3 = num32 < array5.Length && (array5[num32] & (1 << num33)) != 0;
				bool flag4 = array[num31] != 0;
				if (flag3 && !flag4)
				{
					if (debug)
					{
						fsckResult.Messages.Add($"  CG {num20}: INODE {num31} BITMAP USED BUT INODE UNALLOCATED");
					}
					num28++;
				}
				else if (flag3)
				{
					num28++;
				}
				else if (!flag3 && flag4)
				{
					fsckResult.Warnings.Add($"CG {num20}: INODE {num31} ALLOCATED BUT NOT MARKED IN BITMAP");
					fsckResult.Clean = false;
					num28++;
				}
				else
				{
					num29++;
				}
			}
			if (num29 != num25)
			{
				fsckResult.Warnings.Add($"CG {num20}: FREE INODE COUNT WRONG ({num25} should be {num29})");
				fsckResult.Clean = false;
			}
		}
		if (num16 != superblock.FreeBlocks)
		{
			fsckResult.Warnings.Add($"FREE BLOCK COUNT WRONG IN SUPERBLOCK (sb={superblock.FreeBlocks}, cg total={num16})");
			fsckResult.Clean = false;
		}
		if (num17 != superblock.FreeInodes)
		{
			fsckResult.Warnings.Add($"FREE INODE COUNT WRONG IN SUPERBLOCK (sb={superblock.FreeInodes}, cg total={num17})");
			fsckResult.Clean = false;
		}
		if (num19 != superblock.Directories)
		{
			fsckResult.Warnings.Add($"DIRECTORY COUNT WRONG IN SUPERBLOCK (sb={superblock.Directories}, cg total={num19})");
			fsckResult.Clean = false;
		}
		fsckResult.Files = num3;
		fsckResult.Directories = num4;
		long totalDataBlocks = superblock.TotalDataBlocks;
		fsckResult.UsedBlocks = totalDataBlocks - superblock.FreeBlocks * fragsPerBlock - superblock.FreeFragments;
		fsckResult.FreeBlocks = superblock.FreeBlocks * fragsPerBlock + superblock.FreeFragments;
		fsckResult.UsedInodes = num2 - superblock.FreeInodes;
		fsckResult.FreeInodes = superblock.FreeInodes;
		long num34 = superblock.FreeBlocks * fragsPerBlock + superblock.FreeFragments;
		if (totalDataBlocks > 0 && num34 > 0)
		{
			fsckResult.Fragmentation = (double)superblock.FreeFragments / (double)num34 * 100.0;
		}
		if (fsckResult.Clean)
		{
			fsckResult.Messages.Add("** " + ImagePath + " is clean");
		}
		fsckResult.Messages.Add($"{fsckResult.Files + fsckResult.Directories} files, {fsckResult.UsedBlocks} used, {fsckResult.FreeBlocks} free ({fsckResult.Fragmentation:F1}% fragmentation)");
		return fsckResult;
	}

	private void ReadFully(byte[] buffer, int offset, int count)
	{
		int num;
		for (int i = 0; i < count; i += num)
		{
			num = _stream.Read(buffer, offset + i, count - i);
			if (num == 0)
			{
				throw new EndOfStreamException($"Unexpected end of stream: expected {count} bytes at offset {_stream.Position - i}, got {i}.");
			}
		}
	}

	public void Dispose()
	{
		_writer?.Dispose();
		_reader?.Dispose();
		if (!_leaveOpen)
		{
			_stream?.Dispose();
		}
	}
}
