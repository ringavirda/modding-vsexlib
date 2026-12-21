using System.Collections.Generic;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.Pipes;

namespace RivetedPipes;

/// <summary>The riveted pipe tier: straight/bend/T/X segments plus wall passthroughs, under the
/// <c>rivetedpipes</c> domain. The thin per-mod <see cref="IExBlockDefProvider"/> binding to the
/// registered <c>exlib.BlockPipe</c>/<c>BlockEntityPipe</c> classes.</summary>
public class RivetedPipeDefinitions : IExBlockDefProvider {
  public static IEnumerable<ExBlockDef> Definitions(string domain) =>
    [
      .. BlockPipe.Segments(domain, BlockPipe.RivetedTier),
      .. BlockPipePassthrough.Passthroughs(domain, BlockPipe.RivetedTier),
    ];
}
