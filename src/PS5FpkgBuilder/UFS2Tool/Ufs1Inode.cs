using System.IO;

namespace UFS2Tool;

public class Ufs1Inode
{
	public ushort Mode { get; set; }

	public short NLink { get; set; }

	public uint DirDepth { get; set; }

	public long Size { get; set; }

	public int AccessTime { get; set; }

	public int ATimeNsec { get; set; }

	public int ModTime { get; set; }

	public int MTimeNsec { get; set; }

	public int ChangeTime { get; set; }

	public int CTimeNsec { get; set; }

	public int[] DirectBlocks { get; set; } = new int[12];

	public int[] IndirectBlocks { get; set; } = new int[3];

	public uint Flags { get; set; }

	public int Blocks { get; set; }

	public int Generation { get; set; }

	public uint Uid { get; set; }

	public uint Gid { get; set; }

	public bool IsDirectory => (Mode & 0xF000) == 16384;

	public bool IsRegularFile => (Mode & 0xF000) == 32768;

	public bool IsSymlink => (Mode & 0xF000) == 40960;

	public void WriteTo(BinaryWriter writer)
	{
		long position = writer.BaseStream.Position;
		writer.Write(Mode);
		writer.Write(NLink);
		writer.Write(DirDepth);
		writer.Write(Size);
		writer.Write(AccessTime);
		writer.Write(ATimeNsec);
		writer.Write(ModTime);
		writer.Write(MTimeNsec);
		writer.Write(ChangeTime);
		writer.Write(CTimeNsec);
		for (int i = 0; i < 12; i++)
		{
			writer.Write(DirectBlocks[i]);
		}
		for (int j = 0; j < 3; j++)
		{
			writer.Write(IndirectBlocks[j]);
		}
		writer.Write(Flags);
		writer.Write(Blocks);
		writer.Write(Generation);
		writer.Write(Uid);
		writer.Write(Gid);
		long num = writer.BaseStream.Position - position;
		if (num < 128)
		{
			writer.Write(new byte[128 - num]);
		}
	}

	public static Ufs1Inode ReadFrom(BinaryReader reader)
	{
		long position = reader.BaseStream.Position;
		Ufs1Inode ufs1Inode = new Ufs1Inode
		{
			Mode = reader.ReadUInt16(),
			NLink = reader.ReadInt16(),
			DirDepth = reader.ReadUInt32(),
			Size = reader.ReadInt64(),
			AccessTime = reader.ReadInt32(),
			ATimeNsec = reader.ReadInt32(),
			ModTime = reader.ReadInt32(),
			MTimeNsec = reader.ReadInt32(),
			ChangeTime = reader.ReadInt32(),
			CTimeNsec = reader.ReadInt32(),
			DirectBlocks = new int[12]
		};
		for (int i = 0; i < 12; i++)
		{
			ufs1Inode.DirectBlocks[i] = reader.ReadInt32();
		}
		ufs1Inode.IndirectBlocks = new int[3];
		for (int j = 0; j < 3; j++)
		{
			ufs1Inode.IndirectBlocks[j] = reader.ReadInt32();
		}
		ufs1Inode.Flags = reader.ReadUInt32();
		ufs1Inode.Blocks = reader.ReadInt32();
		ufs1Inode.Generation = reader.ReadInt32();
		ufs1Inode.Uid = reader.ReadUInt32();
		ufs1Inode.Gid = reader.ReadUInt32();
		long num = reader.BaseStream.Position - position;
		int num2 = 128 - (int)num;
		if (num2 > 0)
		{
			reader.ReadBytes(num2);
		}
		return ufs1Inode;
	}
}
