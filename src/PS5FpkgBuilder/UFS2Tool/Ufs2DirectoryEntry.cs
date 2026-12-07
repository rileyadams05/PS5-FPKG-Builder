using System;
using System.IO;
using System.Text;

namespace UFS2Tool;

public class Ufs2DirectoryEntry
{
	public uint Inode { get; set; }

	public ushort RecordLength { get; set; }

	public byte FileType { get; set; }

	public byte NameLength { get; set; }

	public string Name { get; set; } = "";

	public static ushort CalculateRecordLength(int nameLength, bool isUfs2)
	{
		int num = 8 + nameLength + 1;
		int num2 = 3;
		return (ushort)((num + num2) & ~num2);
	}

	public void WriteTo(BinaryWriter writer)
	{
		writer.Write(Inode);
		writer.Write(RecordLength);
		writer.Write(FileType);
		writer.Write(NameLength);
		byte[] array = new byte[RecordLength - 8];
		Encoding.ASCII.GetBytes(Name, 0, Math.Min(Name.Length, array.Length), array, 0);
		writer.Write(array);
	}

	public static Ufs2DirectoryEntry ReadFrom(BinaryReader reader)
	{
		Ufs2DirectoryEntry ufs2DirectoryEntry = new Ufs2DirectoryEntry
		{
			Inode = reader.ReadUInt32(),
			RecordLength = reader.ReadUInt16(),
			FileType = reader.ReadByte(),
			NameLength = reader.ReadByte()
		};
		int num = ufs2DirectoryEntry.RecordLength - 8;
		if (num > 0)
		{
			byte[] array = reader.ReadBytes(num);
			int count = Math.Min(ufs2DirectoryEntry.NameLength, array.Length);
			ufs2DirectoryEntry.Name = Encoding.ASCII.GetString(array, 0, count);
		}
		return ufs2DirectoryEntry;
	}
}
