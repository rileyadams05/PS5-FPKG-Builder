using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace UFS2Tool;

[SupportedOSPlatform("windows")]
public static class DriveIO
{
	private struct DISK_GEOMETRY
	{
		public long Cylinders;

		public int MediaType;

		public uint TracksPerCylinder;

		public uint SectorsPerTrack;

		public uint BytesPerSector;
	}

	private struct DISK_GEOMETRY_EX
	{
		public DISK_GEOMETRY Geometry;

		public long DiskSize;
	}

	private struct PARTITION_INFORMATION_EX
	{
		public int PartitionStyle;

		public long StartingOffset;

		public long PartitionLength;

		public uint PartitionNumber;

		public byte RewritePartition;

		public byte IsServicePartition;
	}

	private const uint GENERIC_READ = 2147483648u;

	private const uint GENERIC_WRITE = 1073741824u;

	private const uint FILE_SHARE_READ = 1u;

	private const uint FILE_SHARE_WRITE = 2u;

	private const uint OPEN_EXISTING = 3u;

	private const uint FILE_FLAG_NO_BUFFERING = 536870912u;

	private const uint FILE_FLAG_WRITE_THROUGH = 2147483648u;

	private const uint FILE_ATTRIBUTE_NORMAL = 128u;

	private const uint FSCTL_LOCK_VOLUME = 589848u;

	private const uint FSCTL_UNLOCK_VOLUME = 589852u;

	private const uint FSCTL_DISMOUNT_VOLUME = 589856u;

	private const uint IOCTL_DISK_GET_DRIVE_GEOMETRY_EX = 458912u;

	private const uint IOCTL_DISK_GET_LENGTH_INFO = 475228u;

	private const uint IOCTL_DISK_GET_PARTITION_INFO_EX = 458824u;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize, nint lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, nint lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize, out DISK_GEOMETRY_EX lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, nint lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize, out long lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, nint lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize, out PARTITION_INFORMATION_EX lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, nint lpOverlapped);

	public static bool IsDevicePath(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			return false;
		}
		string text = path.Replace("/", "\\");
		if (text.StartsWith("\\\\.\\PhysicalDrive", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (text.StartsWith("\\\\.\\") && text.Length >= 6 && char.IsLetter(text[4]) && text[5] == ':')
		{
			return true;
		}
		if (text.StartsWith("\\\\.\\Volume", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (text.StartsWith("\\\\.\\Harddisk", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		return false;
	}

	public static long GetDeviceSize(string devicePath)
	{
		using SafeFileHandle handle = OpenDevice(devicePath, readOnly: true);
		if (TryGetPartitionLength(handle, out var size))
		{
			return size;
		}
		if (TryGetLengthInfo(handle, out var size2))
		{
			return size2;
		}
		if (TryGetDiskGeometry(handle, out var totalSize, out var _))
		{
			return totalSize;
		}
		throw new IOException("Unable to determine size of device '" + devicePath + "'. Ensure you are running as Administrator.");
	}

	public static int GetSectorSize(string devicePath)
	{
		using SafeFileHandle handle = OpenDevice(devicePath, readOnly: true);
		if (TryGetDiskGeometry(handle, out var _, out var sectorSize))
		{
			return (int)sectorSize;
		}
		return 512;
	}

	public static FileStream OpenDeviceStream(string devicePath, bool readOnly = false, bool lockVolume = true)
	{
		SafeFileHandle handle = OpenDevice(devicePath, readOnly);
		if (!readOnly && lockVolume)
		{
			if (!TryLockVolume(handle))
			{
				Console.Error.WriteLine("Warning: Could not lock volume. Ensure no other process is using the drive.");
			}
			TryDismountVolume(handle);
		}
		FileAccess access = (readOnly ? FileAccess.Read : FileAccess.ReadWrite);
		return new FileStream(handle, access, 0, isAsync: false);
	}

	public static void UnlockVolume(SafeFileHandle handle)
	{
		DeviceIoControl(handle, 589852u, IntPtr.Zero, 0u, IntPtr.Zero, 0u, out var _, IntPtr.Zero);
	}

	private static SafeFileHandle OpenDevice(string devicePath, bool readOnly)
	{
		uint dwDesiredAccess = (uint)(int.MinValue | ((!readOnly) ? 1073741824 : 0));
		SafeFileHandle safeFileHandle = CreateFileW(devicePath, dwDesiredAccess, 3u, IntPtr.Zero, 3u, 2684354560u, IntPtr.Zero);
		if (safeFileHandle.IsInvalid)
		{
			int lastWin32Error = Marshal.GetLastWin32Error();
			throw new IOException($"Failed to open device '{devicePath}'. Win32 error: {lastWin32Error}. " + ((lastWin32Error == 5) ? "Access denied - run as Administrator." : "Ensure the device path is correct."), new Win32Exception(lastWin32Error));
		}
		return safeFileHandle;
	}

	private static bool TryLockVolume(SafeFileHandle handle)
	{
		uint lpBytesReturned;
		return DeviceIoControl(handle, 589848u, IntPtr.Zero, 0u, IntPtr.Zero, 0u, out lpBytesReturned, IntPtr.Zero);
	}

	private static bool TryDismountVolume(SafeFileHandle handle)
	{
		uint lpBytesReturned;
		return DeviceIoControl(handle, 589856u, IntPtr.Zero, 0u, IntPtr.Zero, 0u, out lpBytesReturned, IntPtr.Zero);
	}

	private static bool TryGetPartitionLength(SafeFileHandle handle, out long size)
	{
		size = 0L;
		if (DeviceIoControl(handle, 458824u, IntPtr.Zero, 0u, out PARTITION_INFORMATION_EX lpOutBuffer, (uint)Marshal.SizeOf<PARTITION_INFORMATION_EX>(), out uint _, IntPtr.Zero) && lpOutBuffer.PartitionLength > 0)
		{
			size = lpOutBuffer.PartitionLength;
			return true;
		}
		return false;
	}

	private static bool TryGetLengthInfo(SafeFileHandle handle, out long size)
	{
		if (DeviceIoControl(handle, 475228u, IntPtr.Zero, 0u, out size, 8u, out uint _, IntPtr.Zero))
		{
			return size > 0;
		}
		return false;
	}

	private static bool TryGetDiskGeometry(SafeFileHandle handle, out long totalSize, out uint sectorSize)
	{
		totalSize = 0L;
		sectorSize = 512u;
		if (DeviceIoControl(handle, 458912u, IntPtr.Zero, 0u, out DISK_GEOMETRY_EX lpOutBuffer, (uint)Marshal.SizeOf<DISK_GEOMETRY_EX>(), out uint _, IntPtr.Zero))
		{
			totalSize = lpOutBuffer.DiskSize;
			sectorSize = lpOutBuffer.Geometry.BytesPerSector;
			return true;
		}
		return false;
	}
}
