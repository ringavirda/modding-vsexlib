using System.Runtime.CompilerServices;

// Drives the asset-free internal seams directly, not only through the public entry points.
[assembly: InternalsVisibleTo("ExpandedLib.Tests")]
[assembly: InternalsVisibleTo("IronIndustryExpanded.Tests")]

// Names a block's runs and turns them on a client twin, for the drive law.
[assembly: InternalsVisibleTo("ExpandedLib.Testing")]
