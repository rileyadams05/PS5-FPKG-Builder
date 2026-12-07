using System;
using System.IO;

namespace UFS2Tool;

public class AlignedStream : IDisposable
{
	private readonly FileStream _deviceStream;

	private readonly int _sectorSize;

	private readonly byte[] _sectorBuffer;

	private readonly long _deviceSize;

	private long _position;

	private bool _disposed;

	public long DeviceSize => _deviceSize;

	public int SectorSize => _sectorSize;

	public long Position
	{
		get
		{
			return _position;
		}
		set
		{
			if (value % _sectorSize != 0L)
			{
				throw new ArgumentException($"Position must be aligned to sector size ({_sectorSize} bytes). Got: {value}");
			}
			_position = value;
			_deviceStream.Position = value;
		}
	}

	public AlignedStream(FileStream deviceStream, int sectorSize, long deviceSize)
	{
		_deviceStream = deviceStream ?? throw new ArgumentNullException("deviceStream");
		if (sectorSize <= 0)
		{
			throw new ArgumentOutOfRangeException("sectorSize", "Sector size must be positive.");
		}
		_sectorSize = sectorSize;
		_deviceSize = deviceSize;
		_sectorBuffer = new byte[sectorSize];
		_position = 0L;
	}

	public void WriteAligned(byte[] data, long deviceOffset)
	{
		if (deviceOffset % _sectorSize != 0L)
		{
			throw new ArgumentException($"Write offset must be sector-aligned. Offset: {deviceOffset}, Sector: {_sectorSize}");
		}
		_deviceStream.Position = deviceOffset;
		if (data.Length % _sectorSize == 0)
		{
			_deviceStream.Write(data, 0, data.Length);
		}
		else
		{
			int num = data.Length / _sectorSize;
			if (num > 0)
			{
				_deviceStream.Write(data, 0, num * _sectorSize);
			}
			int num2 = data.Length % _sectorSize;
			if (num2 > 0)
			{
				Array.Clear(_sectorBuffer, 0, _sectorSize);
				Buffer.BlockCopy(data, num * _sectorSize, _sectorBuffer, 0, num2);
				_deviceStream.Write(_sectorBuffer, 0, _sectorSize);
			}
		}
		_position = _deviceStream.Position;
	}

	public void WriteZeros(long deviceOffset, long length)
	{
		if (deviceOffset % _sectorSize != 0L || length % _sectorSize != 0L)
		{
			throw new ArgumentException("Both offset and length must be sector-aligned for zeroing.");
		}
		_deviceStream.Position = deviceOffset;
		Array.Clear(_sectorBuffer, 0, _sectorSize);
		for (long num = length; num > 0; num -= _sectorSize)
		{
			_deviceStream.Write(_sectorBuffer, 0, _sectorSize);
		}
		_position = _deviceStream.Position;
	}

	public byte[] ReadAligned(long deviceOffset, int length)
	{
		if (deviceOffset % _sectorSize != 0L)
		{
			throw new ArgumentException("Read offset must be sector-aligned.");
		}
		int num = (length + _sectorSize - 1) / _sectorSize * _sectorSize;
		byte[] array = new byte[num];
		_deviceStream.Position = deviceOffset;
		_deviceStream.ReadExactly(array, 0, num);
		if (num != length)
		{
			byte[] array2 = new byte[length];
			Buffer.BlockCopy(array, 0, array2, 0, length);
			return array2;
		}
		return array;
	}

	public void Flush()
	{
		_deviceStream.Flush();
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_deviceStream.Flush();
			_deviceStream.Dispose();
			_disposed = true;
		}
	}
}
