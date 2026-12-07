using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LibProsperoPkg.PFS;
using LibProsperoPkg.PFS.Compression;
using LibProsperoPkg.PKG;
using LibProsperoPkg.Util;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class PackageExtractorService
{
	private const int OuterBlockSize = 65536;

	public async Task<PackageExtractionResult> ExtractAsync(string packagePath, string outputFolder, string passcode, bool extractInnerFiles, bool extractOuterFiles, bool extractCntEntries, bool includeEncryptedEntries, IProgress<string> progress, CancellationToken cancellationToken)
	{
		PackageExtractionResult result = new PackageExtractionResult
		{
			PackagePath = packagePath,
			OutputFolder = outputFolder
		};
		Directory.CreateDirectory(outputFolder);
		using ExtractionLogger log = new ExtractionLogger(outputFolder, packagePath);
		_ = 1;
		try
		{
			log.WriteLine("Opening PKG file...");
			using FileStream pkgStream = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
			log.WriteLine($"File size: {pkgStream.Length:N0} bytes");
			ProsperoPkgType? prosperoPkgType = ProsperoPkgReader.DetectType(pkgStream);
			log.WriteLine($"Detected PKG type: {prosperoPkgType}");
			if (prosperoPkgType == ProsperoPkgType.Meta)
			{
				log.WriteLine("CNT package detected; calling ProsperoPkgReader.Read()...");
				pkgStream.Position = 0L;
				ProsperoPkg prosperoPkg = ProsperoPkgReader.Read(pkgStream);
				log.WriteLine($"PKG type: {prosperoPkg.Type}, entries: {prosperoPkg.Entries.Count}");
				log.WriteLine("Using EXTRACT_WITH_CNT path...");
				result = await ExtractWithCntAsync(packagePath, outputFolder, passcode, extractInnerFiles, extractOuterFiles, extractCntEntries, includeEncryptedEntries, progress, cancellationToken, log);
			}
			else
			{
				if (prosperoPkgType != ProsperoPkgType.FullDebug)
				{
					if (prosperoPkgType == ProsperoPkgType.FullRetail)
					{
						log.WriteLine("FIH RETAIL package detected.");
						log.WriteLine("Retail PS5 PKGs use hardware-bound encryption keys.");
						log.WriteLine("The EKPFS derived from contentId+passcode is NOT the correct decryption key.");
						log.WriteLine("This tool can only extract debug (signed byte 0x00) or fake PKGs.");
						progress.Report("PKG retail — a encriptação usa chaves vinculadas ao hardware da Sony.");
						progress.Report("Só é possível extrair PKGs debug (signed byte 0x00) ou FPKGs.");
						throw new InvalidDataException("PKG retail detetado. A encriptação da PFS externa usa chaves de hardware que não podem ser derivadas do contentId + passcode. Só é possível extrair PKGs debug (signed byte 0x00) ou FPKGs.");
					}
					log.WriteLine("ERROR: PKG type not recognized!");
					throw new InvalidDataException("PKG não possui estrutura PS5 reconhecida.");
				}
				log.WriteLine("FIH debug package detected; reading FIH header manually...");
				ProsperoFihHeader fih = ReadFihHeaderManually(pkgStream, log);
				log.WriteLine("Using EXTRACT_RETAIL path (manual outer PFS decrypt)...");
				result = await ExtractRetailAsync(packagePath, outputFolder, passcode, extractInnerFiles, extractOuterFiles, fih, progress, cancellationToken, log);
			}
		}
		catch (OperationCanceledException)
		{
			log.WriteLine("Extraction cancelled by user.");
			progress.Report("Extração cancelada pelo usuário.");
			throw;
		}
		catch (Exception ex2)
		{
			log.WriteException("ExtractAsync", ex2);
			result.Error = ex2.Message;
			progress.Report("Erro na extração: " + ex2.Message);
		}
		return result;
	}

	private async Task<PackageExtractionResult> ExtractWithCntAsync(string packagePath, string outputFolder, string passcode, bool extractInnerFiles, bool extractOuterFiles, bool extractCntEntries, bool includeEncryptedEntries, IProgress<string> progress, CancellationToken cancellationToken, ExtractionLogger log)
	{
		PackageExtractionResult result = new PackageExtractionResult();
		result.PackagePath = packagePath;
		result.OutputFolder = outputFolder;
		if (extractCntEntries)
		{
			cancellationToken.ThrowIfCancellationRequested();
			string cntDir = Path.Combine(outputFolder, "cnt_entries");
			progress.Report("Extraindo entradas CNT...");
			log.WriteLine("Calling ProsperoPackageArchive.ExtractCntEntries()...");
			await Task.Run(delegate
			{
				IReadOnlyList<string> readOnlyList = ProsperoPackageArchive.ExtractCntEntries(packagePath, cntDir, passcode, includeEncryptedEntries);
				result.CntEntryCount = readOnlyList.Count;
				log.WriteLine($"CNT entries extracted: {readOnlyList.Count}");
			}, cancellationToken);
			progress.Report($"Entradas CNT extraídas: {result.CntEntryCount} arquivo(s).");
		}
		if (extractOuterFiles)
		{
			cancellationToken.ThrowIfCancellationRequested();
			string outerDir = Path.Combine(outputFolder, "outer_pfs");
			progress.Report("Extraindo arquivos da PFS externa...");
			log.WriteLine("Calling ProsperoPackageArchive.ExtractOuterFiles()...");
			await Task.Run(delegate
			{
				IReadOnlyList<string> readOnlyList = ProsperoPackageArchive.ExtractOuterFiles(packagePath, outerDir, passcode, decompress: true);
				result.OuterFileCount = readOnlyList.Count;
				log.WriteLine($"Outer PFS files extracted: {readOnlyList.Count}");
			}, cancellationToken);
			progress.Report($"PFS externa extraída: {result.OuterFileCount} arquivo(s).");
		}
		if (extractInnerFiles)
		{
			cancellationToken.ThrowIfCancellationRequested();
			string innerDir = Path.Combine(outputFolder, "game_files");
			progress.Report("Extraindo arquivos do jogo (PFS interna via NAPS)...");
			log.WriteLine("Calling ProsperoPackageArchive.ExtractInnerFiles()...");
			await Task.Run(delegate
			{
				IReadOnlyList<string> readOnlyList = ProsperoPackageArchive.ExtractInnerFiles(packagePath, innerDir, passcode);
				result.InnerFileCount = readOnlyList.Count;
				log.WriteLine($"Inner game files extracted: {readOnlyList.Count}");
			}, cancellationToken);
			progress.Report($"Arquivos do jogo extraídos: {result.InnerFileCount} arquivo(s).");
		}
		result.Success = true;
		log.WriteLine("ExtractWithCnt completed successfully.");
		return result;
	}

	private async Task<PackageExtractionResult> ExtractRetailAsync(string packagePath, string outputFolder, string passcode, bool extractInnerFiles, bool extractOuterFiles, ProsperoFihHeader fih, IProgress<string> progress, CancellationToken cancellationToken, ExtractionLogger log)
	{
		PackageExtractionResult result = new PackageExtractionResult();
		result.PackagePath = packagePath;
		result.OutputFolder = outputFolder;
		log.WriteLine("=== RETAIL EXTRACTION PATH ===");
		log.WriteLine($"Passcode length: {passcode?.Length ?? 0}");
		log.WriteLine("Passcode value: '" + (string.IsNullOrWhiteSpace(passcode) ? "(empty)" : passcode) + "'");
		FileStream pkgStream = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
		try
		{
			log.WriteLine("FIH header loaded manually (bypassed ProsperoPkgReader.Read()).");
			long pfsOffset = (long)fih.PfsImageOffset;
			long pfsSize = (long)fih.PfsImageSize;
			log.WritePkgHeaderInfo("PfsImageOffset", $"0x{pfsOffset:X} ({pfsOffset})");
			log.WritePkgHeaderInfo("PfsImageSize", $"0x{pfsSize:X} ({pfsSize:N0})");
			log.WritePkgHeaderInfo("InnerImageBlockCount", fih.InnerImageBlockCount);
			log.WritePkgHeaderInfo("NapsLayoutSize", fih.NapsLayoutSize);
			if (pfsOffset <= 0 || pfsSize <= 0 || pfsOffset + pfsSize > pkgStream.Length)
			{
				log.WriteLine($"ERROR: pfsOffset={pfsOffset}, pfsSize={pfsSize}, fileLen={pkgStream.Length}, end={pfsOffset + pfsSize}");
				throw new InvalidDataException("Offset/tamanho da PFS externa inválido.");
			}
			int num = (int)(pfsSize / 65536);
			int outerSuperblockIndex = ResolveSuperblockIndex(fih, num);
			log.WriteLine($"Total outer blocks: {num}, superblock index: {outerSuperblockIndex}");
			log.WriteLine($"Reading superblock at offset 0x{pfsOffset + (long)outerSuperblockIndex * 65536L:X}...");
			byte[] array = new byte[65536];
			pkgStream.Position = pfsOffset + (long)outerSuperblockIndex * 65536L;
			pkgStream.ReadExactly(array);
			ulong value = BinaryPrimitives.ReadUInt64LittleEndian(array.AsSpan(0, 8));
			ulong value2 = BinaryPrimitives.ReadUInt64LittleEndian(array.AsSpan(8, 8));
			uint value3 = BinaryPrimitives.ReadUInt32LittleEndian(array.AsSpan(32, 4));
			ulong value4 = BinaryPrimitives.ReadUInt64LittleEndian(array.AsSpan(56, 8));
			log.WriteLine($"Superblock version: {value}, magic: {value2}, blockSize: {value3}, blockCount: {value4}");
			ushort value5 = BinaryPrimitives.ReadUInt16LittleEndian(array.AsSpan(28, 2));
			log.WriteLine($"PFS mode: 0x{value5:X4}");
			byte[] array2 = array.AsSpan(880, 16).ToArray();
			log.WriteLine("Seed (hex): " + Convert.ToHexString(array2));
			bool flag = IsPlaintextMarker(array);
			log.WriteLine($"Is plaintext (PNT): {flag}");
			string text = ExtractContentIdFromFilename(packagePath);
			log.WriteLine("Content ID: " + text);
			string workFolder = Path.Combine(Path.GetTempPath(), "ps5-fpkg-extract", Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(workFolder);
			log.WriteLine("Work folder: " + workFolder);
			try
			{
				string decryptedPfsPath = Path.Combine(workFolder, "outer_pfs_decrypted.bin");
				if (flag)
				{
					log.WriteLine("PFS is plaintext - copying directly...");
					await Task.Run(delegate
					{
						using FileStream destination = File.Create(decryptedPfsPath);
						pkgStream.Position = pfsOffset;
						pkgStream.CopyTo(destination, 1048576);
					}, cancellationToken);
					log.WriteLine("Plaintext copy complete.");
				}
				else
				{
					log.WriteLine("Deriving EKPFS...");
					byte[] array3 = ProsperoPfsKeys.DeriveEkpfs(text, passcode ?? "");
					log.WriteLine("EKPFS (hex): " + Convert.ToHexString(array3));
					log.WriteLine("Deriving AES-XTS keys...");
					var (tweakKey, dataKey) = ProsperoPfsKeys.DeriveImageEncryptionKeys(array3, array2);
					log.WriteLine("TweakKey (hex): " + Convert.ToHexString(tweakKey));
					log.WriteLine("DataKey (hex): " + Convert.ToHexString(dataKey));
					log.WriteLine("Inferring block kinds...");
					ProsperoOuterBlockKind[] blockKinds = InferBlockKinds(fih, num, outerSuperblockIndex);
					log.WriteLine($"Block kinds array length: {blockKinds.Length}");
					progress.Report("Decriptando PFS externa (AES-XTS)...");
					log.WriteLine("Starting ProsperoOuterPfsImage.Transform()...");
					await Task.Run(delegate
					{
						using FileStream fileStream3 = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
						fileStream3.Position = pfsOffset;
						using FileStream output = File.Create(decryptedPfsPath);
						int value6 = ProsperoOuterPfsImage.Transform(fileStream3, output, pfsSize, tweakKey, dataKey, 65536, blockKinds, encrypt: false);
						log.WriteLine($"Transform complete: {value6} blocks transformed.");
					}, cancellationToken);
					progress.Report("PFS externa decriptada.");
					log.WriteLine("Outer PFS decryption done.");
				}
				if (extractOuterFiles)
				{
					string outerDir = Path.Combine(outputFolder, "outer_pfs");
					progress.Report("Extraindo arquivos da PFS externa...");
					log.WriteLine("Extracting outer PFS files...");
					await Task.Run(delegate
					{
						using FileStream s2 = new FileStream(decryptedPfsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
						using LibProsperoPkg.Util.StreamReader r = new LibProsperoPkg.Util.StreamReader(s2, 0L);
						List<PfsReader.File> list = new PfsReader(r, 0uL, null, null, null, (long)outerSuperblockIndex * 65536L, encryptedDataAlreadyDecrypted: true).GetAllFiles().OrderBy<PfsReader.File, string>((PfsReader.File f) => f.FullName, StringComparer.OrdinalIgnoreCase).ToList();
						result.OuterFileCount = list.Count;
						log.WriteLine($"Outer PFS contains {list.Count} nodes.");
						foreach (PfsReader.File item in list)
						{
							log.WriteLine($"  Outer: {item.FullName} ({item.size:N0} bytes)");
						}
						foreach (PfsReader.File item2 in list)
						{
							cancellationToken.ThrowIfCancellationRequested();
							string text2 = NormalizePfsPath(item2.FullName);
							if (!string.IsNullOrWhiteSpace(text2) && !(text2 == "uroot"))
							{
								string path = SafePath(outerDir, text2);
								string directoryName = Path.GetDirectoryName(path);
								if (directoryName != null)
								{
									Directory.CreateDirectory(directoryName);
								}
								item2.Save(path, decompress: true);
							}
						}
					}, cancellationToken);
					progress.Report($"PFS externa extraída: {result.OuterFileCount} arquivo(s).");
					log.WriteLine($"Outer PFS extracted: {result.OuterFileCount} files.");
				}
				if (extractInnerFiles)
				{
					progress.Report("Extraindo pfs_image.dat e naps_pkg_layout.dat da PFS externa decriptada...");
					log.WriteLine("Opening decrypted PFS to find inner image...");
					log.WriteLine("Validating decrypted PFS superblock...");
					long position = (long)outerSuperblockIndex * 65536L;
					using (FileStream fileStream = new FileStream(decryptedPfsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
					{
						byte[] array4 = new byte[1024];
						fileStream.Position = position;
						fileStream.ReadExactly(array4);
						log.WriteLine($"Decrypted superblock version: {BinaryPrimitives.ReadUInt64LittleEndian(array4.AsSpan(0, 8))}");
						log.WriteLine($"Decrypted superblock magic: {BinaryPrimitives.ReadUInt64LittleEndian(array4.AsSpan(8, 8))}");
						log.WriteLine($"Decrypted superblock BlockSize: {BinaryPrimitives.ReadUInt32LittleEndian(array4.AsSpan(32, 4))}");
						PfsHeader pfsHeader = PfsHeader.ReadFromStream(new MemoryStream(array4));
						log.WriteLine($"PFS Mode: 0x{(ushort)pfsHeader.Mode:X4}");
						log.WriteLine($"DinodeCount: {pfsHeader.DinodeCount}");
						log.WriteLine($"DinodeBlockCount: {pfsHeader.DinodeBlockCount}");
						log.WriteLine($"InodeBlockSig.StartBlock: {pfsHeader.InodeBlockSig.StartBlock}");
						log.WriteLine($"InodeBlockSig.Blocks: {pfsHeader.InodeBlockSig.Blocks}");
					}
					log.WriteLine("Decrypted superblock validation OK.");
					log.WriteLine("Reading inode table to dump inode 0...");
					using (FileStream fileStream2 = new FileStream(decryptedPfsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
					{
						long position2 = 977534976L;
						byte[] array5 = new byte[712];
						fileStream2.Position = position2;
						fileStream2.ReadExactly(array5);
						using MemoryStream s = new MemoryStream(array5);
						DinodeS32 dinodeS = DinodeS32.ReadFromStream(s);
						log.WriteLine($"Inode 0 Mode: {(ushort)dinodeS.Mode:X4} (0x416D = dir, 0x816D = file)");
						log.WriteLine($"Inode 0 Blocks: {dinodeS.Blocks}");
						log.WriteLine($"Inode 0 Size: {dinodeS.Size}");
						log.WriteLine($"Inode 0 StartBlock (db[0].block): {dinodeS.StartBlock}");
						log.WriteLine($"Inode 0 db[0].block raw: {dinodeS.DirectBlocks.FirstOrDefault()}");
						log.WriteLine($"Inode 0 Nlink: {dinodeS.Nlink}");
						log.WriteLine($"Inode 0 Flags: {(uint)dinodeS.Flags:X8}");
					}
					log.WriteLine("Inode 0 diagnostic complete.");
					await Task.Run(delegate
					{
						using FileStream s2 = new FileStream(decryptedPfsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
						using LibProsperoPkg.Util.StreamReader r = new LibProsperoPkg.Util.StreamReader(s2, 0L);
						PfsReader pfsReader = new PfsReader(r, 0uL, null, null, null, (long)outerSuperblockIndex * 65536L, encryptedDataAlreadyDecrypted: true);
						List<PfsReader.File> list = pfsReader.GetAllFiles().ToList();
						log.WriteLine($"Total nodes in decrypted PFS: {list.Count}");
						foreach (PfsReader.File item3 in list)
						{
							log.WriteLine($"  {item3.FullName} ({item3.size:N0} bytes)");
						}
						PfsReader.File file = FindFile(pfsReader, "pfs_image.dat");
						PfsReader.File file2 = FindFile(pfsReader, "naps_pkg_layout.dat");
						log.WriteLine($"pfs_image.dat found: {file != null}");
						log.WriteLine($"naps_pkg_layout.dat found: {file2 != null}");
						if (file == null)
						{
							throw new InvalidDataException("pfs_image.dat não encontrado na PFS externa.");
						}
						if (file2 == null)
						{
							throw new InvalidDataException("naps_pkg_layout.dat não encontrado na PFS externa.");
						}
						log.WriteLine($"pfs_image.dat: offset={file.offset}, size={file.size}");
						log.WriteLine($"naps_pkg_layout.dat: offset={file2.offset}, size={file2.size}");
						byte[] array6 = file2.ReadAllBytes();
						log.WriteLine($"NAPS layout size: {array6.Length} bytes");
						log.WriteLine("Parsing NAPS layout...");
						NapsLayoutDocument napsLayoutDocument = ProsperoNapsLayout.Parse(array6);
						log.WriteLine($"NAPS layout parsed: {napsLayoutDocument.Counts.NumFiles} files, {napsLayoutDocument.Counts.NumCblockInfo} cblocks");
						IMemoryReader view = file.GetView();
						long size = file.size;
						StreamWrapper pfsImage = new StreamWrapper(view, size);
						log.WriteLine($"pfs_image.dat view created: {size:N0} bytes");
						string root = Path.Combine(outputFolder, "game_files");
						string text2 = Path.Combine(workFolder, "inner_pfs_decoded.bin");
						log.WriteLine("Decompressing NAPS to: " + text2);
						using (FileStream destination = File.Create(text2))
						{
							ProsperoNapsImage.Decompress(pfsImage, napsLayoutDocument, destination);
						}
						log.WriteLine("NAPS decompression complete.");
						FileInfo fileInfo = new FileInfo(text2);
						log.WriteLine($"Inner decoded PFS size: {fileInfo.Length:N0} bytes");
						using FileStream fileStream3 = new FileStream(text2, FileMode.Open, FileAccess.Read, FileShare.Read);
						log.WriteLine("Locating inner superblock...");
						long num2 = LocateSuperblock(fileStream3);
						log.WriteLine($"Inner superblock at offset 0x{num2:X}");
						if (num2 < 0)
						{
							throw new InvalidDataException("Superbloco PFS interno não encontrado após NAPS.");
						}
						using LibProsperoPkg.Util.StreamReader r2 = new LibProsperoPkg.Util.StreamReader(fileStream3, 0L);
						List<PfsReader.File> list2 = new PfsReader(r2, 0uL, null, null, null, num2, encryptedDataAlreadyDecrypted: true).GetAllFiles().OrderBy<PfsReader.File, string>((PfsReader.File f) => f.FullName, StringComparer.OrdinalIgnoreCase).ToList();
						result.InnerFileCount = list2.Count;
						log.WriteLine($"Inner PFS contains {list2.Count} files.");
						foreach (PfsReader.File item4 in list2)
						{
							log.WriteLine($"  Inner: {item4.FullName} ({item4.size:N0} bytes)");
						}
						foreach (PfsReader.File item5 in list2)
						{
							cancellationToken.ThrowIfCancellationRequested();
							string text3 = NormalizePfsPath(item5.FullName);
							if (!string.IsNullOrWhiteSpace(text3))
							{
								string path = SafePath(root, text3);
								string directoryName = Path.GetDirectoryName(path);
								if (directoryName != null)
								{
									Directory.CreateDirectory(directoryName);
								}
								item5.Save(path, decompress: true);
							}
						}
					}, cancellationToken);
					progress.Report($"Arquivos do jogo extraídos: {result.InnerFileCount} arquivo(s).");
					log.WriteLine($"Inner game files extracted: {result.InnerFileCount} files.");
				}
				result.Success = true;
				log.WriteLine("ExtractRetail completed successfully.");
			}
			finally
			{
				try
				{
					log.WriteLine("Work folder PRESERVED for debugging: " + workFolder);
				}
				catch (Exception ex)
				{
					log.WriteLine("Warning: could not delete work folder: " + ex.Message);
				}
			}
			return result;
		}
		finally
		{
			if (pkgStream != null)
			{
				((IDisposable)pkgStream).Dispose();
			}
		}
	}

	private static int ResolveSuperblockIndex(ProsperoFihHeader fih, int blocks)
	{
		long num = checked((long)fih.NapsLayoutSize + 65536 - 1) / 65536;
		long num2 = checked(fih.InnerImageBlockCount + num);
		if (num2 < 0 || num2 >= blocks)
		{
			throw new InvalidDataException("Índice do superbloco PFS fora dos limites.");
		}
		return (int)num2;
	}

	private static ProsperoOuterBlockKind[] InferBlockKinds(ProsperoFihHeader fih, int blocks, int superblock)
	{
		ProsperoOuterBlockKind[] array = Enumerable.Repeat(ProsperoOuterBlockKind.Signed, blocks).ToArray();
		int num = checked((int)fih.InnerImageBlockCount);
		if (num > superblock)
		{
			throw new InvalidDataException("FIH inner-image block count crosses the superblock.");
		}
		for (int i = 0; i < num; i++)
		{
			array[i] = ProsperoOuterBlockKind.Data;
		}
		array[superblock] = ProsperoOuterBlockKind.Plaintext;
		return array;
	}

	private static bool IsPlaintextMarker(byte[] superblock)
	{
		ushort num = BinaryPrimitives.ReadUInt16LittleEndian(superblock.AsSpan(28, 2));
		byte[] array = "PPRPLAIN-NOAUTH!"u8.ToArray();
		if (num == 13)
		{
			return ((ReadOnlySpan<byte>)superblock.AsSpan(880, 16)).SequenceEqual((ReadOnlySpan<byte>)array.AsSpan(0, 16));
		}
		return false;
	}

	private static string ExtractContentIdFromFilename(string packagePath)
	{
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(packagePath);
		if (fileNameWithoutExtension.Length >= 36)
		{
			string text = fileNameWithoutExtension.Substring(0, 36).ToUpperInvariant();
			if (text.Length == 36 && text[6] == '-')
			{
				return text;
			}
		}
		throw new InvalidDataException("Não foi possível determinar o Content ID a partir do nome do ficheiro. Renomeie o PKG para o formato <ContentId36>.pkg (ex: UP1003-PPSA21444_00-OSIRIS2000000000).");
	}

	private static PfsReader.File? FindFile(PfsReader pfs, string name)
	{
		return pfs.GetAllFiles().FirstOrDefault((PfsReader.File f) => string.Equals(Path.GetFileName(f.FullName), name, StringComparison.Ordinal));
	}

	private static long LocateSuperblock(Stream input, int blockSize = 65536)
	{
		Span<byte> span = stackalloc byte[12];
		for (long num = 0L; num <= input.Length - blockSize; num += blockSize)
		{
			input.Position = num;
			input.ReadExactly(span);
			if (BinaryPrimitives.ReadUInt64LittleEndian(span) == 2 && span[8] == 11 && span[9] == 42 && span[10] == 51 && span[11] == 1)
			{
				return num;
			}
		}
		return -1L;
	}

	private static string NormalizePfsPath(string path)
	{
		string text = path.Replace('\\', '/').Trim('/');
		if (text.StartsWith("uroot/", StringComparison.OrdinalIgnoreCase))
		{
			text = text.Substring(6);
		}
		return text;
	}

	private static string SafePath(string root, string relative)
	{
		string fullPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
		string value = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
		if (!fullPath.StartsWith(value, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Caminho inseguro: " + relative);
		}
		return fullPath;
	}

	private static ProsperoFihHeader ReadFihHeaderManually(Stream stream, ExtractionLogger log)
	{
		byte[] array = new byte[256];
		stream.Position = 0L;
		stream.ReadExactly(array);
		Span<byte> span = array.AsSpan();
		ProsperoFihHeader prosperoFihHeader = new ProsperoFihHeader
		{
			SignedByte = array[5],
			PfsImageOffset = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(16)),
			PfsImageSize = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(24)),
			EmbeddedCntOffset = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(88)),
			InnerImageBlockCount = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(144)),
			MetadataBlockCount = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(148)),
			NapsLayoutSize = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(168))
		};
		log.WritePkgHeaderInfo("SignedByte", $"0x{prosperoFihHeader.SignedByte:X2} ({(prosperoFihHeader.IsOfficial ? "official" : "debug")})");
		log.WritePkgHeaderInfo("PfsImageOffset", $"0x{prosperoFihHeader.PfsImageOffset:X}");
		log.WritePkgHeaderInfo("PfsImageSize", $"0x{prosperoFihHeader.PfsImageSize:X} ({prosperoFihHeader.PfsImageSize:N0})");
		log.WritePkgHeaderInfo("EmbeddedCntOffset", $"0x{prosperoFihHeader.EmbeddedCntOffset:X}");
		log.WritePkgHeaderInfo("InnerImageBlockCount", prosperoFihHeader.InnerImageBlockCount);
		log.WritePkgHeaderInfo("MetadataBlockCount", prosperoFihHeader.MetadataBlockCount);
		log.WritePkgHeaderInfo("NapsLayoutSize", prosperoFihHeader.NapsLayoutSize);
		return prosperoFihHeader;
	}
}
