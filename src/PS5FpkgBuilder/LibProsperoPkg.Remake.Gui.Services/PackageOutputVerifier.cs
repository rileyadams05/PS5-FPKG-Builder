using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using LibProsperoPkg.PKG;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class PackageOutputVerifier
{
	public Task<PackageVerification> VerifyAsync(string packagePath, PublisherImageMode expectedMode, bool calculateSha256, CancellationToken cancellationToken)
	{
		return Task.Run(() => Verify(packagePath, expectedMode, calculateSha256, cancellationToken), cancellationToken);
	}

	private static PackageVerification Verify(string packagePath, PublisherImageMode expectedMode, bool calculateSha256, CancellationToken cancellationToken)
	{
		if (!File.Exists(packagePath))
		{
			throw new FileNotFoundException("O builder não criou o PKG final.", packagePath);
		}
		ProsperoPkgType? prosperoPkgType = ProsperoPkgReader.DetectType(packagePath);
		cancellationToken.ThrowIfCancellationRequested();
		using FileStream fileStream = File.OpenRead(packagePath);
		if (fileStream.Length < 4096)
		{
			throw new InvalidDataException("O arquivo de saída é pequeno demais para conter FIH.");
		}
		Span<byte> buffer = stackalloc byte[48];
		fileStream.ReadExactly(buffer);
		if (!((ReadOnlySpan<byte>)buffer.Slice(0, 4)).SequenceEqual("\u007fFIH"u8))
		{
			throw new InvalidDataException("O arquivo de saída não contém cabeçalho FIH.");
		}
		byte b = buffer[5];
		if (b != 0)
		{
			throw new InvalidDataException($"Esperado signed byte 0x00 (debug); recebido 0x{b:X2}. Verifique OutputFormat na construção.");
		}
		long num = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(buffer.Slice(32, 8)));
		if (num < 0 || num + 896 > fileStream.Length)
		{
			throw new InvalidDataException("FIH contém offset de outer superblock inválido.");
		}
		fileStream.Position = num + 28;
		Span<byte> span = stackalloc byte[2];
		fileStream.ReadExactly(span);
		ushort num2 = BinaryPrimitives.ReadUInt16LittleEndian(span);
		if (num2 != 13)
		{
			throw new InvalidDataException($"Outer PFS mode esperado 0x000D; recebido 0x{num2:X4}.");
		}
		string marker = "Verificação básica OK";
		string sha = null;
		if (calculateSha256)
		{
			fileStream.Position = 0L;
			using IncrementalHash incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			byte[] array = new byte[1048576];
			while (true)
			{
				cancellationToken.ThrowIfCancellationRequested();
				int num3 = fileStream.Read(array, 0, array.Length);
				if (num3 == 0)
				{
					break;
				}
				incrementalHash.AppendData(array, 0, num3);
			}
			sha = Convert.ToHexString(incrementalHash.GetHashAndReset());
		}
		return new PackageVerification(prosperoPkgType?.ToString() ?? "Unknown", fileStream.Length, b, num2, marker, sha);
	}
}
