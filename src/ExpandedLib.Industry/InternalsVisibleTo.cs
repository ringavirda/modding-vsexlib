using System.Runtime.CompilerServices;

// Drives the asset-free internal seams directly, not only through the public entry points.
[assembly: InternalsVisibleTo("ExpandedLib.Tests")]
[assembly: InternalsVisibleTo("IronIndustryExpanded.Tests")]

// Registers the machining reader of the bill for the craft walk.
[assembly: InternalsVisibleTo("ExpandedLib.Testing")]
