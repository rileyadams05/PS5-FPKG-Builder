using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UFS2Tool;

internal sealed class Ufs2FileStream : Stream
{
	private readonly Stream _image;

	private readonly Ufs2Superblock _superblock;

	private readonly Ufs2Inode _inode;

	private readonly object _sync;

	private readonly bool _leaveOpen;

	private readonly Dictionary<long, byte[]> _pointerBlocks = new Dictionary<long, byte[]>();

	private long _position;

	public override bool CanRead => true;

	public override bool CanSeek => true;

	public override bool CanWrite => false;

	public override long Length => _inode.Size;

	public override long Position
	{
		get
		{
			return _position;
		}
		set
		{
			if (value < 0 || value > Length)
			{
				throw new ArgumentOutOfRangeException("value");
			}
			_position = value;
		}
	}

	public Ufs2FileStream(string imagePath, Ufs2Superblock superblock, Ufs2Inode inode)
	{
		_image = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576, FileOptions.RandomAccess);
		_superblock = superblock;
		_inode = inode;
		_sync = new object();
	}

	public Ufs2FileStream(Stream image, Ufs2Superblock superblock, Ufs2Inode inode, object sync, bool leaveOpen)
	{
		_image = image;
		_superblock = superblock;
		_inode = inode;
		_sync = sync;
		_leaveOpen = leaveOpen;
	}

	public override int Read(byte[] buffer, int offset, int count)
	{
		return Read(buffer.AsSpan(offset, count));
	}

	public override int Read(Span<byte> destination)
	{
		int num = checked((int)Math.Min(destination.Length, Length - _position));
		int num2 = 0;
		while (num2 < num)
		{
			long logicalBlock = _position / _superblock.BSize;
			int num3;
			checked
			{
				num3 = (int)unchecked(_position % _superblock.BSize);
			}
			int num4 = Math.Min(num - num2, _superblock.BSize - num3);
			long num5 = ResolveDataFragment(logicalBlock);
			if (num5 == 0L)
			{
				destination.Slice(num2, num4).Clear();
			}
			else
			{
				long num6 = checked(num5 * _superblock.FSize + num3);
				if (num6 < 0 || num6 + num4 > _image.Length)
				{
					throw new InvalidDataException("A UFS2 data pointer leaves the image.");
				}
				lock (_sync)
				{
					_image.Position = num6;
					_image.ReadExactly(destination.Slice(num2, num4));
				}
			}
			num2 += num4;
			_position += num4;
		}
		return num2;
	}

	private long ResolveDataFragment(long logicalBlock)
	{
		if (logicalBlock < 12)
		{
			return _inode.DirectBlocks[logicalBlock];
		}
		long num = logicalBlock - 12;
		int num2 = _superblock.BSize / (_superblock.IsUfs1 ? 4 : 8);
		if (num < num2)
		{
			return ReadPointer(_inode.IndirectBlocks[0], num);
		}
		num -= num2;
		long num3;
		checked
		{
			num3 = unchecked((long)num2) * unchecked((long)num2);
		}
		if (num < num3)
		{
			long fragment = ReadPointer(_inode.IndirectBlocks[1], num / num2);
			return ReadPointer(fragment, num % num2);
		}
		num -= num3;
		long num4 = checked(num3 * num2);
		if (num >= num4)
		{
			throw new IOException("The UFS2 file exceeds triple-indirect addressing.");
		}
		long fragment2 = ReadPointer(_inode.IndirectBlocks[2], num / num3);
		long num5 = num % num3;
		long fragment3 = ReadPointer(fragment2, num5 / num2);
		return ReadPointer(fragment3, num5 % num2);
	}

	private long ReadPointer(long fragment, long index)
	{
		if (fragment == 0L)
		{
			return 0L;
		}
		if (!_pointerBlocks.TryGetValue(fragment, out byte[] value))
		{
			long num = checked(fragment * _superblock.FSize);
			if (num < 0 || num + _superblock.BSize > _image.Length)
			{
				throw new InvalidDataException("A UFS2 indirect block leaves the image.");
			}
			value = new byte[_superblock.BSize];
			lock (_sync)
			{
				_image.Position = num;
				_image.ReadExactly(value);
			}
			if (_pointerBlocks.Count >= 64)
			{
				_pointerBlocks.Remove(_pointerBlocks.Keys.First());
			}
			_pointerBlocks[fragment] = value;
		}
		int num2 = (_superblock.IsUfs1 ? 4 : 8);
		int num3 = checked((int)index * num2);
		if (num3 < 0 || num3 + num2 > value.Length)
		{
			throw new InvalidDataException("A UFS2 indirect pointer index is invalid.");
		}
		if (num2 != 4)
		{
			return BinaryPrimitives.ReadInt64LittleEndian(value.AsSpan(num3, 8));
		}
		return BinaryPrimitives.ReadInt32LittleEndian(value.AsSpan(num3, 4));
	}

	public override long Seek(long offset, SeekOrigin origin)
	{
		return Position = checked(origin switch
		{
			SeekOrigin.Begin => offset, 
			SeekOrigin.Current => _position + offset, 
			SeekOrigin.End => Length + offset, 
			_ => throw new ArgumentOutOfRangeException("origin"), 
		});
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing && !_leaveOpen)
		{
			_image.Dispose();
		}
		base.Dispose(disposing);
	}

	public override void Flush()
	{
	}

	public override void SetLength(long value)
	{
		throw new NotSupportedException();
	}

	public override void Write(byte[] buffer, int offset, int count)
	{
		throw new NotSupportedException();
	}
}
