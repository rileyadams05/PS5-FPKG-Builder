using System.Collections.Generic;

namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record BuildOutcome(string OutputPath, IReadOnlyList<string> Warnings);
