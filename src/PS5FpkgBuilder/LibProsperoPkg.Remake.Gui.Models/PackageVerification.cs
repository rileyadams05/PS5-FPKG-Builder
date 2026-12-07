namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record PackageVerification(string ContainerType, long Length, byte SignedByte, ushort OuterMode, string? Marker, string? Sha256);
