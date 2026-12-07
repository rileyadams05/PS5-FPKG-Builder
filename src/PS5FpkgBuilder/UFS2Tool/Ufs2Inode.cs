using System.IO;

namespace UFS2Tool;

public class Ufs2Inode
{
	public ushort Mode { get; set; }

	public short NLink { get; set; }

	public uint Uid { get; set; }

	public uint Gid { get; set; }

	public uint BlkSize { get; set; }

	public long Size { get; set; }

	public long Blocks { get; set; }

	public long AccessTime { get; set; }

	public long ModTime { get; set; }

	public long ChangeTime { get; set; }

	public long CreateTime { get; set; }

	public int ATimeNsec { get; set; }

	public int MTimeNsec { get; set; }

	public int CTimeNsec { get; set; }

	public int CreateTimeNsec { get; set; }

	public int Generation { get; set; }

	public uint KernFlags { get; set; }

	public uint Flags { get; set; }

	public int ExtSize { get; set; }

	public uint DirDepth { get; set; }

	public long[] DirectBlocks { get; set; } = new long[12];

	public long[] IndirectBlocks { get; set; } = new long[3];

	public bool IsDirectory => (Mode & 0xF000) == 16384;

	public bool IsRegularFile => (Mode & 0xF000) == 32768;

	public bool IsSymlink => (Mode & 0xF000) == 40960;

	public void WriteTo(BinaryWriter writer)
	{
		long position = writer.BaseStream.Position;
		writer.Write(Mode);
		writer.Write(NLink);
		writer.Write(Uid);
		writer.Write(Gid);
		writer.Write(BlkSize);
		writer.Write(Size);
		writer.Write(Blocks);
		writer.Write(AccessTime);
		writer.Write(ModTime);
		writer.Write(ChangeTime);
		writer.Write(CreateTime);
		writer.Write(MTimeNsec);
		writer.Write(ATimeNsec);
		writer.Write(CTimeNsec);
		writer.Write(CreateTimeNsec);
		writer.Write(Generation);
		writer.Write(KernFlags);
		writer.Write(Flags);
		writer.Write(ExtSize);
		writer.Write(0L);
		writer.Write(0L);
		for (int i = 0; i < 12; i++)
		{
			writer.Write(DirectBlocks[i]);
		}
		for (int j = 0; j < 3; j++)
		{
			writer.Write(IndirectBlocks[j]);
		}
		writer.Write(0L);
		writer.Write(DirDepth);
		writer.Write(0);
		long num = writer.BaseStream.Position - position;
		if (num < 256)
		{
			writer.Write(new byte[256 - num]);
		}
	}

	public static Ufs2Inode ReadFrom(BinaryReader reader)
	{
		Ufs2Inode ufs2Inode = new Ufs2Inode
		{
			Mode = reader.ReadUInt16(),
			NLink = reader.ReadInt16(),
			Uid = reader.ReadUInt32(),
			Gid = reader.ReadUInt32(),
			BlkSize = reader.ReadUInt32(),
			Size = reader.ReadInt64(),
			Blocks = reader.ReadInt64(),
			AccessTime = reader.ReadInt64(),
			ModTime = reader.ReadInt64(),
			ChangeTime = reader.ReadInt64(),
			CreateTime = reader.ReadInt64(),
			MTimeNsec = reader.ReadInt32(),
			ATimeNsec = reader.ReadInt32(),
			CTimeNsec = reader.ReadInt32(),
			CreateTimeNsec = reader.ReadInt32(),
			Generation = reader.ReadInt32(),
			KernFlags = reader.ReadUInt32(),
			Flags = reader.ReadUInt32(),
			ExtSize = reader.ReadInt32()
		};
		reader.ReadInt64();
		reader.ReadInt64();
		ufs2Inode.DirectBlocks = new long[12];
		for (int i = 0; i < 12; i++)
		{
			ufs2Inode.DirectBlocks[i] = reader.ReadInt64();
		}
		ufs2Inode.IndirectBlocks = new long[3];
		for (int j = 0; j < 3; j++)
		{
			ufs2Inode.IndirectBlocks[j] = reader.ReadInt64();
		}
		reader.ReadInt64();
		ufs2Inode.DirDepth = reader.ReadUInt32();
		reader.ReadInt32();
		long num = 248L;
		int num2 = 256 - (int)num;
		if (num2 > 0)
		{
			reader.ReadBytes(num2);
		}
		return ufs2Inode;
	}
}
