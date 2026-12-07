using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UFS2Tool;

public sealed class Ufs2Volume : IDisposable
{
	private const int MaximumEntries = 2000000;

	private const int MaximumDepth = 256;

	private readonly Ufs2Image _image;

	private readonly Stream? _stream;

	private readonly object _streamSync = new object();

	private readonly Dictionary<string, Ufs2VolumeEntry> _byPath = new Dictionary<string, Ufs2VolumeEntry>(StringComparer.OrdinalIgnoreCase);

	private readonly List<Ufs2VolumeEntry> _entries = new List<Ufs2VolumeEntry>();

	private bool _disposed;

	public string ImagePath { get; }

	public Ufs2Superblock Superblock => _image.Superblock;

	public IReadOnlyList<Ufs2VolumeEntry> Entries => _entries;

	public Ufs2Volume(string imagePath)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(imagePath, "imagePath");
		ImagePath = Path.GetFullPath(imagePath);
		_image = new Ufs2Image(ImagePath, readOnly: true);
		try
		{
			if (!_image.Superblock.IsUfs2)
			{
				throw new InvalidDataException("FFPKG requires a UFS2 filesystem; this image is not UFS2.");
			}
			ValidateGeometry(_image.Superblock, new FileInfo(ImagePath).Length);
			HashSet<uint> visited = new HashSet<uint>();
			ReadDirectory(string.Empty, 2u, visited, 0);
		}
		catch
		{
			_image.Dispose();
			throw;
		}
	}

	public Ufs2Volume(Stream stream, string imageName = "UFS2 stream", bool leaveOpen = false)
	{
		ArgumentNullException.ThrowIfNull(stream, "stream");
		ImagePath = imageName;
		_stream = stream;
		_image = new Ufs2Image(stream, imageName, leaveOpen, -1L);
		try
		{
			if (!_image.Superblock.IsUfs2)
			{
				throw new InvalidDataException("FFPKG requires a UFS2 filesystem; this image is not UFS2.");
			}
			ValidateGeometry(_image.Superblock, stream.Length);
			HashSet<uint> visited = new HashSet<uint>();
			ReadDirectory(string.Empty, 2u, visited, 0);
		}
		catch
		{
			_image.Dispose();
			throw;
		}
	}

	public Ufs2VolumeEntry? Find(string path)
	{
		ThrowIfDisposed();
		_byPath.TryGetValue(NormalizePath(path), out Ufs2VolumeEntry value);
		return value;
	}

	public Stream OpenFile(string path)
	{
		Ufs2VolumeEntry ufs2VolumeEntry = Find(path) ?? throw new FileNotFoundException("The UFS2 file was not found.", path);
		if (ufs2VolumeEntry.IsDirectory)
		{
			throw new IOException("The requested UFS2 entry is a directory.");
		}
		Ufs2Inode ufs2Inode = _image.ReadInode(ufs2VolumeEntry.InodeNumber);
		if (ufs2Inode.IsSymlink && ufs2Inode.Size <= 1048576)
		{
			return new MemoryStream(_image.ReadFile(ufs2VolumeEntry.InodeNumber), writable: false);
		}
		if (!ufs2Inode.IsRegularFile)
		{
			throw new NotSupportedException("Only regular UFS2 files can be streamed.");
		}
		if (_stream != null)
		{
			return new Ufs2FileStream(_stream, Superblock, ufs2Inode, _streamSync, leaveOpen: true);
		}
		return new Ufs2FileStream(ImagePath, Superblock, ufs2Inode);
	}

	public byte[] ReadAllBytes(string path, int maximumBytes = 268435456)
	{
		Ufs2VolumeEntry ufs2VolumeEntry = Find(path) ?? throw new FileNotFoundException("The UFS2 file was not found.", path);
		if (ufs2VolumeEntry.IsDirectory)
		{
			throw new IOException("The requested UFS2 entry is a directory.");
		}
		if (ufs2VolumeEntry.Size < 0 || ufs2VolumeEntry.Size > maximumBytes || ufs2VolumeEntry.Size > int.MaxValue)
		{
			throw new IOException("The UFS2 file is too large to load into memory: " + ufs2VolumeEntry.Path);
		}
		using Stream stream = OpenFile(path);
		byte[] array = new byte[checked((int)ufs2VolumeEntry.Size)];
		stream.ReadExactly(array);
		return array;
	}

	public string ReadAllText(string path, Encoding? encoding = null, int maximumBytes = 16777216)
	{
		return (encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)).GetString(ReadAllBytes(path, maximumBytes));
	}

	private void ReadDirectory(string parent, uint inodeNumber, HashSet<uint> visited, int depth)
	{
		if (depth > 256)
		{
			throw new InvalidDataException("The UFS2 directory depth exceeds the safety limit.");
		}
		if (!visited.Add(inodeNumber))
		{
			throw new InvalidDataException("The UFS2 directory graph contains a cycle.");
		}
		foreach (Ufs2DirectoryEntry item in _image.ListDirectory(inodeNumber))
		{
			string name = item.Name;
			if ((name == "." || name == "..") ? true : false)
			{
				continue;
			}
			ValidateName(item.Name);
			Ufs2Inode ufs2Inode = _image.ReadInode(item.Inode);
			bool isDirectory = ufs2Inode.IsDirectory;
			bool isSymlink = ufs2Inode.IsSymlink;
			if (isDirectory || ufs2Inode.IsRegularFile || isSymlink)
			{
				if (ufs2Inode.Size < 0)
				{
					throw new InvalidDataException("A UFS2 inode has a negative size.");
				}
				string text = ((parent.Length == 0) ? item.Name : (parent + "/" + item.Name));
				Ufs2VolumeEntry ufs2VolumeEntry = new Ufs2VolumeEntry(text, item.Name, item.Inode, isDirectory, isSymlink, ufs2Inode.Size, ufs2Inode.Mode, ufs2Inode.Uid, ufs2Inode.Gid, ufs2Inode.ModTime);
				if (!_byPath.TryAdd(text, ufs2VolumeEntry))
				{
					throw new InvalidDataException("Duplicate UFS2 path: " + text);
				}
				_entries.Add(ufs2VolumeEntry);
				if (_entries.Count > 2000000)
				{
					throw new InvalidDataException("The UFS2 entry count exceeds the safety limit.");
				}
				if (isDirectory)
				{
					ReadDirectory(text, item.Inode, visited, depth + 1);
				}
			}
		}
	}

	private static void ValidateGeometry(Ufs2Superblock sb, long imageLength)
	{
		int bSize = sb.BSize;
		bool flag = ((bSize < 4096 || bSize > 65536) ? true : false);
		if (flag || (sb.BSize & (sb.BSize - 1)) != 0 || sb.FSize < 512 || sb.FSize > sb.BSize || (sb.FSize & (sb.FSize - 1)) != 0 || sb.FragsPerBlock != sb.BSize / sb.FSize || sb.NumCylGroups <= 0 || sb.InodesPerGroup <= 0 || sb.TotalBlocks <= 0 || sb.TotalBlocks > imageLength / sb.FSize)
		{
			throw new InvalidDataException("The UFS2 superblock geometry is invalid.");
		}
	}

	private static string NormalizePath(string path)
	{
		return path.Replace('\\', '/').Trim('/');
	}

	private static void ValidateName(string name)
	{
		if (string.IsNullOrEmpty(name) || name.Length > 255 || name.Contains('/') || name.Contains('\\') || name.IndexOf('\0') >= 0)
		{
			throw new InvalidDataException("A UFS2 directory contains an unsafe filename.");
		}
	}

	private void ThrowIfDisposed()
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_image.Dispose();
			_disposed = true;
		}
	}
}
